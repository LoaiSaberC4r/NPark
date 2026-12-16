using NPark.Application.Services;
using NPark.Application.Shared.Dto;

namespace NPark.Application.Abstraction
{
    public interface IRealtimeNotificationClient
    {
        Task GateOperationStatusChanged(GateOperationResponse payload);

        Task ActiveTicketsChanged();
        Task GateBalanceChanged();

        Task TicketAdded(TicketAddedNotification payload);

        Task TicketExited(TicketExitedNotification payload);
    }
}