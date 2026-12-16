using BuildingBlock.Api;
using BuildingBlock.Api.ControllerTemplate;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Domain.Results;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using NPark.Api.Attribute;
using NPark.Api.Contracts.EnterPriceSchemas;
using NPark.Application.Feature.PricingSchemaManagement.Command.Add;
using NPark.Application.Feature.PricingSchemaManagement.Command.AddOrderSchema;
using NPark.Application.Feature.PricingSchemaManagement.Command.CreateEnterPriceSchema;
using NPark.Application.Feature.PricingSchemaManagement.Command.Delete;
using NPark.Application.Feature.PricingSchemaManagement.Command.Update;
using NPark.Application.Feature.PricingSchemaManagement.Query;
using NPark.Application.Feature.PricingSchemaManagement.Query.GetAll;
using NPark.Application.Feature.PricingSchemaManagement.Query.GetEnterPriceSchemasForSelection;
using NPark.Application.Feature.PricingSchemaManagement.Query.GetOrderSchema;
using NPark.Application.Feature.PricingSchemaManagement.Query.GetPricingSchema;
using NPark.Application.Feature.PricingSchemaManagement.Query.GetRepeatedPricingSchema;
using NPark.Domain.Enums;
using NPark.Domain.Resource;

namespace NPark.Api.Controllers
{
    [Route("api/[controller]")]
    public class PricingSchemaController : ControllerTemplate
    {
        public PricingSchemaController(ISender sender) : base(sender)
        {
        }

        [Permission("Create")]
        [HttpPost(nameof(Add))]
        [ProducesResponseType(204)]
        public async Task<IActionResult> Add([FromBody] AddPricingSchemaCommand command, CancellationToken cancellationToken)
        {
            var result = await sender.Send(command, cancellationToken);
            return result.ToPricingActionResult(cancellationToken);
        }

        [Permission("Update")]
        [HttpPut(nameof(Update))]
        [ProducesResponseType(204)]
        public async Task<IActionResult> Update([FromBody] UpdatePricingSchemaCommand command, CancellationToken cancellationToken)
        {
            var result = await sender.Send(command, cancellationToken);
            return result.ToPricingActionResult(cancellationToken);
        }

        [Permission("Read")]
        [HttpGet(nameof(GetAll))]
        [ProducesResponseType(typeof(BuildingBlock.Domain.SharedDto.Pagination<GetAllPricingSchemaQueryResponse>), 200)]
        [ProducesResponseType(typeof(ProblemDetails), 422)]
        public async Task<IActionResult> GetAll([FromQuery] GetAllPricingSchemaQuery query, CancellationToken cancellationToken)
        {
            var result = await sender.Send(query, cancellationToken);
            return result.ToPricingActionResult(cancellationToken);
        }

        [Microsoft.AspNetCore.Authorization.Authorize]
        [HttpGet(nameof(GetWithoudPagination))]
        [PricingSelection(typeof(GetPricingSchemaQueryResponse))]
        [ProducesResponseType(typeof(GetPricingSchemaQueryResponse[]), 200)]
        [ProducesResponseType(typeof(ProblemDetails), 422)]
        public Task<IActionResult> GetWithoudPagination([FromQuery] string? view, CancellationToken ct) =>
            SelectAsync<GetPricingSchemaQueryResponse>(view, PricingSchemeType.Subscription,
                tree => new GetPricingSchemaQuery(tree), ct);

        [Permission("Delete")]
        [HttpDelete(nameof(Delete))]
        [ProducesResponseType(204)]
        public async Task<IActionResult> Delete([FromQuery] DeletePricingSchemaCommand command, CancellationToken cancellationToken)
        {
            var result = await sender.Send(command, cancellationToken);
            return result.ToPricingActionResult(cancellationToken);
        }

        [Permission("Read")]
        [HttpGet(nameof(GetRepeated))]
        [PricingSelection(typeof(GetRepeatedPricingSchemaQueryResponse))]
        [ProducesResponseType(typeof(GetRepeatedPricingSchemaQueryResponse[]), 200)]
        [ProducesResponseType(typeof(ProblemDetails), 422)]
        public Task<IActionResult> GetRepeated([FromQuery] string? view, CancellationToken ct) =>
            SelectAsync<GetRepeatedPricingSchemaQueryResponse>(view, PricingSchemeType.Exit,
                tree => new GetRepeatedPricingSchemaQuery(tree), ct);

        [Permission("Create")]
        [HttpPost(nameof(AddOrder))]
        [ProducesResponseType(204)]
        public async Task<IActionResult> AddOrder([FromBody] AddOrderSchemaCommand command, CancellationToken cancellationToken)
        {
            var result = await sender.Send(command, cancellationToken);
            return result.ToPricingActionResult(cancellationToken);
        }

        [Permission("Read")]
        [HttpGet(nameof(GetOrder))]
        [ProducesResponseType(typeof(GetOrderSchemaQueryResponse[]), 200)]
        public async Task<IActionResult> GetOrder([FromQuery] GetOrderSchemaQuery query, CancellationToken cancellationToken)
        {
            var result = await sender.Send(query, cancellationToken);
            return result.ToPricingActionResult(cancellationToken);
        }

        [Permission("Create")]
        [HttpPost("create-enter-pricing-schema")]
        [ProducesResponseType(typeof(CreateEnterPriceSchemaCommandResponse), 200)]
        public async Task<IActionResult> CreateEnterPricingSchema(
           [FromBody] CreateEnterPriceSchemaRequest request,
           CancellationToken cancellationToken)
        {
            var command = new CreateEnterPriceSchemaCommand
            {
                Name = request.Name,
                Salary = request.Salary,
                CategoryId = request.CategoryId
            };

            var result = await sender.Send(command, cancellationToken);

            return result.ToPricingActionResult(cancellationToken);
        }

        [Microsoft.AspNetCore.Authorization.Authorize]
        [HttpGet("enter-price-schema-for-selection")]
        [PricingSelection(typeof(GetEnterPriceSchemasForSelectionResponse))]
        [ProducesResponseType(typeof(GetEnterPriceSchemasForSelectionResponse[]), 200)]
        [ProducesResponseType(typeof(ProblemDetails), 422)]
        public Task<IActionResult> GetForSelection([FromQuery] string? view, CancellationToken ct) =>
            SelectAsync<GetEnterPriceSchemasForSelectionResponse>(view, PricingSchemeType.Entrance,
                tree => new GetEnterPriceSchemasForSelectionQuery(tree), ct);

        private async Task<IActionResult> SelectAsync<TLeaf>(string? view, PricingSchemeType type,
            Func<bool, IQuery<IReadOnlyList<PricingSelectionRow<TLeaf>>>> query, CancellationToken ct)
        {
            var tree = string.Equals(view, "tree", StringComparison.OrdinalIgnoreCase);
            if (Request.Query.TryGetValue("view", out var values)
                && (values.Count != 1 || (!tree && !string.Equals(view, "flat", StringComparison.OrdinalIgnoreCase))))
            {
                const string code = "PricingScheme.SelectionView.Invalid";
                return Result.Fail(Error.Validation(code, ErrorMessage.ResourceManager.GetString(code) ?? code))
                    .ToIActionResult(ct);
            }

            var result = await sender.Send(query(tree), ct);
            if (result.IsFailure)
                return result.Errors.ToPricingProblem(ct);
            return tree
                ? Ok(PricingTreeDto<TLeaf>.From(type, result.Value))
                : Ok(result.Value.Select(row => row.Leaf).ToArray());
        }
    }
}
