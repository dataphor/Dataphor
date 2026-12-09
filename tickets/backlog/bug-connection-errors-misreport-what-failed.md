description: Error messages about a database connection come out wrong in two ways: the detail the message exists to name - which data type, which parameter - appears as a raw placeholder, and every such error claims that a SQL command was running even when none was.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Connection/ConnectionException.cs, src/engine/Server/Connection/MSSQLCommand.cs, src/engine/Server/Connection/DotNetCursor.cs, src/engine/Store.SQLite/SQLiteCommand.cs, libraries/Connection/Source/OLEDBConnection.cs, libraries/ODBCConnection/Source/ODBCConnection.cs, libraries/PGSQLConnection/Source/PostgreSQLCommand.cs
repro: verified
severity: cosmetic
likelihood: normal-use
tradeoffs: It is all error text - nothing is stored wrongly and no decision is taken on it - and the clean fix removes public constructors that a third-party connection class could be calling, so it buys a migration-note entry and a public-surface change for a diagnostic improvement a maintainer may not think worth it.
----
## What is wrong

Every error raised by Dataphor's database connection layer is a `ConnectionException` (`src/engine/DAE/Connection/ConnectionException.cs`), and two things about that class make its errors misreport what happened. Both were confirmed on 2026-12-08 by constructing the exceptions directly on .NET 10 and printing what they say.

**One - the message loses the only detail it carries.** The class offers both a constructor taking the message's parameters and a constructor taking the SQL statement that failed, and the second of those takes a single string. So a call that passes one string - which is what every call site naming a type does - binds to the statement constructor: the string is filed away as the statement, no message parameter is supplied, and the message comes out with its placeholder still in it. An operator sees

```
Unknown SQL data type class "{0}".
```

where the whole point of the message is to say *which* type the device could not describe to its back end. Seven call sites are affected today, in six files - the SQL Server, ODBC, OLE DB, PostgreSQL and SQLite commands, each reporting a parameter type it has no arm for, and the shared .NET cursor reporting a column type it cannot read deferred. Writing the same call with the argument boxed produces the correct message, which is how the diagnosis was confirmed.

A third shape of the same trap is worse and is not reached by anything today: a call passing a string **and** message parameters binds to a constructor that takes both, and the message is then formatted with the wrong argument list, so the constructor itself throws `FormatException`. Raising an error would raise a different error, losing the original. One unused message in the class's own code list - the one about a string value exceeding a parameter's length, which takes two parameters - is exactly the shape that would do this if anything ever used it.

**Two - every one of these errors claims a SQL command was running.** The class adds the statement to an error's detail text when it has one, but the guard asks whether the statement is the empty string, and an exception built without one has a null statement rather than an empty one - so the guard passes and the detail line is produced with nothing in it. *Connection is busy*, *Connection is closed*, *There is no transaction in progress for this connection* - none of which happens while executing anything - all arrive with

```
Exceptions occurred while executing SQL command: ""
```

attached. Combined with the first defect it gets worse: an unsupported-type error reports the **type name** as the SQL command that was executing, so the detail line reads as though a statement called `SQLByteArrayType` had failed.

## Why it is filed as one ticket

Both defects are in that one file, a few lines apart, and both are about the same field - the statement a connection error optionally carries. Nothing else in the tree has this shape: of the exception classes generated from the same template, `ConnectionException` is the only one with statement-taking constructors at all.

## What a fix has to settle

The statement itself is not vestigial - it is read for an error's detail text and written into the serialized form that crosses the client protocol - so the family of constructors cannot simply go. What is wrong is that nine of the ten of them are ambiguous with the message-parameter constructors and only one is used anywhere (the one taking a severity, an inner exception and the statement, which the shared connection wrapper and the two store and PostgreSQL wrappers call). Removing the unused nine would make the mis-binding unrepresentable and repair all seven call sites without touching them, which is the shape this is filed for.

That is a change to a public type's public constructors, though, and a custom C# connection class written against 3.1 could be calling one - so it owes an entry on the engine-extensions migration-notes page in the same commit, and the error **codes** and message texts must not change with it. The alternative, correcting each call site to force the right overload, leaves the trap in place for the next caller and is not recommended.

The null-versus-empty guard is independent of all that and is a one-line repair.

## How it was found

While fixing the two parameter-description defects in the ODBC connection class (`bug-odbc-money-parameter-precision`): the missing byte-array arm raises exactly this message, and the reproduction showed it naming no type. That ticket records the finding and explicitly leaves it alone, and tells the implement stage not to write assertions against the broken text.
