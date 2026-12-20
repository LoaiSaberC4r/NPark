using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using NPark.Api.Controllers;
using NPark.Application.Feature.Dashboard;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace NPark.Api.Attribute;

public sealed class DashboardOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (context.MethodInfo.DeclaringType != typeof(DashboardV2Controller)) return;
        var section = Enum.Parse<Section>(context.MethodInfo.Name);
        var extra = section == Section.Employee ? " and Read" : "";
        operation.Description = $"Admin with ViewMembershipFinance, GetTickets, ReadMembershipHistory{extra}. See docs/DASHBOARD_V2.md ({section}).";
        var names = DashboardFilter.Parameters(section).Split(' ');
        foreach (var p in operation.Parameters.Where(p => p.In == ParameterLocation.Query).ToArray())
        {
            if (!names.Contains(p.Name, StringComparer.OrdinalIgnoreCase))
            {
                operation.Parameters.Remove(p);
                continue;
            }
            var type = typeof(DashboardFilter).GetProperties().First(x => x.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase)).PropertyType;
            if (Nullable.GetUnderlyingType(type) is { IsEnum: true } value)
                p.Schema = new OpenApiSchema
                {
                    Type = "string",
                    Enum = Enum.GetNames(value)
                    .Select(n => (IOpenApiAny)new OpenApiString(n)).ToList()
                };
        }
    }
}
