description: A command made the normal ADO.NET way from a Dataphor connection cannot run at all, a connection keeps hold of every command ever made on it, and a query parameter handed a number is sent to the engine as text.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/DAE.Client.Provider/Connection.cs, src/client/DAE.Client.Provider/Command.cs, tests/DAE.Server.Tests/ProviderSchemaTableTest.cs, tests/DAE.Server.Tests/OutOfProcessClientTest.cs, src/windows/Dataphoria/TextEditor/D4Editor.cs, docs/migration-notes/extensions-client-and-protocol/client-and-provider.md
repro: verified
difficulty: medium
----
# The ADO.NET provider's command surface

Three defects in how the ADO.NET provider's `DAECommand` is attached to a connection and handed its parameters. All three were reproduced and measured in the fix stage against the in-process engine, and the first two were repaired and the repairs confirmed before being reverted, so the code below is known to work rather than merely proposed.

## Correct the premise first

The ticket this came from, and the `ui-client-layering` review that filed it, both say that **nothing in this repository has ever executed this provider**. That is wrong, and the triage that followed from it was wrong. Three things execute or claim it:

- **Dataphoria's D4 editor runs the user's script through this provider when they export the result.** `D4Editor.Execute(ExportType, string)` at `src/windows/Dataphoria/TextEditor/D4Editor.cs:648` opens a `DAEConnection` on the IDE's own server, session and a process of its own, wraps the editor's text in a `DAEDataAdapter`, and calls `Fill` or `FillSchema` to write XML. That is the *Export data*, *Export schema* and *Export both* commands of the script editor - a shipped, user-reachable feature.
- **A test already covers the provider over a network.** `OutOfProcessClientTest.TheProviderOpensAConnectionAndRunsACommandOnIt` (`tests/DAE.Server.Tests/OutOfProcessClientTest.cs:359`) opens a connection from an alias against a child server process and runs `ExecuteScalar`. It works around arm one by hand, with a comment naming this ticket.
- `docs/architecture/what-is-alive.md` lists `DAE.Client.Provider` under **Working, lightly used**, not under anything dormant.

What is true is the narrower statement: no code in this repository had ever executed the provider's `CreateCommand` route or its parameters, which is why these three went unseen. Say the narrow thing in the handoff; do not repeat the wide one.

## Arm one: a command from `CreateCommand()` has no connection

`DbConnection.CreateCommand()` is documented to return a command associated with that connection, and consumers written against the abstract ADO.NET classes use it rather than a concrete constructor. `DAEConnection.CreateDbCommand()` returns a command with nothing on it:

```csharp
protected override DbCommand CreateDbCommand()
{
	return new DAECommand();
}
```

`src/client/DAE.Client.Provider/Connection.cs:205`. `command.Connection` is then null and executing the command fails in `Prepare`:

```
Alphora.Dataphor.DAE.Client.Provider.ProviderException : DAECommand: Connection is required and is not specified.
Code: 123107
  at DAECommand.Prepare() in Command.cs:line 373
  at DAECommand.ExecuteDbDataReader(CommandBehavior behavior) in Command.cs:line 296
```

The repair, confirmed working: hand the connection to the constructor the three public ones already use.

```csharp
protected override DbCommand CreateDbCommand()
{
	return new DAECommand(String.Empty, this);
}
```

**It should not carry the connection's transaction**, and cannot without new state: `DAEConnection.BeginDbTransaction` hands out a `DAETransaction` and keeps no reference to it, so there is no "current transaction" to copy. That also matches ADO.NET - `SqlConnection.CreateCommand()` leaves `Transaction` null and the consumer assigns it. Measured after the repair: `command.Transaction` is null and `command.Connection` is the connection. Say this in the handoff, because the ticket asked the question.

## Arm two: a disposed command stays attached to its connection

Attaching a command to a connection subscribes the command to the connection's `BeforeClose`, so that closing the connection cancels the command (`DbConnection` setter, `src/client/DAE.Client.Provider/Command.cs:147`):

```csharp
if (value != null)
{
	_connection = (DAEConnection)value;
	_connection.BeforeClose += new EventHandler(ConnectionClose);
}
```

Nothing removes that subscription except setting `Connection` to another value or to null, and `Dispose` does neither:

```csharp
protected override void Dispose(bool disposing)
{
	Cancel();
	base.Dispose(disposing);
}
```

**Measured, rather than asserted.** A hundred commands created on one open connection and disposed one by one, then a forced collection: the connection's `BeforeClose` held **100** subscribers and **100 of 100** disposed commands were still reachable. The connection also does not let go at `Close()` - five subscribers before the close, five after - so the accumulation is for the life of the *connection object*, not until it closes, and a connection closed and reopened cancels every command ever made on it again. The normal ADO.NET shape, `using (DbCommand command = ...)` inside a loop over one open connection, is exactly the shape that accumulates, and arm one is what will make that shape common.

The repair, confirmed working - reuse the existing unsubscribe path in the `DbConnection` setter:

```csharp
protected override void Dispose(bool disposing)
{
	Cancel();
	if (disposing)
		Connection = null;
	base.Dispose(disposing);
}
```

With that, the same measurement gives **0** subscribers and **0 of 100** still reachable, and a command disposed while it still holds a prepared plan, followed by a close of its connection, completes cleanly.

Three things about the shape:

- `Cancel()` first, then `Connection = null`: the setter calls `CheckNotPrepared()`, which throws on a prepared command, and `Cancel()` is what unprepares it. Keep that order.
- The `if (disposing)` guard is the dispose pattern, not a measured crash. `Dispose(bool)` reached from `Component`'s finalizer must not touch another managed object, and the connection is one. **The hazard is not demonstrated**: with the in-process engine, `Cancel()` after the command's process has been stopped and its session disconnected does not throw. Over a network, against a faulted channel, it might; that was not measured, so claim nothing stronger. Consider whether `Cancel()` itself belongs inside the guard for the same reason, and say which way you went and why.
- The fix only helps a command that is actually disposed. A command never disposed is still held by its connection, and the pair is a reference cycle, so its finalizer is what would run - which is the ADO.NET expectation to dispose, and is fine, but is worth a sentence in the handoff.

## Arm three: a parameter handed a value gets no type from it

`DAEParameterCollection.Add(string parameterName, object value)` - the convenience every ADO.NET consumer reaches for - builds a `DAEParameter` through the constructor that records the name and the value and nothing else (`src/client/DAE.Client.Provider/Command.cs:730`):

```csharp
public DAEParameter(string name, object value)
{
	_name = name;
	_value = value;
}
```

`_type` keeps its field initialiser, `DAEDbType.String`, so the parameter is declared to the engine as a `System.String` whatever is in it. Observed:

```
command.CommandText = "select ZzProbe where ID = AID";   // ID is an Integer column
command.DAEParameters.Add("AID", 2);
// parameter DAEDbType = String, DbType = String
// Alphora.Dataphor.DAE.Compiling.CompilerException: Unable to resolve operator reference "iCompare" with signature "(System.Integer, System.String)".
```

It works by accident for a string value and fails for every other type - with an error that names the engine's operator resolution and gives no hint that the parameter is the cause. The explicitly typed routes are sound and were both confirmed: `Add("AID", DAEDbType.Integer)` then setting `Value`, and `CreateParameter()` with `DbType = DbType.Int32`.

**Recommended repair:** infer the type from the value in that constructor, which is where ADO.NET consumers expect inference (`SqlParameter` infers `SqlDbType` the same way) and which needs no new state. Assign through the `DAEDbType` *property*, not the field, so `DbType` is kept in step by the existing setter. The pairs are already asserted in the other direction by `DAEDataReader.GetNativeType`: `bool`→`Boolean`, `byte`→`Byte`, `short`→`Short`, `int`→`Integer`, `long`→`Long`, `decimal`→`Decimal`, `string`→`String`, `DateTime`→`DateTime`, `TimeSpan`→`TimeSpan`, `Guid`→`GUID`, `byte[]`→`Raw`. `Money` has no CLR type of its own, and `GetNativeType` already collapses `Money` and `Decimal` onto `decimal`, so `decimal` maps to `Decimal`. Where the value is null, or its type is not in the list, leave the existing default rather than guessing.

**The alternative, named so you can reject it deliberately:** infer at `Prepare` time from whatever `Value` holds, when no type was ever set explicitly. That would also cover a parameter constructed bare and given a value later, but it needs a "the type was set" flag and it changes what `DAEDbType` reports before the command runs. Take the constructor form unless you find a consumer shape that needs the other, and say so.

## The characterization test is the deliverable, not the three repairs

Three defects came out of one afternoon of running this code, on top of the two `ui-client-layering`'s review found in `GetSchemaTable()`. The repairs are each a few lines; what keeps the next three from going unseen is a fixture over the provider's public command surface. Write it first, red, then repair.

`tests/DAE.Server.Tests/ProviderSchemaTableTest.cs` is the pattern to copy: `InProcessTestFixture` gives a live engine, and `DAEConnection.Open(IServer, IServerSession, IServerProcess)` attaches a connection to it with no alias and no network endpoint. Put the new fixture beside it as `tests/DAE.Server.Tests/ProviderCommandTest.cs`, and **do not** mark it `[Parallelizable]`, for the reason that file records. A class name starting with `P` already falls in the first of the six suite parts, so no test-part filter changes.

These behaviours were all run in the fix stage and all work today; pin them, so a later change to the provider or to the engine underneath it has to say so:

- A reader over `select <table>` and over a bare table name, with the rows and the values.
- `CommandType.TableDirect`, which prepends `select ` to the text.
- `ExecuteNonQuery` over an insert, which returns **0** and not 1 - deliberate ("Dataphor doesn't report modified rows"), and surprising enough to a reader of the ADO.NET contract that it is worth a case of its own.
- `ExecuteScalar` over a table expression, which gives the first column of the first row.
- A parameter by explicit `DAEDbType`, and one through `CreateParameter()` with a `DbType`.
- `BeginTransaction` with an insert and a `Rollback`, where the row is gone afterwards.
- `DAEDataAdapter.Fill` into a `DataSet` - the path Dataphoria's export takes - with the row count.
- A command reused across a `Close()` and a reopen of its connection.

And the three arms' own reproductions:

- `connection.CreateCommand()` gives a command whose `Connection` is that connection and whose `Transaction` is null, and it executes.
- Disposing commands releases them: create and dispose a hundred on one open connection, force a collection, assert none is still reachable. Build them inside a helper method rather than in the test body, so no local held alive by the Debug JIT keeps the last one up; the measurement above was taken that way and gave a clean 0 of 100 after the repair and 100 of 100 before, so no tolerance was needed. If the case proves flaky anyway, allow a small one and put a `NOTE:` at the site saying why. A subscriber count read off the event's backing field by reflection is the other way to see this - it is what the fix stage used to measure - but prefer the reachability assertion: it is the thing that matters and it does not pin a private field.
- `Add("AID", 2)` against an Integer column runs and returns the row.

Nothing for wiring or getters: no case for `ConnectionTimeout`, `DesignTimeVisible`, `Database`, `State` on its own, or `ICloneable` on either class.

## Not in this ticket

`ExecuteReader` and `ExecuteScalar` cannot run an expression that is not a table. `ExecuteDbDataReader` always calls `PrepareExpression` then `Open`, and the engine's `Open` casts the plan's node to a cursor node, so `select 1` and the canonical `ExecuteScalar` shape `select Count(<table>)` both come back as a raw `System.InvalidCastException` from `ServerExpressionPlan.Open`. That is a different root cause at a different site, it needs a reader that does not hold an `IServerCursor`, and it is filed as `backlog/bug-provider-cannot-run-a-scalar-expression`. Do not fix it here; if your characterization fixture wants a case for it, leave it out and let that ticket add it.

## Migration notes

Both pieces are things a custom C# extension can notice, so they need entries on `docs/migration-notes/extensions-client-and-protocol/client-and-provider.md`, in the same commit - the page the two `GetSchemaTable` and `DAEConnection.Open` entries from `ui-client-layering` are already on. Two entries read better than one, their `Look for` strings being different: the command-to-connection pair (`CreateCommand`, `DAECommand`, `Dispose`) and the parameter inference (`DAEParameter`, `DAEDbType`, `Add`). The page is at 2,748 words of its 4,000-word cap, so there is room; run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py` afterwards.

## Tests to run

Build, then the targeted set - the new fixture and every existing test that touches the provider, which the one filter below catches, `OutOfProcessClientTest.TheProviderOpensAConnectionAndRunsACommandOnIt` included:

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~Provider" --logger "console;verbosity=normal"
```

Those two existing cases took 12.5 s together on this machine before any change. No part command and no whole test project: the diff is three files in one assembly nothing else compiles against.

## TODO

- Write `tests/DAE.Server.Tests/ProviderCommandTest.cs` over `InProcessTestFixture`, covering the behaviours listed above and the three arms' reproductions, and watch the three arm cases fail for the reasons quoted here before repairing anything.
- Arm one: `DAEConnection.CreateDbCommand()` returns `new DAECommand(String.Empty, this)`.
- Arm two: `DAECommand.Dispose(bool)` unsubscribes from the connection, with the `if (disposing)` guard and `Cancel()` before it; decide and record whether `Cancel()` moves inside the guard too.
- Arm three: `DAEParameter(string name, object value)` infers `DAEDbType` from the value's CLR type through the property setter, leaving the default for a null value or an unmapped type.
- Drop the hand-made `command.Connection = connection;` workaround from `OutOfProcessClientTest.TheProviderOpensAConnectionAndRunsACommandOnIt` and rewrite the comment above it, which names this ticket's arm one.
- Rewrite the comment at `tests/DAE.Server.Tests/ProviderSchemaTableTest.cs:44`, which says `CreateCommand()` returns a command with no connection; switch that case to `connection.CreateCommand()` if it reads better, or leave the constructor and say why.
- Add the two migration-note entries and run `check_notes.py` and `check_size.py`.
- Run the two commands under *Tests to run* and name the filter in the handoff.
- In the handoff: correct the "nothing executes this provider" premise with the three call sites above, answer the transaction question from arm one, and state plainly that an *undisposed* command is still held by its connection after this ticket.
