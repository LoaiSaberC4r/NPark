using BuildingBlock.Domain.Results;

namespace NPark.Application.Feature.Finance;

public record FinanceFilter
{
    public Guid? EmployeeUserId { get; init; }
    public Guid? GateId { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public int PageNumber { get; init; } = 1;
    public int PageSize { get; init; } = 25;
    internal int Offset => (PageNumber - 1) * PageSize;
    internal bool Valid => EmployeeUserId != Guid.Empty && GateId != Guid.Empty && !(To < From) &&
        To != DateOnly.MaxValue && PageNumber > 0 && PageSize is > 0 and <= 100 && (long)PageNumber * PageSize <= int.MaxValue;
    internal static Error Invalid => Error.Validation("Finance.InvalidFilter", "Check the period, category, IDs and page bounds.");
}
