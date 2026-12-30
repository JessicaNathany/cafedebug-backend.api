using cafedebug.backend.api.test.Shared;
using cafedebug.backend.api.test.Shared.Mocks.Podcasts;
using cafedebug.backend.api.test.Shared.Setups.Podcasts;
using cafedebug.backend.api.test.Shared.Verifications.Podcasts;
using cafedebug.backend.application.Podcasts.Services;
using cafedebug.backend.application.Common.Interfaces;
using cafedebug_backend.domain.Podcasts;
using cafedebug_backend.domain.Podcasts.Repositories;
using cafedebug_backend.domain.Shared.Errors;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Application.Podcasts.Services;

[Collection("PodcastTests")]
public class EpisodeServiceTest : BaseTest
{
    private readonly EpisodeService _episodeService;
    
    private readonly EpisodeTestDataMock _episodeTestDataMock;
    private readonly CategoryTestDataMock _categoryTestDataMock;
    private readonly EpisodeRepositoryMockSetup _episodeRepositoryMockSetup;
    private readonly CategoryRepositoryMockSetup _categoryRepositoryMockSetup;
    private readonly EpisodeRepositoryVerifications _episodeRepositoryVerifications;
    private readonly CategoryRepositoryVerifications _categoryRepositoryVerifications;
    private readonly Mock<ICacheService> _cacheServiceMock;
    private readonly FakeTimeProvider _timeProvider;

    public EpisodeServiceTest()
    {
        _episodeTestDataMock = new EpisodeTestDataMock(Fixture);
        _categoryTestDataMock = new CategoryTestDataMock(Fixture);
        
        var episodeRepository = new Mock<IEpisodeRepository>();
        var categoryRepository = new Mock<ICategoryRepository>();
        _cacheServiceMock = new Mock<ICacheService>();
        _timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        
        _episodeService = new EpisodeService(episodeRepository.Object, categoryRepository.Object, _cacheServiceMock.Object,
            _timeProvider, Mock.Of<IServiceScopeFactory>(), NullLogger<EpisodeService>.Instance);
        _categoryRepositoryVerifications = new CategoryRepositoryVerifications(categoryRepository);
        _episodeRepositoryVerifications = new EpisodeRepositoryVerifications(episodeRepository);
        _episodeRepositoryMockSetup = new EpisodeRepositoryMockSetup(episodeRepository);
        _categoryRepositoryMockSetup = new CategoryRepositoryMockSetup(categoryRepository);
    }

    [Fact]
    public void Status_WhenClockAdvances_UsesInjectedTimeProvider()
    {
        // Arrange
        var episode = new Episode(
            "Episode",
            "Description",
            "Short description",
            "https://example.test/episode",
            "https://example.test/episode.png",
            [],
            _timeProvider.GetLocalNow().DateTime.AddHours(1),
            EpisodeStatus.Published,
            1,
            1,
            false,
            _timeProvider);

        // Act
        var statusBeforePublication = episode.Status;
        _timeProvider.Advance(TimeSpan.FromHours(2));
        var statusAfterPublication = episode.Status;

        // Assert
        statusBeforePublication.ShouldBe(EpisodeStatus.Scheduled);
        statusAfterPublication.ShouldBe(EpisodeStatus.Published);
    }

    [Fact]
    public async Task CreateAsync_WithValidRequest_ReturnsSuccessResult()
    {
        // Arrange
        var category = _categoryTestDataMock.CreateCategory(1001);
        var request = _episodeTestDataMock.CreateEpisodeRequest(category.Id) with
        {
            Title = "Café Debug", Number = 42,
            PublishedAt = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Local)
        };

        _episodeRepositoryMockSetup.EpisodeDoesNotExist();
        _categoryRepositoryMockSetup.CategoryExists(category);

        Episode? savedEpisode = null;
        _episodeRepositoryMockSetup.EpisodeSave(e => savedEpisode = e);

        // Act
        var result = await _episodeService.CreateAsync(request);

        // Assert
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();

        var response = result.Value;
        response.Version.ShouldBe(1L);
        response.Slug.ShouldBe("cafe-debug-42");
        response.Url.ShouldBe("https://example.com/audio.mp3");
        response.PublishedAt.ShouldBe(request.PublishedAt.ToUniversalTime());
        response.PublishedAt.Kind.ShouldBe(DateTimeKind.Utc);
        response.Title.ShouldBe(request.Title);
        response.Category.Id.ShouldBe(category.Id);

        savedEpisode.ShouldNotBeNull();

        _categoryRepositoryVerifications.VerifyCategoryRetrieved(category.Id, Times.Once());
        _episodeRepositoryVerifications.VerifyEpisodeSaved(Times.Once());
    }

    [Fact]
    public async Task CreateAsync_WhenCategoryDoesNotExist_ReturnsResourceNotFoundError()
    {
        // Arrange
        var request = _episodeTestDataMock.CreateEpisodeRequest(categoryId: 9999);

        _episodeRepositoryMockSetup.EpisodeDoesNotExist();
        _categoryRepositoryMockSetup.CategoryDoesNotExist(request.CategoryId);

        // Act
        var result = await _episodeService.CreateAsync(request);

        // Assert
        result.IsSuccess.ShouldBeFalse();
        result.Error.Code.ShouldBe(nameof(ErrorType.ResourceNotFound));

        _categoryRepositoryVerifications.VerifyCategoryRetrieved(request.CategoryId, Times.Once());
        _episodeRepositoryVerifications.VerifyEpisodeSaved(Times.Never());
    }

    [Fact]
    public async Task CreateAsync_WhenSaveThrowsException_PropagatesException()
    {
        // Arrange
        var category = _categoryTestDataMock.CreateCategory(id: 2002);
        var request = _episodeTestDataMock.CreateEpisodeRequest(categoryId: category.Id);
        var expectedException = new InvalidOperationException("DB down");

        _episodeRepositoryMockSetup.EpisodeDoesNotExist();
        _categoryRepositoryMockSetup.CategoryExists(category);
        _episodeRepositoryMockSetup.EpisodeSaveThrows(expectedException);

        // Act
        var act = async () => await _episodeService.CreateAsync(request);

        // Assert
        (await act.ShouldThrowAsync<InvalidOperationException>()).Message.ShouldBe("DB down");

        _categoryRepositoryVerifications.VerifyCategoryRetrieved(category.Id, Times.Once());
        _episodeRepositoryVerifications.VerifyEpisodeSaved(Times.Once());
    }

    [Fact]
    public async Task CreateAsync_WhenEpisodeTitleAlreadyExists_ReturnsExistingRegisterError()
    {
        // Arrange
        var request = _episodeTestDataMock.CreateEpisodeRequest();
        _episodeRepositoryMockSetup.EpisodeExists();

        // Act
        var result = await _episodeService.CreateAsync(request);

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(nameof(ErrorType.ExistingRegister));

        _episodeRepositoryVerifications.VerifyEpisodeExistenceChecked(Times.Once());
        _categoryRepositoryVerifications.VerifyCategoryRetrieved(It.IsAny<int>(), Times.Never());
        _episodeRepositoryVerifications.VerifyEpisodeSaved(Times.Never());
    }
    
    [Fact]
    public async Task UpdateAsync_WithValidRequest_ReturnsSuccessResult()
    {
        // Arrange
        const int episodeId = 223;
        var episode = _episodeTestDataMock.CreateEpisode(episodeId);
        var category = _categoryTestDataMock.CreateCategory(1001);
        var request = _episodeTestDataMock.CreateUpdateRequest(category.Id);

        _episodeRepositoryMockSetup.GetEpisodeById(episode);
        _categoryRepositoryMockSetup.CategoryExists(category);
        
        _episodeRepositoryMockSetup.EpisodeUpdate();

        // Act
        var result = await _episodeService.UpdateAsync(episodeId, request);

        // Assert
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();

        var response = result.Value;
        response.Version.ShouldBe(2L);
        response.Title.ShouldBe(request.Title);
        response.Category.Id.ShouldBe(category.Id);

        _episodeRepositoryVerifications.VerifyEpisodeRetrieved(episodeId, Times.Once());
        _categoryRepositoryVerifications.VerifyCategoryRetrieved(category.Id, Times.Once());
        _episodeRepositoryVerifications.VerifyEpisodeUpdated(Times.Once());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UpdateAsync_WhenEvictionFails_RetriesOnlyEvictionAndReturnsCommittedEdit(bool recovers)
    {
        // Arrange
        var episode = _episodeTestDataMock.CreateEpisode(223);
        var request = _episodeTestDataMock.CreateUpdateRequest(episode.CategoryId);
        _episodeRepositoryMockSetup.GetEpisodeById(episode);
        _categoryRepositoryMockSetup.CategoryExists(episode.Category);
        _episodeRepositoryMockSetup.EpisodeUpdate();
        var attempts = 0;
        _cacheServiceMock.Setup(cache => cache.RemoveByTagAsync("episodes", It.IsAny<CancellationToken>()))
            .Returns(() => ++attempts == 1 || !recovers
                ? Task.FromException(new InvalidOperationException("Cache unavailable"))
                : Task.CompletedTask);

        // Act
        var saved = await _episodeService.UpdateAsync(episode.Id, request);

        // Assert
        saved.Value.Version.ShouldBe(2L);
        saved.Value.Title.ShouldBe(request.Title);
        attempts.ShouldBe(2);
        _episodeRepositoryVerifications.VerifyEpisodeUpdated(Times.Once());
    }

    [Fact]
    public async Task UpdateAsync_WhenFormIsStale_PreservesWinningEditAndCache()
    {
        // Arrange
        var episode = _episodeTestDataMock.CreateEpisode(223);
        var request = _episodeTestDataMock.CreateUpdateRequest(episode.CategoryId);
        _episodeRepositoryMockSetup.GetEpisodeById(episode);
        _categoryRepositoryMockSetup.CategoryExists(episode.Category);
        _episodeRepositoryMockSetup.EpisodeUpdate();
        await _episodeService.UpdateAsync(episode.Id, request);
        _cacheServiceMock.Invocations.Clear();

        // Act
        var result = await _episodeService.UpdateAsync(episode.Id,
            request with { Title = "Older form" });

        // Assert
        result.Error.Code.ShouldBe("Episode.VersionConflict");
        episode.Title.ShouldBe(request.Title);
        _episodeRepositoryVerifications.VerifyEpisodeUpdated(Times.Once());
        _cacheServiceMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task UpdateAsync_WhenEpisodeNotFound_ReturnsResourceNotFoundError()
    {
        // Arrange
        const int episodeId = 9999;
        var request = _episodeTestDataMock.CreateUpdateRequest();
        
        _episodeRepositoryMockSetup.GetEpisodeByIdNotFound(episodeId);
        
        // Act
        var result = await _episodeService.UpdateAsync(episodeId, request);
        
        // Assert
        result.IsSuccess.ShouldBeFalse();
        result.Error.Code.ShouldBe(nameof(ErrorType.ResourceNotFound));
    }

    [Fact]
    public async Task UpdateAsync_WhenCategoryNotFound_ReturnsResourceNotFoundError()
    {
        // Arrange
        const int episodeId = 223;
        const int categoryId = 9999;
        var episode = _episodeTestDataMock.CreateEpisode(episodeId);
        var request = _episodeTestDataMock.CreateUpdateRequest(categoryId);

        _episodeRepositoryMockSetup.GetEpisodeById(episode);
        _categoryRepositoryMockSetup.CategoryDoesNotExist(categoryId);
        
        // Act
        var result = await _episodeService.UpdateAsync(episodeId, request);
        
        // Assert
        result.IsSuccess.ShouldBeFalse();
        result.Error.Code.ShouldBe(nameof(ErrorType.ResourceNotFound));
        
        _episodeRepositoryVerifications.VerifyEpisodeRetrieved(episodeId, Times.Once());
        _categoryRepositoryVerifications.VerifyCategoryRetrieved(categoryId, Times.Once());
        _episodeRepositoryVerifications.VerifyEpisodeUpdated(Times.Never());
    }

    [Fact]
    public async Task DeleteAsync_WithValidRequest_ReturnsSuccessResult()
    {
        // Arrange
        const int episodeId = 223;
        var episode = _episodeTestDataMock.CreateEpisode(episodeId);
        
        _episodeRepositoryMockSetup.GetEpisodeById(episode);
        _episodeRepositoryMockSetup.EpisodeDelete();
        
        // Act
        var result = await _episodeService.DeleteAsync(episodeId, episode.Version);
        
        // Assert
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        
        _episodeRepositoryVerifications.VerifyEpisodeRetrieved(episodeId, Times.Once());
        _episodeRepositoryVerifications.VerifyEpisodeDeleted(episode, Times.Once());
    }

    [Fact]
    public async Task DeleteAsync_WhenEpisodeNotFound_ReturnsResourceNotFoundError()
    {
        // Arrange
        const int episodeId = 9999;
        
        _episodeRepositoryMockSetup.GetEpisodeByIdNotFound(episodeId);
        
        // Act
        var result = await _episodeService.DeleteAsync(episodeId, 1);
        
        // Assert
        result.IsSuccess.ShouldBeFalse();
        result.Error.Code.ShouldBe(nameof(ErrorType.ResourceNotFound));
    }

    [Fact]
    public async Task GetAllAsync_WithValidRequest_ReturnsSuccessResult()
    {
        // Arrange
        var request = _episodeTestDataMock.CreatePageRequest();
        var pagedResult = _episodeTestDataMock.CreateEpisodePagedResult(request.Page, request.PageSize, request.SortBy, request.Descending);

        _episodeRepositoryMockSetup.EpisodeGetPageList(pagedResult, request);
        
        // Act
        var result = await _episodeService.GetAllAsync(request);
        
        // Assert
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldNotBeNull();
        result.Value.Items.ShouldNotBeNull();
        result.Value.Items.Count.ShouldBe(pagedResult.TotalCount);
        result.Value.Page.ShouldBe(request.Page);
        result.Value.PageSize.ShouldBe(request.PageSize);
        result.Value.SortBy.ShouldBe(request.SortBy);
        result.Value.Descending.ShouldBe(request.Descending);
        
        _episodeRepositoryVerifications.VerifyEpisodePageListRetrieved(request.Search, request.Page, request.PageSize, request.SortBy, request.Descending, Times.Once());
    }

    [Fact]
    public async Task GetAllAsync_WhenEpisodeIsEmpty_ReturnsSuccessResult()
    {
        // Arrange
        var request = _episodeTestDataMock.CreatePageRequest();
        var pagedResult = _episodeTestDataMock.CreateEpisodePagedResult(request.Page, request.PageSize, request.SortBy, request.Descending, 0);
        
        _episodeRepositoryMockSetup.EpisodeGetPageList(pagedResult, request);
        
        // Act
        var result = await _episodeService.GetAllAsync(request);
        
        // Assert
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldNotBeNull();
        result.Value.Items.ShouldBeEmpty();
        result.Value.Page.ShouldBe(request.Page);
        result.Value.PageSize.ShouldBe(request.PageSize);
        result.Value.SortBy.ShouldBe(request.SortBy);
        result.Value.Descending.ShouldBe(request.Descending);
        
        _episodeRepositoryVerifications.VerifyEpisodePageListRetrieved(request.Search, request.Page, request.PageSize, request.SortBy, request.Descending, Times.Once());
    }

    [Fact]
    public async Task GetByIdAsync_WithValidRequest_ReturnsSuccessResult()
    {
        // Arrange
        const int episodeId = 223;
        var episode = _episodeTestDataMock.CreateEpisode(episodeId);
        
        _episodeRepositoryMockSetup.GetEpisodeById(episode);
        
        // Act
        var result = await _episodeService.GetByIdAsync(episodeId);
        
        // Assert
        result.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldNotBeNull();
        
        _episodeRepositoryVerifications.VerifyEpisodeRetrieved(episodeId, Times.Once());
    }

    [Fact]
    public async Task GetByIdAsync_WhenPublishedDateIsInFuture_ReturnsScheduledStatus()
    {
        // Arrange
        const int episodeId = 223;
        var category = _categoryTestDataMock.CreateCategory(1001);
        var episode = new Episode(
            "Episode title",
            "Episode description",
            "Episode short description",
            "https://cafedebug.example/episode",
            "https://cafedebug.example/image.png",
            new List<string> { "podcast" },
            DateTime.UtcNow.AddHours(3),
            EpisodeStatus.Published,
            1,
            category.Id,
            false);

        episode.Id = episodeId;
        episode.SetCategory(category);

        _episodeRepositoryMockSetup.GetEpisodeById(episode);

        // Act
        var result = await _episodeService.GetByIdAsync(episodeId);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.Status.ShouldBe(EpisodeStatus.Scheduled.Value);

        _episodeRepositoryVerifications.VerifyEpisodeRetrieved(episodeId, Times.Once());
    }

    [Fact]
    public async Task GetByIdAsync_WhenStatusIsDraft_KeepsDraftStatus()
    {
        // Arrange
        const int episodeId = 223;
        var category = _categoryTestDataMock.CreateCategory(1001);
        var episode = new Episode(
            "Episode title",
            "Episode description",
            "Episode short description",
            "https://cafedebug.example/episode",
            "https://cafedebug.example/image.png",
            new List<string> { "podcast" },
            DateTime.Now.AddHours(-3),
            EpisodeStatus.Draft,
            1,
            category.Id,
            false);

        episode.Id = episodeId;
        episode.SetCategory(category);

        _episodeRepositoryMockSetup.GetEpisodeById(episode);

        // Act
        var result = await _episodeService.GetByIdAsync(episodeId);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.Status.ShouldBe(EpisodeStatus.Draft.Value);

        _episodeRepositoryVerifications.VerifyEpisodeRetrieved(episodeId, Times.Once());
    }

    [Fact]
    public async Task GetByIdAsync_WhenEpisodeNotFound_ReturnsResourceNotFoundError()
    {
        // Arrange
        const int episodeId = 9999;
        
        _episodeRepositoryMockSetup.GetEpisodeByIdNotFound(episodeId);
        
        // Act
        var result = await _episodeService.GetByIdAsync(episodeId);
        
        // Assert
        result.IsSuccess.ShouldBeFalse();
        result.Error.Code.ShouldBe(nameof(ErrorType.ResourceNotFound));
        
        _episodeRepositoryVerifications.VerifyEpisodeRetrieved(episodeId, Times.Once());
    }
}
