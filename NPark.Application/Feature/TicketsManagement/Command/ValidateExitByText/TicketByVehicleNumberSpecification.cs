using BuildingBlock.Domain.Specification;
using NPark.Application.Specifications;
using NPark.Domain.Entities;

namespace NPark.Application.Feature.TicketsManagement.Command.ValidateExitByText
{
    public sealed class TicketByVehicleNumberSpecification : Specification<Ticket>
    {
        public TicketByVehicleNumberSpecification(string vehicleNumber)
        {
            AddCriteria(VehicleNumberComparison.Exact<Ticket>(t => t.VehicleNumber, vehicleNumber));
            AddCriteria(t => t.EndDate == null);

            AddOrderByDescending(t => t.StartDate);
        }
    }
}
