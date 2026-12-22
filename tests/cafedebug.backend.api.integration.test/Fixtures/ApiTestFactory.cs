using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Amazon.S3;
using cafedebug.backend.application.Audience.Interfaces;
using cafedebug_backend.domain.Media.Services;
using cafedebug_backend.infrastructure.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Moq;

namespace cafedebug.backend.api.integration.test.Fixtures;

internal sealed class ApiTestFactory(string connectionString) : WebApplicationFactory<Program>
{
    protected override IHost CreateHost(IHostBuilder builder)
    {
        builder.UseEnvironment(Program.IntegrationTestEnvironment);
        builder.ConfigureHostConfiguration(configuration => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:CafedebugConnectionStringMySQL"] = connectionString,
                ["JwtSettings:Issuer"] = "cafedebug-integration-tests",
                ["JwtSettings:Audience"] = "cafedebug-integration-tests",
                ["JwtSettings:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
                ["Storage:AWS:S3:Bucket"] = "cafedebug-integration-tests",
                ["Storage:AWS:S3:BaseUrl"] = "https://storage.invalid/cafedebug-integration-tests",
                ["Storage:AWS:S3:Region"] = "us-east-1"
            }));
        return base.CreateHost(builder);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IAmazonS3>();
            services.RemoveAll<IFileService>();
            services.AddSingleton(new Mock<IFileService>(MockBehavior.Strict).Object);
            services.RemoveAll<IEmailService>();
            services.AddSingleton(new Mock<IEmailService>(MockBehavior.Strict).Object);
        });
    }

    public HttpClient CreateAnonymousClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
        HandleCookies = false
    });

    public HttpClient CreateAuthenticatedClient()
    {
        var client = CreateAnonymousClient();
        var settings = Services.GetRequiredService<JwtSettings>();
        var token = new JwtSecurityToken(settings.Issuer, settings.Audience,
            expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: settings.SigningCredentials);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        return client;
    }
}
