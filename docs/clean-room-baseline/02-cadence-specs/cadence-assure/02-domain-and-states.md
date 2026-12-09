# Domain and states

## Conceptual information model

| Concept | Type, ownership and cardinality | Invariant |
| --- | --- | --- |
| Tenant and scope | Every protected record belongs to exactly one tenant. Monitoring records belong to one study and may reference one site or analysis group. QMS and assurance records belong to one authorized process or system scope. | Identity and relationships resolve inside approved scope. Local labels alone cannot establish equivalence. |
| Indicator policy | A study owns zero or more indicators. One policy revision defines a qualifying measure, denominator, exposure unit, cohort, grouping, method, cut points and support rules. | Method scale, precision and thresholds remain together. A cohort is eligible membership; an unavailable observation has its own state. |
| Monitoring run and result | One run binds one cutoff, one input and mapping snapshot, and one approved policy set. It yields zero or more attributable results keyed by indicator, scope, group and optional stratum. | Effective cutoff and revision are distinct. Result stores measure, support, score and assessability as applicable. A site signal and a study tolerance departure have separate meanings and decision owners. |
| Controlled document and edition | One logical document has one or more editions owned by a process. One edition carries each independent review and release decision. | Under the approved effective-use policy at most one edition is applicable for the same scope and effective time. Prior approved editions remain retrievable under retention. |
| Quality record and amendment | One logical record has one or more immutable accepted revisions. A material replacement has a predecessor relationship and its own authority disposition. | Prior content, reason, actor and transition dates remain reconstructable. Custody holds govern disposition. |
| Quality case and action | One scoped nonconformity, audit finding or assurance issue can have zero or more actions. Every assigned action has one accountable owner. | Implementation verification, effectiveness review and closure identify distinct decisions where required. A containment action can precede investigation. |
| Intended use and process risk | A system has one or more intended uses, each with revision-bound classifications. One use revision may have multiple assessed failure modes and control references. | Quality impact and assessment rationale refer to the specific use. Process risk is separate from site signal severity and device residual-risk acceptance. |
| Activity, attempt and objective evidence | One planned activity can have multiple attempts. An evidence binding relates an evidence item to a specific attempt, use revision, claim and execution context. | Failed, skipped, absent and disputed outcomes remain distinguishable. A later pass retains predecessor attempts. |
| Disposition | A qualified reviewer owns a decision tied to the exact assessed or released revision. | A release gate reads the frozen verification basis. A separately approved residual-risk decision carries the scoped rationale and supporting evidence. |

## Lifecycles

```mermaid
stateDiagram-v2
  [*] --> Prepared
  Prepared --> Published: reconciled result set
  Prepared --> Failed: rejected or timed out
  Published --> Superseded: accepted successor

  [*] --> Draft
  Draft --> Reviewed: independent review
  Reviewed --> Released: authorized release
  Released --> Archived: retirement or supersession

  [*] --> Open
  Open --> Implemented: action verified
  Implemented --> Closed: effectiveness accepted
  Implemented --> Open: reassessment required

  [*] --> Planned
  Planned --> Evaluated: evidence assessed
  Evaluated --> Held: blocking prerequisite
  Held --> Evaluated: linked corrective attempt
  Evaluated --> Approved: authorized disposition
```

| Lifecycle | Transition guard | Terminal or continuing custody |
| --- | --- | --- |
| Monitoring | Approve only a reconciled result revision. A competing successor needs explicit supersession resolution. | Failed and superseded runs retain their evidence and reason. Published results can be selected by pinned revision. |
| Controlled documents | Independent review precedes release. Training impact and effective use follow approved policy. | Archived editions remain historical evidence. Final rejection, withdrawal and resubmission require ASSU-AMB-709. |
| Corrective action | Verify implementation before judging effectiveness. Close only with evidence and qualified authority. | Closed cases retain dated closure. Failed or inconclusive review keeps closure pending under ASSU-AMB-711. |
| Assurance | Verify matched evidence and required activities for the exact use revision. Hold high-risk release while a required outcome is unsatisfied. | Approved disposition is version-bound. Change creates a reassessment candidate with explicit carry-forward review under ASSU-AMB-718. |
