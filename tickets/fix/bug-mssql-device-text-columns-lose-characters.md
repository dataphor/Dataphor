description: When Dataphor creates a table in a SQL Server database, it makes the text columns single-byte, so text stored in them still loses any character the server's character set cannot hold - Chinese or Greek characters come back as question marks - even though Dataphor now sends the text correctly.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLTypes.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs, src/engine/Server/Connection/MSSQLCommand.cs, tests/goldens/devices/MSSQL/, tests/DAE.Server.Tests/MSSQLVersionMatrixTest.cs, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs
repro: static
severity: corruption
likelihood: normal-use
tradeoffs: Making the device create Unicode text columns doubles the storage every existing ASCII deployment uses for text, changes the shape of every table D4 creates from now on, and churns the SQL Server device's translation goldens - so a maintainer may reasonably decide that a deployment wanting Unicode text should declare those columns itself in SQL Server and let the device reconcile to them, and close this with documentation instead.

## What is wrong

`device-mssql-string-parameters` fixed how a text value is **sent** to SQL Server: every string parameter is now described as `nvarchar` and every `SQLText` parameter as `ntext`, so the value arrives at the server with all of its characters. It left untouched how the SQL Server device **declares a column** when D4 creates the table. For a D4 `String` column the device emits `varchar(n)`, and for an `SQLText` column it emits `text`, both single-byte. SQL Server converts the Unicode parameter to the column's collation code page on the way in, so a character that code page has no room for is still stored as a question mark, with no error raised.

So a deployment that lets Dataphor create its tables - which is the ordinary case, a D4 `create table ... in <device>` - still loses non-ASCII text, exactly as before the fix, while the deployment that maps D4 onto a hand-written `nvarchar` schema is now safe. The migration note says this, but a reader naturally expects the headline ("text written to SQL Server now arrives as Unicode") to cover the tables Dataphor made itself.

There is a second cost on the same tables. An `nvarchar` parameter is the higher-precedence type, so comparing it against an indexed `varchar` column in a SQL collation can no longer seek that index; that regression was measured and accepted as the price of correct text (the accepted-tradeoff `NOTE:` on `MSSQLCommand.GetParamTypeDescriptor` records it, 625 logical reads against 3 on a 200,000-row table). For a table the device created, the deployment pays that price and gets none of the correctness it was paid for, and the remedy the migration note offers - declare the column `nvarchar` - cannot be said in D4 at all. The only way to reach it today is to alter the column in SQL Server by hand and rely on the device reconciling to it; the next table D4 creates is `varchar` again.

## The two arms

**The column types the device emits.** The native type for a D4 `String` is `varchar(n)` in `SQLString.InternalNativeDomainName` (`libraries/SQLDevice/Source/SQLTypes.cs`), which the SQL Server device inherits unchanged; `SQLText` is `text`, from `MSSQLText.InternalNativeDomainName` in `libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs`. Visible in the device's own translation goldens: `tests/goldens/devices/MSSQL/Table.Employee.sql` creates `"Name" varchar(40)`. The base `SQLString` is shared with every other SQL device, and `nvarchar` is not a PostgreSQL type, so anything done here belongs to the SQL Server device rather than to the shared class.

**The length reconciliation records for an existing Unicode column.** When the device imports a schema it stores the column's length from `sys.columns.max_length` (`MSSQLDevice.FindScalarType`, by way of the catalog query in the same file), and that is a **byte** count: measured against SQL Server 2016 LocalDB on 2026-11-25, `nvarchar(200)` reports 400, `nchar(10)` reports 20, and `nvarchar(max)` reports -1. So the `Storage.Length` tag on the D4 column is twice the column's real width, and every parameter sent against that column is described twice as wide as it needs to be. Harmless until now; with `nvarchar` parameters it also means that any `nvarchar` column wider than 2,000 characters is described as `nvarchar(max)`, because the doubled number passes the 4,000-character limit a descriptor can name. Nothing is lost - a value still arrives intact, and an index key cannot be that wide anyway - but the parameter becomes a large-object parameter where a plain one would do, and this is the one place the promise "nothing at all changes for a schema whose text columns are `nvarchar`" is not quite kept. The two arms share a visit because both are the device's idea of what a SQL Server text column is.

## What a fix has to decide

Whether the SQL Server device should declare D4 text columns as `nvarchar(n)` and `ntext`, so that the column it creates and the parameter it sends agree by construction and no text can be lost on a schema Dataphor owns. That is the shape that retires the whole class rather than this instance of it, and it is a change a deployment can notice: text storage for ASCII data doubles, every table created from then on has a different native type (older tables are untouched and still reconcile, since the device already accepts `varchar`, `char`, `nvarchar` and `nchar` as D4 `String`), and the SQL Server device's translation goldens change. The alternatives are to give an application a way to ask for a Unicode column - a `Storage.*` tag or a device-specific scalar type mapping, which is more surface for the same result - or to decide that Dataphor-created tables are single-byte by design and say so plainly in the user's guide beside the sentence that now promises Unicode text.

Whichever is chosen, the byte-count arm wants the character width recorded instead, so that a reconciled `nvarchar(200)` column is described as `nvarchar(200)`.

## What would confirm it

Nothing in the test suite writes a row to a SQL Server table **through the device** and reads it back, so this was read out of the code and the goldens rather than observed: `repro: static`. What would settle it is one D4 script against a live SQL Server device - create a table with a string column, insert a value holding Chinese or Cyrillic characters, select it back - which is the harness `test-device-live` is building. The byte-count arm is already measured (`sys.columns.max_length` above) and needs no further proof.

## A third arm, from the same place: a D4 String column compares case-insensitively on SQL Server

Verified 2026-11-25 on `modernization`, against SQL Server 2016 LocalDB with its default (case-insensitive) collation. `test-device-live` ran the device-coverage corpus of `TestFramework.Coverage.Devices` against a real SQL Server device for the first time (1180 cases), and two of the failures are this one defect:

```
Device Case 761 failed: System.String compared insensitively.
Device Case 762 failed: System.String compared insensitively.
```

Those two cases put `"TEST CASE"` in a `System.String` column of a table on the device, read it back and assert it does **not** equal `"test case"`, and the reverse. The device answers that it does. D4's `System.String` is case-sensitive - that is what these assertions record - while the `varchar(n)` the device emits carries the database's collation, which on a default SQL Server install is case-insensitive, so a restriction, a key check or a join on a `String` column that the device pushes down gives a different answer from the same expression evaluated in the engine. The corpus has the parallel cases for `SQLDevice.SQLIText` (which is *meant* to compare insensitively) and for `SQLDevice.SQLText` beside them, so the distinction the device has to keep is already written down.

This is the same site as the two arms above - what the SQL Server device thinks a D4 text column is, `SQLString.InternalNativeDomainName` and the SQL Server device's own type mapping - and the same kind of answer: the column the device creates has to carry the semantics the D4 type promises, which for `String` means a case-sensitive (binary or `_CS_AS`) collation on the column as well as a Unicode one. Hence an arm here rather than a ticket of its own. It is a change a deployment can notice in the same way, and more sharply: adding `COLLATE` to a column changes which indexes a query can use and makes the device's emitted DDL differ from every existing table, so the alternative - declaring that a Dataphor-created `String` column inherits the database's collation, and saying so where the user's guide describes the device - has to be weighed against it.

Worth noting for whoever triages: the device already has an `IsCaseSensitive` property, but `MSSQLDevice.RegisterSystemObjectMaps` hard-codes `"false"` into the `SystemCatalog.d4` it runs (the `USEISTRING` branch beside it is compiled out), and the one definition of a `CoverageDevice` kept in the test tree has `//"IsCaseSensitive" = "true"` commented out - so the question was already open in 2008 and nothing in the tree answers it.

Reproducing it needs the one statement that `test-pre-3-1-scripts-policy`'s third arm asks the owner to rule on; until then `LiveDeviceTest` does not reach these cases.

## A fourth arm: the byte-count arm is now verified, and it costs more than "nothing is lost"

Verified 2026-11-26 by `device-sqlserver-version-matrix`, on SQL Server 2016 LocalDB, 2019 (LocalDB and a Linux container) and 2022, all four giving the same answer. The new fixture `tests/DAE.Server.Tests/MSSQLVersionMatrixTest.cs` creates a table on the server directly and reconciles it; an `nvarchar(30)` column arrives as a D4 `String` with `Storage.Length` 60, as the byte-count arm above said it would.

What the measurement adds is a consequence that arm did not have. Reconciliation does not only record the length as a tag: `SQLDevice.GetDeviceTables` compiles a column constraint from it, `LengthValid`, asserting `Length(value) <= 60`. So D4 accepts a 45-character value for a column that holds 30, and the rejection arrives from SQL Server when the row is written rather than from Dataphor when the value is entered - which for a user editing a form means a server error instead of a field-level message, and for a batch insert means a failure partway through. So the arm is not only a wider parameter descriptor; it is a length constraint that does not say what the column can hold.

The fix is the one that arm already named - record the character width rather than the byte count - and the place that decides it is the same `MSSQLDevice.FindScalarType`. The reconciliation query is in `GetDeviceTablesExpression` in the same file, which selects `convert(integer, sc.max_length) as Length` on SQL Server 9 and above and `convert(integer, sc.length)` below it; both are byte counts, so a correction belongs where the number is interpreted or in both queries, not in one.

Whoever takes this: the fixture above pins the current behaviour, so the fix has to change its expectation for `NVarcharColumn` from 60 to 30, and that is the one change to it that is correct to make.

## A fifth arm, from the other side: the PostgreSQL device compares text case-*sensitively*

Verified 2026-11-26 by `device-pgsql-port`, against PostgreSQL 13.23, 14.25, 16.16 and 18.7, through `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`. Two cases of the device-coverage corpus fail with

```
Device Case <n> failed: System.UserID compared sensitively.
```

which is the exact mirror of the case-insensitivity arm above. `System.UserID` is a D4 type whose comparison is case-insensitive; the PostgreSQL device creates the column as `character varying` and the comparison is pushed into the server, which compares by the database collation - case-*sensitive* on a stock `en_US.utf8` database - so two spellings that D4 says are the same user come back different. On SQL Server the same corpus fails in the opposite direction, because that server's default collation is case-insensitive and a plain D4 `String` column therefore compares insensitively when it should not.

That is the evidence that the two arms are one question with one answer, and the answer is not a collation setting: **whichever collation a database has, a D4 comparison pushed into it is that database's comparison and not D4's.** Either the device stops pushing a comparison it cannot reproduce - for `UserID` and for any type whose D4 comparison is case-insensitive, and for plain `String`, whose comparison is case-*sensitive* and which SQL Server therefore also gets wrong - or the device wraps those comparisons in something that makes the server agree (`lower(...)` on both sides, or a column collation the device names when it creates the column), or the promise is weakened and said out loud in the user's guide. The third is cheapest and the first is correct; the second is the only one that keeps both the promise and the pushdown.

Note for whoever takes it: a fix in the device must not be a fix in one device. The two devices share `libraries/SQLDevice`, which is where `SQLString` and the comparison operator maps live, and a change there moves both devices' translation goldens (`tests/goldens/devices/MSSQL/` and `tests/goldens/devices/PGSQL/`) - which is the right place for the diff to show up.

## A sixth arm, from the PostgreSQL side: a text column with no declared length reconciles to one that can hold nothing

Found 2026-12-08 while reviewing `bug-pgsql-device-drops-its-own-column-types`, by reading the code rather than by running it - `static`, and no PostgreSQL server was reachable from that run.

PostgreSQL lets a text column be declared with no length at all - `character varying`, which is idiomatic there and holds a string of any length. `information_schema.columns.character_maximum_length` is null for such a column, and the PostgreSQL device's reconciliation query (`GetDeviceTablesExpression` in `PostgreSQLDevice.cs`) collapses every null length to zero:

```
case
    when character_maximum_length is not null then character_maximum_length
    when numeric_precision is not null then numeric_precision
    when datetime_precision is not null then datetime_precision
    else 0
end as Length
```

`FindScalarType` writes that number onto the D4 column as its `Storage.Length` tag, and `SQLDevice.GetDeviceTables` compiles this ticket's fourth arm's `LengthValid` constraint out of it - `Length(value) <= 0`. So an unbounded `character varying` column adopted from a PostgreSQL schema reconciles into a D4 column that accepts the empty string and rejects every other value, in the engine, before anything reaches the server. The same number also becomes `Frontend.Width`, which comes out as 3, so a form derived from that table variable shows a three-character field for it.

SQL Server's side of exactly this is already handled where PostgreSQL's is not: an `(n)varchar(max)` column reports -1, and `GetDeviceTables` carries `if (length >= 0)` around the constraint for that reason. The PostgreSQL query defeats that guard by substituting 0 for "the server declared no bound", which is a bound the constraint then takes literally.

Hence an arm rather than a ticket: it is the fourth arm's site and the fourth arm's invariant - **the Length a device's reconciliation query reports has to be the column's character capacity, or negative to mean unbounded.** A byte count on SQL Server and a zero-for-null on PostgreSQL are two ways of breaking it, and one piece of code reads both and cannot tell. So whoever corrects the byte count should correct the shape: either both devices' queries report -1 where the server declares no bound, or `GetDeviceTables` stops reading 0 as a bound. Note that 0 is also what that query reports for every type with no length of any kind - `bytea`, `text`, `date` - which is harmless only because none of their mapping arms writes a `Storage.Length` tag; a future arm that does would acquire this defect for free.

What would confirm it: one case in `LivePGSQLDeviceTest` - create `t (c character varying)` on the server, reconcile the device, then insert a one-character value through D4 and watch the engine refuse it.

## A seventh arm: a `Guid` column's order pushed into SQL Server is not D4's order either

Measured 2026-12-08 on `modernization` at 4dada84f, against SQL Server 2016 LocalDB, while working `bug-mssql-device-live-coverage-failures`. This is the fifth arm's question with a type that has nothing to do with collation, which is why it belongs here rather than in a ticket of its own: the decision - *may a device push down an order or a comparison whose SQL semantics differ from D4's* - is the same one, and so is the set of answers.

The device-coverage corpus's two `System.Guid` ordering cases (sequence 300 and 301) fail on **every** run against a SQL Server device - four runs of four, unlike the tie-bearing ordering cases beside them, which flap for an unrelated engine reason now owned by `bug-a-memory-table-order-index-uses-a-random-key`. The cause is that the two sort `uniqueidentifier` differently, and nothing about either is configurable. The corpus's four values, ordered ascending:

| | Order |
|---|---|
| D4, in the engine | `1d00f663-…`, `38166b83-…`, `68def521-…`, `d5fca099-…` |
| SQL Server, `order by` a `uniqueidentifier` column | `68def521-…`, `d5fca099-…`, `1d00f663-…`, `38166b83-…` |

D4 orders a `Guid` by its value as written; SQL Server compares a `uniqueidentifier` from its last six bytes first and its first four bytes last. So a D4 `order by` on a `Guid` column that the device pushes down comes back in an order no D4 program asked for, and a key lookup or a range restriction on such a column is answered by a different comparison from the one the engine would use.

The one thing this arm adds to the fifth arm's menu: for `Guid` the middle option is cheap and exact. SQL Server's `cast(g as binary(16))` compares as the plain byte string, which is D4's order, so the device could emit that where it pushes an order or a comparison on a `Guid` column - no column type change, no collation, no loss of the pushdown. There is no equivalent trick for the text arms, which is why that arm reads as a three-way choice and this one does not.

Two measurements from the same run that bear on the arms above, recorded so the next reader does not have to re-take them. The two case-insensitivity cases of the third arm still fail exactly as recorded (`Device Case 761/762 failed: System.String compared insensitively.`), on every run. But the corpus's `System.String` *ordering* pair (sequence 300 and 301 - the `.`, `A`, `T`, `Z` values that `bug-mssql-device-live-coverage-failures` reported as failing) passed in all four runs against this server, whose collation is the stock case-insensitive `SQL_Latin1_General_CP1_CI_AS`: that collation happens to sort those four values as the engine does. So the text arms are about *comparison*, which is wrong on every server with a case-insensitive collation, rather than about sort position, which depends on the collation a deployment chose.
