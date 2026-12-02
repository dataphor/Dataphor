description: The temporary harness built at the start of the port, to prove the old code could run on the new runtime, is deleted now that the real build and test suite do everything it did, and the documents that told people to run it are updated.
architecture: docs/modernization-plan.md#ws12-repository-hygiene
files: tools/net-spike/ (deleted), AGENTS.md, Directory.Build.targets, docs/modernization-plan.md, docs/modernization-plan/appendix-a-spike-results.md, docs/contributing/running-the-samples.md, tickets/.pre-existing-known.md, tests/DAE.Server.Tests/EngineResourceTest.cs
difficulty: medium
----
## What landed

`tools/net-spike/` is gone — `run.py`, `convert.py`, `summ.py`, `projects.txt`, `README.md`, `Smoke/`, `EngineCheck/` and the untracked `__pycache__` beside them (nine tracked files, staged as deletions; `git ls-files tools/ | grep -i spike` finds nothing). The stale build output of the deleted project, `artifacts/bin/EngineCheck` and `artifacts/obj/EngineCheck`, went with it; `artifacts/` is git-ignored, so that is tidying rather than a tracked change. No source file changed and no test was added or removed. One comment line in a build file and one comment paragraph in a test fixture changed; everything else is documentation and one tess record.

### The gate, re-derived rather than trusted

- **Every project the harness listed builds in place.** All 32 entries in its `projects.txt` appear in `Dataphor.slnx` (checked by reading both files and comparing, path by path — zero missing), so the harness generated no wrapper and was the compile check for nothing. The solution holds 48 projects; 50 `.csproj` files are tracked outside `legacy/`, and with `EngineCheck` deleted the two left out of the solution become one: `installer/image/InstallImage.csproj`. That is the number `AGENTS.md` now states.
- **The one irreplaceable check exists and passes.** `tests/DAE.Server.Tests/EngineResourceTest.cs` (from `test-engine-resource-names`, the prerequisite) runs green in Debug and Release — 3 cases.
- **Nothing in CI ran the harness.** `grep` over `.github/workflows/` for `net-spike`, `run.py`, `convert.py` and `summ.py` finds nothing; it needed a work directory outside the repository and was always run by hand.
- **`tickets/index-config.json` never named it.** Its `exclude` list is `legacy/`, `Utilities/`, `external/` and one test-documents folder, so there was no entry to remove. `external/` is untouched, for the reason given at `AGENTS.md:224` — which is where that reason lives, not inside the JSON, which cannot carry a comment.

### Documentation and records

- **`AGENTS.md`** — the `net-spike/` clause is out of the `tools/` layout-table row; the *Build and test* passage (the two commands and the paragraph describing the wrapper build, the smoke, concurrency and resolution-cache numbers, and the `README.md` link) is deleted, and the sentence before it now says every `.csproj` but **one** rather than two.
- **`Directory.Build.targets`** — the comment that listed four executables the install image does not ship now lists three, without `tools\net-spike\EngineCheck`. The `PropertyGroup` is conditioned on `OutputType`, not on that list, so dropping an entry changes nothing for the remaining projects; both configurations build.
- **`docs/modernization-plan.md`** — six places. Line 5 and line 206 (the reorganization proof) now point at Appendix A, which keeps the results; line 227's reference to the generator is replaced by the two embedded-resource-name cases it got wrong, with `EngineResourceTest.cs` named as where the names are recorded; line 356's tense; the WS12 work-item row for this item marked done; line 858's "a new item" reworded so the board-cut note reads as history.
- **`docs/modernization-plan/appendix-a-spike-results.md`** — the results are kept unchanged. The opening no longer claims the spike "still measures" anything, and the reproduce instruction says the harness is deleted and how to recover it from history.
- **`tickets/.pre-existing-known.md`** — the K3 record's confirm protocol is rewritten against `tests/DAE.Server.Tests/ConcurrentDDLTest.cs`: `OperatorResolutionCacheAllowsConcurrentAddAndClear` (8 threads of add against clear for 500 ms — the deterministic reproduction) and `ConcurrentSessionsStoreTheirOwnScripts` (the concurrent create/drop DDL run the harness's 8×15 step was). The diagnostic the record exists for is intact: get the innermost exception's full stack, and a stack that does **not** pass through `OperatorResolutionCache` is a different site rather than a regression. State stays `one-off`, date stays 2026-11-14, and the fixed file's path is updated to its post-move location with the pre-move path kept in parentheses.

### Also closed out: `hygiene-vendored-binaries`

The audit was repeated, not taken on trust. `git ls-files` finds no tracked `.dll`, `.exe`, `.so`, `.lib` or `.msi` anywhere outside `legacy/`; the three inside it are `legacy/libraries/ADOConnection/adodb.dll` and two under `legacy/libraries/PHINVADS.Core/`, in the parked tree, in no build and consumed by nothing. `installer/msi/Files.wxs` names none of the six 3.1-era binaries. `external/` does not exist. Both the WS12 work-item row and the **Tracked third-party DLLs and executables** size-table row are marked done, the latter naming D11 as satisfied, and the row's pointer to the deleted `debt-ws12-hygiene-later` plan ticket is removed.

## Three judgment calls to check

- **The `WFO1000` point was not re-homed, and that is deliberate.** The ticket named two facts that had to survive the passage's deletion. The second — that `WFO1000` is suppressed for the repository with its reason — is already stated at the suppression itself in `Directory.Build.props`, including the measurement the first fact cited (35 errors in `DAE.Client.Controls`, 2026-11-28), so the ticket's own instruction applies: "this passage only needs to stop existing". The first fact — that a generated wrapper suppressed `WFO1000` too, so a clean wrapper build was never a promise of a clean conversion — is a fact about wrappers, and there are no wrappers and nothing left to convert. If a reviewer thinks it should be recorded anyway, the place is beside the suppression, not in *Build and test*.
- **The conversion-recipe bullet was reduced, not deleted.** The ticket said the bullet goes; its first sentence, "Add the project to `Dataphor.slnx`", is a live instruction with nothing to do with the harness and sits in a list of four parallel "add the project to …" steps, so only the `PATCHES` half was cut.
- **Appendix A names the deleting commit by recipe, not by SHA.** The commit does not exist while this ticket runs, so the appendix carries `git log --diff-filter=D -- tools/net-spike` plus the slug the commit message will contain. If a reviewer prefers the literal SHA, it is knowable after this stage commits.

## Four references the ticket did not list, fixed here

All four pointed at the deleted tool and would otherwise dangle. They are small, but a reviewer should confirm the rewording is right rather than assume the ticket's list was complete.

- `AGENTS.md`, the conversion recipe's resource bullet: "as the engine check does for the converted assemblies" → `EngineResourceTest` in `tests/DAE.Server.Tests`.
- `docs/contributing/running-the-samples.md:294`: "the same 1,078 the engine-check spike counts" → "the same 1,078 the baseline survey's spike harness counted before it was deleted". (That by-hand IDE check matched the harness's *smoke* count of 1,078; `EngineCheck` itself counted 1,058 on a bare engine, so the original sentence named the wrong half of the harness. Only the tense and the pointer were changed, not the number.)
- `docs/modernization-plan.md:356` and the fixture's own comment, both saying `hygiene-remove-net-spike` "deletes" the harness → "deleted".
- `docs/modernization-plan/appendix-b-inventory.md:25` mentions the spike in the past tense about a measurement and was left alone.

## What to validate

Nothing here changes behaviour, so the acceptance check is that the build, the suite and the documentation gates are unaffected, and that no reference to the harness is left pointing at nothing.

- `dotnet build Dataphor.slnx` and `-c Release`: **0 errors, 204 warnings each** (the same count in both, and the same as before the change — the only build-file edit is a comment).
- `dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~EngineResourceTest|FullyQualifiedName~ConcurrentDDLTest"` — 7 passed, 43 s (Debug). Release, `EngineResourceTest` alone — 3 passed. `ConcurrentDDLTest` is in the set because the K3 record now names two of its cases; running it confirms the rewritten record points at tests that exist and pass.
- `dotnet test tests/UI.Tests --filter "FullyQualifiedName~ControlResourceTest|FullyQualifiedName~DataphoriaResourceTest|FullyQualifiedName~FrontendClientResourceTest|FullyQualifiedName~WindowsClientResourceTest"` — 20 passed in Debug and in Release.
- `python tools/docs-size-check/check_size.py` — 42 files, 0 over the limit (23 architecture pages at 1,500 words, 19 migration-notes pages at 4,000). Neither checked set was edited, and `AGENTS.md` and the plan are in neither, but the plan and `AGENTS.md` both got *shorter*, so nothing moved toward a cap.
- `python tools/docs-link-check/check_links.py docs` — 545 files, 4,006 links, **0 errors**, run after every edit including the Appendix A rewrite (its opening paragraph was the one with anchor risk).
- `python tools/docs-migration-notes/check_notes.py` — 247 entries on 18 pages, 0 errors.

A reviewer wanting one more ring: the rest of `tests/DAE.Server.Tests` and `tests/UI.Tests` are untouched by this diff, so the neighbouring fixtures carry no regression risk from it; CI runs everything in both configurations on the push.

## Tests

**None added, and none owed.** The harness was in no build and no test run, and its one check with no replacement was ported by the prerequisite ticket, which owns that fixture. The three documentation gates are the check for the documentation half.

## Migration notes

**No entry owed, explicitly.** The harness was a development tool in no shipped artifact: no application, deployment script, catalog rebuild script, form document or custom C# extension can contain a reference to it, so there is no `Look for` string to give. Nothing public changed — the only non-documentation edits are a comment in `Directory.Build.targets` and a comment in a test fixture.

## Source hygiene

Every edited file was CRLF with no byte-order mark except `tests/DAE.Server.Tests/EngineResourceTest.cs`, which has one; all edits went through a script that reads and rewrites bytes, preserving each file's line endings and byte-order-mark state, and asserts each replacement matched exactly once. No file was reformatted or re-encoded.
