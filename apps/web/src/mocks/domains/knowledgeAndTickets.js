import { DEMO_STUDY } from "demo-fixtures";
import {
  DEFAULT_CATEGORIES,
  DEFAULT_MOCK_ARTICLES,
  getFallbackContextualHelp,
} from "../../api/knowledge";
import {
  routeDemoTicketQueue,
  validateDemoTicketNoDirectPii,
} from "../../api/ticketsApi";
import { demoNowMs } from "../../utils/demoMode.js";
import { cloneJson, makeUuidFromIndex } from "./shared.js";

export function createKnowledgeAndTicketsDomain(ctx) {
  const { state, nextCounter } = ctx;

  state.knowledgeCategories = cloneJson(DEFAULT_CATEGORIES);
  state.knowledgeArticles = cloneJson(DEFAULT_MOCK_ARTICLES);
  state.tickets = [];

  function seed() {
    state.knowledgeCategories = cloneJson(DEFAULT_CATEGORIES);
    state.knowledgeArticles = cloneJson(DEFAULT_MOCK_ARTICLES);
    state.tickets = [
      {
        id: "tk-8801",
        reference: "SIM-2026-0041",
        title: "Investigational Product Cold-Chain Excursion at Site 101",
        description:
          "Cold-chain continuous temperature logger logged 9.4C during weekend storage.",
        category: "SUPPLY_EXCURSION",
        gxp_severity: "CRITICAL",
        priority: "CRITICAL",
        status: "OPEN",
        assigned_queue: "SUBJECT_MANAGEMENT_RTSM",
        assignee_role: "SUBJECT_MANAGEMENT_RTSM",
        assignee_user: null,
        reporter: "cra_monitor",
        created_by: "cra_monitor",
        study_id: DEMO_STUDY.code || "CADENCE-101",
        site_id: "SITE-101",
        subject_id: null,
        related_entity_type: "SUPPLY_KIT",
        related_entity_id: "KIT-9941",
        source_route: "/ssu",
        acknowledge_target_at: "2026-08-04T10:30:00Z",
        sla_target_at: "2026-08-06T09:30:00Z",
        sla_breached: false,
        sla_amber_warned: false,
        escalation_count: 0,
        reason_for_change: "Initial cold-chain deviation triage",
        created_at: "2026-08-04T09:30:00Z",
        version_index: 1,
      },
      {
        id: "tk-8802",
        reference: "SIM-2026-0042",
        title: "Missed Scheduled Blood Draw at Cycle 2 Day 1",
        description:
          "Subject SUBJ-8812 PK blood sample collection missed due to scheduling conflict.",
        category: "PROTOCOL_DEVIATION",
        gxp_severity: "MAJOR",
        priority: "HIGH",
        status: "IN_PROGRESS",
        assigned_queue: "DATA_CAPTURE_ECRF",
        assignee_role: "DATA_CAPTURE_ECRF",
        assignee_user: null,
        reporter: "site_crc",
        created_by: "site_crc",
        study_id: DEMO_STUDY.code || "CADENCE-101",
        site_id: "SITE-102",
        subject_id: "SUBJ-8812",
        related_entity_type: "SUBJECT",
        related_entity_id: "SUBJ-8812",
        source_route: "/ecrf",
        acknowledge_target_at: "2026-08-03T13:30:00Z",
        sla_target_at: "2026-08-05T09:30:00Z",
        sla_breached: false,
        sla_amber_warned: false,
        escalation_count: 0,
        reason_for_change: "Logged protocol window deviation",
        created_at: "2026-08-03T09:30:00Z",
        version_index: 2,
      },
    ];
  }

  const methods = {
    resolveContextualHelp(route, persona) {
      return cloneJson(getFallbackContextualHelp(route, persona));
    },

    listTickets(filters = {}) {
      let results = [...state.tickets];
      if (filters.status) {
        results = results.filter((t) => t.status === filters.status);
      }
      if (filters.category) {
        results = results.filter((t) => t.category === filters.category);
      }
      if (filters.assigned_queue) {
        results = results.filter(
          (t) => t.assigned_queue === filters.assigned_queue
        );
      }
      if (filters.study_id) {
        const requestedStudy = String(filters.study_id).trim().toUpperCase();
        const canonicalDemoStudies = new Set([
          String(DEMO_STUDY.code || "CADENCE-101")
            .trim()
            .toUpperCase(),
          "DEMO-01",
        ]);
        results = results.filter((t) => {
          const ticketStudy = String(t.study_id || "")
            .trim()
            .toUpperCase();
          if (ticketStudy === requestedStudy) return true;
          return (
            canonicalDemoStudies.has(requestedStudy) &&
            canonicalDemoStudies.has(ticketStudy)
          );
        });
      }
      if (filters.site_id) {
        results = results.filter((t) => t.site_id === filters.site_id);
      }
      if (filters.subject_id) {
        const requestedSubject = String(filters.subject_id)
          .trim()
          .toUpperCase();
        results = results.filter(
          (t) =>
            String(t.subject_id || "")
              .trim()
              .toUpperCase() === requestedSubject
        );
      }
      if (filters.search) {
        const q = String(filters.search).toLowerCase();
        results = results.filter(
          (t) =>
            String(t.title || "")
              .toLowerCase()
              .includes(q) ||
            String(t.reference || "")
              .toLowerCase()
              .includes(q)
        );
      }
      return cloneJson(results);
    },

    getTicket(ticketId) {
      const found = state.tickets.find(
        (t) => t.id === ticketId || t.reference === ticketId
      );
      return found ? cloneJson(found) : null;
    },

    createTicket(body, reasonForChange) {
      const title = String(body?.title || "").trim();
      const description = String(body?.description || "").trim();
      const reason = String(reasonForChange || "").trim();
      if (!title || !description) {
        return {
          invalid: true,
          problem: {
            title: "Invalid ticket request",
            status: 400,
            detail: "Ticket title and description are required.",
          },
        };
      }
      if (!reason) {
        return {
          invalid: true,
          problem: {
            title: "Missing X-Change-Reason",
            status: 400,
            detail: "X-Change-Reason header is required for ticket creation.",
          },
        };
      }
      const piiViolation = validateDemoTicketNoDirectPii(body || {});
      if (piiViolation) {
        return {
          invalid: true,
          problem: {
            title: "Direct participant PII is prohibited",
            status: 400,
            detail: piiViolation,
          },
        };
      }

      const idx = nextCounter();
      const nowMs = demoNowMs(idx);
      const nowIso = new Date(nowMs).toISOString();
      const year = new Date(nowMs).getUTCFullYear();
      const seq = String(idx).padStart(4, "0");
      const category = String(body?.category || "SYSTEM_SUPPORT").toUpperCase();
      const priority = String(body?.priority || "MEDIUM").toUpperCase();
      const severity = String(body?.gxp_severity || "MINOR").toUpperCase();
      const assignedQueue = routeDemoTicketQueue({
        category,
        source_route: body?.source_route,
        persona: body?.persona,
      });

      const created = {
        id: makeUuidFromIndex("00007100", idx),
        reference: `SIM-${year}-${seq}`,
        title,
        description,
        category,
        priority,
        gxp_severity: severity,
        status: "OPEN",
        assigned_queue: assignedQueue,
        assignee_role: assignedQueue,
        assignee_user: null,
        reporter: body?.persona || "usr-demo-operator",
        created_by: body?.persona || "usr-demo-operator",
        study_id: body?.study_id || null,
        site_id: body?.site_id || null,
        subject_id: body?.subject_id || null,
        related_entity_type: body?.entity_type || null,
        related_entity_id: body?.entity_id || null,
        source_route: body?.source_route || null,
        acknowledge_target_at: new Date(nowMs + 4 * 3600_000).toISOString(),
        sla_target_at: new Date(nowMs + 24 * 3600_000).toISOString(),
        sla_breached: false,
        sla_amber_warned: false,
        escalation_count: 0,
        reason_for_change: reason,
        created_at: nowIso,
        version_index: 1,
      };
      state.tickets.unshift(created);
      ctx.recordActivity(
        "tickets.created",
        "tickets",
        "ticket",
        `ticket:${created.reference}`,
        created.created_by
      );
      return { data: cloneJson(created) };
    },

    signTicket(
      ticketId,
      body,
      sigToken,
      reasonForChange,
      signerUser = "usr-demo-operator"
    ) {
      const trimmedToken = String(sigToken || "").trim();
      if (!trimmedToken) {
        return {
          status: 401,
          problem: {
            title: "Step-up signature token required",
            status: 401,
            detail:
              "X-Sig-Token header is required for 21 CFR Part 11 ticket closure sign-off.",
          },
        };
      }
      const reason = String(reasonForChange || "").trim();
      if (!reason) {
        return {
          status: 400,
          problem: {
            title: "Missing X-Change-Reason",
            status: 400,
            detail:
              "X-Change-Reason header is required to sign a support ticket.",
          },
        };
      }
      const meaning = String(body?.signature_meaning || "").trim();
      if (!meaning || meaning.length > 255) {
        return {
          status: 400,
          problem: {
            title: "Invalid signature meaning",
            status: 400,
            detail:
              "A non-empty 21 CFR Part 11 'signature_meaning' (up to 255 characters) is required.",
          },
        };
      }
      const signatureAction = String(body?.signature_action || "").trim()
        ? String(body.signature_action).trim().toUpperCase()
        : "SIGN_CLOSURE";
      if (signatureAction.length > 255) {
        return {
          status: 400,
          problem: {
            title: "Invalid signature action",
            status: 400,
            detail: "'signature_action' must not exceed 255 characters.",
          },
        };
      }
      const piiViolation = validateDemoTicketNoDirectPii({
        title: meaning,
        description: reason,
      });
      if (piiViolation) {
        return {
          status: 400,
          problem: {
            title: "Direct participant PII rejected",
            status: 400,
            detail: piiViolation,
          },
        };
      }

      const normalizedId = String(ticketId || "").trim();
      const referenceAlias =
        normalizedId === "DEV-2026-0041"
          ? "tk-8801"
          : normalizedId === "DEV-2026-0042"
            ? "tk-8802"
            : normalizedId;

      let target = state.tickets.find(
        (t) =>
          t.id === normalizedId ||
          t.reference === normalizedId ||
          t.id === referenceAlias
      );

      if (!target) {
        if (normalizedId === "tk-8804" || normalizedId === "DEV-2026-0038") {
          return {
            status: 409,
            problem: {
              title: "Ticket already signed",
              status: 409,
              detail:
                "This support ticket already carries an immutable 21 CFR Part 11 electronic signature.",
            },
          };
        }
        if (
          normalizedId === "tk-8803" ||
          normalizedId === "QRY-2026-0109" ||
          /^(sim-tkt-\d+|SIM-\d{4}-\d+)$/i.test(normalizedId)
        ) {
          const idx = nextCounter();
          const nowIso = new Date(demoNowMs(idx)).toISOString();
          const isSeedQuery =
            normalizedId === "tk-8803" || normalizedId === "QRY-2026-0109";
          target = {
            id: isSeedQuery ? "tk-8803" : normalizedId,
            reference: isSeedQuery
              ? "QRY-2026-0109"
              : normalizedId.toUpperCase().startsWith("SIM-")
                ? normalizedId.toUpperCase()
                : `SIM-2026-${String(idx).padStart(4, "0")}`,
            title: isSeedQuery
              ? "Inconsistent Diastolic BP Observation in Vital Signs Form"
              : "Simulated Demo Support Ticket",
            description: isSeedQuery
              ? "Systolic 120 recorded with Diastolic 130 mmHg. Out-of-bounds cross-field validation query."
              : "Resolved in-memory demo support ticket.",
            category: isSeedQuery ? "DATA_QUERY" : "SYSTEM_SUPPORT",
            priority: "MEDIUM",
            gxp_severity: "MINOR",
            status: "RESOLVED",
            assigned_queue: isSeedQuery
              ? "DATA_CAPTURE_ECRF"
              : "PLATFORM_ADMIN_ACCESS",
            assignee_role: isSeedQuery
              ? "DATA_CAPTURE_ECRF"
              : "PLATFORM_ADMIN_ACCESS",
            assignee_user: null,
            reporter: "usr-demo-operator",
            created_by: "usr-demo-operator",
            study_id: DEMO_STUDY.code || "CADENCE-101",
            site_id: "SITE-101",
            subject_id: isSeedQuery ? "SUBJ-8815" : null,
            related_entity_type: isSeedQuery ? "CRF_FORM" : null,
            related_entity_id: isSeedQuery ? "FORM-VS-003" : null,
            source_route: "/tickets",
            sla_breached: false,
            sla_amber_warned: false,
            escalation_count: 0,
            reason_for_change: reason,
            created_at: nowIso,
            updated_at: nowIso,
            version_index: 2,
          };
          state.tickets.unshift(target);
        }
      }

      if (!target) {
        return {
          status: 404,
          problem: {
            title: "Ticket not found",
            status: 404,
            detail: `No ticket exists for ${normalizedId}.`,
          },
        };
      }

      if (target.signature_token || target.signature_timestamp) {
        return {
          status: 409,
          problem: {
            title: "Ticket already signed",
            status: 409,
            detail:
              "This support ticket already carries an immutable 21 CFR Part 11 electronic signature.",
          },
        };
      }

      const idx = nextCounter();
      const nowIso = new Date(demoNowMs(idx)).toISOString();
      if (
        target.status !== "RESOLVED" &&
        target.status !== "CLOSED" &&
        target.gxp_severity !== "CRITICAL" &&
        target.gxp_severity !== "MAJOR"
      ) {
        target.status = "RESOLVED";
      }
      target.signature_action = signatureAction;
      target.signature_token = trimmedToken;
      target.signature_meaning = meaning;
      target.signature_timestamp = nowIso;
      target.signature_user =
        String(signerUser || "").trim() || "usr-demo-operator";
      target.reason_for_change = reason;
      target.updated_at = nowIso;
      target.version_index = Number(target.version_index || 1) + 1;

      ctx.recordActivity(
        "tickets.signed",
        "tickets",
        "ticket",
        `ticket:${target.reference || target.id}`,
        target.signature_user
      );

      return { status: 200, data: cloneJson(target) };
    },
  };

  return { seed, methods };
}
