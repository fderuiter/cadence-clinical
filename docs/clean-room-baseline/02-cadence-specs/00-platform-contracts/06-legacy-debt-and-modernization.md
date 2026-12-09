# Modernization and decisions

The shared contracts carry general adoption gaps. Product-specific legacy behaviors remain with their owning specifications.

| Priority | Gap | Acceptance boundary |
| --- | --- | --- |
| Must | Deferred and indirect disclosure control | PLAT-FEAT-702 and PLAT-FEAT-704 exercised on all exposed paths |
| Must | Regulated evidence and telemetry export | Applicability and retention decided under PLAT-AMB-703 and sensitive-value tests pass under PLAT-FEAT-707 |
| Must | Accessible critical shared workflows | Applicable criteria and supported locale matrix accepted under PLAT-AMB-708 |
| Should | Common exchange profiles and compatible rollout | PLAT-AMB-705 disposition plus successful positive and negative conformance tests |
| Should | Declared delivery and recovery windows | PLAT-AMB-706 disposition and repeatable acknowledgement-loss exercise |

| Decision | Owner | Options and operational consequence | Verification and status |
| --- | --- | --- | --- |
| PLAT-ADR-701 | Identity owner | Resolved. Enforce current authority and the one-second bound in PLAT-FEAT-701. | Race direct, deferred and refresh decisions after revocation. |
| PLAT-ADR-702 | Event platform owner | Resolved. Adopt PLAT-FEAT-706 timing and declare subscription order. | Verify timeout, bounded retries, gap and replay. |
| PLAT-ADR-703 | Interoperability owner | Reject lossy conversions or permit specifically approved losses disclosed to the authorized caller. The latter requires an accepted mapping and review evidence. | Round trip clinical values and inspect loss diagnostics. Proposed under PLAT-AMB-705. |
