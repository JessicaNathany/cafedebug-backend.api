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
    private const string Slug = "published-episode";
    private readonly Mock<IEpisodeService> _service = new();
    private readonly EpisodesController _controller;

    public EpisodesControllerTests()
    {
        _controller = new EpisodesController(_service.Object, TimeProvider.System)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
    }

    [Fact]
    public async Task GetAllAsync_WhenServiceSucceeds_ReturnsItsPage()
    {
        var request = new PublicEpisodePageRequest();
        var page = new PublicEpisodeListResponse { Items = [new PublicEpisodeItemResponse { Slug = Slug }] };
        _service.Setup(s => s.GetPublicEpisodesAsync(request, CancellationToken.None))
            .ReturnsAsync(Result.Success(page));

        var result = await _controller.GetAllAsync(request, CancellationToken.None);

        result.Value.ShouldNotBeNull().Value.ShouldBeSameAs(page);
    }

    [Fact]
    public async Task GetAllAsync_WhenServiceSucceeds_SetsPublicCacheHeader()
    {
        var request = new PublicEpisodePageRequest();
        _service.Setup(s => s.GetPublicEpisodesAsync(request, CancellationToken.None))
            .ReturnsAsync(Result.Success(new PublicEpisodeListResponse()));

        await _controller.GetAllAsync(request, CancellationToken.None);

        _controller.Response.Headers.CacheControl.ToString().ShouldContain("max-age=120");
    }

    [Fact]
    public async Task GetByIdentifierAsync_WhenNumericIdExists_RedirectsPermanentlyToCanonicalSlug()
    {
        _service.Setup(s => s.GetPublicEpisodeSlugByIdAsync(142, CancellationToken.None))
            .ReturnsAsync(Result.Success(Slug));

        var result = await _controller.GetByIdentifierAsync("142", CancellationToken.None);

        var redirect = result.Result.ShouldBeOfType<RedirectResult>();
        redirect.Permanent.ShouldBeTrue();
        redirect.Url.ShouldBe($"/api/v1/public/episodes/{Slug}");
    }

    [Fact]
    public async Task GetByIdentifierAsync_WhenNumericIdIsMissing_ReturnsServiceErrorWithNoStore()
    {
        var error = EpisodeError.NotFound(999);
        _service.Setup(s => s.GetPublicEpisodeSlugByIdAsync(999, CancellationToken.None))
            .ReturnsAsync(Result.Failure<string>(error));

        var result = await _controller.GetByIdentifierAsync("999", CancellationToken.None);

        result.Value.ShouldNotBeNull().Error.ShouldBe(error);
        _controller.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
    }

    [Fact]
    public async Task GetByIdentifierAsync_WhenSlugExists_ReturnsServiceDetail()
    {
        var detail = new PublicEpisodeDetailResponse { Slug = Slug };
        _service.Setup(s => s.GetPublicEpisodeBySlugAsync(Slug, CancellationToken.None))
            .ReturnsAsync(Result.Success(detail));

        var result = await _controller.GetByIdentifierAsync(Slug, CancellationToken.None);

        result.Value.ShouldNotBeNull().Value.ShouldBeSameAs(detail);
    }

    [Fact]
    public async Task GetByIdentifierAsync_WhenSlugExists_SetsPublicCacheHeader()
    {
        _service.Setup(s => s.GetPublicEpisodeBySlugAsync(Slug, CancellationToken.None))
            .ReturnsAsync(Result.Success(new PublicEpisodeDetailResponse()));

        await _controller.GetByIdentifierAsync(Slug, CancellationToken.None);

        _controller.Response.Headers.CacheControl.ToString().ShouldContain("max-age=300");
    }

    [Fact]
    public async Task GetByIdentifierAsync_WhenSlugIsMissing_ReturnsServiceErrorWithNoStore()
    {
        const string missingSlug = "non-existent-slug";
        var error = EpisodeError.NotFoundBySlug(missingSlug);
        _service.Setup(s => s.GetPublicEpisodeBySlugAsync(missingSlug, CancellationToken.None))
            .ReturnsAsync(Result.Failure<PublicEpisodeDetailResponse>(error));

        var result = await _controller.GetByIdentifierAsync(missingSlug, CancellationToken.None);

        result.Value.ShouldNotBeNull().Error.ShouldBe(error);
        _controller.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
    }
}
