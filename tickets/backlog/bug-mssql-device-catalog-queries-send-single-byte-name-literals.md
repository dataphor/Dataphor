description: If a Dataphor table, view or database has a name containing characters outside the Latin alphabet, the SQL Server connector cannot find it on the server: the question it asks about the name is written in a form the server reads as single-byte, so those characters become question marks and the name never matches.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs
repro: static
severity: wrong-result
likelihood: unusual
tradeoffs: It needs a Dataphor object whose name is not spelled in ASCII, which no deployment in evidence has and which the product has never advertised, so a maintainer may reasonably hold that the honest answer is to refuse such a name rather than to make five hand-built queries Unicode - and refusing one is a compatibility decision of its own.
----
## What goes wrong

The SQL Server device asks the server about its own objects by building SQL text and putting the object's name into it between apostrophes, for example `and so.name = 'Employee'`. T-SQL reads a literal written that way as single-byte text: the server converts it to the database collation's code page while it parses the statement, and every character that code page has no room for becomes a question mark before the comparison happens. The column on the other side of the comparison, `sys.objects.name`, is Unicode (`sysname`, which is `nvarchar(128)`), so it holds whatever the name really is. The two no longer agree, and the query finds nothing.

Measured at the SQL layer on 2026-12-09, against SQL Server 2016 SP1 Express LocalDB with the database collation `SQL_Latin1_General_CP1_CI_AS`, over a table whose name holds two Chinese characters: `select count(*) from sys.objects where name = '<the name>'` answers **0**, and the same statement with T-SQL's Unicode prefix, `N'<the name>'`, answers 1.

What that costs depends on which query it is. The device reads the server's tables, their columns and their indexes this way, and it also asks whether its database exists before creating it. A query that finds no row reports no table, no column or no index - so a table the device itself created a moment earlier can be invisible to the reconciliation that reads it back, and nothing says why.

Dataphor identifiers can hold such characters: the D4 lexer accepts any Unicode letter in a name, and the device's name sanitizer (`SQLDevice.EnsureValidIdentifier`) passes them through untouched. What is not established is whether such a name survives the whole round trip in practice - that is what the reproduction below is for.

## Where it is

Five places in `libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs` build a name into SQL text as a bare literal: the database-existence check in the script the device runs when `ShouldEnsureDatabase` is on, and four `and so.name = '…'` / `and sso.name = '…'` fragments in the catalog queries that read tables, columns and indexes. They are hand-written SQL strings, not expressions the device's SQL emitter builds, so the fix that landed for pushed-down *value* literals (`bug-mssql-device-sends-single-byte-string-literals`, which put the Unicode prefix on a string literal in `TSQLTextEmitter`) does not reach them and was deliberately scoped not to.

The same root cause, one layer out from the one that ticket fixed, and the third site of three that ticket's investigation found; the second is the arm appended to `bug-sql-device-binary-literals-are-base64-text`.

## What a reader should settle first

Two questions, in this order, because the second only matters if the first says yes:

**Does a non-ASCII D4 object name work at all today, end to end?** Create a table with such a name in a SQL Server device and see what happens - whether the `create table` reaches the server with the name intact, whether reconciliation reads it back, and what the failure looks like if it does not. That turns this ticket from inferred-from-code into measured, and it may well find more than this one site. `MSSQLVersionMatrixTest` is the fixture that already creates a table through a command-mode device, so it is the cheapest place to ask.

**Then: Unicode literals, a parameter, or a refusal?** Prefixing the five literals is a small, local change and makes the queries ask what they mean. Passing the name as a parameter instead is cleaner but these are hand-built statement text with no parameter list to add to. Refusing a name the device cannot carry - at the point the table is created, with an error rather than silence - is the third answer and may be the right one if the round trip turns out to be broken in several places at once; it is a compatibility decision, since the product has never said such a name is disallowed. Note that the PostgreSQL device builds its catalog queries the same way and has no equivalent problem, PostgreSQL text literals already being Unicode.
