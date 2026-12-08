description: Started without administrator rights, the tray tool that manages server instances shows one error box and then nothing at all, and the invisible program it leaves behind has to be killed by hand.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/ConfigurationUtility/ApplicationForm.cs, src/windows/ConfigurationUtility/MainForm.cs
repro: verified
severity: wrong-result
likelihood: normal-use
tradeoffs: The behaviour is identical to the one 3.1 shipped and the plan already expects command-line tooling (WS10) to make this program optional, so a maintainer may prefer to leave a working-as-before program alone rather than change what it does without elevation.
----
# The configuration utility does nothing useful without elevation, and does not exit

## What happens

Start `DAEConfigUtil.exe` (the tray configuration utility) from a session that is not elevated. One message box appears, carrying the text *Requested registry access is not allowed.* and no title. There is no notification-area icon and no window. Dismissing the box does not end the program: the process stays alive with nothing visible, and the only way to be rid of it is Task Manager.

Measured 2026-11-29 on the ported .NET 10 build, by starting the executable and enumerating its windows: exactly one visible top-level window, a dialog; after closing it the process was still running and was killed. The same code ran the same way on .NET Framework, so this is not something the port introduced.

## Why

The program's start-up reconciles one setting - *Run Configuration Utility at Startup* - with the machine-wide registry value that implements it, under `Software\Microsoft\Windows\CurrentVersion\Run` in `HKEY_LOCAL_MACHINE`. It opens that key **for writing on every start**, before anything else is set up, and writing there needs an elevated session. Unelevated the open throws; the whole of start-up is inside one `try`, so the handler shows the exception's message in a box and the rest of start-up - the notification icon, its menu, the status timer and the main window - never happens. `Main` then calls `Application.Run()` regardless, which is why a program with no window and no icon keeps running.

Two things make this worse than it needs to be. The key is opened for writing even when the setting needs no change at all, which is the common case: the setting is off by default, and the reconciliation for *off* is a delete of a value that is usually not there. And a good half of what the program does needs no elevation whatsoever - reading the instance list, showing which instance is selected, and showing whether its service is running, stopped or not registered - so there is a useful program here for a non-administrator, and none of it is reachable.

## What is wanted

Started without elevation, the program should come up and show what it can: the icon in the notification area, the instance list, and the service's state. The operations that genuinely need elevation - registering and unregistering the service, starting and stopping it, setting it to start automatically, and the run-at-startup setting, which is the machine-wide registry value above - should say so when they are attempted rather than taking the program down at start-up, and whatever the program cannot do should be visibly unavailable rather than silently broken.

Started with elevation, nothing should change.

Whichever way it is fixed, the program must not be left running invisibly: a start-up that cannot produce a notification icon or a window should end the process.

## Notes for whoever takes it

- The run-at-startup reconciliation exists for a real reason, recorded in a comment at the site: an uninstall and reinstall can leave the setting on with no registry value behind it. Reading the key needs no elevation, so the reconciliation can tell whether there is anything to do before asking for write access.
- Decide deliberately what *Run Configuration Utility at Startup* means for a non-administrator; a per-user run key is the obvious alternative to the machine-wide one, and it is a change in behaviour, not a bug fix, so it wants saying out loud and a migration note.
- Changing what the program does without elevation is visible to an administrator who uses it, so it needs an entry in `docs/migration-notes.md`.
