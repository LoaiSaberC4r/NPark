using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using NPark.Application.Feature.PricingSchemaManagement.Command.CreateEnterPriceSchema;
using NPark.Application.Feature.PricingSchemeCategoryManagement.Shared;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.PricingSchemaManagement;

internal static class PricingSchemeRules
{
    internal static string Message(string code) =>
        ErrorMessage.ResourceManager.GetString(code) ?? code;

    internal static Error? ValidateWrite(PricingSchemeType type, bool? isEntrance, bool? isRepeated,
        DurationType? duration, int? days, int? hours, TimeSpan? start, TimeSpan? end, decimal price)
    {
        if (!Enum.IsDefined(type))
            return Error.Validation("PricingScheme.Type.Invalid", Message("PricingScheme.Type.Invalid"));

        if ((isEntrance.HasValue && isEntrance.Value != (type == PricingSchemeType.Entrance))
            || (isRepeated.HasValue && isRepeated.Value != (type == PricingSchemeType.Exit)))
            return Error.Validation("PricingScheme.Type.Mismatch", Message("PricingScheme.Type.Mismatch"));

        if (price < 0 || (type == PricingSchemeType.Entrance && !PricingScheme.IsValidEntrancePrice(price)))
            return Error.Validation("PricingScheme.Price.Invalid", ErrorMessage.InvalidPrice);

        var validFields = type switch
        {
            PricingSchemeType.Entrance => (duration is null or DurationType.Days)
                && (days is null or 1) && hours is null && start is null && end is null,
            PricingSchemeType.Exit => duration == DurationType.Hours && hours > 0
                && days is null && start is null && end is null,
            PricingSchemeType.Subscription => duration.HasValue && start.HasValue && end.HasValue
                && PricingScheme.IsValidSubscriptionDuration(duration.Value, days, hours)
                && PricingScheme.IsValidSubscriptionWindow(start, end),
            _ => false
        };

        return validFields ? null : Error.Validation(
            "PricingScheme.Fields.Invalid", Message("PricingScheme.Fields.Invalid"));
    }

    internal static async Task<Error?> ApplyCategoryAsync(IUnitOfWork db, PricingScheme scheme,
        Guid? categoryId, string name, bool creating, CancellationToken ct)
    {
        var schemes = db.Repository<PricingScheme>();
        name = name.Trim();

        if (categoryId is { } id)
        {
            var category = await db.Repository<PricingSchemeCategory>().GetByIdAsync(id, ct);
            if (category is null)
                return PricingCategoryRules.NotFound();
            if (category.Type != scheme.Type)
                return Error.Validation("PricingCategory.TypeMismatch", Message("PricingCategory.TypeMismatch"));
            if (await schemes.IsExistAsync(x => x.CategoryId == id && x.Id != scheme.Id && x.Name == name, ct))
                return PricingCategoryRules.DuplicateLeaf();

            scheme.AssignCategory(category);
            return null;
        }

        // Legacy standalone edits have no duplicate check. Only creation and detachment enter this scope.
        if (!creating && scheme.CategoryId is null)
            return null;

        if (scheme.Type == PricingSchemeType.Entrance)
        {
            if (await schemes.AnyWithSpecAsync(new EnterPriceSchemaByNameSpec(name, scheme.Id), ct))
                return Error.Conflict("EnterPriceSchema.Name.AlreadyExists", ErrorMessage.EnterPriceSchema_Name_AlreadyExists);
        }
        else if (await schemes.IsExistAsync(x => x.CategoryId == null && x.Id != scheme.Id && x.Name == name, ct))
        {
            // Retain the original FluentValidation response for general standalone creation.
            return Error.Validation("Validation.AsyncPredicateValidator", ErrorMessage.PricingSchemaNameExist);
        }

        scheme.RemoveCategory();
        return null;
    }

    internal static Error SubscriptionRequired() =>
        Error.Validation("PricingScheme.Subscription.Required", Message("PricingScheme.Subscription.Required"));
}
