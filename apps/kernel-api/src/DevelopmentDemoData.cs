using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.WorkQueues;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Simulation;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Kernel.Validation;
using Cadence.Rules.Expressions;
using Cadence.Rules.Packs;

using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Host;

/// <summary>
/// The local stack's demo study in the development tenant (ADR-2543, ADR-2548, #5452): a sponsor, the study
/// <see cref="StudyCode"/> with an approved and effective protocol version, two activated study sites with screened
/// participants matching what the Execution service seeds, and grants
/// that let the local realm's users read it, the coordinator only at their own site. The canonical study, sponsor,
/// sites, participants, roles, and realm user grants are loaded from <c>packages/demo-fixtures/demo-seed.json</c>
/// (embedded in <c>Cadence.Kernel.Host</c>) via <see cref="System.Text.Json"/> source generation. Everything is written
/// through the command pipeline as the development bootstrap's service account, which first grants itself a role for the
/// writes. Ids are derived from the tenant and each record's name, and every value is fixed, so each command has the
/// same payload on every start: a later start replays the stored results instead of writing again, and a start
/// interrupted halfway finishes the rest.
/// </summary>
internal static partial class DevelopmentDemoData
{
    private const string EmbeddedSeedResourceName = "Cadence.Kernel.Host.demo-seed.json";
    private const string Reason = "Seed the local development stack's demo study (ADR-2543)";

    internal static readonly DevelopmentDemoSeed Seed = LoadCanonicalSeed();

    private static readonly DateTimeOffset SeedEpoch = DateTimeOffset.ParseExact(
        Seed.Epoch,
        "yyyy-MM-dd'T'HH:mm:ss'Z'",
        CultureInfo.InvariantCulture,
        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    private static readonly string DesignerLeadSubject = Seed.Users
        .Single(u => string.Equals(u.Username, "designer.lead", StringComparison.Ordinal))
        .Subject;

    /// <summary>The demo study's code: the study the Execution service seeds (<c>ExecutionDbSeeder</c>).</summary>
    public static string StudyCode => Seed.Study.Code;

    /// <summary>The canonical demo roles loaded from <c>packages/demo-fixtures/demo-seed.json</c>.</summary>
    internal static IReadOnlyList<DevelopmentDemoRoleSeed> Roles => Seed.Roles;

    /// <summary>When the demo world's records take effect in valid time; fixed so every start sends the same payload.</summary>
    internal static DateTimeOffset Epoch => SeedEpoch;

    private static Actor DesignerLeadActor() => Actor.Person(DesignerLeadSubject);

    /// <summary>
    /// The Execution module's kernel event consumers (ADR-2622, #5461), each a service account with the role it needs
    /// across the tenant: opening its side of every form the kernel opens, registering pseudonymous participant ids on
    /// site screening, and stating each query step as a kernel assertion. Production grants for module service accounts are #5566.
    /// </summary>
    internal static readonly (string Consumer, string Role, string Name, string[] Capabilities)[] ModuleServiceAccounts =
    [
        ("execution-forms", "DEMO_EXECUTION_FORMS", "Execution forms consumer", ["execution.form.open", "participant.register"]),
        ("execution-queries", "DEMO_EXECUTION_QUERIES", "Execution queries consumer", ["observation.query", "observation.query.answer", "assertion.retract"]),
        ("execution-edit-checks", "DEMO_EXECUTION_EDIT_CHECKS", "Execution edit checks consumer", ["validation_run.record", "collection.record_unasked", "execution.query.raise", "execution.query.manage"]),
        ("execution-query-sla", "DEMO_EXECUTION_QUERY_SLA", "Execution query SLA scheduler", ["execution.query.manage"]),
        ("execution-sdv-alerts", "DEMO_EXECUTION_SDV_ALERTS", "Execution SDV alerts consumer", ["execution.query.manage"]),
    ];

    /// <summary>The capabilities the bootstrap grants itself, tenant-wide, to write the demo study.</summary>
    internal static readonly string[] SeederCapabilities =
    [
        "organization.register",
        "study.register",
        "site.register",
        "study_site.link",
        "study_site.activate",
        "participant.register",
        "participant.screen",
        "concept.define",
        "protocol.draft",
        "protocol.submit_for_review",
        "artifact.register",
        "effectivity.declare",
        "effectivity.change_status",
        "standard.register",
        "library_item.draft",
        "study.declare_standards",
        "work_queue.define",
        "person.register",
        "tenant.enroll_member",
        "qualification.record",
        "qualification_requirement.define",
        "subscription.provision",
    ];

    internal const string CaptureQualificationCode = "protocol_training";

    internal static readonly string[] CaptureGatedCapabilities =
    [
        "participant.screen",
        "observation.record",
        "observation.correct",
        "collection.open",
        "collection.record",
        "collection.sign",
    ];

    /// <summary>Default capability-keyed work queues seeded idempotently for every tenant.</summary>
    internal static readonly (string Code, string Title, string Capability, VerbClass VerbClass, string Source)[] DefaultWorkQueues =
    [
        ("pending_queries", "Pending queries to answer", "execution.query.answer", VerbClass.Execute, KernelWorkItemSources.QueriesOpen),
        ("answered_queries", "Answered queries to review", "execution.query.manage", VerbClass.Execute, KernelWorkItemSources.QueriesAnswered),
        ("validation_findings", "Validation findings to review", "validation_finding.investigate", VerbClass.Execute, KernelWorkItemSources.ValidationFindingsOpen),
        ("form_signatures", "Forms awaiting signature", "collection.sign", VerbClass.Execute, KernelWorkItemSources.FormsAwaitingSignature),
        ("source_verifications", "Source data verifications due", "observation.verify", VerbClass.Execute, KernelWorkItemSources.ObservationsAwaitingVerification),
        ("medical_reviews", "Medical reviews due", "observation.review", VerbClass.Execute, KernelWorkItemSources.ObservationsAwaitingReview),
        ("protocol_reviews", "Protocol versions in review", "protocol.approve", VerbClass.Approve, KernelWorkItemSources.ProtocolVersionsInReview),
        ("ai_proposals", "Proposals awaiting approval", "proposal.approve", VerbClass.Approve, KernelWorkItemSources.ProposalsPending),
    ];

    /// <summary>Writes the demo study into <paramref name="tenant"/>, or replays what an earlier start wrote.</summary>
    public static async Task SeedAsync(TenantId tenant, IServiceScopeFactory scopes, CancellationToken cancellationToken)
    {
        var ids = new DemoIds(tenant);
        var seeder = new Sender(tenant, scopes);

        var seederRole = await seeder.SendAsync(
            new DefineRole(tenant, ids.Role("DEMO_SEEDER"), "DEMO_SEEDER", "Development demo seeder", SeederCapabilities, Key("role:DEMO_SEEDER"), Reason),
            cancellationToken).ConfigureAwait(false);
        await seeder.SendAsync(
            new IssueGrant(tenant, ids.Grant("seeder"), DevelopmentTenantBootstrap.Operator, null, seederRole.RoleId, AuthorityScope.Tenant(), Epoch, null, false, Key("grant:seeder"), Reason),
            cancellationToken).ConfigureAwait(false);

        await EnsureLocalSubscriptionAsync(tenant, scopes, cancellationToken).ConfigureAwait(false);

        var sponsor = await seeder.SendAsync(
            new RegisterOrganization(tenant, ids.Organization("sponsor"), Seed.Sponsor.Code, Seed.Sponsor.Name, OrganizationKind.Sponsor, Key("organization:sponsor"), Reason),
            cancellationToken).ConfigureAwait(false);
        var study = await seeder.SendAsync(
            new RegisterStudy(tenant, ids.Study(StudyCode), sponsor, StudyCode, Seed.Study.Title, Seed.Study.Phase, Key($"study:{StudyCode}"), Reason),
            cancellationToken).ConfigureAwait(false);

        var studySites = new Dictionary<string, StudySiteId>(StringComparer.Ordinal);
        foreach (var siteSeed in Seed.Sites)
        {
            var institution = await seeder.SendAsync(
                new RegisterOrganization(tenant, ids.Organization(siteSeed.Code), siteSeed.InstitutionCode, siteSeed.Name, OrganizationKind.SiteInstitution, Key($"organization:{siteSeed.Code}"), Reason),
                cancellationToken).ConfigureAwait(false);
            var site = await seeder.SendAsync(
                new RegisterSite(tenant, ids.Site(siteSeed.Code), institution, siteSeed.Code, siteSeed.Name, siteSeed.Country, Key($"site:{siteSeed.Code}"), Reason), cancellationToken).ConfigureAwait(false);
            studySites[siteSeed.Code] = await seeder.SendAsync(
                new LinkSiteToStudy(tenant, ids.StudySite(siteSeed.Code), study, site, Key($"study-site:{siteSeed.Code}"), Reason), cancellationToken).ConfigureAwait(false);
        }

        var roles = new Dictionary<string, (RoleId RoleId, bool CoversSimulationRun)>(StringComparer.Ordinal);
        var roleSeedsByCode = Seed.Roles.ToDictionary(r => r.Code, StringComparer.Ordinal);
        foreach (var roleSeed in Seed.Roles)
        {
            roles[roleSeed.Code] = await seeder.EnsureRoleAsync(
                new DefineRole(tenant, ids.Role(roleSeed.Code), roleSeed.Code, roleSeed.Name, roleSeed.Capabilities, Key($"role:{roleSeed.Code}"), Reason),
                cancellationToken).ConfigureAwait(false);
        }

        foreach (var (consumer, code, name, capabilities) in ModuleServiceAccounts)
        {
            var role = await seeder.SendAsync(
                new DefineRole(tenant, ids.Role(code), code, name, capabilities, Key($"role:{code}"), Reason), cancellationToken).ConfigureAwait(false);
            await seeder.SendAsync(
                new IssueGrant(tenant, ids.Grant($"svc:{consumer}"), Actor.ServiceAccount(consumer), null, role.RoleId, AuthorityScope.Tenant(), Epoch, null, false, Key($"grant:svc:{consumer}"), Reason),
                cancellationToken).ConfigureAwait(false);
        }

        foreach (var userSeed in Seed.Users)
        {
            var personId = ids.Person(userSeed.Subject);
            await seeder.SendAsync(
                new RegisterPerson(tenant, personId, Key($"person:{userSeed.Username}"), Reason),
                cancellationToken).ConfigureAwait(false);
            await seeder.SendAsync(
                new RegisterTenantMembership(tenant, ids.TenantMembership(userSeed.Username), personId, Key($"membership:{userSeed.Username}"), Reason),
                cancellationToken).ConfigureAwait(false);

            AuthorityScope scope;
            if (userSeed.Site is not null)
            {
                scope = AuthorityScope.StudySite(studySites[userSeed.Site]);
            }
            else if (string.Equals(userSeed.Role, "DEMO_DESIGNER", StringComparison.Ordinal))
            {
                scope = AuthorityScope.Tenant();
            }
            else
            {
                scope = AuthorityScope.Study(study);
            }

            var assignedRole = roles[userSeed.Role];
            bool withGrantOption = string.Equals(userSeed.Role, "DEMO_INVESTIGATOR", StringComparison.Ordinal)
                || string.Equals(userSeed.Role, "DEMO_DATA_MANAGER", StringComparison.Ordinal)
                || string.Equals(userSeed.Role, "DEMO_DESIGNER", StringComparison.Ordinal);
            await seeder.EnsureGrantAsync(
                new IssueGrant(tenant, ids.Grant(userSeed.Username), Actor.Person(userSeed.Subject), null, assignedRole.RoleId, scope, Epoch, null, withGrantOption, Key($"grant:{userSeed.Username}"), Reason),
                cancellationToken).ConfigureAwait(false);

            if (!assignedRole.CoversSimulationRun
                && roleSeedsByCode[userSeed.Role].Capabilities.Contains(SimulationCapabilities.Run.Token, StringComparer.Ordinal))
            {
                await seeder.EnsureGrantAsync(
                    new IssueGrant(
                        tenant,
                        ids.Grant($"{userSeed.Username}:simulation.run"),
                        Actor.Person(userSeed.Subject),
                        SimulationCapabilities.Run.Token,
                        null,
                        scope,
                        Epoch,
                        null,
                        false,
                        Key($"grant:{userSeed.Username}:simulation.run"),
                        Reason),
                    cancellationToken).ConfigureAwait(false);
            }
        }

        await SeedDefaultWorkQueuesAsync(tenant, ids, seeder, scopes, cancellationToken).ConfigureAwait(false);
        await SeedEffectiveProtocolAsync(tenant, study, studySites.Values, ids, seeder, scopes, cancellationToken).ConfigureAwait(false);
        await SeedPinnedEditCheckRulePackAsync(tenant, study, ids, seeder, scopes, cancellationToken).ConfigureAwait(false);

        for (int i = 0; i < Seed.Participants.Length; i++)
        {
            var participantSeed = Seed.Participants[i];
            var participant = await seeder.SendAsync(
                new RegisterParticipant(tenant, ids.Participant(participantSeed.SubjectCode), Key($"participant:{participantSeed.SubjectCode}"), Reason), cancellationToken).ConfigureAwait(false);
            SubjectCode.TryFrom(participantSeed.SubjectCode, out var code);
            await seeder.SendAsync(
                new ScreenParticipant(tenant, ids.Enrollment(participantSeed.SubjectCode), participant, studySites[participantSeed.SiteCode], code, Epoch.AddDays(7 + i), Key($"enrollment:{participantSeed.SubjectCode}"), Reason),
                cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task SeedDefaultWorkQueuesAsync(
        TenantId tenant,
        DemoIds ids,
        Sender seeder,
        IServiceScopeFactory scopes,
        CancellationToken cancellationToken)
    {
        HashSet<string> existingCodes = [];
        await using (var scope = scopes.CreateAsyncScope())
        {
            if (scope.ServiceProvider.GetService<IWorkQueueDefinitions>() is { } definitions)
            {
                var current = await definitions.CurrentAsync(tenant, cancellationToken).ConfigureAwait(false);
                existingCodes = current.Select(d => d.Code).ToHashSet(StringComparer.Ordinal);
            }
        }

        foreach (var (code, title, capability, verbClass, source) in DefaultWorkQueues)
        {
            if (existingCodes.Contains(code))
            {
                continue;
            }

            await seeder.SendAsync(
                new DefineWorkQueue(
                    tenant,
                    ids.WorkQueueDefinition(code),
                    code,
                    title,
                    capability,
                    verbClass,
                    source,
                    Key($"work-queue:{code}"),
                    Reason),
                cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task EnsureLocalSubscriptionAsync(
        TenantId tenant,
        IServiceScopeFactory scopes,
        CancellationToken cancellationToken)
    {
        SubscriptionId subscriptionId = DeriveLocalSubscriptionId(tenant);
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<ServiceActorScope>().Actor = DevelopmentTenantBootstrap.Operator;
        var result = await services.GetRequiredService<IKernelCommandSender>()
            .SendAsync(
                new ProvisionSubscription(
                    tenant,
                    subscriptionId,
                    CommercialTier.Complete,
                    SubscriptionStatus.Active,
                    null,
                    Key("subscription:local"),
                    Reason),
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        if (!result.IsSuccess
            && result.Error?.Code != CommercialErrors.SubscriptionAlreadyProvisioned.Code
            && result.Error?.Code != KernelErrors.IdempotencyConflict.Code)
        {
            throw new InvalidOperationException(
                $"Could not provision local demo subscription in tenant {tenant}: {result.Error?.Code} ({result.Error?.Message}).");
        }
    }

    private static SubscriptionId DeriveLocalSubscriptionId(TenantId tenant)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes($"cadence-development-demo:{tenant}:subscription:local"), hash);
        var bytes = hash[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return SubscriptionId.FromGuid(new Guid(bytes, bigEndian: true));
    }

    private static DevelopmentDemoSeed LoadCanonicalSeed()
    {
        using Stream stream = typeof(DevelopmentDemoData).Assembly.GetManifestResourceStream(EmbeddedSeedResourceName)
            ?? throw new InvalidOperationException($"Embedded canonical demo seed resource '{EmbeddedSeedResourceName}' was not found.");
        return JsonSerializer.Deserialize(stream, DevelopmentDemoSeedJsonContext.Default.DevelopmentDemoSeed)
            ?? throw new InvalidOperationException($"Embedded canonical demo seed resource '{EmbeddedSeedResourceName}' deserialized to null.");
    }
}
