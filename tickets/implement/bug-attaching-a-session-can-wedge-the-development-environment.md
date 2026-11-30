description: Asking the development environment to start watching another user's session sometimes freezes the whole program, and the only way out is to kill it; stop the environment from holding open a request that by design never gets an answer.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Dataphoria/Debug/Debugger.cs, src/windows/Dataphoria/IDataphoria.cs, src/engine/DAE/Debug/Debugger.cs, src/protocol/Common/Contracts/DataphorServiceUtility.cs, src/engine/Server.Hosting/DataphorServiceHostBinding.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/DebugBreakpoints.d4, tests/UI.Tests/UI.Tests.csproj, docs/contributing/running-the-samples.md, docs/migration-notes.md
repro: verified
difficulty: medium
----
# Stop the environment holding a request open that can never be answered

Pressing **Attach** in the development environment's Sessions window sometimes never returns: the window keeps painting but answers no click and no keystroke, the session is not attached, and the program has to be killed. Seen three times by hand on 2026-11-30, and not seen during a long run in between in which attach, detach, break, step and run were all driven repeatedly.

The three captured stacks had one property in common, and it is the property this ticket removes: **the environment always has one request outstanding that is designed never to be answered.** Every time the debugger is let run, `Debugger.InternalUnpause` starts a plain `Thread` whose whole body is `process.Execute(".System.Debug.WaitForPause();", null)`, and the engine's `Debugger.WaitForPause` returns only when the debugger reports itself paused - which, between a start and the first stop, is never. So from the moment the debugger starts until the moment something stops it, one call sits in the server unanswered, and `Debugger.Start()` then issues several more calls on the same connection from the user-interface thread. Nothing on the client can ever time out: the binding sets `SendTimeout` and `ReceiveTimeout` to `TimeSpan.MaxValue`, which is the whole of "nothing recovers it".

That is the design defect to fix, and it is wrong on its own terms whether or not it is the whole mechanism: a program with a window must not hold an unbounded request open on a connection it also uses for everything else. The project's own coverage scripts already refuse to do this - `TestDebugAwaitPause` in `tests/libraries/TestFramework.Coverage.Scripts/Documents/DebugBreakpoints.d4` polls with a budget, and says in its comment that it avoids `Debug.WaitForPause()` precisely because that call "blocks with no timeout of its own".

## What was measured, and what it rules out

All of the following was measured on 2026-11-30 in Debug on one development machine, with a throwaway probe fixture built on `HostedInstance` and `ProtocolClient` - the shipped client stack over a real net.tcp connection to a real `DataphorServiceHost`. The probe was deleted afterwards; it reproduced nothing, and these numbers are what it established.

- **A call parked in the server does not block the connection.** With one `Debug.WaitForPause()` parked, a `select` on another process of the same connection answered in 1 ms, and a second, independent connection answered in 5 ms.
- **Neither does a connection full of them.** With 1 to 10 calls parked, a `select` answered in about 1 ms each time; with 11 to 14 parked it answered in 195 to 713 ms, which is the thread pool injecting threads for the in-process server rather than any connection limit. The connection was still answering with 14 parked.
- **The attach sequence does not wedge on its own.** 120 repetitions of what `Debugger.Start()` and `Debugger.ResetSelectedProcess()` do - `Debug.Start()`, then a `WaitForPause` issued on a new process from a new thread, then the `Debug.GetProcesses() where IsPaused` cursor and the `Debug.GetBreakpoints()` query from the calling thread, then `Debug.Stop()` - all completed, with the connection's keep-alive turned down to one second so that a ping was nearly always in flight too.
- **The client call path schedules nothing back on the calling thread.** Twenty calls on a quiet connection and twenty with a call parked each posted **zero** continuations to a counting `SynchronizationContext` installed on the calling thread, and a call made from a thread whose posted callbacks are never run returned in 1 ms. So the deadlock shape `HostStopSynchronizationContextTest` pins for `IHost.StopAsync` - a continuation posted back to a thread that is blocked waiting for it - is **not** present on this path.
- **The connection tolerates heavy concurrency.** 207,775 calls across 8 threads in 25 seconds on one connection, with a call parked and a one-second keep-alive, and no thread ever stalled for as long as ten seconds.
- **Being in another process, and being a single-threaded-apartment thread, change nothing.** The same attach sequence 60 times against a server in a separate process, driven from a single-threaded-apartment thread, completed.
- **Stopping the debugger releases a parked call cleanly.** Ten `Debug.Stop()` calls under a parked `WaitForPause` each let it return with no error, so the engine already has a working release path for one.

Together these rule out the explanations the captured stacks first suggested: the client channel does not serialize calls, CoreWCF does not serialize the messages of one session (`DataphorService` carries `ConcurrencyMode.Multiple`, and the measurement agrees), there is no client connection-pool limit in play, and there is no synchronization-context deadlock in the call path.

**What is not ruled out.** The real environment's user-interface thread waits inside a message-pumping wait - that is what "keeps painting but answers no click" means - so code can run reentrantly on that thread while a call is in flight, and the by-hand run had two environments against one server. Neither was reproducible here. Also worth knowing for the next capture: the three stacks were taken with `dotnet-stack report`, which samples, so "the server had no thread in any Dataphor call" is weaker evidence than it looks; a dump is what would settle it.

## What to build

**One wait, polled, on a thread the debugger owns.** Replace the one-thread-per-unpause blocking call with a single long-lived thread, started when the debugger starts and ended when it stops or is disposed, which polls the debugger's own row every 500 ms and reports the rising edge of a pause:

```
(.System.Debug.GetDebuggers() where Session_ID = SessionID())[]   -- read IsPaused
```

This is exactly the condition `Debug.WaitForPause()` waits for - the engine's `Debugger.WaitForPause` returns when its `IsPaused` is true, and `IsPaused` is the same property `GetDebuggers()` reports - so the environment's behaviour does not change, and `Debugger.UpdateDebuggerState` already reads `IsPaused` from that very query. 500 ms is also the granularity the engine's own wait loop already has (`_waitSignal.WaitOne(500)`), so no latency is given up. On the rising edge, marshal `DebuggerPaused()` to the user-interface thread as `DebuggerThread` does today.

Three things fall out of this and are part of the change, not extras. The environment stops holding any request open indefinitely, so `Start()` leaves nothing outstanding for the attach's own calls to be queued behind. `InternalUnpause` stops starting a thread, a server process and a request per call - it only resets the state and lets the poller carry on. And the `_dataphoria.DataSession.ServerSession` dependency goes with `DebuggerThread`, leaving the class reaching the server only through `IDataphoria`, which is what makes it testable with a stand-in.

Nothing in the engine changes. `Debug.WaitForPause()` the operator stays exactly as it is - the coverage scripts use it and it is a published D4 signature - and nothing on the server depends on a client holding one open: the process that issues it is on the debugger's own session and is never attached, so it counts in neither `GetRunningCount()` nor `_pausedCount`.

**Settle the timeout question, and say so at the site.** The fix ticket asked whether the client should instead have a bounded time-out. The answer is no, and the reason belongs in the code: a D4 script may legitimately run for hours, so a time-out short enough to catch a wedge would cut off correct work, which is a worse defect than the one it guards. Record it as an accepted tradeoff at `DataphorServiceUtility.DefaultBuildBinding` and at its host twin `DataphorServiceHostBinding.Build`, with the revisit condition stated: a client call that by construction cannot be answered, of which this was the only one.

**Say what to capture if it happens again.** Two sentences at the end of *Running the development environment* in `docs/contributing/running-the-samples.md`: if the window stops answering, take a dump of both processes (`dotnet-dump collect`, then `clrstack -all`) rather than a sampled report, because a sampling profiler can under-report a thread that is blocked in a wait, and that is the one question the 2026-11-30 captures left open.

## The test it owes

The reproduction could not be obtained - that is stated plainly above, and it is why this ticket's test is a characterization test of the new wait rather than a failing-then-passing reproduction. In `tests/UI.Tests`, with a stand-in `IDataphoria` that records the scripts and queries the debugger issues and runs `Invoke` inline:

- `Start()` issues no `Debug.WaitForPause()` and leaves no call outstanding.
- The poller notices a pause the stand-in reports and calls back exactly once per pause, not once per poll.
- `Stop()` and `Dispose()` end the polling thread, and a second `Start()` does not leave two of them running.

One case per behaviour, and nothing that tests the wiring: no case for the property-changed plumbing or for the `IDataphoria` members themselves.

## Where it was met

By-hand pass of `ui-dataphoria-designers`, two environments against one out-of-process server, described under *Running the development environment* in [docs/contributing/running-the-samples.md](../../docs/contributing/running-the-samples.md).

## TODO

- Replace `DebuggerThread` and the `new Thread(...)` in `InternalUnpause` in `src/windows/Dataphoria/Debug/Debugger.cs` with one polling thread the `Debugger` owns: started by `Start()` and `UpdateDebuggerState` when the debugger is running, ended by `Stop()`, `InternalClearState` and `Dispose`, polling `(.System.Debug.GetDebuggers() where Session_ID = SessionID())[]` every 500 ms and marshalling `DebuggerPaused()` to the user-interface thread on the rising edge of `IsPaused`.
- Make the poller survive a connection that has gone: a failed poll reports through the existing warnings path once and ends the thread rather than looping on the error, and a disconnect ends it as `DataphoriaDisconnected` ends the rest of the state.
- Check whether anything else in `src/windows/Dataphoria` reaches `DataSession.ServerSession` only for this, and drop the use from `Debugger` if this was its last one.
- Add the accepted-tradeoff `NOTE:` about the infinite send and receive time-outs at `DataphorServiceUtility.DefaultBuildBinding` and at `DataphorServiceHostBinding.Build`, each naming the revisit condition.
- Add the two-sentence capture instruction to the end of *Running the development environment* in `docs/contributing/running-the-samples.md`.
- Add the characterization cases above to `tests/UI.Tests` with a stand-in `IDataphoria`, registering the new file in `tests/UI.Tests/UI.Tests.csproj`, which lists its sources explicitly.
- Add a `docs/migration-notes.md` entry: `Dataphoria.Debugger.DebuggerThread` is a public member and is removed, so a custom extension that called it has to stop.
- Build (`dotnet build Dataphor.slnx`) and run the targeted tests: the new `tests/UI.Tests` cases by name, `DebuggerSessionTest`, and the `Debug*` coverage scripts, which are what pin `Debug.WaitForPause()` and the debugger's pause reporting. Name the filters used in the handoff.
- Drive the attach by hand once afterwards, following *Running the development environment*, and say in the handoff whether the attach returned and whether the window kept answering - the by-hand pass is the only check that reaches the configuration the wedge was seen in.
