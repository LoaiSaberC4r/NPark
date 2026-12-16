using FluentValidation;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.PricingSchemaManagement.Command.Update;

public sealed class UpdatePricingSchemaCommandValidator : AbstractValidator<UpdatePricingSchemaCommand>
{
    public UpdatePricingSchemaCommandValidator()
    {
        RuleFor(x => x.Id).NotEmpty().WithMessage(ErrorMessage.PricingSchemeId);
        RuleFor(x => x.CategoryId).NotEqual(Guid.Empty)
            .WithErrorCode("PricingScheme.CategoryId.Invalid")
            .WithMessage(PricingSchemeRules.Message("PricingScheme.CategoryId.Invalid"));
        RuleFor(x => x.Name)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage(ErrorMessage.IsRequired)
            .Must(name => name.Trim().Length <= 100).WithMessage(ErrorMessage.EnterPriceSchema_Name_MaxLength);
        RuleFor(x => x.PricingSchemeType).IsInEnum()
            .WithErrorCode("PricingScheme.Type.Invalid")
            .WithMessage(PricingSchemeRules.Message("PricingScheme.Type.Invalid"));
    }
}
