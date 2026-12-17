using Microsoft.AspNetCore.SignalR;
using NPark.Api.Hubs;
using NPark.Application.Abstraction;
using NPark.Application.Feature.LprSignalRManagement.Command.VehicleDetected;

namespace NPark.Api.Services
{
    internal sealed class LprSignalRNotifier : ILprSignalRNotifier
    {
        private readonly NPark.Api.RealTime.NotificationAudience _audience;
        private readonly IHubContext<LprHub> _hubContext;

        public LprSignalRNotifier(IHubContext<LprHub> hubContext, NPark.Api.RealTime.NotificationAudience audience)
        {
            _hubContext = hubContext;
            _audience = audience;
        }

        public async Task NotifyVehicleDetectedAsync(
            LprVehicleDetectedCommandResponse payload,
            CancellationToken cancellationToken)
        {
            // Never wake a legacy auto-submitter for backend-processed captures.
            var signal = payload.AutomationMode == "Backend" ? "lprExitProcessed" : "lprVehicleDetected";
            var groups = await _audience.ResolveAsync(payload.GateId, ct: cancellationToken);
            await _hubContext.Clients.Groups(groups).SendAsync(
                signal,
                payload,
                cancellationToken);
        }
    }
}