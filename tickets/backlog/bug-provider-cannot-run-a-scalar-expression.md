description: Asking the Dataphor database for a single value - a count, say - through the standard .NET database interface fails with a confusing internal error instead of giving the answer.
prereq: bug-provider-command-connection-lifetime
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/DAE.Client.Provider/Command.cs, src/client/DAE.Client.Provider/DataReader.cs
repro: verified
severity: edge-case
likelihood: unusual
tradeoffs: The only shipped feature that can reach it is exporting the result of a single-value query from the development environment's script editor, which is a strange thing to export, so a maintainer may reasonably wait until someone is actually writing .NET database code against Dataphor - and the full repair needs a reader that does not sit on a cursor, which is more work than the symptom is worth today.
----
# The ADO.NET provider cannot run an expression that is not a table

Every read through the provider goes through `DAECommand.ExecuteDbDataReader`, which prepares the command text as an expression and then opens a cursor over it:

```csharp
Prepare();
_behavior = behavior;
if (_plan == null)
	_plan = _connection.ServerProcess.PrepareExpression(PreparedCommandText, _dAERuntimeParams);
IServerCursor cursor = ((IServerExpressionPlan)_plan).Open(_dAERuntimeParams);
```

`src/client/DAE.Client.Provider/Command.cs:329` (the line moved: `bug-provider-command-connection-lifetime` added to the file above it). `ServerExpressionPlan.Open` casts the compiled plan's node to a cursor node, which only a table-valued expression has, so a scalar expression comes back as an untranslated .NET cast failure from inside the engine:

```
select 1                      -> System.InvalidCastException: Unable to cast object of type
                                 'Alphora.Dataphor.DAE.Runtime.Instructions.ValueNode' to type
                                 'Alphora.Dataphor.DAE.Runtime.Instructions.CursorNode'.
select Count(SomeTable)       -> the same, with AggregateCallNode in place of ValueNode
```

Both observed (`repro: verified`) against the in-process engine through an open `DAEConnection`. `ExecuteScalar` is affected the same way, because the provider implements it on top of `ExecuteReader`.

## Why it matters

`ExecuteScalar` over an aggregate - `SELECT COUNT(*) FROM T` in the SQL world - is the single most common use of that method in .NET database code, and the D4 spelling of it is a scalar expression. So for anyone writing .NET code against Dataphor this is a normal thing to try and it cannot be made to work: there is no form of the call that gets a single value out of the provider, short of wrapping the value in a one-row table expression by hand.

Inside this repository the exposure is much narrower, which is why the ticket is here rather than in `fix/`. The provider is reached by the development environment's script editor when the user exports a result - *Export data*, *Export schema*, *Export both* in the D4 editor, `src/windows/Dataphoria/TextEditor/D4Editor.cs:648`, which runs the editor's text through a `DAEDataAdapter`. A user who types a single-value query there and asks to export it gets the cast failure above, with nothing in the message to suggest what they did wrong. Exporting a single value to XML is an odd thing to want, hence `likelihood: unusual`. Everything else that uses the provider - the one test over a network connection, and every export of an actual table - runs table expressions and is unaffected.

The failure is loud and immediate, so nothing is corrupted and no wrong answer is produced; what the user loses is the operation and any chance of understanding why.

## What a fix has to decide

Two shapes, in increasing order of work:

- **Refuse it clearly.** Ask the prepared plan for its `DataType` before opening a cursor, and where it is not a `Schema.TableType`, raise a `ProviderException` with a new code saying that this command text is not a table expression and that `ExecuteNonQuery` is the way to run a statement. Small, honest, and it leaves the capability missing.
- **Support it**, which is what the ADO.NET contract wants: where the expression is not a table, evaluate it and return a reader over a single row of a single column. `DAEDataReader` is built around an `IServerCursor` and its plan's `TableVar.Columns`, so this needs a second shape of reader - but there is already a seam for one, the cursor-less constructor `DAEDataReader(DAECommand)` that exists for the data adapter's update path. Decide what the one column is called and what `GetSchemaTable` says about it.

The second is the better end state and the first is a reasonable step towards it. Either way the case belongs in `tests/DAE.Server.Tests/ProviderCommandTest.cs`, the characterization fixture that `bug-provider-command-connection-lifetime` creates, which deliberately leaves this behaviour out.
