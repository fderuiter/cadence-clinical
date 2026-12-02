# Deterministic clinical seed builders

Use synthetic, version-controlled JSON and USDM as source inputs. Reference the
fixture version in each test or demonstration. Record the USDM schema version,
stable identifiers, fixed timestamps and explicit reference-data versions.

- Keep reusable frontend scenarios in [demo fixtures](../../packages/demo-fixtures/)
  and validate protocol documents against the supported
  [USDM schemas](../../packages/usdm-schemas/).
- Use builder inputs and a fixed seed or explicit identifier sequence. Sort
  output deterministically and keep time supplied by the test clock. Use the
  same input to reproduce the same logical records and serialized JSON.
- Load records through the owning command path or the existing Cadence CLI
  seed entry point, `pnpm cadence migrations seed <module>`. Verify a second
  run produces the same data or reconciles to the existing records.
- Include only synthetic clinical data. Exercise tenant/site scopes,
  amendment and consent revisions, and masking with separate fixture actors.
- The unit test `BaselineRatchetServiceTests.IsRatchetBaseline_FindsTheBaselineFiles`
  uses `.cadence/snapshots/baseline-test.tar.gz` as a negative filename
  classifier example. It accepts a string and requires no file.
