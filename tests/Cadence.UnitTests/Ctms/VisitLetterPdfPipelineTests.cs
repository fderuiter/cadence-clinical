using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Ctms.Application;
using Cadence.Apps.Ctms.Application.Services;
using Cadence.Apps.Ctms.Domain;
using Cadence.Apps.Ctms.Endpoints;
using Cadence.Apps.Ctms.Infrastructure.Persistence;
using Cadence.Apps.Etmf.Infrastructure.Consumers;
using Cadence.Apps.Etmf.Infrastructure.Persistence;
using Cadence.Apps.Notifications.Infrastructure.Consumers;
using Cadence.Apps.Notifications.Infrastructure.Persistence;
using Cadence.Compliance;
using Cadence.Contracts;
using Cadence.Kernel.Time;
using Cadence.Templating;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.Testing.Time;

using FluentAssertions;

using MassTransit;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using NSubstitute;

using Xunit;

namespace Cadence.UnitTests.Ctms;

public sealed class VisitLetterPdfPipelineTests
{
    private readonly CtmsDbContext _ctmsDb;
    private readonly EtmfDbContext _etmfDb;
    private readonly NotificationsDbContext _notifDb;
    private readonly FakeClock _clock;

    public VisitLetterPdfPipelineTests()
    {
        var ctmsOptions = new DbContextOptionsBuilder<CtmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _ctmsDb = new CtmsDbContext(ctmsOptions);

        var etmfOptions = new DbContextOptionsBuilder<EtmfDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _etmfDb = new EtmfDbContext(etmfOptions);

        var notifOptions = new DbContextOptionsBuilder<NotificationsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _notifDb = new NotificationsDbContext(notifOptions);

        _clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    [GxPRequirement("PRD-CTMS-002")]
    public async Task ConfirmationLetter_RendersHtmlTemplate_AndCompilesDraftPdf()
    {
        var model = new SiteVisitLetterModel(
            CraId: "CRA-42",
            CreatedAt: "2026-10-01",
            StudyId: "STUDY-101",
            SiteId: "SITE-017",
            ScheduledDate: "2026-10-15");

        var result = await GxpPdfCompiler.CompileLetterPdfAsync(
            "confirmation_letter",
            model,
            FluidTemplateRenderer.Instance,
            LetterTemplateEndpoints.Catalog,
            _clock);

        result.IsSigned.Should().BeFalse();
        result.RenderedHtml.Should().Contain("CONFIRMATION OF CLINICAL MONITORING VISIT")
            .And.Contain("DRAFT - UNSIGNED WORKING COPY")
            .And.Contain("STUDY-101")
            .And.Contain("SITE-017")
            .And.Contain("CRA-42");

        result.PdfBytes.Should().NotBeEmpty();
        result.Sha256Hash.Should().HaveLength(64);
    }

    [Fact]
    [GxPRequirement("PRD-CTMS-002")]
    public async Task FollowUpLetter_WithFindings_RendersHtmlTable()
    {
        var model = new SiteVisitLetterModel(
            CraId: "CRA-42",
            CreatedAt: "2026-10-01",
            StudyId: "STUDY-101",
            SiteId: "SITE-017",
            ActualDate: "2026-09-30",
            Findings: new List<SiteVisitFindingModel>
            {
                new("Informed consent missing date stamp", "MAJOR", "OPEN"),
                new("Temperature log missing for Oct 01", "MINOR", "RESOLVED")
            });

        var result = await GxpPdfCompiler.CompileLetterPdfAsync(
            "follow_up_letter",
            model,
            FluidTemplateRenderer.Instance,
            LetterTemplateEndpoints.Catalog,
            _clock);

        result.RenderedHtml.Should().Contain("CLINICAL MONITORING VISIT FOLLOW-UP LETTER")
            .And.Contain("Informed consent missing date stamp")
            .And.Contain("MAJOR")
            .And.Contain("Temperature log missing for Oct 01");
    }

    [Fact]
    public async Task VisitLetterEndpoints_EscapeHtmlInjectionCanary_AcrossRenderCompileAndStoredRead()
    {
        const string Canary = "<div data-canary=\"ctms-finding-marker\">finding-marker</div>";
        var ct = TestContext.Current.CancellationToken;

        await using var factory = new CtmsStudySiteScopeIsolationTests.CtmsInMemoryWebFactory();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CtmsDbContext>();
            var now = _clock.UtcNow;
            db.CtmsMonitoringVisits.Add(new CtmsMonitoringVisit("VISIT-VERIFY-001")
            {
                StudyId = "STUDY-101",
                SiteId = "SITE-01",
                CraId = "CRA-01",
                VisitType = "IMV",
                ScheduledDate = now,
                CreatedAt = now.UtcDateTime,
                CreatedBy = "CRA-01",
                ReasonForChange = "Seed monitoring visit for HTML encoding verification",
                VersionIndex = 1,
            });
            await db.SaveChangesAsync(ct);
        }

        using var craClient = factory.CreateSignedClient("CRA", "CRA-01", TestSecurityContext.AllStudies, ["SITE-01"]);
        using var auditorClient = factory.CreateSignedClient("Auditor", "AUD-01", ["STUDY-101"], []);

        var renderResp = await craClient.PostAsJsonAsync(
            "/api/v1/ctms/letters/render?templateName=confirmation_letter",
            new { craId = "CRA-01", createdAt = "2026-11-19", studyId = $"STUDY-101 {Canary}", siteId = "SITE-01" },
            ct);
        renderResp.StatusCode.Should().Be(HttpStatusCode.OK);
        string renderedHtml = await renderResp.Content.ReadAsStringAsync(ct);
        renderedHtml.Should().NotContain(Canary).And.Contain("&lt;div data-canary=&quot;ctms-finding-marker&quot;&gt;");

        using var compileReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ctms/letters/compile?templateName=follow_up_letter")
        {
            Content = JsonContent.Create(new
            {
                craId = "CRA-01",
                createdAt = "2026-11-19",
                studyId = "STUDY-101",
                siteId = "SITE-01",
                visitId = "VISIT-VERIFY-001",
                findings = new[] { new { text = Canary, severity = "MINOR", resolutionStatus = "OPEN" } },
            }),
        };
        compileReq.Headers.Add(
            "X-Sig-Token",
            TestSecurityContext.CreateSigToken("CRA-01", "/api/v1/ctms/letters/compile", "ctms.letter.compile", ["CRA"]));
        var compileResp = await craClient.SendAsync(compileReq, ct);
        compileResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var compiled = await compileResp.Content.ReadFromJsonAsync<VisitLetterCompilationResultDto>(ct);
        Encoding.UTF8.GetString(Convert.FromBase64String(compiled!.PdfBase64))
            .Should().NotContain(Canary).And.Contain("&lt;div data-canary=&quot;ctms-finding-marker&quot;&gt;");

        var stored = await auditorClient.GetFromJsonAsync<GeneratedLetterResponseDto>(
            "/api/v1/ctms/monitoring-visits/VISIT-VERIFY-001/letters/follow_up_letter", // pragma: allowlist secret
            ct);
        stored!.RenderedContent.Should().NotContain(Canary).And.Contain("&lt;div data-canary=&quot;ctms-finding-marker&quot;&gt;");
    }

    [Fact]
    [GxPRequirement("PRD-CTMS-002")]
    public async Task FinalizedLetter_AppliesPart11Pkcs7Signature_AndPassesVerification()
    {
        var model = new SiteVisitLetterModel(
            CraId: "CRA-42",
            CreatedAt: "2026-10-01",
            StudyId: "STUDY-101",
            SiteId: "SITE-017",
            ScheduledDate: "2026-10-15",
            Finalize: true,
            SignerName: "Jane Doe CRA",
            SigningPurpose: "Visit Letter Sign-off");

        var pdfResult = await GxpPdfCompiler.CompileLetterPdfAsync(
            "confirmation_letter",
            model,
            FluidTemplateRenderer.Instance,
            LetterTemplateEndpoints.Catalog,
            _clock);

        pdfResult.IsSigned.Should().BeTrue();
        pdfResult.RenderedHtml.Should().Contain("21 CFR Part 11 Electronic Signature Manifestation")
            .And.Contain("Jane Doe CRA")
            .And.Contain("Visit Letter Sign-off");

        var verifier = new ESignatureVerifier();
        var verification = verifier.VerifyPdf(pdfResult.PdfBytes);
        verification.IsValid.Should().BeTrue();
        verification.Status.Should().Be("VALID");
    }

    [Fact]
    [GxPRequirement("PRD-CTMS-002")]
    public async Task CompileEndpoint_FinalizesAndFilesToEtmf_AndDispatchesEmail()
    {
        var model = new SiteVisitLetterModel(
            CraId: "CRA-42",
            CreatedAt: "2026-10-01",
            StudyId: "STUDY-101",
            SiteId: "SITE-017",
            ScheduledDate: "2026-10-15",
            Finalize: true,
            SignerName: "Jane Doe CRA",
            SigningPurpose: "Visit Letter Approval",
            InvestigatorEmail: "investigator@site017.org",
            ReasonForChange: "Final visit letter approval and automated dispatch");

        var httpContext = new DefaultHttpContext();
        httpContext.User = new System.Security.Claims.ClaimsPrincipal(
            new System.Security.Claims.ClaimsIdentity(
                [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Name, "jane.cra")]));

        var ct = TestContext.Current.CancellationToken;

        EtmfDocumentFilingRequested? publishedEtmfEvent = null;
        NotificationDispatchRequested? publishedNotifEvent = null;
        var publishEndpoint = Substitute.For<IPublishEndpoint>();
        publishEndpoint
            .Publish(Arg.Any<EtmfDocumentFilingRequested>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                publishedEtmfEvent = ci.Arg<EtmfDocumentFilingRequested>();
                return Task.CompletedTask;
            });
        publishEndpoint
            .Publish(Arg.Any<NotificationDispatchRequested>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                publishedNotifEvent = ci.Arg<NotificationDispatchRequested>();
                return Task.CompletedTask;
            });

        var response = await LetterTemplateEndpoints.CompileAndDispatchLetterAsync(
            "confirmation_letter",
            model,
            new LetterTemplateApplicationService(
                _ctmsDb,
                new CtmsUnitOfWork(_ctmsDb),
                FluidTemplateRenderer.Instance,
                _clock,
                publishEndpoint),
            httpContext,
            ct);

        response.Should().NotBeNull();
        var okResult = response.Should().BeOfType<Ok<VisitLetterCompilationResultDto>>().Subject;
        var dto = okResult.Value!;

        dto.IsSigned.Should().BeTrue();
        dto.Status.Should().Be("FINALIZED");
        dto.EtmfDocumentId.Should().NotBeNullOrEmpty();
        dto.DispatchedAt.Should().NotBeNull();
        dto.PdfAccessUrl.Should().Contain(dto.LetterId);

        // Verify CTMS persistence
        var letterInDb = await _ctmsDb.CtmsGeneratedLetters.FirstOrDefaultAsync(l => l.Id == dto.LetterId, ct);
        letterInDb.Should().NotBeNull();
        letterInDb!.Status.Should().Be(CtmsGeneratedLetterStatus.Finalized);
        letterInDb.PdfSha256Hash.Should().Be(dto.PdfSha256Hash);

        // Verify CTMS Audit Log
        var auditEntry = await _ctmsDb.CtmsAuditLogs.FirstOrDefaultAsync(a => a.Action == "FINALIZE_VISIT_LETTER_PDF", ct);
        auditEntry.Should().NotBeNull();
        auditEntry!.Details.Should().Contain(dto.PdfSha256Hash);

        // Verify typed cross-service events were published (no direct sibling DbContext writes)
        publishedEtmfEvent.Should().NotBeNull();
        publishedEtmfEvent!.DocumentId.Should().Be(dto.EtmfDocumentId);
        publishedEtmfEvent.ZoneCode.Should().Be("5");
        publishedEtmfEvent.SectionCode.Should().Be("05.02");
        publishedEtmfEvent.ArtifactCode.Should().Be("05.02.06");

        publishedNotifEvent.Should().NotBeNull();
        publishedNotifEvent!.RecipientUserId.Should().Be("investigator@site017.org");
        publishedNotifEvent.Category.Should().Be("VISIT_LETTER_DISPATCH");
        publishedNotifEvent.MessageContent.Should().Contain(dto.PdfAccessUrl);

        // Verify downstream eTMF consumer files the document into eTMF DbContext
        var etmfContext = Substitute.For<ConsumeContext<EtmfDocumentFilingRequested>>();
        etmfContext.Message.Returns(publishedEtmfEvent);
        etmfContext.CancellationToken.Returns(ct);
        var etmfConsumer = new EtmfDocumentFilingRequestedConsumer(_etmfDb);
        await etmfConsumer.Consume(etmfContext);

        var etmfDoc = await _etmfDb.TmfDocuments.FirstOrDefaultAsync(d => d.Id == dto.EtmfDocumentId, ct);
        etmfDoc.Should().NotBeNull();
        etmfDoc!.Zone.Should().Be(5);
        etmfDoc.Section.Should().Be("05.02");
        etmfDoc.ArtifactCode.Should().Be("05.02.06");
        etmfDoc.Status.Should().Be("FILED");

        // Verify downstream Notifications consumer persists notification record & deliveries
        var notifContext = Substitute.For<ConsumeContext<NotificationDispatchRequested>>();
        notifContext.Message.Returns(publishedNotifEvent);
        notifContext.CancellationToken.Returns(ct);
        var notifConsumer = new NotificationDispatchRequestedConsumer(_notifDb);
        await notifConsumer.Consume(notifContext);

        var notif = await _notifDb.NotificationRecords.FirstOrDefaultAsync(n => n.RelatedEntityId == dto.LetterId, ct);
        notif.Should().NotBeNull();
        notif!.RecipientUserId.Should().Be("investigator@site017.org");
        notif.Category.Should().Be("VISIT_LETTER_DISPATCH");
        notif.MessageContent.Should().Contain(dto.PdfAccessUrl);
    }
}
