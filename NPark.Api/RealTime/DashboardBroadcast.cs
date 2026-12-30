using Microsoft.AspNetCore.SignalR;
using NPark.Application.Abstraction;
using NPark.Application.Feature.Dashboard;

namespace NPark.Api.RealTime;

public sealed class DashboardBroadcast(DashboardChanges queue, NotificationAudience audience,
    IHubContext<NotificationsHub, IRealtimeNotificationClient> hub, TimeProvider time,
    ILogger<DashboardBroadcast> logger, ISystemReadiness readiness) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await readiness.WaitUntilReadyAsync(stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            var sections = await queue.NextAsync(stoppingToken);
            if (sections.Length == 0) continue;
            try
            {
                var groups = await audience.DashboardV2GroupsAsync(stoppingToken);
                if (groups.Count != 0)
                    await hub.Clients.Groups(groups).DashboardInvalidated(new(Guid.NewGuid(), time.GetUtcNow().UtcDateTime, sections));
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(error, "Could not deliver dashboard invalidation");
            }
        }
    }
}
