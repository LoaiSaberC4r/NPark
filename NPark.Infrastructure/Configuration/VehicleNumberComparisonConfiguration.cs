using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using NPark.Application.Specifications;
using NPark.Domain.Shared;

namespace NPark.Infrastructure.Configuration;

internal static class VehicleNumberComparisonConfiguration
{
    public static void MapVehicleNumberComparison(this ModelBuilder modelBuilder)
    {
        const string lowercase = "abcdefghijklmnopqrstuvwxyz";
        const string collation = "Latin1_General_100_BIN2";
        const string whitespace = VehicleNumberNormalizer.WhitespaceCharacters;
        var from = lowercase + whitespace;
        var to = VehicleNumberNormalizer.NormalizeForComparison(lowercase) + new string(' ', whitespace.Length);

        var method = typeof(VehicleNumberComparison).GetMethod(nameof(VehicleNumberComparison.NormalizeStoredValue))!;
        modelBuilder.HasDbFunction(method).HasTranslation(arguments =>
        {
            var column = new CollateExpression(arguments[0], collation);
            SqlConstantExpression Literal(string value) => new(value, column.TypeMapping);

            var translated = new SqlFunctionExpression("TRANSLATE",
                [column, Literal(from), Literal(to)], nullable: true, argumentsPropagateNullability: [true, false, false],
                typeof(string), column.TypeMapping);
            var compact = new SqlFunctionExpression("REPLACE",
                [translated, Literal(" "), Literal("")], nullable: true, argumentsPropagateNullability: [true, false, false],
                typeof(string), column.TypeMapping);
            return new CollateExpression(compact, collation);
        });
    }
}
