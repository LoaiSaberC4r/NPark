using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using NPark.Domain.Entities;
using NPark.Application.Services;
using NPark.Application.Options;
using Microsoft.Extensions.Options;

namespace NPark.Application.Feature.GateManagement.Query.GetGateConnectionInfo
{
    internal sealed class GetGateConnectionInfoQueryHandler(IGenericRepository<ParkingGate> reader,
        OperationalGateAccess access, IOptions<LprExitOptions> lpr, IOptions<GateOperationOptions> operations)
        : IQueryHandler<GetGateConnectionInfoQuery, GetGateConnectionInfoQueryResponse>
    {
        public async Task<Result<GetGateConnectionInfoQueryResponse>> Handle(
            GetGateConnectionInfoQuery request,
            CancellationToken cancellationToken)
        {
            if (await access.CurrentAsync(GatePurpose.Read, cancellationToken, request.GateId) == null)
                return Result<GetGateConnectionInfoQueryResponse>.Fail(OperationalGateAccess.Denied);

            var result = await reader.FirstOrDefaultWithSpecAsync
                (new ParkingGateConnectionInfoReaderSpec(request.GateId), cancellationToken);

            if (result is null)
            {
                return Result<GetGateConnectionInfoQueryResponse>
                    .Fail(GetGateConnectionInfoErrors.GateNotFound);
            }

            return Result<GetGateConnectionInfoQueryResponse>.Ok(result with
            {
                LprAutomationMode = lpr.Value.AutomationMode,
                EnableExitGateMqtt = operations.Value.EnableExitGateMqtt,
                ONVIFCameraSetting = result.ONVIFCameraSetting is { } camera
                    ? camera with { Url = SafeUrl(camera.Url) } : null
            });
        }

        private static string SafeUrl(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https" or "rtsp"))
                return string.Empty;
            return new UriBuilder(uri) { UserName = "", Password = "", Query = "", Fragment = "" }.Uri.AbsoluteUri;
        }
    }
}