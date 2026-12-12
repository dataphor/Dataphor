description: Three of the four small Python helper programs in this repository have unit tests that nothing runs automatically, so a change that breaks one of those helpers is only discovered the next time a person happens to use it.
architecture: docs/modernization-plan.md#ws1-build-and-workspace
files: .github/workflows/docs.yml, .github/workflows/build.yml, tools/coverage-report/test_coverage_report.py, tools/docs-link-check/test_check_links.py, tools/docs-convert/test_convert.py, tools/docs-size-check/test_check_size.py
difficulty: easy
tradeoffs: Nothing here ships to a user and every one of these helpers is run by hand, so a break announces itself the next time someone runs it; a maintainer may reasonably say a workflow step to guard four developer scripts is not worth the minute it adds to every push.
----
## What is missing

Four small standard-library Python programs under `tools/` have a unit-test file beside them. Re-checked 2026-11-30: `tools/docs-convert/` has since been deleted along with the sources it converted, exactly as the last section predicted, and `tools/docs-migration-notes/` has arrived with tests of its own - so the count is unchanged and the folders are not.

| Tool | Its tests | Run automatically today |
|---|---|---|
| `tools/docs-size-check/` | `test_check_size.py` | yes, by `.github/workflows/docs.yml` |
| `tools/coverage-report/` | `test_coverage_report.py` (14 cases) | no |
| `tools/docs-link-check/` | `test_check_links.py` | no |
| `tools/docs-migration-notes/` | `test_check_notes.py` | no |

The two automated-build workflows are `build.yml`, which restores, builds and tests the .NET solution and has no Python step at all, and `docs.yml`, which runs the architecture-page size check and that one checker's own tests. So three of the four test files are run only when a person remembers to, which is the state the fourth was in before `docs.yml` existed.

That is the whole finding: the guard exists, it is written, and nothing pulls the trigger.

`tools/docs-migration-notes/` is the tool beyond the four this ticket first listed - the case its last section foresaw - landed 2026-11-30 by `debt-migration-notes-look-for-column`. It brings a second instance of the same gap, one step further out: its `check_notes.py` guards the shape of `docs/migration-notes.md` itself and nothing runs **that** either, which is the gate half rather than the tests half - the distinction the last section draws between this ticket and `docs-link-check-ci`. Both halves of that tool are waiting on the same workflow step. A second reader has now met the gate half: the review of `release-checklist-and-changelog` (2026-12-01) weighed landing the step and left it here rather than pre-empting the discovery-based shape below, so [the release checklist](../../docs/contributing/release-checklist.md) step 2 tells a person to run `check_notes.py` by hand at every release. That by-hand step comes out when this lands.

## Why it is worth closing

The rule worth having is **a tool with tests beside it has those tests run on every push** - not "add the coverage tool to a list", which is how the current one-tool shape came about and how the next tool will be forgotten in turn. A step that discovers the test files rather than naming them keeps the rule true for a tool added later without anyone editing a workflow again.

Found by the review of `debt-coverage-report-zero-files`, which added three cases to `test_coverage_report.py` - a file whose 14 cases nothing gates - and then fixed a defect in the same tool that those cases, had they been running, would not have caught either, because the defect was in report prose under a non-default option. That is the honest size of the prize: these tests guard developer helpers, not the product.

## Shape of the work

Belongs in `docs.yml` rather than `build.yml`: that workflow already has the Python step, needs no .NET toolchain and is quick, while `build.yml` deliberately ignores `docs/**` and would be skipped for exactly some of the changes worth checking. Renaming the workflow is part of the decision - it would no longer be only about documentation.

Two details whoever does this will meet:

- **The path filters.** `docs.yml` triggers on `docs/**`, `tools/docs-size-check/**` and its own file. Covering the other three tools means adding their paths, and the inclusion-filter warning already written into both workflow files applies: a push touching none of the listed paths gets no run at all.
- **Discovery, not a list.** `python3 -m unittest discover` run once per tool folder, over the folders found rather than over folders spelled out, so that a fifth tool is covered the day its tests land. The tests import their module by name from the folder they sit in, so each folder is its own discovery root.

## What this ticket is not

`docs-link-check-ci`, now a ticket of its own, puts the *link checker itself* into CI - running it over `docs/` to gate the links. That is a different thing from running that checker's unit tests, and the two can land in either order. Neither one makes the other unnecessary.

One interaction to expect: `tools/docs-convert/` and its `test_convert.py` are deleted by `docs-remove-old-sources`, because the converter has nothing left to convert once the AsciiDoc and DocBook sources go. A step that **discovers** tool folders with tests, which is the shape this ticket asks for, needs no change when that happens; a hard-coded list or a path filter naming that folder would be left pointing at nothing. One more reason not to spell the folders out.

A fifth tool folder is on its way: `debt-third-party-notices-file` (WS9) adds `tools/notices-check/`, with `check_notices.py` and `test_check_notices.py` beside it, and deliberately wires **only the checker** into `.github/workflows/installer.yml` - its unit tests are left for this ticket, because a hand-written step naming that one folder is the shape this ticket exists to replace. So the count in the table above becomes five, four of them unrun, and the discovery-based step covers the new one the day it lands without an edit. The one thing that still needs a decision here is the path filter: `tools/notices-check/**` has to be inside whatever filter the step ends up under, or a push that changes only that tool runs nothing.
