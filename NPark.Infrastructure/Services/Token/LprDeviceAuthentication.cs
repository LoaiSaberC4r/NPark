using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NPark.Application.Options;

namespace NPark.Infrastructure.Services.Token;

internal sealed class LprDeviceAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> schemes,
    ILoggerFactory logger, UrlEncoder encoder, IOptionsMonitor<LprDeviceOptions> devices)
    : AuthenticationHandler<AuthenticationSchemeOptions>(schemes, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var id = Request.Headers["X-Lpr-Device"];
        var key = Request.Headers["X-Lpr-Key"];
        if (id.Count != 1 || key.Count != 1 || id.ToString().Length is < 1 or > 64 ||
            key.ToString().Length is < 32 or > 256)
            return Reject();

        var configured = devices.CurrentValue.Devices;
        var matches = configured.Where(x => x.Id == id.ToString()).Take(2).ToArray();
        if (matches is not [{ Enabled: true } device] || device.GateId == Guid.Empty ||
            device.ParkingSystemConfigurationId <= 0) return Reject();

        var supplied = SHA256.HashData(Encoding.UTF8.GetBytes(key.ToString()));
        bool Matches(string hash) => hash is { Length: 64 } && hash.All(Uri.IsHexDigit) &&
            CryptographicOperations.FixedTimeEquals(supplied, Convert.FromHexString(hash));
        if (!device.KeyHashes.Any(Matches) || configured.Any(d => d != device && d.KeyHashes.Any(Matches)))
            return Reject();

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, device.Id),
            new Claim("lprGate", device.GateId.ToString()),
            new Claim("lprParking", device.ParkingSystemConfigurationId.ToString())], Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
    }

    private static Task<AuthenticateResult> Reject() =>
        Task.FromResult(AuthenticateResult.Fail("LPR authentication required."));
}
