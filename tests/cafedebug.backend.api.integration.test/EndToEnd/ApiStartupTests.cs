using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using cafedebug.backend.api.integration.test.Fixtures;
using cafedebug_backend.infrastructure.Storage;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.integration.test.EndToEnd;

[Collection(MySqlCollection.Name)]
public class ApiStartupTests(MySqlFixture mysql)
{
    [Fact]
    public async Task GetHealth_WhenHostStartsWithFixtureSettings_ReportsHealthyMySql()
    {
        await using var database = await mysql.CreateDatabaseAsync();
        await using var api = new ApiTestFactory(database.ConnectionString);
        using var client = api.CreateAnonymousClient();

        using var response = await client.GetAsync("/health");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var report = await response.Content.ReadFromJsonAsync<JsonElement>();
        var checks = report.GetProperty("entries");
        checks.GetProperty("MySQL Connection").GetProperty("status").GetString().ShouldBe("Healthy");
        checks.GetProperty("Database").GetProperty("status").GetString().ShouldBe("Healthy");
    }

    [Fact]
    public async Task CreateClient_WhenStorageConfigurationIsInvalid_ReportsStartupFailure()
    {
        await using var database = await mysql.CreateDatabaseAsync();
        await using var api = new ApiTestFactory(database.ConnectionString);
        await using var invalidHost = api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.PostConfigure<StorageSettings>(settings => settings.Bucket = string.Empty)));

        var exception = Should.Throw<OptionsValidationException>(() => invalidHost.CreateClient());

        exception.Failures.ShouldContain("Storage:AWS:S3:Bucket must be configured.");
    }
}
