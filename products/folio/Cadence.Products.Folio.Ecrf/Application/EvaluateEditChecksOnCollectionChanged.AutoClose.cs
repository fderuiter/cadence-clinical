using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Validation;
using Cadence.Products.Folio.Ecrf.Domain;

namespace Cadence.Products.Folio.Ecrf.Application;

internal sealed partial class EvaluateEditChecksOnCollectionChanged
{
    private async Task CloseConcludedAutoQueriesOnUnchangedValuesAsync(
        TenantId tenant,
        ValidationFindingView finding,
        IReadOnlyDictionary<ObservationId, int> currentRevisions,
        List<FormQuery> formQueries,
        ValidationRunId decidedOnRun,
        FindingStatus decisionStatus,
        CommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        if (formQueries.Count == 0)
        {
            return;
        }

        var autoIds = new HashSet<FormQueryId>();
        for (var episode = 0; episode <= formQueries.Count; episode++)
        {
            autoIds.Add(DeriveAutoQueryId(tenant, finding.Id, episode));
        }

        var activeAutoQueries = formQueries
            .Where(q => autoIds.Contains(q.Id)
                && q.Origin == FormQueryOrigin.System
                && q.Status is FormQueryStatus.Open or FormQueryStatus.Answered)
            .Where(q => finding.Observed.Count > 0
                ? currentRevisions.ContainsKey(q.ObservationId) && (finding.Decision?.DecidedOnRun == finding.LastDetectedRun || currentRevisions[q.ObservationId] == q.Revision)
                : currentRevisions.TryGetValue(q.ObservationId, out var rev) && rev == q.Revision)
            .ToList();

        var verb = decisionStatus == FindingStatus.Accepted ? "accepted" : "explained";
        foreach (var query in activeAutoQueries)
        {
            var closeReason = TrimText(
                $"Automated closure: validation finding {finding.PackKey}/{finding.RuleId} was {verb} on unchanged values.",
                AssertionText.MaxLength);
            var closeResult = await sender.SendAsync(
                new CloseFormQuery(
                    tenant,
                    query.Id,
                    query.EnrollmentId,
                    $"auto-query:close:{query.Id.Value:D}:{verb}:{decidedOnRun.Value:D}",
                    closeReason),
                metadata,
                cancellationToken).ConfigureAwait(false);

            if (closeResult.Error is { } error
                && error.Code != KernelErrors.AlreadyExists.Code
                && error.Code != FormQueryErrors.InvalidTransition.Code
                && error.Code != AssertionErrors.Locked.Code)
            {
                throw new InvalidOperationException(
                    $"Closing automated query {query.Id.Value:D} after finding {verb} failed: {error.Code} ({error.Message}).");
            }
        }
    }

    private static bool AreObservedValuesUnchanged(
        ValidationFindingView finding,
        CollectionRuleInput target,
        IReadOnlyList<CollectionRuleInput> enrollmentForms)
    {
        if (finding.Observed.Count == 0)
        {
            return true;
        }

        var siblings = enrollmentForms.Count > 0 ? enrollmentForms : [target];
        var currentValues = BuildComparableValues(target, siblings);
        foreach (var expected in finding.Observed)
        {
            currentValues.TryGetValue(expected.Variable, out var actual);
            if (!string.Equals(expected.Value, actual, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static Dictionary<string, string?> BuildComparableValues(
        CollectionRuleInput target,
        IReadOnlyList<CollectionRuleInput> enrollmentForms)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        var recordedByItem = target.Values.ToDictionary(v => v.ItemId, v => (ObservationValue?)v.Value, StringComparer.Ordinal);
        foreach (var itemId in target.Items.Select(i => i.Id).Concat(recordedByItem.Keys).Distinct(StringComparer.Ordinal))
        {
            recordedByItem.TryGetValue(itemId, out var raw);
            var formatted = FormatObservedValue(raw);
            values[itemId] = formatted;
            values[$"{target.CollectionSpecId}.{itemId}"] = formatted;
        }

        var latestBySpec = enrollmentForms
            .Where(f => f.CollectionInstanceId != target.CollectionInstanceId
                && !string.Equals(f.CollectionSpecId, target.CollectionSpecId, StringComparison.Ordinal))
            .GroupBy(f => f.CollectionSpecId, StringComparer.Ordinal)
            .Select(g => g.OrderBy(f => f.OpenedAt).ThenBy(f => f.CollectionInstanceId).Last());
        foreach (var sibling in latestBySpec)
        {
            var siblingRecorded = sibling.Values.ToDictionary(v => v.ItemId, v => (ObservationValue?)v.Value, StringComparer.Ordinal);
            foreach (var siblingItemId in sibling.Items.Select(i => i.Id).Concat(siblingRecorded.Keys).Distinct(StringComparer.Ordinal))
            {
                siblingRecorded.TryGetValue(siblingItemId, out var raw);
                var formatted = FormatObservedValue(raw);
                values[$"{sibling.CollectionSpecId}.{siblingItemId}"] = formatted;
                values.TryAdd(siblingItemId, formatted);
            }
        }

        return values;
    }

    private static string? FormatObservedValue(ObservationValue? value)
    {
        var raw = value switch
        {
            null or MissingValue => null,
            QuantityValue q => q.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
            BooleanValue b => b.Value ? "true" : "false",
            CodedValue c => c.Code,
            TextValue t => t.Value,
            DateTimeValue d => d.Value,
            _ => value.ToDisplayString(),
        };
        if (raw is null)
        {
            return null;
        }

        return raw.Length <= ValidationDetection.MaxTextLength
            ? raw
            : string.Concat(raw.AsSpan(0, ValidationDetection.MaxTextLength - 1), "…");
    }

    private async Task CloseResolvedAutoQueriesAsync(
        TenantId tenant,
        ValidationFindingView finding,
        List<FormQuery> formQueries,
        CommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        if (formQueries.Count == 0)
        {
            return;
        }

        var autoIds = new HashSet<FormQueryId>();
        for (var episode = 0; episode <= formQueries.Count; episode++)
        {
            autoIds.Add(DeriveAutoQueryId(tenant, finding.Id, episode));
        }

        var activeAutoQueries = formQueries
            .Where(q => autoIds.Contains(q.Id)
                && q.Origin == FormQueryOrigin.System
                && q.Status is FormQueryStatus.Open or FormQueryStatus.Answered)
            .ToList();

        foreach (var query in activeAutoQueries)
        {
            var resolutionRun = finding.ResolvedBy?.Value.ToString("D") ?? "resolved";
            var closeReason = TrimText(
                $"Automated resolution: edit check {finding.PackKey}/{finding.RuleId} passed after data update.",
                AssertionText.MaxLength);
            var closeResult = await sender.SendAsync(
                new CloseFormQuery(
                    tenant,
                    query.Id,
                    query.EnrollmentId,
                    $"auto-query:close:{query.Id.Value:D}:{resolutionRun}",
                    closeReason),
                metadata,
                cancellationToken).ConfigureAwait(false);

            if (closeResult.Error is { } error
                && error.Code != KernelErrors.AlreadyExists.Code
                && error.Code != FormQueryErrors.InvalidTransition.Code
                && error.Code != AssertionErrors.Locked.Code)
            {
                throw new InvalidOperationException(
                    $"Closing resolved automated query {query.Id.Value:D} failed: {error.Code} ({error.Message}).");
            }
        }
    }

    private static bool NeedsFormRecord(
        TenantId tenant,
        ValidationFindingView finding,
        CollectionInstanceId formId,
        Dictionary<CollectionInstanceId, List<FormQuery>> queriesByForm) =>
        finding.Status is FindingStatus.Open or FindingStatus.Investigating
        || (finding.Status is FindingStatus.Accepted or FindingStatus.Explained
            && (finding.Decision?.DecidedOnRun == finding.LastDetectedRun
                || (queriesByForm.TryGetValue(formId, out var existingForForm)
                    && existingForForm.Any(q => q.Id == DeriveAutoQueryId(tenant, finding.Id, 0)))));

    internal static FormQueryId DeriveAutoQueryId(TenantId tenant, ValidationFindingId findingId, int episode)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes($"cadence-auto-discrepancy-query:{tenant}:{findingId}:{episode}"), hash);
        var bytes = hash[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return FormQueryId.FromGuid(new Guid(bytes, bigEndian: true));
    }

    private static Guid DeriveUnaskedObservationGuid(TenantId tenant, CollectionInstanceId formId, string itemId)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes($"cadence-auto-discrepancy-unasked:{tenant}:{formId}:{itemId}"), hash);
        var bytes = hash[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }

    private static string BuildQueryText(ValidationFindingView finding)
    {
        var prefix = $"[{finding.PackKey}/{finding.RuleId}] ";
        return TrimText(prefix + finding.Message, AssertionText.MaxLength);
    }

    private static string TrimText(string text, int maxLength) =>
        text.Length <= maxLength ? text : text[..(maxLength - 3)] + "...";
}
