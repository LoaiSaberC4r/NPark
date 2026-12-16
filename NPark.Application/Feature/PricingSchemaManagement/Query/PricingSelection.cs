using NPark.Domain.Enums;

namespace NPark.Application.Feature.PricingSchemaManagement.Query;

public sealed record PricingSelectionRow<TLeaf>(Guid? CategoryId, string? CategoryName, TLeaf Leaf);

public sealed record PricingCategoryDto<TLeaf>(Guid Id, string Name, IReadOnlyList<TLeaf> Children);

public sealed record PricingTreeDto<TLeaf>(
    PricingSchemeType PricingSchemeType,
    IReadOnlyList<PricingCategoryDto<TLeaf>> Categories,
    IReadOnlyList<TLeaf> StandaloneSchemes)
{
    public static PricingTreeDto<TLeaf> From(PricingSchemeType type, IReadOnlyList<PricingSelectionRow<TLeaf>> rows)
    {
        // The projection is ordered by leaf name and ID. GroupBy preserves that order within each parent.
        var groups = rows.Where(row => row.CategoryId.HasValue)
            .GroupBy(row => row.CategoryId!.Value)
            .Select(group => new PricingCategoryDto<TLeaf>(group.Key, group.First().CategoryName!,
                group.Select(row => row.Leaf).ToArray()))
            .OrderBy(group => group.Name, StringComparer.Ordinal)
            .ThenBy(group => group.Id)
            .ToArray();
        return new(type, groups, rows.Where(row => !row.CategoryId.HasValue).Select(row => row.Leaf).ToArray());
    }
}
