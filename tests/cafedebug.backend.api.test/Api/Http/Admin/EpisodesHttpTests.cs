using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using cafedebug.backend.application.Common.DTOs.Response;
using cafedebug.backend.application.Common.Pagination;
using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug_backend.domain.Podcasts.Errors;
using cafedebug.backend.application.Podcasts.DTOs.Responses;
using cafedebug.backend.application.Podcasts.Interfaces.Episodes;
using cafedebug.backend.api.test.Api.Http.Fixtures;
using cafedebug_backend.domain.Shared;
using Microsoft.AspNetCore.Authorization;
using Moq;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Api.Http.Admin;

public class EpisodesHttpTests
{
    private const string Route = "/api/v1/admin/episodes";

    [Theory]
    [InlineData("POST", false)]
    [InlineData("PUT", true)]
    public async Task Save_WithLegacyGuestEvenNull_ReturnsReplacementInstructions(string method, bool mixed)
    {
        var service = new Mock<IEpisodeService>();
        await using var app = await ApiContractTestApp.StartAsync(service.Object);
        using var client = app.CreateClient(authenticated: true);
        var body = EditBody();
        body["guest"] = mixed ? new { name = "Legacy" } : null!;
        body["version"] = 1;
        if (mixed)
            body["guestIds"] = new[] { 1 };

        using var response = method == "PUT" ? await client.PutAsJsonAsync($"{Route}/1", body)
            : await client.PostAsJsonAsync(Route, body);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var error = (await response.Content.ReadFromJsonAsync<ValidationErrorResponse>()).ShouldNotBeNull();
        error.Errors["guest"].Single().ShouldContain("guestIds: []");
        service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Update_WithInvalidPanel_ReturnsIndexedValidationErrors()
    {
        var service = new Mock<IEpisodeService>();
        var failure = new cafedebug_backend.domain.Podcasts.GuestAssignmentError(new()
        {
            ["guestIds[1]"] = ["Repeated guest"], ["guestIds[2]"] = ["Unknown guest"]
        });
        service.Setup(s => s.UpdateAsync(1, It.IsAny<UpdateEpisodeRequest>()))
            .ReturnsAsync(Result.Failure<EpisodeResponse>(failure));
        await using var app = await ApiContractTestApp.StartAsync(service.Object);
        using var client = app.CreateClient(authenticated: true);
        var body = EditBody();
        body["version"] = 1;
        body["guestIds"] = new[] { 1, 1, 99 };

        using var response = await client.PutAsJsonAsync($"{Route}/1", body);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var error = (await response.Content.ReadFromJsonAsync<ValidationErrorResponse>()).ShouldNotBeNull();
        error.Code.ShouldBe("ValidationError");
        error.Errors.Keys.ShouldBe(failure.Fields.Keys);
    }

    [Theory]
    [InlineData("GET", Route)]
    [InlineData("GET", Route + "/41")]
    [InlineData("GET", Route + "/42")]
    [InlineData("POST", Route)]
    [InlineData("PUT", Route + "/41")]
    [InlineData("DELETE", Route + "/41")]
    [InlineData("GET", Route, "invalid-token")]
    [InlineData("GET", Route + "/42", "invalid-token")]
    public async Task Request_WithoutValidCredentials_ReturnsUnauthorizedWithoutUnpublishedCredits(
        string method, string path, string? token = null)
    {
        // Arrange
        await using var app = await ApiContractTestApp.StartAsync(UnpublishedEpisodes());
        using var client = app.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (token != null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Act
        using var response = await client.SendAsync(request);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        var body = await response.Content.ReadAsStringAsync();
        body.ShouldNotContain("Draft Guest");
        body.ShouldNotContain("Scheduled Guest");
    }

    [Theory]
    [InlineData(Route)]
    [InlineData(Route + "/41")]
    public async Task Get_WhenPolicyDeniesAuthenticatedUser_ReturnsForbiddenWithoutUnpublishedCredits(string path)
    {
        // Arrange
        var denyAccess = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().RequireAssertion(_ => false).Build();
        await using var app = await ApiContractTestApp.StartAsync(UnpublishedEpisodes(), denyAccess);
        using var client = app.CreateClient(authenticated: true);

        // Act
        using var response = await client.GetAsync(path);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var body = await response.Content.ReadAsStringAsync();
        body.ShouldNotContain("Draft Guest");
        body.ShouldNotContain("Scheduled Guest");
    }

    [Theory]
    [InlineData(Route, "Draft Guest", "Scheduled Guest")]
    [InlineData(Route + "/41", "Draft Guest")]
    [InlineData(Route + "/42", "Scheduled Guest")]
    public async Task Get_WhenAuthenticated_ReturnsUnpublishedCreditsWithNoStore(string path, params string[] guests)
    {
        // Arrange
        await using var app = await ApiContractTestApp.StartAsync(UnpublishedEpisodes());
        using var client = app.CreateClient(authenticated: true);

        // Act
        using var response = await client.GetAsync(path);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var episodes = path == Route ? body.GetProperty("items").EnumerateArray().ToArray() : [body];
        episodes.Select(e => e.GetProperty("guests")[0].GetProperty("name").GetString()).ShouldBe(guests);
        foreach (var episode in episodes)
            episode.GetProperty("version").GetInt64().ShouldBe(1L);
    }

    [Theory]
    [InlineData(Route, "get")]
    [InlineData(Route, "post")]
    [InlineData(Route + "/{id}", "get")]
    [InlineData(Route + "/{id}", "put")]
    [InlineData(Route + "/{id}", "delete")]
    public async Task OpenApi_AdminEpisodeOperation_DocumentsUnauthorizedAndForbiddenResponses(string path, string method)
    {
        // Arrange
        await using var app = await ApiContractTestApp.StartAsync();
        using var client = app.CreateClient();

        // Act
        var document = await client.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");

        // Assert
        var responses = document.GetProperty("paths").GetProperty(path).GetProperty(method).GetProperty("responses");
        responses.TryGetProperty("401", out _).ShouldBeTrue();
        responses.TryGetProperty("403", out _).ShouldBeTrue();
    }

    [Fact]
    public async Task OpenApi_EpisodeEdits_DocumentVersionAndConflictContract()
    {
        // Arrange
        await using var app = await ApiContractTestApp.StartAsync();
        using var client = app.CreateClient();

        // Act
        var document = await client.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");

        // Assert
        var schemas = document.GetProperty("components").GetProperty("schemas");
        var item = document.GetProperty("paths").GetProperty(Route + "/{id}");
        var delete = item.GetProperty("delete");
        var version = delete.GetProperty("parameters").EnumerateArray()
            .Single(p => p.GetProperty("name").GetString() == "version");
        version.GetProperty("in").GetString().ShouldBe("query");
        version.GetProperty("required").GetBoolean().ShouldBeTrue();
        delete.GetProperty("responses").TryGetProperty("204", out _).ShouldBeTrue();
        foreach (var operation in new[] { "put", "delete" })
            item.GetProperty(operation).GetProperty("responses").TryGetProperty("409", out _).ShouldBeTrue();
        schemas.GetProperty("UpdateEpisodeRequest").GetProperty("required")
            .EnumerateArray().Select(p => p.GetString()).ShouldContain("version");
        schemas.GetProperty("EpisodeRequest").GetProperty("properties").TryGetProperty("version", out _).ShouldBeFalse();
        schemas.GetProperty("EpisodeResponse").GetProperty("properties")
            .GetProperty("version").GetProperty("format").GetString().ShouldBe("int64");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("invalid")]
    public async Task Update_WithoutPositiveVersion_ReturnsValidationError(string? version)
    {
        // Arrange
        var service = new Mock<IEpisodeService>();
        await using var app = await ApiContractTestApp.StartAsync(service.Object);
        using var client = app.CreateClient(authenticated: true);
        var body = EditBody();
        if (version != null)
            body["version"] = long.TryParse(version, out var value) ? value : version;

        // Act
        using var response = await client.PutAsJsonAsync($"{Route}/41", body);

        // Assert
        await AssertInvalidVersion(response);
        service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Create_WithValidBody_ReturnsInitialVersion()
    {
        // Arrange
        var service = new Mock<IEpisodeService>();
        service.Setup(s => s.CreateAsync(It.IsAny<EpisodeRequest>()))
            .ReturnsAsync(Result.Success(new EpisodeResponse { Id = 41, Version = 1 }));
        await using var app = await ApiContractTestApp.StartAsync(service.Object);
        using var client = app.CreateClient(authenticated: true);
        var body = EditBody();
        body["url"] = "https://omny.fm/shows/caf-debug-seu-podcast-de-tecnologia/203-esteiras-ag-nticas-como-o-symbio-est-transformando-a-engenharia-de-software";

        // Act
        using var response = await client.PostAsJsonAsync(Route, body);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();
        created.GetProperty("version").GetInt64().ShouldBe(1L);
    }

    [Fact]
    public async Task Update_WithCurrentVersion_ReturnsNextVersion()
    {
        // Arrange
        var service = new Mock<IEpisodeService>();
        service.Setup(s => s.UpdateAsync(41, It.Is<UpdateEpisodeRequest>(r => r.Version == 1)))
            .ReturnsAsync(Result.Success(new EpisodeResponse { Id = 41, Version = 2 }));
        await using var app = await ApiContractTestApp.StartAsync(service.Object);
        using var client = app.CreateClient(authenticated: true);
        var body = EditBody();
        body["version"] = 1;
        body["title"] = "Corrected title";

        // Act
        using var response = await client.PutAsJsonAsync($"{Route}/41", body);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var saved = await response.Content.ReadFromJsonAsync<JsonElement>();
        saved.GetProperty("version").GetInt64().ShouldBe(2L);
    }

    [Fact]
    public async Task Update_WhenStale_ReturnsConflictWithCurrentVersion()
    {
        // Arrange
        var service = new Mock<IEpisodeService>();
        service.Setup(s => s.UpdateAsync(41, It.Is<UpdateEpisodeRequest>(r => r.Version == 2)))
            .ReturnsAsync(Result.Failure<EpisodeResponse>(EpisodeError.VersionConflict(3)));
        await using var app = await ApiContractTestApp.StartAsync(service.Object);
        using var client = app.CreateClient(authenticated: true);
        var body = EditBody();
        body["version"] = 2;

        // Act
        using var response = await client.PutAsJsonAsync($"{Route}/41", body);

        // Assert
        await AssertVersionConflict(response);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?version=0")]
    [InlineData("?version=-1")]
    [InlineData("?version=invalid")]
    public async Task Delete_WithoutPositiveVersion_ReturnsValidationError(string query)
    {
        // Arrange
        var service = new Mock<IEpisodeService>();
        await using var app = await ApiContractTestApp.StartAsync(service.Object);
        using var client = app.CreateClient(authenticated: true);

        // Act
        using var response = await client.DeleteAsync($"{Route}/41{query}");

        // Assert
        await AssertInvalidVersion(response);
        service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Delete_WhenStale_ReturnsConflictWithCurrentVersion()
    {
        // Arrange
        var service = new Mock<IEpisodeService>();
        service.Setup(s => s.DeleteAsync(41, 2)).ReturnsAsync(Result.Failure(EpisodeError.VersionConflict(3)));
        await using var app = await ApiContractTestApp.StartAsync(service.Object);
        using var client = app.CreateClient(authenticated: true);

        // Act
        using var response = await client.DeleteAsync($"{Route}/41?version=2");

        // Assert
        await AssertVersionConflict(response);
    }

    [Fact]
    public async Task Delete_WithCurrentVersion_ReturnsNoContent()
    {
        // Arrange
        var service = new Mock<IEpisodeService>();
        service.Setup(s => s.DeleteAsync(41, 3)).ReturnsAsync(Result.Success());
        await using var app = await ApiContractTestApp.StartAsync(service.Object);
        using var client = app.CreateClient(authenticated: true);

        // Act
        using var response = await client.DeleteAsync($"{Route}/41?version=3");

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await response.Content.ReadAsStringAsync()).ShouldBeEmpty();
    }

    private static async Task AssertVersionConflict(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("status").GetInt32().ShouldBe(409);
        problem.GetProperty("title").GetString().ShouldNotBeNullOrWhiteSpace();
        problem.GetProperty("detail").GetString().ShouldNotBeNullOrWhiteSpace();
        problem.GetProperty("code").GetString().ShouldBe("Episode.VersionConflict");
        problem.GetProperty("currentVersion").GetInt64().ShouldBe(3L);
    }

    private static Dictionary<string, object> EditBody() => new()
    {
        ["title"] = "Editing episodes",
        ["description"] = "An interview about editing",
        ["shortDescription"] = "An interview",
        ["url"] = "https://example.com/episode",
        ["imageUrl"] = "https://example.com/episode.jpg",
        ["publishedAt"] = "2026-01-01T12:00:00Z",
        ["number"] = 41, ["categoryId"] = 1, ["status"] = "draft"
    };

    private static async Task AssertInvalidVersion(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var error = (await response.Content.ReadFromJsonAsync<ValidationErrorResponse>()).ShouldNotBeNull();
        error.Code.ShouldBe("ValidationError");
        error.Message.ShouldNotBeNullOrWhiteSpace();
        error.Errors.Keys.ShouldContain(key => key.EndsWith("version", StringComparison.OrdinalIgnoreCase));
    }

    private static IEpisodeService UnpublishedEpisodes()
    {
        var draft = new EpisodeResponse { Id = 41, Version = 1, Status = "draft", Guests = [new(1, "Draft Guest", null, null, null, false)] };
        var scheduled = new EpisodeResponse { Id = 42, Version = 1, Status = "scheduled", Guests = [new(1, "Scheduled Guest", null, null, null, false)] };
        var service = new Mock<IEpisodeService>();
        service.Setup(s => s.GetByIdAsync(41)).ReturnsAsync(Result.Success(draft));
        service.Setup(s => s.GetByIdAsync(42)).ReturnsAsync(Result.Success(scheduled));
        service.Setup(s => s.GetAllAsync(It.IsAny<AdminEpisodePageRequest>()))
            .ReturnsAsync(Result.Success(PagedResult<EpisodeResponse>.Create([draft, scheduled], 1, 10, 1, 2)));
        return service.Object;
    }
}
