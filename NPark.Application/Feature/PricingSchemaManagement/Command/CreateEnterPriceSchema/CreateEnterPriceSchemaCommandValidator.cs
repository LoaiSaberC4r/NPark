using FluentValidation;
using NPark.Domain.Entities;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.PricingSchemaManagement.Command.CreateEnterPriceSchema
{
    public sealed class CreateEnterPriceSchemaCommandValidator
          : AbstractValidator<CreateEnterPriceSchemaCommand>
    {
        public CreateEnterPriceSchemaCommandValidator()
        {
            RuleFor(x => x.CategoryId).NotEqual(Guid.Empty)
                .WithErrorCode("PricingScheme.CategoryId.Invalid")
                .WithMessage(PricingSchemeRules.Message("PricingScheme.CategoryId.Invalid"));
            RuleFor(x => x.Name)
                .Cascade(CascadeMode.Stop)
                .NotEmpty()
                .WithMessage(ErrorMessage.EnterPriceSchema_Name_Required)
                .Must(name => name.Trim().Length <= 100)
                .WithMessage(ErrorMessage.EnterPriceSchema_Name_MaxLength);

            RuleFor(x => x.Salary)
                .Must(PricingScheme.IsValidEntrancePrice)
                .WithMessage(ErrorMessage.EnterPriceSchema_Salary_GreaterThanZero);
        }
    }
}
