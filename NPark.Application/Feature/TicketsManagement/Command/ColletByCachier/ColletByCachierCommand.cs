using BuildingBlock.Application.Abstraction;

namespace NPark.Application.Feature.TicketsManagement.Command.ColletByCachier
{
    public sealed record ColletByCachierCommand : ITransactionalCommand
    {
        [System.Text.Json.Serialization.JsonIgnore]
        public bool RequireExpectedAmount { get; init; }
        public decimal? ExpectedBasePrice { get; init; }
        public Guid TicketId { get; init; }
    }
}