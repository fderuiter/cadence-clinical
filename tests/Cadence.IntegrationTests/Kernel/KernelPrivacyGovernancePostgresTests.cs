using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Identity;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// Live PostgreSQL 18 (<c>CADENCE_TEST_POSTGRES</c>, <c>NOSUPERUSER NOBYPASSRLS</c>) qualification tests for
/// <c>CORE-NFR-714</c>:
/// <list type="number">
/// <item>Forced-RLS <c>identity_vault.personal_field_inventory</c> and zero direct app-role table reads.</item>
/// <item>Fail-closed jurisdictional residency (<c>409</c>, <c>K.IdentityVault.ResidencyMismatch</c>) on
/// <c>LinkParticipantToPerson</c>, <c>RevealPersonLinks</c>, and <c>RevealPatientIdentity</c>.</item>
/// <item>HTTP erasure, linkage, reveal-links replay rejection, <c>ILegalHoldGuard</c> fail-closed blocking,
/// and DSAR verified disposition receipts.</item>
/// </list>
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelPrivacyGovernancePostgresTests(KernelPostgresFixture fixture) : IClassFixture<KernelPostgresFixture>, IDisposable
{
    private const string Reason = "CORE-NFR-714 privacy governance qualification";

    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    public void Dispose()
    {
        if (fixture.ConnectionString is not null)
        {
            fixture.Authorizer.Inner = null;
            fixture.CurrentActor.Actor = Actor.Person(KernelPostgresFixture.ActorId);
        }
    }

    [Fact(DisplayName = "PersonalFieldInventory_EnforcesForcedRlsZeroDirectTableAccess_AndExposesAuditedHttpApi")]
    [GxPRequirement("PRD-SYS-001")]
    [KernelRule("K-IDN-1")]
    public async Task PersonalFieldInventoryEnforcesForcedRlsZeroDirectTableAccessAndExposesAuditedHttpApi()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var tenantA = await ProvisionTenantAsync("EU", ct);
        var tenantB = await ProvisionTenantAsync("EU", ct);

        await using var app = await StartKernelApiAsync(tenantA, ct);
        using var client = app.GetTestClient();

        // 1. Register personal-field inventory entry over HTTP POST /api/v1/kernel/privacy/inventory
        using var postReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/kernel/privacy/inventory")
        {
            Content = JsonContent.Create(new KernelRegisterPersonalFieldInventoryRequest(
                FieldKey: "person.email",
                DataDomain: PrivacyDataDomains.KernelPerson,
                ProcessingPurpose: "Participant safety follow-up and regulatory notifications",
                RegulatoryRegime: PrivacyRegulatoryRegimes.GdprAndHipaa,
                GdprLawfulBasis: "Art. 6(1)(c) + Art. 9(2)(i)",
                HipaaAuthorizationRef: "45 CFR 164.508 Clinical Research Authorization",
                RetentionPeriod: "25 years",
                RetentionTrigger: "Clinical trial end-of-study archive",
                RequiredAccessCapability: "identity.reveal.person",
                DispositionMethod: PrivacyDispositionMethods.CryptoShred,
                Reason: Reason), options: WireJson),
        };
        postReq.Headers.Add(KernelIdentityVaultEndpoints.IdempotencyKeyHeader, Key());
        using var postResp = await client.SendAsync(postReq, ct);
        postResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await postResp.Content.ReadFromJsonAsync<PersonalFieldInventoryEntry>(WireJson, ct);
        created.Should().NotBeNull();
        created!.FieldKey.Should().Be("person.email");
        created.DataDomain.Should().Be(PrivacyDataDomains.KernelPerson);
        created.VersionIndex.Should().Be(1);

        // 2. Readable via GET /api/v1/kernel/privacy/inventory for tenantA
        using var getResp = await client.GetAsync("/api/v1/kernel/privacy/inventory?data_domain=kernel.person", ct);
        getResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var list = await getResp.Content.ReadFromJsonAsync<KernelPersonalFieldInventoryListResponse>(WireJson, ct);
        list!.Entries.Should().ContainSingle(e => e.FieldKey == "person.email" && e.GdprLawfulBasis == "Art. 6(1)(c) + Art. 9(2)(i)");

        // 3. Unauthenticated caller is rejected with 403 Forbidden
        fixture.CurrentActor.Actor = null;
        using var unauthResp = await client.GetAsync("/api/v1/kernel/privacy/inventory", ct);
        unauthResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        fixture.CurrentActor.Actor = Actor.Person(KernelPostgresFixture.ActorId);

        // 4. Tenant B sees zero entries under forced RLS
        (await fixture.PrivacyGovernanceStore.ListPersonalFieldInventoryAsync(tenantB, null, ct)).Should().BeEmpty();

        // 5. Direct SELECT against identity_vault tables as the application role is denied (42501)
        await using var conn = new NpgsqlConnection(fixture.ConnectionString);
        await conn.OpenAsync(ct);
        foreach (string table in new[] { "personal_field_inventory", "privacy_dispositions" })
        {
            await using var cmd = new NpgsqlCommand($"SELECT count(*) FROM identity_vault.{table}", conn);
            var act = () => cmd.ExecuteScalarAsync(ct);
            (await act.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("42501");
        }
    }

    [Fact(DisplayName = "LinkRevealAndPatientReveal_EnforceJurisdictionalResidencyFailClosed409")]
    [GxPRequirement("PRD-SYS-001")]
    [KernelRule("K-IDN-2")]
    public async Task LinkRevealAndPatientRevealEnforceJurisdictionalResidencyFailClosed409()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        // Fixture vault serves EU. Provision an EU tenant and an out-of-region US tenant.
        var euTenant = await ProvisionTenantAsync("EU", ct);
        var usTenant = await ProvisionTenantAsync("US", ct);

        var euPerson = await CreatePersonAsync(euTenant);
        var euParticipant = await CreateParticipantAsync(euTenant, ct);
        var usPerson = await CreatePersonAsync(usTenant);
        var usParticipant = await CreateParticipantAsync(usTenant, ct);

        // EU tenant succeeds for LinkParticipantToPerson and RevealPersonLinks
        (await fixture.Sender.SendAsync(new LinkParticipantToPerson(euTenant, euParticipant, euPerson, Key(), Reason), cancellationToken: ct))
            .IsSuccess.Should().BeTrue();
        var euLinks = await fixture.IdentityVault.RevealLinksAsync(new RevealPersonLinks(euTenant, euPerson, Key(), Reason), ct);
        euLinks.IsSuccess.Should().BeTrue();
        euLinks.Value.Should().Equal(euParticipant);

        // US tenant fails closed with 409 K.IdentityVault.ResidencyMismatch on LinkParticipantToPerson, RevealPersonLinks, and RevealPatientIdentity
        var usLink = await fixture.Sender.SendAsync(new LinkParticipantToPerson(usTenant, usParticipant, usPerson, Key(), Reason), cancellationToken: ct);
        usLink.IsSuccess.Should().BeFalse();
        usLink.Error.Should().Be(IdentityVaultErrors.ResidencyMismatch);
        usLink.Error!.HttpStatus.Should().Be(409);

        var usRevealLinks = await fixture.IdentityVault.RevealLinksAsync(new RevealPersonLinks(usTenant, usPerson, Key(), Reason), ct);
        usRevealLinks.IsSuccess.Should().BeFalse();
        usRevealLinks.Error.Should().Be(IdentityVaultErrors.ResidencyMismatch);
        usRevealLinks.Value.Should().BeNull();

        var usRevealPatient = await fixture.Sender.SendAsync(new RevealPatientIdentity(usTenant, usParticipant, Key(), Reason), cancellationToken: ct);
        usRevealPatient.IsSuccess.Should().BeFalse();
        usRevealPatient.Error.Should().Be(IdentityVaultErrors.ResidencyMismatch);
        usRevealPatient.Error!.HttpStatus.Should().Be(409);
    }

    [Fact(DisplayName = "VaultAndDsarHttpEndpoints_EnforceLegalHoldFailClosed_ReplayRejection_AndDispositionReceipts")]
    [GxPRequirement("PRD-SYS-001")]
    [KernelRule("K-IDN-2")]
    public async Task VaultAndDsarHttpEndpointsEnforceLegalHoldFailClosedReplayRejectionAndDispositionReceipts()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var tenant = await ProvisionTenantAsync("EU", ct);
        var person = await CreatePersonAsync(tenant);
        var participant = await CreateParticipantAsync(tenant, ct);

        (await fixture.Sender.SendAsync(
            new RecordPersonIdentity(tenant, person, new IdentityDetails { GivenName = "Clara", FamilyName = "Oswald", Email = "clara@vault.test" }, Key(), Reason),
            cancellationToken: ct)).IsSuccess.Should().BeTrue();
        (await fixture.Sender.SendAsync(
            new RecordSiteLocalIdentity(tenant, participant, new IdentityDetails { SiteLocalNumber = "SCR-714" }, Key(), Reason),
            cancellationToken: ct)).IsSuccess.Should().BeTrue();

        await using var app = await StartKernelApiAsync(tenant, ct);
        using var client = app.GetTestClient();

        // 1. Link via HTTP POST /api/v1/kernel/identity-vault/links
        using (var linkReq = PostJson("/api/v1/kernel/identity-vault/links", new KernelLinkParticipantRequest(participant.Value, person.Value, Reason), Key()))
        using (var linkResp = await client.SendAsync(linkReq, ct))
        {
            linkResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // 2. Reveal links via HTTP POST /api/v1/kernel/identity-vault/persons/{personId}/links/reveal and verify replay rejection
        string revealKey = Key();
        using (var revReq = PostJson($"/api/v1/kernel/identity-vault/persons/{person.Value:D}/links/reveal", new KernelRevealPersonLinksRequest(Reason), revealKey))
        using (var revResp = await client.SendAsync(revReq, ct))
        {
            revResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var revealed = await revResp.Content.ReadFromJsonAsync<KernelRevealedPersonLinksResponse>(WireJson, ct);
            revealed!.ParticipantIds.Should().Equal(participant.Value);
        }

        using (var replayReq = PostJson($"/api/v1/kernel/identity-vault/persons/{person.Value:D}/links/reveal", new KernelRevealPersonLinksRequest(Reason), revealKey))
        using (var replayResp = await client.SendAsync(replayReq, ct))
        {
            replayResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        // 3. Place an active legal hold on the person -> HTTP erase & DSAR completion must fail closed with 409 and zero shred
        var hold = await fixture.Sender.SendAsync(
            new PlaceLegalHold(tenant, Guid.Empty, LegalHoldScope.Subject, $"person:{person.Value:D}", Key(), "FDA inspection hold"),
            cancellationToken: ct);
        hold.IsSuccess.Should().BeTrue();

        using (var blockedEraseReq = PostJson($"/api/v1/kernel/identity-vault/persons/{person.Value:D}/erase", new KernelEraseIdentityRequest(Reason), Key()))
        using (var blockedEraseResp = await client.SendAsync(blockedEraseReq, ct))
        {
            blockedEraseResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        (await fixture.IdentityVaultStore.FindAsync(tenant, IdentityLayer.Person, person.Value, ct))!.IsErased.Should().BeFalse();

        // 4. Create DSAR erasure disposition over HTTP
        Guid dispositionId;
        using (var createDsarReq = PostJson(
            "/api/v1/kernel/privacy/dispositions",
            new KernelCreatePrivacyDispositionRequest("Erasure", "Person", person.Value, "GDPR", Reason: Reason),
            Key()))
        using (var createDsarResp = await client.SendAsync(createDsarReq, ct))
        {
            createDsarResp.StatusCode.Should().Be(HttpStatusCode.Created);
            var dsar = await createDsarResp.Content.ReadFromJsonAsync<PrivacyDispositionRecord>(WireJson, ct);
            dispositionId = dsar!.Id;
            dsar.Status.Should().Be(DsarDispositionStatus.Requested);
        }

        // Attempting to complete erasure while hold is active fails closed with 409
        using (var blockedCompleteReq = PostJson(
            $"/api/v1/kernel/privacy/dispositions/{dispositionId:D}/complete",
            new KernelCompletePrivacyDispositionRequest("Completed", "Attempted during active hold", Reason),
            Key()))
        using (var blockedCompleteResp = await client.SendAsync(blockedCompleteReq, ct))
        {
            blockedCompleteResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        // 5. Release legal hold -> complete DSAR erasure disposition -> person identity is crypto-shredded & receipt persisted
        (await fixture.Sender.SendAsync(new ReleaseLegalHold(tenant, hold.Value!.HoldId, Key(), "Inspection closed"), cancellationToken: ct))
            .IsSuccess.Should().BeTrue();

        string completedDigest;
        string linkedAuditEventId;
        using (var completeReq = PostJson(
            $"/api/v1/kernel/privacy/dispositions/{dispositionId:D}/complete",
            new KernelCompletePrivacyDispositionRequest("Completed", "Crypto-shredded after hold release", Reason),
            Key()))
        using (var completeResp = await client.SendAsync(completeReq, ct))
        {
            completeResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var completed = await completeResp.Content.ReadFromJsonAsync<PrivacyDispositionRecord>(WireJson, ct);
            completed!.Status.Should().Be(DsarDispositionStatus.Completed);
            completed.LegalHoldStatus.Should().Be(DsarLegalHoldStatus.Clear);
            completed.Receipt.Should().NotBeNull();
            completed.Receipt!.VerificationDigest.Should().HaveLength(64);
            completed.Receipt.FulfillmentMode.Should().Be(DsarFulfillmentMode.AutomatedVaultErasure);
            completedDigest = completed.Receipt.VerificationDigest;
            linkedAuditEventId = completed.Receipt.LinkedAuditEventId;
        }

        // Verify receipt's linkedAuditEventId resolves to both the stored audit entry and PrivacyDispositionCompleted event
        Guid linkedActivityId = Guid.Parse(linkedAuditEventId);
        await using (KernelDbContext verifyDb = fixture.CreateContext(tenant))
        {
            var auditEntry = await verifyDb.AuditEntries.AsNoTracking()
                .SingleOrDefaultAsync(a => a.TenantId == tenant && a.ActivityId == linkedActivityId, ct);
            auditEntry.Should().NotBeNull("receipt linked_audit_event_id must resolve to a stored audit chain entry");

            var completedEvent = await verifyDb.DomainEvents.AsNoTracking()
                .SingleOrDefaultAsync(e => e.TenantId == tenant && e.ActivityId == linkedActivityId && e.Type == "PrivacyDispositionCompleted", ct);
            completedEvent.Should().NotBeNull("receipt linked_audit_event_id must resolve to the stored PrivacyDispositionCompleted event");
        }

        // Verify persisted receipt via GET /api/v1/kernel/privacy/dispositions/{dispositionId} and verify person record is erased
        using (var getDsarResp = await client.GetAsync($"/api/v1/kernel/privacy/dispositions/{dispositionId:D}", ct))
        {
            getDsarResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var fetched = await getDsarResp.Content.ReadFromJsonAsync<PrivacyDispositionRecord>(WireJson, ct);
            fetched!.Status.Should().Be(DsarDispositionStatus.Completed);
            fetched.Receipt!.VerificationDigest.Should().Be(completedDigest);
            fetched.Receipt.FulfillmentMode.Should().Be(DsarFulfillmentMode.AutomatedVaultErasure);
            fetched.Receipt.LinkedAuditEventId.Should().Be(linkedAuditEventId);
        }

        // Verify GET /api/v1/kernel/identity-vault/residency reports in-region for EU tenant
        using (var resResp = await client.GetAsync("/api/v1/kernel/identity-vault/residency", ct))
        {
            resResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var resBody = await resResp.Content.ReadFromJsonAsync<KernelIdentityResidencyResponse>(WireJson, ct);
            resBody!.IsAllowed.Should().BeTrue();
            resBody.TenantId.Should().Be(tenant.Value);
            resBody.TenantResidency.Should().Be("EU");
            resBody.VaultRegion.Should().Be("EU");
        }

        (await fixture.IdentityVaultStore.FindAsync(tenant, IdentityLayer.Person, person.Value, ct))!.IsErased.Should().BeTrue();

        // 6. Erase site-local participant identity over HTTP POST /api/v1/kernel/identity-vault/participants/{participantId}/erase
        using (var eraseSiteReq = PostJson($"/api/v1/kernel/identity-vault/participants/{participant.Value:D}/erase", new KernelEraseIdentityRequest(Reason), Key()))
        using (var eraseSiteResp = await client.SendAsync(eraseSiteReq, ct))
        {
            eraseSiteResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        (await fixture.IdentityVaultStore.FindAsync(tenant, IdentityLayer.SiteLocal, participant.Value, ct))!.IsErased.Should().BeTrue();
    }

    [Fact(DisplayName = "CompletedDisposition_CannotBeResetByDuplicateCreate_AndConcurrentCompleteAllowsExactlyOneSuccess")]
    [GxPRequirement("PRD-SYS-001")]
    [KernelRule("K-IDN-2")]
    public async Task CompletedDispositionCannotBeResetByDuplicateCreateAndConcurrentCompleteAllowsExactlyOneSuccess()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var tenant = await ProvisionTenantAsync("EU", ct);
        var person = await CreatePersonAsync(tenant);

        await using var app = await StartKernelApiAsync(tenant, ct);
        using var client = app.GetTestClient();

        // 1. Create and complete a non-erasure Access DSAR with a client-supplied disposition_id.
        Guid dispositionId = Guid.CreateVersion7();
        using (var createReq = PostJson(
            "/api/v1/kernel/privacy/dispositions",
            new KernelCreatePrivacyDispositionRequest("Access", "Person", person.Value, "GDPR", DispositionId: dispositionId, Reason: Reason),
            Key()))
        using (var createResp = await client.SendAsync(createReq, ct))
        {
            createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        PrivacyDispositionRecord completed;
        using (var completeReq = PostJson(
            $"/api/v1/kernel/privacy/dispositions/{dispositionId:D}/complete",
            new KernelCompletePrivacyDispositionRequest("Completed", "Access package delivered via secure portal", Reason),
            Key()))
        using (var completeResp = await client.SendAsync(completeReq, ct))
        {
            completeResp.StatusCode.Should().Be(HttpStatusCode.OK);
            completed = (await completeResp.Content.ReadFromJsonAsync<PrivacyDispositionRecord>(WireJson, ct))!;
            completed.Status.Should().Be(DsarDispositionStatus.Completed);
            completed.Receipt!.FulfillmentMode.Should().Be(DsarFulfillmentMode.AttestedExternalFulfillment);
        }

        // 2. Posting create again with the SAME disposition_id and a NEW idempotency key must fail with 409
        //    and leave the completed record and its receipt completely unchanged.
        using (var duplicateCreateReq = PostJson(
            "/api/v1/kernel/privacy/dispositions",
            new KernelCreatePrivacyDispositionRequest("Access", "Person", person.Value, "GDPR", DispositionId: dispositionId, Reason: Reason),
            Key()))
        using (var duplicateCreateResp = await client.SendAsync(duplicateCreateReq, ct))
        {
            duplicateCreateResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        using (var getAfterDupResp = await client.GetAsync($"/api/v1/kernel/privacy/dispositions/{dispositionId:D}", ct))
        {
            getAfterDupResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var afterDup = await getAfterDupResp.Content.ReadFromJsonAsync<PrivacyDispositionRecord>(WireJson, ct);
            afterDup!.Status.Should().Be(DsarDispositionStatus.Completed);
            afterDup.Receipt.Should().BeEquivalentTo(completed.Receipt);
        }

        // 3. Concurrent completion race: create a fresh open disposition and race two completions with distinct keys.
        Guid raceDispositionId = Guid.CreateVersion7();
        (await fixture.Sender.SendAsync(
            new CreatePrivacyDisposition(tenant, raceDispositionId, DsarRequestType.Portability, DsarSubjectKind.Person, person.Value, DsarJurisdictionalFramework.GDPR, Key(), Reason),
            cancellationToken: ct)).IsSuccess.Should().BeTrue();

        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<CommandResult<PrivacyDispositionRecord>> t1 = Task.Run(async () =>
        {
            await startGate.Task.ConfigureAwait(false);
            return await fixture.Sender.SendAsync(
                new CompletePrivacyDisposition(tenant, raceDispositionId, DsarDispositionStatus.Completed, "Winner A", Key(), Reason),
                cancellationToken: ct).ConfigureAwait(false);
        }, ct);
        Task<CommandResult<PrivacyDispositionRecord>> t2 = Task.Run(async () =>
        {
            await startGate.Task.ConfigureAwait(false);
            return await fixture.Sender.SendAsync(
                new CompletePrivacyDisposition(tenant, raceDispositionId, DsarDispositionStatus.RefusedJurisdiction, "Winner B", Key(), Reason),
                cancellationToken: ct).ConfigureAwait(false);
        }, ct);

        startGate.SetResult();
        CommandResult<PrivacyDispositionRecord>[] outcomes = await Task.WhenAll(t1, t2);

        outcomes.Count(o => o.IsSuccess).Should().Be(1, "exactly one concurrent completion must succeed");
        outcomes.Count(o => !o.IsSuccess && o.Error!.HttpStatus == 409).Should().Be(1, "the losing concurrent completion must fail with 409");

        PrivacyDispositionRecord winner = outcomes.Single(o => o.IsSuccess).Value!;
        PrivacyDispositionRecord? persisted = await fixture.PrivacyGovernanceStore.FindDispositionAsync(tenant, raceDispositionId, ct);
        persisted.Should().NotBeNull();
        persisted!.Status.Should().Be(winner.Status);
        persisted.Receipt!.VerificationDigest.Should().Be(winner.Receipt!.VerificationDigest);
    }

    private async Task<WebApplication> StartKernelApiAsync(TenantId tenant, CancellationToken ct)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower);
        builder.Services.AddAuthentication("Test")
            .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Test", _ => { });
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy("SignedInCaller", policy => policy.RequireAuthenticatedUser());
        builder.Services.AddSingleton<IKernelTenantResolver>(new FixedTenantResolver(tenant));
        builder.Services.AddSingleton<IKernelChangeReason>(new HeaderChangeReason());
        builder.Services.AddSingleton<IClock>(fixture.Clock);
        builder.Services.AddSingleton<ICurrentActor>(fixture.CurrentActor);
        builder.Services.AddSingleton<INodeVisibility>(fixture.Visibility);
        builder.Services.AddScoped(_ => fixture.Sender);
        builder.Services.AddScoped(_ => fixture.IdentityVault);
        builder.Services.AddSingleton(fixture.PrivacyGovernanceStore);
        builder.Services.AddSingleton(fixture.TenantResidency);
        builder.Services.AddSingleton(fixture.IdentitySealer);

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapKernelApi().MapKernelIdentityVault();
        await app.StartAsync(ct).ConfigureAwait(false);
        return app;
    }

    private async Task<TenantId> ProvisionTenantAsync(string residency, CancellationToken ct)
    {
        var id = TenantId.New();
        var result = await fixture.Sender.SendAsync(
            new ProvisionTenant(id, $"priv-{Guid.NewGuid():N}"[..16], "Privacy Test Tenant", Key(), Reason, residency),
            cancellationToken: ct);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        return id;
    }

    private async Task<PersonId> CreatePersonAsync(TenantId tenant)
    {
        var person = new Person(PersonId.New(), KernelPostgresFixture.ActorId, Reason);
        await fixture.SeedAsync(person).ConfigureAwait(false);
        await fixture.SeedAsync(new TenantMembership(TenantMembershipId.New(), tenant, person.Id, KernelPostgresFixture.ActorId, Reason)).ConfigureAwait(false);
        return person.Id;
    }

    private async Task<ParticipantId> CreateParticipantAsync(TenantId tenant, CancellationToken ct)
    {
        var id = ParticipantId.New();
        var result = await fixture.Sender.SendAsync(new RegisterParticipant(tenant, id, Key(), Reason), cancellationToken: ct);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        return id;
    }

    private static HttpRequestMessage PostJson<T>(string path, T body, string idempotencyKey)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body, options: WireJson),
        };
        req.Headers.Add(KernelIdentityVaultEndpoints.IdempotencyKeyHeader, idempotencyKey);
        return req;
    }

    private static string Key() => Guid.NewGuid().ToString("N");

    private sealed class FixedTenantResolver(TenantId tenant) : IKernelTenantResolver
    {
        public ValueTask<KernelTenantResolution> ResolveAsync(System.Security.Claims.ClaimsPrincipal caller, CancellationToken cancellationToken) =>
            ValueTask.FromResult(KernelTenantResolution.Resolved(tenant));
    }

    private sealed class HeaderChangeReason : IKernelChangeReason
    {
        public string? Read(HttpContext context) =>
            context.Request.Headers.TryGetValue("X-Change-Reason", out var values) ? values.ToString() : null;
    }

    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, KernelPostgresFixture.ActorId)], "Test");
            var principal = new ClaimsPrincipal(identity);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, "Test")));
        }
    }
}
