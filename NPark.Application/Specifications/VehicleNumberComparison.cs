using System.Linq.Expressions;
using NPark.Domain.Shared;

namespace NPark.Application.Specifications;

public static class VehicleNumberComparison
{
    public static Expression<Func<TEntity, bool>> Exact<TEntity>(
        Expression<Func<TEntity, string?>> vehicleNumber, string? value)
    {
        var key = VehicleNumberNormalizer.NormalizeForComparison(value);
        return key.Length == 0 ? _ => false : Apply(vehicleNumber, stored => NormalizeStoredValue(stored) == key);
    }

    public static Expression<Func<TEntity, bool>> Contains<TEntity>(
        Expression<Func<TEntity, string?>> vehicleNumber, string? value)
    {
        var key = VehicleNumberNormalizer.NormalizeForComparison(value);
        return key.Length == 0 ? _ => false : Apply(vehicleNumber, stored => NormalizeStoredValue(stored)!.Contains(key));
    }

    // NParkDBContext translates this expression to built-in SQL Server operations.
    public static string? NormalizeStoredValue(string? value) =>
        throw new InvalidOperationException("Stored vehicle numbers must be normalized by the database query.");

    private static Expression<Func<TEntity, bool>> Apply<TEntity>(
        Expression<Func<TEntity, string?>> vehicleNumber, Expression<Func<string?, bool>> predicate) =>
        Expression.Lambda<Func<TEntity, bool>>(Expression.Invoke(predicate, vehicleNumber.Body), vehicleNumber.Parameters);
}
