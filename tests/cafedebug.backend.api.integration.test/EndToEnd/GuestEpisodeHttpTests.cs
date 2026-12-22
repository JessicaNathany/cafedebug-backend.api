using System.Net;
using System.Net.Http.Json;
using cafedebug.backend.api.integration.test.Fixtures;
using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug.backend.application.Podcasts.DTOs.Responses;
using cafedebug_backend.domain.Podcasts;
using cafedebug_backend.infrastructure.Data;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.integration.test.EndToEnd;

[Collection(MySqlCollection.Name)]
public sealed class GuestEpisodeHttpTests(MySqlFixture mysql)
{
    private const string Guests = "/api/v1/admin/guests";
    private const string Episodes = "/api/v1/admin/episodes";
    private const string PublicEpisodes = "/api/v1/public/episodes";

    [Fact]
    public async Task CreateEpisode_WithoutBearerToken_ReturnsUnauthorized()
    {
        await using var database = await mysql.CreateDatabaseAsync();
        await using var api = new ApiTestFactory(database.ConnectionString);
        using var listener = api.CreateAnonymousClient();
        var request = PodcastTestData.EpisodeEdit(await SeedCategoryAsync(api));

        using var response = await listener.PostAsJsonAsync<EpisodeRequest>(Episodes, request);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task CreateEpisode_WhenNoGuestsAreSupplied_PersistsEmptyPanel()
    {
        await using var database = await mysql.CreateDatabaseAsync();
        await using var api = new ApiTestFactory(database.ConnectionString);
        using var editor = api.CreateAuthenticatedClient();
        var request = PodcastTestData.EpisodeEdit(await SeedCategoryAsync(api));

        using var response = await editor.PostAsJsonAsync<EpisodeRequest>(Episodes, request);

        var created = await ReadAsync<EpisodeResponse>(response, HttpStatusCode.Created);
        created.Guests.ShouldBeEmpty();
        created.Version.ShouldBe(1L);
        using var detail = await editor.GetAsync($"{Episodes}/{created.Id}");
        (await ReadAsync<EpisodeResponse>(detail)).Guests.ShouldBeEmpty();
    }

    [Fact]
    public async Task ReplacePanel_WhenEditedInOrder_RejectsStaleVersionAndPublishesNewOrder()
    {
        await using var database = await mysql.CreateDatabaseAsync();
        await using var api = new ApiTestFactory(database.ConnectionString);
        using var editor = api.CreateAuthenticatedClient();
        using var listener = api.CreateAnonymousClient();
        var request = PodcastTestData.EpisodeEdit(await SeedCategoryAsync(api));
        var ana = await CreateGuestAsync(editor, "Ana HTTP");
        var bruno = await CreateGuestAsync(editor, "Bruno HTTP");
        var original = await CreateEpisodeAsync(editor, request);
        var path = $"{Episodes}/{original.Id}";
        using var assignedResponse = await editor.PutAsJsonAsync(path, request with { GuestIds = [ana.Id, bruno.Id] });
        var assigned = await ReadAsync<EpisodeResponse>(assignedResponse);

        assigned.Guests.Select(guest => guest.Id).ShouldBe([ana.Id, bruno.Id]);
        assigned.Version.ShouldBe(2L);
        using var warmDetail = await listener.GetAsync($"{PublicEpisodes}/{assigned.Slug}");
        (await ReadAsync<PublicEpisodeDetailResponse>(warmDetail)).Guests.Count.ShouldBe(2);
        using var stale = await editor.PutAsJsonAsync(path, request with { GuestIds = [bruno.Id] });
        stale.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        using var reorderedResponse = await editor.PutAsJsonAsync(path,
            request with { Version = assigned.Version, GuestIds = [bruno.Id, ana.Id] });

        var reordered = await ReadAsync<EpisodeResponse>(reorderedResponse);
        reordered.Version.ShouldBe(3L);
        using var detail = await listener.GetAsync($"{PublicEpisodes}/{reordered.Slug}");
        (await ReadAsync<PublicEpisodeDetailResponse>(detail)).Guests.Select(guest => guest.Name)
            .ShouldBe([bruno.Name, ana.Name]);
    }

    [Fact]
    public async Task CorrectGuest_WhenPublicDetailsAreCached_RefreshesBothAppearances()
    {
        await using var database = await mysql.CreateDatabaseAsync();
        await using var api = new ApiTestFactory(database.ConnectionString);
        using var editor = api.CreateAuthenticatedClient();
        using var listener = api.CreateAnonymousClient();
        var request = PodcastTestData.EpisodeEdit(await SeedCategoryAsync(api));
        var ana = await CreateGuestAsync(editor, "Ana HTTP");
        var bruno = await CreateGuestAsync(editor, "Bruno HTTP");
        var panel = await CreateEpisodeAsync(editor, request with { GuestIds = [bruno.Id, ana.Id] });
        var second = await CreateEpisodeAsync(editor,
            request with { Title = "Second HTTP episode", Number = 11, GuestIds = [ana.Id] });
        second.Guests.Single().Id.ShouldBe(ana.Id);
        using var firstBefore = await listener.GetAsync($"{PublicEpisodes}/{panel.Slug}");
        using var secondBefore = await listener.GetAsync($"{PublicEpisodes}/{second.Slug}");
        (await ReadAsync<PublicEpisodeDetailResponse>(firstBefore)).Guests.Last().Name.ShouldBe(ana.Name);
        (await ReadAsync<PublicEpisodeDetailResponse>(secondBefore)).Guests.Single().Name.ShouldBe(ana.Name);

        using var correction = await editor.PatchAsJsonAsync($"{Guests}/{ana.Id}",
            new { version = ana.Version, name = "Ana Corrected HTTP" });

        var corrected = await ReadAsync<GuestProfileResponse>(correction);
        using var firstAfter = await listener.GetAsync($"{PublicEpisodes}/{panel.Slug}");
        using var secondAfter = await listener.GetAsync($"{PublicEpisodes}/{second.Slug}");
        (await ReadAsync<PublicEpisodeDetailResponse>(firstAfter)).Guests.Select(guest => guest.Name)
            .ShouldBe([bruno.Name, corrected.Name]);
        (await ReadAsync<PublicEpisodeDetailResponse>(secondAfter)).Guests.Single().Name.ShouldBe(corrected.Name);

        using var search = await listener.GetAsync($"{PublicEpisodes}?guestId={ana.Id}&search=corrected");
        (await ReadAsync<PublicEpisodeListResponse>(search)).TotalCount.ShouldBe(2);
    }

    [Fact]
    public async Task RemoveGuest_WhenTwoEpisodesCreditGuest_KeepsOtherAppearanceInDiscovery()
    {
        await using var database = await mysql.CreateDatabaseAsync();
        await using var api = new ApiTestFactory(database.ConnectionString);
        using var editor = api.CreateAuthenticatedClient();
        using var listener = api.CreateAnonymousClient();
        var request = PodcastTestData.EpisodeEdit(await SeedCategoryAsync(api));
        var ana = await CreateGuestAsync(editor, "Ana Corrected HTTP");
        var bruno = await CreateGuestAsync(editor, "Bruno HTTP");
        var panel = await CreateEpisodeAsync(editor, request with { GuestIds = [bruno.Id, ana.Id] });
        var second = await CreateEpisodeAsync(editor,
            request with { Title = "Second HTTP episode", Number = 11, GuestIds = [ana.Id] });
        var path = $"{PublicEpisodes}?guestId={ana.Id}&search=corrected";
        using var warmSearch = await listener.GetAsync(path);
        (await ReadAsync<PublicEpisodeListResponse>(warmSearch)).TotalCount.ShouldBe(2);

        using var removal = await editor.PutAsJsonAsync($"{Episodes}/{panel.Id}", request with { GuestIds = [bruno.Id] });

        (await ReadAsync<EpisodeResponse>(removal)).Guests.Single().Id.ShouldBe(bruno.Id);
        using var search = await listener.GetAsync(path);
        (await ReadAsync<PublicEpisodeListResponse>(search)).Items.Single().Slug.ShouldBe(second.Slug);
    }

    private static async Task<int> SeedCategoryAsync(ApiTestFactory api)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var category = new Category("HTTP roundtrip");
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        return category.Id;
    }

    private static async Task<GuestProfileResponse> CreateGuestAsync(HttpClient editor, string name)
    {
        using var response = await editor.PostAsJsonAsync(Guests, new { name });
        return await ReadAsync<GuestProfileResponse>(response, HttpStatusCode.Created);
    }

    private static async Task<EpisodeResponse> CreateEpisodeAsync(HttpClient editor, EpisodeRequest request)
    {
        using var response = await editor.PostAsJsonAsync(Episodes, request);
        return await ReadAsync<EpisodeResponse>(response, HttpStatusCode.Created);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
        where T : class
    {
        response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>()).ShouldNotBeNull();
    }
}
