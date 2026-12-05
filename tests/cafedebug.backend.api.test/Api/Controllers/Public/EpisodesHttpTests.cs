using System.Net;
using System.Net.Http.Json;
using cafedebug.backend.application.Common.DTOs.Response;
using cafedebug.backend.application.Common.Extensions;
using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug.backend.application.Podcasts.DTOs.Responses;
using cafedebug.backend.application.Podcasts.Interfaces.Episodes;
using cafedebug_backend.api.Controllers.Public;
using cafedebug_backend.api.Filters;
using cafedebug_backend.domain.Podcasts.Errors;
using cafedebug_backend.domain.Shared;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Api.Controllers.Public;

public class EpisodesHttpTests
{
    private const string Route = "/api/v1/public/episodes";

    [Fact]
    public async Task GetList_WhenQueryValuesExceedContract_ReturnsValidationErrorsBeforeCallingService()
    {
        // Arrange
        var episodeService = new Mock<IEpisodeService>();
        episodeService.Setup(service => service.GetPublicEpisodesAsync(
                It.IsAny<PublicEpisodePageRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new PublicEpisodeListResponse()));
        await using var app = await StartAppAsync(episodeService.Object);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        var category = new string('a', 50);
        var search = new string('b', 100);

        // Act
        using var invalid = await client.GetAsync($"{Route}?category={category}a&search={search}b");
        using var invalidCategory = await client.GetAsync($"{Route}?category=Invalid_Category");
        using var valid = await client.GetAsync($"{Route}?category={category}&search={search}");

        // Assert
        invalid.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var validation = (await invalid.Content.ReadFromJsonAsync<ValidationErrorResponse>()).ShouldNotBeNull();
        validation.Errors.Keys.ShouldContain(nameof(PublicEpisodePageRequest.Category));
        validation.Errors.Keys.ShouldContain(nameof(PublicEpisodePageRequest.Search));
        invalidCategory.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        valid.StatusCode.ShouldBe(HttpStatusCode.OK);
        valid.Headers.GetValues("Cache-Control").Single().ShouldBe("public, max-age=120, stale-while-revalidate=60");
        episodeService.Verify(service => service.GetPublicEpisodesAsync(
            It.IsAny<PublicEpisodePageRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetByIdentifier_WhenResolvingSlugOrNumericId_PreservesStatusAndCacheHeaders()
    {
        // Arrange
        const string slug = "published-episode";
        var episodeService = new Mock<IEpisodeService>();
        episodeService.Setup(service => service.GetPublicEpisodeSlugByIdAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(slug));
        episodeService.Setup(service => service.GetPublicEpisodeSlugByIdAsync(99, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure<string>(EpisodeError.NotFound(99)));
        episodeService.Setup(service => service.GetPublicEpisodeBySlugAsync(slug, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new PublicEpisodeDetailResponse { Slug = slug }));
        episodeService.Setup(service => service.GetPublicEpisodeBySlugAsync("missing", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure<PublicEpisodeDetailResponse>(EpisodeError.NotFoundBySlug("missing")));
        await using var app = await StartAppAsync(episodeService.Object);
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri(app.Urls.Single())
        };

        // Act
        using var redirected = await client.GetAsync($"{Route}/42");
        using var found = await client.GetAsync($"{Route}/{slug}");
        using var missingId = await client.GetAsync($"{Route}/99");
        using var missingSlug = await client.GetAsync($"{Route}/missing");

        // Assert
        redirected.StatusCode.ShouldBe(HttpStatusCode.MovedPermanently);
        redirected.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe($"{Route}/{slug}");
        redirected.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        found.StatusCode.ShouldBe(HttpStatusCode.OK);
        found.Headers.GetValues("Cache-Control").Single().ShouldBe("public, max-age=300, stale-while-revalidate=120");
        (await found.Content.ReadFromJsonAsync<PublicEpisodeDetailResponse>()).ShouldNotBeNull().Slug.ShouldBe(slug);

        foreach (var missing in new[] { missingId, missingSlug })
        {
            missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            missing.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
            var problem = (await missing.Content.ReadFromJsonAsync<ProblemDetails>()).ShouldNotBeNull();
            problem.Status.ShouldBe(404);
        }
    }

    private static async Task<WebApplication> StartAppAsync(IEpisodeService episodeService)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddApplicationServices();
        builder.Services.AddSingleton(episodeService);
        builder.Services.AddControllers(options => options.Filters.Add<AfterHandlerActionFilterAttribute>())
            .AddApplicationPart(typeof(EpisodesController).Assembly);
        builder.Services.Configure<ApiBehaviorOptions>(options => options.SuppressModelStateInvalidFilter = true);

        var app = builder.Build();
        app.MapControllers();
        await app.StartAsync();
        return app;
    }
}
