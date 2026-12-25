description: One automated check now starts the development environment, connects it to a server and runs a script, so the build fails if the tool the product's own developers use stops working.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/UI.Tests/DesktopProgramProcess.cs (new), tests/UI.Tests/DataphoriaProcess.cs (new), tests/UI.Tests/DataphoriaSmokeTest.cs (new), tests/UI.Tests/WindowsClientProcess.cs, tests/UI.Tests/WindowsClientSmokeTest.cs, tests/UI.Tests/AttachedDataViewTest.cs, tests/UI.Tests/UI.Tests.csproj, tests/TestFixtures/HostedInstance.cs, AGENTS.md, docs/modernization-plan.md, docs/contributing/running-the-samples.md
difficulty: medium
----
# The Dataphoria half of the user-interface smoke test

No product code changed. Nothing an application or an extension could notice, so there is no migration note.

## What was built

- **`DesktopProgramProcess`** (new, abstract): everything that was in `WindowsClientProcess` and was not about the client. Most of it is moved text; the differences are listed under *What differs from the moved code*, and those are what to read closely.
- **`WindowsClientProcess`**: only its two command-line arguments are left. `WindowsClientSmokeTest` changed in its comments alone.
- **`DataphoriaProcess`** (new): a private user profile holding a seeded `ScratchPad.d4`, the check that this machine can be redirected, and an instance list with one entry.
- **`DataphoriaSmokeTest`** (new), one case.

## The test added, and what it verifies

`DataphoriaSmokeTest.DataphoriaConnectsAndExecutesAScript`: the shipped `Dataphoria.exe` starts, connects through its connect form, registers `Frontend` for itself, opens the scratch pad, merges the script editor's *Script* menu and *Execute* button into the shell, runs the script, and shows a row in the result pane. The row's value (`Josephine`) is not in the script, so finding it proves that it came from the server.

## The person's own files

Dataphoria opens and auto-saves the developer's real scratch pad unless it is redirected. Both guards of the ticket are in:

- `DataphoriaProcess.WhyItCannotBeIsolated()` is asked first in the one-time set-up, and the fixture reports Inconclusive before starting a server or a program. The constructor checks again and throws.
- The case waits for the script editor to hold exactly the seeded script before it invokes *Execute*.

## What differs from the moved code

- **A search of the desktop could throw in a healthy run.** `Windows()` let an `ElementNotAvailableException` out when one of the program's own windows closed during the search, which is what happens between the connect form and the shell. It hit one of the deliberate-failure runs below. Measured with a throwaway program whose windows opened and closed continuously: 40 of 296 searches threw; repeated up to five times, none of 232 gave up. Every search now goes through `Search`, which repeats. A desktop search that never succeeds throws instead of returning an empty list, because `WaitForWindowToClose` would read an empty list as a close.
- **A failure message containing a brace was lost.** `AssertionException` in this namespace means Dataphor's own class, which passes its message through `String.Format`; a diagnostic quoting D4 with a `{` in it would have become a `FormatException`. All failures now go through `Failure`, which names NUnit's class in full.
- **Waits are bounded by elapsed time.** They counted polls, so slow automation calls stretched the bound.
- **Every wait fails at once on the exception dialog or an exit.** The ticket asked for this in `WaitForElement`; `WaitForWindowToClose` shares the check.
- **An exception in an invoked control's handler** reached the case as a bare "No message provided". `Invoke` now reports it with the diagnostics.

These helper fixes have no automated test of their own; the evidence is the runs below.

## What was run

Filters, on `tests/UI.Tests` in Debug, after a clean `dotnet build Dataphor.slnx`: `FullyQualifiedName~DataphoriaSmokeTest`, `FullyQualifiedName~WindowsClientSmokeTest`, `FullyQualifiedName~AttachedDataViewTest`. All pass (1, 2 and 1 cases). Also three Dataphoria runs and two client runs at the same time, all passing. No other fixture of `tests/UI.Tests` was run, and nothing was run in Release.

**Deliberate failures**, each switched on by an environment variable in one temporary build. The sources were restored, and the rebuilt assemblies were checked to hold no trace of it.

| Fault | Result |
|---|---|
| Documents docked as `DockingWindow` (the merge regression `ui-dataphoria-port` found) | Fails: gave up after 30 seconds waiting for the `Script` menu item |
| The script names a missing table | Fails, carrying the server's own `Unknown identifier "General.UISmokeScriptSubjectMissing"` |
| The scratch pad holds other text, with braces in it | Fails before *Execute*, quoting what the editor holds |
| `Execute()` throws inside the invoke | Fails with the diagnostics |
| The registry value is judged not redirectable | Inconclusive with the reason, nothing started |

**Machine state.** Path, size and date of everything under `%APPDATA%\Alphora`, `%ProgramData%\Alphora` and the layout's `bin` (637 entries) were identical before and after, for passing and failing runs.

**Time.** Alone, the two smoke fixtures take 34 s and the client's one 20 s, so this adds about 14 s to the first test part, 8 s of it the case.

**Continuous integration.** Read from the test results of a passing run: both client cases and `AttachedDataViewTest`'s pass on `windows-latest` in Debug and Release, so that runner can show a window. The `NOTE:`s that left this open now say so.

## Known gaps

- The new case has not run on continuous integration yet; the first push is its first run there. It relies on that machine's application-data registry value being the Windows default, and reports Inconclusive if it is not.
- An invoke whose handler opens a modal dialog does not return until the dialog closes, and nothing here bounds it. Neither of this case's two invokes does that today. A change that made one do so would hang the case until the job's 90-minute limit. `Invoke`'s remarks and the fixture's `NOTE:` say never to do it.
- A real exception dialog and a program that exits were covered by reading the shared check, not by making them happen.
- As the ticket decided, there is no case for the first-run administrator password; the fixture's `NOTE:` has the reason.

## Documentation corrected

The `AGENTS.md` passage on `tests/UI.Tests` (nine fixtures reach a server, four copy libraries, the `USERPROFILE` rule), the L6, `test-ui-smoke` and `ui-dataphoria-port` rows of the plan, and `running-the-samples.md`, which also said in three places that no variable moves Dataphoria's own two files; `USERPROFILE` does. The size, link, migration-notes and path-hygiene checks pass.

## Review findings

**Read:** the implement diff, the two program helpers and the fixture in full, a whitespace-insensitive comparison of `DesktopProgramProcess` with the `WindowsClientProcess` it came from, and the product code the case depends on (`D4Editor`, `ScriptExecutor`, `PathUtility`, `Program`).

**Fixed in this pass (minor)**

- **A failure's own message could be lost while its diagnostics were gathered.** `Windows()` now throws when the desktop cannot be searched, and `Diagnostic` calls it several times, so such a throw would have replaced the failure being reported. `Diagnostic` now keeps the problem and notes that the rest could not be read. There is no test for it: it was found by reading and the failure was not produced.
- **`AGENTS.md`, the layout table's Dataphoria row**, still said that `ui-dataphoria-port` starts the program. It now names `DataphoriaSmokeTest`.

**Checked, nothing found**

- *Moved code:* no wait, guard or diagnostic was dropped; the differences are the ones the handoff lists.
- *Race between the outcome text and the result pane:* none. `ScriptExecutor` posts each result and then the finish from one thread, and `D4Editor` fills the pane before it sets the status text.
- *The person's own files:* the only files Dataphoria places in the user's application-data folder go through `PathUtility.UserAppDataPath` or the redirected alias folder, and no code it uses writes to the registry. `ImageCaptureForm` uses the local application-data folder, which this case never opens.
- *Clean-up:* an Inconclusive set-up starts nothing, a set-up that throws tears itself down, and every wait is bounded. An invoke is not, which the handoff and the code both say.
- *Tests:* one case, on a path nothing else covers; none to cut and none owed.
- *Documentation:* the plan rows, `running-the-samples.md` and the `AGENTS.md` passage agree with the code. The size, link, migration-notes and path-hygiene checks pass.

**Major findings:** none, so no ticket was filed. **New tripwires:** none; the two conditional concerns here (no first-run password case, a leaked program if the test host dies) already have a `NOTE:` at their sites.

**What was run:** a clean `dotnet build Dataphor.slnx`, then after the fix a rebuild of `tests/UI.Tests` and that whole project once in Debug, as the ring around a change to its shared helper. It ran as three concurrent parts, with the visible-window fixtures in one and the clipboard fixtures in another: 4 + 325 + 88 passed, which is all 417 tests discovered, in 83 s. The files under `%APPDATA%\Alphora`, `%ProgramData%\Alphora` and the layout's `bin` were identical before and after, and no program was left running. `tests/DAE.Server.Tests` was not run: the only shared file changed, `HostedInstance.cs`, changed in a comment.

**Still open:** the new case's first continuous-integration run (the *Build and test* workflow for the implement commit) had not finished when this was written, so that it passes there, and in Release at all, is not yet known.
