using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Standards;
using Cadence.Kernel.Standards;
using Cadence.Standards.Blocks;
using Cadence.Testing.Time;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Verifies <c>bc-05</c> (<c>WORK-FEAT-727</c>) conditional question editability and
/// <c>bc-06</c> (<c>WORK-FEAT-737</c>) form-version retirement and restoration.
/// </summary>
public sealed class FormEditabilityAndRetirementTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 14, 0, 0, TimeSpan.Zero);
    private readonly FakeClock _clock = new(Now);
    private readonly InMemoryFormVersionStore _store = new();
    private readonly FormEditabilityAndRetirementService _service;
    private readonly TenantId _tenant = TenantId.New();

    public FormEditabilityAndRetirementTests()
    {
        _service = new FormEditabilityAndRetirementService(_store, _clock);
    }

    [Fact]
    public async Task WorkFeat727_DeclareEditabilityConditions_AuthorizedDeniedAndNonEscalation()
    {
        var ct = TestContext.Current.CancellationToken;
        // CollectionSpecificationJson parses and retains readOnlyWhen on a question
        using var doc = JsonDocument.Parse("""
            {
              "name": "Vital Signs",
              "items": [
                {
                  "id": "SYSBP",
                  "concept": "C25298",
                  "unit": "mm[Hg]",
                  "required": true,
                  "readOnlyWhen": {
                    "expression": "status == 'Verified'",
                    "description": "Lock after SDV"
                  }
                }
              ]
            }
            """);
        var (definition, problems) = CollectionSpecificationJson.Read(doc.RootElement);
        problems.Should().BeEmpty();
        definition!.Items[0].ReadOnlyWhen.Should().Be(new EditabilityCondition("status == 'Verified'", "Lock after SDV"));

        // Authorized operation: author applies supported read-only condition and definition retains it
        var formId = LibraryItemId.New();
        var form = new ManagedFormVersion(formId, _tenant, "vitals-crf", 2, "{\"questions\":[\"SYSBP\"]}", FormReleaseLifecycleStatus.Inactive);
        await _store.SaveAsync(form, ct);

        var authorGrants = new HashSet<string>(StringComparer.Ordinal) { FormLifecycleCapabilities.DeclareEditability };
        var applied = await _service.ApplyEditabilityConditionAsync(
            _tenant, formId, "SYSBP", "status == 'Verified'", "Lock after SDV", authorGrants, ct);
        applied.IsSuccess.Should().BeTrue();
        applied.Value!.EditabilityRestrictions.Should().ContainKey("SYSBP");
        applied.Value.EditabilityRestrictions["SYSBP"].ConditionExpression.Should().Be("status == 'Verified'");

        // Alternate/failed operation: user with denied record access opens question with restriction -> no protected access granted
        var deniedAccess = FormEditabilityAndRetirementService.EvaluateQuestionAccess(
            hasRecordReadAuthority: false,
            hasRecordWriteAuthority: false,
            readOnlyConditionEvaluatesTrue: false);
        deniedAccess.CanRead.Should().BeFalse();
        deniedAccess.CanEdit.Should().BeFalse();

        // Authorized reader with write authority still becomes read-only when condition is true
        var restrictedAccess = FormEditabilityAndRetirementService.EvaluateQuestionAccess(
            hasRecordReadAuthority: true,
            hasRecordWriteAuthority: true,
            readOnlyConditionEvaluatesTrue: true);
        restrictedAccess.CanRead.Should().BeTrue();
        restrictedAccess.CanEdit.Should().BeFalse();
        restrictedAccess.IsReadOnlyRestricted.Should().BeTrue();

        // Scope or permission denied: principal lacks authority -> denied, no state change
        var noGrants = new HashSet<string>(StringComparer.Ordinal);
        var unauthorized = await _service.ApplyEditabilityConditionAsync(
            _tenant, formId, "DIABP", "status == 'Locked'", null, noGrants, ct);
        unauthorized.IsSuccess.Should().BeFalse();
        unauthorized.Error.Should().Be(FormLifecycleErrors.Unauthorized);
        form.EditabilityRestrictions.Should().NotContainKey("DIABP");
    }

    [Fact]
    public async Task WorkFeat737_ManageRetirement_AuthorizedActiveRejectionAndPermissionDenied()
    {
        var ct = TestContext.Current.CancellationToken;
        var releaseGrants = new HashSet<string>(StringComparer.Ordinal)
        {
            FormLifecycleCapabilities.ManageRetirement,
            FormLifecycleCapabilities.ReadHistoricalContent,
        };
        var noGrants = new HashSet<string>(StringComparer.Ordinal);

        // Authorized operation: inactive version retired then restored -> returns to Inactive and historical content remains readable
        var inactiveId = LibraryItemId.New();
        var inactive = new ManagedFormVersion(inactiveId, _tenant, "demographics-crf", 1, "{\"v\":1,\"fields\":[\"AGE\"]}", FormReleaseLifecycleStatus.Inactive);
        await _store.SaveAsync(inactive, ct);

        var retired = await _service.RetireVersionAsync(_tenant, inactiveId, "release-op@site.test", releaseGrants, ct);
        retired.IsSuccess.Should().BeTrue();
        retired.Value!.Status.Should().Be(FormReleaseLifecycleStatus.Retired);

        var restored = await _service.RestoreVersionAsync(_tenant, inactiveId, "release-op@site.test", releaseGrants, ct);
        restored.IsSuccess.Should().BeTrue();
        restored.Value!.Status.Should().Be(FormReleaseLifecycleStatus.Inactive);

        var historical = await _service.GetHistoricalContentAsync(_tenant, inactiveId, releaseGrants, ct);
        historical.IsSuccess.Should().BeTrue();
        historical.Value.Should().Be("{\"v\":1,\"fields\":[\"AGE\"]}");

        // Alternate/failed operation: active published release cannot be retired
        var activeId = LibraryItemId.New();
        var active = new ManagedFormVersion(activeId, _tenant, "demographics-crf", 2, "{\"v\":2}", FormReleaseLifecycleStatus.Active);
        await _store.SaveAsync(active, ct);

        var retireActive = await _service.RetireVersionAsync(_tenant, activeId, "release-op@site.test", releaseGrants, ct);
        retireActive.IsSuccess.Should().BeFalse();
        retireActive.Error.Should().Be(FormLifecycleErrors.ActiveReleaseCannotBeRetired);
        active.Status.Should().Be(FormReleaseLifecycleStatus.Active);

        // Scope or permission denied: principal lacks authority -> denied, no protected content or state change
        var deniedRetire = await _service.RetireVersionAsync(_tenant, inactiveId, "viewer@site.test", noGrants, ct);
        deniedRetire.IsSuccess.Should().BeFalse();
        deniedRetire.Error.Should().Be(FormLifecycleErrors.Unauthorized);
        inactive.Status.Should().Be(FormReleaseLifecycleStatus.Inactive);

        var deniedHistorical = await _service.GetHistoricalContentAsync(_tenant, inactiveId, noGrants, ct);
        deniedHistorical.IsSuccess.Should().BeFalse();
        deniedHistorical.Error.Should().Be(FormLifecycleErrors.Unauthorized);
    }

    private sealed class InMemoryFormVersionStore : IManagedFormVersionStore
    {
        private readonly Dictionary<LibraryItemId, ManagedFormVersion> _versions = [];

        public Task<ManagedFormVersion?> FindAsync(TenantId tenantId, LibraryItemId formVersionId, CancellationToken ct) =>
            Task.FromResult(_versions.TryGetValue(formVersionId, out var v) && v.TenantId == tenantId ? v : null);

        public Task SaveAsync(ManagedFormVersion version, CancellationToken ct)
        {
            _versions[version.Id] = version;
            return Task.CompletedTask;
        }
    }
}
