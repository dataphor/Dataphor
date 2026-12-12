description: The short "where that stands, honestly" list on the front page of the repository still quotes a test result measured a year ago, and nothing in the release routine asks anyone to re-read that list. Correct the figure and add the release step that keeps it correct.
architecture: docs/modernization-plan.md#ws8-documentation
files: README.md, docs/contributing/release-checklist.md, tests/DAE.Server.Tests/coverage-manifest.json, docs/contributing/node-type-checklist.md
difficulty: easy
----
## What is wrong

The repository `README.md` has a section headed *Status*, whose three-bullet list is introduced with "Where that stands, honestly". It is the first and often only place a visitor reads about how far the modernization has got, and it is written as present-tense fact.

One claim in it is measurably out of date. The first bullet ends "62 of 76 existing D4 regression scripts pass untouched". That figure was measured during the baseline survey, before the test harness existed; the plan's *Where we are starting from* table records it at `docs/modernization-plan.md:37` as a survey finding, which is correct **there** because that table is explicitly a historical snapshot. The README repeats it as the current state. The suite now runs far more scripts than the survey was given, so the figure is both stale and smaller than the truth.

Two other claims in the same list were corrected during the review of `build-remove-legacy-build` - the bullet about what the build covers, and a bullet that said the Windows client and Dataphoria had not yet been run on .NET 10 when in fact they had, months earlier. Three wrong facts out of three bullets was the symptom; the cause is that no process ever asks anyone to re-read the section. Each work item updates its own row in the plan and, where an application would notice, a migration note - and the tooling checks both. The README's status list is checked by nothing and named by no process: `docs/contributing/release-checklist.md` has steps for the installer, the ClickOnce publish, the change log, the migration notes and the version, and no step for the front page. So it is only ever corrected by someone editing a neighbouring sentence who happens to notice.

## The decision this ticket implements

Three shapes were weighed in the plan stage. **Adopted:** keep the section, and state its one perishable figure the way the rest of this repository states a measurement - with the date it was read and the file it was read from, both of which make a missed re-read produce something *old* rather than something *false*. That is the representation fix: the defect exists because a decaying number is written as timeless present-tense fact, and a dated number cannot become false. Then add the release step so it is also kept current.

Two alternatives were rejected, and the reasons are recorded here so they are not re-litigated:

- **Reduce the whole section to a pointer at the plan** (the plan is maintained per work item, so the maintenance burden disappears rather than being scheduled). Rejected: `docs/modernization-plan.md` is a very long document of work-item tables, and a visitor cannot get an at-a-glance answer out of it. The section's whole value is that it is four sentences on the page a visitor actually lands on.
- **A machine check** - a script that re-derives the figure from the manifest and fails if the README disagrees. Rejected at this size: it would pin one bullet of three, and it would pin the *wording* of a prose sentence, which is brittle in a way the other documentation checks in this repository are not. Dating the figure removes the falsity such a check would have caught, and the release step covers the two bullets a script could never check. If the section ever grows a second mechanically-derivable number, revisit it.

## What the figures actually are

Measured 2026-12-12 at commit `cc299f0f`; **re-derive rather than copying these**, because they move as scripts are fixed and added, and the date you write in the README must be the date you read them.

The coverage manifest is the live record of which D4 regression script is in which state, it is checked in, and the test run holds it to reality (a recorded known failure that starts passing fails the run), so the figures need no test run to state - only this:

```
python -c "import json,collections;m=json.load(open('tests/DAE.Server.Tests/coverage-manifest.json'));print(len(m),collections.Counter(e['status'] for e in m))"
```

which gave `150 Counter({'pass': 127, 'known-failure': 17, 'fragment': 3, 'needs-database-server': 3})`.

How many of those scripts the 3.1 repository shipped, against how many were written for this port:

```
git ls-tree -r --name-only origin/master | grep -c "Coverage.Scripts/Documents"
```

which gave 135 - all of them `.d4`, all still present, none deleted. So 150 scripts today: the 135 inherited plus 15 written for the port. Of the inherited 135, 112 pass, 17 are recorded known failures, 3 need a SQL Server and 3 run only as fragments of another script; all 15 of the new ones pass.

Two further facts worth having while writing the sentence. **"Untouched" is nearly but not exactly true**: 12 of the 135 inherited scripts differ in bytes from `origin/master`, of which 5 differ only in line endings and the other 7 only by *added* sections and comments plus one legitimate `VersionNumber(3)` to `VersionNumber(4)` bump in `LibraryCoverage` - no expected value was edited to make a run green, which is the rule that matters. And **16 of the 17 recorded failures are scripts that could not have passed on 3.1 either**: `tickets/backlog/test-pre-3-1-scripts-policy.md` owns them and carries the evidence (an older form of the language, features that were removed, scratch notes, broken text). The 17th is `Transaction.Isolation.Run`, owned by `debt-memory-device-transaction-isolation`. That makes the honest headline stronger than the stale one, not weaker.

## The two arms

**Arm 1 - `README.md`, the *Status* section.** Replace the survey-era figure in the first bullet with a re-derived, dated one that names the manifest as the live record. Recommended wording, adjust the prose as long as every number is re-derived and the date is the day you read it:

> The engine, compiler, server libraries and SQL Server device compile on .NET 10 essentially unchanged, and the engine boots and runs D4 there on a SQLite catalog. The test suite runs 150 D4 regression scripts - the 135 the 3.1 repository shipped plus 15 written for this port - and 127 pass; 17 are recorded failures, 16 of them scripts that could not have passed on 3.1 either, and the remaining 6 need a SQL Server or run only inside another script. Which script is in which state is `tests/DAE.Server.Tests/coverage-manifest.json`, and a test run fails if that record and reality disagree (read off the manifest, 2026-12-12).

Then read the other two bullets against what they cite, and correct only what is actually false:

- The user-interface bullet's "every one of the 70 shipped user-interface node types has been exercised" was checked while planning and holds: `docs/contributing/node-type-checklist.md` has exactly 70 node-type rows and none is blank - 62 *works*, 5 *works, with notes*, 2 *fixed, not re-observed*, 1 *not a node*. If you want the two *fixed, not re-observed* rows reflected, that is a word, not a rewrite.
- The build bullet was checked too and holds: the repository root has `Dataphor.slnx` and no `.sln`, and no `.csproj` outside `legacy/` carries a `ToolsVersion` attribute.
- **Absence is not staleness.** The PostgreSQL device and catalog store have landed since this section was written and it does not mention them; that is in scope for at most one clause in the first bullet and is not a reason to add a fourth bullet. The section is worth having because it is short.

**Arm 2 - `docs/contributing/release-checklist.md`.** Add one step that re-reads the README *Status* section against reality, so that the page a visitor lands on is correct at each release at least. This is the arm that stops the drift; arm 1 only fixes today's instance.

It goes in **section 4**, which is already the section for the documents that have to be true for this release, and the heading widens to `## 4. The change log, the migration notes and the front page`. Do **not** add it to section 2 (*Check what is already automated*) - a by-hand re-read is the opposite of automated, and `debt-tool-tests-not-run-by-ci` is going to remove a by-hand bullet from that section when it lands. Do **not** give it a section of its own: that renumbers the sections below it, and `.github/workflows/release.yml:123` cites "step 4" by number in the error message a failed release prints. Recommended step, in the file's own voice:

> - [ ] The [repository README](../../README.md)'s *Status* section is still true. It is the first thing a visitor reads, nothing checks it, and each of its claims has gone stale at least once. The script figures are read off the test manifest rather than measured by a run - `python -c "import json,collections;m=json.load(open('tests/DAE.Server.Tests/coverage-manifest.json'));print(len(m),collections.Counter(e['status'] for e in m))"` - and the other bullets against the pages they cite, [the node type checklist](node-type-checklist.md) for the user-interface one. Re-date the figures to this release.

## Edge cases & interactions

Each case below says how it is verified. This is a documentation-only change in two Markdown files: no behaviour moves, so no characterization test is owed under the project's testing rule, and nothing an application, a deployment script or a C# extension could notice changes, so **no migration-notes entry is owed** either. Say both in the handoff so review does not go looking.

- **`docs/modernization-plan.md:37` keeps the 62-of-76 figure.** That table is explicitly the historical survey snapshot and the figure is correct in it. Verified by inspection: do not touch that line, and do not "fix" it for consistency. A grep for `62 of` across the tree finds exactly those two sites, and only the README one is wrong.
- **Section renumbering would break a release error message.** `.github/workflows/release.yml:123` names "step 4" in prose. Verified by inspection: the new step goes inside section 4 and no section is added, removed or renumbered. Widening the section 4 heading is safe - nothing in the tree links the checklist by anchor (grepped: every reference is to the file, or to "step 4" by number).
- **Collision with `debt-tool-tests-not-run-by-ci`'s edit to the same file.** That plan ticket will delete the section 2 bullet telling a person to run `check_notes.py` by hand. Different bullet, different section; no `prereq:` either way. Verified by inspection of `tickets/plan/debt-tool-tests-not-run-by-ci.md`.
- **The link checker covers the new links.** `tools/docs-link-check/check_links.py` scans `docs/` only, so the new relative links out of `release-checklist.md` are checked and the README's are not. `../../README.md` from `docs/contributing/` is the pattern `docs/contributing/README.md:5` already uses. Verified by running `python tools/docs-link-check/check_links.py docs`.
- **The figures move under you.** The 16 pre-3.1 known failures are owned by `test-pre-3-1-scripts-policy` and flip to `pass` as that work lands, and new coverage scripts arrive regularly. That is exactly why the sentence is dated and names the manifest; re-derive on the day you write it rather than trusting the numbers above, and check the arithmetic adds to the manifest's own total.
- **Source hygiene.** Both files are CRLF with no byte-order mark. Verified by inspection before and after: preserve that, change only the lines this ticket needs, and reflow nothing.
- **No hard-wrapping.** Both files are one-paragraph-per-line. Keep it; `yarn unwrap:md <path>` fixes a file that has been wrapped by accident.

## TODO

- Re-derive the script figures from `tests/DAE.Server.Tests/coverage-manifest.json` with the command above, and the inherited-versus-new split from `origin/master`; note today's date. Check the states add to the manifest's own total.
- Rewrite the first bullet of the README's *Status* section with those figures, dated, naming the manifest as the live record. Drop "62 of 76".
- Read the other two bullets against `docs/contributing/node-type-checklist.md` and the repository root, and correct only what is false. Do not grow the section.
- Widen the `## 4.` heading of `docs/contributing/release-checklist.md` to include the front page, and add the re-read step to that section.
- Run `python tools/docs-link-check/check_links.py docs`.
- Build (`dotnet build Dataphor.slnx`) so the handoff can say the tree is sound; no targeted tests apply, because nothing outside `docs/` and `README.md` is touched - say so explicitly in the handoff rather than leaving review to wonder which filter was used.
- Confirm both files are still CRLF with no byte-order mark.
