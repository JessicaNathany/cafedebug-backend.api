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
