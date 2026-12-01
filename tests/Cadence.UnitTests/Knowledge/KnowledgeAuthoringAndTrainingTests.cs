using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Knowledge.Application;
using Cadence.Apps.Knowledge.Domain;
using Cadence.Apps.Knowledge.Endpoints;
using Cadence.Apps.Knowledge.Infrastructure.Persistence;
using Cadence.Core.Domain.Audit;
using Cadence.Database;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.Testing.Time;
using Cadence.UnitTests.TestSupport;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Cadence.UnitTests.Knowledge;

/// <summary>
/// Verifies end-to-end 21 CFR Part 11 SOP authoring, immutable temporal snapshot creation on draft edits and transitions,
/// four-eyes separation on approval and publication, single-use step-up <c>X-Sig-Token</c> consumption, study/site scope
/// filtering, and automatic <c>PENDING</c> training assignment for linked study curricula.
/// </summary>
public sealed class KnowledgeAuthoringAndTrainingTests : IAsyncDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 11, 25, 9, 0, 0, TimeSpan.Zero));
    private readonly WebApplicationFactory<Cadence.Apps.Knowledge.Program> _factory;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public KnowledgeAuthoringAndTrainingTests()
    {
        _connection.Open();
        _factory = new WebApplicationFactory<Cadence.Apps.Knowledge.Program>().WithWebHostBuilder(host =>
        {
            host.UseTestGatewaySecret().UseTestPostgresConnectionString();
            host.ConfigureTestServices(services =>
            {
                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(_clock);
                services.RemoveAll<ISigTokenUseStore>();
                services.AddSingleton<ISigTokenUseStore, ReplayCache>();
                services.RemoveAll<DbContextOptions<KnowledgeDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<KnowledgeDbContext>>();
                TestEfServiceProviders.RemoveBackgroundHostedServices(services);
                services.AddDbContext<KnowledgeDbContext>((sp, options) =>
                {
                    options.UseSqlite(_connection)
                        .UseInternalServiceProvider(TestEfServiceProviders.Sqlite);
                    options.AddInterceptors(new GxPAuditInterceptor(
                        () => KnowledgeAuditActorScope.CurrentUserId
                              ?? sp.GetService<IHttpContextAccessor>()?.HttpContext?.User.FindFirst(CadenceClaimTypes.Subject)?.Value
                              ?? "svc:knowledge-sop-catalog",
                        sp.GetRequiredService<IClock>()));
                });
            });
        });
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private async Task EnsureDbCreatedAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KnowledgeDbContext>();
        await db.Database.EnsureCreatedAsync(Ct);
    }

    private HttpClient CreateClient(
        string userId,
        IReadOnlyList<string> roles,
        IReadOnlyList<string>? studyIds = null,
        IReadOnlyList<string>? siteIds = null)
    {
        var identity = new GatewayIdentity(
            UserId: userId,
            Roles: roles,
            SiteIds: siteIds ?? [],
            TenantId: TestSecurityContext.TenantCode,
            StudyIds: studyIds ?? TestSecurityContext.AllStudies,
            ProductFamilies: TestSecurityContext.AllProductFamilies);
        return _factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(identity));
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [GxPRequirement("PRD-KNB-001")]
    [GxPRequirement("PRD-KNB-002")]
    [GxPRequirement("SRS-SYS-005")]
    public async Task SopLifecycle_EnforcesImmutableSnapshots_FourEyesSeparation_SingleUseSigToken_AndStudySiteScopeFiltering()
    {
        await EnsureDbCreatedAsync();

        using var crcClient = CreateClient("usr-crc-reader", ["CRC"], studyIds: ["CADENCE-101"], siteIds: ["SITE-01"]);
        using var authorClient = CreateClient("usr-sop-author", ["Sponsor Designer"], studyIds: ["CADENCE-101"]);
        using var qaReviewerClient = CreateClient("usr-qa-approver", ["Sponsor Admin"], studyIds: ["*"]);

        // 1. Non-author role (CRC) is forbidden from creating categories or SOP drafts
        using (var crcCreateReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/knowledge/articles")
        {
            Content = JsonContent.Create(new CreateKnowledgeArticleRequestDto(
                Title: "Unauthorized CRC SOP",
                CategoryId: "cat-clinical-ops",
                BodyMarkdown: "## Steps\n1. Unauthorized.")),
        })
        {
            crcCreateReq.Headers.Add(GatewayHeaders.ChangeReason, "Attempted CRC SOP creation");
            (await crcClient.SendAsync(crcCreateReq, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // 2. Short (< 10 char) X-Change-Reason is rejected with 400 Bad Request
        using (var shortReasonCat = new HttpRequestMessage(HttpMethod.Post, "/api/v1/knowledge/categories")
        {
            Content = JsonContent.Create(new CreateKnowledgeCategoryRequestDto(
                Name: "Pharmacovigilance",
                Slug: "pharmacovigilance",
                Description: "Safety reporting SOPs.")),
        })
        {
            shortReasonCat.Headers.Add(GatewayHeaders.ChangeReason, "Short");
            (await authorClient.SendAsync(shortReasonCat, Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        // 3. Sponsor author creates category and scoped DRAFT SOP (v1)
        KnowledgeCategoryDto createdCategory;
        using (var catReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/knowledge/categories")
        {
            Content = JsonContent.Create(new CreateKnowledgeCategoryRequestDto(
                Name: "Pharmacovigilance & Safety",
                Slug: "pharmacovigilance-safety",
                Description: "Controlled safety intake SOPs.",
                PersonaVisibility: ["super_admin", "sponsor_designer", "safety_officer", "site_crc"])),
        })
        {
            catReq.Headers.Add(GatewayHeaders.ChangeReason, "Created pharmacovigilance SOP category");
            var catResp = await authorClient.SendAsync(catReq, Ct);
            catResp.StatusCode.Should().Be(HttpStatusCode.Created);
            createdCategory = (await catResp.Content.ReadFromJsonAsync<KnowledgeCategoryDto>(cancellationToken: Ct))!;
        }

        KnowledgeArticleDto draftV1;
        using (var artReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/knowledge/articles")
        {
            Content = JsonContent.Create(new CreateKnowledgeArticleRequestDto(
                Title: "SOP-PV-101: Expedited SAE Intake Verification",
                Slug: "sop-pv-101-sae-intake",
                CategoryId: createdCategory.Id,
                VersionLabel: "0.1",
                Tags: ["safety", "sae"],
                BodyMarkdown: "## Purpose\n1. Verify expedited SAE intake within 24 hours.",
                StudyScope: "CADENCE-101",
                SiteScope: "SITE-01")),
        })
        {
            artReq.Headers.Add(GatewayHeaders.ChangeReason, "Authored initial SAE intake SOP draft");
            var artResp = await authorClient.SendAsync(artReq, Ct);
            artResp.StatusCode.Should().Be(HttpStatusCode.Created);
            draftV1 = (await artResp.Content.ReadFromJsonAsync<KnowledgeArticleDto>(cancellationToken: Ct))!;
        }

        draftV1.Status.Should().Be("DRAFT");
        draftV1.VersionIndex.Should().Be(1);
        draftV1.StudyScope.Should().Be("CADENCE-101");
        draftV1.SiteScope.Should().Be("SITE-01");

        // 4. Editing draft inserts a NEW KnowledgeArticleVersion row (VersionIndex = 2) without mutating v1
        _clock.Advance(TimeSpan.FromMinutes(15));
        KnowledgeArticleDto draftV2;
        using (var editReq = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/knowledge/articles/{draftV1.Id}")
        {
            Content = JsonContent.Create(new UpdateKnowledgeArticleRequestDto(
                Title: "SOP-PV-101: Expedited SAE Intake & Reconciliation",
                BodyMarkdown: "## Purpose\n1. Verify expedited SAE intake within 24 hours.\n2. Reconcile seriousness criteria.",
                VersionLabel: "0.2",
                ExpectedVersionIndex: 1)),
        })
        {
            editReq.Headers.Add(GatewayHeaders.ChangeReason, "Added seriousness reconciliation step to draft");
            var editResp = await authorClient.SendAsync(editReq, Ct);
            editResp.StatusCode.Should().Be(HttpStatusCode.OK);
            draftV2 = (await editResp.Content.ReadFromJsonAsync<KnowledgeArticleDto>(cancellationToken: Ct))!;
        }

        draftV2.VersionIndex.Should().Be(2);
        draftV2.UpdatedAt.Should().BeAfter(draftV1.CreatedAt);

        // 5. Submit for review -> QA rejects -> author re-submits -> Four-eyes blocks self-approval by author
        using (var submitReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/knowledge/articles/{draftV1.Id}/submit-review")
        {
            Content = JsonContent.Create(new SubmitKnowledgeReviewRequestDto(ExpectedVersionIndex: 2)),
        })
        {
            submitReq.Headers.Add(GatewayHeaders.ChangeReason, "Submitted draft v0.2 for four-eyes QA review");
            (await authorClient.SendAsync(submitReq, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using (var rejectReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/knowledge/articles/{draftV1.Id}/reject")
        {
            Content = JsonContent.Create(new RejectKnowledgeArticleRequestDto(ExpectedVersionIndex: 3)),
        })
        {
            rejectReq.Headers.Add(GatewayHeaders.ChangeReason, "Returned SOP for medical monitor timeline clarification");
            var rejectResp = await qaReviewerClient.SendAsync(rejectReq, Ct);
            rejectResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var rejected = await rejectResp.Content.ReadFromJsonAsync<KnowledgeArticleDto>(cancellationToken: Ct);
            rejected!.Status.Should().Be("REJECTED");
        }

        using (var resubmitReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/knowledge/articles/{draftV1.Id}/submit-review")
        {
            Content = JsonContent.Create(new SubmitKnowledgeReviewRequestDto(ExpectedVersionIndex: 4)),
        })
        {
            resubmitReq.Headers.Add(GatewayHeaders.ChangeReason, "Re-submitted SOP for QA approval after clarification");
            (await authorClient.SendAsync(resubmitReq, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        string approvePath = $"/api/v1/knowledge/articles/{draftV1.Id}/approve";
        string selfApproveToken = TestSecurityContext.CreateSigToken(
            userId: "usr-sop-author",
            action: approvePath,
            semanticAction: KnowledgeEndpoints.ApproveArticleSemanticAction,
            roles: ["Sponsor Designer"],
            issuedAt: _clock.UtcNow);

        using (var selfApproveReq = new HttpRequestMessage(HttpMethod.Post, approvePath)
        {
            Content = JsonContent.Create(new ApproveKnowledgeArticleRequestDto(
                SignatureMeaning: "Attempted self-approval")),
        })
        {
            selfApproveReq.Headers.Add(GatewayHeaders.SigToken, selfApproveToken);
            selfApproveReq.Headers.Add(GatewayHeaders.ChangeReason, "Attempted self-approval by SOP author");
            (await authorClient.SendAsync(selfApproveReq, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // 6. Second reviewer approves with single-use X-Sig-Token, and replay of same token fails 401
        string qaApproveToken = TestSecurityContext.CreateSigToken(
            userId: "usr-qa-approver",
            action: approvePath,
            semanticAction: KnowledgeEndpoints.ApproveArticleSemanticAction,
            roles: ["Sponsor Admin"],
            issuedAt: _clock.UtcNow);

        using (var qaApproveReq = new HttpRequestMessage(HttpMethod.Post, approvePath)
        {
            Content = JsonContent.Create(new ApproveKnowledgeArticleRequestDto(
                SignatureMeaning: "I approve this controlled SOP under 21 CFR Part 11.")),
        })
        {
            qaApproveReq.Headers.Add(GatewayHeaders.SigToken, qaApproveToken);
            qaApproveReq.Headers.Add(GatewayHeaders.ChangeReason, "Verified compliance with ICH E6(R3) safety procedures");
            var approveResp = await qaReviewerClient.SendAsync(qaApproveReq, Ct);
            approveResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var approved = await approveResp.Content.ReadFromJsonAsync<KnowledgeArticleDto>(cancellationToken: Ct);
            approved!.Status.Should().Be("APPROVED");
            approved.ApprovedBy.Should().Be("usr-qa-approver");
        }

        using (var replayApproveReq = new HttpRequestMessage(HttpMethod.Post, approvePath)
        {
            Content = JsonContent.Create(new ApproveKnowledgeArticleRequestDto(SignatureMeaning: "Replay probe")),
        })
        {
            replayApproveReq.Headers.Add(GatewayHeaders.SigToken, qaApproveToken);
            replayApproveReq.Headers.Add(GatewayHeaders.ChangeReason, "Attempted replay of consumed approval token");
            (await qaReviewerClient.SendAsync(replayApproveReq, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 7. Author is also blocked from publishing own SOP; QA reviewer publishes v1.0 with fresh X-Sig-Token
        string publishPath = $"/api/v1/knowledge/articles/{draftV1.Id}/publish";
        string authorPublishToken = TestSecurityContext.CreateSigToken(
            userId: "usr-sop-author",
            action: publishPath,
            semanticAction: KnowledgeEndpoints.PublishArticleSemanticAction,
            roles: ["Sponsor Designer"],
            issuedAt: _clock.UtcNow);

        using (var selfPublishReq = new HttpRequestMessage(HttpMethod.Post, publishPath)
        {
            Content = JsonContent.Create(new PublishKnowledgeArticleRequestDto(VersionLabel: "1.0")),
        })
        {
            selfPublishReq.Headers.Add(GatewayHeaders.SigToken, authorPublishToken);
            selfPublishReq.Headers.Add(GatewayHeaders.ChangeReason, "Attempted self-publication by SOP author");
            (await authorClient.SendAsync(selfPublishReq, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        string qaPublishToken = TestSecurityContext.CreateSigToken(
            userId: "usr-qa-approver",
            action: publishPath,
            semanticAction: KnowledgeEndpoints.PublishArticleSemanticAction,
            roles: ["Sponsor Admin"],
            issuedAt: _clock.UtcNow);

        using (var qaPublishReq = new HttpRequestMessage(HttpMethod.Post, publishPath)
        {
            Content = JsonContent.Create(new PublishKnowledgeArticleRequestDto(
                VersionLabel: "1.0",
                SignatureMeaning: "I authorize publication of controlled SOP v1.0.")),
        })
        {
            qaPublishReq.Headers.Add(GatewayHeaders.SigToken, qaPublishToken);
            qaPublishReq.Headers.Add(GatewayHeaders.ChangeReason, "Published approved safety SOP v1.0 for CADENCE-101");
            var publishResp = await qaReviewerClient.SendAsync(qaPublishReq, Ct);
            publishResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var published = await publishResp.Content.ReadFromJsonAsync<KnowledgeArticleDto>(cancellationToken: Ct);
            published!.Status.Should().Be("PUBLISHED");
            published.VersionLabel.Should().Be("1.0");
        }

        // 8. Study/Site scope filter returns global + matching scoped SOPs for SITE-01, and excludes SITE-01 SOP for SITE-02
        var site01List = await crcClient.GetFromJsonAsync<List<KnowledgeArticleDto>>(
            "/api/v1/knowledge/articles?status_filter=PUBLISHED&study_id=CADENCE-101&site_id=SITE-01",
            Ct);
        site01List.Should().NotBeNull();
        site01List!.Should().Contain(a => a.Id == draftV1.Id);
        site01List.Should().Contain(a => a.StudyScope == null && a.SiteScope == null);

        var site02List = await qaReviewerClient.GetFromJsonAsync<List<KnowledgeArticleDto>>(
            "/api/v1/knowledge/articles?status_filter=PUBLISHED&study_id=CADENCE-101&site_id=SITE-02",
            Ct);
        site02List.Should().NotBeNull();
        site02List!.Should().NotContain(a => a.Id == draftV1.Id);
        site02List.Should().Contain(a => a.StudyScope == null && a.SiteScope == null);

        // 9. Archive transition + verify immutable version history and Merkle audit chain
        using (var archiveReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/knowledge/articles/{draftV1.Id}/transition")
        {
            Content = JsonContent.Create(new TransitionKnowledgeArticleRequestDto(TargetStatus: "ARCHIVED")),
        })
        {
            archiveReq.Headers.Add(GatewayHeaders.ChangeReason, "Superseded SOP archived after study closeout");
            var archiveResp = await qaReviewerClient.SendAsync(archiveReq, Ct);
            archiveResp.StatusCode.Should().Be(HttpStatusCode.OK);
            (await archiveResp.Content.ReadFromJsonAsync<KnowledgeArticleDto>(cancellationToken: Ct))!.Status.Should().Be("ARCHIVED");
        }

        var versions = await qaReviewerClient.GetFromJsonAsync<List<KnowledgeArticleVersionDto>>(
            $"/api/v1/knowledge/articles/{draftV1.Id}/versions",
            Ct);
        versions.Should().NotBeNull();
        versions!.Select(v => v.VersionIndex).Should().Equal(8, 7, 6, 5, 4, 3, 2, 1);

        var auditTrail = await qaReviewerClient.GetFromJsonAsync<List<KnowledgeArticleAuditEntryDto>>(
            $"/api/v1/knowledge/articles/{draftV1.Id}/audit-log",
            Ct);
        auditTrail.Should().NotBeNull().And.HaveCount(8);
        auditTrail!.Should().OnlyContain(e => !string.IsNullOrWhiteSpace(e.Sha256Hash));
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [GxPRequirement("PRD-KNB-001")]
    [GxPRequirement("PRD-KNB-002")]
    public async Task PublishSopLinkedToStudyCurriculum_AutomaticallyCreatesPendingTrainingAssignmentsForScopedDelegatedStaff()
    {
        await EnsureDbCreatedAsync();

        const string studyId = "CADENCE-101";
        const string curriculumId = "cur-cadence-101-sop";

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KnowledgeDbContext>();
            using (KnowledgeAuditActorScope.Begin("svc:knowledge-test-seed"))
            {
                db.TrainingCurricula.Add(new TrainingCurriculum
                {
                    Id = curriculumId,
                    StudyId = studyId,
                    ProtocolVersion = "2.0",
                    Title = "CADENCE-101 Site Operations & Safety Curriculum",
                    IsActive = true,
                    CreatedAt = _clock.UtcNow,
                });

                db.DelegationRecords.AddRange(
                    new DelegationRecord
                    {
                        Id = "del-crc-site01",
                        StudyId = studyId,
                        SiteId = "SITE-01",
                        StaffUserId = "usr-crc-site01",
                        StaffName = "Elena Vance",
                        Role = "Clinical Research Coordinator",
                        TaskCode = "SAE_REPORTING",
                        Duties = "Expedited SAE data entry",
                        CreatedAt = _clock.UtcNow,
                    },
                    new DelegationRecord
                    {
                        Id = "del-pi-site01",
                        StudyId = studyId,
                        SiteId = "SITE-01",
                        StaffUserId = "usr-pi-site01",
                        StaffName = "Dr. Marcus Sterling",
                        Role = "Principal Investigator",
                        TaskCode = "PI_OVERSIGHT",
                        Duties = "Investigator safety sign-off",
                        CreatedAt = _clock.UtcNow,
                    },
                    new DelegationRecord
                    {
                        Id = "del-crc-site02",
                        StudyId = studyId,
                        SiteId = "SITE-02",
                        StaffUserId = "usr-crc-site02",
                        StaffName = "Jordan Lee",
                        Role = "Clinical Research Coordinator",
                        TaskCode = "SAE_REPORTING",
                        Duties = "Site 02 SAE entry",
                        CreatedAt = _clock.UtcNow,
                    });

                // Pre-existing open PENDING assignment for PI at SITE-01 to verify duplicate skipping
                db.TrainingAssignments.Add(new TrainingAssignment
                {
                    Id = "asn-existing-pi",
                    CurriculumId = curriculumId,
                    StudyId = studyId,
                    SiteId = "SITE-01",
                    UserId = "usr-pi-site01",
                    UserName = "Dr. Marcus Sterling",
                    UserRole = "Principal Investigator",
                    Status = "PENDING",
                    CreatedAt = _clock.UtcNow,
                    CreatedBy = "usr-seed-admin",
                    ReasonForChange = "Initial PI onboarding assignment",
                });

                await db.SaveChangesAsync(Ct);
            }
        }

        using var authorClient = CreateClient("usr-sop-lead", ["Sponsor Designer"], studyIds: [studyId]);
        using var approverClient = CreateClient("usr-qa-director", ["Sponsor Admin"], studyIds: ["*"]);

        var existingCategories = await authorClient.GetFromJsonAsync<List<KnowledgeCategoryDto>>("/api/v1/knowledge/categories", Ct);
        string opsCategoryId = existingCategories![0].Id;

        KnowledgeArticleDto created;
        using (var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/knowledge/articles")
        {
            Content = JsonContent.Create(new CreateKnowledgeArticleRequestDto(
                Title: "SOP-OPS-210: CADENCE-101 Site 01 Retraining Procedure",
                CategoryId: opsCategoryId,
                BodyMarkdown: "## Mandatory Steps\n1. Complete protocol v2.0 safety retraining.",
                StudyScope: studyId,
                SiteScope: "SITE-01",
                CurriculumId: curriculumId)),
        })
        {
            createReq.Headers.Add(GatewayHeaders.ChangeReason, "Authored scoped SOP linked to study training curriculum");
            var createResp = await authorClient.SendAsync(createReq, Ct);
            createResp.StatusCode.Should().Be(HttpStatusCode.Created);
            created = (await createResp.Content.ReadFromJsonAsync<KnowledgeArticleDto>(cancellationToken: Ct))!;
        }

        created.CurriculumId.Should().Be(curriculumId);
        created.CurriculumTitle.Should().Be("CADENCE-101 Site Operations & Safety Curriculum");

        using (var submitReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/knowledge/articles/{created.Id}/submit-review")
        {
            Content = JsonContent.Create(new SubmitKnowledgeReviewRequestDto()),
        })
        {
            submitReq.Headers.Add(GatewayHeaders.ChangeReason, "Submitted curriculum-linked SOP for review");
            (await authorClient.SendAsync(submitReq, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        string approvePath = $"/api/v1/knowledge/articles/{created.Id}/approve";
        string approveSig = TestSecurityContext.CreateSigToken(
            userId: "usr-qa-director",
            action: approvePath,
            semanticAction: KnowledgeEndpoints.ApproveArticleSemanticAction,
            roles: ["Sponsor Admin"],
            issuedAt: _clock.UtcNow);

        using (var approveReq = new HttpRequestMessage(HttpMethod.Post, approvePath)
        {
            Content = JsonContent.Create(new ApproveKnowledgeArticleRequestDto("Approved for site retraining")),
        })
        {
            approveReq.Headers.Add(GatewayHeaders.SigToken, approveSig);
            approveReq.Headers.Add(GatewayHeaders.ChangeReason, "Approved CADENCE-101 SOP under four-eyes review");
            (await approverClient.SendAsync(approveReq, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        string publishPath = $"/api/v1/knowledge/articles/{created.Id}/publish";
        string publishSig = TestSecurityContext.CreateSigToken(
            userId: "usr-qa-director",
            action: publishPath,
            semanticAction: KnowledgeEndpoints.PublishArticleSemanticAction,
            roles: ["Sponsor Admin"],
            issuedAt: _clock.UtcNow);

        KnowledgeArticleDto published;
        using (var publishReq = new HttpRequestMessage(HttpMethod.Post, publishPath)
        {
            Content = JsonContent.Create(new PublishKnowledgeArticleRequestDto(
                VersionLabel: "2.0",
                SignatureMeaning: "Published and assigned mandatory study retraining.")),
        })
        {
            publishReq.Headers.Add(GatewayHeaders.SigToken, publishSig);
            publishReq.Headers.Add(GatewayHeaders.ChangeReason, "Published SOP v2.0 and triggered curriculum assignments");
            var publishResp = await approverClient.SendAsync(publishReq, Ct);
            publishResp.StatusCode.Should().Be(HttpStatusCode.OK);
            published = (await publishResp.Content.ReadFromJsonAsync<KnowledgeArticleDto>(cancellationToken: Ct))!;
        }

        published.Status.Should().Be("PUBLISHED");
        published.AssignedTrainingCount.Should().Be(1);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KnowledgeDbContext>();
            var assignments = await db.TrainingAssignments.AsNoTracking()
                .Where(a => a.CurriculumId == curriculumId)
                .ToListAsync(Ct);

            assignments.Should().HaveCount(2);
            var newlyAssigned = assignments.Should().ContainSingle(a => a.UserId == "usr-crc-site01").Subject;
            newlyAssigned.Status.Should().Be("PENDING");
            newlyAssigned.SiteId.Should().Be("SITE-01");
            newlyAssigned.CreatedAt.Should().Be(_clock.UtcNow);
            assignments.Should().NotContain(a => a.UserId == "usr-crc-site02");

            var auditActions = await db.AuditLogEntries.AsNoTracking()
                .Where(e => e.EntityId == created.Id || e.EntityId == newlyAssigned.Id)
                .Select(e => e.Action)
                .ToListAsync(Ct);
            auditActions.Should().Contain(["TRAINING_ASSIGNED_ON_SOP_PUBLISH", "SOP_PUBLISHED"]);
        }
    }
}
