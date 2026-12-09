# Context and scope

Folio maintains the clinical capture record from screening and visit planning through review, amendment and authorized exchange. A site needs to know which data are due and whether a submission was accepted. Reviewers need to trace each decision to the data they reviewed. Data managers need reproducible scoped extracts and reconciliation of interrupted processing.

| Actor | Trust and authority | Blinding sensitivity |
| --- | --- | --- |
| Site staff | Authenticated and delegated by site and action. Record screening, visits, forms and responses. | See only assigned participant data and masked form content permitted by the study. |
| Study designer or administrator | Privileged for specified study configuration or grants. | Configuration authority does not convey participant or unblinded access. |
| Monitor or data manager | Authenticated and separately granted oversight, query, verification, closure, or exchange powers. | Worklists, counts, history and derivatives inherit disclosure restrictions. |
| Investigator | Individually authenticated with explicit authority to attest within a study scope. | Attestation covers only the eligible record displayed to the signer. |
| Participant | Subject of the clinical record. Direct self-entry is an open scope question. | Linkage to identifying data requires separate authority. |
| Exchange service or operator | Machine or human identity with a narrow operation grant. | No clinical disclosure via readiness, diagnostics or transport metadata. |

```mermaid
C4Context
    title Folio external context
    Person(site, "Site staff", "Capture, visits and responses")
    Person(review, "Reviewers and investigators", "Discrepancies, verification and attestation")
    Person(design, "Study administration", "Capture policy and scope")
    System(folio, "Folio", "Study capture and controlled clinical lifecycle")
    System_Ext(platform, "Cadence shared services", "Identity, scope, audit, signing and notices")
    System_Ext(exchange, "Authorized exchange counterpart", "Study and clinical data exchange")
    Rel(site, folio, "Scoped entries, corrections and outcomes")
    Rel(review, folio, "Versioned evidence and decisions")
    Rel(design, folio, "Scoped grants and approved definitions")
    Rel(folio, platform, "Authority, regulated events and notice requests")
    Rel(folio, exchange, "Qualified packages and acknowledgements")
```

The clinical capture definition is Folio's version binding for interpretation of a record. The authoritative shared study model and interoperability ownership are pending. Source systems remain authoritative for original measurements they supply. Separate shared-service decisions and deployment applicability appear in the ambiguity register.
