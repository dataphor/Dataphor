description: Most of the small Python helper programs in this repository have unit tests that nothing runs automatically, so a change that breaks one is only found the next time a person happens to use it. Add one automated step that finds and runs all of them, and while there, start running the one documentation check that is still done by hand.
architecture: docs/modernization-plan.md#ws1-build-and-workspace
files: .github/workflows/hygiene.yml, .github/workflows/docs.yml, .github/workflows/installer.yml, docs/contributing/release-checklist.md, docs/contributing/writing-docs.md, tools/docs-migration-notes/README.md, tools/docs-size-check/README.md, tools/path-hygiene-check/README.md, tools/coverage-report/test_coverage_report.py, AGENTS.md
difficulty: easy
----
# Run every tool's tests, by finding them rather than by listing them

## What is true today (re-measured 2026-12-12)

Six folders under `tools/` hold a Python program with a unit-test file beside it. Two of those six have their tests run automatically; four do not.

| Tool folder | Its tests | Cases | Run automatically today |
|---|---|---|---|
| `tools/coverage-report/` | `test_coverage_report.py` | 15 | no |
| `tools/docs-link-check/` | `test_check_links.py` | 19 | no |
| `tools/docs-migration-notes/` | `test_check_notes.py` | 9 | no |
| `tools/docs-size-check/` | `test_check_size.py` | 9 | yes, a hand-written step in `docs.yml` |
| `tools/notices-check/` | `test_check_notices.py` | 20 | no |
| `tools/path-hygiene-check/` | `test_check_paths.py` | 15 | yes, a hand-written step in `hygiene.yml` |

The folder list has changed twice since this ticket was first written and the count has not: `tools/docs-convert/` was deleted with the sources it converted, exactly as predicted, and `tools/docs-migration-notes/`, `tools/notices-check/` and `tools/path-hygiene-check/` have arrived since. That is the argument for discovery in one line — the set keeps moving, and every hand-written step is a step somebody had to remember.

All 87 cases pass today, and the whole set costs **about 4 seconds** including six interpreter starts (measured 2026-12-12, Python 3.12.3): `for d in tools/*/; do python -m unittest discover -s "$d"; done`.

There is a second half. `tools/docs-migration-notes/check_notes.py` — the checker itself, not its tests — gates the shape of the migration-notes record, and **no workflow runs it either**. So the one gate that keeps `docs/migration-notes.md` honest is a gate a person has to remember, and [the release checklist](../../docs/contributing/release-checklist.md) step 2 says so in as many words. The review of `release-checklist-and-changelog` landed that step and then deliberately reverted it, leaving it here rather than pre-empting the discovery-based shape below. Both halves of that tool are waiting on this ticket; nine completed tickets defer to it by name.

## The decision this ticket settles: the step goes in `hygiene.yml`

The earlier draft of this plan said `docs.yml`. **That was written before `.github/workflows/hygiene.yml` existed, and it is now the wrong answer.** Use `hygiene.yml`, for one reason that decides it:

`hygiene.yml` has **no path filter at all**, deliberately, and its own comment defends the absence. `docs.yml` triggers on an inclusion list. A discovery step hosted in `docs.yml` would only ever run when a listed path changed, so covering the four unrun tools means adding four entries — and adding one more entry for every tool that lands later. That is the hard-coded list this ticket exists to delete, moved from the step into the trigger, where it is easier to forget. In `hygiene.yml` a tool added later is covered the day its tests land, with no workflow edit at all, which is the rule in full: **a tool with tests beside it has those tests run on every push.**

Three things follow, and all three are improvements on the earlier draft:

- The path-filter problem the earlier draft flagged twice — including its worry that `tools/notices-check/**` has to be inside whatever filter the step lands under — simply does not arise.
- No workflow needs renaming. The earlier draft treated renaming `docs.yml` as part of the decision, because a workflow running tool tests is no longer only about documentation. `hygiene.yml` is already called *Repository hygiene checks*, which covers this without a word changing.
- `hygiene.yml` already runs on Ubuntu with the image's own `python3` and finishes in seconds, so there is no new toolchain and no meaningful cost. Its comment notes that the absent filter makes it the one workflow safe to require in branch protection; adding 4 seconds of tests keeps that true.

The migration-notes **gate** is a different thing and goes in `docs.yml`, beside the page-size and link checks, because it gates content under `docs/`. Gates are not discovered: each one is a deliberate command with its own arguments. That step needs `tools/docs-migration-notes/**` added to both of `docs.yml`'s path filters, so that a change to the checker runs the checker — the same entry `docs-size-check` and `docs-link-check` already have.

## The step, verified

Each folder must be its own discovery root. Every one of the six test files imports its module by bare name (`import check_paths`), which works only when that folder is on `sys.path` — which is exactly what `discover -s <folder>` does. A single discovery run rooted at `tools/` would fail on the imports.

```bash
set -eo pipefail
folders=$(find tools -mindepth 2 -maxdepth 2 -name 'test_*.py' -printf '%h\n' | sort -u)
if [ -z "$folders" ]; then
  echo "::error::No tools/*/test_*.py found; this step must not pass by finding nothing."
  exit 1
fi
echo "Tool folders with tests:"; echo "$folders"
status=0
for folder in $folders; do
  echo "--- $folder"
  python3 -m unittest discover -s "$folder" || status=1
done
exit $status
```

This exact script was run against three trees on 2026-12-12 (with `python` for the local Windows interpreter):

- the real tree — found all six folders, 87 tests, exit 0;
- a tree with one failing folder and one passing folder — the failure did **not** stop the loop, the passing folder still ran and was reported, and the step exited 1;
- a tree with a `tools/` holding no test files — printed the error message and exited 1.

**Use `find`, not a shell glob, and this is why.** The obvious glob form, `for f in tools/*/test_*.py; do [ -e "$f" ] && dirname "$f"; done`, was tried first and is subtly wrong: with no match the `[ -e ]` test is the loop's last command, so the command substitution exits non-zero, so `set -e` aborts the script *at the assignment* — the step does fail, but its diagnostic never prints, and whoever reads the log sees an empty step with no explanation. `find` exits 0 when it matches nothing, which lets the guard do its job. Don't re-derive this.

## Edge cases & interactions

- **Discovery finds nothing** — the guard above, verified. A step that passes by finding nothing is the one failure this whole ticket would be defeated by, so it fails closed and says why.
- **One folder's tests fail while others pass** — verified: `|| status=1` keeps the loop going, so one run reports every broken tool rather than only the first, and the step still fails.
- **A test file with no test case in it** — needs no guard. `unittest discover` exits **5** ("NO TESTS RAN"), measured on 3.12.3, so the step fails on its own. *NOTE-worthy:* that exit code is a Python 3.12-and-later behaviour; on an older interpreter the same case exits 0 and would pass silently. The Ubuntu runner image carries 3.12, so this is fine now — put a one-line `NOTE:` in the workflow saying the guard against an empty test file is the interpreter's exit 5, so that a future image downgrade is a known gap and not a mystery.
- **A tool that nests its tests deeper** (`tools/foo/tests/test_x.py`) is *not* found, because `-mindepth 2 -maxdepth 2` matches only a test file sitting beside its module. That is the convention all six follow and it is forced by the bare-name imports, so matching it is correct rather than lazy — but it is silent. Record it as a `NOTE:` at the step: a tool nesting its tests is uncovered, and the fix is to move the tests beside the module, not to widen the depth.
- **A future tool whose tests need a package beyond the standard library, or need Windows** — all six today are standard-library-only and platform-neutral, which is why `hygiene.yml`'s Ubuntu job can run them with no setup step. The first tool that breaks either property breaks this step. `NOTE:` it at the step; do not add a `setup-python` or a per-tool opt-out now for a tool that does not exist.
- **The two hand-written steps become redundant and must come out** in the same commit — `docs.yml`'s *Documentation page size checker tests* and `hygiene.yml`'s *Path hygiene checker tests*. Leaving either behind means those tests run twice per push and the next reader cannot tell which step is the real rule. `hygiene.yml`'s step already carries a `NOTE:` saying it goes when this step arrives; that NOTE goes with it.
- **`installer.yml` carries a forward reference to this ticket** (the `NOTE:` above its *Third-party notices* step, explaining that it runs `check_notices.py` and deliberately not that tool's unit tests). Once this lands, the sentence saying the ticket "is adding" the step is stale. Reword it to point at the step that now exists; **do not** add a tests step there — the discovery step covers `tools/notices-check/` already, and that workflow's job is checking a built image.
- **`__pycache__/` folders sit in the tool directories** and are git-ignored; `unittest discover` ignores them. Nothing to do, named so nobody goes looking.
- **Two open backlog tickets also list `.github/workflows/docs.yml`** in their `files:` — `debt-docs-size-check-is-silent-until-a-page-is-over` and `debt-doc-d4-examples-are-unchecked`. Neither collides: both would add a *new gate* to that workflow, where this ticket removes a tests step and adds the notes gate. Checked 2026-12-12; no arm needs appending to either.

## The stale claims this falsifies

Several tracked files state the current gap as fact, and two of them cite this ticket at its old `tickets/backlog/` path, which is wrong already. Fix all of them in the same commit — a half-updated set is worse than the gap, because the next reader cannot tell which sentence is current.

- `tools/docs-migration-notes/README.md` — the *Not gated by CI* section (around line 207) says the checker and its tests both run nowhere, and tells the reader to run the checker by hand. After this, both run; the section needs rewriting rather than deleting, because the reader still wants to know which workflow does it.
- `tools/docs-size-check/README.md` (around line 98) — says `docs.yml` runs "both commands — the check and these tests", and that `check_notes.py` "is not in the workflow yet". Both halves become wrong: the tests come from `hygiene.yml` now, and the notes check is in the workflow.
- `tools/path-hygiene-check/README.md` (around line 100) — same shape: says `hygiene.yml` runs "both commands". Still the right workflow, but the tests now arrive by discovery rather than by a step naming this tool.
- `docs/contributing/release-checklist.md` step 2 — the line "The first and third also run in `docs.yml` …; the notes check does not, so run it here" becomes wrong, and the by-hand command comes out of the block. All three documentation checks are then automated, which is what that step is for.
- `docs/contributing/writing-docs.md` (around line 56) — "runs both on every push" becomes three checkers.
- `AGENTS.md` — add the rule to *Rules that are easy to break*, one bullet, stated as the invariant: a tool under `tools/` with a test file beside it has those tests run on every push and pull request by `hygiene.yml`, by discovery, so a new tool needs no workflow edit — and put its tests beside its module, because that is what discovery and the bare-name imports require. The existing bullets already describe the `docs.yml` and `hygiene.yml` gates; keep them in step.

## One defect met along the way

`tools/coverage-report/test_coverage_report.py:335` leaks an open file — `json.load(open(...))` with no `with` — and prints a `ResourceWarning` on every run. It is the only such site in any of the six test files. Harmless today because nothing reads that output, but this ticket is what puts that output in front of everyone on every push, so fix it here: wrap it in a `with`. No new test; the existing case is the test, and it keeps passing.

## Tests

**No new test, and none is owed.** This is CI wiring, which the project's test rules exclude, and no subsystem's behaviour changes. The step's own correctness is not left unverified, though: the three-tree run recorded above is its check, and re-running those three cases is what review should do rather than re-deriving the script. The 87 existing cases are the thing being wired in, and they pass.

**No migration note.** Nothing an application, a deployment script or a custom extension could notice changes — no D4 semantics, no class name, no file format, no error code, no public member. Do not add an entry.

**No architecture page.** No architecture text is added; the rule's home is `AGENTS.md`, above.

## TODO

- [ ] Add the *Tool unit tests* step to `.github/workflows/hygiene.yml`, using the verified script above, with a comment saying why discovery rather than a list, why each folder is its own discovery root (the bare-name imports), and why `find` rather than a glob.
- [ ] Add the three `NOTE:` lines at that step: the exit-5 guard against an empty test file and its interpreter-version dependence; tests nested deeper than beside their module are uncovered; a future tool needing a non-standard-library package or Windows breaks this step.
- [ ] Remove the now-redundant *Path hygiene checker tests* step from `hygiene.yml`, and the `NOTE:` above it that points at this ticket.
- [ ] Remove the now-redundant *Documentation page size checker tests* step from `.github/workflows/docs.yml`.
- [ ] Add a *Migration notes* step to `docs.yml` running `python3 tools/docs-migration-notes/check_notes.py`, beside the page-size and link steps, with a comment saying what it gates.
- [ ] Add `tools/docs-migration-notes/**` to both the `push` and the `pull_request` path filters in `docs.yml`, so a change to that checker runs it.
- [ ] Reword the stale `NOTE:` above *Third-party notices* in `.github/workflows/installer.yml` to point at the step that now exists; add no tests step there.
- [ ] Fix the leaked file handle at `tools/coverage-report/test_coverage_report.py:335`.
- [ ] Update the five stale documentation claims listed above (`tools/docs-migration-notes/README.md`, `tools/docs-size-check/README.md`, `tools/path-hygiene-check/README.md`, `docs/contributing/release-checklist.md`, `docs/contributing/writing-docs.md`), and add the `AGENTS.md` bullet. Grep for `debt-tool-tests-not-run-by-ci` outside `tickets/` afterwards and confirm no tracked file still describes the gap or cites the old `backlog/` path.
- [ ] Verify: run the discovery script in the real tree (expect six folders, 87 tests, exit 0), then against a scratch tree with a deliberately failing tool folder (expect the loop to continue and the step to exit 1) and a scratch tree with no test files (expect the error message and exit 1). Then run `python tools/docs-migration-notes/check_notes.py`, `python tools/docs-size-check/check_size.py` and `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` to confirm the documentation this ticket edits still passes its own gates. Scratch trees go in the session scratchpad, not in the repository.
- [ ] No `dotnet` build or test run is needed: no C# changes. Say so in the handoff rather than running the suite.
