using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;

namespace Cadence.Kernel.Application.Evidence;

/// <summary>
/// The IANA zone a study site keeps clinical time in (CORE-NFR-713): its own zone when it has one, else its site's.
/// Capture paths that have no zone of their own (eCRF forms, the participant portal) record their times in it, so the
/// zone and DST checks of <see cref="ClinicalInstant"/> run for them and their local dates read as the site's.
/// </summary>
internal static class SiteLocalZone
{
    /// <summary>The study site's effective zone, or null when neither it nor its site has one.</summary>
    public static async Task<string?> OfStudySiteAsync(IKernelUnitOfWork work, StudySiteId studySiteId, CancellationToken cancellationToken)
    {
        if (await work.ReadAsync<StudySite>(studySiteId, cancellationToken).ConfigureAwait(false) is not { } studySite)
        {
            return null;
        }

        if (studySite.TimeZone is { } own)
        {
            return own;
        }

        return (await work.ReadAsync<Site>(studySite.SiteId, cancellationToken).ConfigureAwait(false))?.TimeZone;
    }

    /// <summary>
    /// Decides how a captured <paramref name="instant"/> is recorded. An <paramref name="explicitZone"/> is kept as sent and
    /// checked later by <see cref="ClinicalInstant.TryCreate"/>. Otherwise, under a <paramref name="siteZone"/>, an instant
    /// already at the zone's offset keeps it; a UTC instant (what browsers send) is re-expressed at the zone's offset for
    /// that same instant, which changes no stored UTC value; and any other offset is refused, because it says the time was
    /// read somewhere other than the site and only the caller can say where.
    /// </summary>
    /// <returns>Null on success, else why the time was refused.</returns>
    public static string? Express(
        DateTimeOffset instant, string? explicitZone, string? siteZone, out DateTimeOffset expressed, out string? zone)
    {
        expressed = instant;
        zone = string.IsNullOrWhiteSpace(explicitZone) ? null : explicitZone.Trim();
        if (zone is not null || siteZone is null)
        {
            return null;
        }

        if (!TemporalValidator.TryResolveTimeZone(siteZone, out var timeZone, out var error) || timeZone is null)
        {
            return error;
        }

        var siteOffset = timeZone.GetUtcOffset(instant.UtcDateTime);
        if (instant.Offset == siteOffset)
        {
            zone = siteZone;
            return null;
        }

        if (instant.Offset == TimeSpan.Zero)
        {
            expressed = instant.ToOffset(siteOffset);
            zone = siteZone;
            return null;
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"The time {instant:O} has UTC offset {instant:zzz}, but the site's time zone {siteZone} is at {Format(siteOffset)} then. Send the time in UTC, at the site's offset, or with its own time zone.");
    }

    private static string Format(TimeSpan offset) =>
        (offset < TimeSpan.Zero ? "-" : "+") + offset.Duration().ToString(@"hh\:mm", CultureInfo.InvariantCulture);
}
