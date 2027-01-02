using Cadence.Kernel.Clinical;
using Cadence.Kernel.Notifications;
using Cadence.Kernel.Persistence.Standards;
using Cadence.Kernel.Persistence.Validation;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Validation;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence;

/// <summary>
/// EF Core configuration extensions registering strongly-typed UUIDv7 converters across clinical kernel entity models.
/// </summary>
public static class KernelModelConfigurationBuilderExtensions
{
    public static ModelConfigurationBuilder ConfigureKernelEntityIds(this ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<TenantId>().HaveConversion<TenantIdValueConverter, EntityIdValueComparer<TenantId>>();
        configurationBuilder.Properties<OrganizationId>().HaveConversion<OrganizationIdValueConverter, EntityIdValueComparer<OrganizationId>>();
        configurationBuilder.Properties<PersonId>().HaveConversion<PersonIdValueConverter, EntityIdValueComparer<PersonId>>();
        configurationBuilder.Properties<TenantMembershipId>().HaveConversion<TenantMembershipIdValueConverter, EntityIdValueComparer<TenantMembershipId>>();
        configurationBuilder.Properties<StudyId>().HaveConversion<StudyIdValueConverter, EntityIdValueComparer<StudyId>>();
        configurationBuilder.Properties<SiteId>().HaveConversion<SiteIdValueConverter, EntityIdValueComparer<SiteId>>();
        configurationBuilder.Properties<StudySiteId>().HaveConversion<StudySiteIdValueConverter, EntityIdValueComparer<StudySiteId>>();
        configurationBuilder.Properties<ParticipantId>().HaveConversion<ParticipantIdValueConverter, EntityIdValueComparer<ParticipantId>>();
        configurationBuilder.Properties<EnrollmentId>().HaveConversion<EnrollmentIdValueConverter, EntityIdValueComparer<EnrollmentId>>();
        configurationBuilder.Properties<ArtifactId>().HaveConversion<ArtifactIdValueConverter, EntityIdValueComparer<ArtifactId>>();
        configurationBuilder.Properties<ArtifactVersionId>().HaveConversion<ArtifactVersionIdValueConverter, EntityIdValueComparer<ArtifactVersionId>>();
        configurationBuilder.Properties<RoleId>().HaveConversion<RoleIdValueConverter, EntityIdValueComparer<RoleId>>();
        configurationBuilder.Properties<GrantId>().HaveConversion<GrantIdValueConverter, EntityIdValueComparer<GrantId>>();
        configurationBuilder.Properties<EffectivityId>().HaveConversion<EffectivityIdValueConverter, EntityIdValueComparer<EffectivityId>>();
        configurationBuilder.Properties<ObservationId>().HaveConversion<ObservationIdValueConverter, EntityIdValueComparer<ObservationId>>();
        configurationBuilder.Properties<AssertionId>().HaveConversion<AssertionIdValueConverter, EntityIdValueComparer<AssertionId>>();
        configurationBuilder.Properties<CollectionInstanceId>().HaveConversion<CollectionInstanceIdValueConverter, EntityIdValueComparer<CollectionInstanceId>>();
        configurationBuilder.Properties<AttestationId>().HaveConversion<AttestationIdValueConverter, EntityIdValueComparer<AttestationId>>();
        configurationBuilder.Properties<ProtocolVersionId>().HaveConversion<ProtocolVersionIdValueConverter, EntityIdValueComparer<ProtocolVersionId>>();
        configurationBuilder.Properties<FormVersionSnapshotId>().HaveConversion<FormVersionSnapshotIdValueConverter, EntityIdValueComparer<FormVersionSnapshotId>>();
        configurationBuilder.Properties<CodeSystemId>().HaveConversion<CodeSystemIdValueConverter, EntityIdValueComparer<CodeSystemId>>();
        configurationBuilder.Properties<CodeSystemVersionId>().HaveConversion<CodeSystemVersionIdValueConverter, EntityIdValueComparer<CodeSystemVersionId>>();
        configurationBuilder.Properties<ConceptId>().HaveConversion<ConceptIdValueConverter, EntityIdValueComparer<ConceptId>>();
        configurationBuilder.Properties<ConceptMappingId>().HaveConversion<ConceptMappingIdValueConverter, EntityIdValueComparer<ConceptMappingId>>();
        configurationBuilder.Properties<StandardVersionId>().HaveConversion<StandardVersionIdValueConverter, EntityIdValueComparer<StandardVersionId>>();
        configurationBuilder.Properties<LibraryItemId>().HaveConversion<LibraryItemIdValueConverter, EntityIdValueComparer<LibraryItemId>>();
        configurationBuilder.Properties<StudyStandardsProfileId>().HaveConversion<StudyStandardsProfileIdValueConverter, EntityIdValueComparer<StudyStandardsProfileId>>();
        configurationBuilder.Properties<QualificationId>().HaveConversion<QualificationIdValueConverter, EntityIdValueComparer<QualificationId>>();
        configurationBuilder.Properties<QualificationRequirementId>().HaveConversion<QualificationRequirementIdValueConverter, EntityIdValueComparer<QualificationRequirementId>>();
        configurationBuilder.Properties<WorkQueueDefinitionId>().HaveConversion<WorkQueueDefinitionIdValueConverter, EntityIdValueComparer<WorkQueueDefinitionId>>();
        configurationBuilder.Properties<ValidationRunId>().HaveConversion<ValidationRunIdValueConverter, EntityIdValueComparer<ValidationRunId>>();
        configurationBuilder.Properties<ValidationFindingId>().HaveConversion<ValidationFindingIdValueConverter, EntityIdValueComparer<ValidationFindingId>>();
        configurationBuilder.Properties<ProposalId>().HaveConversion<ProposalIdValueConverter, EntityIdValueComparer<ProposalId>>();
        configurationBuilder.Properties<SubscriptionId>().HaveConversion<SubscriptionIdValueConverter, EntityIdValueComparer<SubscriptionId>>();
        configurationBuilder.Properties<ProductEntitlementId>().HaveConversion<ProductEntitlementIdValueConverter, EntityIdValueComparer<ProductEntitlementId>>();
        configurationBuilder.Properties<ClinicalNotificationSubscriptionId>().HaveConversion<ClinicalNotificationSubscriptionIdValueConverter, EntityIdValueComparer<ClinicalNotificationSubscriptionId>>();
        configurationBuilder.Properties<VisitId>().HaveConversion<VisitIdValueConverter, EntityIdValueComparer<VisitId>>();
        configurationBuilder.Properties<EncounterId>().HaveConversion<EncounterIdValueConverter, EntityIdValueComparer<EncounterId>>();
        configurationBuilder.Properties<ParticipationId>().HaveConversion<ParticipationIdValueConverter>();

        return configurationBuilder;
    }
}
