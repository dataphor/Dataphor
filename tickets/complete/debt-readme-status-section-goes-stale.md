description: The front page of the repository quoted a test result measured a year ago, and nothing in the release routine asked anyone to re-read it. The figure is now correct and dated, and the release checklist has a step that keeps it correct.
architecture: docs/modernization-plan.md#ws8-documentation
files: README.md, docs/contributing/release-checklist.md
difficulty: easy
----
## What landed

Documentation only, two Markdown files. No code, no project files, no tests.

**Arm 1 - `README.md`, the *Status* section's first bullet.** The survey-era claim "62 of 76 existing D4 regression scripts pass untouched" is gone, replaced by a figure read off the coverage manifest and carrying the date it was read, so a missed re-read produces something *old* rather than something *false*. That dating is the representation fix the ticket was filed for. The bullet's opening clause also gained "and PostgreSQL" beside the SQL Server device, which the ticket allowed for; the section did not otherwise grow, and the other two bullets were left alone because both are true.

**Arm 2 - `docs/contributing/release-checklist.md`.** The `## 4.` heading widened to *The change log, the migration notes and the front page*, and a step was added to that section telling the releaser to re-read the README *Status* section against reality and re-date the figures. No section was added, removed or renumbered, so the "step 4" that `.github/workflows/release.yml:123` prints in a failed release's error message still means the same section.

Review added the derivation the step was missing - see below.

## Review findings

The implement-stage diff (`ticket(implement): debt-readme-status-section-goes-stale`) was read before the handoff summary. Every number in the new README sentence was re-derived independently rather than taken from the handoff, and both enforcement claims the sentence makes were checked against the harness source.

### Fixed in this pass (one finding, minor)

**The new checklist step under-covered the sentence it exists to keep true.** The step gave the releaser one command - the manifest status roll-up - which re-derives "150 scripts", "127 pass", "17 recorded failures" and "the remaining 6". It gave nothing for the other half of the same sentence, the "135 the 3.1 repository shipped plus 15 written for this port" split. That split moves every time a coverage script is added, which happens regularly, so the clause would have gone stale with the checklist step passing: the ticket's own failure mode, one remove further out. Fixed in `docs/contributing/release-checklist.md`: the step now carries both derivations in a fenced block (matching the shape of the migration-notes bullet above it rather than burying a long command inline), the second being `git ls-tree -r --name-only origin/master | grep -c Coverage.Scripts/Documents`, which gives 135. The prose says what each command answers and adds the case the subtraction hides - if the two counts no longer fit the sentence's split, a script has been *deleted* and the bullet needs rewriting rather than re-dating. The step's two prose separators also became em dashes, which is the file's convention (12 em dashes, and the only ` - ` in it is inside the literal `## [<version>] - <YYYY-MM-DD>` heading format).

### Checked and correct, so not touched

- **Every figure in the README sentence re-derives today.** The manifest has 150 entries: 127 `pass`, 17 `known-failure`, 3 `fragment`, 3 `needs-database-server`. The states add to the manifest's own total, and 3 + 3 is the "remaining 6" - and they are the right 6: all three `needs-database-server` entries are the `Transaction.Atomicity.Test*MSSQL*` scripts, so "need a SQL Server" is literally true, and the three fragments are `Transaction.Atomicity.Cleanup`, `.Run` and `.SetTwo`, which do run only inside another script.
- **The inherited-versus-new split.** Matching the manifest's `script` field against the 135 `.d4` stems under `Coverage.Scripts/Documents` on `origin/master`: all 135 are present, none deleted, and the 15 that are not on `origin/master` all pass. Of the 135 inherited, 112 pass, 17 are known failures, 3 need a server and 3 are fragments - so "127 pass" is 112 + 15 and every recorded failure is an inherited script, which is what lets the "16 of them could not have passed on 3.1 either" clause sit where it does. That 16 is confirmed by the manifest's own `ticket` field: 16 known failures are owned by `test-pre-3-1-scripts-policy` and the 17th by `debt-memory-device-transaction-isolation`.
- **"A test run fails if that record and reality disagree" is true, and understates itself.** `tests/DAE.Server.Tests/CoverageScripts.cs:587` fails the run when a known-failure script starts passing, line 593 when it fails with different text, the `Pass`/`NeedsDatabaseServer` arm of `Evaluate` fails when a passing script stops passing, and the case source raises a `NotInManifest` case for a script in the tree with no entry. All 150 scripts are real NUnit cases, so "the test suite runs 150" is accurate; the six exceptions the sentence then names are the fragments (warned, not run alone) and the SQL Server cases (inconclusive without a server).
- **The user-interface bullet.** `docs/contributing/node-type-checklist.md` has exactly 70 node-type rows under `## The table` and no blank status: 62 *works*, 5 *works, with notes*, 2 *fixed, not re-observed*, 1 *not a node*. The handoff's warning holds and is worth repeating for the next re-counter: that section contains two continuation tables, each with its own header and separator row, so the raw count of `|` lines there is 74.
- **The build bullet.** The repository root has `Dataphor.slnx` and no `.sln`; no `.csproj` outside `legacy/` carries a `ToolsVersion`, and every one of them is an SDK-style project (checked by first line, not only by `ToolsVersion`).
- **The PostgreSQL clause the implementer added beyond the ticket's wording is accurate and kept.** The device is inherited rather than new work - `Libraries/PGSQLDevice/` and `Dataphor/DAE.PGSQL/` are both on `origin/master` - so "compile on .NET 10 essentially unchanged" covers it as truthfully as it covers the SQL Server device, and the change log's *Changed* section already records the Npgsql move.
- **`docs/modernization-plan.md:37` keeps 62-of-76.** Correct there: that table is the historical survey snapshot. A tree-wide grep confirms the README was the last place quoting the figure as present-tense fact; the remaining hits are that table, unrelated prose about a different 62 in `AGENTS.md` and `docs/users-guide/dataphor-service.md`, and completed tickets.
- **Source hygiene.** Both files are CRLF with no byte-order mark and no bare line feeds, before and after my edit, which was applied through Python on the raw bytes. `git status` shows only `docs/contributing/release-checklist.md` modified by this pass.

### Noticed and deliberately left alone

- **The checklist's intro undercounts its own by-hand steps.** It says "Three steps need a person and cannot be automated, and they are marked **by hand**" and names the installer run, signing and the ClickOnce publish, while five steps carry a `**By hand:**` label (the node type checklist and the samples run are the other two). Not re-filed and not edited: both the sentence and all five labels were written in the same commit, `ticket(implement): release-checklist-and-changelog`, so the three-item list reads as a deliberate distinction between what can *never* be automated here and what needs a person today, not as drift. It is also outside this diff, and the file has another plan ticket queued against it.
- **`docs/coverage-report.md` quotes 21 known failures and 116 passing coverage scripts**, which disagrees with today's 17 and 127. Not a defect and not a finding against this ticket: that page is a dated, commit-pinned snapshot of one full run (2026-11-21, `f6200026`) - the same representation this ticket just adopted for the README - and section 2 of the release checklist already has a step holding it current.
- **The README's spaced-hyphen separators** were left as they are. The README mixes styles, and the pre-existing third bullet of the same list uses ` - `, so the new bullet is consistent with its immediate neighbours even though em dashes are the file's majority.

### Tests

**None added, none cut, and no test run** - stated with its reason rather than left silent. Nothing executable changed, so there is no behaviour to characterize and no defect to reproduce; the two files changed are Markdown with no test covering them, so the project's per-stage rule produces no `--filter` to widen. The documentation tooling is the equivalent check and was run in full.

### No tripwires parked

Nothing conditional was found that deserved a `NOTE:`. The decaying-figure concern is what the dating and the new checklist step answer rather than something to park, and there is no code site to park it at. The machine check on the figure stays rejected: the plan's revisit condition was a second mechanically-derivable number entering the section, and the split clause the step now re-derives is not new - it arrived with the sentence.

## Checks run

One set, after the fix, in the order the project's rules ask for:

- `dotnet build Dataphor.slnx` - 0 errors, 203 warnings, 34 seconds. Unchanged from the implement stage; nothing outside `docs/` and `README.md` was touched by either stage.
- `python tools/docs-link-check/check_links.py docs` - 564 files, 4248 links, 0 errors, 0 pending. Covers the links out of the edited checklist step; the README's own links are outside the scanned set and were checked by inspection (`tests/DAE.Server.Tests/coverage-manifest.json` exists and the path is right relative to the repository root).
- `python tools/docs-size-check/check_size.py` - 56 files, 0 over the limit.
- `python tools/docs-migration-notes/check_notes.py` - 320 entries on 30 pages, 0 errors. Not owed (nothing an application, deployment script or C# extension can observe changed, so no migration-notes entry and no change-log entry is due under either file's own stated rule), run because the edit is in `docs/` and the step sits in the section about the notes.

No test project was run, for the reason under *Tests* above. No pre-existing failures to report.
