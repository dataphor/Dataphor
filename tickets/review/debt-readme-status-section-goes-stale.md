description: The front page of the repository quoted a test result measured a year ago, and nothing in the release routine asked anyone to re-read it. The figure is now correct and dated, and the release checklist has a step that keeps it correct.
architecture: docs/modernization-plan.md#ws8-documentation
files: README.md, docs/contributing/release-checklist.md
difficulty: easy
----
## What landed

Documentation only, two files, both Markdown. No code, no project files, no test changes.

**Arm 1 - `README.md`, the *Status* section's first bullet.** The survey-era claim "62 of 76 existing D4 regression scripts pass untouched" is gone. In its place is a re-derived figure that names the coverage manifest as the live record and carries the date it was read, so a missed re-read produces something *old* rather than something *false* - that dating is the representation fix the ticket was filed for. The bullet now reads:

> The engine, compiler, server libraries and the SQL Server and PostgreSQL devices compile on .NET 10 essentially unchanged, and the engine boots and runs D4 there on a SQLite catalog. The test suite runs 150 D4 regression scripts - the 135 the 3.1 repository shipped plus 15 written for this port - and 127 pass; 17 are recorded failures, 16 of them scripts that could not have passed on 3.1 either, and the remaining 6 need a SQL Server or run only inside another script. Which script is in which state is [`tests/DAE.Server.Tests/coverage-manifest.json`](tests/DAE.Server.Tests/coverage-manifest.json), and a test run fails if that record and reality disagree (read off the manifest, 2026-12-12).

One deviation from the ticket's recommended wording, deliberate: the opening clause gained "and PostgreSQL" beside "SQL Server device", because the PostgreSQL device has landed (`libraries/PGSQLDevice/`, with `docs/architecture/devices/postgresql-device.md`) and the sentence listed what compiles. That is the one clause the ticket allowed for it; no fourth bullet was added and the section did not grow otherwise.

The other two bullets were read against what they cite and **left alone, because both are true** - see *What was verified* below. The PostgreSQL catalog store is still unmentioned; per the ticket, absence is not staleness and the section's value is its shortness.

**Arm 2 - `docs/contributing/release-checklist.md`.** The `## 4.` heading widened to *The change log, the migration notes and the front page*, and one step was appended to that section telling the releaser to re-read the README *Status* section, with the manifest command inline and a link to the node type checklist for the user-interface bullet. No section was added, removed or renumbered, so the "step 4" that `.github/workflows/release.yml:123` names in prose still means the same section.

## What was verified, and how

Every figure in the new bullet was re-derived today (2026-12-12) at commit `cc299f0f`, not copied from the ticket:

- `python -c "import json,collections;m=json.load(open('tests/DAE.Server.Tests/coverage-manifest.json'));print(len(m),collections.Counter(e['status'] for e in m))"` gave `150 Counter({'pass': 127, 'known-failure': 17, 'fragment': 3, 'needs-database-server': 3})`. The states add to the manifest's own total, and 3 + 3 is the "remaining 6" in the sentence.
- The inherited-versus-new split was derived by name rather than by count: the 135 basenames under `Coverage.Scripts/Documents` on `origin/master` were matched against the manifest's `script` field. All 135 are present (none deleted), and the 15 that are not on `origin/master` all have status `pass`. Of the inherited 135: 112 pass, 17 known-failure, 3 need a database server, 3 are fragments. So "127 pass" is 112 inherited plus 15 new, and all 17 recorded failures are inherited scripts - which is what makes the "16 of them could not have passed on 3.1 either" clause sit where it does.
- **The user-interface bullet holds, so it was not touched.** `docs/contributing/node-type-checklist.md`'s node-type table has exactly 70 rows and no blank status: 62 *works*, 5 *works, with notes*, 2 *fixed, not re-observed*, 1 *not a node*. Worth knowing for a reviewer who re-counts: a naive grep of table rows in that file returns 74, because a later defects table in the same page also has rows beginning with a backticked cell. The 70 are the rows under `## The table`.
- **The build bullet holds, so it was not touched.** The repository root has `Dataphor.slnx` and no `Dataphor.sln`, and `grep -rl ToolsVersion --include=*.csproj .` outside `legacy/` returns nothing.
- `docs/modernization-plan.md:37` still carries 62-of-76 and was deliberately not edited: that table is the historical survey snapshot and the figure is correct there. A tree-wide grep for `62 of` finds that line, the README line (now fixed), and unrelated prose in `AGENTS.md`, `docs/users-guide/dataphor-service.md` and two completed tickets - none of them this claim.
- Both files are still CRLF with no byte-order mark and zero bare line feeds, checked by byte count before and after. Edits were applied through Python on the raw bytes rather than by hand, so nothing reflowed; `git status` shows only those two files modified.

## Checks run

- `python tools/docs-link-check/check_links.py docs` - 564 files, 4248 links, 0 errors. The new `../../README.md` and `node-type-checklist.md` links out of `release-checklist.md` are inside the scanned set; the README's own links are not, and were checked by inspection against the real paths (`tests/DAE.Server.Tests/coverage-manifest.json` exists).
- `python tools/docs-size-check/check_size.py` - 56 files, 0 over the limit. Not strictly owed, since neither edited file is an architecture page; run because the checklist edit is in `docs/`.
- `dotnet build Dataphor.slnx` - 0 errors, 203 warnings, 45 seconds. Unchanged from HEAD; nothing outside `docs/` and `README.md` was touched.

## What is owed and was not done, on purpose

- **No test.** Nothing executable changed, so there is no behaviour to characterize and nothing to reproduce. The ticket says this explicitly and this handoff repeats it so review does not go hunting for a fixture.
- **No targeted test run, and no filter to report.** The project's per-stage rule asks for the tests covering the files changed; the files changed are two Markdown documents with no test covering them, so no `--filter` was run and none applies.
- **No migration-notes entry.** No application, deployment script or C# extension can observe a change to the README or the release checklist, so nothing is owed under the migration-notes rule, and `check_notes.py` was not run for that reason.
- **No machine check on the figure.** Rejected in the plan stage and not revisited: it would pin one bullet of three and would pin the wording of a prose sentence. Recorded here only so review does not re-propose it; the revisit condition the plan stated - a second mechanically-derivable number entering the section - has not tripped.

## Things a reviewer may want to push on

- **The figures move.** The 16 pre-3.1 recorded failures are owned by `test-pre-3-1-scripts-policy` and flip to `pass` as that work lands, and coverage scripts arrive regularly. If any of them landed between this commit and the review, the README sentence is *old*, not wrong - that is the design - and re-dating it is a judgement call, not a defect. Re-derive before claiming a mismatch.
- **Collision risk in `release-checklist.md`.** `tickets/plan/debt-tool-tests-not-run-by-ci` will delete a section 2 bullet in the same file. Different bullet, different section; no `prereq:` was declared either way.
- **The added PostgreSQL clause** is the one judgement beyond the ticket's recommended wording. If review would rather the bullet stayed verbatim as the ticket wrote it, removing those two words costs nothing.

## No tripwires parked

Nothing conditional was found worth a `NOTE:` at a code site - there is no code site, and the decaying-figure concern is what the dating and the new checklist step answer rather than something to park.
