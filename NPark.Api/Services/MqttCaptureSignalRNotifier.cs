using Microsoft.AspNetCore.SignalR;
using NPark.Api.Hubs;
using NPark.Application.Abstraction;
using NPark.Application.Feature.MqttNetworkManagement;

namespace NPark.Api.Services
{
    internal sealed class MqttCaptureSignalRNotifier : IMqttCaptureSignalRNotifier
    {
        private readonly NPark.Api.RealTime.NotificationAudience _audience;
        private readonly IHubContext<LprHub> _hubContext;

        public MqttCaptureSignalRNotifier(IHubContext<LprHub> hubContext, NPark.Api.RealTime.NotificationAudience audience)
        {
            _hubContext = hubContext;
            _audience = audience;
        }

        public async Task NotifyCaptureDetectedAsync(
            MqttCaptureDetectedResponse payload,
            CancellationToken cancellationToken)
        {
            if (await _audience.ControllerGateAsync(payload.DeviceId, cancellationToken) is not Guid gateId ||
                payload.GateId.HasValue && payload.GateId != gateId ||
                payload.ControllerIdFromPacket is int controller && controller.ToString() != payload.DeviceId) return;
            var groups = await _audience.ResolveAsync(gateId, ct: cancellationToken);
            await _hubContext.Clients.Groups(groups).SendAsync(
                "mqttCaptureDetected",
                payload,
                cancellationToken);
        }
    }
}