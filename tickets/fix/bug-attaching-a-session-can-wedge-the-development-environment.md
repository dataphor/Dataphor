description: Asking the development environment to start watching another user's session sometimes freezes the whole program: the window stops responding to everything and never recovers, and the only way out is to kill it.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Dataphoria/Debug/Debugger.cs, src/windows/Dataphoria/Debug/SessionsView.cs, src/windows/Dataphoria/Dataphoria.cs, src/protocol/Client/ClientProcess.cs, src/protocol/Client/ClientConnection.cs, src/engine/DAE/Debug/Debugger.cs
repro: verified
difficulty: hard
----
# Attach can wedge the environment's connection

Pressing **Attach** in the development environment's Sessions window sometimes never returns. The window keeps painting but answers no click and no keystroke, the session is not attached, and nothing recovers it; the program has to be killed. Seen three times on 2026-11-30 while driving the debugger by hand, and *not* seen during a long run in between in which attach, detach, break, step and run were all driven repeatedly — so it is intermittent rather than a dead path.

## The captured stacks

Taken with `dotnet-stack report -p <pid>` while the window was unresponsive, on a server and an environment both started from a copy of the runtime layout. The user-interface thread:

```
System.Threading.WaitHandle.WaitOne()
Alphora.Dataphor.DAE.Client.ClientProcess.PrepareExpression(...)
Alphora.Dataphor.DAE.Server.LocalProcess.PrepareExpression(...)
Alphora.Dataphor.Dataphoria.Dataphoria.OpenCursor(String)
Alphora.Dataphor.Dataphoria.Debugger.ResetSelectedProcess()
Alphora.Dataphor.Dataphoria.Debugger.InternalInitializeState(Boolean, Boolean, Boolean)
Alphora.Dataphor.Dataphoria.Debugger.UpdateDebuggerState()
Alphora.Dataphor.Dataphoria.Debugger.Start()
Alphora.Dataphor.Dataphoria.Debugger.AttachSession(Int32)
Alphora.Dataphor.Dataphoria.SessionsView.FAttachButton_Click(Object, EventArgs)
```

A second thread of the same program:

```
System.Threading.WaitHandle.WaitOne()
Alphora.Dataphor.DAE.Client.ClientProcess.Execute(...)         // ".System.Debug.WaitForPause();"
Alphora.Dataphor.Dataphoria.Debugger.DebuggerThread()
```

and a third, the connection's keep-alive, waiting inside `ClientConnection.Ping()`.

**The server was doing nothing at all.** Its fourteen threads were the host, the console logger, the two lifetime watchers, thread-pool and Kestrel infrastructure and a CoreWCF timer — not one thread in any Dataphor call. So the environment has three calls outstanding on a connection the server is not working on.

## Why this path is the suspicious one

`Debugger.DebuggerThread` exists to notice a pause: every time the debugger is let run, the environment starts a plain `Thread` that calls `Debug.WaitForPause()` on a process of its own and blocks there. `Debugger.WaitForPause` on the server side returns only when the debugger reports itself paused, which for a debugger with nothing attached is **never** — a debugger that has requested no pause is never paused. So between starting the debugger and the first stop there is always one client call outstanding that will not return, and `Debugger.Start()` then issues more calls on the same connection from the user-interface thread.

That is the shape to investigate: whether the client connection serializes calls, and what happens to a later call when an earlier one is parked in the server for an unbounded time. It is also worth asking whether the environment should issue an unbounded blocking call from a user-interface program at all, or poll `Debug.GetDebuggers()` with a budget the way the coverage scripts' `TestDebugAwaitPause` does.

## What is not the cause

- Not the five debug views' docking, which `ui-dataphoria-designers` changed on the same day: the first two occurrences were before that change and the third after it.
- Not a slow server: the server was idle, and a second client on the same server answered a script in milliseconds while the environment was wedged.
- Not the debugger failing to start: `Debug.GetDebuggers()` showed the debugger created for the environment's session in every occurrence. It is the attach that does not complete.

## What a fix has to do

Make the attach return, and keep the environment's window answering while the debugger is started and running. Whatever the mechanism turns out to be, it owes a reproduction at the lowest layer that shows it; `ClientStackTestFixture` in `tests/DAE.Server.Tests` stands the shipped client stack up in the test process and can hold a `Debug.WaitForPause()` open on one process while another call is made on the same connection.

## Where it was met

By-hand pass of `ui-dataphoria-designers`, two environments against one out-of-process server, described under *Running the development environment* in [docs/contributing/running-the-samples.md](../../docs/contributing/running-the-samples.md). Everything else about the debugger worked in that pass; this is the one thing that stopped the run twice.
