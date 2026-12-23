using FluentValidation;
using NPark.Domain.Entities;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.TicketsManagement.Command.Add
{
    public sealed class AddTicketCommandValidation : AbstractValidator<AddTicketCommand>
    {
        public AddTicketCommandValidation()
        {
            RuleFor(x => x.ClientRequestId).NotEmpty()
                .WithErrorCode("EntryClientRequestIdRequired")
                .WithMessage(Services.WorkflowMessages.Get("EntryClientRequestIdRequired"));
            // ---------------------------
            // Common rules
            // ---------------------------

            RuleFor(x => x.VehicleNumber)
                .MaximumLength(50)
                .WithMessage(ErrorMessage.VehicleNumberMaxLength)
                .When(x => !string.IsNullOrWhiteSpace(x.VehicleNumber));

            RuleFor(x => x.CardNumber)
                .MaximumLength(50)
                .WithMessage(ErrorMessage.CardNumberMaxLength)
                .When(x => !x.IsSubscriber && !string.IsNullOrWhiteSpace(x.CardNumber));

            RuleFor(x => x.CardNumber)
                .Must(value => ParkingMemberships.NormalizeCard(value) is not { Length: > ParkingMemberships.MaxCardLength })
                .WithErrorCode("Membership.InvalidCardNumber")
                .WithMessage(_ => Services.WorkflowMessages.Get("Membership.InvalidCardNumber"))
                .When(x => x.IsSubscriber);

            // ---------------------------
            // Subscriber rules
            // ---------------------------
            //When(x => x.IsSubscriber, () =>
            //{
            //    RuleFor(x => x)
            //        .Must(HaveCardNumberOrVehicleNumber)
            //        .WithMessage(ErrorMessage.SubscriberTicketCardOrVehicleNumberRequired);
            //});

            // ---------------------------
            // Non-subscriber rules
            // ---------------------------
            //When(x => !x.IsSubscriber, () =>
            //{
            //    RuleFor(x => x.CardNumber)
            //        .Empty()
            //        .WithMessage(ErrorMessage.NonSubscriberTicketCardNumberMustBeEmpty);
            //});
        }

        private static bool HaveCardNumberOrVehicleNumber(AddTicketCommand command)
        {
            return !string.IsNullOrWhiteSpace(command.CardNumber)
                || !string.IsNullOrWhiteSpace(command.VehicleNumber);
        }
    }
}
