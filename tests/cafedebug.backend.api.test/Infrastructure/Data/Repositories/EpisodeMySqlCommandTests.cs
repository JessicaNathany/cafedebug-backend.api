using System.Data.Common;
using cafedebug_backend.domain.Podcasts;
using cafedebug_backend.infrastructure.Data;
using cafedebug_backend.infrastructure.Data.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Infrastructure.Data.Repositories;

public class EpisodeMySqlCommandTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EditorialWrite_UsesOriginalVersionInSingleMySqlStatement(bool delete)
    {
        // Arrange
        var capture = new CaptureCommand();
        var options = new DbContextOptionsBuilder<CafedebugContext>()
            .UseMySql("Server=offline.invalid;Database=fixture", new MySqlServerVersion(new Version(8, 0, 36)))
            .AddInterceptors(new OfflineConnection(), capture)
            .Options;
        await using var db = new CafedebugContext(options);
        var repository = new EpisodeRepository(db, TimeProvider.System);
        var episode = new Episode("Original", "Description", "Summary", "https://example.com",
            "https://example.com/image.jpg", [], DateTime.UnixEpoch, EpisodeStatus.Published, 1, 1, false) { Id = 41 };
        db.Attach(episode);
        if (!delete)
        {
            episode.Update("Corrected", episode.Description, episode.ShortDescription, episode.Url,
                episode.ImageUrl, [], episode.PublishedAt, episode.Status, episode.Number, episode.CategoryId, false);
        }

        // Act
        await Should.ThrowAsync<DbUpdateException>(() =>
            delete ? repository.RemoveEpisodeAsync(episode) : repository.SaveEditAsync(episode));

        // Assert
        var sql = capture.Sql.ShouldNotBeNull().Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Single(statement => statement.Contains("UPDATE `") || statement.Contains("DELETE FROM `"));
        sql.ShouldContain(delete ? "DELETE FROM `" : "UPDATE `");
        sql.ShouldContain("WHERE `Id` = 41 AND `Version` = 1");
        if (!delete)
        {
            sql.ShouldContain("`Title` = Corrected");
            sql.ShouldNotContain("`GuestName`");
            sql.ShouldContain("`Version` = 2");
            sql.ShouldNotContain("`View`");
            sql.ShouldNotContain("`Like`");
        }
    }

    private sealed class OfflineConnection : DbConnectionInterceptor
    {
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection,
            ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(InterceptionResult.Suppress());
    }

    private sealed class CaptureCommand : DbCommandInterceptor
    {
        public string? Sql { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Sql = command.CommandText;
            foreach (var parameter in command.Parameters.Cast<DbParameter>().OrderByDescending(p => p.ParameterName.Length))
                Sql = Sql.Replace("@" + parameter.ParameterName.TrimStart('@'), parameter.Value?.ToString());
            throw new InvalidOperationException("Stop before executing SQL.");
        }
    }
}
