using cafedebug.backend.application.Common.Extensions;
using cafedebug_backend.infrastructure.Common.Extensions;
using cafedebug_backend.infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace cafedebug.backend.api.integration.test.Fixtures;

internal static class PersistenceTestServices
{
    public static ServiceProvider CreateServices(this MySqlTestDatabase catalog, params IInterceptor[] interceptors) =>
        catalog.CreateServices(TimeProvider.System, interceptors);

    public static ServiceProvider CreateServices(this MySqlTestDatabase catalog, TimeProvider clock,
        params IInterceptor[] interceptors)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(clock);
        services.AddDbContext<CafedebugContext>(options => options.AddInterceptors(interceptors)
            .UseMySql(catalog.ConnectionString, new MySqlServerVersion(new Version(8, 0, 46)), mysql =>
            {
                mysql.EnableRetryOnFailure(3, TimeSpan.FromSeconds(5), null);
                mysql.CommandTimeout(10);
            }));
        services.AddApplicationServices();
        services.AddInfrastructureServices();
        return services.BuildServiceProvider();
    }
}
