using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using cafedebug.backend.application.Common.DTOs.Response;
using cafedebug.backend.application.Common.Pagination;
using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug.backend.application.Podcasts.DTOs.Responses;
using cafedebug.backend.application.Podcasts.Interfaces.Guests;
using cafedebug.backend.api.test.Api.Http.Fixtures;
using cafedebug_backend.domain.Podcasts.Errors;
using cafedebug_backend.domain.Shared;
using Moq;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Api.Http.Admin;

public class GuestsHttpTests
{
    private const string Route = "/api/v1/admin/guests";
    private static readonly GuestProfileResponse Ana = new(1, "Ana", null, null, null, null, null, null, false, 1);

    [Fact]
    public async Task Create_WithRetiredStatus_RejectsLifecycleChange()
    {
        var service = new Mock<IGuestService>();
        await using var app = await ApiContractTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);

        using var response = await client.PostAsJsonAsync(Route, new { name = "Ana", isRetired = true });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task OpenApi_EpisodePanel_DocumentsGuestArraysAndFilters()
    {
        await using var app = await ApiContractTestApp.StartAsync();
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
    }

    [Theory]
    [InlineData("patch", "candidates")]
    [InlineData("delete", "appearanceCount")]
    public async Task OpenApi_GuestConflict_DocumentsOperationSpecificContext(string method, string contextProperty)
    {
        await using var app = await ApiContractTestApp.StartAsync();
        using var client = app.CreateClient();

        var document = await client.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");

        var response = document.GetProperty("paths").GetProperty(Route + "/{id}").GetProperty(method)
            .GetProperty("responses").GetProperty("409");
        var schema = response.GetProperty("content").GetProperty("application/json").GetProperty("schema");
        var schemaName = schema.GetProperty("$ref").GetString()!.Split('/').Last();
        var context = document.GetProperty("components").GetProperty("schemas").GetProperty(schemaName).GetProperty("properties");
        context.TryGetProperty("code", out _).ShouldBeTrue();
        context.TryGetProperty("currentVersion", out _).ShouldBeTrue();
        context.TryGetProperty(contextProperty, out _).ShouldBeTrue();
    }

    [Fact]
    public async Task Delete_WithoutVersion_ReturnsBadRequest()
    {
        var service = new Mock<IGuestService>();
        await using var app = await ApiContractTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);

        using var response = await client.DeleteAsync($"{Route}/1");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Delete_WhenGuestHasCredits_ReturnsConflictWithAppearanceCount()
    {
        var service = new Mock<IGuestService>();
        service.Setup(s => s.DeleteAsync(1, 2)).ReturnsAsync(Result.Failure(new GuestHasAppearancesError(7)));
        await using var app = await ApiContractTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);

        using var response = await client.DeleteAsync($"{Route}/1?version=2");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("appearanceCount").GetInt32().ShouldBe(7);
        body.GetProperty("code").GetString().ShouldBe("Guest.HasAppearances");
        body.GetProperty("status").GetInt32().ShouldBe(409);
    }

    [Fact]
    public async Task Delete_WhenGuestIsUnused_ReturnsNoContent()
    {
        var service = new Mock<IGuestService>();
        service.Setup(s => s.DeleteAsync(2, 1)).ReturnsAsync(Result.Success());
        await using var app = await ApiContractTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);

        using var response = await client.DeleteAsync($"{Route}/2?version=1");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Theory]
    [InlineData("{\"version\":3}")]
    [InlineData("{\"isRetired\":false}")]
    public async Task ChangeStatus_WithoutStatusOrVersion_ReturnsBadRequest(string json)
    {
        var service = new Mock<IGuestService>();
        await using var app = await ApiContractTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");

        using var response = await client.PatchAsync($"{Route}/1/status", content);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ChangeStatus_WithExplicitFalse_ReturnsUpdatedProfileWithoutCaching()
    {
        var service = new Mock<IGuestService>();
        service.Setup(s => s.ChangeStatusAsync(1, 3, false)).ReturnsAsync(Result.Success(Ana with { Version = 4 }));
        await using var app = await ApiContractTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);

        using var response = await client.PatchAsJsonAsync($"{Route}/1/status", new { version = 3, isRetired = false });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        (await response.Content.ReadFromJsonAsync<GuestProfileResponse>()).ShouldNotBeNull().Version.ShouldBe(4L);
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
        await using var app = await ApiContractTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");

        using var response = await client.PatchAsync($"{Route}/1", content);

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
        await using var app = await ApiContractTestApp.StartAsync(guestService: service.Object);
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
        await using var app = await ApiContractTestApp.StartAsync(guestService: service.Object);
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
        await using var app = await ApiContractTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);

        using var response = await client.GetAsync(Route);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("items")[0].Deserialize<GuestProfileResponse>(JsonSerializerOptions.Web).ShouldBe(Ana);
    }

    [Fact]
    public async Task Create_WhenNamesakeNeedsReview_ReturnsDuplicateCandidates()
    {
        var candidate = cafedebug_backend.domain.Podcasts.Guest.Create(new("Ana")).Value;
        candidate.Id = Ana.Id;
        var service = new Mock<IGuestService>();
        service.Setup(s => s.CreateAsync(It.Is<CreateGuestRequest>(r => r.ConfirmedDuplicateIds == null)))
            .ReturnsAsync(Result.Failure<GuestProfileResponse>(new GuestDuplicateError([candidate])));
        await using var app = await ApiContractTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);

        using var response = await client.PostAsJsonAsync(Route, new { name = "Ana" });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("code").GetString().ShouldBe("Guest.DuplicateConfirmationRequired");
        body.GetProperty("candidates")[0].Deserialize<GuestProfileResponse>(JsonSerializerOptions.Web).ShouldBe(Ana);
    }

    [Fact]
    public async Task Create_WhenNamesakeIsConfirmed_ReturnsCreated()
    {
        var service = new Mock<IGuestService>();
        service.Setup(s => s.CreateAsync(It.Is<CreateGuestRequest>(r => r.ConfirmedDuplicateIds != null &&
                r.ConfirmedDuplicateIds.SequenceEqual(new[] { 1 }))))
            .ReturnsAsync(Result.Success(Ana with { Id = 2 }));
        await using var app = await ApiContractTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);

        using var response = await client.PostAsJsonAsync(Route, new { name = "Ana", confirmedDuplicateIds = new[] { 1 } });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Create_InvalidProfile_ReportsFieldErrorsBeforeSaving()
    {
        var service = new Mock<IGuestService>();
        await using var app = await ApiContractTestApp.StartAsync(guestService: service.Object);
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
        await using var app = await ApiContractTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), Route + path);

        using var response = await client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Create_WithNameOnly_ReturnsPrivateCompleteProfile()
    {
        var service = new Mock<IGuestService>();
        service.Setup(s => s.CreateAsync(It.Is<CreateGuestRequest>(r => r.Name == "Ana"))).ReturnsAsync(Result.Success(Ana));
        await using var app = await ApiContractTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);

        using var response = await client.PostAsJsonAsync(Route, new { name = "Ana" });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        await AssertCompleteProfileAsync(response);
    }

    [Fact]
    public async Task Get_WhenProfileExists_ReturnsPrivateCompleteProfile()
    {
        var service = new Mock<IGuestService>();
        service.Setup(s => s.GetByIdAsync(1)).ReturnsAsync(Result.Success(Ana));
        await using var app = await ApiContractTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);

        using var response = await client.GetAsync($"{Route}/1");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        await AssertCompleteProfileAsync(response);
    }

    [Fact]
    public async Task Get_WhenProfileIsMissing_ReturnsNotFound()
    {
        var service = new Mock<IGuestService>();
        service.Setup(s => s.GetByIdAsync(2)).ReturnsAsync(Result.Failure<GuestProfileResponse>(GuestError.NotFound(2)));
        await using var app = await ApiContractTestApp.StartAsync(guestService: service.Object);
        using var client = app.CreateClient(authenticated: true);

        using var response = await client.GetAsync($"{Route}/2");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private static async Task AssertCompleteProfileAsync(HttpResponseMessage response)
    {
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.Deserialize<GuestProfileResponse>(JsonSerializerOptions.Web).ShouldBe(Ana);
        foreach (var field in new[] { "profilePhotoUrl", "company", "jobTitle", "linkedInUrl", "gitHubUrl", "shortDescription" })
            body.GetProperty(field).ValueKind.ShouldBe(JsonValueKind.Null);
    }
}
