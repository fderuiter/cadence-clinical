# Context and scope

Beacon supports remote participation in a study from published entry through authorized enrollment, consent, protocol work and withdrawal. Participants need interpretable activity status and evidence of receipt. Study operations need a scoped roster, consent history and delivery outcomes. Authorized recipients need attributable answers with recruitment linkage protected independently.

| Actor or dependency | Trust and authority | Sensitive visibility |
| --- | --- | --- |
| Visitor or candidate | Public read or isolated entry context | Published materials and own screening outcome |
| Participant | Verified account and scoped membership for protected work | Own consent, assignments, progress and authorized connection status |
| Study author and publisher | Delegated edit or activation authority | Drafts and study release material |
| Enrollment administrator and staff | Assigned study and site, with action-specific grants | Roster and permitted contact information |
| Consent reviewer | Explicit study and site consent-read authority | In-scope decision history |
| Response custodian and recipient | Explicit custody or read grants | Scoped instrument responses and receipts. Linkage requires independent authorization |
| Identity and membership authorities | Verified service authority | Account or membership decision within the delegated interface |
| Delivery and connected services | Purpose-specific service authority or delegated participant grant | Minimum delivery metadata or permitted connection status |

```mermaid
flowchart LR
  P["Person · Candidate or participant"] -->|"Entry, consent and answers"| B["System · Beacon"]
  B -->|"Tasks, progress and receipts"| P
  S["Person · Delegated study staff"] -->|"Release, roster and consent operations"| B
  B -->|"Scoped reports and dispatch outcomes"| S
  I["External system · Identity authority"] <-->|"Account proof and session result"| B
  M["External system · Membership or assignment authority"] <-->|"Scoped membership and protocol work"| B
  D["External system · Notification delivery"] <-->|"Recipient routing and attempt outcome"| B
  C["External system · Clinical response custodian"] <-->|"Attributed answers and durable receipt"| B
  X["External system · Connected service"] <-->|"Delegated grant and connection status"| B
  B -->|"Authorized response subset"| R["Person or system · Response recipient"]
```

Tenant and study scope apply at each crossing. Staff operations use delegated site scope where applicable. Sponsor visibility and any blinded projections require explicit approval under BEAC-AMB-705. Identity, consent capture and regulated signing have separate authority checks. Deployment jurisdiction, intended use and applicable predicate records require assurance approval. Clinical analytics, sensor processing, population reporting, clinical alerting and data submission profiles are outside accepted scope.
