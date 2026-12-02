description: The temporary harness built at the start of the port, to prove the old code could run on the new runtime, is deleted now that the real build and test suite do everything it did, and the documents that told people to run it are updated.
architecture: docs/modernization-plan.md#ws12-repository-hygiene
files: tools/net-spike/ (deleted), AGENTS.md, Directory.Build.targets, docs/modernization-plan.md, docs/modernization-plan/appendix-a-spike-results.md, docs/contributing/running-the-samples.md, tickets/.pre-existing-known.md, tests/DAE.Server.Tests/EngineResourceTest.cs
----
## What landed

`tools/net-spike/` is gone - nine tracked files (`run.py`, `convert.py`, `summ.py`, `projects.txt`, `README.md`, `Smoke/` and `EngineCheck/`) and the untracked `__pycache__` beside them. No source file changed; no test was added or removed. Everything else in the change is documentation, one comment in `Directory.Build.targets`, one comment paragraph in `tests/DAE.Server.Tests/EngineResourceTest.cs`, and the K3 record in `tickets/.pre-existing-known.md`, whose confirm protocol is now written against `ConcurrentDDLTest` in `tests/DAE.Server.Tests` rather than against the harness's smoke run.

The gate the deletion needed - that the harness was no longer the only compile check for any project, and that its one irreplaceable check had a home - holds. `test-engine-resource-names` ported the embedded resource name comparison into `tests/DAE.Server.Tests/EngineResourceTest.cs`; the rest of what the harness did is what `dotnet build Dataphor.slnx` and the test suite do. Appendix A keeps the measurements and records that the tool is recoverable from git history, which is what makes deleting it safe.

`docs/modernization-plan.md` also marks the WS12 item `hygiene-vendored-binaries` done, with its audit repeated rather than assumed: that item had no ticket of its own on the board, and its plan row pointed at `debt-ws12-hygiene-later`, a plan ticket consumed by its own plan stage, so the row would otherwise have dangled.

See `ticket(implement): hygiene-remove-net-spike` for the implementation commit.

## Review findings

### Checked

- **The gate, re-derived independently of the handoff.** All 32 entries in the harness's deleted `projects.txt` appear in `Dataphor.slnx` (scripted path-by-path comparison against the file recovered from history: zero missing), so the harness generated no wrapper and was the compile check for nothing. 49 `.csproj` files are tracked outside `legacy/` and 48 are in the solution; the one left out is `installer/image/InstallImage.csproj`, so `AGENTS.md`'s new "every `.csproj` in the tree but one" is exact.
- **The `Directory.Build.targets` comment arithmetic.** Enumerated every project with `OutputType` `Exe` or `WinExe`: ten, of which seven ship in the install image (Cli, D4Runner, DAEServer, DAE.Service, ConfigurationUtility, Dataphoria, WindowsClient) and three do not (`tests/Dataphor.Benchmarks`, `tests/TestHarness`, `tests/Frontend.Client.WPF.Tests`). The edited comment's "three executables" and its unchanged "seven shipped programs" are both right, and the `PropertyGroup` is conditioned on `OutputType` rather than on that list, so dropping an entry changes nothing for the rest.
- **The rewritten K3 record points at tests that exist, and at the diagnostic it exists for.** Both named cases are in `tests/DAE.Server.Tests/ConcurrentDDLTest.cs`; `src/engine/DAE/Compiling/OperatorResolutionCache.cs` is the post-move path. Both report the innermost stack, as the record now promises: the direct test asserts on a `ConcurrentBag<Exception>`, which NUnit formats through `Exception.ToString()`, and `ConcurrentSessionsStoreTheirOwnScripts` formats each caught exception into its failure list with the exception itself rather than its message. Ran both - green.
- **The vendored-binaries audit, repeated.** `git ls-files` finds no tracked `.dll`, `.exe`, `.so`, `.lib` or `.msi` outside `legacy/`; the three inside it are `legacy/libraries/ADOConnection/adodb.dll` and two under `legacy/libraries/PHINVADS.Core/`, in the parked tree and in no build; `external/` does not exist; `installer/msi/Files.wxs` names none of the six 3.1-era binaries. Both WS12 rows are correctly marked done.
- **Nothing live still points at the deleted tool.** A tree-wide search for `net-spike`, `EngineCheck`, `run.py`, `convert.py` and `summ.py` leaves only deliberate past-tense references in `AGENTS.md`, the plan, Appendix A, `EngineResourceTest.cs` and the K3 record, plus archived tickets and run logs. Nothing in `.github/workflows/` ever ran it. `tickets/index-config.json` never named it, so there was no entry to remove, and its kept `external/` entry is explained at `AGENTS.md` where a JSON file cannot carry a comment. `tools/net-spike` and the stale `artifacts/bin/EngineCheck` and `artifacts/obj/EngineCheck` output are gone, and the working tree carries no untracked leftovers.
- **The recovery recipe in Appendix A works.** `git log --diff-filter=D -- tools/net-spike` lists three commits (earlier tickets deleted parts of the tree), and the appendix names the slug the right commit's message carries, so a reader can pick it. Naming the recipe rather than a hash is the better call: a rebase changes the hash and never the message.
- **The three judgment calls the handoff flagged.** All three accepted. The `WFO1000` point is safer than the handoff claimed: the suppression's reason and the 35-errors-in-`DAE.Client.Controls` measurement are at the suppression in `Directory.Build.props`, and the fact the handoff thought it was dropping - that a generated wrapper suppressed `WFO1000`, so a wrapper's 0 was never a promise of a clean conversion - is still recorded in Appendix A's compile-results paragraph. Keeping "Add the project to `Dataphor.slnx`" while cutting only the `PATCHES` half of that bullet is right; it sits in a run of four parallel "add the project to ..." steps.

### Found and fixed in this pass

- **Appendix A's body still described a live tool, and carried one claim the ticket's own gate contradicts.** The implementer updated the opening and the reproduce paragraph but left the rest in the present tense ("Source patches the spike applies", "The spike now builds every patched project", "so the spike builds it in place"), including a reference to `convert.py`'s `NoWarn` - a file that no longer exists - and, worse, "Since `ui-config-utility` the spike builds 31 of its 32 projects in place and **one** is still wrapped, `Dataphoria`". That was superseded by `ui-dataphoria-project`, which the same appendix's own Dataphoria row records, and it contradicts the all-32-in-place gate this ticket re-derived. Ten clauses rewritten to past tense, the wrapper count brought up to the deletion date, and the `convert.py` path replaced by what it did. No measured number was touched.
- **`docs/contributing/running-the-samples.md` attributed a count to a record that states a different one.** The reworded sentence read "the same 1,078 the baseline survey's spike harness counted", but Appendix A - the surviving record of that survey - records 1,080 operators; 1,078 was a later smoke run, measured 2026-11-29. A reader following the pointer would have met the mismatch. Reworded to name the smoke run and its date, number unchanged.
- **The `AGENTS.md` `tools/` layout row, the row this diff edited, listed six of the eight tracked tool directories.** `docs-migration-notes/` was missing - the gate the project rules require running after a migration-notes entry - and so was `docs-split-plan/`. Both added, the first pointing at the migration-notes bullet at the top of the same file, which already states the rule it checks.

### Majors, tickets filed

None. The diff changes no behaviour: two comments, the rest documents and one tess record. Nothing found reaches the filing bar, and no finding named a class-level invariant worth an architecture-first ticket.

### Tripwires

None recorded. The two conditional concerns in this area already have notes at their sites and neither revisit condition has tripped: the `NoWarn`-overwrites-the-suppression note in `Directory.Build.props`, and the `external/` entry kept in `tickets/index-config.json` with its reason at `AGENTS.md`. Nothing new here is conditional - the three findings above were simply wrong and are fixed.

### Tests

**None added, none removed, none owed.** The harness was in no build and no test run, and its one check with no replacement was ported by `test-engine-resource-names`, which owns that fixture. The one review claim worth verifying - that the rewritten K3 record names real, passing tests whose failure output carries the stack the protocol asks for - was verified by reading and running those tests, which is the right layer for it; a new test would have pinned nothing a document says.

### Migration notes

**No entry owed, explicitly.** The harness was a development tool in no shipped artifact, so no application, deployment script, catalog rebuild script, form document or custom C# extension can contain a reference to it and there is no `Look for` string to give. Nothing public changed; the only non-documentation edits are two comments.

### Source hygiene

Every file edited in this pass was CRLF with no byte-order mark, and the edits went through a script that reads and rewrites bytes, asserting each replacement matched exactly once, so line endings and byte-order-mark state are unchanged. Nothing was reformatted or re-encoded.

## Validation

One ring wider than the implement stage, which is as wide as this diff reaches.

- `dotnet build Dataphor.slnx` and `-c Release`: **0 errors, 204 warnings** in each - the same count in both, as before the change.
- `dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~EngineResourceTest|FullyQualifiedName~ConcurrentDDLTest"` - 7 passed, 48 s (Debug). Release, `EngineResourceTest` alone - 3 passed. `ConcurrentDDLTest` is in the set because the rewritten K3 record now names two of its cases.
- `dotnet test tests/UI.Tests --filter "FullyQualifiedName~ControlResourceTest|FullyQualifiedName~DataphoriaResourceTest|FullyQualifiedName~FrontendClientResourceTest|FullyQualifiedName~WindowsClientResourceTest"` - 20 passed.
- `python tools/docs-size-check/check_size.py` - 42 files, 0 over the limit. `python tools/docs-link-check/check_links.py docs` - 545 files, 4,006 links, 0 errors, run again after the Appendix A rewrite. `python tools/docs-migration-notes/check_notes.py` - 247 entries on 18 pages, 0 errors.
- **Not run, with the reason:** the rest of `tests/DAE.Server.Tests` and `tests/UI.Tests`, and the D4 coverage scripts. The diff contains no executable change, so the neighbouring fixtures have no regression surface from it, and CI runs the whole suite in Debug and Release on the push.

No pre-existing failure surfaced.
