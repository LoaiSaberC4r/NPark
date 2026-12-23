using BuildingBlock.Application.Abstraction;
using Microsoft.AspNetCore.Http;

namespace NPark.Application.Feature.TicketsManagement.Command.Add
{
    public sealed record AddTicketCommand : ICommand<AddTicketCommandResponse>
    {
        [Microsoft.AspNetCore.Mvc.ModelBinding.BindNever]
        public bool RequireExpectedAmount { get; init; }
        public decimal? ExpectedBasePrice { get; init; }
        public Guid ClientRequestId { get; init; }

        // Vehicle number is optional (for non-subscribers).
        public string? VehicleNumber { get; init; }

        // True => Subscriber path, False => Normal ticket.
        public bool IsSubscriber { get; init; }

        // A subscriber can also be identified by a unique vehicle number.
        public string? CardNumber { get; init; }

        public List<IFormFile>? TicketsImages { get; set; }
        public Guid? PricingSchemaId { get; init; }
        public IFormFile? ScannerPhoto { get; set; }
    }
}
