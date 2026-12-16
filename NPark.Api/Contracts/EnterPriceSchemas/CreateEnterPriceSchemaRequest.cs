namespace NPark.Api.Contracts.EnterPriceSchemas
{
    public sealed record CreateEnterPriceSchemaRequest
    {
        public string Name { get; init; } = string.Empty;
        public Guid? CategoryId { get; init; }
        public decimal Salary { get; init; }
    }
}