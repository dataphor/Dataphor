description: A command made the normal ADO.NET way from a Dataphor connection could not run at all, a connection kept hold of every command ever made on it, and a query parameter handed a number was sent to the engine as text. All three are fixed and the provider's command surface now has a characterization fixture over it.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/DAE.Client.Provider/Command.cs, src/client/DAE.Client.Provider/Connection.cs, tests/DAE.Server.Tests/ProviderCommandTest.cs, tests/DAE.Server.Tests/OutOfProcessClientTest.cs, tests/DAE.Server.Tests/ProviderSchemaTableTest.cs, docs/migration-notes/extensions-client-and-protocol/client-and-provider.md, tools/docs-migration-notes/pages.tsv
repro: verified
difficulty: medium
----
# Review: the ADO.NET provider's command surface

Three defects in how `DAECommand` is attached to a connection and handed its parameters, all repaired, plus the characterization fixture the ticket called its real deliverable. The fixture was written first and all three arms were watched fail for the exact reasons the implement ticket quoted before anything was repaired.

## Correcting the premise, narrowly

The claim in the ticket this came from - that nothing in this repository has ever executed this provider - is wrong, and the implement ticket already said so. Confirmed again here, so the reviewer does not have to:

- **Dataphoria's D4 script editor runs the user's script through this provider for its three *Export* commands.** `D4Editor.Execute(ExportType, string)` at `src/windows/Dataphoria/TextEditor/D4Editor.cs:648` opens a `DAEConnection` on the IDE's own server and session and a process of its own (line 655), wraps the editor's text in a `DAEDataAdapter` (line 661) and calls `Fill` or `FillSchema` to write XML. A shipped, user-reachable feature.
- `OutOfProcessClientTest.TheProviderOpensAConnectionAndRunsACommandOnIt` already covered the provider over a network, working around arm one by hand. That workaround is gone, and the case now calls `connection.CreateCommand()` with nothing added.
- `docs/architecture/what-is-alive.md:8` lists `DAE.Client.Provider` under **Working, lightly used**. Unchanged - it was already right, so no documentation moved.

The true, narrow statement: nothing in this repository had ever executed the provider's `CreateCommand` route or its parameters. A grep for `DAEParameter`, `DAEConnection`, `DAEDataAdapter` and `CreateCommand()` over `src`, `libraries`, `samples`, `tools` and `tests` finds exactly those three sites and nothing else, so no other consumer in the tree could notice any of the three repairs.

## What changed

**Arm one - `DAEConnection.CreateDbCommand()`** (`Connection.cs:205`) returns `new DAECommand(String.Empty, this)` instead of `new DAECommand()`. Before: `command.Connection` was null and the command threw `ProviderException` 123107, "Connection is required and is not specified", from `Prepare`.

**The transaction question the ticket asked, answered:** the new command carries **no** transaction, and that is both the only thing possible and the right thing. `DAEConnection.BeginDbTransaction` constructs a `DAETransaction` and keeps no reference to it, so there is no "current transaction" on the connection to copy without inventing new state; and `SqlConnection.CreateCommand()` leaves `Transaction` null for the consumer to assign as well. The test asserts `command.Transaction` is null, so a later change that starts copying one has to say so.

**Arm two - `DAECommand.Dispose(bool)`** (`Command.cs:64`) now does `Cancel()` then `Connection = null`, both inside an `if (disposing)` guard. Assigning `Connection` is the one path that unsubscribes from the connection's `BeforeClose`, which is what was holding every command.

**The `Cancel()` question the ticket asked, answered: `Cancel()` moved inside the guard too.** Reasons, in order of weight: `Cancel()` unprepares the plan *through the connection's process*, so it touches another managed object, which `Dispose(bool)` reached from `Component`'s finalizer must not do; a command and its connection reference each other (command holds connection, connection's `BeforeClose` holds a delegate on the command), so an undisposed pair is finalized as one cycle with no ordering between its members; and an exception on the finalizer thread ends the process, which is strictly worse than the thing it would be cleaning up. The cost - an *undisposed* command no longer unprepares its plan from the finalizer - is paid by code that is already breaking the ADO.NET contract, and the server releases the plan when the process stops. **This is a deliberate behaviour narrowing and the clearest thing in the diff for a reviewer to disagree with**; the reasoning is at the site as a comment, not only here. Note the implement ticket was explicit that the finalizer hazard is *not* demonstrated - with the in-process engine, `Cancel()` after the process has been stopped does not throw. The argument is the dispose pattern plus the reference cycle, not a measured crash.

**Arm three - `DAEParameter(string name, object value)`** (`Command.cs:745`) infers `DAEDbType` from the value's CLR type through a new private static `TryInferDAEDbType`, assigning through the `DAEDbType` **property** so the existing setter keeps `DbType` in step. Eleven pairs, which are `DAEDataReader.GetNativeType`'s read backwards. A null value, a `DBNull` and an unmapped type infer nothing and keep the existing `String` default. The alternative the ticket named - inferring at `Prepare` time - was **not** taken: it needs a "the type was set" flag and it changes what `DAEDbType` reports before the command runs, and no consumer shape in the tree needs it.

## Tests added

All in `tests/DAE.Server.Tests/ProviderCommandTest.cs`, a new `InProcessTestFixture` beside `ProviderSchemaTableTest` and deliberately **not** `[Parallelizable]`, for the reason that file records. `P` is in the first of the six suite parts, so no test-part filter changed. 13 cases, 2.3 s of test time between them.

| Case | What it pins |
|---|---|
| `AReaderGivesTheRowsOfASelect` | a reader over `select <table>` and over a bare table name gives the rows and the values |
| `TableDirectPrependsSelectToTheCommandText` | `CommandType.TableDirect` runs the text with `select ` prepended |
| `ExecuteNonQueryReportsNoRowsForAnInsertThatSucceeded` | returns **0**, not 1, for an insert that worked - deliberate, and surprising against the ADO.NET contract |
| `ExecuteScalarGivesTheFirstColumnOfTheFirstRow` | the scalar is the first column of the first row of a table expression |
| `AParameterDeclaredWithADataphorTypeRestrictsTheQuery` | `DAEParameters.Add(name, DAEDbType)` then `Value` reaches the engine with its type |
| `AParameterFromCreateParameterCarriesItsDbTypeToTheEngine` | the generic ADO.NET route - `CreateParameter()` with a `DbType` - does too |
| `ATransactionRolledBackLeavesNoRowBehind` | `BeginTransaction`, an insert, `Rollback`: the row is gone and the process is out of its transaction |
| `TheDataAdapterFillsADataSet` | `DAEDataAdapter.Fill` - the path Dataphoria's export takes - with the row count and a value |
| `ACommandRunsAgainAfterItsConnectionIsClosedAndReopened` | the close cancels the command and it prepares a new plan on the next run |
| `CreateCommandGivesACommandAttachedToTheConnection` | **arm one**: `Connection` is that connection, `Transaction` is null, and it executes. Failed before as `Expected: same as <DAEConnection> But was: null` |
| `DisposingACommandReleasesItFromItsConnection` | **arm two**: 100 commands created and disposed on one open connection, then a forced collection, and none still reachable. Failed before as `Expected: 0 But was: 100` |
| `AParameterGivenAValueAndNoTypeIsSentAsTheTypeOfThatValue` | **arm three**: `Add("AID", 2)` against an Integer column runs, returns the row, and the parameter reports `Integer`. Failed before with the compiler's `iCompare (System.Integer, System.String)` |
| `TheInferredDataphorTypeOfEachValueType` | the whole inference map in one case - eleven CLR types, the null and unmapped fallbacks, and two `DbType` spot checks that the property setter keeps it in step. Failed before with twelve `But was: String` |

The last of those is the generalized case rather than one test per CLR type: the thing with branching in it is the map, and one `Assert.Multiple` over it reports every pair that is wrong in a single run.

Nothing was added for wiring or getters - no case for `ConnectionTimeout`, `DesignTimeVisible`, `Database`, `State` alone or `ICloneable`.

`ProviderSchemaTableTest.cs:44` kept its constructor and its stale comment was rewritten: the constructor keeps the whole command one expression, and which route a command comes from is now `ProviderCommandTest`'s subject rather than that fixture's.

## Tests run

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~Provider" --logger "console;verbosity=normal"
```

That one filter is the whole targeted set: the new fixture's 13 cases, `ProviderSchemaTableTest`, and `OutOfProcessClientTest.TheProviderOpensAConnectionAndRunsACommandOnIt`, whose hand-made workaround this ticket deleted. **15 of 15 pass, 13.7 s.** Build: 0 errors. No part command and no whole test project: the diff is two source files in one assembly, and a grep over the tree says nothing else in it compiles against either one.

## Review findings (from implement)

- **Tripwire parked as a `NOTE:` at `src/client/DAE.Client.Provider/Command.cs`, above `TryInferDAEDbType`'s switch.** The inference map and `DAEDataReader.GetNativeType` are each other read backwards and nothing checks that they agree, so a Dataphor type added to one and not the other silently stops round-tripping. Conditional, not wrong today: the new test pins every pair that exists.
- No bugs met along the way and no tickets filed.

## Known gaps - flag these rather than take the diff as finished

- **An undisposed command is still held by its connection, after this ticket.** The repair only helps a command that is actually disposed. A command and its connection reference each other, so an undisposed command lives until the connection does, and its finalizer is what runs - which is the ADO.NET expectation to dispose and is fine, but it is not a leak this ticket removes. One such command exists in the product right now and is harmless: `DAEDataAdapter` constructs a `DAECommand` and `DbDataAdapter.Dispose` does not dispose `SelectCommand`, so Dataphoria's export leaves its command attached - to a connection it disposes in the same `using` a few lines later.
- **The finalizer hazard behind the `if (disposing)` guard is argued, not measured.** Nobody has seen `Cancel()` throw from a finalizer. Over a network against a faulted channel it might; that was not measured here either.
- **Null parameter values are untested, before and after.** `Add(name, null)` and `Add(name, DBNull.Value)` keep the `String` default, which is what the ticket asked for, but whether either then *executes* is not covered by any case and is not changed by this diff. A reviewer who wants that covered should treat it as new behaviour to establish, not as a regression.
- **Reachability is the assertion in the dispose case, and reachability can be flaky.** It gave a clean 0 of 100 after the repair and 100 of 100 before, across several runs, with the commands built inside a helper method so no Debug-build local holds the last one up - so no tolerance was needed and none was added. If it ever flakes in CI, the fix is a small tolerance with a `NOTE:` at the site, not deleting the case.
- **`ExecuteReader` and `ExecuteScalar` still cannot run an expression that is not a table** - `select 1`, and the canonical `ExecuteScalar` shape `select Count(<table>)`, come back as a raw `InvalidCastException` from `ServerExpressionPlan.Open`. Out of scope by the ticket's own instruction, filed as `backlog/bug-provider-cannot-run-a-scalar-expression`, and the new fixture says in its remarks why it has no case for it.

## Migration notes

Two entries appended to `docs/migration-notes/extensions-client-and-protocol/client-and-provider.md`, with their two lines in `tools/docs-migration-notes/pages.tsv`: the command-to-connection pair (`CreateCommand`, `DAECommand`, `Dispose`) and the parameter inference (`DAEParameters`, `DAEParameter`, `DAEDbType`). Two rather than one because their `Look for` strings are different. `python tools/docs-migration-notes/check_notes.py` reports 293 entries on 25 pages, 0 errors; `python tools/docs-size-check/check_size.py` reports 0 over the limit. The `Look for` cross-check in `tools/docs-migration-notes/README.md` was run over this page and both new cells' terms appear in their own rows.

## What a reviewer should look at first

- The `if (disposing)` guard around `Cancel()` in `DAECommand.Dispose(bool)` - the one deliberate behaviour narrowing in the diff, argued from the dispose pattern rather than from a measurement.
- Whether leaving the `String` default for a null, a `DBNull` and an unmapped value is the right call, against throwing or against inferring at `Prepare` time.
- Whether `decimal` → `Decimal` rather than `Money` is right. It follows `GetNativeType`, which collapses both onto `decimal`, so there is no way to tell them apart from a value - but it means a parameter for a Money column has to be typed explicitly.
