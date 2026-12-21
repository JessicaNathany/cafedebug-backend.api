using cafedebug.backend.api.test.Shared;
using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug.backend.application.Podcasts.DTOs.Responses;
using cafedebug.backend.application.Podcasts.Services;
using cafedebug.backend.application.Common.Interfaces;
using cafedebug_backend.domain.Podcasts;
using cafedebug_backend.domain.Podcasts.Errors;
using cafedebug_backend.domain.Podcasts.Repositories;
using cafedebug_backend.infrastructure.Caching;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Application.Podcasts.Services;

[Collection("PodcastTests")]
public class EpisodeServicePublicTests : BaseTest, IDisposable
{
    private readonly Mock<IEpisodeRepository> _episodeRepositoryMock;
    private readonly Mock<ICategoryRepository> _categoryRepositoryMock;
    private readonly ServiceProvider _services;
    private readonly ICacheService _cacheService;
    private readonly FakeTimeProvider _timeProvider;
    private readonly EpisodeService _episodeService;

    public EpisodeServicePublicTests()
    {
        _episodeRepositoryMock = new Mock<IEpisodeRepository>();
        _categoryRepositoryMock = new Mock<ICategoryRepository>();
        _timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHybridCache();
        services.AddScoped(_ => _episodeRepositoryMock.Object);
        services.AddSingleton<ICacheService, HybridCacheService>();
        _services = services.BuildServiceProvider();
        _cacheService = _services.GetRequiredService<ICacheService>();

        _episodeService = new EpisodeService(
            _episodeRepositoryMock.Object,
            _categoryRepositoryMock.Object,
            _cacheService,
            _timeProvider,
            _services.GetRequiredService<IServiceScopeFactory>(),
            _services.GetRequiredService<ILogger<EpisodeService>>());
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public async Task GetPublicEpisodesAsync_ReleaseDuringLoad_DiscardsExpiredPage()
    {
        var deadline = _timeProvider.GetUtcNow().UtcDateTime.AddSeconds(1);
        var request = new PublicEpisodePageRequest { GuestId = 7, Page = 2 };
        var attempts = 0;
        _episodeRepositoryMock.Setup(r => r.GetPublicEpisodesAsync(null, null, 2, 6, "publishedAt", true, 7,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                if (++attempts == 1)
                {
                    _timeProvider.Advance(TimeSpan.FromSeconds(1));
                    return (Array.Empty<EpisodeWithGuests>(), 0, (DateTime?)deadline);
                }
                return (Array.Empty<EpisodeWithGuests>(), 1, (DateTime?)null);
            });

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var result = await _episodeService.GetPublicEpisodesAsync(request, timeout.Token);

        result.Value.TotalCount.ShouldBe(1);
        result.Value.NextReleaseUtc.ShouldBeNull();
        attempts.ShouldBe(2);
    }

    [Fact]
    public async Task GetPublicEpisodesAsync_WhenEpisodesFound_ReturnsMappedListResponse()
    {
        // Arrange
        var request = new PublicEpisodePageRequest
        {
            Page = 1,
            PageSize = 6,
            Category = "carreira",
            Search = "entrevista"
        };

        var category = new Category("Carreira", "carreira");
        var slug = EpisodeSlug.Create("entrevista-tecnica-2026").Value;
        var guest = Guest.Create(new("Ana Silva", "https://media.example.com/guests/ana.jpg")).Value;

        var episode = new Episode(
            "Como passar numa entrevista técnica em 2026",
            "Descrição completa da entrevista técnica",
            "Uma conversa sobre preparação e prática",
            "https://example.com/episodes/142",
            "https://media.example.com/episodes/142.jpg",
            ["carreira", "tech"],
            new DateTime(2025, 10, 15, 0, 0, 0, DateTimeKind.Utc),
            EpisodeStatus.Published,
            142,
            1,
            _timeProvider);

        episode.SetSlug(slug);
        episode.SetDuration(3120);
        episode.SetAudioUrl("https://media.example.com/episodes/142.mp3");
        episode.SetCategory(category);

        var episodesList = new List<EpisodeWithGuests> { new(episode, [guest]) };
        _episodeRepositoryMock
            .Setup(r => r.GetPublicEpisodesAsync(
                request.Category,
                request.Search,
                request.Page,
                request.PageSize,
                request.SortBy,
                request.Descending,
                request.GuestId,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((episodesList, 1, (DateTime?)null));

        // Act
        var result = await _episodeService.GetPublicEpisodesAsync(request);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldNotBeNull();
        result.Value.TotalCount.ShouldBe(1);
        result.Value.PageCount.ShouldBe(1);
        result.Value.Items.Count.ShouldBe(1);

        var item = result.Value.Items[0];
        item.Slug.ShouldBe("entrevista-tecnica-2026");
        item.Number.ShouldBe(142);
        item.Title.ShouldBe("Como passar numa entrevista técnica em 2026");
        item.ShortDescription.ShouldBe("Uma conversa sobre preparação e prática");
        item.PublishedAt.ShouldBe("2025-10-15");
        item.DurationSeconds.ShouldBe(3120);
        item.AudioUrl.ShouldBe("https://media.example.com/episodes/142.mp3");
        item.ImageUrl.ShouldBe("https://media.example.com/episodes/142.jpg");
        item.Category.Key.ShouldBe("carreira");
        item.Category.Name.ShouldBe("Carreira");
        item.Guests.Count.ShouldBe(1);
        item.Guests.Single().Name.ShouldBe("Ana Silva");
        item.Guests.Single().ProfilePhotoUrl.ShouldBe("https://media.example.com/guests/ana.jpg");
    }

    [Fact]
    public async Task GetPublicEpisodeBySlugAsync_WhenSlugExistsAndPublished_ReturnsEpisodeDto()
    {
        // Arrange
        var category = new Category("Carreira", "carreira");
        var slug = EpisodeSlug.Create("entrevista-tecnica-2026").Value;
        var guest = Guest.Create(new("Ana Silva", "https://media.example.com/guests/ana.jpg")).Value;

        var episode = new Episode(
            "Como passar numa entrevista técnica em 2026",
            "Descrição completa do episódio",
            "Resumo",
            "https://example.com/episodes/142",
            "https://media.example.com/episodes/142.jpg",
            new List<string> { "entrevista", "carreira" },
            new DateTime(2025, 10, 15, 0, 0, 0, DateTimeKind.Utc),
            EpisodeStatus.Published,
            142,
            1,
            _timeProvider);

        episode.UpdateMetadata(slug, "https://media.example.com/episodes/142.mp3", 3120);
        episode.SetCategory(category);

        _episodeRepositoryMock
            .Setup(r => r.GetBySlugAsync("entrevista-tecnica-2026", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EpisodeWithGuests(episode, [guest]));

        // Act
        var result = await _episodeService.GetPublicEpisodeBySlugAsync("entrevista-tecnica-2026");

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldNotBeNull();
        result.Value.ShouldBeOfType<PublicEpisodeDetailResponse>();
        result.Value.Slug.ShouldBe("entrevista-tecnica-2026");
        result.Value.Number.ShouldBe(142);
        result.Value.Title.ShouldBe("Como passar numa entrevista técnica em 2026");
        result.Value.Description.ShouldBe("Descrição completa do episódio");
        result.Value.ShortDescription.ShouldBe("Resumo");
        result.Value.DurationSeconds.ShouldBe(3120);
        result.Value.AudioUrl.ShouldBe("https://media.example.com/episodes/142.mp3");
        result.Value.ImageUrl.ShouldBe("https://media.example.com/episodes/142.jpg");
        result.Value.Category.Key.ShouldBe("carreira");
        result.Value.Guests.Count.ShouldBe(1);
        result.Value.Guests.Single().Name.ShouldBe("Ana Silva");
        result.Value.Tags.ShouldNotBeNull();
        result.Value.Tags.ShouldContain("entrevista");

        var cached = await _cacheService.GetAsync<PublicEpisodeDetailResponse>("public_panel_v1_slug_entrevista-tecnica-2026");
        cached.ShouldNotBeNull().Slug.ShouldBe(result.Value.Slug);
    }

    [Fact]
    public async Task GetPublicEpisodeBySlugAsync_WhenCached_ReturnsFromCacheWithoutQueryingRepository()
    {
        // Arrange
        var cached = new PublicEpisodeDetailResponse
        {
            Slug = "cached-slug",
            Number = 10,
            Title = "Cached Title",
            Description = "Cached Description"
        };

        await _cacheService.SetAsync("public_panel_v1_slug_cached-slug", cached);

        // Act
        var result = await _episodeService.GetPublicEpisodeBySlugAsync("cached-slug");

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.Slug.ShouldBe(cached.Slug);
        result.Value.Title.ShouldBe(cached.Title);
        result.Value.Guests.ShouldBeEmpty();
        _episodeRepositoryMock.Verify(r => r.GetBySlugAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetPublicEpisodeBySlugAsync_WhenPublicationTimeArrives_ResolvesPreviouslyMissingSlug()
    {
        // Arrange
        const string slug = "scheduled-episode";
        var publishedAt = _timeProvider.GetUtcNow().UtcDateTime.AddMinutes(1);
        var episode = new Episode("Episode", "Description", "Summary", "https://example.com",
            "https://example.com/image.jpg", null, publishedAt, EpisodeStatus.Scheduled, 1, 1, _timeProvider);
        episode.SetSlug(EpisodeSlug.Create(slug).Value);

        _episodeRepositoryMock
            .Setup(r => r.GetBySlugAsync(slug, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => publishedAt <= _timeProvider.GetUtcNow().UtcDateTime ? new EpisodeWithGuests(episode, []) : null);

        // Act
        var missing = await _episodeService.GetPublicEpisodeBySlugAsync(slug);
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        var published = await _episodeService.GetPublicEpisodeBySlugAsync(slug);

        // Assert
        missing.IsFailure.ShouldBeTrue();
        missing.Error.ShouldBe(EpisodeError.NotFoundBySlug(slug));
        published.IsSuccess.ShouldBeTrue();
        published.Value.Slug.ShouldBe(slug);
    }

    [Fact]
    public async Task GetPublicEpisodeBySlugAsync_WhenFirstCallerCancels_SharesLookupWithWaitingCallers()
    {
        // Arrange
        const string slug = "concurrent-episode";
        var episode = new Episode("Episode", "Description", "Summary", "https://example.com",
            "https://example.com/image.jpg", null, _timeProvider.GetUtcNow().UtcDateTime,
            EpisodeStatus.Published, 1, 1, _timeProvider);
        episode.SetSlug(EpisodeSlug.Create(slug).Value);

        using var firstCaller = new CancellationTokenSource();
        var lookupStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseLookup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _episodeRepositoryMock
            .Setup(repo => repo.GetBySlugAsync(slug, It.IsAny<CancellationToken>()))
            .Returns(async (string _, CancellationToken ct) =>
            {
                lookupStarted.TrySetResult();
                await releaseLookup.Task.WaitAsync(ct);
                return new EpisodeWithGuests(episode, []);
            });

        // Act
        var firstRequest = _episodeService.GetPublicEpisodeBySlugAsync(slug, firstCaller.Token);
        await lookupStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var requests = Enumerable.Range(0, 8)
            .Select(_ => _episodeService.GetPublicEpisodeBySlugAsync(slug))
            .ToArray();
        firstCaller.Cancel();
        releaseLookup.SetResult();
        var results = await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(5));
        var warm = await _episodeService.GetPublicEpisodeBySlugAsync(slug);

        // Assert
        await Should.ThrowAsync<OperationCanceledException>(async () => await firstRequest.WaitAsync(TimeSpan.FromSeconds(5)));
        results.ShouldAllBe(result => result.IsSuccess && result.Value.Slug == slug);
        warm.IsSuccess.ShouldBeTrue();
        _episodeRepositoryMock.Verify(repo => repo.GetBySlugAsync(slug, It.IsAny<CancellationToken>()), Times.Once);

        await _cacheService.RemoveByTagAsync("episodes");
        var refreshed = await _episodeService.GetPublicEpisodeBySlugAsync(slug);

        refreshed.IsSuccess.ShouldBeTrue();
        _episodeRepositoryMock.Verify(repo => repo.GetBySlugAsync(slug, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task GetPublicEpisodeSlugByIdAsync_WhenSlugIsMissing_ReturnsNotFound()
    {
        // Arrange
        var episode = new Episode("Episode", "Description", "Summary", "https://example.com",
            "https://example.com/image.jpg", null, _timeProvider.GetUtcNow().UtcDateTime,
            EpisodeStatus.Published, 1, 1, _timeProvider);

        _episodeRepositoryMock
            .Setup(repo => repo.GetPublicByIdAsync(1, CancellationToken.None))
            .ReturnsAsync(episode);

        // Act
        var result = await _episodeService.GetPublicEpisodeSlugByIdAsync(1);

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBe(EpisodeError.NotFound(1));
    }

    [Theory]
    [InlineData(null, 120)]
    [InlineData("https://example.com/audio.mp3", null)]
    [InlineData("invalid", 120)]
    [InlineData("https://example.com/audio.mp3", 0)]
    public async Task CreateAsync_WhenAudioMetadataIsInvalid_DoesNotSave(string? audioUrl, int? duration)
    {
        // Arrange
        var request = new EpisodeRequest
        {
            Title = "Episode",
            Status = "draft",
            CategoryId = 1,
            AudioUrl = audioUrl,
            DurationSeconds = duration
        };
        _categoryRepositoryMock.Setup(repo => repo.GetByIdAsync(1)).ReturnsAsync(new Category("Podcasts"));

        // Act
        var result = await _episodeService.CreateAsync(request);

        // Assert
        result.IsFailure.ShouldBeTrue();
        _episodeRepositoryMock.Verify(repo => repo.SaveAsync(It.IsAny<Episode>()), Times.Never);
    }

    [Fact]
    public async Task CreateAsync_EvictsEpisodesCacheTag()
    {
        // Arrange
        var category = new Category("Carreira", "carreira");
        var request = new EpisodeRequest
        {
            Title = "New Episode",
            Description = "Long description",
            ShortDescription = "Short description",
            Url = "https://example.com/audio.mp3",
            ImageUrl = "https://example.com/image.jpg",
            PublishedAt = DateTime.UtcNow,
            Status = "published",
            Number = 1,
            CategoryId = 1,
            Slug = "new-episode",
            AudioUrl = "https://example.com/direct.mp3",
            DurationSeconds = 123,
            GuestIds = []
        };

        _categoryRepositoryMock.Setup(c => c.GetByIdAsync(1)).ReturnsAsync(category);
        _episodeRepositoryMock.Setup(e => e.AnyAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Episode, bool>>>())).ReturnsAsync(false);
        await _cacheService.SetAsync("old-catalog", "cached", tags: ["episodes"]);

        // Act
        var result = await _episodeService.CreateAsync(request);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.Slug.ShouldBe("new-episode");
        result.Value.AudioUrl.ShouldBe("https://example.com/direct.mp3");
        result.Value.DurationSeconds.ShouldBe(123);
        result.Value.Guests.ShouldBeEmpty();
        (await _cacheService.GetAsync<string>("old-catalog")).ShouldBeNull();
    }
}
