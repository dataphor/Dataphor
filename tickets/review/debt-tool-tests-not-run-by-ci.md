description: Most of the small Python helper programs in this repository had unit tests that nothing ran automatically. One automated step now finds and runs all of them on every push, and the one documentation check that was still done by hand now runs too.
architecture: docs/modernization-plan.md#ws1-build-and-workspace
files: .github/workflows/hygiene.yml, .github/workflows/docs.yml, .github/workflows/installer.yml, AGENTS.md, docs/contributing/release-checklist.md, docs/contributing/writing-docs.md, tools/docs-migration-notes/README.md, tools/docs-size-check/README.md, tools/path-hygiene-check/README.md, tools/coverage-report/test_coverage_report.py
----
# Tool tests run by discovery; the migration-notes gate is in CI

## What landed

**One *Tool unit tests* step in `.github/workflows/hygiene.yml`**, replacing the two hand-written per-tool steps. It runs `find tools -mindepth 2 -maxdepth 2 -name 'test_*.py' -printf '%h\n' | sort -u`, fails closed with a `::error::` if that finds nothing, and runs `python3 -m unittest discover -s <folder>` once per folder, accumulating `status=1` so one run reports every broken tool rather than only the first. The rule it establishes: a tool under `tools/` with a test file beside its module has those tests run on every push, with no workflow edit when a new tool lands.

`hygiene.yml` hosts it rather than `docs.yml`, which is the decision the plan ticket settled and reversed from an earlier draft: `docs.yml` triggers on an inclusion path filter, so a step there would need one filter entry per tool — the hard-coded list this step exists to delete, moved somewhere easier to forget. `hygiene.yml` has no filter at all, deliberately. The step's comment records all of that, plus why each folder is its own discovery root (every one of these test files imports its module by bare name, which needs that folder on `sys.path`) and why `find` rather than a shell glob (the glob form makes `set -e` abort at the assignment, so the step fails with no diagnostic printed).

**Removed as redundant, in the same commit:** `hygiene.yml`'s *Path hygiene checker tests* step with the `NOTE:` above it that pointed at this ticket, and `docs.yml`'s *Documentation page size checker tests* step. Neither tool's tests run twice now.

**A *Migration notes* step in `docs.yml`** running `python3 tools/docs-migration-notes/check_notes.py`, beside the page-size and link gates, with `tools/docs-migration-notes/**` added to both of that workflow's path filters so a change to the checker runs the checker. That tool's gate was the one documentation check a person had to remember. The workflow's header comment now says three checks, not two.

**Three `NOTE:` lines at the new step**, as the plan ticket required: an empty test file is caught by the interpreter's exit 5 and that is a Python 3.12-and-later behaviour, so an image downgrade is a known gap; tests nested deeper than beside their module are not found, and the fix is to move them beside the module; the first tool whose tests need a non-standard-library package or Windows breaks this step.

**`installer.yml`'s forward reference reworded** to point at the step that now exists, saying plainly not to add a tests step there. No tests step added.

**One defect fixed along the way:** `tools/coverage-report/test_coverage_report.py` leaked an open file at the `json.load(open(...))` site, printing a `ResourceWarning` on every run — exactly the output this ticket puts in front of everyone. It is a `with` block now. No new test; the existing case is the test and still passes.

**Six stale claims corrected**, all in the same commit, because a half-updated set is worse than the gap: the two tool READMEs that said their workflow "runs both commands", `tools/docs-migration-notes/README.md`'s *Not gated by CI* section (now *CI*, rewritten rather than deleted — the reader still wants to know which workflow does it), `docs/contributing/release-checklist.md` step 2 (all three documentation checks are automated; the commands stay as the quicker local way to see a failure), `docs/contributing/writing-docs.md`, and a new bullet in `AGENTS.md`'s *Rules that are easy to break* stating the invariant plus the two things it asks of a new tool.

## How to validate

**Re-run the three-tree check rather than re-deriving the script.** The step's body is in `.github/workflows/hygiene.yml`; copy it to a scratch file with `python` for `python3` and run it:

- **The real tree** — expect six folders (`coverage-report`, `docs-link-check`, `docs-migration-notes`, `docs-size-check`, `notices-check`, `path-hygiene-check`), 87 tests across them, exit 0, about 4 seconds. Verified 2026-12-12: 15 + 19 + 9 + 9 + 20 + 15 = 87, all OK, exit 0, and no `ResourceWarning` any more.
- **A scratch tree with one failing tool folder and one passing one** — expect the loop to continue past the failure, the passing folder to still run and be reported, and the step to exit 1. Verified: `tools/bad` FAILED, `tools/good` OK, exit 1.
- **A scratch tree whose `tools/` holds no test file** — expect the `::error::No tools/*/test_*.py found` line and exit 1. Verified.

Scratch trees go in the session scratchpad, not the repository.

**The documentation this ticket edits still passes its own gates** — all four run clean, 2026-12-12:

```
python tools/docs-migration-notes/check_notes.py     # 324 entries on 30 pages, 0 errors
python tools/docs-size-check/check_size.py           # 58 files, 0 over the limit
python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt   # 4266 links, 0 errors
python tools/path-hygiene-check/check_paths.py       # 4057 files, 0 findings
```

**Both edited workflows parse**, checked with `yaml.safe_load`: `hygiene.yml` is checkout + *Tracked-file path hygiene* + *Tool unit tests*; `docs.yml` is checkout + *Documentation page size* + *Migration notes* + *Documentation links*.

## Tests

**No new test, and none is owed.** This is CI wiring, which the project's test rules exclude; no subsystem's behaviour changes. The 87 existing cases are the thing being wired in and they pass. No migration note (nothing an application, deployment script or extension could notice changes) and no architecture page (the rule's home is `AGENTS.md`). **No `dotnet` build or test run was needed or done — there are no C# changes in this diff.**

## Known gaps, honestly

- **The step itself is only verified locally**, with Windows `python` standing in for the runner's `python3`. Its real first run is the push after this commit — review should check `gh run list --branch modernization` for the Hygiene run once it lands rather than assume it. The one thing that could differ on Ubuntu is `find -printf`, which is a GNU extension and present there; the local run used the same Git-for-Windows GNU `find`.
- **`docs.yml` keeps its inclusion path filter**, with its existing `NOTE:` about branch protection untouched. The *Migration notes* gate therefore does not run on a push that touches neither `docs/` nor that checker — which is correct for a content gate, but it is a weaker guarantee than the unfiltered `hygiene.yml`. Not changed here; out of this ticket's scope.
- **Whether the `AGENTS.md` bullet is in the right place** is a judgement call: it went at the head of the non-documentation bullets in *Rules that are easy to break*, after the privacy rule. If review prefers it beside the two `docs.yml` gate bullets, moving it is a one-line change.
- The plan ticket's claim that **two open backlog tickets listing `.github/workflows/docs.yml` do not collide** was taken on trust from its own 2026-12-12 check and not re-verified here.
