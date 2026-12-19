using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Silo.ProductRecommend.Application.Abstractions;
using Silo.ProductRecommend.Application.Services;

namespace Silo.ProductRecommend.Application;

public static class ApplicationRegistration
{
    /// <summary>Registers the dispatcher, services and every command/query handler found in this assembly.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IDispatcher, Dispatcher>();
        services.AddScoped<IndexingJobScheduler>();
        services.AddScoped<RecommendationPipeline>();

        var handlerInterfaces = new[] { typeof(ICommandHandler<,>), typeof(IQueryHandler<,>) };
        var concreteTypes = typeof(ApplicationRegistration).Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsInterface: false });

        foreach (var type in concreteTypes)
        {
            foreach (var @interface in type.GetInterfaces())
            {
                if (@interface.IsGenericType && handlerInterfaces.Contains(@interface.GetGenericTypeDefinition()))
                {
                    services.AddScoped(@interface, type);
                }
            }
        }

        return services;
    }
}
