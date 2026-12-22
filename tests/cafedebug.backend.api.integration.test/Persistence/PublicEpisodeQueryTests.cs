using cafedebug.backend.api.integration.test.Fixtures;
using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug.backend.application.Podcasts.Interfaces.Episodes;
using cafedebug.backend.application.Podcasts.Interfaces.Guests;
using cafedebug_backend.domain.Podcasts;
using cafedebug_backend.infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;
using System.Data.Common;
using cafedebug.backend.application.Podcasts.DTOs.Responses;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit.Abstractions;

namespace cafedebug.backend.api.integration.test.Persistence;

[Collection(MySqlCollection.Name)]
public class PublicEpisodeQueryTests(MySqlFixture mysql, ITestOutputHelper output)
{
    [Fact]
    public async Task FilteredPage_RecomputesAfterRescheduleArchiveAndRelease()
    {
        var noon = new DateTimeOffset(2030, 4, 1, 12, 0, 0, TimeSpan.Zero);
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(noon.AddSeconds(-20));
        await using var catalog = await mysql.CreateDatabaseAsync();
        await using var services = catalog.CreateServices(clock);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var episodes = scope.ServiceProvider.GetRequiredService<IEpisodeService>();
        var guests = scope.ServiceProvider.GetRequiredService<IGuestService>();
        var category = new Category("Release");
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        var guest = (await guests.CreateAsync(new CreateGuestRequest { Name = "Noon" })).Value;
        var scheduled = PodcastTestData.EpisodeEdit() with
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PublicReads_ArchiveBetweenQueries_NeverExposeNewPrivateCredits(bool detail)
    {
        var reads = new PublicReads();
        await using var catalog = await mysql.CreateDatabaseAsync();
        await using var services = catalog.CreateServices(reads);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var episodes = scope.ServiceProvider.GetRequiredService<IEpisodeService>();
        var guests = scope.ServiceProvider.GetRequiredService<IGuestService>();
        var category = new Category("Snapshot");
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        var start = (await guests.CreateAsync(new CreateGuestRequest { Name = "Public Person" })).Value;
        var hidden = (await guests.CreateAsync(new CreateGuestRequest { Name = "Private Person" })).Value;
        var request = PodcastTestData.EpisodeEdit() with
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

    [Fact]
    public async Task PublicReads_BatchEveryPanelOnce_AndReuseWarmPagesAndDetail()
    {
        var reads = new PublicReads();
        await using var catalog = await mysql.CreateDatabaseAsync();
        await using var services = catalog.CreateServices(reads);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var episodes = scope.ServiceProvider.GetRequiredService<IEpisodeService>();
        var guests = scope.ServiceProvider.GetRequiredService<IGuestService>();
        var category = new Category("Batch");
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        var guest = (await guests.CreateAsync(new CreateGuestRequest { Name = "Batch Guest" })).Value;
        for (var i = 1; i <= 50; i++)
            (await episodes.CreateAsync(PodcastTestData.EpisodeEdit() with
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

    [Fact]
    public async Task Discovery_FiltersByIdentityAndCoGuestText_RefreshesBothAppearancesAfterRename()
    {
        await using var catalog = await mysql.CreateDatabaseAsync();
        await using var services = catalog.CreateServices();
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
        var request = PodcastTestData.EpisodeEdit() with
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
}
