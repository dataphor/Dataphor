description: Throw away the temporary harness built at the start of the port to prove the old code could run on the new runtime, now that the real build and test suite do everything it did, and update the handful of documents that still tell people to run it.
prereq: test-engine-resource-names
architecture: docs/modernization-plan.md#ws12-repository-hygiene
files: tools/net-spike/, AGENTS.md, docs/modernization-plan.md, docs/modernization-plan/appendix-a-spike-results.md, Directory.Build.targets, tickets/.pre-existing-known.md
difficulty: medium
----
## What this is

`tools/net-spike/` is a disposable Python-and-C# harness written at the start of the port. It built the then-unconverted projects out of tree by generating wrapper project files for them, started an engine in-process, ran D4 and hammered it from eight threads, and compared the converted assemblies' embedded resource names against the legacy ones. It is the evidence behind `docs/modernization-plan.md`, and its own README states the condition for deleting it: *delete this folder when every project has an SDK-style build*.

That condition is met. `projects.txt` lists 32 projects and all 32 are in `Dataphor.slnx` and build in place, re-checked 2026-12-01 — so the harness generates no wrapper at all and is the compile check for nothing. The two prerequisites the plan originally named for this item, `test-harness-inprocess` and `store-sqlite-concurrency`, were never the real gate; the WS6 client and IDE conversions were, and `ui-dataphoria-port`, `ui-windows-client-port` and `ui-config-utility` have all landed.

Re-derive that before deleting anything: read `tools/net-spike/projects.txt` and confirm every entry appears in `Dataphor.slnx`, rather than trusting the count here.

The one check with no replacement — the embedded resource name comparison in `EngineCheck` — is ported by `test-engine-resource-names`, this ticket's prerequisite. Confirm that fixture is present and passing before deleting the harness.

## Delete, then fix what points at it

Delete the whole of `tools/net-spike/` — `run.py`, `convert.py`, `summ.py`, `projects.txt`, `README.md`, `Smoke/` and `EngineCheck/` — and the stale `__pycache__` beside them. Then work through the references, which are spread wider than the plan ticket's summary suggested:

- **`AGENTS.md`, the repository layout table.** The `tools/` row describes `net-spike/` as one of its entries. Remove that clause.
- **`AGENTS.md`, *Build and test*.** A long passage describes the harness: the two commands to run it, the Python and work-directory requirements, what the wrapper build did and did not promise, and the expected smoke, concurrency and resolution-cache results. Most of this goes. Two things in it must survive the deletion because nothing else records them, and both belong in prose rather than in a deleted README: that a generated wrapper suppressed `WFO1000` as well as the audit codes, so a clean wrapper build was never a promise that a project would convert cleanly — `ui-controls-port` found 35 `WFO1000` errors in `DAE.Client.Controls` the moment it became a real project — and that `WFO1000` is suppressed for the repository in `Directory.Build.props` with its reason there. Check whether that second point is already stated at the suppression itself; if it is, this passage only needs to stop existing.
- **`AGENTS.md`, the conversion-recipe bullet** telling a converter to remove the harness's `PATCHES` entry for a project's files in the same change. There is nothing left to convert and no `PATCHES` table; the bullet goes.
- **`Directory.Build.targets:51`**, which names `tools\net-spike\EngineCheck` in a list of projects a setting applies to. Remove it from the list and check the sentence still reads correctly with one fewer item.
- **`docs/modernization-plan.md`** in five places: line 5, which offers the harness as the way to reproduce the document's claims; line 206, which names it as the proof that the repository reorganization changed nothing; line 227, which points at `convert.py` as the reference for generating a converted project file; line 788, the WS12 work-item row; and line 857, the note on how the board was cut, which names this item as new. Each wants a different edit — line 227's reference is spent because there is nothing left to convert, while lines 5 and 206 should point at Appendix A, which keeps the results.
- **`docs/modernization-plan/appendix-a-spike-results.md`.** Keep the appendix. It is the record of what was measured on two runtimes, and deleting the tool does not make the measurements untrue; the plan cites it as evidence. Change its reproduce instruction, which currently gives a `run.py` command line, to say that the harness has been deleted and name the commit that deleted it, so a reader who wants the tool can recover it from history.

## Two records that are not documentation

- **`tickets/.pre-existing-known.md`.** Its first entry is a `one-off` record for K3, a collection-modified race in `OperatorResolutionCache`, and its confirm protocol is written in terms of the harness: it names the smoke run's 8×15 concurrency step and its resolution-cache step as the reproductions, and tells a future agent to set the harness to print the innermost exception's stack. Deleting the harness makes that protocol unrunnable. Rewrite it against what exists now — the engine's own concurrency coverage in `tests/DAE.Server.Tests` — keeping the diagnostic the record exists for: if the failure returns, get the innermost exception's full stack and check whether it passes through `OperatorResolutionCache`, because a stack that does not is a different site rather than a regression of this fix. Keep the record's state as `one-off` and its date; do not re-date it.
- **`tickets/index-config.json`** drops `external/` from the code index deliberately, with a comment saying the entry is kept in case a vendored binary ever arrives again. Check whether it also names `tools/net-spike/`; if it does, that entry goes with the folder.

## Also closes out `hygiene-vendored-binaries`

That work item — "final sweep over `external/`: either it is empty, or each remaining file has a recorded reason" — is finished, and the only thing left is to say so. Both halves are answered. `37.5-ui-editor-and-docking` replaced the last checked-in third-party binary with the `ICSharpCode.TextEditorEx` package on 2026-11-30, emptying `external/` and removing the directory. `installer-msi` deleted `Setup/`, whose 3.1-era file list was the one remaining place such a binary was still named — `ICSharpCode.TextEditor.dll` beside `Ascend.dll`, `Ascend.Resources.dll`, `Ascend.Windows.Forms.dll`, `WeifenLuo.WinFormsUI.Docking.dll` and an old `Npgsql.dll`, all six long gone from the tree — and replaced it with a harvest of the install image.

The audit was repeated 2026-12-01: `git ls-files` finds no tracked `.dll`, `.exe`, `.so`, `.lib` or `.msi` anywhere outside `legacy/`, and `installer/msi/Files.wxs` names none of the six. The three binaries that remain — `legacy/libraries/ADOConnection/adodb.dll` and two under `legacy/libraries/PHINVADS.Core/` — are inside the parked tree, in no build and consumed by nothing, which is the recorded reason the item asks for.

This closure is folded in here rather than filed as its own ticket because the work is two table rows in the document this ticket is already rewriting, and two tickets editing one table is worse than one. Repeat the `git ls-files` audit yourself rather than taking the paragraph above on trust, then:

- mark the WS12 work-item row for `hygiene-vendored-binaries` (`docs/modernization-plan.md:788` area) done, stating what the audit found and when, and **remove its claim that `debt-ws12-hygiene-later` holds the sweep** — that plan ticket no longer exists, and a dangling pointer to it is the one way this closure fails a future reader;
- mark the **Tracked third-party DLLs and executables** row in the WS12 size table done, naming decision D11 as satisfied;
- leave `tickets/index-config.json`'s `external/` entry alone, for the reason its own comment gives.

## Edge cases & interactions

- **Something in CI running the harness.** `.github/workflows/` does not, as of 2026-12-01 — the harness needs a work directory outside the repository, which is why it was always run by hand. Re-grep `.github/workflows/` before deleting, and report what you find.
- **`__pycache__` and the gitignore.** The folder holds compiled Python that may or may not be tracked. Check with `git ls-files` and make sure nothing is left behind under `tools/` after the deletion.
- **The resource-name fixture must be in place first.** `test-engine-resource-names` is the `prereq:`, but confirm it concretely: the fixture exists in `tests/DAE.Server.Tests` and passes, in Debug and Release. If it is absent, stop — do not delete the only existing form of that check on the strength of a ticket slug.
- **`Directory.Build.targets` naming one fewer project.** That list exists to exempt projects from something; dropping an entry can change what applies to the ones left. Read the surrounding comment, confirm the setting's effect on the remaining projects is unchanged, and build both configurations.
- **Appendix A's internal links and anchors.** The appendix is cited from the plan and cites paths of its own, including a pre-move path table. Editing its opening paragraph can break an anchor; run the documentation link checker.
- **Word caps.** Both checked documentation sets have word limits — 1,500 for the architecture pages and 4,000 for the migration-notes pages. This ticket edits neither set, but `AGENTS.md` and the plan are long files and an edit that moves text between them can push a page over. Run `python tools/docs-size-check/check_size.py` and report its output either way.
- **No migration-notes entry is owed.** The harness is a development tool in no shipped artifact; no application, deployment script or custom extension can contain a reference to it. Say so in the handoff rather than leaving the reader to wonder.
- **Deleting evidence is irreversible in the working tree only.** Everything here stays in git history, and Appendix A keeps the results. That is the whole argument for the deletion, and the Appendix A edit is what makes it true — do not skip it.

## Tests

No new test. The harness is in no build and no test run; its one irreplaceable check is ported by the prerequisite ticket. The acceptance check is that the build and the suite are unaffected and that the documentation gates pass.

## TODO

- Confirm the gate: every entry in `tools/net-spike/projects.txt` appears in `Dataphor.slnx`, and the resource-name fixture from `test-engine-resource-names` exists and passes in Debug and Release.
- Grep `.github/workflows/`, `tools/`, `tickets/index-config.json` and `.gitignore` for `net-spike` and report every hit before deleting.
- Delete `tools/net-spike/` entirely, `__pycache__` included, and confirm nothing of it is left tracked under `tools/`.
- Update `AGENTS.md`: the `tools/` layout-table row, the *Build and test* passage, and the conversion-recipe `PATCHES` bullet — preserving the `WFO1000` point if it is not already recorded at the suppression in `Directory.Build.props`.
- Update `Directory.Build.targets:51`, checking the remaining list still reads correctly and the setting's effect on the other projects is unchanged.
- Update `docs/modernization-plan.md` at lines 5, 206, 227, 788 and 857, pointing the evidence references at Appendix A.
- Change Appendix A's reproduce instruction to say the harness is deleted and name the deleting commit; keep the results.
- Rewrite the K3 confirm protocol in `tickets/.pre-existing-known.md` against the engine's own concurrency coverage, keeping the `OperatorResolutionCache` stack-check diagnostic, the `one-off` state and the original date.
- Repeat the vendored-binary audit (`git ls-files` for binary extensions outside `legacy/`, and a search of `installer/msi/Files.wxs` for the six names), then mark the `hygiene-vendored-binaries` work-item row and the **Tracked third-party DLLs and executables** size-table row done — removing the row's pointer to the now-deleted `debt-ws12-hygiene-later`.
- Preserve each edited file's line endings, indentation and byte-order-mark state. No migration-notes entry; say so in the handoff.
- Build Debug and Release (`dotnet build Dataphor.slnx`, then `-c Release`), run the resource-name fixture and the four `tests/UI.Tests` resource fixtures, and run `python tools/docs-size-check/check_size.py`, `python tools/docs-migration-notes/check_notes.py` and the documentation link checker from `.github/workflows/docs.yml`. Name the filters used in the handoff.
