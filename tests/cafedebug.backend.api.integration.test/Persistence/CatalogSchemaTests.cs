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
using cafedebug_backend.api.Infrastructure.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;

namespace cafedebug.backend.api.integration.test.Persistence;

[Collection(MySqlCollection.Name)]
public class CatalogSchemaTests(MySqlFixture mysql)
{
    [Fact]
    public async Task DatabaseReadiness_AcceptsStrictPlaybackSchema()
    {
        await using var catalog = await mysql.CreateDatabaseAsync();
        await using var services = catalog.CreateServices();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();

        var result = await CheckDatabaseAsync(db);

        result.Status.ShouldBe(HealthStatus.Healthy);
    }

    [Theory]
    [InlineData(SchemaVariant.LegacyGuestColumn)]
    [InlineData(SchemaVariant.MissingFullTextIndex)]
    [InlineData(SchemaVariant.MissingVersionColumn)]
    public async Task DatabaseReadiness_WhenCatalogIsIncompatible_FailsWithoutExposingConnectionDetails(SchemaVariant variant)
    {
        await using var catalog = await mysql.CreateDatabaseAsync(variant);
        await using var services = catalog.CreateServices();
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

    [Fact]
    public async Task DeferredPlayback_WhenBothFieldsAreNull_ReadsAndEditsTheEpisode()
    {
        await using var catalog = await mysql.CreateDatabaseAsync(SchemaVariant.NullablePlayback);
        await using var services = catalog.CreateServices();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafedebugContext>();
        var service = scope.ServiceProvider.GetRequiredService<IEpisodeService>();
        var category = new Category("Deferred playback");
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        var edit = PodcastTestData.EpisodeEdit() with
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
}
