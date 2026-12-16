using BuildingBlock.Api.ControllerTemplate;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using NPark.Api.Attribute;
using NPark.Application.Feature.PricingSchemeCategoryManagement.Command.Add;
using NPark.Application.Feature.PricingSchemeCategoryManagement.Command.Delete;
using NPark.Application.Feature.PricingSchemeCategoryManagement.Command.Update;
using NPark.Application.Feature.PricingSchemeCategoryManagement.Query.GetAll;
using NPark.Application.Feature.PricingSchemeCategoryManagement.Shared;

namespace NPark.Api.Controllers;

[Route("api/[controller]")]
[ProducesResponseType(typeof(ProblemDetails), 422)]
public sealed class PricingSchemeCategoryController(ISender mediator) : ControllerTemplate(mediator)
{
    [Permission("Create")]
    [HttpPost(nameof(Add))]
    [ProducesResponseType(typeof(PricingCategoryResponse), 200)]
    [ProducesResponseType(typeof(ProblemDetails), 409)]
    public async Task<IActionResult> Add([FromBody] AddPricingCategoryCommand command, CancellationToken ct) =>
        (await sender.Send(command, ct)).ToPricingActionResult(ct);

    [Permission("Update")]
    [HttpPut(nameof(Update))]
    [ProducesResponseType(204)]
    [ProducesResponseType(typeof(ProblemDetails), 404)]
    [ProducesResponseType(typeof(ProblemDetails), 409)]
    public async Task<IActionResult> Update([FromBody] UpdatePricingCategoryCommand command, CancellationToken ct) =>
        (await sender.Send(command, ct)).ToPricingActionResult(ct);

    [Permission("Delete")]
    [HttpDelete(nameof(Delete))]
    [ProducesResponseType(204)]
    [ProducesResponseType(typeof(ProblemDetails), 404)]
    [ProducesResponseType(typeof(ProblemDetails), 409)]
    public async Task<IActionResult> Delete([FromQuery] DeletePricingCategoryCommand command, CancellationToken ct) =>
        (await sender.Send(command, ct)).ToPricingActionResult(ct);

    [Permission("Read")]
    [HttpGet(nameof(GetAll))]
    [ProducesResponseType(typeof(PricingCategoryResponse[]), 200)]
    public async Task<IActionResult> GetAll([FromQuery] GetPricingCategoriesQuery query, CancellationToken ct) =>
        (await sender.Send(query, ct)).ToPricingActionResult(ct);
}
