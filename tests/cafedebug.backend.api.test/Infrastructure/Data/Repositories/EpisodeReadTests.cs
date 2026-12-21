using cafedebug.backend.application.Common.Interfaces;
using cafedebug.backend.application.Common.Pagination;
using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug.backend.application.Podcasts.Services;
using cafedebug_backend.domain.Podcasts;
using cafedebug_backend.domain.Podcasts.Errors;
using cafedebug_backend.domain.Podcasts.Repositories;
using cafedebug_backend.domain.Shared.Errors;
using cafedebug_backend.infrastructure.Caching;
using cafedebug_backend.infrastructure.Data;
using cafedebug_backend.infrastructure.Data.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Infrastructure.Data.Repositories;

public class EpisodeReadTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    [Theory]
    [InlineData(null, null)]
    [InlineData(null, 120)]
    [InlineData("https://example.com/audio.mp3", null)]
    public async Task UpdateAsync_WhenPlaybackIsIncomplete_PreservesKnownFieldsAndAllowsBackfill(
        string? audioUrl, int? duration)
    {
        await using var services = CreateServices();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var service = scope.ServiceProvider.GetRequiredService<EpisodeService>();
        var request = GuestProfileTests.EpisodeEdit();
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
    public async Task ScheduledRelease_ExpiresEmptyGuestPageAtUtcDeadline()
    {
        await using var services = CreateServices();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var service = scope.ServiceProvider.GetRequiredService<EpisodeService>();
        _clock.Advance(TimeSpan.FromHours(12) - TimeSpan.FromSeconds(20));
        var noon = _clock.GetUtcNow().UtcDateTime.AddSeconds(20);
        var episode = CreateEpisode(1, EpisodeStatus.Scheduled, noon);
        db.Guests.Add(Guest.Create(new("Guest 1")).Value);
        db.Episodes.Add(episode);
        await db.SaveChangesAsync();
        var filter = new PublicEpisodePageRequest { GuestId = 1 };

        (await service.GetPublicEpisodesAsync(filter)).Value.Items.ShouldBeEmpty();
        _clock.Advance(TimeSpan.FromSeconds(10));
        (await service.GetPublicEpisodesAsync(filter)).Value.Items.ShouldBeEmpty();
        _clock.Advance(TimeSpan.FromSeconds(10));

        (await service.GetPublicEpisodesAsync(filter)).Value.Items.Single().Slug.ShouldBe(episode.Slug);
    }

    [Fact]
    public async Task AdminReads_WhenPublicCacheIsStale_ReturnCurrentGuestFromDatabase()
    {
        // Arrange
        await using var services = CreateServices();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var service = scope.ServiceProvider.GetRequiredService<EpisodeService>();
        var episode = CreateEpisode(1, EpisodeStatus.Published, _clock.GetUtcNow().UtcDateTime);
        db.Guests.Add(Guest.Create(new("Guest 1")).Value);
        db.Episodes.Add(episode);
        await db.SaveChangesAsync();
        var request = new PublicEpisodePageRequest();
        await service.GetPublicEpisodesAsync(request);
        await service.GetPublicEpisodeBySlugAsync(episode.Slug);

        // Simulate a correction committed by another instance without local cache invalidation.
        (await db.Guests.SingleAsync()).CorrectProfile(new GuestProfile("Corrected Guest"), _clock);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        // Act
        var publicPage = await service.GetPublicEpisodesAsync(request);
        var publicDetail = await service.GetPublicEpisodeBySlugAsync(episode.Slug);
        var adminPage = await service.GetAllAsync(new AdminEpisodePageRequest());
        var adminDetail = await service.GetByIdAsync(episode.Id);

        // Assert
        publicPage.Value.Items.Single().Guests.Single().Name.ShouldBe("Guest 1");
        publicDetail.Value.Guests.Single().Name.ShouldBe("Guest 1");
        adminPage.Value.Items.Single().Guests.Single().Name.ShouldBe("Corrected Guest");
        adminDetail.Value.Guests.Single().Name.ShouldBe("Corrected Guest");
    }

    [Theory]
    [InlineData("draft", -1)]
    [InlineData("scheduled", 1)]
    public async Task PublicReads_WhenEpisodeIsUnpublished_HideAdminCredits(string status, int daysFromNow)
    {
        // Arrange
        await using var services = CreateServices();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var service = scope.ServiceProvider.GetRequiredService<EpisodeService>();
        var episode = CreateEpisode(1, status, _clock.GetUtcNow().UtcDateTime.AddDays(daysFromNow));
        db.Guests.Add(Guest.Create(new("Guest 1")).Value);
        db.Episodes.Add(episode);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        // Act
        var adminDetail = await service.GetByIdAsync(episode.Id);
        var publicPage = await service.GetPublicEpisodesAsync(new PublicEpisodePageRequest());
        var publicDetail = await service.GetPublicEpisodeBySlugAsync(episode.Slug);
        var publicRedirect = await service.GetPublicEpisodeSlugByIdAsync(episode.Id);

        // Assert
        adminDetail.Value.Guests.Single().Name.ShouldBe("Guest 1");
        publicPage.Value.Items.ShouldBeEmpty();
        publicPage.Value.TotalCount.ShouldBe(0);
        publicDetail.Error.ShouldBe(EpisodeError.NotFoundBySlug(episode.Slug));
        publicRedirect.Error.ShouldBe(EpisodeError.NotFound(episode.Id));
    }

    [Fact]
    public async Task DeleteAsync_WhenVersionIsStale_RequiresReloadBeforeDeleting()
    {
        // Arrange
        await using var services = CreateServices();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var service = scope.ServiceProvider.GetRequiredService<EpisodeService>();
        var episode = CreateEpisode(1, EpisodeStatus.Published, _clock.GetUtcNow().UtcDateTime);
        db.Guests.Add(Guest.Create(new("Guest 1")).Value);
        db.Episodes.Add(episode);
        await db.SaveChangesAsync();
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
        await using var services = CreateServices();
        using var first = services.CreateScope();
        using var second = services.CreateScope();
        var db = first.ServiceProvider.GetRequiredService<CafedebugContext>();
        var episode = CreateEpisode(1, EpisodeStatus.Published, _clock.GetUtcNow().UtcDateTime);
        db.Guests.Add(Guest.Create(new("Guest 1")).Value);
        db.Episodes.Add(episode);
        await db.SaveChangesAsync();
        var winner = first.ServiceProvider.GetRequiredService<EpisodeService>();
        var loser = second.ServiceProvider.GetRequiredService<EpisodeService>();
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
        var reader = fresh.ServiceProvider.GetRequiredService<EpisodeService>();
        var saved = (await reader.GetAllAsync(new AdminEpisodePageRequest())).Value.Items.Single();
        saved.Title.ShouldBe(edit.Title);
        saved.Version.ShouldBe(2L);
        saved.Guests.Single().Name.ShouldBe("Guest 1");
    }

    [Fact]
    public async Task UpdateAsync_WhenEngagementChanges_PreservesCountersWithoutConflicting()
    {
        // Arrange
        await using var services = CreateServices();
        using var editor = services.CreateScope();
        var db = editor.ServiceProvider.GetRequiredService<CafedebugContext>();
        var episode = CreateEpisode(1, EpisodeStatus.Published, _clock.GetUtcNow().UtcDateTime);
        db.Guests.Add(Guest.Create(new("Guest 1")).Value);
        db.Episodes.Add(episode);
        await db.SaveChangesAsync();
        var request = Edit(episode);
        using var listener = services.CreateScope();
        var other = listener.ServiceProvider.GetRequiredService<CafedebugContext>();
        var engagement = await other.Episodes.SingleAsync();
        other.Entry(engagement).Property(e => e.Views).CurrentValue = 42;
        other.Entry(engagement).Property(e => e.Likes).CurrentValue = 7;
        await other.SaveChangesAsync();

        // Act
        var service = editor.ServiceProvider.GetRequiredService<EpisodeService>();
        var result = await service.UpdateAsync(episode.Id, request);

        // Assert
        result.Value.Version.ShouldBe(2L);
        using var fresh = services.CreateScope();
        var reader = fresh.ServiceProvider.GetRequiredService<EpisodeService>();
        var saved = (await reader.GetByIdAsync(episode.Id)).Value;
        saved.Views.ShouldBe(42L);
        saved.Likes.ShouldBe(7L);
        saved.Title.ShouldBe(request.Title);
    }

    [Fact]
    public async Task UpdateAsync_WhenCommitFails_LeavesSavedEpisodeAndCacheIntact()
    {
        // Arrange
        await using var services = CreateServices();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var service = scope.ServiceProvider.GetRequiredService<EpisodeService>();
        var episode = CreateEpisode(1, EpisodeStatus.Published, _clock.GetUtcNow().UtcDateTime);
        db.Guests.Add(Guest.Create(new("Guest 1")).Value);
        db.Episodes.Add(episode);
        await db.SaveChangesAsync();
        var cache = services.GetRequiredService<ICacheService>();
        await cache.SetAsync("before-edit", "cached", tags: ["episodes"]);
        db.SavingChanges += (_, _) => throw new DbUpdateException("Write aborted");

        // Act
        await Should.ThrowAsync<DbUpdateException>(() => service.UpdateAsync(episode.Id, Edit(episode)));

        // Assert
        using var fresh = services.CreateScope();
        var reader = fresh.ServiceProvider.GetRequiredService<EpisodeService>();
        var saved = (await reader.GetByIdAsync(episode.Id)).Value;
        saved.Title.ShouldBe("Episode 1");
        saved.Version.ShouldBe(1L);
        (await cache.GetAsync<string>("before-edit")).ShouldBe("cached");
    }

    private static UpdateEpisodeRequest Edit(Episode episode) => new()
    {
        Version = episode.Version, Title = "Winning title", Description = episode.Description,
        ShortDescription = episode.ShortDescription, Url = episode.Url, ImageUrl = episode.ImageUrl,
        PublishedAt = episode.PublishedAt, Number = episode.Number, CategoryId = episode.CategoryId,
        Status = "published", Tags = ["edited"]
    };

    private ServiceProvider CreateServices()
    {
        var database = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<CafedebugContext>(options => options.UseInMemoryDatabase(database));
        services.AddSingleton<TimeProvider>(_clock);
        services.AddHybridCache();
        services.AddSingleton<ICacheService, HybridCacheService>();
        services.AddScoped<IEpisodeRepository, EpisodeRepository>();
        services.AddScoped<ICategoryRepository, CategoryRepository>();
        services.AddScoped<EpisodeService>();
        return services.BuildServiceProvider();
    }

    private Episode CreateEpisode(int number, EpisodeStatus status, DateTime publishedAt)
    {
        var episode = new Episode($"Episode {number}", "Description", "Summary", "https://example.com",
            "https://example.com/image.jpg", [], publishedAt, status, number, 1, _clock);
        episode.SetCategory(new Category("Interviews"));
        episode.UpdateMetadata(EpisodeSlug.Create($"episode-{number}").Value, "https://example.com/audio.mp3",
            120);
        episode.ReplaceGuests([1], new Dictionary<int, bool> { [1] = false });
        return episode;
    }
}
