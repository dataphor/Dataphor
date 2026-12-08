description: A command made the normal ADO.NET way from a Dataphor connection cannot run at all, and a connection that is kept open slowly accumulates every command ever made on it.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/DAE.Client.Provider/Connection.cs, src/client/DAE.Client.Provider/Command.cs, tests/DAE.Server.Tests/ProviderSchemaTableTest.cs
repro: verified
severity: wrong-result
likelihood: normal-use
tradeoffs: Nothing in this repository uses the ADO.NET provider - no shipped library, sample, host or test called it before `ui-client-layering`'s review - so a maintainer may reasonably park both arms until someone is actually writing ADO.NET code against Dataphor, and the second arm only costs memory, in a process that holds one connection open across very many commands.
----
# The ADO.NET provider's command-to-connection association

Two defects at one seam: how a `DAECommand` comes to be attached to the `DAEConnection` it runs on. Both are inherited from 3.1 and both were found by reading and running the provider for the first time, during the review of `ui-client-layering` (which made the provider a plain `net10.0` library, added the first test over it, and fixed two separate defects in `DAEDataReader.GetSchemaTable()`).

The theme is the one that matters for triage: **no code in this repository has ever executed this provider.** Nothing in the libraries, the samples, the hosts or (before that review) the tests calls it. So the right first task is not either repair - it is a characterization test over the provider's public surface, after which the repairs are obvious and safe. `tests/DAE.Server.Tests/ProviderSchemaTableTest.cs` is the pattern: `InProcessTestFixture` gives a live engine, and `DAEConnection.Open(IServer, IServerSession, IServerProcess)` attaches a connection to it without needing an alias or a network endpoint.

## Arm one: a command from `CreateCommand()` has no connection

`DbConnection.CreateCommand()` is documented to return a command associated with that connection, and every ADO.NET consumer written against the abstract classes uses it. `DAEConnection.CreateDbCommand()` returns `new DAECommand()`:

```csharp
protected override DbCommand CreateDbCommand()
{
	return new DAECommand();
}
```

`src/client/DAE.Client.Provider/Connection.cs`. The command's `Connection` is left null, so executing it fails:

```
Alphora.Dataphor.DAE.Client.Provider.ProviderException : DAECommand: Connection is required and is not specified.
Code: 123107
  at DAECommand.Prepare() in Command.cs:line 373
  at DAECommand.ExecuteDbDataReader(CommandBehavior behavior) in Command.cs:line 296
```

Observed (`repro: verified`) by opening a `DAEConnection` on an in-process engine, calling `connection.CreateCommand()`, setting `CommandText` and calling `ExecuteReader`. Only code that uses one of the three constructors that take a connection - `new DAECommand(text, connection)` - gets a command that works, which is why the test that found this builds its command that way and says so in a comment.

The repair looks like one line (hand `this` to the constructor the other three use), but it should not be made without arm two, because it is what makes arm two common.

## Arm two: a disposed command stays subscribed to its connection

Attaching a command to a connection subscribes the command to the connection's `BeforeClose` event, so that closing the connection cancels the command:

```csharp
if (value != null)
{
	_connection = (DAEConnection)value;
	_connection.BeforeClose += new EventHandler(ConnectionClose);
}
```

Nothing ever removes that subscription except setting `Connection` to another value or to null. `DAECommand.Dispose(bool)` does not:

```csharp
protected override void Dispose(bool disposing)
{
	Cancel();
	base.Dispose(disposing);
}
```

Both in `src/client/DAE.Client.Provider/Command.cs`. So a connection held open across many commands keeps a reference to every one of them, disposed or not, until it closes: the commands are never collected, and closing the connection calls `Cancel()` on each of them in turn. The normal ADO.NET shape - `using (DbCommand command = ...)` in a loop over one open connection - is exactly the shape that accumulates. This is `repro: verified` only as far as reading the code and the event list goes; the growth was not measured, and the ticket that takes this should measure it rather than repeat the claim.

## What a fix has to settle

- Whether `Cancel()` on a disposed command is meant to be a no-op (it reads as one today: a disposed command has no prepared plan), or whether unsubscribing in `Dispose` is the whole fix.
- Whether `CreateDbCommand` should also carry the connection's current transaction, as the three-argument constructor allows. ADO.NET consumers set `Transaction` themselves, so probably not - but say so.
- What else the provider gets wrong. Two defects in `GetSchemaTable()` came out of one test; assume more, and write the tests before the repairs.
