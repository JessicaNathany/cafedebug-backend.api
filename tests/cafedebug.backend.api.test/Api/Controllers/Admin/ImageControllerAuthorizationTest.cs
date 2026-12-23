using System.Reflection;
using System.Security.Claims;
using cafedebug_backend.api.Controllers.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Api.Controllers.Admin;

public class ImageControllerAuthorizationTest
{
    [Theory]
    [InlineData(nameof(ImageController.Upload))]
    [InlineData(nameof(ImageController.Delete))]
    public void ImageAdministrationAction_RequiresAuthenticatedUser(string actionName)
    {
        var action = typeof(ImageController).GetMethod(actionName, BindingFlags.Instance | BindingFlags.Public)
            .ShouldNotBeNull();

        var authorization = action.GetCustomAttributes<AuthorizeAttribute>();

        authorization.ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DefaultAuthorizationPolicy_RequiresAuthenticatedIdentity(bool authenticated)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization();
        await using var serviceProvider = services.BuildServiceProvider();
        var authorizationService = serviceProvider.GetRequiredService<IAuthorizationService>();
        var policy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
        var identity = authenticated ? new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "1")], "test") : new ClaimsIdentity();
        var user = new ClaimsPrincipal(identity);

        var result = await authorizationService.AuthorizeAsync(user, null, policy);

        result.Succeeded.ShouldBe(authenticated);
    }
}
