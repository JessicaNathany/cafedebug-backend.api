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
using cafedebug_backend.domain.Podcasts.Errors;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace cafedebug.backend.api.integration.test.Persistence;

[Collection(MySqlCollection.Name)]
public class GuestEpisodeWriteTests(MySqlFixture mysql)
{
    [Fact]
    public async Task MetadataEdit_WhenEngagementCommitsAfterReading_PreservesCountersAndCredits()
    {
        var pause = new PauseFirstSave();
        await using var catalog = await mysql.CreateDatabaseAsync();
        await using var services = catalog.CreateServices(pause);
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
        var request = PodcastTestData.EpisodeEdit() with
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

    [Fact]
    public async Task CreateAsync_WhenLockReleaseTimesOut_DoesNotReplayCommittedInsert()
    {
        await using var catalog = await mysql.CreateDatabaseAsync();
        await using var services = catalog.CreateServices(new FailFirstRelease());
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

    [Fact]
    public async Task PanelEdits_FromSameVersion_CommitExactlyOneCompletePanel()
    {
        var pause = new PauseFirstSave();
        await using var catalog = await mysql.CreateDatabaseAsync();
        await using var services = catalog.CreateServices(pause, new ObserveCompetingLock(pause));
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
        var request = PodcastTestData.EpisodeEdit() with
        {
            CategoryId = category.Id, Title = "Competing edits", GuestIds = [a.Id, b.Id]
        };
        var created = (await editor.CreateAsync(request)).Value;
        pause.Enabled = true;

        var winner = editor.UpdateAsync(created.Id, request with { GuestIds = [b.Id, a.Id] });
        await pause.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var loser = competitor.UpdateAsync(created.Id, request with { Title = "Lost edit", GuestIds = [a.Id] });
        await Task.WhenAll(winner, loser).WaitAsync(TimeSpan.FromSeconds(10));

        (await winner).Value.Version.ShouldBe(2L);
        (await loser).Error.Code.ShouldBe("Episode.VersionConflict");
        (await competitor.DeleteAsync(created.Id, 1)).Error.Code.ShouldBe("Episode.VersionConflict");
        using var fresh = services.CreateScope();
        var saved = (await fresh.ServiceProvider.GetRequiredService<IEpisodeService>().GetByIdAsync(created.Id)).Value;
        saved.Title.ShouldBe(created.Title);
        saved.Guests.Select(g => g.Id).ShouldBe(new[] { b.Id, a.Id });
        saved.Version.ShouldBe(2L);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task AssignmentAndLifecycleWrites_SerializeBothCommitOrders(bool delete, bool assignFirst)
    {
        var pause = new PauseFirstSave();
        var observe = new ObserveCompetingLock(pause);
        await using var catalog = await mysql.CreateDatabaseAsync();
        await using var services = catalog.CreateServices(pause, observe);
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
        var request = PodcastTestData.EpisodeEdit() with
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
            (await assignment).IsSuccess.ShouldBeTrue();
            found.Items.Single().Guests.Single().Id.ShouldBe(guest.Id);
            if (delete)
                (await change).Error.Code.ShouldBe("Guest.HasAppearances");
            else
                found.Items.Single().Guests.Single().IsRetired.ShouldBeTrue();
        }
        else
        {
            (await change).IsSuccess.ShouldBeTrue();
            (await assignment).Error.ShouldBeOfType<GuestAssignmentError>();
            found.TotalCount.ShouldBe(0);
            (await db.Episodes.AnyAsync(e => e.Title == request.Title)).ShouldBeFalse();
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

    [Fact]
    public async Task PanelSwap_RollsBackOnFailedReplacement_ThenCascadesOnlyCredits()
    {
        await using var catalog = await mysql.CreateDatabaseAsync();
        await using var services = catalog.CreateServices();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var guests = scope.ServiceProvider.GetRequiredService<IGuestService>();
        var episodes = scope.ServiceProvider.GetRequiredService<IEpisodeService>();
        var category = new Category("Panels");
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        var a = (await guests.CreateAsync(new CreateGuestRequest { Name = "Panel A" })).Value;
        var b = (await guests.CreateAsync(new CreateGuestRequest { Name = "Panel B" })).Value;
        var request = PodcastTestData.EpisodeEdit() with { CategoryId = category.Id, GuestIds = [a.Id, b.Id] };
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

    [Fact]
    public async Task UpdateAsync_WhenTwoSessionsEditSameVersion_OnlyWinnerChangesSearchResults()
    {
        await using var catalog = await mysql.CreateDatabaseAsync();
        await using var services = catalog.CreateServices();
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

    [Fact]
    public async Task CreateAsync_WhenTwoEditorsSaveSameNewIdentity_RequiresFreshReview()
    {
        await using var catalog = await mysql.CreateDatabaseAsync();
        await using var services = catalog.CreateServices();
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
