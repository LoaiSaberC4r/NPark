using NPark.Application.Services;
using NPark.Application.Shared.Dto;

namespace NPark.Application.Abstraction
{
    public interface IRealtimeNotifier
    {
        Task InvalidateAsync(Guid gateId, bool balance, bool tickets);
        Task NotifyGateOperationAsync(GateOperationResponse payload);

        Task NotifyTicketAddedAsync(TicketAddedNotification payload);

        Task NotifyTicketExitedAsync(TicketExitedNotification payload);
    }
}