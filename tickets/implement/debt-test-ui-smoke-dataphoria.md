description: Add one automated check that starts the development environment, connects it to a server and runs a script, so that the build fails if the tool the product's own developers use stops working. The matching check for the desktop client already exists; this adds the other half.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/UI.Tests/WindowsClientProcess.cs, tests/UI.Tests/WindowsClientSmokeTest.cs, tests/UI.Tests/DesktopProgramProcess.cs (new), tests/UI.Tests/DataphoriaProcess.cs (new), tests/UI.Tests/DataphoriaSmokeTest.cs (new), tests/TestFixtures/HostedInstance.cs, tests/TestFixtures/OutOfProcessInstance.cs, src/windows/Dataphoria/Dataphoria.cs, src/windows/Dataphoria/Dataphoria.Designer.cs, src/windows/Dataphoria/TextEditor/D4Editor.cs, docs/modernization-plan.md, docs/contributing/running-the-samples.md, AGENTS.md
difficulty: medium
----
# The Dataphoria half of the user-interface smoke test

One case, in a new fixture `DataphoriaSmokeTest` in `tests/UI.Tests`: start the shipped `Dataphoria.exe` as a separate program against a server hosted by the test, accept its connect form, run a script through the shell's merged Execute button, and assert that a row only that server holds is in the result pane. No product code changes.

## What was measured (2026-12-24, a throwaway program driving the built layout on this machine)

The whole path works through UI Automation, with no synthetic input and no new command line. About 13 to 20 s from process start to result, several of these runs sharing the machine.

- **The connect form.** Title `Connect to Server`. With a one-alias private list the alias is already selected and the user already reads `Admin`, so invoking its `Accept` button (a tool-strip button, invoke pattern) is all it needs.
- **The administrator-password question.** When the instance list is *empty*, a `Set Administrator Password` window opens before the connect form. Writing an instance list with one entry stops it (measured: not asked).
- **The shell is connected** when its title starts `Dataphoria - ` followed by the alias. Wait for that text and not for `Dataphoria`: the docked `Dataphor Explorer - Dataphoria` window contains the shorter one.
- **The script needs no typing.** On connecting, the shell opens `ScratchPad.d4` from the user's application-data folder. A file seeded there with the script is the active document when the connection completes.
- **Execute.** Before a connection the shell has no *Script* menu and no `Execute` button; both arrive by merging the editor's strips into the shell's. Afterwards `MenuItem "Script"` and `Button "Execute"` are both there, and invoking the button runs the script.
- **The result pane can be read.** It is an `ICSharpCode.TextEditor` control, automation id `FResultPanel`, with no value or text pattern, but its automation **name is its whole text**. It is absent from the tree until a script has run. The seeded query gave `ID Name / 1 Josephine / Statement executed successfully, returning 1 row / ...timings`. The script editor (`FTextEdit`) publishes its text the same way.
- **The outcome** is a `Text` element in the status bar: `Script Executed Successfully` or `Script Failed`. On failure `FResultPanel` exists with an empty name, and the error text is only in the *Errors/Warnings* pane, which is auto-hidden and **not in the automation tree** or readable in a screenshot.

## Keeping the run off the person's own files - the one hazard

The scratch pad is a real file of the developer's, `%APPDATA%\Alphora\Dataphor\4.0\ScratchPad.d4`, and the shell both opens it and starts auto-saving it. A run that is not redirected would execute and rewrite it.

`DATAPHOR_ALIAS_DIRECTORY` and `DATAPHOR_INSTANCE_DIRECTORY` do not cover this. Measured on .NET 10: setting `APPDATA` for the child does **nothing**; setting `USERPROFILE` moves `SpecialFolder.ApplicationData` to `<USERPROFILE>\AppData\Roaming`, **but only if that folder already exists** - otherwise the real folder is silently returned. It works because the registry value `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders\AppData` is `%USERPROFILE%\AppData\Roaming`; on a machine whose folder is redirected to a literal path it would not. With `USERPROFILE` set, the real folder's files and dates were unchanged after every run.

So two guards, both required:

1. Before starting: read that registry value with `RegistryValueOptions.DoNotExpandEnvironmentNames`. If it does not begin `%USERPROFILE%\` (ignoring case), report Inconclusive with the reason and start nothing. Otherwise create the folder under the private profile from the rest of the value.
2. Before invoking Execute: assert that `FTextEdit`'s name is the seeded script. That also waits for the editor to be loaded.

Never call `PathUtility.UserAppDataPath()` in the test process: it creates and returns the real folder. Build the relative part (`Alphora\Dataphor\<major>.<minor>`) from `typeof(PathUtility).Assembly.GetName().Version`, and use the public constant `Dataphoria.ScratchPadFileName`.

## Design

**`DesktopProgramProcess`** (new, abstract): everything in `WindowsClientProcess` that is not about the client - the copy of the layout's `bin`, the private temporary, instance and alias folders, `WriteAliasList`, start, kill, dispose, the waits, the patterns and the diagnostics. It takes the program's file name, and has one overridable step that adds arguments and environment to the `ProcessStartInfo`. Reword its messages from "the client" to "the program". Keep the reasoning in the existing comments with the code it explains.

**`WindowsClientProcess`**: what is left, `-alias` and `-application`. `WindowsClientSmokeTest` should need no change beyond its stale remarks.

**`DataphoriaProcess`**: the private profile and its guard, the seeded scratch pad, and the instance list (as `OutOfProcessInstance.WriteInstanceList` writes one, over `HostedInstance.Configuration`).

Additions to the base that this case needs: find and wait by automation id; and `WaitForElement` should fail at once on the exception dialog, as `WaitForWindow` already does.

**The case.** The fixture hosts a server carrying `Frontend` and `SimpleDevice`, and through its own session creates a table in `General` with one row. The script is `select General.<table> where ID = 1;`. The asserted name must not appear in the script, so that finding it proves the row came from the server. Do not register `Frontend` in the fixture: Dataphoria does that itself on connecting, and it is part of what is under test. Steps: start; accept the connect form; wait for the connected title; check the scratch pad (guard 2); assert the `Script` menu item is on the menu bar; invoke the `Execute` button; wait for either outcome text; require the successful one; assert that `FResultPanel` holds the name.

On `Script Failed`, run the same script over the fixture's own session and put that error, or the fact that it succeeds there, in the failure message, because the program's own error text cannot be reached.

## Decisions taken

- **The tool-strip button, not the menu item.** Both come from the same merge, and the case asserts that the *Script* menu is there as well. Opening a drop-down adds a popup that closes when focus moves; one attempt to find an item in one failed while several programs were running.
- **Its own copy of `bin`.** A `NOTE:` in `WindowsClientProcess` says to share one copy if a second fixture starts a program. Not worth it: server start, copy and set-up together took about 1.6 s when run alone, fixtures run one after another and each deletes its copy. Replace the `NOTE:` with that reasoning.
- **No second case for the first-run administrator password.** It was tried. The question can be answered and the connect form rejected, but asking again means invoking *File > Connect*, which opens a modal dialog inside the invoke call: that call, and every other automation call to the program, then blocked for over 40 s until the run was killed. The remaining route is synthetic mouse messages, which this helper avoids on purpose. Its original wording would also have started a server on the default ports. Record this in one `NOTE:` on the fixture; the by-hand record stays in the review notes of `security-admin-default`.

## Edge cases & interactions

- **The program never connects, exits, or shows its exception dialog**: every wait is bounded and fails with the dialog's text, the tree and a screenshot. By inspection of the shared base.
- **The merge breaks again** (the regression `ui-dataphoria-port` found): the case must fail. Verify by changing `DocumentStyle` to `DockingWindow` at `Dataphoria.Designer.cs:257`, rebuilding, and restoring the file.
- **The script fails**: verify once with a statement naming a missing table; the message must carry the server's error.
- **The result pane from an earlier run**: not possible, one execution per process; the pane is absent until then.
- **The diagnostic tree stops at depth 6**, which does not reach `FTextEdit` or `FResultPanel`. Print those two texts separately on failure rather than raising the depth for everything.
- **`USERPROFILE` reaches anything the child starts**: it starts nothing here, and kill takes the whole tree.
- **Teardown on every path**, including a one-time set-up that throws: follow `WindowsClientSmokeTest`.
- **No desktop on the build machine**: `WindowsClientSmokeTest` carries a `NOTE:` leaving open whether the runner can show a window. Check the recent runs (`gh run list --branch modernization`, and the TRX artifact). If its two cases pass there, replace that `NOTE:` with the answer. If they cannot run, make both fixtures report Inconclusive with the reason.
- **Nothing pins layout**: no assertion about a pane's position, size or docking.
- **Machine state**: list `%APPDATA%\Alphora`, `%ProgramData%\Alphora` and the layout's `bin` with dates before and after a run; they must be identical.

## TODO

- Extract `DesktopProgramProcess`; reduce `WindowsClientProcess` to its two arguments. `.cs` files here use tabs and CRLF, and the existing two start with a byte-order mark; preserve that.
- Add `DataphoriaProcess` and `DataphoriaSmokeTest` (`[Apartment(ApartmentState.STA)]`, namespace `Alphora.Dataphor.UI.Tests`, not parallelizable).
- Build, then run `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~DataphoriaSmokeTest|FullyQualifiedName~WindowsClientSmokeTest"`. Do the two deliberate-failure checks and the machine-state check above.
- Measure the case's time and report it with what it adds to the first test part.
- Correct what is now stale:
	- the remarks of `WindowsClientSmokeTest` that say Dataphoria does not compile;
	- the remark in `HostedInstance.NewAlias` that calls the Windows client the only program started from a named alias;
	- `AGENTS.md`, the *Windows user-interface tests* passage: the closing sentences on the missing third case, the list and counts of fixtures that reach a server and that copy libraries, and what a Dataphoria case needs (the `USERPROFILE` rule);
	- the L6 row and the `test-ui-smoke` row of `docs/modernization-plan.md`;
	- the sentence in `docs/contributing/running-the-samples.md` naming the only automated test that opens a window of the shipped client.
- Run `python tools/docs-size-check/check_size.py` and the command in the *Documentation links* step of `.github/workflows/docs.yml`.
