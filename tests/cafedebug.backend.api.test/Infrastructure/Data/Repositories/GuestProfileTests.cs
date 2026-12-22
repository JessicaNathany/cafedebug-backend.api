using cafedebug.backend.application.Common.Extensions;
using cafedebug.backend.application.Common.Interfaces;
using cafedebug.backend.application.Podcasts.Services;
using cafedebug_backend.domain.Podcasts.Repositories;
using Microsoft.Extensions.Logging;
using Moq;
using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug.backend.application.Podcasts.Interfaces.Guests;
using cafedebug.backend.application.Podcasts.Interfaces.Episodes;
using cafedebug_backend.infrastructure.Common.Extensions;
using cafedebug_backend.infrastructure.Data;
using cafedebug_backend.domain.Podcasts;
using cafedebug_backend.domain.Podcasts.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Infrastructure.Data.Repositories;

public class GuestProfileTests : IDisposable
{
    private readonly ServiceProvider _services;

    public GuestProfileTests()
    {
        var store = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddDbContext<CafedebugContext>(options => options.UseInMemoryDatabase(store));
        services.AddApplicationServices();
        services.AddInfrastructureServices();
        _services = services.BuildServiceProvider();
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public async Task CreateAsync_WhenLastCandidateWasDeleted_RequiresFreshEmptyReview()
    {
        using var editor = _services.CreateScope();
        var service = editor.ServiceProvider.GetRequiredService<IGuestService>();
        var request = new CreateGuestRequest { Name = "Ana" };
        var original = (await service.CreateAsync(request)).Value;
        (await service.DeleteAsync(original.Id, original.Version)).IsSuccess.ShouldBeTrue();

        var stale = await service.CreateAsync(request with { ConfirmedDuplicateIds = [original.Id] });

        stale.Error.ShouldBeOfType<GuestDuplicateError>().Candidates.ShouldBeEmpty();
        (await service.GetAllAsync(new GuestPageRequest())).Value.Items.ShouldBeEmpty();
        (await service.CreateAsync(request with { ConfirmedDuplicateIds = [] })).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task UpdateAsync_WhenEvictionFails_ReturnsOneCommittedChangeAndLogsFailure()
    {
        using var editor = _services.CreateScope();
        var cache = new Mock<ICacheService>();
        cache.Setup(c => c.RemoveByTagAsync("episodes", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException());
        var log = new Mock<ILogger<GuestService>>();
        var service = new GuestService(editor.ServiceProvider.GetRequiredService<IGuestRepository>(), cache.Object, log.Object);
        var guest = (await service.CreateAsync(new CreateGuestRequest { Name = "Ana" })).Value;
        (await service.ChangeStatusAsync(guest.Id, 1, false)).Value.ShouldBe(guest);
        (await service.ChangeStatusAsync(guest.Id, 2, false)).IsFailure.ShouldBeTrue();
        cache.VerifyNoOtherCalls();

        var saved = await service.UpdateAsync(guest.Id, new UpdateGuestRequest { Version = 1, Company = "Example" });

        saved.Value.Version.ShouldBe(2L);
        using var reader = _services.CreateScope();
        (await reader.ServiceProvider.GetRequiredService<IGuestService>().GetByIdAsync(guest.Id)).Value.ShouldBe(saved.Value);
        cache.Verify(c => c.RemoveByTagAsync("episodes", It.IsAny<CancellationToken>()), Times.Exactly(2));
        log.Invocations.Select(i => (LogLevel)i.Arguments[0]).ShouldBe(new[] { LogLevel.Warning, LogLevel.Error });
    }

    [Fact]
    public async Task PublicPanel_UsesCurrentProfilesAndOmitsPrivateFields()
    {
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var guests = scope.ServiceProvider.GetRequiredService<IGuestService>();
        var episodes = scope.ServiceProvider.GetRequiredService<IEpisodeService>();
        var ana = (await guests.CreateAsync(new CreateGuestRequest { Name = "Ana", Company = "Example" })).Value;
        var bob = (await guests.CreateAsync(new CreateGuestRequest { Name = "Bob" })).Value;
        db.Categories.Add(new Category("Technology"));
        await db.SaveChangesAsync();
        var created = (await episodes.CreateAsync(EpisodeEdit() with { GuestIds = [bob.Id, ana.Id] })).Value;

        var page = (await episodes.GetPublicEpisodesAsync(new())).Value;
        var detail = (await episodes.GetPublicEpisodeBySlugAsync(created.Slug)).Value;

        page.Items.Single().Guests.Select(g => g.Name).ShouldBe(new[] { "Bob", "Ana" });
        detail.Guests.Select(g => g.Id).ShouldBe(new[] { bob.Id, ana.Id });
        detail.Guests.Last().Company.ShouldBe("Example");
    }

    internal static UpdateEpisodeRequest EpisodeEdit() => new()
    {
        Version = 1, Title = "Panel", CategoryId = 1, Description = "Panel description",
        ShortDescription = "Interview summary", Number = 10, Status = "published",
        PublishedAt = DateTime.UnixEpoch, Url = "https://example.com/episode", ImageUrl = "https://example.com/photo.jpg",
        AudioUrl = "https://example.com/audio.mp3", DurationSeconds = 42
    };

    [Fact]
    public async Task UpdateAsync_WhenNewSocialMatch_ReviewsOnlyNewIdentity()
    {
        using var scope = _services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IGuestService>();
        var first = (await service.CreateAsync(new CreateGuestRequest { Name = "Ana" })).Value;
        var second = (await service.CreateAsync(new CreateGuestRequest
            { Name = "Ana", ConfirmedDuplicateIds = [first.Id] })).Value;
        var third = (await service.CreateAsync(new CreateGuestRequest
            { Name = "Maria", LinkedInUrl = "https://br.linkedin.com/in/maria/" })).Value;
        var patch = new UpdateGuestRequest { LinkedInUrl = "https://linkedin.com/in/maria?ref=podcast", Version = 1 };

        var review = await service.UpdateAsync(second.Id, patch);

        review.Error.ShouldBeOfType<GuestDuplicateError>().Candidates.Single().Id.ShouldBe(third.Id);
        (await service.GetByIdAsync(second.Id)).Value.ShouldBe(second);
        var saved = await service.UpdateAsync(second.Id, patch with { ConfirmedDuplicateIds = [third.Id] });
        saved.Value.Version.ShouldBe(2L);
        var bio = new UpdateGuestRequest { Version = 2, ShortDescription = "New bio" };
        (await service.UpdateAsync(second.Id, bio)).Value.Version.ShouldBe(3L);
    }

    [Fact]
    public async Task UpdateAsync_PartialCorrection_PreservesOmissionsClearsNullAndRejectsStaleEdits()
    {
        using var scope = _services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IGuestService>();
        var profile = new CreateGuestRequest
        {
            Name = "Ana", Company = "Old", JobTitle = "Developer", ShortDescription = "Biography",
            ProfilePhotoUrl = "https://media.licdn.com/id?sig=photo", LinkedInUrl = "https://linkedin.com/in/ana"
        };
        var guest = (await service.CreateAsync(profile)).Value;
        var patch = new UpdateGuestRequest { Version = 1, Company = null, JobTitle = "  ", LinkedInUrl = "https://linkedin.com/in/ana-new" };

        var updated = (await service.UpdateAsync(guest.Id, patch)).Value;
        var stale = await service.UpdateAsync(guest.Id, new UpdateGuestRequest { Version = 1, Name = "Other" });

        updated.Version.ShouldBe(2L);
        updated.Name.ShouldBe("Ana");
        updated.Company.ShouldBeNull();
        updated.JobTitle.ShouldBeNull();
        updated.ShortDescription.ShouldBe(profile.ShortDescription);
        updated.ProfilePhotoUrl.ShouldBe(profile.ProfilePhotoUrl);
        stale.Error.Code.ShouldBe("Guest.VersionConflict");
        (await service.GetByIdAsync(guest.Id)).Value.ShouldBe(updated);
    }

    [Fact]
    public async Task CreateAsync_WhenPossibleMatchesChange_RequiresReviewOfExactCurrentSet()
    {
        using var editor = _services.CreateScope();
        var service = editor.ServiceProvider.GetRequiredService<IGuestService>();
        var first = (await service.CreateAsync(new CreateGuestRequest { Name = " José   Silva " })).Value;
        var second = (await service.CreateAsync(new CreateGuestRequest
            { Name = "Maria", GitHubUrl = "https://github.com/Maria/?ref=podcast" })).Value;
        var proposed = new CreateGuestRequest { Name = "jose silva", GitHubUrl = "https://www.github.com/maria#bio" };

        var review = await service.CreateAsync(proposed);

        review.Error.Code.ShouldBe("Guest.DuplicateConfirmationRequired");
        var candidates = review.Error.ShouldBeOfType<GuestDuplicateError>().Candidates;
        candidates.Select(g => g.Id).ShouldBe(new[] { first.Id, second.Id });
        var approved = proposed with { ConfirmedDuplicateIds = [second.Id, first.Id] };
        var namesake = (await service.CreateAsync(approved)).Value;
        namesake.Id.ShouldNotBe(first.Id);
        var stale = await service.CreateAsync(approved);
        stale.Error.ShouldBeOfType<GuestDuplicateError>().Candidates.Count.ShouldBe(3);
        (await service.CreateAsync(new CreateGuestRequest { Name = "Different" })).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task GetByIdAsync_WhenTeamMemberIsDeactivated_PreservesGuestProfile()
    {
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var service = scope.ServiceProvider.GetRequiredService<IGuestService>();
        var teamMember = new TeamMember("Ana", null, null, "Host", null, null, null, null, true);
        db.TeamMembers.Add(teamMember);
        await db.SaveChangesAsync();
        var guest = (await service.CreateAsync(new CreateGuestRequest { Name = "Ana" })).Value;

        teamMember.Update("Ana", null, null, "Host", null, null, null, null, false);
        await db.SaveChangesAsync();

        (await service.GetByIdAsync(guest.Id)).Value.ShouldBe(guest);
    }

    [Fact]
    public async Task CreateAsync_WithoutAnyEpisode_ReloadsIndependentActiveGuest()
    {
        // Arrange
        using var editor = _services.CreateScope();
        var service = editor.ServiceProvider.GetRequiredService<IGuestService>();
        var request = new CreateGuestRequest { Name = " Ana ", Company = "  ", GitHubUrl = "https://github.com/ana" };

        // Act
        var created = (await service.CreateAsync(request)).Value;
        using var other = _services.CreateScope();
        var reader = other.ServiceProvider.GetRequiredService<IGuestService>();
        var reloaded = (await reader.GetByIdAsync(created.Id)).Value;

        // Assert
        created.Id.ShouldBeGreaterThan(0);
        reloaded.ShouldBe(created);
        reloaded.Name.ShouldBe("Ana");
        reloaded.Company.ShouldBeNull();
        reloaded.GitHubUrl.ShouldBe(request.GitHubUrl);
        reloaded.IsRetired.ShouldBeFalse();
        reloaded.Version.ShouldBe(1L);
        (await reader.GetByIdAsync(999)).Error.Code.ShouldBe("ResourceNotFound");
    }
}
