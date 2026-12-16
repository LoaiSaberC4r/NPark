using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using NPark.Application.Abstraction;

namespace NPark.Api.RealTime;

[Authorize]
public sealed class NotificationsHub(NotificationAudience audience) : Hub<IRealtimeNotificationClient>
{
    public override Task OnConnectedAsync() => audience.ConnectAsync(Context, Groups, allowDashboard: true);
}
