using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Time;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Cadence.Platform.Host;

internal sealed class ProductReadCallerHandler(
    IHttpContextAccessor httpContextAccessor,
    IOptionsMonitor<GatewayAuthenticationOptions> options,
    IGxPClock clock) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        HttpContext? context = httpContextAccessor.HttpContext;
        string? secret = options.Get(GatewayAuthenticationHandler.SchemeName).GatewaySecret;
        if (request.Method != HttpMethod.Get
            || context?.User.Identity?.IsAuthenticated is not true
            || ClinicalScopeGuard.ResolvePrincipal(context) is not { TenantId: { Length: > 0 } } caller
            || string.IsNullOrWhiteSpace(secret))
        {
            throw new HttpRequestException("Product evidence reads require a verified staff caller and signing configuration.");
        }

        var identity = new GatewayIdentity(
            caller.UserId,
            caller.RawRoles,
            caller.AssignedSites,
            SponsorId: caller.SponsorId,
            TenantId: caller.TenantId,
            StudyIds: caller.AssignedStudies,
            TenantReadOnly: caller.TenantReadOnly,
            ProductFamilies: caller.ProductFamilies,
            TenantScoping: caller.TenantScoping);
        foreach (var (name, value) in identity.ToSignedHeaders(clock.UtcNow, GatewayIdentity.EncodeSecret(secret)))
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        return base.SendAsync(request, cancellationToken);
    }
}
