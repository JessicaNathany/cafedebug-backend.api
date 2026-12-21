using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using cafedebug.backend.application.Common.DTOs.Response;
using cafedebug.backend.application.Common.Pagination;
using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug.backend.application.Podcasts.DTOs.Responses;
using cafedebug.backend.application.Podcasts.Interfaces.Guests;
using cafedebug_backend.domain.Podcasts.Errors;
using cafedebug_backend.domain.Shared;
using Moq;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Api.Controllers.Admin;

public class GuestsHttpTests
{
    private const string Route = "/api/v1/admin/guests";

    [Fact]
    public async Task Create_WithRetiredStatus_RejectsLifecycleChange()
    {
        var service = new Mock<IGuestService>();
        await using var app = await EpisodeHttpTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);

        using var response = await client.PostAsJsonAsync(Route, new { name = "Ana", isRetired = true });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task OpenApi_DocumentsPanelShapesAndGuestConflictContexts()
    {
        await using var app = await EpisodeHttpTestApp.StartAsync(guestService: new Mock<IGuestService>().Object);
        using var client = app.CreateClient();

        var document = await client.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");

        var schemas = document.GetProperty("components").GetProperty("schemas");
        var paths = document.GetProperty("paths");
        JsonElement Fields(string type) => schemas.GetProperty(type).GetProperty("properties");
        foreach (var type in new[] { "EpisodeResponse", "PublicEpisodeItemResponse", "PublicEpisodeDetailResponse" })
        {
            Fields(type).GetProperty("guests").GetProperty("type").GetString().ShouldBe("array");
            Fields(type).TryGetProperty("guest", out _).ShouldBeFalse();
        }
        Fields("EpisodeRequest").GetProperty("guestIds").GetProperty("type").GetString().ShouldBe("array");
        Fields("PublicGuestSummary").EnumerateObject().Select(p => p.Name).Order()
            .ShouldBe(new[] { "id", "name", "profilePhotoUrl" });
        Fields("PublicGuestDetail").EnumerateObject().Count().ShouldBe(8);
        foreach (var path in new[] { "/api/v1/public/episodes", "/api/v1/admin/episodes" })
            paths.GetProperty(path).GetProperty("get").GetProperty("parameters").EnumerateArray()
                .Any(p => p.GetProperty("name").GetString() == "guestId").ShouldBeTrue();
        var guest = paths.GetProperty(Route + "/{id}");
        foreach (var method in new[] { "patch", "delete" })
        {
            var response = guest.GetProperty(method).GetProperty("responses").GetProperty("409");
            var schema = response.GetProperty("content").GetProperty("application/json").GetProperty("schema");
            var contexts = Fields(schema.GetProperty("$ref").GetString()!.Split('/').Last());
            contexts.TryGetProperty("code", out _).ShouldBeTrue();
            contexts.TryGetProperty("currentVersion", out _).ShouldBeTrue();
            contexts.TryGetProperty(method == "patch" ? "candidates" : "appearanceCount", out _).ShouldBeTrue();
        }
    }

    [Fact]
    public async Task Delete_ReturnsCountForCreditedGuestAndNoContentWhenUnused()
    {
        var service = new Mock<IGuestService>();
        service.Setup(s => s.DeleteAsync(1, 2)).ReturnsAsync(Result.Failure(new GuestHasAppearancesError(7)));
        service.Setup(s => s.DeleteAsync(2, 1)).ReturnsAsync(Result.Success());
        await using var app = await EpisodeHttpTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);

        using var invalid = await client.DeleteAsync($"{Route}/1");
        using var blocked = await client.DeleteAsync($"{Route}/1?version=2");
        using var deleted = await client.DeleteAsync($"{Route}/2?version=1");

        invalid.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        blocked.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var body = await blocked.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("appearanceCount").GetInt32().ShouldBe(7);
        body.GetProperty("code").GetString().ShouldBe("Guest.HasAppearances");
        body.GetProperty("status").GetInt32().ShouldBe(409);
        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Status_RequiresExplicitStatusAndVersion_AcceptsFalse()
    {
        var service = new Mock<IGuestService>();
        service.Setup(s => s.ChangeStatusAsync(1, 3, false)).ReturnsAsync(Result.Success(Ana with { Version = 4 }));
        await using var app = await EpisodeHttpTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);

        using var missing = await client.PatchAsJsonAsync($"{Route}/1/status", new { version = 3 });
        using var unversioned = await client.PatchAsJsonAsync($"{Route}/1/status", new { isRetired = false });
        using var active = await client.PatchAsJsonAsync($"{Route}/1/status", new { version = 3, isRetired = false });

        missing.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        unversioned.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        active.StatusCode.ShouldBe(HttpStatusCode.OK);
        active.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        (await active.Content.ReadFromJsonAsync<GuestProfileResponse>()).ShouldNotBeNull().Version.ShouldBe(4L);
    }

    [Theory]
    [InlineData("{\"version\":1,\"name\":null}")]
    [InlineData("{\"version\":1,\"name\":\"  \"}")]
    [InlineData("{\"version\":1,\"isRetired\":true}")]
    [InlineData("{\"name\":\"Ana\"}")]
    [InlineData("{\"version\":1,\"company\":123}")]
    public async Task Patch_InvalidFields_ReturnsValidationEnvelope(string json)
    {
        var service = new Mock<IGuestService>();
        await using var app = await EpisodeHttpTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);
        using var response = await client.PatchAsync($"{Route}/1", new StringContent(json, System.Text.Encoding.UTF8, "application/json"));
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var error = (await response.Content.ReadFromJsonAsync<ValidationErrorResponse>()).ShouldNotBeNull();
        error.Code.ShouldBe("ValidationError");
        error.Errors.ShouldNotBeEmpty();
        service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Patch_BindsExplicitNullAndReturnsVersionConflict()
    {
        var service = new Mock<IGuestService>();
        service.Setup(s => s.UpdateAsync(1, It.IsAny<UpdateGuestRequest>()))
            .ReturnsAsync(Result.Failure<GuestProfileResponse>(GuestError.VersionConflict(2)));
        await using var app = await EpisodeHttpTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);

        using var response = await client.PatchAsJsonAsync($"{Route}/1", new { version = 1, company = (string?)null });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("code").GetString().ShouldBe("Guest.VersionConflict");
        body.GetProperty("currentVersion").GetInt64().ShouldBe(2L);
        var request = (UpdateGuestRequest)service.Invocations.Single().Arguments[1];
        var guest = cafedebug_backend.domain.Podcasts.Guest.Create(new("Ana", Company: "Old")).Value;
        request.ToProfile(guest).Company.ShouldBeNull();
        request.ToProfile(guest).Name.ShouldBe("Ana");
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=101")]
    [InlineData("sortBy=id")]
    [InlineData("status=unknown")]
    [InlineData("descending=no")]
    public async Task List_InvalidFilter_ReturnsValidationError(string query)
    {
        var service = new Mock<IGuestService>();
        await using var app = await EpisodeHttpTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);
        using var response = await client.GetAsync($"{Route}?{query}");
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<ValidationErrorResponse>()).ShouldNotBeNull().Code.ShouldBe("ValidationError");
        service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task List_DefaultsToFirstTenActiveProfilesByName()
    {
        var service = new Mock<IGuestService>();
        service.Setup(s => s.GetAllAsync(It.Is<GuestPageRequest>(p => p.Status == "active" &&
                p.Page == 1 && p.PageSize == 10 && p.SortBy == "name" && !p.Descending)))
            .ReturnsAsync(Result.Success(PagedResult<GuestProfileResponse>.Create([Ana], 1, 10, 1, 1)));
        await using var app = await EpisodeHttpTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);
        using var response = await client.GetAsync(Route);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("items")[0].Deserialize<GuestProfileResponse>(JsonSerializerOptions.Web).ShouldBe(Ana);
    }

    [Fact]
    public async Task Create_WhenNamesakeFound_ExposesReviewCandidatesOnlyToEditor()
    {
        var candidate = cafedebug_backend.domain.Podcasts.Guest.Create(new("Ana")).Value;
        candidate.Id = Ana.Id;
        var service = new Mock<IGuestService>();
        service.Setup(s => s.CreateAsync(It.Is<CreateGuestRequest>(r => r.ConfirmedDuplicateIds == null)))
            .ReturnsAsync(Result.Failure<GuestProfileResponse>(new GuestDuplicateError([candidate])));
        service.Setup(s => s.CreateAsync(It.Is<CreateGuestRequest>(r => r.ConfirmedDuplicateIds != null && r.ConfirmedDuplicateIds[0] == 1)))
            .ReturnsAsync(Result.Success(Ana with { Id = 2 }));
        await using var app = await EpisodeHttpTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);

        using var review = await client.PostAsJsonAsync(Route, new { name = "Ana" });
        using var confirmed = await client.PostAsJsonAsync(Route, new { name = "Ana", confirmedDuplicateIds = new[] { 1 } });

        review.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var body = await review.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("code").GetString().ShouldBe("Guest.DuplicateConfirmationRequired");
        body.GetProperty("candidates")[0].Deserialize<GuestProfileResponse>(JsonSerializerOptions.Web).ShouldBe(Ana);
        confirmed.StatusCode.ShouldBe(HttpStatusCode.Created);
    }
    private static readonly GuestProfileResponse Ana = new(1, "Ana", null, null, null, null, null, null, false, 1);

    [Fact]
    public async Task Create_InvalidProfile_ReportsFieldErrorsBeforeSaving()
    {
        var service = new Mock<IGuestService>();
        await using var app = await EpisodeHttpTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);

        using var response = await client.PostAsJsonAsync(Route, new
        {
            name = "  ", gitHubUrl = "https://github.com/ana/repo", linkedInUrl = "https://linkedin.com/posts/ana"
        });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var error = (await response.Content.ReadFromJsonAsync<ValidationErrorResponse>()).ShouldNotBeNull();
        error.Code.ShouldBe("ValidationError");
        error.Message.ShouldNotBeNullOrWhiteSpace();
        error.Errors.Keys.Order().ShouldBe(new[] { "gitHubUrl", "linkedInUrl", "name" });
        service.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("POST", "")]
    [InlineData("GET", "")]
    [InlineData("GET", "/1")]
    [InlineData("PATCH", "/1")]
    [InlineData("PATCH", "/1/status")]
    [InlineData("DELETE", "/1")]
    public async Task GuestRoutes_WhenAnonymous_RejectBeforeCallingService(string method, string path)
    {
        var service = new Mock<IGuestService>();
        await using var app = await EpisodeHttpTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), Route + path);

        using var response = await client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateAndRead_NameOnly_ReturnsPrivateCompleteProfile()
    {
        var service = new Mock<IGuestService>();
        service.Setup(s => s.CreateAsync(It.Is<CreateGuestRequest>(r => r.Name == "Ana"))).ReturnsAsync(Result.Success(Ana));
        service.Setup(s => s.GetByIdAsync(1)).ReturnsAsync(Result.Success(Ana));
        service.Setup(s => s.GetByIdAsync(2)).ReturnsAsync(Result.Failure<GuestProfileResponse>(GuestError.NotFound(2)));
        await using var app = await EpisodeHttpTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);

        using var created = await client.PostAsJsonAsync(Route, new { name = "Ana" });
        using var read = await client.GetAsync($"{Route}/1");
        using var missing = await client.GetAsync($"{Route}/2");

        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        foreach (var response in new[] { created, read })
        {
            response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            body.Deserialize<GuestProfileResponse>(JsonSerializerOptions.Web).ShouldBe(Ana);
            foreach (var field in new[] { "profilePhotoUrl", "company", "jobTitle", "linkedInUrl", "gitHubUrl", "shortDescription" })
                body.GetProperty(field).ValueKind.ShouldBe(JsonValueKind.Null);
        }
    }
}
