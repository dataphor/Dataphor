description: A search for text containing Chinese, Greek or Cyrillic characters finds nothing in a SQL Server database, even though the text is stored there correctly. Dataphor writes the search text into the query in a form SQL Server reads as single-byte, so those characters become question marks before the comparison happens.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/Language.TSQL/Emitter.cs, src/engine/DAE/Language/Emitter.cs, src/engine/Server/Connection/MSSQLCommand.cs, tests/goldens/devices/MSSQL, tests/DAE.Server.Tests/MSSQLVersionMatrixTest.cs, docs/modernization-plan/known-defects.md, docs/migration-notes/devices-and-connections.md
repro: verified
difficulty: medium
----
## What is wrong

A D4 restriction whose comparison value is a literal rather than a parameter is written into the SQL statement as the literal text, between apostrophes and with nothing in front of them: `where ("T1"."Name" = 'O''Brien')` is what the SQL Server device sends, and `tests/goldens/devices/MSSQL/Query.Restrict.StringLiteralWithQuote.sql` is the record of it. T-SQL reads a literal written that way as `varchar`: the server converts it to the database collation's code page while it parses the statement, and every character that code page has no room for becomes a question mark before any comparison happens. The Unicode form, which does not convert, is the same literal with an `N` in front of it.

That did not show while the device's own text columns were single-byte, because both halves were converted the same way and still matched each other. `bug-mssql-device-text-columns-lose-characters` has now made the columns a table the device creates Unicode, so the two halves disagree: the column holds the characters and the literal no longer does.

Measured 2026-12-09 against SQL Server 2016 SP1 Express LocalDB (13.0.4001.0), database collation `SQL_Latin1_General_CP1_CI_AS`, on one table the device created, holding one row whose two text columns were both written the probe `中文 αβγ Привет é` through a parameter:

| D4 expression | Rows | Why |
|---|---:|---|
| `Count(T where Name = "<the probe>")` | **0** | `Name` is `nvarchar`, so it holds the probe; the literal was converted, so it does not match |
| `Count(T where Legacy = "<the probe>")` | 1 | `Legacy` is `varchar` by a `Storage.DomainName` tag, so column and literal were converted alike |

And directly on the server, against an `nvarchar` column holding the probe: the bare literal matches 0 rows, the same literal with an `N` in front matches 1, and the bare literal compares equal to the probe cast to `varchar` - which is the mechanism, stated three ways.

So the whole of what a user would call "store a name and then find it" is still broken for non-ASCII text on this device, and now it is broken in the direction where the data is right and the query is wrong. It is the third arm of K47 in [docs/modernization-plan/known-defects.md](../../docs/modernization-plan/known-defects.md): the first was the parameter (`device-mssql-string-parameters`), the second the column (`bug-mssql-device-text-columns-lose-characters`), and this is the literal.

## Where it is

One site. `BasicTextEmitter.EmitValueExpression` in [src/engine/DAE/Language/Emitter.cs](../../src/engine/DAE/Language/Emitter.cs) writes `'" + value.Replace("'", "''") + "'"` for a string token, and nothing between it and the wire changes that: `SQLTextEmitter` in `src/engine/DAE/Language.SQL/Emitter.cs` overrides the method only for decimals, and `TSQLTextEmitter` in [libraries/MSSQLDevice/Source/Language.TSQL/Emitter.cs](../../libraries/MSSQLDevice/Source/Language.TSQL/Emitter.cs) does not override it at all. The `N` prefix is T-SQL's and nobody else's - PostgreSQL literals are already Unicode and must not get one - so the override belongs in `TSQLTextEmitter`, beside the `IsNull` override already there, and neither the base emitter nor the shared SQL emitter should change.

Worth reading first, because it is the same question one layer down and its answer is already recorded: the accepted-tradeoff `NOTE:` at `MSSQLCommand.GetParamTypeDescriptor` in [src/engine/Server/Connection/MSSQLCommand.cs](../../src/engine/Server/Connection/MSSQLCommand.cs), which settled the parameter half on measurements.

## What it costs, which is the part to settle

`nvarchar` is the higher-precedence type, so the same thing that happened to parameters happens to literals: a comparison between an `N` literal and an indexed `varchar` column in a *SQL* collation cannot seek that index and scans it instead. The parameter half measured this as 3 logical reads against 625 on a 200,000-row table, and kept Unicode anyway - a character lost on the way in cannot be recovered, where a slow query can be seen and fixed. The same argument looks likely to hold here and should be re-measured rather than assumed, because a literal and a parameter do not get the same plan treatment: a literal is a constant the optimizer can see, so whether it converts the column or folds the constant is a question for the measurement, not for this ticket.

Two narrower questions come with it:

- **Which literals.** Only a string literal needs the prefix. A date, a number or a GUID written as a quoted literal (`Convert(varchar(36), Lower(...))` is in the device's own operator map) is ASCII by construction, and prefixing those would be churn. The token type at the emitter already separates them.
- **Where else a literal reaches the server.** `SQLDevice` and `MSSQLDevice` build value expressions by hand in several places - `SQLOperators.cs` compares a version number against a string of asterisks, `MSSQLOperators.cs` passes an empty string - and each of those goes through the same method, so the fix reaches them whether or not they need it. Check that none of them is a comparison against a column whose plan matters.

## How it should be proved

The device translation goldens are the first net and they will move: every MSSQL golden holding a string literal changes, which is at least `Query.Restrict.StringLiteralWithQuote.sql`, and no PGSQL golden may move. A reviewer should read that diff as the statement of what the change does.

The live case is the one that matters, and the fixture for it already exists: `MSSQLVersionMatrixTest` creates a table through a command-mode device and writes the probe into a Unicode column and a single-byte one. The reproduction is the first row of the table above - a D4 restriction on the probe over the Unicode column, which finds no row today and must find one - and the second row says what not to break, a restriction on the single-byte column still matching what that column holds.

## What this is not

`debt-sql-translation-coverage` in `plan/` names the same two emitter files and is about *testing* the base emitter as a unit; it is not this defect and does not claim this site. `bug-an-apostrophe-in-a-user-name-breaks-the-rebuild-script` in `backlog/` is about literals in a generated D4 script, not in device SQL.
