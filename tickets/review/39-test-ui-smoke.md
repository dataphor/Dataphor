description: An automated check now starts the real desktop client against a real server, opens a form and saves a row through it, so the build notices if the user interface stops working. Two supporting changes made it possible: the client can be pointed at a private list of server connections, and the machinery for starting a server in a test moved somewhere both test projects can reach it.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/UI.Tests/WindowsClientSmokeTest.cs, tests/UI.Tests/WindowsClientProcess.cs, tests/UI.Tests/UI.Tests.csproj, tests/TestFixtures/Dataphor.TestFixtures.csproj, tests/TestFixtures/HostedInstance.cs, tests/TestFixtures/OutOfProcessInstance.cs, tests/TestFixtures/TestFixtureEnvironment.cs, tests/TestFixtures/TestInstanceLayout.cs, tests/DAE.Server.Tests/TestEnvironment.cs, tests/DAE.Server.Tests/TestServerInstance.cs, tests/DAE.Server.Tests/AliasManagerTest.cs, tests/DAE.Server.Tests/DAE.Server.Tests.csproj, src/client/DAE.Client/AliasManager.cs, tests/UI.Tests/AttachedDataViewTest.cs, tests/UI.Tests/ClipboardActionTest.cs, Dataphor.slnx, tools/coverage-report/areas.json, docs/migration-notes.md, docs/modernization-plan.md, docs/architecture/on-disk.md, docs/contributing/running-the-samples.md, AGENTS.md
difficulty: medium
----
# Review: layer L6, the user-interface smoke test

Three changes, in the order they depend on each other. All of it builds clean in Debug and Release, and the whole suite passes in parts.

## 1. `AliasManager.AliasDirectory` and `DATAPHOR_ALIAS_DIRECTORY`

`src/client/DAE.Client/AliasManager.cs`. A static property and an environment variable that point a client process at an alias list of its own, mirroring `InstanceManager.InstanceDirectory` (same resolution order — property, then variable, then today's behaviour; the variable read per resolution rather than cached; setting it discards the loaded list; setting it to null or empty returns to resolving the variable and then the default).

Two things a reviewer should check hardest:

- **The getter answers `null` where no override is in force**, because the default behaviour is a *pair* of files and there is no single folder to name. `InstanceManager`'s getter always answers a path, so this is the one place the two do not mirror. The alternative — answering the user-level folder — would have been a lie.
- **With an override in force there is one file, not the machine-and-user pair.** `Load` reads it; `Save` writes every alias into it whatever each alias's `IsUserAlias` says, because there is no second file for the rest to go to. The default path is a separate branch and is byte-for-byte what it was.

It is a public surface and an environment variable, so there is a `docs/migration-notes.md` entry, a row on `docs/architecture/on-disk.md`, and a new section in `docs/contributing/running-the-samples.md` step 6 (which previously said there was no way to do this and named this ticket).

## 2. `tests/TestFixtures` (assembly `Dataphor.TestFixtures`)

A new `net10.0` library both test projects reference, holding what they share:

- `HostedInstance` — a server hosted in the test process, moved from `tests/DAE.Server.Tests`, made public, and given **one new argument**: the layout libraries to copy into the instance's library folder. Every existing caller passes none, as before.
- `OutOfProcessInstance` — the server-as-a-separate-program fixture, moved and made public.
- `TestFixtureEnvironment` — the temporary-directory, runtime-layout and library-copying half of `TestEnvironment`, moved. **`TestEnvironment` forwards every member that moved**, so not one of the ~50 call sites in the engine suite changed; what stayed with it is the repository and goldens paths (recorded in *its* assembly) and the database-server settings. `Dataphor.TestFixtures.csproj` now records `DataphorLayoutDir` and `DataphorTestHarnessPath`, and `DAE.Server.Tests.csproj` no longer does.
- `TestInstanceLayout` — the four constants describing a test instance's folders and catalog store. `TestServerInstance`'s four of the same names are forwarders.

`tests/UI.Tests/HostedServerInstance.cs` — the 180-line copy `test-ui-attached-data-view` had to make — is **deleted**, and `AttachedDataViewTest` and `ClipboardActionTest` are on the extracted class.

**The existing suite is the proof this move is faithful**, which is why the whole suite ran. Note for the reviewer: the ticket asked for the move to be its own commit. The runner commits once per ticket, so it is not — the move, the one new constructor argument and the smoke test are in one commit. Reading it as a move is therefore harder than it should be; `git log --follow` on the two moved files still works because they were moved with `git mv`.

## 3. `WindowsClientSmokeTest` — the alarm

`tests/UI.Tests/WindowsClientSmokeTest.cs` (the cases) and `tests/UI.Tests/WindowsClientProcess.cs` (starting and driving the client). `UI.Tests.csproj` gained `UseWPF` — **not for WPF**: the in-box `System.Windows.Automation` is in the Windows Desktop framework's WPF profile, so that property is how a project reaches the UI Automation client without a package. The project file says so.

How the fixture stands a client up with no machine state:

- A `HostedInstance` carrying `Frontend` and `SimpleDevice`, in the test process.
- Over a second session: `EnsureLibraryRegistered('Frontend')`, a two-column table in `General`, one row, and `Frontend.AddApplication` with `.Frontend.Derive('General.UISmokeCustomer', 'Browse')` as the start document.
- A single-file alias list written directly with the serializer (never through the static `AliasManager`, so no other fixture in the process is disturbed), found by the child through `DATAPHOR_ALIAS_DIRECTORY`.
- `WindowsClient.exe` started out of a copy of the layout's `bin`, with `-alias` and `-application`, and with `TEMP`, `TMP` and `DATAPHOR_INSTANCE_DIRECTORY` pointed under the run folder.

### Tests added, and what each one verifies

| Test | What it would catch |
|---|---|
| `AliasManagerTest.AnExplicitAliasDirectoryBeatsTheEnvironmentVariableAndBothBeatTheDefault` | The resolution order, including that no override answers null and that clearing the property falls back to the variable — the branch a test restoring what it changed depends on |
| `AliasManagerTest.ASavedAliasListIsReadBackFromTheOverriddenDirectoryAsOneFile` | That the redirection reaches the file rather than only the resolved string, and the single-file rule: the folder holds exactly one `Aliases.config` |
| `WindowsClientSmokeTest.TheClientStartsAndShowsAnApplicationsDerivedBrowseForm` | The client not starting at all, or starting and failing to build the form. Crosses the alias list, the protocol, the catalog, the derivation engine, the document pipe, the Frontend node tree and the Windows renderer. Asserts the window `Browse UISmokeCustomer` is up with the four triggers derivation puts on a browse page |
| `WindowsClientSmokeTest.AnEditFormOpenedFromTheBrowseFormSavesARow` | A browse-edit-save that no longer reaches the database. Invokes the Edit trigger, asserts the derived edit form opened on the row the fixture inserted (`Joe`), changes it, accepts the form, waits for it to close, and reads the new value back **over a second session** |

No other test was added. In particular nothing pins the layout or the appearance of a form.

### What to validate by hand, if you want to see it

```
dotnet build Dataphor.slnx
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~WindowsClientSmokeTest"
```

Two client windows flash up on the desktop and go. To watch one, set `DATAPHOR_TEST_LOGGING=1`, which also keeps the run folder (the client's copy of `bin`, its alias file, the server's catalog and log). To see the failure path, change `BrowseFormTitle` to something the client will never show: the case fails in 120 seconds with the automation tree in the message and a screenshot attached to the test result.

## Measured, so the reviewer need not re-measure

- **No machine state.** Every file under `%ProgramData%\Alphora`, `%APPDATA%\Alphora` and `%LOCALAPPDATA%\Alphora` was listed (path, size, modification time) before and after a whole run of the fixture, and so was every file of the runtime layout: **0 added, 0 removed, 0 changed** in all four trees. No `%TEMP%\Dataphor` folder is created either — the client's document cache follows the `TEMP` the child is given.
- **Invoke and value patterns do reach this client**, both a derived trigger and the `Accept` tool-strip button, and `ValuePattern.SetValue` on the data-aware text box reached the data link (the row was saved). This is what `ui-windows-client-runs` could not get from synthetic input.
- **`DBGrid` exposes no cell to automation.** The browse form's whole grid is one `Pane` with a scrollbar. So what the browse form is *showing* can only be read through a form opened on its current row — which is why the second case, not the first, is the one that proves the row was there.
- **A form the client opens from another form is an owned window**, and automation puts it under its owner rather than under the desktop. A case looking only at the desktop's children never finds the edit form; `WindowsClientProcess.Windows()` looks at both.
- **The exception dialog titles itself after the exception's own type** (`Alphora.Dataphor.Frontend.Client.ClientException`, …) and falls back to its `Error` resource only for a null exception, so it is recognized by its Details button and its text becomes the failing assertion's message. Two real failures were diagnosed from exactly that during the work: the application has to be bound to a library whose requisite closure holds a `Windows.NodeTypes` document (`Frontend`, not `General`, or the client ends at `ClientException` 201140), and a start document is a D4 string holding D4 string literals and has to be written in double quotes.
- **Wall clock** (warm, on the slow machine class): the two cases alone 7 s; `tests/UI.Tests` 23 s with them and 11 s without, so they add about **12 s** to the first test part.

## Test parts

All five pass. Wall clock, one run each, in order: **3 m 36 s**, 3 m 28 s, 4 m 05 s, 6 m 08 s, 5 m 38 s. Part 1 was 5 m 43 s on a second run straight after a clean rebuild, with `DAE.Server.Tests` reporting 5 m 29 s against 3 m 31 s warm — which is the run-to-run spread `AGENTS.md` warns about on this machine rather than anything this change did. **No part was split**: the 12 s the new cases add is not what would take part 1 past six minutes, and the best-of-two figure for it is 3 m 36 s. The two coverage parts (4 and 5) measured near six minutes, which is also inside the range `AGENTS.md` records for them and is nothing to do with this ticket.

## Honest gaps — read these first

- **The plan's third case is not here.** *"Dataphoria starts, executes a script"* cannot be written: `src/windows/Dataphoria` is a legacy project, is not in `Dataphor.slnx`, and does not compile on .NET 10. Filed as `tickets/backlog/debt-test-ui-smoke-dataphoria.md` behind `ui-dataphoria-port`. So this ticket delivers **two** cases where the ticket asked for three or four, and the second half of gate G3 is untouched.
- **The subject is the fixture's own table, not a sample library.** The plan's wording is "on a sample library". A sample with data in it needs its device, its generators and a particular registration order (`docs/contributing/running-the-samples.md` is a page of it), which is a lot of setup to make the question "does a derived form still open and save" no sharper. If the reviewer disagrees, the cheapest change is to register `TestFramework.Controls` and use `Sample.DetailAdd` or `Sample.Forms` through `SetupSampleApplications`; it would add seconds and a dependency on that script staying correct.
- **Whether continuous integration can show a window is still unknown.** These cases need a session that can create one, and on a session that cannot they **fail rather than skip** — the form never appears and the wait times out. The first CI run of this fixture is what answers it. A `NOTE:` at the fixture says what to do if it cannot: report a skip with the reason from the fixture's setup, never weaken the assertions and never skip the fixture silently. `AttachedDataViewTest` already carries the same open question.
- **Synthetic mouse input was not re-measured.** The ticket asked whether clicking works now that the client is resolution-aware. This pass did not find out: it needed no click, so it made none. What it establishes is the narrower and more useful fact that the accessibility bridge reaches the control's own handler. The grid's column and row drag and drop, which needs a real press-move-release, is therefore still unknown in both directions — unchanged from `ui-windows-client-runs`.
- **A test host that dies without running its teardown leaves the client running.** The out-of-process server fixture's child also stops when its standard input reaches end of file; the client reads no input and has no such path. Recorded as a `NOTE:` at `WindowsClientProcess.Kill` with what it would take (a Windows job object with kill-on-close) and why it is not worth doing until a leaked client is actually seen.
- **One leftover folder per run, as before.** `%TEMP%\Dataphor.Tests\<run>` survives a run because the in-process server loaded `Frontend.Server.dll` out of its library copy and the file stays mapped until the process exits; the next run sweeps it. That is `TryDeleteDirectory`'s documented behaviour and not new — but this fixture is the first in `tests/UI.Tests` to carry a library, so it is the first to leave one there. The client's 67 MB copy of `bin` *is* removed, in `WindowsClientProcess.Dispose`.

## Angles worth taking in review

- **The forwarding in `TestEnvironment`.** It is a large mechanical change (~160 lines of implementation replaced by ~45 lines of forwarders). The suite passing is the evidence, but the thing to look for is a member that should have moved and did not, or a doc comment that now describes the wrong class.
- **`HostedInstance`'s fifth constructor argument.** The four-argument overload delegates with `new string[0]`; check that no existing caller changed behaviour and that the overload set is not ambiguous for any call in the tree.
- **The `Diagnostic` methods have a side effect**: they take a screenshot and attach it to the running test. Every call site is a failure path and every `Assert.That` uses the lazy message overload, so nothing is captured on a passing run — worth confirming, because the opposite would leave a PNG per assertion in the test output folder.
- **The constants the smoke test matches on** — `"Browse UISmokeCustomer"`, `"Edit UISmokeCustomer"`, `"Edit..."`, `"Accept"`, `"Name"`, and the four browse actions — are all derivation output or `Frontend.Client.Windows` resource text, spelled in the test because this project does not compile against those resources. Each is measured, not guessed, but they are the thing that will rot first if derivation's titling changes.
- **Whether the two `AliasManagerTest` cases are the right two.** They cover the resolution order and the single-file rule. They do not cover the default two-file path, which is unchanged and has no test — deliberately: writing one means writing to `%ProgramData%` and the user's folder, which is the whole thing this change exists to avoid.
