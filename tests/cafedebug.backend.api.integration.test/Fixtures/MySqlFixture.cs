using MySqlConnector;
using Testcontainers.MySql;
using Xunit;

namespace cafedebug.backend.api.integration.test.Fixtures;

[CollectionDefinition(Name)]
public sealed class MySqlCollection : ICollectionFixture<MySqlFixture>
{
    public const string Name = "Disposable MySQL";
}

public enum SchemaVariant
{
    Strict,
    NullablePlayback,
    LegacyGuestColumn,
    MissingFullTextIndex,
    MissingVersionColumn
}

public sealed class MySqlFixture : IAsyncLifetime
{
    private MySqlContainer? _container;

    public async Task InitializeAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try
        {
            _container = new MySqlBuilder("mysql:8.0.46")
                .WithUsername("root")
                .WithPassword(Guid.NewGuid().ToString("N"))
                .WithEnvironment("MYSQL_ROOT_HOST", "%")
                .Build();
            await _container.StartAsync(timeout.Token);
        }
        catch (Exception exception)
        {
            throw await SetupFailureAsync(
                "Unable to start disposable MySQL 8.0.46. Verify Docker is running and can pull the image.",
                exception, DisposeAsync);
        }
    }

    public async Task<MySqlTestDatabase> CreateDatabaseAsync(SchemaVariant variant = SchemaVariant.Strict)
    {
        var container = _container ?? throw new InvalidOperationException("Start the MySQL fixture before creating a database.");
        var controlConnection = new MySqlConnectionStringBuilder(container.GetConnectionString())
        {
            Pooling = false,
            ConnectionTimeout = 10,
            DefaultCommandTimeout = 15
        };

        var databaseName = $"case_{Guid.NewGuid():N}";
        var databaseConnection = new MySqlConnectionStringBuilder(controlConnection.ConnectionString)
        {
            Database = databaseName
        };
        var database = new MySqlTestDatabase(controlConnection.ConnectionString, databaseConnection.ConnectionString, databaseName);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await ExecuteAsync(controlConnection.ConnectionString,
                $"CREATE DATABASE `{databaseName}` CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci", timeout.Token);
            var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Schema", "catalog.sql");
            var schema = await File.ReadAllTextAsync(path, timeout.Token);
            await ExecuteAsync(database.ConnectionString, schema, timeout.Token);

            var alteration = variant switch
            {
                SchemaVariant.Strict => null,
                SchemaVariant.NullablePlayback => """
                    ALTER TABLE Episode MODIFY AudioUrl VARCHAR(2000) NULL,
                        MODIFY DurationSeconds INT NULL, ALGORITHM=COPY, LOCK=SHARED
                    """,
                SchemaVariant.LegacyGuestColumn => "ALTER TABLE Episode ADD GuestName VARCHAR(150) NULL",
                SchemaVariant.MissingFullTextIndex => "ALTER TABLE Episode DROP INDEX ft_episode_title_description",
                SchemaVariant.MissingVersionColumn => "ALTER TABLE Episode RENAME COLUMN Version TO LegacyVersion",
                _ => throw new ArgumentOutOfRangeException(nameof(variant))
            };
            if (alteration is not null)
                await ExecuteAsync(database.ConnectionString, alteration, timeout.Token);

            return database;
        }
        catch (Exception exception)
        {
            throw await SetupFailureAsync($"Unable to provision the {variant} disposable MySQL schema.",
                exception, () => database.DisposeAsync().AsTask());
        }
    }

    internal static async Task<InvalidOperationException> SetupFailureAsync(
        string message, Exception failure, Func<Task> cleanup)
    {
        try
        {
            await cleanup();
        }
        catch (Exception cleanupFailure)
        {
            failure = new AggregateException(failure, cleanupFailure);
        }

        return new InvalidOperationException(message, failure);
    }

    public async Task DisposeAsync()
    {
        var container = _container;
        _container = null;
        if (container is not null)
            await container.DisposeAsync();
    }

    internal static async Task ExecuteAsync(string connectionString, string sql, CancellationToken cancellationToken)
    {
        await using var connection = new MySqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}

public sealed class MySqlTestDatabase(string controlConnection, string databaseConnection, string name) : IAsyncDisposable
{
    public string ConnectionString { get; } = databaseConnection;

    public async ValueTask DisposeAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await MySqlFixture.ExecuteAsync(controlConnection, $"DROP DATABASE IF EXISTS `{name}`", timeout.Token);
    }
}
