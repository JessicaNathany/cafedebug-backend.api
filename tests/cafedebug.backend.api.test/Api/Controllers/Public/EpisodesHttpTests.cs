using System.Net;
using System.Net.Http.Json;
using cafedebug.backend.application.Common.DTOs.Response;
using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug.backend.application.Podcasts.DTOs.Responses;
using cafedebug.backend.application.Podcasts.Interfaces.Episodes;
using cafedebug_backend.domain.Podcasts.Errors;
using cafedebug_backend.domain.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Api.Controllers.Public;

public class EpisodesHttpTests
{
    private const string Route = "/api/v1/public/episodes";

    [Fact]
    public async Task PublicPanel_ListAndDetail_ReturnOnlyOrderedPublicGuestFields()
    {
        var service = new Mock<IEpisodeService>();
        service.Setup(s => s.GetPublicEpisodesAsync(It.Is<PublicEpisodePageRequest>(p => p.GuestId == 7),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new PublicEpisodeListResponse
            {
                Items = [new() { Guests = [new(9, "Bruno", null), new(7, "Ana", null)] }]
            }));
        service.Setup(s => s.GetPublicEpisodeBySlugAsync("panel", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new PublicEpisodeDetailResponse
            {
                Guests = [new(9, "Bruno", null, null, null, null, null, null),
                          new(7, "Ana", null, "Engineer", null, null, null, "Bio")]
            }));
        await using var app = await EpisodeHttpTestApp.StartAsync(service.Object);
        using var client = app.CreateClient();

        var page = await client.GetFromJsonAsync<System.Text.Json.JsonElement>(Route + "?guestId=7");
        var detail = await client.GetFromJsonAsync<System.Text.Json.JsonElement>(Route + "/panel");

        var item = page.GetProperty("items")[0];
        foreach (var episode in new[] { item, detail })
        {
            episode.TryGetProperty("guest", out _).ShouldBeFalse();
            episode.GetProperty("guests").EnumerateArray().Select(g => g.GetProperty("id").GetInt32())
                .ShouldBe(new[] { 9, 7 });
        }
        item.GetProperty("guests")[0].EnumerateObject().Select(p => p.Name).Order()
            .ShouldBe(new[] { "id", "name", "profilePhotoUrl" });
        detail.GetProperty("guests")[1].EnumerateObject().Select(p => p.Name).Order()
            .ShouldBe(new[] { "company", "gitHubUrl", "id", "jobTitle", "linkedInUrl", "name", "profilePhotoUrl", "shortDescription" });
    }

    [Fact]
    public async Task GetList_OnRepeatedRequests_TrimsStaleReuseBeforeFreshness()
    {
        var noon = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(noon.AddSeconds(-130));
        var service = new Mock<IEpisodeService>();
        service.Setup(s => s.GetPublicEpisodesAsync(It.IsAny<PublicEpisodePageRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new PublicEpisodeListResponse { NextReleaseUtc = noon.UtcDateTime }));
        await using var app = await EpisodeHttpTestApp.StartAsync(service.Object, clock: clock);
        using var client = app.CreateClient();

        using var early = await client.GetAsync(Route);
        clock.Advance(TimeSpan.FromSeconds(120));
        using var late = await client.GetAsync(Route + "?guestId=42");

        early.Headers.GetValues("Cache-Control").Single().ShouldBe("public, max-age=120, stale-while-revalidate=10");
        late.Headers.GetValues("Cache-Control").Single().ShouldBe("public, max-age=10, stale-while-revalidate=0");
        (await late.Content.ReadAsStringAsync()).ShouldNotContain("nextRelease");
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("0")]
    [InlineData("invalid")]
    [InlineData("")]
    [InlineData("1&guestId=2")]
    public async Task GetList_InvalidGuestId_ReturnsBadRequest(string value)
    {
        var service = new Mock<IEpisodeService>();
        await using var app = await EpisodeHttpTestApp.StartAsync(service.Object);
        using var client = app.CreateClient();
        using var response = await client.GetAsync($"{Route}?guestId={value}");
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        service.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetList_WithOrWithoutCredentials_ValidatesQueryAndCachesPublicResults(bool authenticated)
    {
        // Arrange
        var episodeService = new Mock<IEpisodeService>();
        episodeService.Setup(service => service.GetPublicEpisodesAsync(
                It.IsAny<PublicEpisodePageRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new PublicEpisodeListResponse
            {
                Items = [new PublicEpisodeItemResponse { Slug = "published-episode" }]
            }));
        await using var app = await EpisodeHttpTestApp.StartAsync(episodeService.Object);
        using var client = app.CreateClient(authenticated);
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
        var page = (await valid.Content.ReadFromJsonAsync<PublicEpisodeListResponse>()).ShouldNotBeNull();
        page.Items.Single().Slug.ShouldBe("published-episode");
        valid.Headers.GetValues("Cache-Control").Single().ShouldBe("public, max-age=120, stale-while-revalidate=60");
        episodeService.Verify(service => service.GetPublicEpisodesAsync(
            It.IsAny<PublicEpisodePageRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetByIdentifier_WithOrWithoutCredentials_PreservesStatusAndCacheHeaders(bool authenticated)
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
        await using var app = await EpisodeHttpTestApp.StartAsync(episodeService.Object);
        using var client = app.CreateClient(authenticated);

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
}
