using BuildingBlock.Domain.Specification;
using LinqKit;
using NPark.Application.Specifications;
using NPark.Domain.Entities;

namespace NPark.Application.Feature.TicketsManagement.Command.Add
{
    public sealed class GetActiveSubscriberTicketSpec : Specification<Ticket>
    {
        public GetActiveSubscriberTicketSpec(
            string? cardNumber,
            string? subscriberNationalId,
            string? vehicleNumber)
        {
            var matchesIdentity = VehicleNumberComparison.Exact<Ticket>(x => x.VehicleNumber, vehicleNumber)
                .Or(x => (!string.IsNullOrWhiteSpace(cardNumber) && x.CardNumber == cardNumber) ||
                         (!string.IsNullOrWhiteSpace(subscriberNationalId) && x.SubscriberNationalId == subscriberNationalId));
            AddCriteria(x => x.IsSubscriber && x.EndDate == null);
            AddCriteria(matchesIdentity);
        }
    }
}
