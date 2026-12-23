using FluentValidation;
using NPark.Domain.Entities;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.TicketsManagement.Command.CalculateSalaryForSubscriber
{
    public sealed class CalculateSalaryForSubscriberCommandValidation
        : AbstractValidator<CalculateSalaryForSubscriberCommand>
    {
        public CalculateSalaryForSubscriberCommandValidation()
        {
            RuleFor(x => x.CardNumber)
                .NotEmpty()
                .WithMessage(ErrorMessage.IsRequired)
                .Must(value => ParkingMemberships.NormalizeCard(value) is not { Length: > ParkingMemberships.MaxCardLength })
                .WithMessage(_ => Services.WorkflowMessages.Get("Membership.InvalidCardNumber"));
        }
    }
}