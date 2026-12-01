using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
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

internal static partial class DevelopmentDemoData
{
    /// <summary>Sends each command in its own scope as the bootstrap's service account; a refusal stops the host.</summary>
    private sealed class Sender(TenantId tenant, IServiceScopeFactory scopes)
    {
        public async Task<(RoleId RoleId, bool CoversSimulationRun, bool CoversSubscriptionSwitchTier)> EnsureRoleAsync(DefineRole command, CancellationToken cancellationToken)
        {
            var result = await TrySendAsOperatorAsync(command, cancellationToken).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                return (
                    result.Value!.RoleId,
                    result.Value.Capabilities.Contains(SimulationCapabilities.Run.Token, StringComparer.Ordinal),
                    result.Value.Capabilities.Contains("subscription.switch_tier", StringComparer.Ordinal));
            }

            if (result.Error?.Code == KernelErrors.AlreadyExists.Code
                || result.Error?.Code == AuthorityErrors.RoleCodeTaken.Code
                || result.Error?.Code == KernelErrors.IdempotencyConflict.Code)
            {
                return (command.RoleId, false, false);
            }

            throw new InvalidOperationException(
                $"Could not seed the demo study in tenant {tenant}: {command.GetType().Name} was refused with {result.Error?.Code} ({result.Error?.Message}).");
        }

        public async Task EnsureSubscriptionAsync(ProvisionSubscription command, CancellationToken cancellationToken)
        {
            var result = await TrySendAsOperatorAsync(command, cancellationToken).ConfigureAwait(false);
            if (result.IsSuccess
                || result.Error?.Code == KernelErrors.AlreadyExists.Code
                || result.Error?.Code == CommercialErrors.SubscriptionAlreadyProvisioned.Code
                || result.Error?.Code == KernelErrors.IdempotencyConflict.Code)
            {
                return;
            }

            throw new InvalidOperationException(
                $"Could not seed the demo study in tenant {tenant}: {command.GetType().Name} was refused with {result.Error?.Code} ({result.Error?.Message}).");
        }

        public async Task EnsureGrantAsync(IssueGrant command, CancellationToken cancellationToken)
        {
            var result = await TrySendAsOperatorAsync(command, cancellationToken).ConfigureAwait(false);
            if (result.IsSuccess
                || result.Error?.Code == KernelErrors.AlreadyExists.Code
                || result.Error?.Code == KernelErrors.IdempotencyConflict.Code)
            {
                return;
            }

            throw new InvalidOperationException(
                $"Could not seed the demo study in tenant {tenant}: {command.GetType().Name} was refused with {result.Error?.Code} ({result.Error?.Message}).");
        }

        public Task<TResult> SendAsync<TResult>(ICommand<TResult> command, CancellationToken cancellationToken) =>
            SendAsAsync(DevelopmentTenantBootstrap.Operator, command, cancellationToken);

        public async Task<TResult> SendAsAsync<TResult>(Actor actor, ICommand<TResult> command, CancellationToken cancellationToken)
        {
            var result = await TrySendAsAsync(actor, command, cancellationToken).ConfigureAwait(false);
            return result.IsSuccess
                ? result.Value!
                : throw new InvalidOperationException(
                    $"Could not seed the demo study in tenant {tenant}: {command.GetType().Name} was refused with {result.Error?.Code} ({result.Error?.Message}).");
        }

        private Task<CommandResult<TResult>> TrySendAsOperatorAsync<TResult>(ICommand<TResult> command, CancellationToken cancellationToken) =>
            TrySendAsAsync(DevelopmentTenantBootstrap.Operator, command, cancellationToken);

        private async Task<CommandResult<TResult>> TrySendAsAsync<TResult>(Actor actor, ICommand<TResult> command, CancellationToken cancellationToken)
        {
            await using var scope = scopes.CreateAsyncScope();
            var services = scope.ServiceProvider;
            services.GetRequiredService<ServiceActorScope>().Actor = actor;
            return await services.GetRequiredService<IKernelCommandSender>().SendAsync(command, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Ids derived from the tenant and a record's name (an RFC 9562 version 8 UUID over SHA-256), so a later start names
    /// the same records.
    /// </summary>
    private sealed class DemoIds(TenantId tenant)
    {
        public OrganizationId Organization(string name) => OrganizationId.FromGuid(Derive("organization", name));

        public StudyId Study(string name) => StudyId.FromGuid(Derive("study", name));

        public SiteId Site(string name) => SiteId.FromGuid(Derive("site", name));

        public StudySiteId StudySite(string name) => StudySiteId.FromGuid(Derive("study-site", name));

        public ParticipantId Participant(string name) => ParticipantId.FromGuid(Derive("participant", name));

        public EnrollmentId Enrollment(string name) => EnrollmentId.FromGuid(Derive("enrollment", name));

        public RoleId Role(string name) => RoleId.FromGuid(Derive("role", name));

        public GrantId Grant(string name) => GrantId.FromGuid(Derive("grant", name));

        public ConceptId Concept(string name) => ConceptId.FromGuid(Derive("concept", name));

        public ProtocolVersionId ProtocolVersion(string name) => ProtocolVersionId.FromGuid(Derive("protocol-version", name));

        public AttestationId Attestation(string name) => AttestationId.FromGuid(Derive("attestation", name));

        public ArtifactId Artifact(string name) => ArtifactId.FromGuid(Derive("artifact", name));

        public ArtifactVersionId ArtifactVersion(string name) => ArtifactVersionId.FromGuid(Derive("artifact-version", name));

        public QualificationId Qualification(string name) => QualificationId.FromGuid(Derive("qualification", name));

        public QualificationRequirementId QualificationRequirement(string name) =>
            QualificationRequirementId.FromGuid(Derive("qualification-requirement", name));

        public EffectivityId Effectivity(string name) => EffectivityId.FromGuid(Derive("effectivity", name));

        public LibraryItemId LibraryItem(string name) => LibraryItemId.FromGuid(Derive("library-item", name));

        public StandardVersionId StandardVersion(string name) => StandardVersionId.FromGuid(Derive("standard-version", name));

        public StudyStandardsProfileId StudyStandardsProfile(string name) => StudyStandardsProfileId.FromGuid(Derive("study-standards-profile", name));

        public WorkQueueDefinitionId WorkQueueDefinition(string name) => WorkQueueDefinitionId.FromGuid(Derive("work-queue-definition", name));

        public PersonId Person(string name) => PersonId.FromGuid(Derive("person", name));

        public SubscriptionId Subscription(string name) => SubscriptionId.FromGuid(Derive("subscription", name));

        public TenantMembershipId TenantMembership(string name) => TenantMembershipId.FromGuid(Derive("tenant-membership", name));

        private Guid Derive(string kind, string name)
        {
            Span<byte> hash = stackalloc byte[32];
            SHA256.HashData(Encoding.UTF8.GetBytes($"cadence-development-demo:{tenant}:{kind}:{name}"), hash);
            var bytes = hash[..16];
            bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80);
            bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
            return new Guid(bytes, bigEndian: true);
        }
    }
}

internal sealed record DevelopmentDemoSeed(
    string Epoch,
    DevelopmentDemoSponsorSeed Sponsor,
    DevelopmentDemoStudySeed Study,
    DevelopmentDemoSiteSeed[] Sites,
    DevelopmentDemoParticipantSeed[] Participants,
    DevelopmentDemoRoleSeed[] Roles,
    DevelopmentDemoUserSeed[] Users);

internal sealed record DevelopmentDemoSponsorSeed(string Code, string Name);

internal sealed record DevelopmentDemoStudySeed(string Code, string Title, string Phase);

internal sealed record DevelopmentDemoSiteSeed(string Code, string Name, string Country, string InstitutionCode);

internal sealed record DevelopmentDemoParticipantSeed(string SubjectCode, string SiteCode);

internal sealed record DevelopmentDemoRoleSeed(string Code, string Name, string[] Capabilities);

internal sealed record DevelopmentDemoUserSeed(string Username, string Subject, string Role, string? Site);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(DevelopmentDemoSeed))]
internal sealed partial class DevelopmentDemoSeedJsonContext : JsonSerializerContext;
