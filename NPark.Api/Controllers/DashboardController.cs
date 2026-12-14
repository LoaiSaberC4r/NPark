using Microsoft.AspNetCore.Mvc;
using NPark.Infrastructure.Services;
using NPark.Api.Attribute;
using NPark.Application.Services;

namespace NPark.Api.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class DashboardController : ControllerBase
    {
        private readonly IDashboardService _dashboardService;

        public DashboardController(IDashboardService dashboardService)
        {
            _dashboardService = dashboardService;
        }

        [Permission("ViewMembershipFinance")]
        [HttpGet]
        public async Task<IActionResult> Get(
            [FromServices] ParkingBusinessClock clock,
            [FromQuery] DateOnly? from,
            [FromQuery] DateOnly? to,
            CancellationToken cancellationToken)
        {
            var today = clock.BusinessDate;

            var fromDate = from ?? today;
            var toDate = to ?? fromDate;

            if (toDate < fromDate || toDate == DateOnly.MaxValue)
            {
                return BadRequest(new
                {
                    Message = "Provide a valid date range ending before 9999-12-31.",
                    From = fromDate,
                    To = toDate
                });
            }

            var result = await _dashboardService.GetDashboardAsync(
                fromDate,
                toDate,
                cancellationToken);

            return Ok(result);
        }
    }
}