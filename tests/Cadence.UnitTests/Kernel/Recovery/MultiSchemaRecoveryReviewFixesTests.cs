using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Cli.Services.Recovery;
using Cadence.Database;
using Cadence.Kernel.Persistence.Recovery;
using Cadence.Kernel.Recovery;
using Cadence.Platform.Host;

using FluentAssertions;

using Microsoft.Extensions.Diagnostics.HealthChecks;

using Xunit;

namespace Cadence.UnitTests.Kernel.Recovery;

/// <summary>
/// Unit regression tests covering PR #6524 review hardening:
/// <list type="bullet">
///   <item>Preserving real active epoch and inner <see cref="Exception"/> on <see cref="WriteAuthorityFencedException"/>.</item>
///   <item>Readiness check <see cref="MultiSchemaFencingHealthCheck"/> failing when governed tables lack triggers.</item>
///   <item><c>BEFORE INSERT OR UPDATE OR DELETE</c> trigger DDL and <c>TG_OP = 'DELETE'</c> handling.</item>
///   <item>CLI signature key resolution enforcing 32-character minimum and failing closed outside Development/Testing.</item>
/// </list>
/// </summary>
public sealed class MultiSchemaRecoveryReviewFixesTests
{
    private static readonly string ValidSecret32 = new('a', 32);
    private static readonly string ValidRotatedSecret32 = new('b', 32);

    [Theory]
    [InlineData("Write authority fenced: writer epoch 3 does not match active recovery epoch 7.", 7)]
    [InlineData("Write authority fenced: writer epoch is unset while active recovery epoch is 12.", 12)]
    [InlineData("Unexpected trigger error without epoch", -1)]
    [InlineData("", -1)]
    [InlineData(null, -1)]
    public void ParseActiveDatabaseEpoch_ExtractsRealActiveEpochOrFallsBack(string? messageText, long expectedEpoch)
    {
        GxPProductWriteTransaction.ParseActiveDatabaseEpoch(messageText).Should().Be(expectedEpoch);
    }

    [Fact]
    public void WriteAuthorityFencedException_PreservesInnerExceptionAndActiveEpoch()
    {
        var inner = new InvalidOperationException("KF001 inner trigger failure");
        var ex = new WriteAuthorityFencedException(hostEpoch: 2, activeDatabaseEpoch: 5, innerException: inner);

        ex.HostEpoch.Should().Be(2);
        ex.ActiveDatabaseEpoch.Should().Be(5);
        ex.InnerException.Should().BeSameAs(inner);
        ex.Message.Should().Contain("host epoch 2").And.Contain("authoritative recovery epoch 5");
    }

    [Fact]
    public async Task MultiSchemaFencingHealthCheck_ReportsHealthyWhenAllFenced_AndUnhealthyWhenMissing()
    {
        var healthyCheck = new MultiSchemaFencingHealthCheck(_ => Task.FromResult<IReadOnlyList<string>>([]));
        var healthy = await healthyCheck.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);
        healthy.Status.Should().Be(HealthStatus.Healthy);
        healthy.Data["unfenced_table_count"].Should().Be(0);

        var unhealthyCheck = new MultiSchemaFencingHealthCheck(_ =>
            Task.FromResult<IReadOnlyList<string>>(["core.consumed_signature_tokens", "folio.audit_log_entries"]));
        var unhealthy = await unhealthyCheck.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);
        unhealthy.Status.Should().Be(HealthStatus.Unhealthy);
        unhealthy.Description.Should().Contain("core.consumed_signature_tokens").And.Contain("folio.audit_log_entries");
        unhealthy.Data["unfenced_table_count"].Should().Be(2);
    }

    [Fact]
    public void RecoveryEpochSql_FencingTriggerCoversInsertUpdateDeleteAndReturnsOldOnDelete()
    {
        string functionSql = RecoveryEpochSql.CreateFencingFunction("kernel");
        functionSql.Should().Contain("IF TG_OP = 'DELETE' THEN");
        functionSql.Should().Contain("RETURN OLD;");

        string triggerSql = RecoveryEpochSql.CreateSchemaFencingTrigger("core", "electronic_signature_receipts");
        triggerSql.Should().Contain("BEFORE INSERT OR UPDATE OR DELETE ON \"core\".\"electronic_signature_receipts\"");
    }

    [Fact]
    public void CliResolveDefaultSignatureKeys_FailsClosedOutsideDevelopmentAndTesting()
    {
        Action actUnsetEnv = () => CliMultiSchemaRecoveryRunner.ResolveDefaultSignatureKeys(_ => null);
        actUnsetEnv.Should().Throw<InvalidOperationException>()
            .WithMessage("*outside Development/Testing*");

        Action actProduction = () => CliMultiSchemaRecoveryRunner.ResolveDefaultSignatureKeys(
            key => key == "ASPNETCORE_ENVIRONMENT" ? "Production" : null);
        actProduction.Should().Throw<InvalidOperationException>()
            .WithMessage("*outside Development/Testing*");
    }

    [Theory]
    [InlineData("CADENCE_ENV", "Development")]
    [InlineData("CADENCE_ENV", "Testing")]
    [InlineData("ASPNETCORE_ENVIRONMENT", "Development")]
    [InlineData("ASPNETCORE_ENVIRONMENT", "Testing")]
    public void CliResolveDefaultSignatureKeys_AllowsDevFallbackInDevelopmentOrTesting(string envKey, string envValue)
    {
        var keys = CliMultiSchemaRecoveryRunner.ResolveDefaultSignatureKeys(
            key => key == envKey ? envValue : null);
        keys.Should().ContainKey("v1");
        keys["v1"].Length.Should().Be(32);
    }

    [Fact]
    public void CliResolveDefaultSignatureKeys_EnforcesMinimumSecretLengthAndFormat()
    {
        Action shortPrimary = () => CliMultiSchemaRecoveryRunner.ResolveDefaultSignatureKeys(
            key => key == "GXP_ESIGN_HMAC_KEY" ? "too-short-key" : null);
        shortPrimary.Should().Throw<InvalidOperationException>()
            .WithMessage("*at least 32 characters*");

        Action shortRotated = () => CliMultiSchemaRecoveryRunner.ResolveDefaultSignatureKeys(
            key => key == "GXP_ESIGN_HMAC_KEYS" ? "v0=short" : null);
        shortRotated.Should().Throw<InvalidOperationException>()
            .WithMessage("*at least 32 characters*");

        Action malformedRotated = () => CliMultiSchemaRecoveryRunner.ResolveDefaultSignatureKeys(
            key => key == "GXP_ESIGN_HMAC_KEYS" ? "missing-equals-delimiter" : null);
        malformedRotated.Should().Throw<InvalidOperationException>()
            .WithMessage("*kid=secret*");

        var validKeys = CliMultiSchemaRecoveryRunner.ResolveDefaultSignatureKeys(key => key switch
        {
            "GXP_ESIGN_HMAC_KEY_ID" => "v2",
            "GXP_ESIGN_HMAC_KEY" => ValidSecret32,
            "GXP_ESIGN_HMAC_KEYS" => $"v1={ValidRotatedSecret32}",
            _ => null,
        });
        validKeys.Should().ContainKeys("v1", "v2");
        validKeys["v1"].Length.Should().Be(32);
        validKeys["v2"].Length.Should().Be(32);
    }
}
