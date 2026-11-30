using LedgerPro.Repositories.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace LedgerPro.Repositories;

public static class GenericRepositoryRegistration
{
    /// <summary>Registers IRepository&lt;T&gt; to the open-generic Dapper Repository&lt;T&gt;.</summary>
    public static IServiceCollection AddGenericRepositories(this IServiceCollection services)
    {
        services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
        return services;
    }
}
