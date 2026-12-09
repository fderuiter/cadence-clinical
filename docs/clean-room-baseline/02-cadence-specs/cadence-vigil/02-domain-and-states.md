# Domain and states

| Preferred term | Cardinality and semantics | Owning context |
| --- | --- | --- |
| Case | One active selection with one current structured report. Scope binds access to the containing tenant and any applicable study, sponsor or site under approved policy. | Case records |
| Report | Patient and sender sections with optional narrative and repeatable sources, reactions, products, tests and exposures. Shared report identifiers have distinct roles. | Case records |
| Report chronology | Initial receipt, latest information and clinical dates each have independent meaning. Compare supplied precision within equivalent date semantics. | Case records |
| Correction metadata | Optional designation and reason associated with a report. Amendment and nullification workflow authority is open. | Case records |
| Product–reaction association | A relation between two entries in the same case. Within explicit validation each pair occurs at most once. | Validation and terminology |
| Coded value | A vocabulary value with release where applicable. Missingness may have its own allowed reason. | Validation and terminology |
| Exchange document | Local representation of one report. Document identity, report identity and receiver delivery identity are independently meaningful. | Safety reporting |
| Disclosure candidate | One rendered synthetic artifact with dispositions tied to reviewed content. Release approval is bound to the candidate digest. | Safety reporting |
| Candidate pair | Two distinct supplied synthetic report identities. For identities $a$ and $b$, $K(a,b)=K(b,a)$ with $a\ne b$. Pair decision and report lifecycle are independent. | Duplicate review |
| Mutation activity | Per successful mutation actor attribution and operation time. Regulated record history dependencies remain open. | Accountability |

```mermaid
stateDiagram-v2
  [*] --> Editable
  Editable --> Active: Accepted creation
  Active --> Active: Accepted update
  Active --> Removed: Authorized successful removal
  Removed --> [*]
```

| Transition | Guard | Outcome |
| --- | --- | --- |
| Open editable candidate | Manual intake or successful supported decode | Structured editable content |
| Create | In-scope actor and accepted input | Current report is available by case selection |
| Update | In-scope actor, existing active case and accepted input | Same selection exposes updated content |
| Remove | In-scope actor and successful removal | Terminal for active retrieval. Physical disposition and restore are open. |
| Validate or convert | In-scope actor and supplied content | Local result independent of case state |
| Clear candidate | No unresolved blocking findings | Candidate eligible for disclosure review |
| Release cleared candidate | Approval bound to current digest | Approved synthetic artifact can be issued |
| Change reviewed content | Content or finding changes | Affected dispositions become stale and revised artifact needs current approval |
