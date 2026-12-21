using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug.backend.application.Podcasts.DTOs.Responses;
using cafedebug.backend.application.Podcasts.Interfaces.Episodes;
using cafedebug_backend.api.Controllers.Public;
using cafedebug_backend.domain.Podcasts.Errors;
using cafedebug_backend.domain.Shared;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Api.Controllers.Public;

public class EpisodesControllerTests
{
    private readonly Mock<IEpisodeService> _episodeServiceMock;
    private readonly EpisodesController _controller;

    public EpisodesControllerTests()
    {
        _episodeServiceMock = new Mock<IEpisodeService>();
        _controller = new EpisodesController(_episodeServiceMock.Object, TimeProvider.System)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            }
        };
    }

    [Fact]
    public async Task GetAllAsync_WhenCalled_ReturnsOkWithResponseAndCacheHeaders()
    {
        // Arrange
        var request = new PublicEpisodePageRequest();
        var listResponse = new PublicEpisodeListResponse
        {
            Page = 1,
            PageSize = 6,
            PageCount = 1,
            TotalCount = 1,
            Items =
            [
                new PublicEpisodeItemResponse
                {
                    Slug = "entrevista-tecnica-2026",
                    Number = 142,
                    Title = "Como passar numa entrevista técnica em 2026"
                }
            ]
        };

        _episodeServiceMock
            .Setup(s => s.GetPublicEpisodesAsync(request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(listResponse));

        // Act
        var actionResult = await _controller.GetAllAsync(request, CancellationToken.None);

        // Assert
        _controller.Response.Headers.CacheControl.ToString().ShouldContain("max-age=120");
        actionResult.ShouldNotBeNull();
        actionResult.Value.ShouldNotBeNull();
        actionResult.Value.IsSuccess.ShouldBeTrue();
        actionResult.Value.Value.Items.Count.ShouldBe(1);
        actionResult.Value.Value.Items[0].Slug.ShouldBe("entrevista-tecnica-2026");
    }

    [Fact]
    public async Task GetByIdentifierAsync_WhenNumericIdProvidedAndExists_Returns301RedirectToCanonicalSlug()
    {
        // Arrange
        _episodeServiceMock
            .Setup(s => s.GetPublicEpisodeSlugByIdAsync(142, CancellationToken.None))
            .ReturnsAsync(Result.Success("entrevista-tecnica-2026"));

        // Act
        var result = await _controller.GetByIdentifierAsync("142", CancellationToken.None);

        // Assert
        var redirectResult = result.Result.ShouldBeOfType<RedirectResult>();
        redirectResult.Permanent.ShouldBeTrue();
        redirectResult.Url.ShouldBe("/api/v1/public/episodes/entrevista-tecnica-2026");
    }

    [Fact]
    public async Task GetByIdentifierAsync_WhenNumericIdDoesNotExist_ReturnsNotFound()
    {
        // Arrange
        _episodeServiceMock
            .Setup(s => s.GetPublicEpisodeSlugByIdAsync(999, CancellationToken.None))
            .ReturnsAsync(Result.Failure<string>(EpisodeError.NotFound(999)));

        // Act
        var result = await _controller.GetByIdentifierAsync("999", CancellationToken.None);

        // Assert
        result.Value.ShouldNotBeNull().IsFailure.ShouldBeTrue();
        result.Value.Error.ShouldBe(EpisodeError.NotFound(999));
        _controller.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
    }

    [Fact]
    public async Task GetByIdentifierAsync_WhenSlugExists_ReturnsOkWithDetailsAndCacheHeaders()
    {
        // Arrange
        var detailResponse = new PublicEpisodeDetailResponse
        {
            Slug = "entrevista-tecnica-2026",
            Number = 142,
            Title = "Como passar numa entrevista técnica em 2026",
            Description = "Full description of episode 142",
            ShortDescription = "Short description",
            Url = "https://cafedebug.com/episodes/142",
            ImageUrl = "https://cafedebug.com/images/142.png",
            AudioUrl = "https://audio.cafedebug.com/142.mp3",
            DurationSeconds = 3120,
            PublishedAt = "2026-01-15",
            Tags = ["interview", "career"],
            Category = new PublicCategoryResponse("carreira", "Carreira"),
            Guests = [new PublicGuestDetail(1, "Jane Doe", "https://avatar.url/jane.png", null, null, null, null, null)]
        };

        _episodeServiceMock
            .Setup(s => s.GetPublicEpisodeBySlugAsync("entrevista-tecnica-2026", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(detailResponse));

        // Act
        var result = await _controller.GetByIdentifierAsync("entrevista-tecnica-2026", CancellationToken.None);

        // Assert
        _controller.Response.Headers.CacheControl.ToString().ShouldContain("max-age=300");
        result.Value.ShouldNotBeNull();
        result.Value.IsSuccess.ShouldBeTrue();
        result.Value.Value.Slug.ShouldBe("entrevista-tecnica-2026");
        result.Value.Value.Description.ShouldBe("Full description of episode 142");
        result.Value.Value.Tags.ShouldContain("interview");
    }

    [Fact]
    public async Task GetByIdentifierAsync_WhenSlugDoesNotExist_ReturnsNotFound()
    {
        // Arrange
        _episodeServiceMock
            .Setup(s => s.GetPublicEpisodeBySlugAsync("non-existent-slug", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure<PublicEpisodeDetailResponse>(EpisodeError.NotFoundBySlug("non-existent-slug")));

        // Act
        var result = await _controller.GetByIdentifierAsync("non-existent-slug", CancellationToken.None);

        // Assert
        result.Value.ShouldNotBeNull().IsFailure.ShouldBeTrue();
        result.Value.Error.ShouldBe(EpisodeError.NotFoundBySlug("non-existent-slug"));
        _controller.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
    }
}
