using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using NPark.Application.Feature.Dashboard;
using NPark.Domain.Entities;

namespace NPark.Infrastructure.Services.DashboardV2;

// Scoped to one DbContext. Capture changes before EF accepts them, then enqueue
// only successful saves. Explicit transactions must also report a successful commit.
internal sealed class DashboardCommits(DashboardChanges changes) : DbTransactionInterceptor
{
    private DbTransaction? pending;
    private readonly HashSet<string> sections = [];

    public sealed class Saves(DashboardCommits commits) : SaveChangesInterceptor
    {
        private readonly HashSet<string> current = [];
        private void Capture(DbContext? context)
        {
            current.Clear();
            if (context == null) return;
            foreach (var entry in context.ChangeTracker.Entries().Where(e => e.State is EntityState.Added or
                EntityState.Deleted or EntityState.Modified))
            {
                switch (entry.Entity)
                {
                    case GateOperation:
                        current.UnionWith(["Gates", "Overview", "Alerts", "Traffic", "Memberships", "Activity"]);
                        break;
                    case Ticket or TicketArchive or PendingEntryRequest or TicketExceedTransaction:
                        current.UnionWith(["Overview", "Traffic", "Gates", "Alerts", "Finance", "CashierBalances", "Memberships", "Activity"]);
                        break;
                    case GateSettlement or MembershipHistory or ParkingMemberships or MembershipTransaction or MembershipSettlement:
                        current.UnionWith(["Memberships", "Gates", "Finance", "CashierBalances", "Activity", "Alerts"]);
                        break;
                    case TicketCollectionTransaction or TicketCollectionTransactionTicket:
                        current.UnionWith(["Finance", "CashierBalances", "Activity", "Alerts"]);
                        break;
                    case ParkingGate:
                        // A mapping change can also change historical attribution warnings.
                        current.UnionWith(["Overview", "Gates", "Alerts", "Finance", "CashierBalances"]);
                        break;
                    case ParkingSystemConfiguration:
                        current.UnionWith(["Overview", "Gates", "Alerts"]);
                        break;
                    case PricingScheme:
                        current.Add("Memberships");
                        break;
                }
            }
        }

        private void Saved(DbContext? context, int count)
        {
            if (count == 0 || current.Count == 0) return;
            if (context?.Database.CurrentTransaction is { } transaction)
                commits.Stage(transaction.GetDbTransaction(), current);
            else commits.Publish(current);
        }

        public override InterceptionResult<int> SavingChanges(DbContextEventData e, InterceptionResult<int> result)
        {
            Capture(e.Context);
            return result;
        }
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData e,
            InterceptionResult<int> result, CancellationToken cancellationToken = default) => new(SavingChanges(e, result));

        public override int SavedChanges(SaveChangesCompletedEventData e, int result)
        {
            Saved(e.Context, result);
            return result;
        }
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData e, int result,
            CancellationToken cancellationToken = default) => new(SavedChanges(e, result));
    }

    private void Publish(HashSet<string> changed) => changes.Changed(changed.ToArray());

    private void Stage(DbTransaction transaction, HashSet<string> current)
    {
        if (pending != transaction) sections.Clear();
        pending = transaction;
        sections.UnionWith(current);
    }

    public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData)
    {
        if (pending != transaction) return;
        Publish(sections);
        sections.Clear();
        pending = null;
    }
    public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        TransactionCommitted(transaction, eventData);
        return Task.CompletedTask;
    }
}
