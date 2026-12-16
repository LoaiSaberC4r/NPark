using BuildingBlock.Domain.Specification;
using NPark.Application.Specifications;
using NPark.Domain.Entities;

namespace NPark.Application.Feature.TicketsManagement.Command.ValidateExitByText
{
    public sealed class TicketByVehicleNumberSpecification : Specification<Ticket>
    {
        public TicketByVehicleNumberSpecification(int parkingId, string vehicleNumber)
        {
            AddCriteria(VehicleNumberComparison.Exact<Ticket>(t => t.VehicleNumber, vehicleNumber));
            AddCriteria(t => t.ParkingGate.ParkingSystemConfigurationId == parkingId && t.EndDate == null);

            AddOrderByDescending(t => t.StartDate);
            ApplyPaging(1, 2);
        }
    }
}
