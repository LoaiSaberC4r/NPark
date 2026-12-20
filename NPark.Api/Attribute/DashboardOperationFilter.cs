using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using NPark.Api.Controllers;
using NPark.Application.Feature.Finance;
using NPark.Application.Feature.Dashboard;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace NPark.Api.Attribute;

public sealed class DashboardOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (context.MethodInfo.DeclaringType?.IsSubclassOf(typeof(DashboardReadController)) != true) return;
        var section = Enum.Parse<Section>(context.MethodInfo.Name);
        var extra = section == Section.Employee ? " and Read" : "";
        operation.Description = $"Admin with ViewMembershipFinance, GetTickets, ReadMembershipHistory{extra}. See docs/DASHBOARD_V2.md ({section}).";
        if (context.MethodInfo.DeclaringType == typeof(FinanceExplorerController))
            operation.Description = "Authorized finance users only. Supervisor results are restricted to the current gate or office and permitted categories.";

        OpenApiSchema Schema(Type type) => context.SchemaGenerator.GenerateSchema(type, context.SchemaRepository);
        var response = operation.Responses["200"];
        var primary = response.Content["application/json"].Schema;
        var alternate = section switch
        {
            Section.Tickets => typeof(DashboardResponse<HistoricalVehicle[]>),
            Section.Memberships => typeof(DashboardResponse<MembershipEvent[]>),
            Section.Payments => typeof(DashboardResponse<SanctionTicketRow[]>),
            Section.Settlements => typeof(DashboardResponse<ReceiptRow[]>),
            _ => null
        };
        // Empty pages match either schema.
        response.Content.Clear();
        response.Content["application/json"] = new OpenApiMediaType
        {
            Schema = alternate == null ? primary : new OpenApiSchema { AnyOf = [primary, Schema(alternate)] }
        };
        var filters = new[] { typeof(NavigationFilters), typeof(TicketFilters), typeof(OperationFilters),
            typeof(RequestFilters), typeof(MembershipFilters), typeof(MoneyFilters) };
        var drill = context.SchemaRepository.Schemas[Schema(typeof(DrillDown)).Reference.Id];
        drill.Properties["filters"] = new OpenApiSchema { AnyOf = filters.Select(Schema).ToList() };
        foreach (var status in new[] { "400", "401", "403", "404", "409", "500" })
            operation.Responses[status] = new OpenApiResponse
            {
                Description = status switch { "400" => "Invalid filters", "401" => "Authentication required",
                    "403" => "Forbidden", "404" => "Record not found", "409" => "Concurrent operation", _ => "Read failed" },
                Content = { ["application/problem+json"] = new OpenApiMediaType { Schema = Schema(typeof(Microsoft.AspNetCore.Mvc.ProblemDetails)) } }
            };

        // These actions use a local JsonStringEnumConverter. Keep unrelated API enum schemas unchanged.
        foreach (var type in typeof(DashboardFilter).Assembly.GetTypes().Where(t =>
            t.Namespace == typeof(DashboardFilter).Namespace && !t.IsGenericTypeDefinition && t.IsPublic)
            .Concat([typeof(FinanceGroup<PaymentCategory>), typeof(FinanceGroup<CustomerKind>), typeof(FinanceGroup<SettlementState>)]))
        {
            if (!context.SchemaRepository.TryLookupByType(type, out var model) ||
                !context.SchemaRepository.Schemas.TryGetValue(model.Reference.Id, out var dto)) continue;
            foreach (var property in type.GetProperties())
            {
                var enumType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
                var name = System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(property.Name);
                if (enumType.IsEnum && dto.Properties.ContainsKey(name))
                    dto.Properties[name] = EnumSchema(enumType, enumType != property.PropertyType);
            }
        }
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
                p.Schema = EnumSchema(value, false);
        }
    }

    private static OpenApiSchema EnumSchema(Type type, bool nullable) => new()
    {
        Type = "string",
        Nullable = nullable,
        Enum = Enum.GetNames(type).Select(n => (IOpenApiAny)new OpenApiString(n)).ToList()
    };
}
