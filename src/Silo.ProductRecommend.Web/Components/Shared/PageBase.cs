using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Silo.ProductRecommend.Application.Abstractions;
using Silo.ProductRecommend.Application.Exceptions;
using Telerik.Blazor;
using Telerik.Blazor.Components;

namespace Silo.ProductRecommend.Web.Components.Shared;

/// <summary>
/// Shared behaviour of every application page: dispatcher access, busy flag, current user and one place that turns
/// exceptions into short Persian notifications (details stay in server logs, never on screen).
/// Pages render <c>&lt;TelerikNotification @ref="Notification" /&gt;</c> once.
/// </summary>
public abstract class PageBase : ComponentBase
{
    [Inject] protected IDispatcher Dispatcher { get; set; } = default!;
    [Inject] protected AuthenticationStateProvider AuthenticationStateProvider { get; set; } = default!;
    [Inject] protected ILoggerFactory LoggerFactory { get; set; } = default!;

    protected TelerikNotification? Notification;

    protected bool Busy { get; private set; }

    protected async Task<string> CurrentUserNameAsync()
    {
        var state = await AuthenticationStateProvider.GetAuthenticationStateAsync();
        return state.User.Identity?.Name ?? "unknown";
    }

    protected void Notify(string text, string themeColor = ThemeConstants.Notification.ThemeColor.Info) =>
        Notification?.Show(new NotificationModel { Text = text, ThemeColor = themeColor, CloseAfter = 5000 });

    protected void NotifySuccess(string text) => Notify(text, ThemeConstants.Notification.ThemeColor.Success);
    protected void NotifyWarning(string text) => Notify(text, ThemeConstants.Notification.ThemeColor.Warning);

    protected async Task RunAsync(Func<Task> action)
    {
        Busy = true;
        try
        {
            await action();
        }
        catch (RequestValidationException ex)
        {
            NotifyWarning(string.IsNullOrWhiteSpace(ex.Message) ? "درخواست نامعتبر است." : $"درخواست نامعتبر است. {ex.Message}");
        }
        catch (Exception ex)
        {
            LoggerFactory.CreateLogger(GetType()).LogError(ex, "Page action failed.");
            Notify("خطایی رخ داد. لطفاً دوباره تلاش کنید.", ThemeConstants.Notification.ThemeColor.Error);
        }
        finally
        {
            Busy = false;
        }
    }
}
