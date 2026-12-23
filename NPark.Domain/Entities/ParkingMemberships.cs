using BuildingBlock.Domain.EntitiesHelper;

namespace NPark.Domain.Entities
{
    public class ParkingMemberships : Entity<Guid>
    {
        private List<ParkingMembershipsAttachment> _attachments = new List<ParkingMembershipsAttachment>();
        public string Name { get; private set; } = string.Empty;

        public string Phone { get; private set; } = string.Empty;
        public string NationalId { get; private set; } = string.Empty;

        public string VehicleNumber { get; private set; } = string.Empty;
        public string? CardNumber { get; private set; }
        public const int MaxCardLength = 100;

        public static string? NormalizeCard(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static string? CheckedCard(string? value)
        {
            var card = NormalizeCard(value);
            if (card?.Length > MaxCardLength)
                throw new ArgumentOutOfRangeException(nameof(value));
            return card;
        }
        public Guid PricingSchemeId { get; private set; }
        public PricingScheme PricingScheme { get; private set; } = null!;
        public DateTime CreatedAt { get; private set; }
        public DateTime EndDate { get; private set; }
        public IReadOnlyList<ParkingMembershipsAttachment> Attachments => _attachments;

        private ParkingMemberships()
        { }

        public static ParkingMemberships Create(string name, string phone, string nationalId, string vehicleNumber,
            string? cardNumber, PricingScheme pricingScheme, DateTime createdAt, DateTime endDate)
        {
            var membership = new ParkingMemberships
            {
                Id = Guid.NewGuid(),
                Name = name,
                Phone = phone,
                NationalId = nationalId,
                VehicleNumber = vehicleNumber,
                CardNumber = CheckedCard(cardNumber),
                CreatedAt = createdAt,
                EndDate = endDate
            };
            membership.AssignPricingScheme(pricingScheme);
            return membership;
        }

        public DateTime Renew(PricingScheme plan, DateTime businessTime)
        {
            var start = EndDate > businessTime ? EndDate : businessTime;
            var end = plan.CalculateSubscriptionEndDate(start);
            AssignPricingScheme(plan);
            EndDate = end;
            return start;
        }

        public void UpdateEndDate(DateTime endDate) => EndDate = endDate;

        public void AddAttachment(string filePath) => _attachments.Add(ParkingMembershipsAttachment.Create(this.Id, filePath));

        public void RemoveAttachment(Guid attachmentId)
        {
            var attachment = _attachments.FirstOrDefault(a => a.Id == attachmentId);
            if (attachment != null)
            {
                _attachments.Remove(attachment);
            }
        }

        public void RemoveAllAttachments() => _attachments.Clear();

        public void UpdateVehicleNumber(string vehicleNumber) => VehicleNumber = vehicleNumber;

        public void UpdateCardNumber(string? cardNumber) => CardNumber = CheckedCard(cardNumber) ?? CardNumber;

        private void AssignPricingScheme(PricingScheme pricingScheme)
        {
            if (!pricingScheme.IsSubscriptionPlan())
                throw new ArgumentException("A valid subscription pricing scheme is required.", nameof(pricingScheme));

            PricingScheme = pricingScheme;
            PricingSchemeId = pricingScheme.Id;
        }

        public void UpdateName(string name) => Name = name;

        public void UpdatePhone(string phone) => Phone = phone;

        public void UpdateNationalId(string nationalId) => NationalId = nationalId;
    }
}
