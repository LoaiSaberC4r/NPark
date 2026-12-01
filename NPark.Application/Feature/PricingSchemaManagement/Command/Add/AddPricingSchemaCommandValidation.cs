using BuildingBlock.Application.Repositories;
using FluentValidation;
using FluentValidation.Results;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.PricingSchemaManagement.Command.Add;

public sealed class AddPricingSchemaCommandValidation : AbstractValidator<AddPricingSchemaCommand>
{
    public AddPricingSchemaCommandValidation(IGenericRepository<PricingScheme> repository)
    {
        RuleFor(x => x.Name)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage(ErrorMessage.IsRequired)
            .Must(name => name.Trim().Length <= 100).WithMessage(ErrorMessage.EnterPriceSchema_Name_MaxLength)
            .MustAsync(async (name, ct) => !await repository.IsExistAsync(p => p.Name == name.Trim(), ct))
            .WithMessage(ErrorMessage.PricingSchemaNameExist);

        RuleFor(x => x.PricingSchemeType).Custom((_, context) =>
        {
            var request = context.InstanceToValidate;
            var type = request.ResolveType();
            if (type == PricingSchemeType.Entrance)
            {
                context.AddFailure(new ValidationFailure(nameof(request.PricingSchemeType),
                    PricingSchemeRules.Message("PricingScheme.Type.Invalid")) { ErrorCode = "PricingScheme.Type.Invalid" });
                return;
            }

            var error = PricingSchemeRules.ValidateWrite(type, request.IsEnterPriceSchema, request.IsRepeated,
                request.DurationType, request.TotalDays, request.TotalHours, request.StartTime, request.EndTime, request.Price);
            if (error is not null)
                context.AddFailure(new ValidationFailure(nameof(request.PricingSchemeType), error.Message) { ErrorCode = error.Code });
        });
    }
}
