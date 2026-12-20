using System.Threading.Channels;

namespace NPark.Application.Feature.Dashboard;

public sealed record DashboardInvalidated(Guid EventId, DateTime OccurredAtUtc, string[] AffectedSections);

/// <summary>Coalesce hints without holding a database transaction open for SignalR.</summary>
public sealed class DashboardChanges
{
    private readonly Channel<bool> wake = Channel.CreateBounded<bool>(1);
    private readonly HashSet<string> sections = [];

    public void Changed(params string[] affected)
    {
        if (affected.Length == 0) return;
        lock (sections)
        {
            sections.UnionWith(affected);
            wake.Writer.TryWrite(true);
        }
    }

    public async Task<string[]> NextAsync(CancellationToken ct)
    {
        await wake.Reader.ReadAsync(ct);
        lock (sections)
        {
            var pending = sections.ToArray();
            sections.Clear();
            return pending;
        }
    }
}
