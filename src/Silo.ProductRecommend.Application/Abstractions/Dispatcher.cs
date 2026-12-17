using System.Reflection;
using System.Runtime.ExceptionServices;

namespace Silo.ProductRecommend.Application.Abstractions;

/// <summary>Resolves the handler of a command/query from DI and invokes it. No third-party mediator needed.</summary>
public sealed class Dispatcher(IServiceProvider provider) : IDispatcher
{
    public Task<TResult> SendAsync<TResult>(ICommand<TResult> command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        return InvokeAsync<TResult>(typeof(ICommandHandler<,>), command, cancellationToken);
    }

    public Task<TResult> QueryAsync<TResult>(IQuery<TResult> query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return InvokeAsync<TResult>(typeof(IQueryHandler<,>), query, cancellationToken);
    }

    private async Task<TResult> InvokeAsync<TResult>(Type openHandlerType, object request, CancellationToken cancellationToken)
    {
        var handlerType = openHandlerType.MakeGenericType(request.GetType(), typeof(TResult));
        var handler = provider.GetService(handlerType)
            ?? throw new InvalidOperationException($"No handler registered for {request.GetType().Name}.");

        var method = handlerType.GetMethod("HandleAsync")!;
        try
        {
            return await (Task<TResult>)method.Invoke(handler, [request, cancellationToken])!;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw; // unreachable
        }
    }
}
