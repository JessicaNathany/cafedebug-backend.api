using cafedebug.backend.api.integration.test.Fixtures;
using cafedebug.backend.application.Common.Interfaces;
using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug.backend.application.Podcasts.Interfaces.Episodes;
using cafedebug_backend.domain.Podcasts;
using cafedebug_backend.domain.Podcasts.Errors;
using cafedebug_backend.domain.Shared.Errors;
using cafedebug_backend.infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.integration.test.Persistence;

[Collection(MySqlCollection.Name)]
public sealed class EpisodePersistenceTests(MySqlFixture mysql)
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    [Theory]
    [InlineData(null, null)]
    [InlineData(null, 120)]
    [InlineData("https://example.com/audio.mp3", null)]
    public async Task UpdateAsync_WhenPlaybackIsIncomplete_PreservesKnownFieldsAndAllowsBackfill(
        string? audioUrl, int? duration)
    {
        await using var catalog = await mysql.CreateDatabaseAsync(SchemaVariant.NullablePlayback);
        await using var services = catalog.CreateServices(_clock);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var service = scope.ServiceProvider.GetRequiredService<IEpisodeService>();
        var request = PodcastTestData.EpisodeEdit();
        var episode = request.ToEpisode(_clock);
        episode.SetCategory(new Category("Interviews"));
        episode.UpdateMetadata(EpisodeSlug.Create("legacy").Value, audioUrl, duration);
        db.Episodes.Add(episode);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var edit = await service.UpdateAsync(episode.Id, request with
        {
            Title = "Edited", AudioUrl = null, DurationSeconds = null
        });
        edit.Value.Version.ShouldBe(2);
        edit.Value.AudioUrl.ShouldBe(audioUrl);
        edit.Value.DurationSeconds.ShouldBe(duration);
        var page = (await service.GetPublicEpisodesAsync(new PublicEpisodePageRequest())).Value;
        page.Items.Single().AudioUrl.ShouldBe(audioUrl);
        page.Items.Single().DurationSeconds.ShouldBe(duration);

        var filled = await service.UpdateAsync(episode.Id, request with
        {
            Version = 2, AudioUrl = audioUrl is null ? request.AudioUrl : null,
            DurationSeconds = duration is null ? request.DurationSeconds : null
        });
        filled.Value.AudioUrl.ShouldBe(audioUrl ?? request.AudioUrl);
        filled.Value.DurationSeconds.ShouldBe(duration ?? request.DurationSeconds);
    }

    [Fact]
    public async Task DeleteAsync_WhenVersionIsStale_RequiresReloadBeforeDeleting()
    {
        // Arrange
        await using var catalog = await mysql.CreateDatabaseAsync();
        await using var services = catalog.CreateServices(_clock);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var service = scope.ServiceProvider.GetRequiredService<IEpisodeService>();
        var episode = await SeedEpisodeAsync(db);
        var saved = await service.UpdateAsync(episode.Id, Edit(episode));
        saved.Value.Version.ShouldBe(2L);
        db.ChangeTracker.Clear();

        // Act
        var stale = await service.DeleteAsync(episode.Id, 1);

        // Assert
        stale.Error.ShouldBe(EpisodeError.VersionConflict(2));
        var reloaded = (await service.GetByIdAsync(episode.Id)).Value;
        reloaded.Title.ShouldBe("Winning title");
        (await service.DeleteAsync(episode.Id, reloaded.Version)).IsSuccess.ShouldBeTrue();
        (await service.GetByIdAsync(episode.Id)).Error.ShouldBe(EpisodeError.NotFound(episode.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcurrentWrites_WhenBothSessionsLoadedVersionOne_OnlyFirstEditCommits(bool delete)
    {
        // Arrange
        await using var catalog = await mysql.CreateDatabaseAsync();
        await using var services = catalog.CreateServices(_clock);
        using var first = services.CreateScope();
        using var second = services.CreateScope();
        var db = first.ServiceProvider.GetRequiredService<CafedebugContext>();
        var episode = await SeedEpisodeAsync(db);
        var winner = first.ServiceProvider.GetRequiredService<IEpisodeService>();
        var loser = second.ServiceProvider.GetRequiredService<IEpisodeService>();
        var edit = Edit(episode);
        (await loser.GetByIdAsync(episode.Id)).Value.Version.ShouldBe(1L);
        var correction = edit;
        (await winner.UpdateAsync(episode.Id, correction)).Value.Version.ShouldBe(2L);
        _clock.Advance(TimeSpan.FromSeconds(1));
        var cache = services.GetRequiredService<ICacheService>();
        await cache.SetAsync("winner", "cached", tags: ["episodes"]);
        (await cache.GetAsync<string>("winner")).ShouldBe("cached");

        // Act
        var result = delete
            ? await loser.DeleteAsync(episode.Id, edit.Version)
            : await loser.UpdateAsync(episode.Id, edit with { Title = "Stale title" });

        // Assert
        result.Error.ShouldBeOfType<VersionConflictError>().CurrentVersion.ShouldBe(2L);
        (await cache.GetAsync<string>("winner")).ShouldBe("cached");
        using var fresh = services.CreateScope();
        var reader = fresh.ServiceProvider.GetRequiredService<IEpisodeService>();
        var saved = (await reader.GetAllAsync(new AdminEpisodePageRequest())).Value.Items.Single();
        saved.Title.ShouldBe(edit.Title);
        saved.Version.ShouldBe(2L);
        saved.Guests.Single().Name.ShouldBe("Guest 1");
    }

    [Fact]
    public async Task UpdateAsync_WhenEngagementChanges_PreservesCountersWithoutConflicting()
    {
        // Arrange
        await using var catalog = await mysql.CreateDatabaseAsync();
        await using var services = catalog.CreateServices(_clock);
        using var editor = services.CreateScope();
        var db = editor.ServiceProvider.GetRequiredService<CafedebugContext>();
        var episode = await SeedEpisodeAsync(db);
        var request = Edit(episode);
        using var listener = services.CreateScope();
        var other = listener.ServiceProvider.GetRequiredService<CafedebugContext>();
        var engagement = await other.Episodes.SingleAsync();
        other.Entry(engagement).Property(e => e.Views).CurrentValue = 42;
        other.Entry(engagement).Property(e => e.Likes).CurrentValue = 7;
        await other.SaveChangesAsync();

        // Act
        var service = editor.ServiceProvider.GetRequiredService<IEpisodeService>();
        var result = await service.UpdateAsync(episode.Id, request);

        // Assert
        result.Value.Version.ShouldBe(2L);
        using var fresh = services.CreateScope();
        var reader = fresh.ServiceProvider.GetRequiredService<IEpisodeService>();
        var saved = (await reader.GetByIdAsync(episode.Id)).Value;
        saved.Views.ShouldBe(42L);
        saved.Likes.ShouldBe(7L);
        saved.Title.ShouldBe(request.Title);
    }
    private static UpdateEpisodeRequest Edit(Episode episode) => new()
    {
        Version = episode.Version, Title = "Winning title", Description = episode.Description,
        ShortDescription = episode.ShortDescription, Url = episode.Url, ImageUrl = episode.ImageUrl,
        PublishedAt = episode.PublishedAt, Number = episode.Number, CategoryId = episode.CategoryId,
        Status = "published", Tags = ["edited"]
    };

    private async Task<Episode> SeedEpisodeAsync(CafedebugContext db)
    {
        var guest = Guest.Create(new("Guest 1")).Value;
        var category = new Category("Interviews");
        db.Guests.Add(guest);
        db.Categories.Add(category);
        await db.SaveChangesAsync();

        var request = PodcastTestData.EpisodeEdit(category.Id);
        var episode = request.ToEpisode(_clock);
        episode.UpdateMetadata(EpisodeSlug.Create("episode-one").Value, request.AudioUrl, request.DurationSeconds);
        episode.ReplaceGuests([guest.Id], new Dictionary<int, bool> { [guest.Id] = false });
        db.Episodes.Add(episode);
        await db.SaveChangesAsync();
        return episode;
    }
}
