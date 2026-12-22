using MySqlConnector;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.integration.test.Fixtures;

[Collection(MySqlCollection.Name)]
public sealed class MySqlFixtureTests(MySqlFixture mysql)
{
    [Fact]
    public async Task SetupFailureAsync_WhenCleanupAlsoFails_PreservesBothCauses()
    {
        var startupFailure = new TimeoutException("MySQL did not become ready.");
        var cleanupFailure = new InvalidOperationException("Docker could not remove the container.");

        var error = await MySqlFixture.SetupFailureAsync("Unable to start disposable MySQL.",
            startupFailure, () => Task.FromException(cleanupFailure));

        error.Message.ShouldBe("Unable to start disposable MySQL.");
        error.InnerException.ShouldBeOfType<AggregateException>()
            .InnerExceptions.ShouldBe(new Exception[] { startupFailure, cleanupFailure });
    }

    [Fact]
    public async Task CreateDatabaseAsync_WhenOneCaseWrites_LeavesOtherSchemaEmpty()
    {
        await using var first = await mysql.CreateDatabaseAsync();
        await using var second = await mysql.CreateDatabaseAsync();
        await using var writer = new MySqlConnection(first.ConnectionString);
        await using var reader = new MySqlConnection(second.ConnectionString);
        await writer.OpenAsync();
        await reader.OpenAsync();

        await using var insert = new MySqlCommand("INSERT INTO Category (Name, `Key`) VALUES ('First case', 'first-case')", writer);
        await insert.ExecuteNonQueryAsync();

        writer.Database.ShouldNotBe(reader.Database);
        await using var count = new MySqlCommand("SELECT COUNT(*) FROM Category", reader);
        (await count.ExecuteScalarAsync()).ShouldBe(0L);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisposeAsync_WhenCaseExits_DropsItsDatabase(bool throwFromCase)
    {
        var database = await mysql.CreateDatabaseAsync();

        try
        {
            await using (database)
            {
                if (throwFromCase)
                    throw new FixtureScenarioException();
            }
        }
        catch (FixtureScenarioException)
        {
        }

        var settings = new MySqlConnectionStringBuilder(database.ConnectionString);
        var droppedDatabase = settings.Database;
        settings.Database = "information_schema";
        await using var connection = new MySqlConnection(settings.ConnectionString);
        await connection.OpenAsync();
        await using var count = new MySqlCommand("SELECT COUNT(*) FROM schemata WHERE SCHEMA_NAME = @name", connection);
        count.Parameters.AddWithValue("@name", droppedDatabase);
        (await count.ExecuteScalarAsync()).ShouldBe(0L);
    }

    [Fact]
    public async Task CreateDatabaseAsync_WhenProvisioned_UsesPinnedServerAndCatalogDefaults()
    {
        await using var database = await mysql.CreateDatabaseAsync();
        await using var connection = new MySqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var query = new MySqlCommand("""
            SELECT VERSION(), @@collation_database, ENGINE
            FROM information_schema.tables
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'Guest'
            """, connection);

        await using var result = await query.ExecuteReaderAsync();

        (await result.ReadAsync()).ShouldBeTrue();
        result.GetString(0).ShouldStartWith("8.0.46");
        result.GetString(1).ShouldBe("utf8mb4_0900_ai_ci");
        result.GetString(2).ShouldBe("InnoDB");
    }

    private sealed class FixtureScenarioException : Exception;
}
