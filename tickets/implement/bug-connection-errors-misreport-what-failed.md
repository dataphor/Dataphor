description: Error messages about a database connection come out wrong in two ways: the detail the message exists to name - which data type, which parameter - appears as a raw placeholder, and every such error claims that a SQL command was running even when none was.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Connection/ConnectionException.cs, src/engine/DAE/Connection/SQLConnection.cs, src/engine/DAE/Store/SQLStoreConnection.cs, tests/DAE.Server.Tests/ConnectionExceptionMessageTest.cs, docs/migration-notes/extensions-engine.md
difficulty: easy
repro: verified
----
## What is wrong

Every error raised by Dataphor's database connection layer is a `ConnectionException` (`src/engine/DAE/Connection/ConnectionException.cs`). Two things about that class make its errors misreport what happened. Both were reproduced on 2026-12-13 on .NET 10, by constructing the exceptions against the shipped `Alphora.Dataphor.DAE.dll` and printing `Message` and `GetDetails()`.

**One - the message loses the only detail it carries.** The class offers constructors taking the message's parameters (`params object[]`) and, beside each of them, a constructor taking the SQL statement that failed as a single `string`. A caller passing one string therefore binds to the *statement* constructor: the string is filed away as the statement, no message parameter is supplied, and the message is rendered with its placeholder still in it. Observed:

```
Message : Unknown SQL data type class "{0}".
Details : Exceptions occurred while executing SQL command: "SQLByteArrayType"
```

The type name the message exists to report is reported as the SQL command that was executing instead. Seven call sites do exactly this today, in six files:

- `src/engine/Server/Connection/MSSQLCommand.cs:138` and `:424` - `UnknownSQLDataType`, the parameter type the SQL Server command has no arm for
- `src/engine/Store.SQLite/SQLiteCommand.cs:105` - the same, for SQLite
- `libraries/Connection/Source/OLEDBConnection.cs:188` - the same, for OLE DB
- `libraries/ODBCConnection/Source/ODBCConnection.cs:151` - the same, for ODBC
- `libraries/PGSQLConnection/Source/PostgreSQLCommand.cs:147` - the same, for PostgreSQL
- `src/engine/Server/Connection/DotNetCursor.cs:158` - `NonDeferredDataType`, the column type the shared .NET cursor cannot read deferred

An eighth site, `src/engine/Server/Connection/MSSQLServerCursor.cs:110`, passes an `int` and so binds correctly; it is listed only so the implement stage does not mistake it for a case to change.

A third shape of the same trap is worse and nothing reaches it today: a call passing a string **and** further message parameters binds to a constructor taking both, and the message is then rendered against the wrong argument list, so the constructor itself throws `FormatException` - raising an error would raise a different error and lose the original. Reproduced with `new ConnectionException(Codes.StringParameterOverflow, "P1", 10)`:

```
THREW : System.FormatException: Index (zero based) must be greater than or equal to zero and less than the size of the argument list.
```

`StringParameterOverflow` (error 127120, *String value exceeds length ({1}) of parameter "{0}".*) is the one message in the class's own code list with two parameters, and nothing raises it - which is why this has never been seen.

**Two - every one of these errors claims a SQL command was running.** `GetDetails()` adds the statement to the detail text when it has one, but its guard asks whether the statement is the empty string, and an exception built without one has a *null* statement rather than an empty one. So the guard passes and the detail line is produced with nothing in it. Reproduced for `ConnectionBusy`, `ConnectionClosed` and `NoTransactionInProgress`, none of which happens while executing anything:

```
Message : Connection is busy.
Details : Exceptions occurred while executing SQL command: ""
```

## The fix, and that it works

Both defects are in that one file, a few lines apart, and both are about the same field - the statement a connection error optionally carries.

**The statement itself stays.** It is read for the detail text and it crosses the client protocol: `DataphorFaultUtility` copies it onto the fault (`src/engine/DAE/Contracts/DataphorFaultUtility.cs:52`) and rebuilds it on the other side through the seven-argument constructor (`:109`).

**What goes is the ambiguity.** There are eight statement-taking constructors keyed on `Codes`, and every one of them is ambiguous with the message-parameter constructor beside it. Exactly one is called anywhere in the tree:

```csharp
public ConnectionException(Codes errorCode, ErrorSeverity severity, Exception innerException, string statement)
```

called by `SQLConnection.InternalWrapException` (`src/engine/DAE/Connection/SQLConnection.cs:223`) and by `SQLStoreConnection` (`src/engine/DAE/Store/SQLStoreConnection.cs:501`). **Keep that one and delete the other seven.** Then a call passing a bare string has only the `params object[]` constructor to bind to, and all seven call sites are repaired without being touched.

This was verified, not inferred: a copy of the class patched exactly that way was compiled out of tree against the real `DAEException` and the real resource manager, and the same calls run against it (2026-12-13).

| Call, written exactly as the call site writes it | Before | After |
|---|---|---|
| `new ConnectionException(Codes.UnknownSQLDataType, "SQLByteArrayType")` | `Unknown SQL data type class "{0}".` + a detail line naming the type as the SQL command | `Unknown SQL data type class "SQLByteArrayType".`, no detail line |
| `new ConnectionException(Codes.NonDeferredDataType, "nvarchar")` | `Source data type "{0}" does not support deferred reading.` + the same wrong detail line | `Source data type "nvarchar" does not support deferred reading.`, no detail line |
| `new ConnectionException(Codes.ConnectionBusy)` | `Connection is busy.` + `Exceptions occurred while executing SQL command: ""` | `Connection is busy.`, no detail line |
| `new ConnectionException(Codes.StringParameterOverflow, "P1", 10)` | `FormatException` | `String value exceeds length (10) of parameter "P1".` |
| `new ConnectionException(Codes.SQLException, ErrorSeverity.Application, inner, "select 1 from Foo")` | detail line naming the statement | unchanged - still binds the kept constructor, still names the statement |

The guard is the other half and is one line: `_statement != String.Empty` becomes `!String.IsNullOrEmpty(_statement)`. A statement that genuinely *is* the empty string produced no detail line before and produces none after, so nothing there changes.

**No error code and no message text changes.** What changes is which arguments reach `String.Format` and when the detail line is produced. Nothing in the tree asserts the broken text: the two places the string *Exceptions occurred while executing SQL command* appears outside the class and its `.resx` are both inside comments - a doc comment in `tests/DAE.Server.Tests/LiveDeviceTest.cs` (whose assertion is `Does.Contain("Transaction failure on device")`) and a commented-out block in `tests/libraries/TestFramework.Coverage.Scripts/Documents/DML.d4`. So no existing test needs adjusting, and none should be.

## The part that needs care: this is a public surface

Deleting seven public constructors of a public type is a compatibility change, and a custom C# connection class could be calling one. Two things follow.

**Keeping the one used constructor is deliberate, and not just because it is used.** A third-party connection class most naturally carries a statement by overriding `InternalWrapException`, which is to say by calling exactly that constructor. Were it deleted, such a call would not fail to compile - it would silently re-bind to `(Codes, ErrorSeverity, Exception, params object[])`, the statement would be taken for a message parameter, and because error 127105's text has no placeholder the statement would simply vanish from the error with no diagnostic at all. A silent loss is worse than the trap being fixed.

**The seven deletions have that same silent character, on a narrower set of callers,** and the migration note has to say so rather than just "remove references": a third-party call to one of the seven also re-binds to the `params` constructor instead of failing to compile, and the statement becomes a message parameter - dropped where the message has no placeholder, rendered into the message where it has one. The fix for such a caller is the four-argument form.

An alternative was weighed and is **not** recommended: marking the seven `[Obsolete(error: true)]` instead of deleting them would make every caller's mistake loud, including the seven in this repository - but those seven would then have to be rewritten to force the right overload by boxing the argument (`(object)parameter.Type.GetType().Name`), which is an unnatural way to write the call and leaves the next person who writes it plainly in the same trap. Deleting is what makes the mis-binding unrepresentable.

## The ambiguity that survives, and a second observation

Two things to record as `NOTE:` comments at their sites rather than as work:

- **The kept constructor is still ambiguous** with `(Codes, ErrorSeverity, Exception, params object[])`: a future caller writing `new ConnectionException(someCode, severity, inner, "someParameterValue")` and meaning a message parameter gets the statement constructor and the placeholder-still-in-it message all over again. It cannot be removed without the silent breakage described above, and it is far narrower than what is being fixed - it needs a severity, an inner exception, and a message with exactly one parameter, a combination no code in the class's list is raised with today. A `NOTE:` at that constructor saying this is the right record.
- **`GetObjectData` writes a `Statement` value that nothing reads back.** `ConnectionException` has no `(SerializationInfo, StreamingContext)` constructor, unlike its sibling exception classes (`BaseException`, `BOPException`, `DataphorException`), so the value it writes cannot be read by anything; the live path across the protocol is `DataphorFaultUtility`, which carries the statement properly. .NET 10 has no `BinaryFormatter`, so the write is unreachable rather than wrong. A `NOTE:` at the member, not a constructor added for nothing to call.

## The test this owes

The project's rule is that a bug fix owes its reproduction at the lowest layer that shows the behaviour. That layer here is the exception class over plain arguments - no engine, no connection, no database - which is the shape `tests/DAE.Server.Tests/DataphorFaultChainTest.cs` already uses for the sibling concern. `tests/DAE.Server.Tests` already references `src/engine/DAE/DAE.csproj`, so no project file changes.

One new fixture, `ConnectionExceptionMessageTest`, pinning the two behaviours and nothing else:

- **A call written the way the seven call sites write it renders its argument into the message.** Both codes they use (`UnknownSQLDataType` and `NonDeferredDataType`) and the two-parameter `StringParameterOverflow` - the last because it is the arm that used to throw `FormatException`, and because the fixture is the only coverage any two-parameter message in this class will have. Assert on the rendered `Message`, and assert that `Statement` is null, which is what actually says the right overload bound.
- **An error raised with no statement carries no SQL-command line in its details.** One of `ConnectionBusy`, `ConnectionClosed`, `NoTransactionInProgress` is enough - they share the single code path.
- **An error raised with a statement still reports it.** The kept four-argument constructor, asserting the detail line names the statement. This is the arm that a careless re-removal of the kept constructor would break silently, which is why it is worth an assertion rather than being left to the type checker.

Write the fixture's remarks so they say *why* the call shapes are written the way they are - a reader who tidies the test into `(object)`-boxed arguments destroys what it tests.

## Tasks

- Delete the seven unused statement-taking constructors from `src/engine/DAE/Connection/ConnectionException.cs`, keeping `(Codes errorCode, ErrorSeverity severity, Exception innerException, string statement)` and the seven-argument fault constructor. The ones to remove are `(Codes, string)`, `(Codes, string, params object[])`, `(Codes, Exception, string)`, `(Codes, Exception, string, params object[])`, `(Codes, ErrorSeverity, string)`, `(Codes, ErrorSeverity, string, params object[])` and `(Codes, ErrorSeverity, Exception, string, params object[])`. Change no call site.
- Fix the detail guard in `GetDetails()` to `!String.IsNullOrEmpty(_statement)`.
- Add the two `NOTE:` comments described above - one at the kept statement constructor, one at `GetObjectData`.
- Preserve the file's tabs, CRLF line endings and byte-order-mark state. It has no byte-order mark today.
- Add `tests/DAE.Server.Tests/ConnectionExceptionMessageTest.cs` with the three cases above.
- Add the migration-note entry to `docs/migration-notes/extensions-engine.md` in the same commit - 2,066 of the page's 4,000 words are used, so no split is needed. `Look for` wants the literal strings a custom C# extension would contain: `ConnectionException`, `InternalWrapException`, `Statement`. The `What to do` cell must say that a call to one of the seven re-binds silently rather than failing to compile, and that the fix is the four-argument `(Codes, ErrorSeverity, Exception, string)` form. Then run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- Check whether the new entry needs the *What will have changed under you* chapter of `docs/migrating-to-4.0.md` extended: it does only if the entry takes the `nothing literal` form, which it should not, since there are literal strings to name.
- Build: `dotnet build Dataphor.slnx`. A deleted public constructor shows up as a build error at any call site that was using one, which is the check that nothing in the tree depended on the seven.
- Targeted tests only, per the project's stage rule: `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ConnectionExceptionMessageTest|FullyQualifiedName~DataphorFaultChainTest"` - the new fixture, and the fault-chain fixture because it is the other test over this exception's protocol surface. Name the filter used in the handoff. No part commands and no whole test project; review widens it.
