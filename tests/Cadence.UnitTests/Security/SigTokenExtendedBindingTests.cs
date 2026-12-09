using System;
using System.IdentityModel.Tokens.Jwt;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Time;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Security;

/// <summary>
/// Unit tests verifying extended 21 CFR Part 11 claim binding (<c>sig_meaning</c>, <c>sig_reason</c>,
/// <c>rev_digest</c>) in <see cref="SigTokenIssuer"/> and <see cref="SigTokenVerifier"/>.
/// </summary>
[Trait("Category", "Unit")]
public sealed class SigTokenExtendedBindingTests
{
    private static readonly byte[] SecretBytes = Encoding.UTF8.GetBytes("sig-token-extended-binding-secret-key-0123456789abcdef");

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public async Task SigToken_BindsMeaningReasonAndRevisionDigest_AndRejectsMismatches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));
        var verifier = new SigTokenVerifier(clock);

        string token = SigTokenIssuer.Issue(
            new SigTokenGrant(
                Subject: "pi-user-1",
                Username: "Dr. Elena Vance, MD",
                Roles: ["principal_investigator"],
                Action: "/api/v1/atlas/delegation/grant",
                SemanticAction: "atlas.delegation.grant",
                Meaning: "DELEGATE_SITE_DUTY",
                Reason: "Delegate eCRF entry to certified CRC",
                RevisionDigest: "sha256:rev-42-digest"),
            clock.UtcNow,
            SecretBytes);

        // Verify raw JWT contains the Part 11 claims.
        JwtSecurityToken jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
        jwt.Payload[SigTokenClaims.Meaning].Should().Be("DELEGATE_SITE_DUTY");
        jwt.Payload[SigTokenClaims.Reason].Should().Be("Delegate eCRF entry to certified CRC");
        jwt.Payload[SigTokenClaims.RevisionDigest].Should().Be("sha256:rev-42-digest");

        // Mismatched meaning -> 401 REAUTHENTICATION_REQUIRED (and token NOT consumed by stateless VerifyBound).
        Action wrongMeaning = () => verifier.VerifyBound(
            token,
            "pi-user-1",
            new SigTokenBinding(
                Action: "/api/v1/atlas/delegation/grant",
                SemanticAction: "atlas.delegation.grant",
                Meaning: "WRONG_MEANING",
                Reason: "Delegate eCRF entry to certified CRC",
                RevisionDigest: "sha256:rev-42-digest"),
            SecretBytes);
        wrongMeaning.Should().Throw<UnauthorizedAccessException>()
            .WithMessage(SigTokenVerifier.ReauthenticationRequired);

        // Mismatched reason -> 401 REAUTHENTICATION_REQUIRED.
        Action wrongReason = () => verifier.VerifyBound(
            token,
            "pi-user-1",
            new SigTokenBinding(
                Action: "/api/v1/atlas/delegation/grant",
                SemanticAction: "atlas.delegation.grant",
                Meaning: "DELEGATE_SITE_DUTY",
                Reason: "Different reason",
                RevisionDigest: "sha256:rev-42-digest"),
            SecretBytes);
        wrongReason.Should().Throw<UnauthorizedAccessException>()
            .WithMessage(SigTokenVerifier.ReauthenticationRequired);

        // Mismatched revision digest -> 401 REAUTHENTICATION_REQUIRED.
        Action wrongDigest = () => verifier.VerifyBound(
            token,
            "pi-user-1",
            new SigTokenBinding(
                Action: "/api/v1/atlas/delegation/grant",
                SemanticAction: "atlas.delegation.grant",
                Meaning: "DELEGATE_SITE_DUTY",
                Reason: "Delegate eCRF entry to certified CRC",
                RevisionDigest: "sha256:tampered-digest"),
            SecretBytes);
        wrongDigest.Should().Throw<UnauthorizedAccessException>()
            .WithMessage(SigTokenVerifier.ReauthenticationRequired);

        // Exact binding passes stateless verification AND single-use consumption.
        var exactBinding = new SigTokenBinding(
            Action: "/api/v1/atlas/delegation/grant",
            SemanticAction: "atlas.delegation.grant",
            Meaning: "DELEGATE_SITE_DUTY",
            Reason: "Delegate eCRF entry to certified CRC",
            RevisionDigest: "sha256:rev-42-digest");

        JwtSecurityToken verified = verifier.VerifyBound(token, "pi-user-1", exactBinding, SecretBytes);
        verified.Subject.Should().Be("pi-user-1");
        verified.Id.Should().NotBeNullOrWhiteSpace();

        await verifier.ConsumeAsync(verified, ct);

        // Replay after consumption fails with REAUTHENTICATION_REQUIRED.
        Func<Task> replay = () => verifier.VerifyAndConsumeAsync(token, "pi-user-1", exactBinding, SecretBytes, ct);
        await replay.Should().ThrowAsync<UnauthorizedAccessException>()
            .WithMessage(SigTokenVerifier.ReauthenticationRequired);
    }

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public void SigToken_MissingRequiredExtendedClaimInToken_RejectsWhenBindingExpectsIt()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));
        var verifier = new SigTokenVerifier(clock);

        string legacyTokenWithoutExtendedClaims = SigTokenIssuer.Issue(
            new SigTokenGrant(
                Subject: "pi-user-1",
                Username: "Dr. Elena Vance, MD",
                Roles: ["principal_investigator"],
                Action: "/api/v1/atlas/delegation/grant",
                SemanticAction: "atlas.delegation.grant"),
            clock.UtcNow,
            SecretBytes);

        // Backward compatible when binding does not require extended claims.
        JwtSecurityToken ok = verifier.VerifyBound(
            legacyTokenWithoutExtendedClaims,
            "pi-user-1",
            new SigTokenBinding(
                Action: "/api/v1/atlas/delegation/grant",
                SemanticAction: "atlas.delegation.grant"),
            SecretBytes);
        ok.Subject.Should().Be("pi-user-1");

        // Fails closed when caller binds a meaning/reason/revision digest not present in the token.
        Action missingMeaning = () => verifier.VerifyBound(
            legacyTokenWithoutExtendedClaims,
            "pi-user-1",
            new SigTokenBinding(
                Action: "/api/v1/atlas/delegation/grant",
                SemanticAction: "atlas.delegation.grant",
                Meaning: "APPROVE"),
            SecretBytes);
        missingMeaning.Should().Throw<UnauthorizedAccessException>()
            .WithMessage(SigTokenVerifier.ReauthenticationRequired);
    }
}
