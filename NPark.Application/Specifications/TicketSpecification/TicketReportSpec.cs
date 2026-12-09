using BuildingBlock.Domain.Specification;
using NPark.Application.Feature.TicketsManagement.Query.ReportTickets;
using NPark.Domain.Entities;
using NPark.Domain.FileNames;
using LinqKit;

namespace NPark.Application.Specifications.TicketSpecification
{
    internal sealed class TicketReportSpec : Specification<TicketArchive, ReportTicketsResponse>
    {
        public TicketReportSpec(ReportTicketsQuery request)
        {
            Include(x => x.UserCollector);
            Include(x => x.TicketArchiveAttachments);

            var fromDate = request.FromDate.Date;
            var toDateExclusive = request.ToDate.Date.AddDays(1);

            AddCriteria(x =>
                x.StartDate >= fromDate &&
                x.StartDate < toDateExclusive);

            if (!string.IsNullOrWhiteSpace(request.SearchTerm))
            {
                var searchTerm = request.SearchTerm.Trim();

                var plateMatches = VehicleNumberComparison.Contains<TicketArchive>(x => x.VehicleNumber, searchTerm);
                AddCriteria(plateMatches.Or(x => x.UserCollector != null && x.UserCollector.Name.Contains(searchTerm)));
            }

            Select(x => new ReportTicketsResponse
            {
                TicketId = x.Id,
                EnterDate = x.StartDate,
                ExitDate = x.EndDate,
                VehicleNumber = x.VehicleNumber,
                IsSubscribed = x.IsSubscriber,
                Price = x.Price,
                CollectorName = x.UserCollector == null ? string.Empty : x.UserCollector.Name,
                TicketNumber = x.UniqueCode,

                Attachments = x.TicketArchiveAttachments
                    .Select(a => new ReportTicketAttachmentResponse
                    {
                        ImagePath = "Media/" + FileNames.TicketAttachments + "/" + a.FilePath
                    })
                    .ToList()
            });
        }
    }
}
