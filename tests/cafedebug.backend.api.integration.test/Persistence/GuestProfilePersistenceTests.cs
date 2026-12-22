using cafedebug.backend.api.integration.test.Fixtures;
using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug.backend.application.Podcasts.Interfaces.Episodes;
using cafedebug.backend.application.Podcasts.Interfaces.Guests;
using cafedebug_backend.domain.Podcasts;
using cafedebug_backend.domain.Podcasts.Errors;
using cafedebug_backend.infrastructure.Data;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.integration.test.Persistence;

[Collection(MySqlCollection.Name)]
public sealed class GuestProfilePersistenceTests(MySqlFixture mysql)
{
    [Theory]
    [InlineData("draft")]
    [InlineData("published")]
    [InlineData("scheduled")]
    [InlineData("archived")]
    public async Task DeleteAsync_WhenCreditedInAnyState_RequiresManualReconciliation(string status)
    {
        await using var catalog = await mysql.CreateDatabaseAsync();
        await using var services = catalog.CreateServices();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var service = scope.ServiceProvider.GetRequiredService<IGuestService>();
        var episodes = scope.ServiceProvider.GetRequiredService<IEpisodeService>();
        db.Categories.Add(new Category("Technology"));
        await db.SaveChangesAsync();
        var ana = (await service.CreateAsync(new CreateGuestRequest { Name = "Ana" })).Value;
        var other = (await service.CreateAsync(new CreateGuestRequest { Name = "Ana", ConfirmedDuplicateIds = [ana.Id] })).Value;
        var coGuest = (await service.CreateAsync(new CreateGuestRequest { Name = "Bob" })).Value;
        var edit = PodcastTestData.EpisodeEdit() with
        {
            GuestIds = [other.Id, coGuest.Id, ana.Id], Status = status,
            PublishedAt = status == "scheduled" ? DateTime.UtcNow.AddDays(1) : DateTime.UnixEpoch
        };
        var saved = (await episodes.CreateAsync(edit)).Value;

        var conflict = await service.DeleteAsync(other.Id, 1);
        var request = new AdminEpisodePageRequest { GuestId = other.Id };
        var found = (await episodes.GetAllAsync(request)).Value;

        conflict.Error.ShouldBeOfType<GuestHasAppearancesError>().AppearanceCount.ShouldBe(1);
        found.Items.Single().Guests.ShouldBe(saved.Guests);
        var corrected = await episodes.UpdateAsync(saved.Id, edit with { GuestIds = [coGuest.Id, ana.Id] });
        corrected.Value.Guests.Select(g => g.Id).ShouldBe(new[] { coGuest.Id, ana.Id });
        (await episodes.GetAllAsync(request)).Value.TotalCount.ShouldBe(0);
        (await service.GetByIdAsync(other.Id)).Value.ShouldBe(other);
        (await service.DeleteAsync(other.Id, 2)).Error.Code.ShouldBe("Guest.VersionConflict");
        (await service.DeleteAsync(other.Id, 1)).IsSuccess.ShouldBeTrue();
        (await service.GetByIdAsync(other.Id)).IsFailure.ShouldBeTrue();
        (await service.GetByIdAsync(ana.Id)).Value.ShouldBe(ana);
    }

    [Fact]
    public async Task RetireAsync_KeepsExistingCreditsButRequiresReactivationAfterRemoval()
    {
        await using var catalog = await mysql.CreateDatabaseAsync();
        await using var services = catalog.CreateServices();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var service = scope.ServiceProvider.GetRequiredService<IGuestService>();
        var episodes = scope.ServiceProvider.GetRequiredService<IEpisodeService>();
        var a = (await service.CreateAsync(new CreateGuestRequest { Name = "Ana" })).Value;
        var b = (await service.CreateAsync(new CreateGuestRequest { Name = "Bob" })).Value;
        db.Categories.Add(new Category("Technology"));
        await db.SaveChangesAsync();
        var request = PodcastTestData.EpisodeEdit() with { Status = "scheduled", PublishedAt = DateTime.UtcNow.AddDays(1), GuestIds = [a.Id, b.Id] };
        var id = (await episodes.CreateAsync(request)).Value.Id;

        var retired = (await service.ChangeStatusAsync(a.Id, 1, true)).Value;

        retired.IsRetired.ShouldBeTrue();
        (await service.ChangeStatusAsync(a.Id, 1, true)).Error.Code.ShouldBe("Guest.VersionConflict");
        (await service.ChangeStatusAsync(a.Id, 2, true)).Value.ShouldBe(retired);
        (await service.GetAllAsync(new())).Value.Items.Single().Id.ShouldBe(b.Id);
        (await service.GetAllAsync(new() { Status = "retired" })).Value.Items.Single().ShouldBe(retired);
        var duplicate = await service.CreateAsync(new CreateGuestRequest { Name = "Ana" });
        duplicate.Error.ShouldBeOfType<GuestDuplicateError>().Candidates.Single().IsRetired.ShouldBeTrue();
        var corrected = await service.UpdateAsync(a.Id, new UpdateGuestRequest { Version = 2, JobTitle = "Engineer" });
        corrected.Value.IsRetired.ShouldBeTrue();
        var swapped = await episodes.UpdateAsync(id, request with { GuestIds = [b.Id, a.Id] });
        swapped.Value.Guests.Last().IsRetired.ShouldBeTrue();
        (await episodes.UpdateAsync(id, request with { Version = 2, GuestIds = [b.Id] })).IsSuccess.ShouldBeTrue();
        var denied = await episodes.UpdateAsync(id, request with { Version = 3, GuestIds = [b.Id, b.Id, a.Id, 999] });
        denied.Error.ShouldBeOfType<GuestAssignmentError>().Fields.Keys
            .ShouldBe(new[] { "guestIds[1]", "guestIds[2]", "guestIds[3]" });
        (await episodes.GetByIdAsync(id)).Value.Version.ShouldBe(3L);
        (await service.ChangeStatusAsync(a.Id, 3, false)).Value.IsRetired.ShouldBeFalse();
        (await episodes.UpdateAsync(id, request with { Version = 3 })).Value.Guests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task SavePanelAsync_CreateSwapPreserveAndClear_ReloadsOrderedGuests()
    {
        await using var catalog = await mysql.CreateDatabaseAsync();
        await using var services = catalog.CreateServices();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var guests = scope.ServiceProvider.GetRequiredService<IGuestService>();
        var episodes = scope.ServiceProvider.GetRequiredService<IEpisodeService>();
        var ana = (await guests.CreateAsync(new CreateGuestRequest { Name = "Ana" })).Value;
        var bob = (await guests.CreateAsync(new CreateGuestRequest { Name = "Bob" })).Value;
        db.Categories.Add(new Category("Technology"));
        await db.SaveChangesAsync();
        var request = PodcastTestData.EpisodeEdit() with { GuestIds = [bob.Id, ana.Id] };
        var episode = (await episodes.CreateAsync(request)).Value;
        episode.Guests.Select(g => g.Name).ShouldBe(new[] { "Bob", "Ana" });

        var swapped = (await episodes.UpdateAsync(episode.Id, request with { GuestIds = [ana.Id, bob.Id] })).Value;
        var preserved = (await episodes.UpdateAsync(episode.Id, request with { Version = 2, GuestIds = null })).Value;
        using var other = services.CreateScope();
        var reader = other.ServiceProvider.GetRequiredService<IEpisodeService>();

        swapped.Version.ShouldBe(2L);
        preserved.Guests.Select(g => g.Id).ShouldBe(new[] { ana.Id, bob.Id });
        (await reader.GetByIdAsync(episode.Id)).Value.Guests.ShouldBe(preserved.Guests);
        (await reader.GetAllAsync(new())).Value.Items.Single().Guests.ShouldBe(preserved.Guests);
        var cleared = await episodes.UpdateAsync(episode.Id, request with { Version = 3, GuestIds = [] });
        cleared.Value.Guests.ShouldBeEmpty();
        (await guests.GetByIdAsync(bob.Id)).Value.ShouldBe(bob);
    }

    [Fact]
    public async Task ListAsync_FindsNamesakesAcrossPagesWithStableOrder()
    {
        await using var catalog = await mysql.CreateDatabaseAsync();
        await using var services = catalog.CreateServices();
        using var editor = services.CreateScope();
        var guests = editor.ServiceProvider.GetRequiredService<IGuestService>();
        var ana = new CreateGuestRequest { Name = "Ána" };
        var first = (await guests.CreateAsync(ana)).Value;
        var second = (await guests.CreateAsync(ana with { ConfirmedDuplicateIds = [first.Id] })).Value;
        await guests.CreateAsync(new CreateGuestRequest { Name = "Bruno" });

        var search = new GuestPageRequest { Search = "ANA", PageSize = 1, Status = "all" };
        var page = (await guests.GetAllAsync(search)).Value;
        var next = (await guests.GetAllAsync(search with { Page = 2 })).Value;

        page.TotalCount.ShouldBe(2);
        page.PageCount.ShouldBe(2);
        page.Items.Single().ShouldBe(first);
        next.Items.Single().ShouldBe(second);
        var descending = (await guests.GetAllAsync(new GuestPageRequest { Descending = true })).Value;
        descending.Items.First().Name.ShouldBe("Bruno");
        descending.PageSize.ShouldBe(10);
        (await guests.GetAllAsync(new GuestPageRequest { Status = "retired" })).Value.Items.ShouldBeEmpty();
    }
}
