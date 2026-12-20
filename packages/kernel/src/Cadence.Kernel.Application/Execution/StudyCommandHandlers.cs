using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Evidence;
using Cadence.Kernel.Application.Governance;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Events;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.References;
using Cadence.Kernel.Trust;

using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Application.Execution;

/// <summary>
/// Handles <see cref="RegisterStudy"/>. Under the tenant's lock it checks that the code is unused in the tenant, so two
/// registrations with one code run one after another and the second is refused.
/// </summary>
internal sealed class RegisterStudyHandler : ICommandHandler<RegisterStudy, StudyId>
{
    public async Task<CommandResult<StudyId>> HandleAsync(RegisterStudy command, ICommandContext context, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.Code))
        {
            return StudyErrors.CodeRequired;
        }

        if (string.IsNullOrWhiteSpace(command.Title))
        {
            return StudyErrors.TitleRequired;
        }

        if (await context.Work.ExistsAsync<Study>(command.StudyId, cancellationToken).ConfigureAwait(false))
        {
            return KernelErrors.AlreadyExists;
        }

        if (!await context.Work.ExistsAsync<Organization>(command.SponsorId, cancellationToken).ConfigureAwait(false))
        {
            return StudyErrors.SponsorUnknown;
        }

        await context.Work.LockAsync<Tenant>(command.TenantId, cancellationToken).ConfigureAwait(false);
        string code = command.Code;
        if ((await context.Work.ReadAllAsync<Study>(s => s.StudyCode == code, cancellationToken).ConfigureAwait(false)).Count > 0)
        {
            return StudyErrors.StudyCodeTaken;
        }

        context.Work.Add(new Study(
            command.StudyId, command.TenantId, command.SponsorId, code, command.Title, command.Phase, context.Actor.Id, command.ReasonForChange));
        context.Work.Raise(new StudyRegistered(command.TenantId, command.StudyId, command.SponsorId, code, command.Title, command.Phase));
        return CommandResult<StudyId>.Success(command.StudyId);
    }
}

/// <summary>
/// Handles <see cref="RegisterStudyWithInitialProtocol"/>: enforces mandatory fail-closed conformance validation and
/// atomically persists the <see cref="Study"/> together with its initial <see cref="ProtocolVersion"/> (v1) in one
/// kernel command transaction (<c>CORE-FEAT-701</c>).
/// </summary>
internal sealed class RegisterStudyWithInitialProtocolHandler(IProtocolConformanceGate? conformanceGate = null)
    : ICommandHandler<RegisterStudyWithInitialProtocol, RegisteredStudyWithProtocol>
{
    public async Task<CommandResult<RegisteredStudyWithProtocol>> HandleAsync(
        RegisterStudyWithInitialProtocol command,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.Code))
        {
            return StudyErrors.CodeRequired;
        }

        if (string.IsNullOrWhiteSpace(command.Title))
        {
            return StudyErrors.TitleRequired;
        }

        if (string.IsNullOrWhiteSpace(command.InitialProtocolContent))
        {
            return ProtocolErrors.ContentRequired;
        }

        if (conformanceGate is not null
            && await conformanceGate.EnforceAsync(
                command.TenantId,
                command.StudyId,
                command.InitialProtocolContent,
                command.SuppliedVerdict,
                cancellationToken).ConfigureAwait(false) is { } conformanceError)
        {
            return conformanceError;
        }

        if (await context.Work.ExistsAsync<Study>(command.StudyId, cancellationToken).ConfigureAwait(false)
            || await context.Work.ExistsAsync<ProtocolVersion>(command.InitialVersionId, cancellationToken).ConfigureAwait(false))
        {
            return KernelErrors.AlreadyExists;
        }

        if (!await context.Work.ExistsAsync<Organization>(command.SponsorId, cancellationToken).ConfigureAwait(false))
        {
            return StudyErrors.SponsorUnknown;
        }

        await context.Work.LockAsync<Tenant>(command.TenantId, cancellationToken).ConfigureAwait(false);
        string code = command.Code;
        if ((await context.Work.ReadAllAsync<Study>(s => s.StudyCode == code, cancellationToken).ConfigureAwait(false)).Count > 0)
        {
            return StudyErrors.StudyCodeTaken;
        }

        var createdVersion = ProtocolVersion.CreateFirst(command.InitialVersionId, command.TenantId, command.StudyId, command.InitialProtocolContent);
        if (createdVersion.Value is not { } version)
        {
            return createdVersion.Error!;
        }

        context.Work.Add(new Study(
            command.StudyId, command.TenantId, command.SponsorId, code, command.Title, command.Phase, context.Actor.Id, command.ReasonForChange));
        context.Work.Add(version);
        context.Work.Raise(new StudyRegistered(command.TenantId, command.StudyId, command.SponsorId, code, command.Title, command.Phase));
        context.Work.Raise(new ProtocolVersionDrafted(version.TenantId, version.StudyId, version.Id, version.Number, null, null));

        return CommandResult<RegisteredStudyWithProtocol>.Success(
            new RegisteredStudyWithProtocol(command.StudyId, version.Id, version.Number, version.Status));
    }
}

/// <summary>
/// Handles <see cref="RegisterSite"/>. Under the institution's lock it checks that the code is unused by the
/// institution's other sites.
/// </summary>
internal sealed partial class RegisterSiteHandler : ICommandHandler<RegisterSite, SiteId>
{
    public async Task<CommandResult<SiteId>> HandleAsync(RegisterSite command, ICommandContext context, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.Code))
        {
            return StudyErrors.CodeRequired;
        }

        if (string.IsNullOrWhiteSpace(command.Name))
        {
            return StudyErrors.NameRequired;
        }

        if (command.Country is null || !CountryPattern().IsMatch(command.Country))
        {
            return StudyErrors.CountryInvalid;
        }

        if (Time.TemporalValidator.ValidateOptionalTimeZone(command.TimeZone) is { } tzError)
        {
            return StudyErrors.TimeZoneInvalid.WithMessage(tzError);
        }

        if (await context.Work.ExistsAsync<Site>(command.SiteId, cancellationToken).ConfigureAwait(false))
        {
            return KernelErrors.AlreadyExists;
        }

        if (!await context.Work.ExistsAsync<Organization>(command.InstitutionId, cancellationToken).ConfigureAwait(false))
        {
            return StudyErrors.InstitutionUnknown;
        }

        var institution = command.InstitutionId;
        await context.Work.LockAsync<Organization>(institution, cancellationToken).ConfigureAwait(false);
        string code = command.Code;
        if ((await context.Work.ReadAllAsync<Site>(s => s.InstitutionId == institution && s.SiteCode == code, cancellationToken).ConfigureAwait(false)).Count > 0)
        {
            return StudyErrors.SiteCodeTaken;
        }

        context.Work.Add(new Site(
            command.SiteId, command.TenantId, institution, code, command.Name, command.Country, context.Actor.Id, command.ReasonForChange, command.TimeZone));
        context.Work.Raise(new SiteRegistered(command.TenantId, command.SiteId, institution, code, command.Name, command.Country));
        return CommandResult<SiteId>.Success(command.SiteId);
    }

    [GeneratedRegex("^[A-Z]{2}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex CountryPattern();
}

/// <summary>
/// Handles <see cref="LinkSiteToStudy"/>. Under the study's lock it checks that the site is not already linked, so the
/// study has at most one study site per site.
/// </summary>
internal sealed class LinkSiteToStudyHandler : ICommandHandler<LinkSiteToStudy, StudySiteId>
{
    /// <summary>The status a new study site starts in, before activation (K-TIME-4).</summary>
    public const string InitialStatus = "Selected";

    public async Task<CommandResult<StudySiteId>> HandleAsync(LinkSiteToStudy command, ICommandContext context, CancellationToken cancellationToken)
    {
        if (Time.TemporalValidator.ValidateOptionalTimeZone(command.TimeZone) is { } tzError)
        {
            return StudyErrors.TimeZoneInvalid.WithMessage(tzError);
        }

        if (await context.Work.ExistsAsync<StudySite>(command.StudySiteId, cancellationToken).ConfigureAwait(false))
        {
            return KernelErrors.AlreadyExists;
        }

        if (!await context.Work.ExistsAsync<Study>(command.StudyId, cancellationToken).ConfigureAwait(false))
        {
            return StudyErrors.StudyUnknown;
        }

        if (!await context.Work.ExistsAsync<Site>(command.SiteId, cancellationToken).ConfigureAwait(false))
        {
            return StudyErrors.SiteUnknown;
        }

        var study = command.StudyId;
        var site = command.SiteId;
        await context.Work.LockAsync<Study>(study, cancellationToken).ConfigureAwait(false);
        if (await LocksInForce.AnyAsync(
                context.Work,
                [NodeRef.For(study)],
                LocksInForce.DenyingWrites,
                cancellationToken).ConfigureAwait(false))
        {
            return ObservationErrors.Locked;
        }

        if ((await context.Work.ReadAllAsync<StudySite>(s => s.StudyId == study && s.SiteId == site, cancellationToken).ConfigureAwait(false)).Count > 0)
        {
            return StudyErrors.AlreadyLinked;
        }

        context.Work.Add(new StudySite(command.StudySiteId, command.TenantId, study, site, InitialStatus, context.Actor.Id, command.ReasonForChange, command.TimeZone));
        context.Work.Raise(new SiteLinkedToStudy(command.TenantId, command.StudySiteId, study, site));
        return CommandResult<StudySiteId>.Success(command.StudySiteId);
    }
}

/// <summary>
/// Handles <see cref="WithdrawStudy"/>: verifies the <c>Withdrawn</c> 21 CFR Part 11 attestation over the study's
/// current signable state, retires the study with legal-hold retention metadata via <c>IClock</c>, and raises
/// <see cref="StudyWithdrawn"/> (<c>CORE-FEAT-706</c>).
/// </summary>
internal sealed class WithdrawStudyHandler(IAttestationVerifier verifier) : ICommandHandler<WithdrawStudy, StudyWithdrawalState>
{
    public async Task<CommandResult<StudyWithdrawalState>> HandleAsync(
        WithdrawStudy command,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        if (await context.Work.FindAsync<Study>(command.StudyId, cancellationToken).ConfigureAwait(false) is not { } study)
        {
            return StudyErrors.StudyUnknown;
        }

        await context.Work.LockAsync<Study>(command.StudyId, cancellationToken).ConfigureAwait(false);
        if (!study.IsActive || study.Status == StudyStatus.Withdrawn)
        {
            return StudyErrors.AlreadyWithdrawn;
        }

        var verification = await verifier.VerifyAsync(
            new AttestationRequirement(
                context.TenantId,
                command.AttestationId,
                AttestationMeaning.Withdrawn,
                study.SignableTarget,
                context.Actor),
            cancellationToken).ConfigureAwait(false);
        if (!verification.Satisfied)
        {
            return StudyErrors.AttestationRejected.WithMessage(verification.Reason ?? StudyErrors.AttestationRejected.Message);
        }

        var withdrawnAt = context.RecordedAt;
        if (study.Withdraw(
                command.AttestationId,
                withdrawnAt,
                command.ReasonForChange,
                command.LegalHoldActive,
                command.RetentionPolicy,
                command.RetentionUntil) is { } error)
        {
            return error;
        }

        if (study.LegalHoldActive)
        {
            context.Work.TryStageLegalHoldWrite(new StageLegalHoldEvent(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                study.TenantId,
                LegalHoldScope.Study,
                $"study:{study.Id.Value:D}",
                LegalHoldStatus.Active,
                $"Study withdrawal legal hold: {study.WithdrawalReason}",
                context.Actor.Id,
                withdrawnAt));
        }

        context.Work.Raise(new StudyWithdrawn(
            study.TenantId,
            study.Id,
            command.AttestationId,
            study.WithdrawnAt!.Value,
            study.WithdrawalReason!,
            study.LegalHoldActive,
            study.RetentionPolicy!,
            study.RetentionUntil));

        return CommandResult<StudyWithdrawalState>.Success(new StudyWithdrawalState(
            study.Id,
            study.Status,
            study.IsActive,
            study.WithdrawnAt.Value,
            study.WithdrawalReason!,
            study.WithdrawalAttestationId!.Value,
            study.LegalHoldActive,
            study.RetentionPolicy!,
            study.RetentionUntil));
    }
}

/// <summary>
/// Handles <see cref="SetSiteTimeZone"/>. The zone must be a known IANA identifier, or null/blank to clear it. The change
/// is refused while a write-denying lock covers any study, or study site, the site takes part in, because the zone
/// decides how that study's local dates and visit windows read (CORE-NFR-713). It is also refused, failing closed, once
/// any study site that takes its zone from the site (has no override of its own) has a recorded visit, since the change
/// would move the site-local dates of visits already recorded. An unchanged zone raises no event.
/// </summary>
internal sealed class SetSiteTimeZoneHandler : ICommandHandler<SetSiteTimeZone, SiteTimeZoneState>
{
    public async Task<CommandResult<SiteTimeZoneState>> HandleAsync(SetSiteTimeZone command, ICommandContext context, CancellationToken cancellationToken)
    {
        var zone = TimeZoneChange.Normalize(command.TimeZone);
        if (Time.TemporalValidator.ValidateOptionalTimeZone(zone) is { } tzError)
        {
            return StudyErrors.TimeZoneInvalid.WithMessage(tzError);
        }

        if (await context.Work.FindAsync<Site>(command.SiteId, cancellationToken).ConfigureAwait(false) is not { } site)
        {
            return StudyErrors.SiteUnknown;
        }

        var siteId = site.Id;
        var studySites = await context.Work.ReadAllAsync<StudySite>(s => s.SiteId == siteId, cancellationToken).ConfigureAwait(false);
        if (studySites.Count > 0)
        {
            List<NodeRef> scopes =
            [
                .. studySites.Select(s => s.StudyId).Distinct().OrderBy(s => s.Value).Select(s => NodeRef.For(s)),
                .. studySites.OrderBy(s => s.Id.Value).Select(s => NodeRef.For(s.Id)),
            ];
            if (await LocksInForce.AnyAsync(context.Work, scopes, LocksInForce.DenyingWrites, cancellationToken).ConfigureAwait(false))
            {
                return ObservationErrors.Locked;
            }
        }

        var previous = site.TimeZone;
        if (string.Equals(previous, zone, StringComparison.Ordinal))
        {
            return CommandResult<SiteTimeZoneState>.Success(new SiteTimeZoneState(site.Id, previous, false));
        }

        // A study site with its own override keeps its calendar whatever the site's zone is; every other one moves.
        var following = studySites.Where(s => s.TimeZone is null).Select(s => s.Id).ToList();
        if (await RecordedVisits.AnyAtAsync(context.Work, following, cancellationToken).ConfigureAwait(false))
        {
            return StudyErrors.TimeZoneFixedByRecordedVisits;
        }

        site.SetTimeZone(zone, command.ReasonForChange);
        context.Work.Raise(new SiteTimeZoneChanged(site.TenantId, site.Id, previous, site.TimeZone));
        return CommandResult<SiteTimeZoneState>.Success(new SiteTimeZoneState(site.Id, site.TimeZone, true));
    }
}

/// <summary>
/// Handles <see cref="SetStudySiteTimeZone"/>: sets or clears the study site's own zone, which overrides its site's zone
/// for that study. Refused while a write-denying lock covers the study or study site, and, failing closed, when the
/// study site's effective zone would change after a visit has been recorded there (CORE-NFR-713). An unchanged zone
/// raises no event.
/// </summary>
internal sealed class SetStudySiteTimeZoneHandler : ICommandHandler<SetStudySiteTimeZone, StudySiteTimeZoneState>
{
    public async Task<CommandResult<StudySiteTimeZoneState>> HandleAsync(
        SetStudySiteTimeZone command, ICommandContext context, CancellationToken cancellationToken)
    {
        var zone = TimeZoneChange.Normalize(command.TimeZone);
        if (Time.TemporalValidator.ValidateOptionalTimeZone(zone) is { } tzError)
        {
            return StudyErrors.TimeZoneInvalid.WithMessage(tzError);
        }

        if (await context.Work.FindAsync<StudySite>(command.StudySiteId, cancellationToken).ConfigureAwait(false) is not { } studySite)
        {
            return EffectivityErrors.StudySiteUnknown;
        }

        if (await LocksInForce.AnyAsync(
                context.Work,
                LockScopes.Covering(studySite.StudyId, studySite.Id),
                LocksInForce.DenyingWrites,
                cancellationToken).ConfigureAwait(false))
        {
            return ObservationErrors.Locked;
        }

        var site = await context.Work.ReadAsync<Site>(studySite.SiteId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Study site {studySite.Id} names site {studySite.SiteId}, which does not exist.");
        var previous = studySite.TimeZone;
        if (string.Equals(previous, zone, StringComparison.Ordinal))
        {
            return CommandResult<StudySiteTimeZoneState>.Success(
                new StudySiteTimeZoneState(studySite.Id, previous, previous ?? site.TimeZone, false));
        }

        if (!string.Equals(previous ?? site.TimeZone, zone ?? site.TimeZone, StringComparison.Ordinal)
            && await RecordedVisits.AnyAtAsync(context.Work, [studySite.Id], cancellationToken).ConfigureAwait(false))
        {
            return StudyErrors.TimeZoneFixedByRecordedVisits;
        }

        studySite.SetTimeZone(zone, command.ReasonForChange);
        var effective = studySite.TimeZone ?? site.TimeZone;
        context.Work.Raise(new StudySiteTimeZoneChanged(
            studySite.TenantId, studySite.Id, studySite.StudyId, previous, studySite.TimeZone, effective));
        return CommandResult<StudySiteTimeZoneState>.Success(
            new StudySiteTimeZoneState(studySite.Id, studySite.TimeZone, effective, true));
    }
}

/// <summary>
/// Whether a visit has been recorded at any of a set of study sites: an eCRF form opened there, or an observation recorded
/// for one of its enrollments (directly or through a form). Once one exists, the study site's calendar is fixed.
/// </summary>
internal static class RecordedVisits
{
    public static async Task<bool> AnyAtAsync(
        IKernelUnitOfWork work, IReadOnlyCollection<StudySiteId> studySites, CancellationToken cancellationToken)
    {
        if (studySites.Count == 0)
        {
            return false;
        }

        var ids = studySites.ToList();
        var forms = await work.ReadAllAsync<CollectionInstance>(c => ids.Contains(c.StudySiteId), cancellationToken).ConfigureAwait(false);
        if (forms.Count > 0)
        {
            return true;
        }

        var enrollments = await work.ReadAllAsync<Enrollment>(e => ids.Contains(e.StudySiteId), cancellationToken).ConfigureAwait(false);
        if (enrollments.Count == 0)
        {
            return false;
        }

        var enrollmentIds = enrollments.Select(e => e.Id).ToList();
        var observations = await work.ReadAllHeadAsync<Observation>(o => enrollmentIds.Contains(o.EnrollmentId), cancellationToken)
            .ConfigureAwait(false);
        return observations.Count > 0;
    }
}

internal static class TimeZoneChange
{
    /// <summary>Trims an IANA identifier; null or blank means "no zone".</summary>
    public static string? Normalize(string? timeZone) => string.IsNullOrWhiteSpace(timeZone) ? null : timeZone.Trim();
}

internal static class StudyCommandRegistration
{
    public static IServiceCollection AddKernelStudyHandlers(this IServiceCollection services)
    {
        services.AddTransient<ICommandHandler<RegisterStudy, StudyId>, RegisterStudyHandler>();
        services.AddTransient<ICommandHandler<RegisterStudyWithInitialProtocol, RegisteredStudyWithProtocol>, RegisterStudyWithInitialProtocolHandler>();
        services.AddTransient<ICommandHandler<RegisterSite, SiteId>, RegisterSiteHandler>();
        services.AddTransient<ICommandHandler<LinkSiteToStudy, StudySiteId>, LinkSiteToStudyHandler>();
        services.AddTransient<ICommandHandler<WithdrawStudy, StudyWithdrawalState>, WithdrawStudyHandler>();
        services.AddTransient<ICommandHandler<SetSiteTimeZone, SiteTimeZoneState>, SetSiteTimeZoneHandler>();
        services.AddTransient<ICommandHandler<SetStudySiteTimeZone, StudySiteTimeZoneState>, SetStudySiteTimeZoneHandler>();
        return services;
    }
}
