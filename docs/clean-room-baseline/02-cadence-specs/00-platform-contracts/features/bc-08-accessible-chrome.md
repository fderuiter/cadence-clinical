# bc-08 Accessible shared UI chrome

## PLAT-FEAT-708 Accessible shared UI chrome

[RECOMMENDED STANDARD] Focus restoration and localized labels have supporting observations. Full WCAG 2.2 AA and assistive-technology verification are adoption gaps under PLAT-AMB-708.

The shared accessibility owner governs common navigation, focus, dialogs, status, authentication and errors. An independent accessibility reviewer shall approve or block release against applicable WCAG criteria. Product owners supply keyboard and assistive-technology evidence from complete critical workflows and supported locales. Only the accessibility owner may record the basis of an inapplicable criterion. An in-scope failure blocks approval.

### Requirements

1. Shared chrome shall conform to all applicable WCAG 2.2 A and AA criteria.
2. Shared chrome shall expose every action to keyboard-only operation in a meaningful focus order.
3. Shared chrome shall keep keyboard focus visible and unobscured.
4. Shared chrome shall restore focus to the initiating control or a meaningful replacement after a dialog closes.
5. Shared chrome shall retain content and function at 200% text resize.
6. Shared chrome shall retain content and function under WCAG text-spacing overrides.
7. Shared chrome shall reflow at 320 CSS pixels subject to applicable criterion exceptions.
8. Shared chrome shall render labels, dates and numbers using the selected supported locale.
9. Shared chrome shall preserve reading and interaction order in supported right-to-left locales.

### Acceptance criteria

```gherkin
Feature: Accessible shared UI chrome

Scenario: Keyboard and assistive-technology workflow
  Given a keyboard-only user with an assistive technology
  When the user navigates, opens and closes a dialog and submits an invalid form
  Then focus remains visible, returns predictably and the error is announced

Scenario: Zoom, reflow and spacing
  Given representative screens with long labels
  When the reviewer applies 200 percent text sizing, 320 CSS pixel reflow and text-spacing overrides in their applicable tests
  Then navigation and actions remain available without clipped content

Scenario: Localized chrome
  Given a supported locale with expanding labels or right-to-left direction
  When the user switches locale
  Then common actions keep their meaning and reading order, and date and number formats use the selected locale

Scenario: An applicable focus failure blocks release
  Given an independent reviewer finds a fixed banner obscures keyboard focus in regulated signing
  When the product owner requests release approval without a passing retest
  Then the reviewer records the failed criterion and release remains blocked
```
