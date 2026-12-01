using FluentValidation;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.PricingSchemaManagement.Command.AddOrderSchema;

public sealed class AddOrderSchemaCommandValidation : AbstractValidator<AddOrderSchemaCommand>
{
    public AddOrderSchemaCommandValidation()
    {
        RuleFor(x => x.OrderSchema).Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage(ErrorMessage.IsRequired)
            .Must(items => items.All(item => item is not null)).WithMessage(ErrorMessage.IsRequired)
            .Must(items => items.Select(item => item.Count).Distinct().Count() == items.Count)
            .WithErrorCode("PricingScheme.Exit.DuplicatePosition")
            .WithMessage(PricingSchemeRules.Message("PricingScheme.Exit.DuplicatePosition"));

        RuleForEach(x => x.OrderSchema).ChildRules(order =>
        {
            order.RuleFor(item => item.PricingSchemaId).NotEmpty().WithMessage(ErrorMessage.PricingSchemeId);
            order.RuleFor(item => item.Count).GreaterThan(0).WithMessage(ErrorMessage.IsRequired);
        });
    }
}
