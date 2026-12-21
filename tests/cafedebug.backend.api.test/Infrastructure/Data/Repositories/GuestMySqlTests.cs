using System.Net;
using System.Net.Http.Json;
using cafedebug.backend.api.test.Api.Controllers;
using cafedebug_backend.api.Infrastructure.HealthChecks;
using cafedebug.backend.application.Common.Extensions;
using cafedebug.backend.application.Common.Interfaces;
using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug.backend.application.Podcasts.DTOs.Responses;
using cafedebug.backend.application.Podcasts.Interfaces.Guests;
using cafedebug.backend.application.Podcasts.Interfaces.Episodes;
using cafedebug_backend.domain.Podcasts;
using cafedebug_backend.domain.Podcasts.Errors;
using cafedebug_backend.domain.Podcasts.Repositories;
using cafedebug_backend.infrastructure.Caching;
using cafedebug_backend.infrastructure.Common.Extensions;
using cafedebug_backend.infrastructure.Data;
using cafedebug_backend.infrastructure.Data.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Infrastructure.Data.Repositories;

public class GuestMySqlTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [MySqlFact]
    public async Task DatabaseReadiness_AcceptsStrictPlaybackSchema()
    {
        await using var services = CreateServices();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();

        var result = await CheckDatabaseAsync(db);

        result.Status.ShouldBe(HealthStatus.Healthy);
    }

    [MySqlFact(incompatibleCatalog: true)]
    public async Task DatabaseReadiness_WhenCatalogIsIncompatible_FailsWithoutExposingConnectionDetails()
    {
        await using var services = CreateServices();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();

        var result = await CheckDatabaseAsync(db);

        result.Status.ShouldBe(HealthStatus.Unhealthy);
        result.Exception.ShouldBeNull();
        result.Data.ShouldBeEmpty();
    }

    private static Task<HealthCheckResult> CheckDatabaseAsync(CafedebugContext db) =>
        new DatabaseHealthCheck(db, NullLogger<DatabaseHealthCheck>.Instance)
            .CheckHealthAsync(new HealthCheckContext());

    [MySqlFact]
    public async Task DeferredPlayback_WhenBothFieldsAreNull_ReadsAndEditsTheEpisode()
    {
        await using var services = CreateServices();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var service = scope.ServiceProvider.GetRequiredService<IEpisodeService>();
        var category = new Category("Deferred playback");
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        var edit = GuestProfileTests.EpisodeEdit() with
        {
            Title = "Legacy audio", CategoryId = category.Id, AudioUrl = null, DurationSeconds = null
        };
        var episode = edit.ToEpisode(TimeProvider.System);
        episode.SetSlug(EpisodeSlug.Create("legacy-audio").Value);
        db.Episodes.Add(episode);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        (await CheckDatabaseAsync(db)).Status.ShouldBe(HealthStatus.Healthy);

        var admin = (await service.GetByIdAsync(episode.Id)).Value;
        var detail = (await service.GetPublicEpisodeBySlugAsync(episode.Slug)).Value;
        var list = (await service.GetPublicEpisodesAsync(new PublicEpisodePageRequest { Category = category.Key })).Value;
        var saved = (await service.UpdateAsync(episode.Id, edit with { Title = "Corrected" })).Value;

        admin.AudioUrl.ShouldBeNull();
        admin.DurationSeconds.ShouldBeNull();
        detail.AudioUrl.ShouldBeNull();
        detail.DurationSeconds.ShouldBeNull();
        list.Items.Single().AudioUrl.ShouldBeNull();
        list.Items.Single().DurationSeconds.ShouldBeNull();
        saved.Title.ShouldBe("Corrected");
        saved.AudioUrl.ShouldBeNull();
        saved.DurationSeconds.ShouldBeNull();
    }

    [MySqlFact]
    public async Task HttpWorkflow_CreditsProfilesAndPublicReadsRoundTripThroughMySql()
    {
        var connection = Environment.GetEnvironmentVariable("CAFEDEBUG_GUEST_TEST_DB")!;
        var serverVersion = ServerVersion.AutoDetect(connection);
        await using var app = await EpisodeHttpTestApp.StartAsync(configureServices: services =>
        {
            services.AddDbContext<CafedebugContext>(options => options.UseMySql(connection, serverVersion,
                mysql => mysql.EnableRetryOnFailure(3, TimeSpan.FromSeconds(5), null)));
            services.AddScoped<IEpisodeRepository, EpisodeRepository>();
            services.AddScoped<IGuestRepository, GuestRepository>();
            services.AddScoped<ICategoryRepository, CategoryRepository>();
            services.AddHybridCache();
            services.AddSingleton<ICacheService, HybridCacheService>();
        });
        using var seed = app.Services.CreateScope();
        var db = seed.ServiceProvider.GetRequiredService<CafedebugContext>();
        var category = new Category("HTTP roundtrip");
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        using var editor = app.CreateClient(authenticated: true);
        using var listener = app.CreateClient();
        const string guests = "/api/v1/admin/guests";
        const string episodes = "/api/v1/admin/episodes";
        const string publicEpisodes = "/api/v1/public/episodes";
        var request = GuestProfileTests.EpisodeEdit() with { Title = "HTTP roundtrip", CategoryId = category.Id };

        var first = await Read<EpisodeResponse>(await editor.PostAsJsonAsync<EpisodeRequest>(episodes, request),
            HttpStatusCode.Created);
        first.Guests.ShouldBeEmpty();
        first.Version.ShouldBe(1L);
        var ana = await Read<GuestProfileResponse>(await editor.PostAsJsonAsync(guests, new { name = "Ana HTTP" }),
            HttpStatusCode.Created);
        var bruno = await Read<GuestProfileResponse>(await editor.PostAsJsonAsync(guests, new { name = "Bruno HTTP" }),
            HttpStatusCode.Created);
        var panelPath = $"{episodes}/{first.Id}";
        var second = await Read<EpisodeResponse>(await editor.PostAsJsonAsync<EpisodeRequest>(episodes,
            request with { Title = "Second HTTP episode", Number = 11, GuestIds = [ana.Id] }), HttpStatusCode.Created);
        second.Guests.Single().Id.ShouldBe(ana.Id);
        var panel = await Read<EpisodeResponse>(await editor.PutAsJsonAsync(panelPath, request with { GuestIds = [ana.Id, bruno.Id] }));
        panel.Guests.Select(g => g.Id).ShouldBe(new[] { ana.Id, bruno.Id });
        panel.Version.ShouldBe(2L);
        var panelDetail = $"{publicEpisodes}/{panel.Slug}";
        var secondDetail = $"{publicEpisodes}/{second.Slug}";
        (await Read<PublicEpisodeDetailResponse>(await listener.GetAsync(panelDetail))).Guests.Count.ShouldBe(2);
        (await Read<PublicEpisodeDetailResponse>(await listener.GetAsync(secondDetail))).Guests.Single().Name.ShouldBe(ana.Name);

        using var stale = await editor.PutAsJsonAsync(panelPath, request with { GuestIds = [bruno.Id] });
        stale.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var ordered = await Read<EpisodeResponse>(await editor.PutAsJsonAsync(panelPath,
            request with { Version = 2, GuestIds = [bruno.Id, ana.Id] }));
        ordered.Version.ShouldBe(3L);
        var corrected = await Read<GuestProfileResponse>(await editor.PatchAsJsonAsync($"{guests}/{ana.Id}",
            new { version = ana.Version, name = "Ana Corrected HTTP" }));

        var discovery = $"{publicEpisodes}?guestId={ana.Id}&search=corrected";
        var list = await Read<PublicEpisodeListResponse>(await listener.GetAsync(discovery));
        list.TotalCount.ShouldBe(2);
        (await Read<PublicEpisodeDetailResponse>(await listener.GetAsync(panelDetail))).Guests.Select(g => g.Name)
            .ShouldBe(new[] { bruno.Name, corrected.Name });
        (await Read<PublicEpisodeDetailResponse>(await listener.GetAsync(secondDetail))).Guests.Single().Name.ShouldBe(corrected.Name);

        var removed = await Read<EpisodeResponse>(await editor.PutAsJsonAsync(panelPath,
            request with { Version = 3, GuestIds = [bruno.Id] }));
        removed.Guests.Single().Id.ShouldBe(bruno.Id);
        var remaining = await Read<PublicEpisodeListResponse>(await listener.GetAsync(discovery));
        remaining.Items.Single().Slug.ShouldBe(second.Slug);

        static async Task<T> Read<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
            where T : class
        {
            using (response)
            {
                response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync());
                return (await response.Content.ReadFromJsonAsync<T>()).ShouldNotBeNull();
            }
        }
    }

    [MySqlFact]
    public async Task MetadataEdit_WhenEngagementCommitsAfterReading_PreservesCountersAndCredits()
    {
        var pause = new PauseFirstSave();
        await using var services = CreateServices(pause);
        using var editor = services.CreateScope();
        using var listener = services.CreateScope();
        var db = editor.ServiceProvider.GetRequiredService<CafedebugContext>();
        var episodes = editor.ServiceProvider.GetRequiredService<IEpisodeService>();
        var guests = editor.ServiceProvider.GetRequiredService<IGuestService>();
        var engagement = listener.ServiceProvider.GetRequiredService<CafedebugContext>();
        var category = new Category("Engagement");
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        var guest = (await guests.CreateAsync(new CreateGuestRequest { Name = "Guest with counters" })).Value;
        var request = GuestProfileTests.EpisodeEdit() with
        {
            CategoryId = category.Id, Title = "Engagement test", GuestIds = [guest.Id]
        };
        var original = (await episodes.CreateAsync(request)).Value;
        pause.Enabled = true;

        var save = episodes.UpdateAsync(original.Id, request with { Title = "Editorial change", GuestIds = null });
        await pause.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            await engagement.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE Episode SET `View` = `View` + 42, `Like` = `Like` + 7 WHERE Id = {original.Id}");
        }
        finally
        {
            pause.Release.TrySetResult();
        }

        (await save).IsSuccess.ShouldBeTrue();
        using var fresh = services.CreateScope();
        var saved = (await fresh.ServiceProvider.GetRequiredService<IEpisodeService>().GetByIdAsync(original.Id)).Value;
        saved.Views.ShouldBe(42L);
        saved.Likes.ShouldBe(7L);
        saved.Version.ShouldBe(2L);
        saved.Title.ShouldBe("Editorial change");
        saved.Guests.ShouldBe(original.Guests);
    }

    [MySqlFact]
    public async Task CreateAsync_WhenLockReleaseTimesOut_DoesNotReplayCommittedInsert()
    {
        await using var services = CreateServices(new FailFirstRelease());
        using var scope = services.CreateScope();
        var guests = scope.ServiceProvider.GetRequiredService<IGuestService>();

        var saved = await guests.CreateAsync(new CreateGuestRequest { Name = "Committed guest" });

        saved.IsSuccess.ShouldBeTrue();
        using var fresh = services.CreateScope();
        var reader = fresh.ServiceProvider.GetRequiredService<IGuestService>();
        (await reader.GetAllAsync(new GuestPageRequest { Search = "Committed guest" })).Value.Items.Single()
            .ShouldBe(saved.Value);
    }

    private sealed class FailFirstRelease : DbCommandInterceptor
    {
        private bool _failed;

        public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            if (!_failed && command.CommandText.Contains("RELEASE_LOCK"))
            {
                _failed = true;
                throw new TimeoutException("Lost lock release acknowledgement.");
            }
            return ValueTask.FromResult(result);
        }
    }

    [MySqlFact]
    public async Task PanelEdits_FromSameVersion_CommitExactlyOneCompletePanel()
    {
        var pause = new PauseFirstSave();
        await using var services = CreateServices(pause, new ObserveCompetingLock(pause));
        using var first = services.CreateScope();
        using var second = services.CreateScope();
        var db = first.ServiceProvider.GetRequiredService<CafedebugContext>();
        var editor = first.ServiceProvider.GetRequiredService<IEpisodeService>();
        var competitor = second.ServiceProvider.GetRequiredService<IEpisodeService>();
        var guests = first.ServiceProvider.GetRequiredService<IGuestService>();
        var category = new Category("Competing edits");
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        var a = (await guests.CreateAsync(new CreateGuestRequest { Name = "Credit One" })).Value;
        var b = (await guests.CreateAsync(new CreateGuestRequest { Name = "Credit Two" })).Value;
        var request = GuestProfileTests.EpisodeEdit() with
        {
            CategoryId = category.Id, Title = "Competing edits", GuestIds = [a.Id, b.Id]
        };
        var created = (await editor.CreateAsync(request)).Value;
        pause.Enabled = true;

        var winner = editor.UpdateAsync(created.Id, request with { GuestIds = [b.Id, a.Id] });
        await pause.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var loser = competitor.UpdateAsync(created.Id, request with { Title = "Lost edit", GuestIds = [a.Id] });
        await Task.WhenAll(winner, loser).WaitAsync(TimeSpan.FromSeconds(10));

        winner.Result.Value.Version.ShouldBe(2L);
        loser.Result.Error.Code.ShouldBe("Episode.VersionConflict");
        (await competitor.DeleteAsync(created.Id, 1)).Error.Code.ShouldBe("Episode.VersionConflict");
        using var fresh = services.CreateScope();
        var saved = (await fresh.ServiceProvider.GetRequiredService<IEpisodeService>().GetByIdAsync(created.Id)).Value;
        saved.Title.ShouldBe(created.Title);
        saved.Guests.Select(g => g.Id).ShouldBe(new[] { b.Id, a.Id });
        saved.Version.ShouldBe(2L);
    }

    [MySqlFact]
    public async Task FilteredPage_RecomputesAfterRescheduleArchiveAndRelease()
    {
        var noon = new DateTimeOffset(2030, 4, 1, 12, 0, 0, TimeSpan.Zero);
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(noon.AddSeconds(-20));
        await using var services = CreateServices(clock);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var episodes = scope.ServiceProvider.GetRequiredService<IEpisodeService>();
        var guests = scope.ServiceProvider.GetRequiredService<IGuestService>();
        var category = new Category("Release");
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        var guest = (await guests.CreateAsync(new CreateGuestRequest { Name = "Noon" })).Value;
        var scheduled = GuestProfileTests.EpisodeEdit() with
        {
            Title = "Release", CategoryId = category.Id, GuestIds = [guest.Id],
            Status = "scheduled", PublishedAt = noon.UtcDateTime
        };
        var created = (await episodes.CreateAsync(scheduled)).Value;
        var request = new PublicEpisodePageRequest { GuestId = guest.Id };
        async Task<PublicEpisodeListResponse> Page() => (await episodes.GetPublicEpisodesAsync(request)).Value;

        (await Page()).Items.ShouldBeEmpty();
        (await Page()).NextReleaseUtc.ShouldBe(noon.UtcDateTime);
        (await episodes.UpdateAsync(created.Id, scheduled with { PublishedAt = noon.AddMinutes(1).UtcDateTime })).IsSuccess.ShouldBeTrue();
        (await Page()).NextReleaseUtc.ShouldBe(noon.AddMinutes(1).UtcDateTime);
        (await episodes.UpdateAsync(created.Id, scheduled with { Version = 2, Status = "archived" })).IsSuccess.ShouldBeTrue();
        (await Page()).NextReleaseUtc.ShouldBeNull();
        (await episodes.UpdateAsync(created.Id, scheduled with { Version = 3 })).IsSuccess.ShouldBeTrue();
        (await Page()).Items.ShouldBeEmpty();
        clock.Advance(TimeSpan.FromSeconds(10));
        (await Page()).Items.ShouldBeEmpty();
        clock.Advance(TimeSpan.FromSeconds(10));
        (await Page()).Items.Single().Guests.Single().Id.ShouldBe(guest.Id);
    }

    [MySqlFact]
    public async Task PublicReads_ArchiveBetweenQueries_NeverExposeNewPrivateCredits()
    {
        var reads = new PublicReads();
        await using var services = CreateServices(reads);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var episodes = scope.ServiceProvider.GetRequiredService<IEpisodeService>();
        var guests = scope.ServiceProvider.GetRequiredService<IGuestService>();
        var category = new Category("Snapshot");
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        var start = (await guests.CreateAsync(new CreateGuestRequest { Name = "Public Person" })).Value;
        var hidden = (await guests.CreateAsync(new CreateGuestRequest { Name = "Private Person" })).Value;
        foreach (var detail in new[] { false, true })
        {
            var request = GuestProfileTests.EpisodeEdit() with
            {
                CategoryId = category.Id, Title = $"Snapshot {detail}", GuestIds = [start.Id]
            };
            var created = (await episodes.CreateAsync(request)).Value;
            reads.BeforePanel = async () =>
            {
                using var writer = services.CreateScope();
                var editor = writer.ServiceProvider.GetRequiredService<IEpisodeService>();
                var archived = await editor.UpdateAsync(created.Id, request with
                {
                    Status = "archived", GuestIds = [hidden.Id]
                });
                archived.Value.Guests.Single().Id.ShouldBe(hidden.Id);
            };

            var observed = detail
                ? (await episodes.GetPublicEpisodeBySlugAsync(created.Slug)).Value.Guests.Single().Id
                : (await episodes.GetPublicEpisodesAsync(new PublicEpisodePageRequest { Category = category.Key }))
                    .Value.Items.Single().Guests.Single().Id;

            reads.BeforePanel.ShouldBeNull();
            observed.ShouldBe(start.Id);
            (await episodes.GetPublicEpisodeSlugByIdAsync(created.Id)).IsFailure.ShouldBeTrue();
        }
    }

    [MySqlFact]
    public async Task PublicReads_BatchEveryPanelOnce_AndReuseWarmPagesAndDetail()
    {
        var reads = new PublicReads();
        await using var services = CreateServices(reads);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var episodes = scope.ServiceProvider.GetRequiredService<IEpisodeService>();
        var guests = scope.ServiceProvider.GetRequiredService<IGuestService>();
        var category = new Category("Batch");
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        var guest = (await guests.CreateAsync(new CreateGuestRequest { Name = "Batch Guest" })).Value;
        for (var i = 1; i <= 50; i++)
            (await episodes.CreateAsync(GuestProfileTests.EpisodeEdit() with
            {
                Title = $"Batch {i}", Number = i, CategoryId = category.Id, GuestIds = [guest.Id]
            })).IsSuccess.ShouldBeTrue();

        foreach (var size in new[] { 1, 50 })
        {
            var request = new PublicEpisodePageRequest { Category = category.Key, PageSize = size };
            reads.Sql.Clear();
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var page = (await episodes.GetPublicEpisodesAsync(request)).Value;
            timer.Stop();
            page.Items.Count.ShouldBe(size);
            page.TotalCount.ShouldBe(50);
            page.Items.All(e => e.Guests.Single().Id == guest.Id).ShouldBeTrue();
            reads.Sql.Count.ShouldBe(4);
            reads.Sql.Count(PublicReads.Panel).ShouldBe(1);
            reads.Sql.Count(s => s.Contains("COUNT(")).ShouldBe(1);
            reads.Sql.Count(s => s.Contains("MIN(")).ShouldBe(1);
            output.WriteLine($"Cold page {size}: 4 queries, 1 guest batch, {timer.Elapsed.TotalMilliseconds:F2} ms");
            reads.Sql.Clear();
            await episodes.GetPublicEpisodesAsync(request);
            reads.Sql.ShouldBeEmpty();
        }

        var empty = new PublicEpisodePageRequest { Category = "absent" };
        (await episodes.GetPublicEpisodesAsync(empty)).Value.Items.ShouldBeEmpty();
        reads.Sql.Count.ShouldBe(2);
        reads.Sql.Any(PublicReads.Panel).ShouldBeFalse();
        var slug = (await episodes.GetPublicEpisodesAsync(new PublicEpisodePageRequest { Category = category.Key })).Value.Items.First().Slug;
        reads.Sql.Clear();
        (await episodes.GetPublicEpisodeBySlugAsync(slug)).Value.Guests.Single().Id.ShouldBe(guest.Id);
        reads.Sql.Count.ShouldBe(2);
        reads.Sql.Clear();
        await episodes.GetPublicEpisodeBySlugAsync(slug);
        reads.Sql.ShouldBeEmpty();
    }

    private sealed class PublicReads : DbCommandInterceptor
    {
        public Func<Task>? BeforePanel { get; set; }
        public List<string> Sql { get; } = [];
        public static bool Panel(string sql) => sql.Contains("INNER JOIN `Guest`");

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Sql.Add(command.CommandText);
            if (Panel(command.CommandText) && BeforePanel is { } change)
            {
                BeforePanel = null;
                await change();
            }
            return result;
        }
    }

    [MySqlFact]
    public async Task Discovery_FiltersByIdentityAndCoGuestText_RefreshesBothAppearancesAfterRename()
    {
        await using var services = CreateServices();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var episodes = scope.ServiceProvider.GetRequiredService<IEpisodeService>();
        var guests = scope.ServiceProvider.GetRequiredService<IGuestService>();
        var category = new Category("Discovery");
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        var ana = (await guests.CreateAsync(new CreateGuestRequest { Name = "Ána Silva", Company = "InvisibleCo" })).Value;
        var namesake = (await guests.CreateAsync(new CreateGuestRequest { Name = "Ana Silva", ConfirmedDuplicateIds = [ana.Id] })).Value;
        var bob = (await guests.CreateAsync(new CreateGuestRequest { Name = "Bruno Silva %_!" })).Value;
        var request = GuestProfileTests.EpisodeEdit() with
        {
            Title = "Discovery first", CategoryId = category.Id, GuestIds = [bob.Id, ana.Id]
        };
        var first = (await episodes.CreateAsync(request)).Value;
        var second = (await episodes.CreateAsync(request with { Title = "Discovery second", Number = 30, GuestIds = [ana.Id] })).Value;
        var query = new PublicEpisodePageRequest { Category = category.Key, GuestId = ana.Id };
        async Task<PublicEpisodeListResponse> List(PublicEpisodePageRequest filter) =>
            (await episodes.GetPublicEpisodesAsync(filter)).Value;

        (await List(query)).TotalCount.ShouldBe(2);
        (await List(query with { GuestId = namesake.Id })).TotalCount.ShouldBe(0);
        (await List(query with { GuestId = 99999 })).Items.ShouldBeEmpty();
        (await List(query with { Search = "InvisibleCo" })).Items.ShouldBeEmpty();
        (await List(query with { Search = "silva" })).TotalCount.ShouldBe(2);
        (await List(query with { Search = "%_!" })).Items.Single().Slug.ShouldBe(first.Slug);
        (await List(query with { Search = "bruno" })).Items.Single().Guests.Select(g => g.Id).ShouldBe(new[] { bob.Id, ana.Id });
        var oldName = query with { Search = "ana silva" };
        var newName = query with { Search = "renamed" };
        var allGuests = query with { GuestId = null };
        (await List(allGuests)).Items.Select(e => e.Guests.Last().Name).ShouldBe(new[] { ana.Name, ana.Name });
        (await List(oldName)).TotalCount.ShouldBe(2);
        (await List(newName)).TotalCount.ShouldBe(0);
        (await episodes.GetPublicEpisodeBySlugAsync(first.Slug)).Value.Guests.Last().Name.ShouldBe(ana.Name);

        (await guests.UpdateAsync(ana.Id, new UpdateGuestRequest { Version = 1, Name = "Renamed" })).IsSuccess.ShouldBeTrue();

        using var staleEditor = services.CreateScope();
        var profiles = staleEditor.ServiceProvider.GetRequiredService<IGuestService>();
        var stale = await profiles.UpdateAsync(ana.Id, new UpdateGuestRequest { Version = 1, Name = "Stale name" });
        stale.Error.Code.ShouldBe("Guest.VersionConflict");
        (await profiles.ChangeStatusAsync(ana.Id, 1, true)).Error.Code.ShouldBe("Guest.VersionConflict");
        (await profiles.DeleteAsync(ana.Id, 1)).Error.Code.ShouldBe("Guest.VersionConflict");
        (await profiles.GetByIdAsync(namesake.Id)).Value.ShouldBe(namesake);
        (await List(allGuests)).Items.Select(e => e.Guests.Last().Name).ShouldBe(new[] { "Renamed", "Renamed" });

        (await List(oldName)).TotalCount.ShouldBe(0);
        (await List(newName)).TotalCount.ShouldBe(2);
        (await List(query)).Items.All(e => e.Guests.Last().Name == "Renamed").ShouldBeTrue();
        (await episodes.GetPublicEpisodeBySlugAsync(first.Slug)).Value.Guests.Select(g => g.Name)
            .ShouldBe(new[] { bob.Name, "Renamed" });
        var reader = staleEditor.ServiceProvider.GetRequiredService<IEpisodeService>();
        foreach (var original in new[] { first, second })
        {
            var saved = (await reader.GetByIdAsync(original.Id)).Value;
            saved.Version.ShouldBe(original.Version);
            saved.Guests.Last().Name.ShouldBe("Renamed");
        }
        (await guests.ChangeStatusAsync(ana.Id, 2, true)).IsSuccess.ShouldBeTrue();
        (await profiles.ChangeStatusAsync(ana.Id, 2, false)).Error.Code.ShouldBe("Guest.VersionConflict");
        (await profiles.GetByIdAsync(ana.Id)).Value.IsRetired.ShouldBeTrue();
        (await List(newName)).TotalCount.ShouldBe(2);
    }

    [MySqlFact]
    public async Task AssignmentAndLifecycleWrites_SerializeBothCommitOrders()
    {
        foreach (var delete in new[] { false, true })
        foreach (var assignFirst in new[] { true, false })
        {
            var pause = new PauseFirstSave();
            var observe = new ObserveCompetingLock(pause);
            await using var services = CreateServices(pause, observe);
            using var editor = services.CreateScope();
            using var other = services.CreateScope();
            var db = editor.ServiceProvider.GetRequiredService<CafedebugContext>();
            var episodes = editor.ServiceProvider.GetRequiredService<IEpisodeService>();
            var guests = other.ServiceProvider.GetRequiredService<IGuestService>();
            var label = $"race-{delete}-{assignFirst}";
            var category = new Category(label);
            db.Categories.Add(category);
            await db.SaveChangesAsync();
            var guest = (await guests.CreateAsync(new CreateGuestRequest { Name = label })).Value;
            var request = GuestProfileTests.EpisodeEdit() with
            {
                CategoryId = category.Id, Title = $"Interview {label}", GuestIds = [guest.Id]
            };

            async Task<cafedebug_backend.domain.Shared.Result> Lifecycle() => delete
                ? await guests.DeleteAsync(guest.Id, 1) : await guests.ChangeStatusAsync(guest.Id, 1, true);
            pause.Enabled = true;
            var assignment = assignFirst ? episodes.CreateAsync(request) : null;
            var change = assignFirst ? null : Lifecycle();
            await pause.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
            assignment ??= episodes.CreateAsync(request);
            change ??= Lifecycle();
            await Task.WhenAll(assignment, change).WaitAsync(TimeSpan.FromSeconds(10));

            var found = (await episodes.GetAllAsync(new AdminEpisodePageRequest { GuestId = guest.Id, Search = "Interview" })).Value;
            if (assignFirst)
            {
                assignment.Result.IsSuccess.ShouldBeTrue();
                found.Items.Single().Guests.Single().Id.ShouldBe(guest.Id);
                if (delete)
                    change.Result.Error.Code.ShouldBe("Guest.HasAppearances");
                else
                    found.Items.Single().Guests.Single().IsRetired.ShouldBeTrue();
            }
            else
            {
                change.Result.IsSuccess.ShouldBeTrue();
                assignment.Result.Error.ShouldBeOfType<GuestAssignmentError>();
                found.TotalCount.ShouldBe(0);
                (await db.Episodes.AnyAsync(e => e.Title == request.Title)).ShouldBeFalse();
            }
        }
    }

    private sealed class PauseFirstSave : SaveChangesInterceptor
    {
        public bool Enabled { get; set; }
        public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Enabled && Waiting.TrySetResult())
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
            return result;
        }
    }

    private sealed class ObserveCompetingLock(PauseFirstSave first) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (first.Waiting.Task.IsCompleted && command.CommandText.Contains("FOR UPDATE"))
                first.Release.TrySetResult();
            return ValueTask.FromResult(result);
        }
    }

    [MySqlFact]
    public async Task PanelSwap_RollsBackOnFailedReplacement_ThenCascadesOnlyCredits()
    {
        await using var services = CreateServices();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var guests = scope.ServiceProvider.GetRequiredService<IGuestService>();
        var episodes = scope.ServiceProvider.GetRequiredService<IEpisodeService>();
        var category = new Category("Panels");
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        var a = (await guests.CreateAsync(new CreateGuestRequest { Name = "Panel A" })).Value;
        var b = (await guests.CreateAsync(new CreateGuestRequest { Name = "Panel B" })).Value;
        var request = GuestProfileTests.EpisodeEdit() with { CategoryId = category.Id, GuestIds = [a.Id, b.Id] };
        var created = (await episodes.CreateAsync(request)).Value;
        var swap = request with { Title = "Reordered", GuestIds = [b.Id, a.Id] };
        await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER fail_panel BEFORE INSERT ON EpisodeGuest FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='Forced failure'");

        try
        {
            await Should.ThrowAsync<DbUpdateException>(() => episodes.UpdateAsync(created.Id, swap));
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_panel");
        }

        using var fresh = services.CreateScope();
        var reader = fresh.ServiceProvider.GetRequiredService<IEpisodeService>();
        var saved = (await reader.GetByIdAsync(created.Id)).Value;
        saved.Title.ShouldBe(created.Title);
        saved.Version.ShouldBe(1L);
        saved.Guests.ShouldBe(created.Guests);
        (await episodes.UpdateAsync(created.Id, swap)).Value.Guests.Select(g => g.Id).ShouldBe(swap.GuestIds!);
        (await episodes.UpdateAsync(created.Id, request)).Error.Code.ShouldBe("Episode.VersionConflict");
        (await episodes.DeleteAsync(created.Id, 2)).IsSuccess.ShouldBeTrue();
        (await db.EpisodeGuests.AnyAsync(x => x.EpisodeId == created.Id)).ShouldBeFalse();
        (await guests.GetByIdAsync(a.Id)).Value.ShouldBe(a);
    }

    [MySqlFact]
    public async Task UpdateAsync_WhenTwoSessionsEditSameVersion_OnlyWinnerChangesSearchResults()
    {
        await using var services = CreateServices();
        using var first = services.CreateScope();
        using var second = services.CreateScope();
        var a = first.ServiceProvider.GetRequiredService<IGuestService>();
        var b = second.ServiceProvider.GetRequiredService<IGuestService>();
        var saved = (await a.CreateAsync(new CreateGuestRequest { Name = "Álvaro" })).Value;
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var edits = new[] { a, b }.Select(async (service, index) =>
        {
            await start.Task;
            return await service.UpdateAsync(saved.Id, new UpdateGuestRequest { Version = 1, Company = $"Company {index}" });
        }).ToArray();

        start.SetResult();
        var results = await Task.WhenAll(edits);

        var winner = results.Single(r => r.IsSuccess).Value;
        winner.Version.ShouldBe(2L);
        results.Single(r => r.IsFailure).Error.Code.ShouldBe("Guest.VersionConflict");
        var found = (await b.GetAllAsync(new GuestPageRequest { Search = "ALVARO" })).Value;
        found.Items.Single().ShouldBe(winner);
    }

    private sealed class MySqlFactAttribute : FactAttribute
    {
        public MySqlFactAttribute(bool incompatibleCatalog = false)
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CAFEDEBUG_GUEST_TEST_DB")))
                Skip = "Run scripts/test-episode-guests-mysql.sh against disposable MySQL.";
            else if (incompatibleCatalog && Environment.GetEnvironmentVariable("CAFEDEBUG_INCOMPATIBLE_CATALOG_FIXTURE") != "1")
                Skip = "Requires the incompatible schema fixture prepared by the MySQL test script.";
        }
    }

    private static ServiceProvider CreateServices(params IInterceptor[] interceptors) =>
        CreateServices(TimeProvider.System, interceptors);

    private static ServiceProvider CreateServices(TimeProvider clock, params IInterceptor[] interceptors)
    {
        var connection = Environment.GetEnvironmentVariable("CAFEDEBUG_GUEST_TEST_DB")!;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(clock);
        services.AddDbContext<CafedebugContext>(options => options.AddInterceptors(interceptors).UseMySql(connection,
            ServerVersion.AutoDetect(connection), mysql => mysql.EnableRetryOnFailure(3, TimeSpan.FromSeconds(5), null)));
        services.AddApplicationServices();
        services.AddInfrastructureServices();
        return services.BuildServiceProvider();
    }

    [MySqlFact]
    public async Task CreateAsync_WhenTwoEditorsSaveSameNewIdentity_RequiresFreshReview()
    {
        await using var services = CreateServices();
        using var first = services.CreateScope();
        using var second = services.CreateScope();
        var a = first.ServiceProvider.GetRequiredService<IGuestService>();
        var b = second.ServiceProvider.GetRequiredService<IGuestService>();
        var request = new CreateGuestRequest { Name = "José Silva" };
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = new[] { a, b }.Select(async service =>
        {
            await gate.Task;
            return await service.CreateAsync(request);
        }).ToArray();

        gate.SetResult();
        var results = await Task.WhenAll(writes);

        var winner = results.Single(r => r.IsSuccess).Value;
        var review = results.Single(r => r.IsFailure).Error.ShouldBeOfType<GuestDuplicateError>();
        review.Candidates.Single().Id.ShouldBe(winner.Id);
        var confirmed = request with { ConfirmedDuplicateIds = [winner.Id] };
        var third = (await a.CreateAsync(confirmed)).Value;
        var changed = await b.CreateAsync(confirmed);
        changed.Error.ShouldBeOfType<GuestDuplicateError>().Candidates.Select(g => g.Id)
            .ShouldBe(new[] { winner.Id, third.Id });
    }
}
