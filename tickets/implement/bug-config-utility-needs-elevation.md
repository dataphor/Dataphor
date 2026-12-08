description: Started without administrator rights, the tray tool that manages server instances shows one error box and then nothing at all, and the invisible program it leaves behind has to be killed by hand. Make it come up and show what it can, grey out what needs those rights, and never leave an invisible process behind.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/ConfigurationUtility/ApplicationForm.cs, src/windows/ConfigurationUtility/MainForm.cs, src/windows/ConfigurationUtility/Program.cs, src/windows/ConfigurationUtility/DAE.Service.ConfigurationUtility.csproj, tests/UI.Tests/UI.Tests.csproj, docs/migration-notes/deployment-and-hosting/installing-and-the-service.md
difficulty: medium
repro: verified
----
# Let the configuration utility come up without administrator rights

## What was measured

Reproduced on 2026-12-08 against `artifacts/layout/debug/bin/DAEConfigUtil.exe`, started from a session that is not elevated (the account *is* a member of the local Administrators group, and its process token's group list does not contain the Administrators group — the filtered-token behaviour, so `WindowsPrincipal.IsInRole(WindowsBuiltInRole.Administrator)` answers false, which is exactly the question the program needs to ask):

- Exactly one visible top-level window: a `#32770` dialog whose title is empty, carrying the single line *Requested registry access is not allowed.* and an OK button. Read through UI Automation, so that is the whole of its content.
- After closing that dialog: zero visible top-level windows, `MainWindowTitle` empty, and the process still running. It had to be killed.

The failing call, measured on its own: `Registry.LocalMachine.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true)` throws `System.Security.SecurityException` with that exact message. The same key opened **read-only** succeeds, and the value the program manages (`Dataphor Service Manager`) is absent — which is the common case, because the stored setting defaults to off and the reconciliation for *off* is a delete of a value that is usually not there.

And the premise of the fix was measured rather than read off the code. A throwaway program referencing the built `DAEConfigUtil.dll` ran each remaining start-up step in the same unelevated session, and every one of them succeeded: reading the machine's instance list (`InstanceManager.LoadConfiguration`), `ServiceUtility.GetServiceStatus`, `ServiceUtility.GetServiceAutoStart`, the read-only registry read above, and creating a `NotifyIcon` from the embedded `Stopped.ico` and making it visible. Writing a file into the folder the program serialises its settings to also succeeded — with a caveat recorded as a tripwire below. So there is no second wall behind this one: skip the write-open and the program comes up.

## The one site

`ApplicationForm`'s constructor (`src/windows/ConfigurationUtility/ApplicationForm.cs`). It reconciles the *Run Configuration Utility at Startup* setting with the machine-wide registry value that implements it **first, for writing, unconditionally**, and the whole of start-up is inside one `try` whose handler is `MessageBox.Show(e.Message)`. So the throw skips the notification icon, its menu, the status timer and the main window; `Program.Main` then calls `Application.Run()` regardless, and a message loop with no windows and no icon is the invisible process.

Everything below is one change at that site plus the gating it makes possible.

## What to build

### The run-at-startup reconciliation: read first, write only when something must change

The reconciliation exists for a reason recorded in a comment at the site — an uninstall and reinstall can leave the stored setting on with no registry value behind it — so keep it, and keep it writing the *machine-wide* value. Reading the key needs no elevation, so it can tell whether there is anything to do before asking for write access.

Put the decision in a small class of its own so a test can drive it without a registry and without elevation (make it `public`; the repository has no `InternalsVisibleTo` convention, the precedent is cited in a dozen places under `src/`, and this assembly is a program that nothing references):

```
public enum AppAutoStartAction { None, Register, Unregister, CannotChange }

// registeredValue: what the Run key holds for "Dataphor Service Manager", or null when the value is absent.
// desiredValue:    what the program would write, i.e. Application.ExecutablePath + " " + Program.SilentMode.
public static AppAutoStartAction Decide(bool settingIsOn, string registeredValue, string desiredValue, bool isElevated)
```

| stored setting | value under the Run key | elevated | action |
| --- | --- | --- | --- |
| on | equal to the desired command line | either | `None` |
| on | absent | yes | `Register` |
| on | absent | no | `CannotChange` |
| on | present and different | yes | `Register` |
| on | present and different | no | `CannotChange` |
| off | absent | either | `None` |
| off | present | yes | `Unregister` |
| off | present | no | `CannotChange` |

Two details that matter for compatibility. The comparison must be exact, so that an existing, correct value is never rewritten — the value's name, its location and the command line it holds are a deployment surface an installer may also touch. And `Application.ExecutablePath + " " + Program.SilentMode` is the string 3.1 wrote; do not change how it is built.

`CannotChange` at start-up does nothing and says nothing. A message box at every logon would be worse than the bug it replaces; the main window is where the user is told (below).

Handle a null key from `OpenSubKey` rather than dereferencing it. The Run key is always present on Windows, but the current code would throw `NullReferenceException` on an elevated session if it were not, and the read-first version has no reason to.

### Start-up order, and one `try` per step that may fail

Rebuild the constructor as: deserialize the settings file (own `try`; on failure report through `Session.HandleException` and carry on with the defaults, which are what the object already holds) → build the notification icon, its menu, the `ApplicationExit` handler and the status timer (**no** `catch`: a failure here means there is no user interface and must reach `Main`) → show the main window unless silent mode (own `try`; the tray icon already exists, so the program is still usable from it) → first `Timer_Tick` → **last**, the reconciliation above (own `try`, non-fatal).

Use `Session.HandleException` rather than `MessageBox.Show(e.Message)` for what is reported: it is what `Program.HandleException` already routes to and it shows a titled dialog with the detail, where the single-argument `MessageBox.Show` is the untitled box the reproduction found.

### Never leave an invisible process

`Program.Main`:

- Wrap the `ApplicationForm` construction in `try`/`catch`; on failure report through `Session.HandleException` and **return**, without `Application.Run()`.
- Refuse a message loop with nothing visible. Expose something like `ApplicationForm.HasVisibleUI` (the tray icon is visible, or the main window is showing) and return when it is false. This also closes a second way to get an invisible process that has nothing to do with elevation: started in silent mode with *Show Icon in the System Tray* turned off, the program has neither an icon nor a window, and silent mode is exactly how the run-at-startup value starts it — so 3.1 left such a process running at every logon. Put a `NOTE:` at the site saying so.

### What becomes unavailable without elevation

Cache the answer once in a `readonly` field at construction — it cannot change inside a process.

Needs elevation, so disable: the **Install/Uninstall** button, the **Start/Stop** button, the **Auto Start Service** check box, and the **Run Configuration Utility at Startup** menu item. (`ServiceUtility`'s own documentation records that registering, unregistering and reconfiguring a service fail with `ERROR_ACCESS_DENIED` unelevated, and `ServiceController.Start`/`Stop` are the same; reading status and start mode need nothing, which is why they are the half that works.)

**The gating must go inside `ApplicationForm.CheckServiceStatus`.** That method is the single owner of those three controls' `Enabled` state and it runs on every five-second tick, so a one-off disable in a constructor would be undone within five seconds. `Enabled = <the existing per-status logic> && isElevated`. Keep setting `ServiceAutoStart.Checked` from `ServiceUtility.GetServiceAutoStart` as now — a disabled check box should still show the truth.

Needs no elevation, so leave enabled: *Show Icon in the System Tray*, the instance list, **New...** and **Configure...** (see the tripwire below).

The **Run Configuration Utility at Startup** menu item: `Enabled` only when elevated, and set `Checked` from what the Run key actually holds rather than from the stored setting. Unelevated that is the only honest answer — the stored setting can say on while nothing will start at logon, which is the drift the reconciliation exists to repair — and elevated it is the same answer, because the reconciliation has just made the two agree.

### Say why, visibly

Disabled controls give no reason, and WinForms shows no tooltip on a disabled control. Two places, one wording, one `const`:

- A label on the main window, below the Service Status group, added in `InitializeComponent` with `Visible = false`, made visible when not elevated — and the window's `ClientSize` grown by its height **only** then, in a method of its own called after `MakeRoomForTheMenuStrip`, so that an elevated window is exactly the size it is today. Mind that method's `NOTE:`: every control on this form is positioned absolutely and a docked or anchored one must not be shifted with them, so position the label absolutely too.
- Appended to the notification icon's `Text`, which costs no layout. Keep the whole string inside `NotifyIcon.Text`'s limit.

Something like *"Administrator rights are needed to install, start or stop the service."* — short enough for a 225-pixel label on two lines. The exact wording is yours; it has to name administrator rights and name what is unavailable.

And guard the four handlers anyway, as defence in depth: a mnemonic can still reach a disabled item's handler in some shells, and rights can differ by policy rather than by elevation. At the top of `InstallButton_Click`, `StartStopButton_Click`, `ServiceAutoStart_Click` and `AppAutoStart_Click`, when not elevated, show that sentence and return. In the same handlers' `catch`, map a `Win32Exception` whose `NativeErrorCode` is 5 (`ERROR_ACCESS_DENIED`), and a `SecurityException` or `UnauthorizedAccessException`, to the same sentence instead of the raw message — a bare *Requested registry access is not allowed.* is what made this bug unreadable in the first place.

Started elevated, every one of these paths behaves exactly as it does today. That is the acceptance condition for the whole ticket.

## Tests

One new fixture, `tests/UI.Tests/ConfigurationUtilityStartupTest.cs`, two tests:

- The decision table above, as `[TestCase]`s. This is the reproduction: the rows where the setting is off with no value present, and the rows that answer `CannotChange`, are precisely the cases where the shipped code opens the key for write and throws.
- The "nothing visible" predicate: silent mode with the tray icon turned off must be refused, and each of the other three combinations accepted.

`tests/UI.Tests/UI.Tests.csproj` needs a `ProjectReference` to `src/windows/ConfigurationUtility/DAE.Service.ConfigurationUtility.csproj`, and the comment at its `Dataphoria` reference amended: it currently says `DAEConfigUtil` is "a start-up class and a tray form that only a running program exercises", which stays true of `ApplicationForm` and `MainForm` — say that the reference is there for the two decision classes, which a test can drive without a message loop. (Referencing a `WinExe` project from a test project is already the precedent: `Dataphoria.csproj` is one.)

**No test constructs `ApplicationForm` or `MainForm`, deliberately.** It would create a real notification icon and a five-second timer, read and write under `%ProgramData%`, and — this is the decisive one — take the *elevated* branch on CI, where the hosted Windows runner is elevated, so it would pin none of the behaviour this ticket is about. Both classes take the elevation answer and the registry decision from the two classes above, which is where the branching is.

## Documentation

The existing row in `docs/migration-notes/deployment-and-hosting/installing-and-the-service.md` that begins *"The configuration utility registers, starts, stops and unregisters the Windows service exactly as before…"* currently claims "Its elevation requirements are unchanged", and that half stays true — what each operation needs does not move. What changes is what the program does when it has not got it. Extend that row rather than adding a second one that would read as a contradiction: unelevated the program now comes up with its icon, its instance list and the service's state, with the operations that need administrator rights disabled and a line saying so, where before it showed one untitled error box and then stayed running with nothing visible. `Look for`: `DAEConfigUtil.exe`. `What to do`: nothing.

Then `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.

No page under `docs/architecture/` owns this program's start-up behaviour (it appears only in passing in `assemblies.md` and `command-line-tools.md`), so there is no architecture text to add.

## Tripwires to record as `NOTE:` comments, not tickets

- **The settings file and the instance list both live under `%ProgramData%\Alphora\Dataphor\`, and writing there is an access question the program does not ask.** On the measured machine `ApplicationForm.Serialize()`'s folder was created by the current user, so the write succeeded unelevated. A folder created by an installer under `%ProgramData%` normally is not writable by a plain user, in which case `Serialize()` fails and `Application.OnThreadException` shows a dialog. `NOTE:` at `Serialize()`: if that turns up, the settings belong in the per-user application data folder, which `PathUtility.UserAppDataPath` already provides — and that is a behaviour change with a migration note, not a bug fix.
- **The same condition reaches New... and Configure...**, which call `InstanceManager.SaveConfiguration` in that tree. Left enabled on purpose, because it is not an elevation question and it works where the folder is writable. `NOTE:` at one of those handlers pointing at the entry above.

## A decision already taken, so it is not re-opened

*Run Configuration Utility at Startup* **stays the machine-wide value** under `HKEY_LOCAL_MACHINE\Software\Microsoft\Windows\CurrentVersion\Run`. The per-user run key under `HKEY_CURRENT_USER` is the obvious alternative and is rejected here: it would change what the setting means, leave any existing machine-wide value behind unmanaged, and move a value an installer may also write — a compatibility surface, and a human's call rather than a bug fix's. The fix ticket's own statement of what is wanted asks for the machine-wide setting to be *visibly unavailable* without elevation, which is what this does. If someone later wants the per-user key, that is a new ticket with a migration note of its own.

## TODO

- Add the elevation test (`WindowsPrincipal.IsInRole(WindowsBuiltInRole.Administrator)`) as a public static member in the ConfigurationUtility project, with the remark about the filtered token so the next reader knows why it answers false for an administrator who did not elevate. Leave `Server.cs`'s private copy alone — different assembly, out of scope.
- Add the `AppAutoStartAction` enum and `Decide` above, plus the read-only read of the Run key and the apply step, in the same project.
- Rebuild `ApplicationForm`'s constructor in the order given, one `try` per step that may fail, reconciliation last, `Session.HandleException` for what is reported.
- Add `HasVisibleUI` (or equivalent) and make `Program.Main` return without `Application.Run()` when construction failed or nothing is visible; `NOTE:` the silent-mode-with-no-icon case.
- Fold `&& isElevated` into `CheckServiceStatus`'s three `Enabled` assignments; gate the menu item and set its `Checked` from the registry.
- Add the label and the notification-icon text, growing `ClientSize` only when not elevated.
- Guard and translate the four handlers' elevation failures.
- Add the two `NOTE:` tripwires.
- Add `tests/UI.Tests/ConfigurationUtilityStartupTest.cs` with the two tests, and the project reference plus the amended comment in `UI.Tests.csproj`.
- Extend the migration-note row; run `check_notes.py` and `check_size.py`.
- `dotnet build Dataphor.slnx`, then the targeted tests only: `dotnet test tests/UI.Tests --filter "FullyQualifiedName~ConfigurationUtilityStartupTest" --logger "console;verbosity=normal"` and, because this assembly's embedded resource names are pinned there, `dotnet test tests/UI.Tests --filter "FullyQualifiedName~HardCodedResourceNameTest"`. Name the filters in the handoff. No whole test project and no part command — review widens it.
- Start `artifacts/layout/<config>/bin/DAEConfigUtil.exe` unelevated by hand and check the three things the reproduction measured: a notification icon exists, the window shows the instance list and the service state with the elevated-only controls disabled and the reason visible, and closing the window leaves no process behind. Note in the handoff that the elevated path was not driven if this machine's session cannot elevate.
