using BuildingBlock.Application.Abstraction;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.PricingSchemaManagement.Command.CreateEnterPriceSchema
{
    public sealed record CreateEnterPriceSchemaCommand
       : ITransactionalCommand<CreateEnterPriceSchemaCommandResponse>
    {
        public string Name { get; init; } = string.Empty;
        public Guid? CategoryId { get; init; }
        public decimal Salary { get; init; }
    }

    public sealed record CreateEnterPriceSchemaCommandResponse
    {
        public string? CategoryName { get; init; }
        public Guid Id { get; init; }
        public string Name { get; init; } = string.Empty;
        public Guid? CategoryId { get; init; }
        public decimal Salary { get; init; }
        public PricingSchemeType PricingSchemeType { get; init; }
        public bool IsEnterPriceSchema { get; init; }
    }
}