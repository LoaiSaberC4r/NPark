using Microsoft.AspNetCore.SignalR;
using NPark.Application.Abstraction;
using NPark.Application.Services;
using NPark.Application.Shared.Dto;

namespace NPark.Api.RealTime;

public sealed class RealtimeNotifier(IHubContext<NotificationsHub, IRealtimeNotificationClient> hub,
    NotificationAudience audience) : IRealtimeNotifier
{
    public async Task NotifyGateOperationAsync(GateOperationResponse payload)
    {
        await hub.Clients.Groups(await audience.ResolveAsync(payload.GateId)).GateOperationStatusChanged(payload);
        if (payload.OperationType == "Exit" && payload.Status is "Acknowledged" or "Completed" ||
            payload.OperationType == "Entry" && payload.Status == "Completed")
            await InvalidateAsync(payload.GateId, payload.Status == "Completed" && payload.OperationType == "Exit", true);
    }

    public async Task NotifyTicketAddedAsync(TicketAddedNotification payload) =>
        await hub.Clients.Groups(await audience.ResolveAsync(payload.GateId, dashboard: !payload.IsAutomatic)).TicketAdded(payload);

    public async Task NotifyTicketExitedAsync(TicketExitedNotification payload) =>
        await hub.Clients.Groups(await audience.ResolveAsync(payload.GateId, dashboard: true)).TicketExited(payload);

    public async Task InvalidateAsync(Guid gateId, bool balance, bool tickets)
    {
        if (balance) await hub.Clients.Groups(await audience.ResolveAsync(gateId)).GateBalanceChanged();
        if (tickets) await hub.Clients.Groups(await audience.ResolveAsync(gateId, parking: true)).ActiveTicketsChanged();
    }
}
