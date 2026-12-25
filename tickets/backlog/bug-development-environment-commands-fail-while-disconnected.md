description: In the development environment, choosing "New script" before connecting to a server fails with an internal error instead of offering to connect, and opening a script by naming it when starting the program looks set to fail the same way.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Dataphoria/Dataphoria.cs, src/windows/Dataphoria/Program.cs
repro: verified
severity: edge-case
likelihood: unusual
tradeoffs: The code behaved this way in the release this port started from, nothing is lost when it happens, and a developer who sees it simply connects first; a maintainer could reasonably leave it.
----
# Commands that need a server fail with a null reference when there is no connection

## What is wrong

`Dataphoria` keeps its server process in the field `_utilityProcess`, which is null until a connection opens and again after *Disconnect*. `OpenCursor`, `ExecuteScript` and `EvaluateQuery` in `src/windows/Dataphoria/Dataphoria.cs` use it without checking. The commands that reach them stay enabled while disconnected.

**Verified** (2026-12-24, the built program driven through UI Automation): start it, reject the connect form, invoke the *New script* button. The call ends in `NullReferenceException`. The path is `NewEditor` → `GetDefaultDesigner` → `OpenCursor`.

**From reading only:** `Program.Main` calls `OpenFiles(args)` before the shell is shown, and connecting happens when it is shown. `OpenFiles` calls `GetDefaultDesigner` too, so `Dataphoria.exe some.d4` should report the same error for each file and then open without it. Starting the program with a file name would confirm it. *Open file* and *New* appear to have the same dependency.

The code before the modernization has the same unguarded field and the same call order, so this is not a regression of the port.

## Expected

A command that needs a server either offers the connect form, as *Execute* in the script editor already does through `EnsureServerConnection`, or is unavailable while disconnected. A file named on the command line opens once the connection is made. Cancelling the connect form cancels the command quietly.
