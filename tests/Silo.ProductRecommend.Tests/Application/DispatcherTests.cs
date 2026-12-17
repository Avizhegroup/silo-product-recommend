using Microsoft.Extensions.DependencyInjection;
using Silo.ProductRecommend.Application.Abstractions;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Features.Indexing.Commands;
using Silo.ProductRecommend.Tests.Support;

namespace Silo.ProductRecommend.Tests.Application;

public class DispatcherTests : TestBase
{
    private sealed record UnregisteredCommand : ICommand<int>;

    [Fact]
    public async Task MissingHandler_GivesClearError()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Dispatcher.SendAsync(new UnregisteredCommand()));
        Assert.Contains(nameof(UnregisteredCommand), ex.Message);
    }

    [Fact]
    public async Task HandlerExceptions_AreNotWrappedInTargetInvocationException() =>
        await Assert.ThrowsAsync<RequestValidationException>(() =>
            Dispatcher.SendAsync(new RegisterProductImageCommand(0, "a.jpg", "a.jpg", "image/jpeg", 1, 1, Hash('a'))));

    [Fact]
    public void EveryHandlerInTheApplicationAssembly_IsRegistered_AndResolvable()
    {
        var handlerTypes = typeof(IDispatcher).Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsInterface: false })
            .SelectMany(t => t.GetInterfaces().Where(i => i.IsGenericType &&
                (i.GetGenericTypeDefinition() == typeof(ICommandHandler<,>) || i.GetGenericTypeDefinition() == typeof(IQueryHandler<,>))))
            .ToList();

        Assert.NotEmpty(handlerTypes);
        Assert.All(handlerTypes, handlerInterface => Assert.NotNull(Services.GetService(handlerInterface)));
    }
}
