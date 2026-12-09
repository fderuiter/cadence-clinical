# Workflows and contracts

## CORE-WF-701 Accept or amend a study

```mermaid
sequenceDiagram
  actor Author
  participant Core
  participant Validator
  Author->>Core: Scoped candidate, model and expected revision
  Core->>Validator: Exact candidate and effective rule context
  Validator-->>Core: Findings or unavailable result
  alt Authorized and acceptable
    Core->>Core: Commit revision and audit evidence atomically
    Core-->>Author: Stable study identity and revision
  else Rejected or indeterminate
    Core-->>Author: Scoped diagnostic
  end
```

CORE-FEAT-701 through CORE-FEAT-706 and CORE-FEAT-711 through CORE-FEAT-714 apply. Distinguish invalid input from a dependency timeout or unusable report. Reconcile by authorized replay identity before retrying an uncertain write. Correct a committed error with a new revision. For any regulated mutation, succeed only after atomic record and evidence commitment under PLAT-FEAT-703. Migration retains the original and records mapping loss. Standalone validation creates no record. CORE-AMB-707 owns the validation timeout.

## CORE-WF-702 Discover and review scoped records

Select the active grant and profile before resolving current or historical identity. For an exact total, $T=|\{r\mid A(r)\land Q(r)\}|$, with current authorization $A$ and primary selection $Q$. Includes do not add to primary counts. Validate filters before execution and apply deterministic order with a stable tie-breaker. Bind continuation to selection and scope, and reauthorize on use. A concurrent change requires the approved snapshot or restart rule under CORE-AMB-709. Reconcile restricted references without disclosing their existence. CORE-FEAT-707 through CORE-FEAT-710, CORE-FEAT-721 through CORE-FEAT-731 and CORE-NFR-708 apply.

## CORE-WF-703 Ingest clinical bundles

Use the effective FHIR R4 profile. For an enabled transaction, resolve temporary references, evaluate conditional match and version preconditions, then commit all entries together. For a batch, retain per-entry success or error. A conditional selector with multiple eligible matches fails. A timeout can leave a client uncertain about the outcome. Resolve by retained version or authorized conditional identity before resubmitting. Reconcile deferred entry status after interruption. CORE-FEAT-722 and CORE-FEAT-732 through CORE-FEAT-734 apply.

## CORE-WF-704 Export or retrieve clinical content

Authorize job submission, processing effects, polling and each artifact request. Return scope, state, cutoff, artifacts and permitted failures in the completed result. Verify NDJSON records against the manifest resource type and pinned profile before ingesting. Revisit the original job after a timeout. Repeated download shall cause zero duplicate accepted effects for the same version. Cancel uncompleted work and report terminal status. An attachment request separately checks parent and content access. The profile controls media, redrive, expiry and scan outcome. CORE-FEAT-735 through CORE-FEAT-741, CORE-FEAT-784 and CORE-AMB-716 and CORE-AMB-718 apply.

## CORE-WF-705 Record, deliver and reconstruct

```mermaid
sequenceDiagram
  actor Writer
  participant Core
  participant Delivery
  participant Receiver
  Writer->>Core: Authorized change
  Core->>Core: Commit regulated record and audit evidence atomically
  Core-->>Writer: Accepted version
  Core->>Delivery: Eligible committed occurrence
  Delivery->>Receiver: Scoped versioned event
  Receiver-->>Delivery: Attempt outcome
```

Bind each logical event to one scoped occurrence and version across attempts. A receiver deduplicates by agreed occurrence identity before applying effects after ambiguous acknowledgment. Retry only within approved policy. Audit reconstruction joins action evidence, versions and lineage under current authority. Verify retained history, signature linkage where applicable and export integrity. A global event order and durable terminal delivery retention await CORE-AMB-715. CORE-FEAT-742 through CORE-FEAT-748, CORE-FEAT-783 and CORE-FEAT-785 apply.

## CORE-WF-706 Admit traffic and restore service

Evaluate readiness by family against effective release, initialized state and current dependency evidence. A failed mandatory prerequisite returns an unavailable outcome before commitment. Capture backups with consistency evidence, restore in isolation, reconcile acknowledged versions and audit transitions, and fence the old writer before approved activation. Recovery and planned overlap use CORE-NFR-704 through CORE-NFR-707. Where rollback compatibility fails, retain the current authoritative state and use an approved forward correction or recovered candidate. CORE-FEAT-749 through CORE-FEAT-758 apply.

## CORE-WF-707 Qualify pinned exchange

Record the selected model, implementation profile, vocabulary and rule releases. On ambiguous code mapping retain the source coding and mapping relationship. Report unsupported profile, invalid input and indeterminate dependency outcomes separately. Verify independent valid round trips plus invalid values, mandatory element absence, prohibited data and unsupported releases. Use versioned amendment to correct accepted coded data. Deferred delivery and bulk budgets require profile-specific approval under CORE-AMB-710 and CORE-AMB-715. CORE-FEAT-711 through CORE-FEAT-719 and CORE-NFR-711 apply.

## CORE-WF-708 Compare standalone and write-path clinical validation

Start with the same candidate and FHIR base release, profile package, vocabulary dependency pins and permitted issue normalization. Compare findings by severity, code and expression when available. Record write disposition and durable state independently. Use separate fixtures for a structural failure, unknown code, dependency outage and release mismatch. A changed pin makes comparison inconclusive. Standalone assessment has zero durable clinical effects. A policy-blocked write has zero version and success-event effects. A timed-out write is reconciled through CORE-WF-703 before retry. CORE-FEAT-759 through CORE-FEAT-765 and CORE-AMB-722 govern this flow.

## CORE-WF-709 Resolve semantic evidence

Resolve the authorized release context before selecting concept, element or value meaning. Bind search order, filters, search mode and scope to continuation. At each association, retain evidence attribution and check visibility before exposing a target. Report empty, ambiguous, exceeded bound, denied and dependency unavailable under the published policy. If an alternate provider is permitted, require compatible release evidence and label the producing source. Repeated reads create zero domain changes and re-evaluate policy. CORE-AMB-725 governs request limits and differences between modes. CORE-FEAT-766 through CORE-FEAT-774 apply.

## CORE-WF-710 Distribute a versioned terminology package

```mermaid
sequenceDiagram
  actor Consumer
  participant Core
  participant Preparation
  Consumer->>Core: Authorized release selection
  Core-->>Consumer: Admitted request identity
  Core->>Preparation: Prepare exact pin
  Preparation-->>Core: Recorded preparation outcome
  Consumer->>Core: Poll or retrieve under current authority
  Core-->>Consumer: Scoped status or exact permitted artifact
```

Validate vocabulary eligibility, release availability and selection limits before admitting work. A delta binds two chronological endpoints. Recheck authority when returning status, history or artifact. An unavailable archive can prompt a separately authorized rebuild. Confirmation of a current release is a new selection. Preparation failures retain a scoped outcome and cannot publish a ready artifact. After an uncertain submission, inspect authorized history using the original request identity when available. Duplicate admission, notice timing and recovery bounds remain open under CORE-AMB-728. CORE-FEAT-775 through CORE-FEAT-782 and CORE-AMB-726 through CORE-AMB-729 apply.
