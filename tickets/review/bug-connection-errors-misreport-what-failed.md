description: Error messages from the database connection layer used to come out with a raw placeholder where the detail belonged, and always claimed a SQL command was running; both are fixed, and the fix removes seven constructors of a public class, which is the part worth checking.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Connection/ConnectionException.cs, tests/DAE.Server.Tests/ConnectionExceptionMessageTest.cs, docs/migration-notes/extensions-engine.md, tools/docs-migration-notes/pages.tsv
difficulty: easy
----
## What landed

Both defects were in `src/engine/DAE/Connection/ConnectionException.cs`, a few lines apart, and both were about the statement a connection error optionally carries.

**Seven statement-taking constructors deleted.** The class had eight constructors keyed on `Codes` that took the failed SQL statement as a bare `string`, and each was ambiguous with the message-parameter (`params object[]`) constructor beside it. A caller passing one string therefore bound the *statement* overload: no message parameter was supplied, so the message rendered with its `{0}` still in it, and the detail text reported the parameter as the SQL command that had been executing. Seven call sites in six files did exactly that. Deleting the seven repairs all seven call sites without touching them - which is also why **no call site was changed in this ticket**.

The one kept is `(Codes errorCode, ErrorSeverity severity, Exception innerException, string statement)`, called by `SQLConnection.InternalWrapException` and by `SQLStoreConnection`. Keeping it is deliberate and not merely because it is used: deleting it would not fail to compile at a third-party caller, it would silently re-bind to `(Codes, ErrorSeverity, Exception, params object[])` and - because error 127105's text has no placeholder - the statement would vanish from the error with no diagnostic at all. There is a `NOTE:` at that constructor saying this, and saying that it remains ambiguous with the params overload in a combination nothing raises today.

**The detail guard.** `GetDetails()` asked `_statement != String.Empty`; an exception built without a statement has a *null* one, so the guard passed and every statement-less connection error (`ConnectionBusy`, `ConnectionClosed`, `NoTransactionInProgress`) ended with an empty SQL-command line. It is now `!String.IsNullOrEmpty(_statement)`. A statement that genuinely is the empty string produced no detail line before and produces none now.

No error code and no message text changed. What changed is which arguments reach `String.Format` and when the detail line is produced.

## What to test, and what the tests cover

`tests/DAE.Server.Tests/ConnectionExceptionMessageTest.cs` - one new fixture, four tests, over the exception class and plain arguments (no engine, no connection, no database), the shape `DataphorFaultChainTest` already uses:

| Test | What it verifies |
|---|---|
| `AnErrorWithOneStringParameterRendersItIntoTheMessage` | Both codes the seven call sites use (`UnknownSQLDataType`, `NonDeferredDataType`) render their bare-string argument into the message, and `Statement` is null - the null is what actually says the message-parameter overload bound. |
| `AnErrorWithTwoParametersRendersBothIntoTheMessage` | `StringParameterOverflow` with a parameter name and a length renders both. This call used to throw `FormatException` from inside the constructor, so raising that error would have raised a different one and lost the original. |
| `AnErrorRaisedWithNoStatementReportsNoSQLCommand` | `ConnectionBusy`'s details carry no SQL-command line. One code is enough - the three statement-less codes share the single detail path. |
| `AnErrorRaisedWithAStatementStillReportsIt` | The kept four-argument constructor still binds and its detail line names the statement. Asserted rather than left to the type checker because a careless re-removal of that overload would re-bind silently. |

**The fixture's call shapes are the thing under test.** Each call is written with a bare, unboxed, uncast string argument, exactly as the connection classes write it, because what is pinned is which overload the compiler picks for that shape. Tidying an argument into `(object)` or an explicit `object[]` would force the right overload and the test would verify nothing. The fixture's remarks say so.

## What I ran

- `dotnet build Dataphor.slnx` - 0 errors. This is the check that nothing in the tree depended on the seven deleted constructors: a surviving call to one would be a build error, and there was none.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ConnectionExceptionMessageTest|FullyQualifiedName~DataphorFaultChainTest"` - 13 passed, 0 failed (the 4 new tests and the 9 fault-chain cases; the fault-chain fixture is the other test over this exception's protocol surface). No pre-existing failures surfaced.

No existing test needed adjusting and none was adjusted. The two places the broken detail text appears outside the class and its `.resx` are both inside comments - a doc comment in `tests/DAE.Server.Tests/LiveDeviceTest.cs` and a commented-out block in `tests/libraries/TestFramework.Coverage.Scripts/Documents/DML.d4`.

## Documentation

A migration-note entry went on `docs/migration-notes/extensions-engine.md` in this commit, with `Look for` naming `ConnectionException`, `InternalWrapException` and `Statement`, and a `What to do` cell that says the removed constructors re-bind silently rather than failing to compile and that the fix is the four-argument form. The entry needed a `tools/docs-migration-notes/pages.tsv` line (the ledger that makes a quietly-moved or reworded entry a reported error) - added, key `8a1aeccd8b72`. `python tools/docs-migration-notes/check_notes.py` reports 329 entries on 30 pages, 0 errors; `python tools/docs-size-check/check_size.py` reports 0 of 58 files over the limit.

`docs/migrating-to-4.0.md` was **not** extended, per the fix ticket's test for that: its *What will have changed under you* chapter needs extending only when an entry takes the `nothing literal` form, and this entry names literal strings.

## Tripwires parked, not filed

Both recorded as `NOTE:` comments at their sites in `ConnectionException.cs`, per the ticket:

- **At the kept constructor** - it is still ambiguous with `(Codes, ErrorSeverity, Exception, params object[])`, so a future caller writing a severity, an inner exception and one intended message parameter gets the statement overload and the placeholder-still-in-it message again. It cannot be removed without the silent breakage described above, and the combination it needs (a message with exactly one parameter raised with both a severity and an inner exception) is one nothing in the class's code list is raised with today.
- **At `GetObjectData`** - it writes a `Statement` value nothing reads back: the class has no `(SerializationInfo, StreamingContext)` constructor, unlike its sibling exception classes, and .NET 10 has no `BinaryFormatter`, so the write is unreachable rather than wrong. The live path across the protocol is `DataphorFaultUtility`, which carries the statement properly. Not worth adding a constructor for nothing to call.

## Known gaps, for the reviewer

- **The seven deletions are a public-surface change and were not probed against a real third-party assembly.** The claim that a third-party call to one of the seven re-binds to the `params` overload rather than failing to compile is the C# overload-resolution rule applied by reading, not something I compiled an external caller against. The build proves only that nothing *in this tree* called them.
- **An alternative was weighed and rejected in the fix ticket, and I did not revisit it:** marking the seven `[Obsolete(error: true)]` instead of deleting them would make every caller's mistake loud, but the seven in-tree call sites would then have to force the right overload by boxing the argument, which leaves the next person who writes such a call in the same trap. Deleting is what makes the mis-binding unrepresentable. If the reviewer disagrees, that is a design call, not a defect.
- **Only `ConnectionBusy` is asserted for the no-statement detail line**, on the reasoning that the three statement-less codes reach the same single code path. That reasoning is visible in `GetDetails()` and holds, but it is a reasoning rather than three assertions.
