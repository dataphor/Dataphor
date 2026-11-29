description: Add a small set of automated checks that actually start the desktop client and the development environment, drive them like a person, and fail the build if either stops working — the last layer of the test plan, and the only one that watches the user interface.
prereq: ui-windows-client-runs
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/UI.Tests/, tests/DAE.Server.Tests/OutOfProcessInstance.cs, tests/DAE.Server.Tests/HostedInstance.cs, tests/TestHarness/Program.cs, src/client/DAE.Client/AliasManager.cs, src/windows/WindowsClient/Start.cs, Dataphor.slnx, docs/migration-notes.md, docs/modernization-plan.md
difficulty: medium
----
# Layer L6: user-interface smoke tests

The last layer of the WS3 test plan, held with WS6 because it needs the client to run. The plan's specification for it: *"Windows client starts, opens a derived browse and an edit form on a sample library, saves a row; Dataphoria starts, executes a script"*, with *"UI Automation, few tests, run on CI's interactive session"*. Every other layer tests the product with its user interface absent; this one is the only thing that notices when the client stops starting.

Keep it small on purpose. Three or four cases, each of which fails loudly and for an obvious reason, are worth more than a suite of brittle ones: the value is the alarm, not the coverage.

## Three things have to be in place first

**1. A private alias list, which needs a small product change.** The client finds its server through the *alias list*, and `AliasManager` reads it from two fixed places — a machine-wide file under the common application-data folder and a per-user one under the user's — with no override. That is machine state, and `test-client-server-cursors` already ruled writing it out of bounds for a test, which is one of the reasons the old client test project was deleted rather than fixed (known defect K18). So add an override, mirroring the one `host-instance-directory` gave the instance list exactly:

- `AliasManager.AliasDirectory`, a static property resolved on each read in the order *value set here*, then the environment variable `DATAPHOR_ALIAS_DIRECTORY`, then today's behaviour; setting it discards the loaded list so the next load reads the new folder; setting it to null or empty returns to resolving the variable and then the default, which is how a test restores what it changed. `InstanceManager.InstanceDirectory` carries all of this with the reasoning in its own remarks — follow it, including that the variable is read per resolution rather than cached.
- When the override is in force there is **one** alias file in that folder, not the machine-and-user pair: a private configuration is private, and the machine-level save path (which deliberately swallows `UnauthorizedAccessException`) has nothing to do in a temporary folder. Say so in the remarks.

This is additive — a new property, a new variable, no change to the default paths — and it is useful beyond the test (a portable client, side-by-side configurations), but it is a public surface and an environment variable, so it gets a `docs/migration-notes.md` entry.

**2. A server the test can start that writes no machine state.** Not `DAEServer.exe` from the runtime layout: `tests/TestHarness/Program.cs` records why in its own remarks — a hosted server logs unless its host turns logging off, and a logging server in an elevated process (continuous-integration runners are elevated) creates the Windows event-log source `Dataphor Server` and writes to the Windows event log, and the shipped host has no way to be told to be quiet. The test server program in `tests/TestHarness` exists for exactly this, and `tests/DAE.Server.Tests/OutOfProcessInstance.cs` (715 lines) already starts it in serve mode on a temporary root, a private instance directory and a free loopback port, and stops it again.

**Move that class rather than writing a second one.** Extract `OutOfProcessInstance` and the parts of `HostedInstance` it reuses (the port reservation and the instance configuration it builds) into a new `net10.0` library project under `tests/` — `tests/TestFixtures` with assembly `Dataphor.TestFixtures` follows the naming of the other test projects — make the moved types public, and have both `tests/DAE.Server.Tests` and the Windows user-interface test project reference it. Per the repository's rule, **the move is its own commit** and the smoke test is the next one. The existing suite is the proof the move is faithful: every fixture that uses these classes must still pass, which is why this ticket runs the whole suite in parts rather than a targeted set.

There is a **third copy to absorb**: `test-ui-attached-data-view` needed a hosted server from `tests/UI.Tests` long before this item runs, and could reach neither `HostedInstance` (internal to `tests/DAE.Server.Tests`, and leaning on three `TestEnvironment` members) nor this project, which did not exist yet. So it duplicated about sixty lines of `HostedInstance`'s shape in a fixture of its own in `tests/UI.Tests`, with a `NOTE:` naming this ticket. Delete that copy as part of the move and point its case at the extracted class.

**3. A way to start each application without a human.** The client already has one: `src/windows/WindowsClient/Start.cs` takes `-alias <name>`, `-application <id>` and `-user <id>`, and with an alias and an application given it goes straight to the application's main form, skipping both the connect form and the application list. So the client cases need no automation at all to get started — only to drive the form once it is up. Establish whether Dataphoria has an equivalent (`Dataphoria.cs` calls `ServerConnectForm.Execute(configuration)` unconditionally, so it probably does not) and, if it does not, drive its connect form through automation with a one-alias private configuration rather than adding a command line to the product for the test's convenience.

## The cases

- **The client starts and shows an application's main form.** Start the server, write a private alias list naming it, register a sample library that declares an application (or insert the `Applications` row from the test's own D4 session — establish which samples declare one; `SamplesCorpusTest` already registers every sample library server-side and says which need a database server), start the client with `-alias` and `-application`, and wait for the form.
- **A derived browse form opens, and an edit form on it saves a row.** This is the plan's wording and the case that matters: it crosses the derivation engine, the document pipe, the node tree, the grid, the data view and the protocol in one gesture. Assert the row is there afterwards by reading it back over the test's own session, not by reading the screen.
- **Dataphoria starts, connects, and executes a script.** Open the script editor, type or paste a D4 statement with a known result, execute, and assert the result pane shows it.
- Nothing else. The by-hand checklist from `ui-windows-client-runs` is what covers breadth; this is the alarm.

## Edge cases & interactions

- **The automation library.** Prefer the in-box `System.Windows.Automation` (the `UIAutomationClient` and `UIAutomationTypes` assemblies are in the Windows Desktop framework, so a `net10.0-windows` test project reaches them with no new dependency). It is the older managed client wrapper and it is weak with some Windows Forms controls; if it cannot find what the cases need, FlaUI is the usual answer and would be a new test-only package in `Directory.Packages.props`. Say which was used and why, and if it is the package, say what the in-box API could not do.
- **Every case must be bounded and must clean up even when it fails.** A modal dialog nobody dismisses is the normal failure mode of a user-interface test, and in CI it is a run that hangs until the job times out. Every wait gets a timeout, every started process is killed in a teardown whether the case passed or not, and the teardown runs even when the test host is being torn down — the existing out-of-process fixture already stops its child both by a line on standard input and by that input reaching end of file precisely so that a crashed run does not leave a server behind, and the client and the IDE need the same treatment.
- **On failure, capture something a person can read.** A screenshot of the desktop, the automation tree under the application's window, and the client's own error list if it is up. A user-interface failure with no artefact is unfixable from a CI log.
- **These cases cost wall-clock in CI and in the agents' first test part.** `AGENTS.md` partitions the suite by test-class name and a class in a new namespace lands in the first part by construction; measure what these cases add to it and report the number. If they push that part past the roughly six minutes `AGENTS.md` sets as the point to split, say so and split it there rather than leaving the next agent to find out.
- **CI has to be able to show a window.** The plan says "run on CI's interactive session". Establish whether the `windows-latest` runner these tests will land on can create a desktop window under the test host, and if a case cannot run there, make it report a skip with the reason rather than fail — but do not quietly skip the whole fixture, because a smoke test nobody runs is worse than none.
- **No machine state, at all.** A private instance directory, a private alias directory, a temporary library folder copied from the layout (`AGENTS.md` says why a server must not be pointed at the build's own `Libraries/`), a free loopback port, and nothing written under the common or user application-data folders. Check with a before-and-after listing of those two folders in the first run, and say in the handoff that you did.
- **`Session.HandleException` is what the client shows on failure**, and an exception dialog is a window the automation will find instead of the form it wanted. Treat "the exception form is up" as a first-class failure with the dialog's text as the message; it will be the most common real failure and it already carries the diagnosis.
- **The user the client connects as.** The default alias's `SessionInfo` carries it; keep it the test server's own administrative user rather than adding a user to the sample library, and do not put a password anywhere in the tree.

## Tests

The ticket *is* tests. What it must not do is add any test beyond the three or four cases above — in particular no case that pins the layout or the appearance of a form, which is what a user-interface test suite rots into.

## TODO

- Add `AliasManager.AliasDirectory` and `DATAPHOR_ALIAS_DIRECTORY`, mirroring `InstanceManager.InstanceDirectory`, with the single-file behaviour when the override is in force; cover it with a case in `tests/DAE.Server.Tests` (set the override, save a configuration, load it back, clear the override — the same shape `InstanceManagerTest` and `InstanceConfigurationTest` use).
- In its own commit, extract `OutOfProcessInstance` and the parts of `HostedInstance` it needs into `tests/TestFixtures`, make them public, reference it from `tests/DAE.Server.Tests`, and add the project to `Dataphor.slnx`.
- Establish which sample library declares an application and how the client is pointed at it; write the fixture that starts the server, writes the private alias list, and starts each program.
- Write the three or four cases, each bounded, each with a teardown that kills what it started, each capturing an artefact on failure.
- `dotnet build Dataphor.slnx` clean in Debug and Release. Because this ticket moves test infrastructure, run the **whole suite in parts** (the five commands in `AGENTS.md`), not a targeted set, and report each part's result and wall-clock.
- Report what the new cases add to the first test part, and split that part if it goes past about six minutes.
- `docs/migration-notes.md`: the new alias-directory property and environment variable.
- Mark `test-ui-smoke` **Done** in the plan's WS3 work-item table and fill in the L6 row of the layer table with what the cases actually do.
