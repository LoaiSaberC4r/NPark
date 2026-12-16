using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using FluentValidation;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using static NPark.Application.Feature.PricingSchemaManagement.PricingSchemeRules;

namespace NPark.Application.Feature.PricingSchemeCategoryManagement.Shared;

public sealed record PricingCategoryResponse(Guid Id, string Name, PricingSchemeType PricingSchemeType, int ChildrenCount);

internal static class PricingCategoryRules
{
    internal static void ValidName<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(name => !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= 100)
            .WithErrorCode("PricingCategory.Name.Invalid").WithMessage(Message("PricingCategory.Name.Invalid"));

    internal static Error NotFound() => Error.NotFound("PricingCategory.NotFound", Message("PricingCategory.NotFound"));
    internal static Error Duplicate() => Error.Conflict("PricingCategory.Name.AlreadyExists", Message("PricingCategory.Name.AlreadyExists"));
    internal static Error HasChildren() => Error.Conflict("PricingCategory.Delete.HasChildren", Message("PricingCategory.Delete.HasChildren"));
    internal static Error DuplicateLeaf() => Error.Conflict("PricingScheme.Name.AlreadyExistsInCategory",
        Message("PricingScheme.Name.AlreadyExistsInCategory"));

    internal static Task<bool> NameExistsAsync(IGenericRepository<PricingSchemeCategory> categories,
        PricingSchemeType type, string name, Guid? exceptId, CancellationToken ct) =>
        categories.IsExistAsync(x => x.Type == type && x.Name == name.Trim() && x.Id != exceptId, ct);

    // Flush inside TransactionBehavior so a recognized constraint failure rolls back the whole command.
    internal static async Task<Error?> SaveAsync(IUnitOfWork db, CancellationToken ct, bool deleting = false)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return null;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 or 547 } sql)
        {
            if (sql.Number is 2601 or 2627)
            {
                if (sql.Message.Contains("UX_PricingSchemeCategories_Type_Name", StringComparison.Ordinal))
                    return Duplicate();
                if (sql.Message.Contains("UX_PricingSchemes_CategoryId_Name", StringComparison.Ordinal))
                    return DuplicateLeaf();
            }
            else if (sql.Message.Contains("FK_PricingSchemes_Category_Type", StringComparison.Ordinal))
                return deleting ? HasChildren() : NotFound();
            else if (sql.Message.Contains("CK_PricingSchemeCategories_Type", StringComparison.Ordinal))
                return Error.Validation("PricingCategory.Type.Invalid", Message("PricingCategory.Type.Invalid"));

            throw;
        }
    }
}
