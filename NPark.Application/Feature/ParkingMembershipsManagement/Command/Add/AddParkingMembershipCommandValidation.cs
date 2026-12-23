using FluentValidation;
using NPark.Domain.Entities;
using NPark.Application.Services;
using Microsoft.AspNetCore.Http;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.ParkingMembershipsManagement.Command.Add
{
    public sealed class AddParkingMembershipCommandValidation
    : AbstractValidator<AddParkingMembershipCommand>
    {
        public AddParkingMembershipCommandValidation()
        {
            RuleFor(x => x.Name)
                .NotEmpty()
                .WithMessage(ErrorMessage.Name_Required)
                .MaximumLength(100);

            RuleFor(x => x.Phone)
                .NotEmpty()
                .WithMessage(ErrorMessage.Phone_Required)
                .Matches(@"^01[0-9]{9}$")
                .WithMessage(ErrorMessage.Invalid_PhoneNumber);

            RuleFor(x => x.NationalId)
                .NotEmpty()
                .WithMessage(ErrorMessage.Invalid_NationalId)
                .Matches(@"^\d{14}$")
                .WithMessage(ErrorMessage.Invalid_NationalId);

            RuleFor(x => x.VehicleNumber)
                .NotEmpty()
                .WithMessage(ErrorMessage.VehicleNumber_Required)
                .MaximumLength(20);

            RuleFor(x => x.CardNumber)
                .Must(value => ParkingMemberships.NormalizeCard(value) is not { Length: > ParkingMemberships.MaxCardLength })
                .WithErrorCode("Membership.InvalidCardNumber")
                .WithMessage(_ => WorkflowMessages.Get("Membership.InvalidCardNumber"));

            RuleFor(x => x.PricingSchemeId)
                .NotEmpty()
                .WithMessage(ErrorMessage.PricingSchemeId);

            RuleForEach(x => x.VehicleImage)
                .Must(BeAValidImage!)
                .WithMessage(ErrorMessage.Invalid_Image)
                .When(x => x.VehicleImage is { Count: > 0 });
        }

        private static bool BeAValidImage(IFormFile file)
        {
            var allowedExtensions = new[] { ".jpg", ".jpeg", ".png" };
            var fileExtension = Path.GetExtension(file.FileName)?.ToLower();
            return allowedExtensions.Contains(fileExtension);
        }
    }
}