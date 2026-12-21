using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using cafedebug.backend.application.Common.Extensions;
using cafedebug.backend.application.Podcasts.Interfaces.Episodes;
using cafedebug.backend.application.Podcasts.Interfaces.Guests;
using cafedebug_backend.api.Configurations;
using cafedebug_backend.api.Controllers.Public;
using cafedebug_backend.api.Filters;
using cafedebug_backend.api.Middleware;
using cafedebug_backend.infrastructure.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace cafedebug.backend.api.test.Api.Controllers;

internal static class EpisodeHttpTestApp
{
    public static HttpClient CreateClient(this WebApplication app, bool authenticated = false)
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri(app.Urls.Single())
        };
        if (!authenticated)
            return client;

        var settings = app.Services.GetRequiredService<JwtSettings>();
        var token = new JwtSecurityToken(settings.Issuer, settings.Audience,
            expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: settings.SigningCredentials);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        return client;
    }

    public static async Task<WebApplication> StartAsync(IEpisodeService? episodeService = null,
        AuthorizationPolicy? defaultPolicy = null, IGuestService? guestService = null, TimeProvider? clock = null,
        Action<IServiceCollection>? configureServices = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.ResolveDependencies(new ConfigurationManager
        {
            ["JwtSettings:Issuer"] = "episode-tests",
            ["JwtSettings:Audience"] = "episode-tests",
            ["JwtSettings:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        });
        if (defaultPolicy != null)
            builder.Services.Configure<AuthorizationOptions>(options => options.DefaultPolicy = defaultPolicy);

        builder.Services.AddApplicationServices();
        builder.Services.AddSingleton(clock ?? TimeProvider.System);
        builder.Services.AddSwaggerConfiguration();
        configureServices?.Invoke(builder.Services);
        if (episodeService != null)
            builder.Services.AddSingleton(episodeService);
        if (guestService != null)
            builder.Services.AddSingleton(guestService);
        builder.Services.AddControllers(options => options.Filters.Add<AfterHandlerActionFilterAttribute>())
            .AddApplicationPart(typeof(EpisodesController).Assembly);
        builder.Services.Configure<ApiBehaviorOptions>(options => options.SuppressModelStateInvalidFilter = true);

        var app = builder.Build();
        app.UseSwaggerSetup();
        app.UseMiddleware<AuthenticationMiddleware>();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        return app;
    }
}
