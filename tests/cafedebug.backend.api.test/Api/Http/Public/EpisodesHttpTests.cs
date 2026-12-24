using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using cafedebug.backend.application.Common.DTOs.Response;
using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug.backend.application.Podcasts.DTOs.Responses;
using cafedebug.backend.application.Podcasts.Interfaces.Episodes;
using cafedebug.backend.api.test.Api.Http.Fixtures;
using cafedebug_backend.domain.Podcasts.Errors;
using cafedebug_backend.domain.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Api.Http.Public;

public class EpisodesHttpTests
{
    private const string Route = "/api/v1/public/episodes";
    private const string Slug = "published-episode";
    private readonly Mock<IEpisodeService> _service = new();

    [Fact]
    public async Task GetList_WithGuestFilter_ReturnsOrderedGuestSummaries()
    {
        _service.Setup(s => s.GetPublicEpisodesAsync(It.Is<PublicEpisodePageRequest>(p => p.GuestId == 7),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new PublicEpisodeListResponse
            {
                Items = [new()
                {
                    Url = "https://omny.fm/shows/cafe-de-bug/1-entrevista-macoratti",
                    Guests = [new(9, "Bruno", null), new(7, "Ana", null)]
                }]
            }));
        await using var app = await ApiContractTestApp.StartAsync(_service.Object);
        using var client = app.CreateClient();

        var page = await client.GetFromJsonAsync<JsonElement>($"{Route}?guestId=7");

        var item = page.GetProperty("items")[0];
        item.GetProperty("url").GetString().ShouldBe("https://omny.fm/shows/cafe-de-bug/1-entrevista-macoratti");
        item.TryGetProperty("guest", out _).ShouldBeFalse();
        var guests = item.GetProperty("guests");
        guests.EnumerateArray().Select(g => g.GetProperty("id").GetInt32()).ShouldBe(new[] { 9, 7 });
        guests[0].EnumerateObject().Select(p => p.Name).Order()
            .ShouldBe(new[] { "id", "name", "profilePhotoUrl" });
    }

    [Fact]
    public async Task GetDetail_WithGuestPanel_ReturnsOrderedPublicGuestDetails()
    {
        _service.Setup(s => s.GetPublicEpisodeBySlugAsync("panel", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new PublicEpisodeDetailResponse
            {
                Guests = [new(9, "Bruno", null, null, null, null, null, null),
                          new(7, "Ana", null, "Engineer", null, null, null, "Bio")]
            }));
        await using var app = await ApiContractTestApp.StartAsync(_service.Object);
        using var client = app.CreateClient();

        var detail = await client.GetFromJsonAsync<JsonElement>($"{Route}/panel");

        detail.TryGetProperty("guest", out _).ShouldBeFalse();
        var guests = detail.GetProperty("guests");
        guests.EnumerateArray().Select(g => g.GetProperty("id").GetInt32()).ShouldBe(new[] { 9, 7 });
        guests[1].EnumerateObject().Select(p => p.Name).Order()
            .ShouldBe(new[] { "company", "gitHubUrl", "id", "jobTitle", "linkedInUrl", "name", "profilePhotoUrl", "shortDescription" });
    }

    [Fact]
    public async Task GetList_OnRepeatedRequests_TrimsStaleReuseBeforeFreshness()
    {
        var noon = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(noon.AddSeconds(-130));
        _service.Setup(s => s.GetPublicEpisodesAsync(It.IsAny<PublicEpisodePageRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new PublicEpisodeListResponse { NextReleaseUtc = noon.UtcDateTime }));
        await using var app = await ApiContractTestApp.StartAsync(_service.Object, clock: clock);
        using var client = app.CreateClient();
        using var early = await client.GetAsync(Route);
        early.EnsureSuccessStatusCode();
        early.Headers.GetValues("Cache-Control").Single()
            .ShouldBe("public, max-age=120, stale-while-revalidate=10");
        clock.Advance(TimeSpan.FromSeconds(120));

        using var response = await client.GetAsync($"{Route}?guestId=42");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.GetValues("Cache-Control").Single()
            .ShouldBe("public, max-age=10, stale-while-revalidate=0");
        (await response.Content.ReadAsStringAsync()).ShouldNotContain("nextRelease");
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("0")]
    [InlineData("invalid")]
    [InlineData("")]
    [InlineData("1&guestId=2")]
    public async Task GetList_InvalidGuestId_ReturnsBadRequest(string value)
    {
        await using var app = await ApiContractTestApp.StartAsync(_service.Object);
        using var client = app.CreateClient();

        using var response = await client.GetAsync($"{Route}?guestId={value}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        _service.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetList_WhenCategoryAndSearchExceedLimits_ReturnsFieldErrors(bool authenticated)
    {
        await using var app = await ApiContractTestApp.StartAsync(_service.Object);
        using var client = app.CreateClient(authenticated);
        var category = new string('a', 51);
        var search = new string('b', 101);

        using var response = await client.GetAsync($"{Route}?category={category}&search={search}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var errors = (await response.Content.ReadFromJsonAsync<ValidationErrorResponse>()).ShouldNotBeNull().Errors;
        errors.Keys.ShouldContain(nameof(PublicEpisodePageRequest.Category));
        errors.Keys.ShouldContain(nameof(PublicEpisodePageRequest.Search));
        _service.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetList_WhenCategorySlugIsInvalid_ReturnsBadRequest(bool authenticated)
    {
        await using var app = await ApiContractTestApp.StartAsync(_service.Object);
        using var client = app.CreateClient(authenticated);

        using var response = await client.GetAsync($"{Route}?category=Invalid_Category");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        _service.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetList_WhenFiltersAreAtTheLimit_ReturnsCacheablePage(bool authenticated)
    {
        var category = new string('a', 50);
        var search = new string('b', 100);
        _service.Setup(s => s.GetPublicEpisodesAsync(
                It.Is<PublicEpisodePageRequest>(p => p.Category == category && p.Search == search),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new PublicEpisodeListResponse { Items = [new() { Slug = Slug }] }));
        await using var app = await ApiContractTestApp.StartAsync(_service.Object);
        using var client = app.CreateClient(authenticated);

        using var response = await client.GetAsync($"{Route}?category={category}&search={search}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.GetValues("Cache-Control").Single().ShouldBe("public, max-age=120, stale-while-revalidate=60");
        var page = (await response.Content.ReadFromJsonAsync<PublicEpisodeListResponse>()).ShouldNotBeNull();
        page.Items.Single().Slug.ShouldBe(Slug);
        _service.Verify(s => s.GetPublicEpisodesAsync(It.IsAny<PublicEpisodePageRequest>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetByIdentifier_WhenNumericIdExists_RedirectsWithoutCaching(bool authenticated)
    {
        _service.Setup(s => s.GetPublicEpisodeSlugByIdAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(Slug));
        await using var app = await ApiContractTestApp.StartAsync(_service.Object);
        using var client = app.CreateClient(authenticated);

        using var response = await client.GetAsync($"{Route}/42");

        response.StatusCode.ShouldBe(HttpStatusCode.MovedPermanently);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe($"{Route}/{Slug}");
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetByIdentifier_WhenSlugExists_ReturnsCacheableDetail(bool authenticated)
    {
        _service.Setup(s => s.GetPublicEpisodeBySlugAsync(Slug, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new PublicEpisodeDetailResponse { Slug = Slug }));
        await using var app = await ApiContractTestApp.StartAsync(_service.Object);
        using var client = app.CreateClient(authenticated);

        using var response = await client.GetAsync($"{Route}/{Slug}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.GetValues("Cache-Control").Single().ShouldBe("public, max-age=300, stale-while-revalidate=120");
        (await response.Content.ReadFromJsonAsync<PublicEpisodeDetailResponse>()).ShouldNotBeNull().Slug.ShouldBe(Slug);
    }

    [Theory]
    [InlineData(false, "99")]
    [InlineData(true, "99")]
    [InlineData(false, "missing")]
    [InlineData(true, "missing")]
    public async Task GetByIdentifier_WhenEpisodeIsMissing_ReturnsProblemDetailsWithoutCaching(bool authenticated, string identifier)
    {
        _service.Setup(s => s.GetPublicEpisodeSlugByIdAsync(99, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure<string>(EpisodeError.NotFound(99)));
        _service.Setup(s => s.GetPublicEpisodeBySlugAsync("missing", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure<PublicEpisodeDetailResponse>(EpisodeError.NotFoundBySlug("missing")));
        await using var app = await ApiContractTestApp.StartAsync(_service.Object);
        using var client = app.CreateClient(authenticated);

        using var response = await client.GetAsync($"{Route}/{identifier}");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        (await response.Content.ReadFromJsonAsync<ProblemDetails>()).ShouldNotBeNull().Status.ShouldBe(404);
    }
}
