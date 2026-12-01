using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.WorkQueues;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Simulation;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Cadence.Kernel.Host.Onboarding;

public sealed partial class TrialOnboardingService
{
    private static readonly string[] OnboardingOperatorCapabilities =
    [
        "organization.register",
        "site.register",
        "person.register",
        "tenant.enroll_member",
        "subscription.provision",
        "work_queue.define",
    ];

    private static readonly string[] SponsorAdminCapabilities =
    [
        "organization.register",
        "person.register",
        "tenant.enroll_member",
        "role.define",
        "grant.issue",
        "grant.delegate",
        "grant.revoke",
        "study.register",
        "site.register",
        "study_site.link",
        "study_site.activate",
        "participant.register",
        "participant.screen",
        "enrollment.change_status",
        "participant.withdraw",
        "observation.record",
        "observation.correct",
        "observation.verify",
        "observation.review",
        "observation.query",
        "observation.query.answer",
        "assertion.retract",
        "lock.release",
        "collection.open",
        "collection.record",
        "collection.record_unasked",
        "collection.sign",
        "attestation.sign",
        "code_system.register",
        "code_system.import_version",
        "concept.define",
        "concept.revise",
        "artifact.register",
        "artifact.add_version",
        "effectivity.declare",
        "effectivity.change_status",
        "subscription.switch_tier",
        "execution.query.raise",
        "execution.query.answer",
        "execution.query.manage",
        "library_item.draft",
        "library_item.approve",
        "library_item.deprecate",
        "standard.register",
        "standard.approve",
        "study.declare_standards",
        "validation_run.record",
        "validation_finding.investigate",
        "validation_finding.classify",
        "validation_finding.accept",
        "validation_finding.explain",
        "validation_finding.reopen",
        "work_queue.define",
        "proposal.approve",
        "proposal.reject",
        "simulation.run",
        "study.export",
        "enrollment.export",
        "simulation.save_report",
    ];

    private static readonly string[] SponsorDesignerCapabilities =
    [
        "study.register",
        "protocol.draft",
        "protocol.revise_draft",
        "protocol.submit_for_review",
        "protocol.return_to_draft",
        "protocol.approve",
        "protocol.withdraw",
        "protocol.amend",
        "simulation.run",
        "artifact.register",
        "artifact.add_version",
        "effectivity.declare",
        "effectivity.change_status",
        "code_system.register",
        "code_system.import_version",
        "concept.define",
        "concept.revise",
        "library_item.draft",
        "library_item.approve",
        "standard.register",
        "standard.approve",
        "study.declare_standards",
        "validation_run.record",
        "attestation.sign",
        "simulation.save_report",
    ];

    private static readonly string[] SiteInvestigatorCapabilities =
    [
        "participant.register",
        "participant.screen",
        "enrollment.change_status",
        "participant.withdraw",
        "observation.record",
        "observation.correct",
        "collection.open",
        "collection.record",
        "collection.sign",
        "attestation.sign",
        "execution.query.answer",
        "enrollment.export",
    ];

    private static readonly string[] TrialDataManagerCapabilities =
    [
        "study.declare_standards", "validation_run.record",
        "validation_finding.investigate", "validation_finding.classify", "validation_finding.accept", "validation_finding.reopen",
        "lock.apply", "attestation.sign",
        "observation.verify", "observation.review", "assertion.retract", "collection.record_unasked",
        "execution.query.raise", "execution.query.manage",
        "artifact.register", "artifact.add_version", "effectivity.declare", "effectivity.change_status",
        "site.register", "study_site.link", "study_site.activate",
        "proposal.approve", "proposal.reject",
        "simulation.run",
        "study.export", "enrollment.export",
    ];

    private static readonly (string Consumer, string RoleCode, string Name, string[] Capabilities)[] ModuleServiceAccounts =
    [
        ("execution-forms", "TRIAL_EXECUTION_FORMS", "Execution forms consumer", ["execution.form.open", "participant.register"]),
        ("execution-queries", "TRIAL_EXECUTION_QUERIES", "Execution queries consumer", ["observation.query", "observation.query.answer", "assertion.retract"]),
        ("execution-edit-checks", "TRIAL_EXECUTION_EDIT_CHECKS", "Execution edit checks consumer", ["validation_run.record", "collection.record_unasked", "execution.query.raise", "execution.query.manage"]),
        ("execution-query-sla", "TRIAL_EXECUTION_QUERY_SLA", "Execution query SLA scheduler", ["execution.query.manage"]),
        ("execution-sdv-alerts", "TRIAL_EXECUTION_SDV_ALERTS", "Execution SDV alerts consumer", ["execution.query.manage"]),
    ];
}
