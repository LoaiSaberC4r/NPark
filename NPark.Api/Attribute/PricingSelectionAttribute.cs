using System.Reflection;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using NPark.Application.Feature.PricingSchemaManagement.Query;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace NPark.Api.Attribute;

[AttributeUsage(AttributeTargets.Method)]
public sealed class PricingSelectionAttribute(Type leafType) : System.Attribute
{
    public Type LeafType { get; } = leafType;
}

public sealed class PricingSelectionOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var selection = context.MethodInfo.GetCustomAttribute<PricingSelectionAttribute>();
        if (selection is null)
            return;

        var view = operation.Parameters.Single(p => p.Name == "view");
        view.Description = "Omit or use flat for the legacy array. Use tree for grouped and standalone schemes.";
        view.Schema.Enum = [new OpenApiString("flat"), new OpenApiString("tree")];
        view.Schema.Default = new OpenApiString("flat");
        operation.Responses["200"] = new OpenApiResponse
        {
            Description = view.Description,
            Content =
            {
                ["application/json"] = new OpenApiMediaType
                {
                    Schema = new OpenApiSchema
                    {
                        OneOf =
                        [
                            context.SchemaGenerator.GenerateSchema(selection.LeafType.MakeArrayType(), context.SchemaRepository),
                            context.SchemaGenerator.GenerateSchema(typeof(PricingTreeDto<>).MakeGenericType(selection.LeafType), context.SchemaRepository)
                        ]
                    }
                }
            }
        };
    }
}
