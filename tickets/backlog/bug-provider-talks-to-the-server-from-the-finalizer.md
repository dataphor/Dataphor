description: When a program using the .NET database provider forgets to close a connection or a transaction, the tidy-up that happens later, on the thread .NET uses to reclaim forgotten objects, still calls all the way back to the database server - and if that call fails, the whole program is terminated with no error anybody can catch.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/DAE.Client.Provider/Connection.cs, src/client/DAE.Client.Provider/Transaction.cs
repro: static
severity: edge-case
likelihood: unusual
tradeoffs: Guarding the finalizer path means an application that never disposes its connection stops leaving its server session and process behind only if it is tidy - a careless program would leak a session on the server rather than risk the crash - and that is a worse everyday outcome in exchange for removing a failure nobody has yet seen; a maintainer may prefer the current trade, or prefer the third option below (keep the cleanup, swallow everything on that path) to either.
----
# The provider's connection and transaction reach the server from the finalizer

.NET calls an object's finalizer on a dedicated thread when the object is reclaimed without having been disposed. Two rules apply there: the other managed objects the finalizer can see may already have been finalized themselves, in no particular order; and an exception that escapes a finalizer terminates the process, with no `try` anywhere able to catch it. So a `Dispose(bool)` written to the standard pattern does the work that touches other objects only when its argument says it is on the dispose path, and does nothing on the finalizer path.

Two of the provider's classes do the opposite.

**`DAEConnection.Dispose(bool)`** closes the connection whatever path it is on:

```csharp
protected override void Dispose(bool disposing)
{
    Close();
    base.Dispose(disposing);
}
```

`src/client/DAE.Client.Provider/Connection.cs:37`. `DbConnection` derives from `System.ComponentModel.Component`, whose finalizer calls `Dispose(false)`, so an undisposed connection runs the whole of `Close()` on the finalizer thread. For a connection the provider opened itself that is: raising `BeforeClose`, which cancels every command still attached and so unprepares each one's plan through the process; `IServerSession.StopProcess`; `IServer.Disconnect`; and then `ServerConnection.Dispose`, which stops an in-process engine, stops a service host, or closes the client's channel to a server in another process, depending on the kind of alias the connection was opened on. Any of those can fail - the server on the other end may have gone away, which is one of the likelier reasons a program's connection was abandoned in the first place - and a failure there ends the process.

**`DAETransaction`** declares its own finalizer for the same method:

```csharp
~DAETransaction()
{
    Dispose(false);
}
```

`src/client/DAE.Client.Provider/Transaction.cs:51`, over a `Dispose(bool)` that reads `_connection.InTransaction` - a call on the connection's process - and then calls `Rollback()`, which is another. So an abandoned transaction asks the server to roll back from the finalizer thread, against a connection object that may itself have been finalized a moment earlier.

## Why this is being written down now

`bug-provider-command-connection-lifetime` met exactly this question for the third class, `DAECommand`, whose `Dispose(bool)` cancelled the command - and so unprepared its plan through the connection's process - on both paths. It now does that work only when disposing, and the reasoning is in a comment at the site: a command and its connection reference each other, so an undisposed pair is finalized as one cycle with no ordering between its members. The same reasoning applies unchanged to the two classes above, and neither was in that ticket's scope. The review of it found them (`ticket(implement): bug-provider-command-connection-lifetime` is the implementation; the review notes are in `complete/bug-provider-command-connection-lifetime`).

**Not reproduced.** Nobody has seen either of these crash a process; the finding is from reading the dispose pattern, which is also all the command's guard rests on. What would confirm it: open a provider connection against a server in another process, stop that server, drop the reference without disposing and force a collection - the finalizer then runs `Close()` against a channel that cannot answer. The same shape with a `DAETransaction` left unrolled back.

## What a fix has to decide

Three shapes, and the choice is the whole ticket:

- **Guard both, as the command now is** - do the work when disposing and nothing otherwise. Correct by the pattern, and the cost is that an application which never disposes its connection no longer stops its process or disconnects its session at all: the server holds that session until the connection times out or the process exits. For a careless application that is a real regression in behaviour, traded for a failure mode that is rare but fatal.
- **Keep the cleanup and make it safe** - leave the close on both paths but wrap the finalizer path so nothing escapes it. Keeps today's tidying, removes the crash, and leaves the other half of the hazard (reaching objects that may already be finalized) in place.
- **Do nothing on the finalizer path and drop the finalizer** - which is what `SqlConnection` does: its finalizer does no work, and an undisposed connection is simply not returned to the pool. The honest version of the first option for a provider with no pool.

Whichever is chosen, both classes should end up with the same answer as `DAECommand`, so that the provider has one rule rather than three.
