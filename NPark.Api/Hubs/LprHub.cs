using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using NPark.Api.RealTime;

namespace NPark.Api.Hubs;

[Authorize]
public sealed class LprHub(NotificationAudience audience) : Hub
{
    public override Task OnConnectedAsync() => audience.ConnectAsync(Context, Groups, allowDashboard: false);
}
