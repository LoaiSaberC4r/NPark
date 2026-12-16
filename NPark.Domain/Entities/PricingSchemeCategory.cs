using BuildingBlock.Domain.EntitiesHelper;
using NPark.Domain.Enums;

namespace NPark.Domain.Entities;

public sealed class PricingSchemeCategory : Entity<Guid>
{
    private readonly List<PricingScheme> _pricingSchemes = new();

    public string Name { get; private set; } = string.Empty;
    public PricingSchemeType Type { get; private set; }
    public IReadOnlyCollection<PricingScheme> PricingSchemes => _pricingSchemes;

    private PricingSchemeCategory() { }

    public static PricingSchemeCategory Create(string name, PricingSchemeType type)
    {
        if (!Enum.IsDefined(type))
            throw new ArgumentOutOfRangeException(nameof(type));

        var category = new PricingSchemeCategory { Id = Guid.NewGuid(), Type = type };
        category.Rename(name);
        return category;
    }

    public void Rename(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        name = name.Trim();
        if (name.Length > 100)
            throw new ArgumentException("The category name must be at most 100 characters.", nameof(name));
        Name = name;
    }
}
