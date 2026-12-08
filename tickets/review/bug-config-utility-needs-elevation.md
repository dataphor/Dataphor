description: Started without administrator rights, the tray tool that manages server instances used to show one error box and then leave an invisible program running. It now comes up, shows the instance list and the service state, greys out what needs those rights and says why, and refuses to start at all when it would have nothing visible.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/ConfigurationUtility/Elevation.cs, src/windows/ConfigurationUtility/AppAutoStartRegistration.cs, src/windows/ConfigurationUtility/ApplicationForm.cs, src/windows/ConfigurationUtility/MainForm.cs, src/windows/ConfigurationUtility/Program.cs, tests/UI.Tests/ConfigurationUtilityStartupTest.cs, tests/UI.Tests/HardCodedResourceNameTest.cs, tests/UI.Tests/UI.Tests.csproj, docs/migration-notes/deployment-and-hosting/installing-and-the-service.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
# The configuration utility comes up without administrator rights

## What changed

Two new classes hold the decisions, so the start-up path has something a test can drive without a registry, without an elevated session and without a message loop.

**`src/windows/ConfigurationUtility/Elevation.cs`** - `Elevation.IsAdministrator()`, the `WindowsPrincipal.IsInRole(WindowsBuiltInRole.Administrator)` test, with the remark about User Account Control's filtered token so the next reader knows why it answers false for an administrator who did not elevate. `Server.cs`'s private copy was left alone as the ticket said.

**`src/windows/ConfigurationUtility/AppAutoStartRegistration.cs`** - the *Run Configuration Utility at Startup* setting and the machine-wide registry value behind it: `DesiredValue` (still `Application.ExecutablePath + " " + Program.SilentMode`, built exactly as 3.1 built it), `ReadRegisteredValue()` (opened **read-only**, null for an absent value *or* an absent key), `IsRegistered()`, the pure `Decide(settingIsOn, registeredValue, desiredValue, isElevated)` returning `AppAutoStartAction.None | Register | Unregister | CannotChange`, `Apply(action, desiredValue)`, and `Reconcile(settingIsOn, isElevated)` which is read-decide-act in one call. The comparison is `StringComparison.Ordinal`, so a value that already reads correctly is answered `None` and never rewritten.

**`ApplicationForm`** - the constructor is rebuilt in the ticket's order, one handler per step that can fail: deserialize the settings (own handler; the defaults are a usable program) -> build the notification icon, its menu, the `ApplicationExit` hook and the status timer (**no** handler) -> show the window unless silent (own handler; the icon is already up) -> first `Timer_Tick` -> **last**, the reconciliation (own handler). What is reported goes through `Session.HandleException`, the titled dialog with the detail, instead of the untitled `MessageBox.Show(e.Message)`. The elevation answer is cached in a `readonly` field and exposed as `IsElevated`; `HasVisibleUI` asks the new static `IsAnythingVisible(trayIconIsVisible, mainFormIsShowing)`. The three `Enabled` assignments in `CheckServiceStatus` became `_isElevated` where they were `true`, which is where the gating has to live - that method runs on every five-second tick and is the single owner of those states. The tray tooltip carries the same sentence the window's notice does when the process is not elevated.

**`Program.Main`** - the construction is wrapped and returns without `Application.Run()` on failure, and returns when `HasVisibleUI` is false, with the `NOTE:` about the silent-start-with-no-icon case.

**`MainForm`** - the notice label (`_elevationNotice`, hidden by default, shown by `ShowAdministratorRightsNotice()` which also grows `ClientSize`), `ShowAppAutoStartState()` (the menu item's `Enabled` from the rights answer and its `Checked` from the registry rather than the stored setting), `CheckAdministratorRights()` guarding all four handlers, and `ReportOperationFailure`/`IsAccessDenied` translating a rights failure - `SecurityException`, `UnauthorizedAccessException`, or a `Win32Exception` with `NativeErrorCode` 5 anywhere in the chain - into the same sentence instead of the operating system's own wording. `AppAutoStart_Click` now goes through `Reconcile` and sets the menu item from the registry **after** the handler, so a write that failed leaves the item showing what is really there.

## What was driven by hand, and what it showed

The whole of this was run against `artifacts/layout/debug/bin/DAEConfigUtil.exe` from an unelevated session on 2026-12-08 - the same filtered-token condition the fix ticket reproduced - and read through UI Automation. Before the run the Run value was absent and no settings file existed, so the start-up decision was "setting off, value absent" -> `None`: the exact row the shipped code threw on.

- **One top-level window, titled `Dataphor Status`. No error box at all.** Against the shipped build this was one untitled `#32770` carrying *Requested registry access is not allowed.*
- The window shows the instance combo box, **New...** and **Configure...** enabled, the service picture, and `Install` / `Not-Available` / `Auto Start Service` all **disabled**.
- The notice reads *Administrator rights are needed to install, start or stop the service.* and is fully inside the window, with the designed 12-pixel margin below it.
- The **Options** menu: *Show Icon in the System Tray* enabled and ticked; *Run Configuration Utility at Startup* **disabled** and unticked, which is the honest answer - the registry value is absent.
- The notification icon exists, with tooltip `Dataphor Configuration Utility - Administrator rights are needed to install, start or stop the service.` - 103 characters, accepted. (It is promoted briefly and then moves into the hidden-icons overflow, which UI Automation does not enumerate until the flyout is opened; that is Windows' own behaviour, not the program's.)
- Switching *Show Icon in the System Tray* off wrote the settings file and closing the window then exited the process, as it always has. **Starting again with `/s` in that state exits immediately with code 0** - the second invisible-process path, which 3.1 left running at every logon.

The settings file this created was deleted afterwards and the Run value is still absent, so the machine is as it was found.

## Tests

One new fixture, `tests/UI.Tests/ConfigurationUtilityStartupTest.cs`, no apartment attribute because it creates no control:

| Case | What it verifies |
|---|---|
| `TheRunValueIsReadBeforeAnythingIsWritten` | Ten `[TestCase]` rows, the ticket's decision table. The reproduction: the rows that answer `None` for a setting that is off, and every row that answers `CannotChange`, are exactly the cases where the shipped code opened the key for write and threw. Two rows carry the compatibility content - a value that already reads correctly is never rewritten, and "setting off, nothing registered" is nothing to do rather than a delete |
| `AMessageLoopNeedsSomethingToShow` | `ApplicationForm.IsAnythingVisible` over all four states: neither icon nor window is refused, the other three accepted. This is what `Program.Main` asks before `Application.Run()` |

`tests/UI.Tests/UI.Tests.csproj` gained the `ProjectReference` to `DAE.Service.ConfigurationUtility.csproj`, with the comment the ticket asked for, and the `Dataphoria` comment is amended to say that it is `ApplicationForm` and `MainForm` - not the whole program - that only a running program exercises.

**Nothing constructs `ApplicationForm` or `MainForm`**, for the reason the ticket gives: it would create a real notification icon, a real five-second timer and real files under `%ProgramData%`, and on CI, where the hosted runner is elevated, it would take the elevated branch of every decision this fixture is about.

**Commands run** (build first, targeted only, no part command):

- `dotnet build Dataphor.slnx` - 0 errors. No new warning from any file in this diff.
- `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~ConfigurationUtilityStartupTest"` - 14 passed.
- `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~HardCodedResourceNameTest"` - 1 passed.
- `python tools/docs-migration-notes/check_notes.py` - 0 errors. `python tools/docs-size-check/check_size.py` - 0 over the limit.

No pre-existing failure was met.

## Documentation

The existing row about the configuration utility in `docs/migration-notes/deployment-and-hosting/installing-and-the-service.md` is **extended** rather than joined by a second one, as the ticket required: what each operation needs has not moved, and the new text says what the program does when it has not got it. `tools/docs-migration-notes/pages.tsv` carries the new key for that entry's edited text (`check_notes.py` reports an edited entry by design, and the fix is the key, not the page). No page under `docs/architecture/` owns this program's start-up behaviour, so none was touched.

## Judgement calls a reviewer should weigh

- **`HardCodedResourceNameTest` was tightened, which the ticket did not ask for.** Its own remarks said *"Give this fixture that reference and the six move out of this list and into the pass"*, and the reference now exists - so `DAEConfigUtil` joined `_assemblies` and `_inAnAssemblyNotReferencedHere` is empty. The pass is stronger (those six names now resolve against a real assembly rather than being recorded as unreachable) and the fixture's prose is true again. Leaving it alone would also have passed, vacuously.
- **`Timer_Tick`'s catch** went from `MessageBox.Show(e.Message)` to `Session.HandleException` for consistency with the rest of the file. The path is unreachable today - `ServiceUtility.GetServiceAutoStart` catches everything - but either way a reachable version would raise a dialog every five seconds. Not a new defect, and not fixed here; worth an opinion.
- **`Elevation.IsAdministrator()` has no `OSVersion.Platform` guard**, unlike `Server.cs`'s copy. The project targets `net10.0-windows` and the type is Windows-only, so the guard would be unreachable; say so if you disagree.
- **`Apply` throws for a missing Run key when registering** and no-ops when unregistering. The key exists on every Windows installation, so neither branch is reachable in practice; the alternative was a silent failure to register.
- **The notice label is added to `Controls` last, after the menu strip.** Added before it, UI Automation read the menu bar's name as the notice sentence (Windows Forms names an unlabelled control after the nearest preceding `Label`); added last, the menu bar is announced as *Instance*, which is what it is today. Measured both ways.
- **The notice label is 222 by 36 pixels.** `TextRenderer.MeasureText` needs 191 by 30 for that sentence at 222 wide in the default Segoe UI 9pt, measured 2026-12-08; the program is resolution-unaware (no `ApplicationHighDpiMode`, no `ApplicationConfiguration.Initialize()`), so Windows stretches the whole window and the 96-dot-per-inch measurement is the one that counts.
- **`NotifyIcon.Text`'s limit was measured, not assumed**: it accepts 127 characters on .NET 10 and throws at 128. The composed tray text is 103. If this were still .NET Framework's 63 the tray line would have had to be shortened.

## Tripwires parked, not filed

- `ApplicationForm.Serialize()` - the settings file and the instance list both live under `%ProgramData%\Alphora\Dataphor\`, and whether a plain user may write there depends on who created the folder. It succeeded on the measured machine, where the current user had created it. If an installer-created folder ever turns up, these settings belong in the per-user folder `PathUtility.UserAppDataPath` already provides - a behaviour change with a migration note, not a bug fix.
- `MainForm.NewInstanceButton_Click` - **New...** and **Configure...** write into that same tree and are left enabled on purpose, pointing at the entry above.
- `Program.Main` - the silent-start-with-no-icon case, which is how the run-at-startup value starts this program.

## Known gaps

- **The elevated path was not driven.** This session is unelevated, and elevating needs a human at the keyboard to answer the User Account Control prompt. Everything about the elevated branch is read, not run: that the four controls enable, that the reconciliation writes, and that the window is exactly the size it is today (the notice method is simply not called). *"Started elevated, every one of these paths behaves exactly as it does today"* is the ticket's acceptance condition and is the one thing still owed.
- **The four guarded handlers were not driven unelevated**, because the controls they hang off are disabled and the mnemonic route the guard exists for is shell-dependent. `CheckAdministratorRights` and the failure translation are verified by reading only.
- **A refused click on the *Auto Start Service* box** leaves its tick where the click put it until the next five-second status tick sets it back from the service. Deliberate - the box is disabled, so this is only reachable through the defence-in-depth path - and recorded in that method's remarks.
- **`ShowTrayIcon_Click` was not guarded or re-reported**, because it needs no rights; its `Serialize()` failure still reaches `Application.OnThreadException` as before.
