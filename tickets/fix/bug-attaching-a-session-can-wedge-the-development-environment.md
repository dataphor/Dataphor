description: Asking the development environment to start watching another user's session sometimes freezes the whole program: the window stops responding to everything and never recovers, and the only way out is to kill it.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Dataphoria/Debug/Debugger.cs, src/windows/Dataphoria/Debug/SessionsView.cs, src/windows/Dataphoria/Dataphoria.cs, src/protocol/Client/Client/ClientProcess.cs, src/protocol/Client/Client/ClientConnection.cs, src/engine/DAE/Debug/Debugger.cs, src/protocol/Common/Contracts/DataphorServiceUtility.cs, src/engine/Server/Service/DataphorService.cs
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

## What the review pass established from the source, without reproducing it

Read on 2026-11-30 by the review of `ui-dataphoria-designers`. None of this was measured against a wedged program; it is what the code says, and it narrows where to look.

- **No client call can ever time out.** The client's binding is built by `DataphorServiceUtility.DefaultBuildBinding` - a `CustomBinding` over a binary message encoder and `TcpTransportBindingElement` - and it sets `SendTimeout` and `ReceiveTimeout` to `TimeSpan.MaxValue`, as the host's binding does. So a call the server stops answering never returns and nothing in the client ever notices, which is the whole of "nothing recovers it". The product already knows this property: the keep-alive comment in `src/protocol/NativeCLI/NativeCLISession.cs` records it as the reason that keep-alive must not run on a thread-pool timer. Whether the right answer here is a bounded call rather than an unbounded one is part of what this ticket has to settle, and it is a policy question - a D4 script may legitimately run for minutes, so a timeout that fires wrongly is its own defect.
- **The server does not serialize the calls.** `DataphorService` carries `[ServiceBehavior(InstanceContextMode = InstanceContextMode.Single, ConcurrencyMode = ConcurrencyMode.Multiple, UseSynchronizationContext = false)]`, so there is no per-instance-context throttle to queue a second call behind the parked `WaitForPause`. That rules out the first explanation the captured stacks suggest, and it makes "the server had no thread in any Dataphor call" harder rather than easier to explain: the call never reached the dispatcher.
- **All three outstanding calls share one channel.** `ClientServer.Open` builds one `ChannelFactory<IClientDataphorService>` and one `ChannelHolder` over it, and every `GetServiceInterface()` in the client stack - the user-interface thread's, the debugger thread's and the keep-alive's - returns that holder's single channel. Each call is `channel.Begin<Op>(...)` followed by a blocking `result.AsyncWaitHandle.WaitOne()`. So the question to settle first is whether a single request-reply channel over this transport, on .NET's WCF client libraries rather than .NET Framework's, admits concurrent requests at all, and what it does with the third one; no connection-pool settings are configured anywhere in the repository.
- **Why that would be intermittent.** Two of the three calls are started by the attach itself, but the keep-alive's `PingConnection` fires on its own interval. If the limit is on concurrent requests per channel, whether the attach wedges depends on whether a ping is outstanding when it runs - which matches a pass that attached and detached repeatedly without trouble and then wedged three times.

## What is not the cause

- Not the five debug views' docking, which `ui-dataphoria-designers` changed on the same day: the first two occurrences were before that change and the third after it.
- Not a slow server: the server was idle, and a second client on the same server answered a script in milliseconds while the environment was wedged.
- Not the debugger failing to start: `Debug.GetDebuggers()` showed the debugger created for the environment's session in every occurrence. It is the attach that does not complete.

## What a fix has to do

Make the attach return, and keep the environment's window answering while the debugger is started and running. Whatever the mechanism turns out to be, it owes a reproduction at the lowest layer that shows it; `ClientStackTestFixture` in `tests/DAE.Server.Tests` stands the shipped client stack up in the test process and can hold a `Debug.WaitForPause()` open on one process while another call is made on the same connection.

## Where it was met

By-hand pass of `ui-dataphoria-designers`, two environments against one out-of-process server, described under *Running the development environment* in [docs/contributing/running-the-samples.md](../../docs/contributing/running-the-samples.md). Everything else about the debugger worked in that pass; this is the one thing that stopped the run twice.
