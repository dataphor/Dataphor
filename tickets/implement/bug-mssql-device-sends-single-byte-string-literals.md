description: A search for text containing Chinese, Greek or Cyrillic characters finds nothing in a SQL Server database, even though the text is stored there correctly. Dataphor writes the search text into the query in a form SQL Server reads as single-byte, so those characters become question marks before the comparison happens.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/Language.TSQL/Emitter.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/DAE.Server.Tests/MSSQLVersionMatrixTest.cs, tests/goldens/devices/MSSQL, tests/goldens/devices/PGSQL, docs/migration-notes/devices-and-connections/column-types-a-device-declares.md, docs/modernization-plan/known-defects.md
repro: verified
difficulty: medium
----
## What is wrong

A D4 restriction whose comparison value is a literal rather than a parameter is written into the SQL statement as the literal text, between apostrophes and with nothing in front of them: `where ("T1"."Name" = 'O''Brien')` is what the SQL Server device sends, and [tests/goldens/devices/MSSQL/Query.Restrict.StringLiteralWithQuote.sql](../../tests/goldens/devices/MSSQL/Query.Restrict.StringLiteralWithQuote.sql) is the record of it. T-SQL reads a literal written that way as `varchar`: the server converts it to the database collation's code page while it parses the statement, and every character that code page has no room for becomes a question mark before any comparison happens. The Unicode form, which does not convert, is the same literal with an `N` in front of it.

That did not show while the device's own text columns were single-byte, because both halves were converted the same way and still matched each other. `bug-mssql-device-text-columns-lose-characters` has now made the columns a table the device creates Unicode, so the two halves disagree: the column holds the characters and the literal no longer does. It is the third arm of K47 in [docs/modernization-plan/known-defects.md](../../docs/modernization-plan/known-defects.md) - the first was the parameter (`device-mssql-string-parameters`), the second the column, and this is the literal.

Measured 2026-12-09 against SQL Server 2016 SP1 Express LocalDB (13.0.4001.0), database collation `SQL_Latin1_General_CP1_CI_AS`, one table with an `nvarchar(40)` column and a `varchar(40)` column, both holding the probe `中文 αβγ Привет é` written through a parameter. Rows found by a restriction on the probe:

| Comparison | Rows | Why |
|---|---:|---|
| `nvarchar` column = bare literal | **0** | the column holds the probe; the literal was converted, so it does not match |
| `nvarchar` column = `N` literal | 1 | neither half converted |
| `varchar` column = bare literal | 1 | column and literal converted alike |
| `varchar` column = `N` literal | **0** | the literal holds the probe; the column never did |

Confirmed three ways: with the literal text built into a statement and executed through `sp_executesql`, with a `varchar` variable standing in for the parse-time conversion, and with the literal wrapped in `cast(... as nvarchar(40))` the way `SQLScalarType.ToLiteral` writes one - 0 rows bare, 1 row with `N`, in all three.

## The fix

One site: `TSQLTextEmitter` in [libraries/MSSQLDevice/Source/Language.TSQL/Emitter.cs](../../libraries/MSSQLDevice/Source/Language.TSQL/Emitter.cs) gains an `EmitValueExpression` override. Nothing between the base emitter and the wire touches a string literal today - `BasicTextEmitter.EmitValueExpression` in `src/engine/DAE/Language/Emitter.cs` writes `'" + value.Replace("'", "''") + "'"`, `SQLTextEmitter` in `src/engine/DAE/Language.SQL/Emitter.cs` overrides the method only for nulls and decimals, and `TSQLTextEmitter` does not override it at all. The `N` prefix is T-SQL's and nobody else's: PostgreSQL literals are already Unicode and must not get one, so neither the base emitter nor the shared SQL emitter changes, and the override goes beside the `IsNull` override already in the T-SQL emitter.

**Prefix a string literal only where it needs one: when it holds a character above U+007F.** Everything else, nulls and every other token type included, goes to `base.EmitValueExpression`, which keeps `SQLTextEmitter`'s null and decimal handling. The shape:

```csharp
protected override void EmitValueExpression(ValueExpression expression)
{
    if ((expression.Token == TokenType.String) && (expression.Value != null) && NeedsAUnicodeLiteral((string)expression.Value))
        Append("N'" + ((string)expression.Value).Replace("'", "''") + "'");
    else
        base.EmitValueExpression(expression);
}
```

with a private static helper returning true where any `char` of the value is above `0x7F`.

### Why that condition, and not every string literal

An ASCII literal behaves **identically** prefixed or not - measured, against both column types, in both directions - so prefixing one buys no correctness at all. What it costs is the index seek. `nvarchar` is the higher-precedence type, so a comparison between an `N` literal and an indexed `varchar` column in a *SQL* collation converts the column rather than the literal and scans the index instead of seeking it. Measured the same day on a 200,000-row table with one row matching, an index on a `varchar(50)` column, collation `SQL_Latin1_General_CP1_CI_AS`:

| Statement | Plan | Logical reads |
|---|---|---:|
| `where VC = 'name0100000'` | Index Seek | 3 |
| `where VC = N'name0100000'` | Index Scan with `CONVERT_IMPLICIT(nvarchar(50), VC)` | **625** |
| `where NVC = N'name0100000'` (the column type the device now declares) | Index Seek | 3 |
| the same `N` literal against a *Windows*-collation `varchar(50)` column | Index Seek through `GetRangeThroughConvert` | 3 |

208 times the reads, and the optimizer does not fold the constant - it auto-parameterizes the literal to `@1` and leaves the column conversion - so a literal gets the same plan treatment a parameter got. That is the measurement the fix ticket asked for rather than assumed, and it came out the same as the parameter half's.

So prefixing unconditionally would make **every** string restriction on a `varchar` schema scan, ASCII ones included, which are the ordinary case and which change no answer. Prefixing only where the value needs it fixes exactly the broken comparison and leaves every ASCII one as fast as it is. ASCII is a safe condition on any SQL Server collation: every code page SQL Server collates with agrees with ASCII below 0x80.

Two alternatives, both rejected:

- **Prefix every string literal.** This is what the parameter half did (`MSSQLCommand.GetParamTypeDescriptor`, whose accepted-tradeoff `NOTE:` records the same 3-against-625 measurement), and the precedent is worth reading before changing this. It does not apply here, though: a parameter carries no value at the time its type is described, so "only where it is needed" was not available there - the rejected alternative in that `NOTE:` is a *different* one, sending Unicode only where the receiving column is `nvarchar`, which needs the column's type plumbed down to the parameter. The condition here needs nothing but the value already in hand.
- **Decide from the database's code page** rather than from ASCII, so that a Latin-1 deployment keeps its seek on an accented search. That needs the database collation at the emitter, which the emitter has no route to and should not acquire for this. The residue is small and is stated in the migration note: on a single-byte schema, a restriction on a value holding a non-ASCII character that the code page *does* hold - `José` on a CP1252 database - still finds its row (measured) but scans the index to do it.

### What the fix also changes, which the migration note has to carry

The fourth row of the first table is a behaviour change beyond the defect: a `varchar` column - the per-column opt-out a deployment asks for with `Storage.DomainName`, which the migration notes recommend for the storage cost - **stops** matching a literal holding characters it could never store. It matched before only because both halves were mangled alike. After the fix the literal holds the probe and the column does not, so the restriction finds nothing, and that is the honest answer: the column does not contain that text. Nothing a deployment can actually store in such a column is affected - ASCII and code-page-representable values both still match, measured - and such a restriction was returning a row for text that is not in the database.

**The fix ticket was wrong about this, so do not write the test it suggested.** It called the `varchar`-column match "what not to break"; it is not, and asserting it would pin the accidental behaviour. The declared type of that column is already guarded by `AStorageDomainNameTagStillAsksForASingleByteColumn`, which is the part of the opt-out that must not rot.

### Where else a string literal reaches a SQL Server

Both of the other two places were checked and neither belongs in this ticket:

- **Hand-built value expressions in the operator maps** go through this same method, so the fix reaches them whether or not they need it: `SQLOperators.SQLVersionNumberIsUndefinedOperator` compares a column against forty asterisks, `SQLOperators`' boolean-to-string map produces `'True'`/`'False'`, and `MSSQLOperators` passes an empty string twice. Every one of them is ASCII by construction, so under the condition above every one of them emits exactly the text it emits today. That is the second reason to prefer the condition: unconditional prefixing would have turned the version-number comparison - which *is* a comparison against a column - into a scan.
- **`SQLScalarType.ToLiteral`** (`libraries/SQLDevice/Source/SQLTypes.cs`) writes `cast('<text>' as nvarchar(n))`, which loses the characters the same way - measured above. It is reached only with the device attribute `UseParametersForCursors` off, and `MSSQLDevice`'s constructor sets it on, so the path is dormant. `bug-sql-device-binary-literals-are-base64-text` in `backlog/` already owns that whole class and says in so many words that the guard it needs covers every type the device maps rather than binary alone; the string arm has been appended to it. **Do not fix `ToLiteral` here.**
- **Table and database names written into the device's own catalog queries** as bare literals (`and so.name = '<name>'`, five sites in `MSSQLDevice.cs`) have the same cause and a different site and fix; filed as `bug-mssql-device-catalog-queries-send-single-byte-name-literals` in `backlog/`.

## How it is proved

**The goldens are the statement of what the change does, and they pin both arms of the condition.** The translation corpus is shared between the two devices (`QueryCases` in `tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs`), so one new case writes one golden per device: the SQL Server one must carry `N'…'` and the PostgreSQL one must carry `'…'`. And the existing `Query.Restrict.StringLiteralWithQuote` golden, whose literal is ASCII, **must not move** - that is what pins the ASCII arm, and it is the one thing to look at first in the diff. It is the only golden in either folder holding a string literal today (grepped), so no other golden should move either. The corpus writes its files UTF-8 with no byte-order mark and reads them back the same way, so a non-ASCII golden is fine; set `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` to write them and read the diff before committing it.

**The live case is the one that matters, and its fixture already exists.** `MSSQLVersionMatrixTest` creates a table through a command-mode device and writes the probe into a Unicode column (`Name`) and a single-byte one (`Legacy`); it skips itself with a reason where `DATAPHOR_TEST_MSSQL` is unset. The reproduction is one case: a D4 restriction on the probe over `Name` finds its row, where today it finds none. Use `Count(...)` rather than reading the value, so that the failure is "no row" rather than an exception, and state the probe through the fixture's existing `TextProbe` constant so the three Unicode fixtures go on agreeing.

## TODO

- Add the `EmitValueExpression` override and its ASCII test helper to `TSQLTextEmitter` in `libraries/MSSQLDevice/Source/Language.TSQL/Emitter.cs`, with a comment at the site giving the reason the condition is the value and not the column: the measured 3-against-625 reads, and that an ASCII literal is correctness-equivalent either way. The file is tabs, CRLF, no byte-order mark.
- Add one query case to `QueryCases` in `tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs` - a restriction on the probe, beside the existing `Query.Restrict.StringLiteralWithQuote` case, named for what it holds. That file is tabs, CRLF, no byte-order mark; the probe's characters go in as themselves.
- Write the two new goldens with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1`, then read the whole `tests/goldens/devices/` diff: the new SQL Server golden carries `N'…'`, the new PostgreSQL golden carries `'…'`, and nothing else in either folder moves.
- Add one live case to `tests/DAE.Server.Tests/MSSQLVersionMatrixTest.cs`: `Count(<the created table> where Name = "<TextProbe>")` is 1. Remark it as the reproduction and say what it was before (0). Do **not** add a case asserting the `Legacy` column matches the probe - it legitimately stops matching, as above. That file has a byte-order mark; keep it.
- Update the `What to do` cell of the Unicode-column entry on `docs/migration-notes/devices-and-connections/column-types-a-device-declares.md`: its second paragraph currently says this defect is open as this ticket's slug. Replace it with what landed - a pushed string literal carries `N` when it holds a character outside ASCII; an ASCII literal is unchanged, so an indexed `varchar` column still seeks for an ASCII comparison; a non-ASCII comparison against an indexed single-byte column scans it (3 against 625 reads measured, with the two remedies the parameter entry already names); and a `Storage.DomainName` single-byte column no longer matches a literal holding characters it could not store. That page has about 2,500 words of headroom under its 4,000-word cap. The parameter entry on `devices-and-connections.md` may take a one-clause cross-reference, but no more: that page is at 3,841 words of 4,000.
- Update K47 in `docs/modernization-plan/known-defects.md`: the third arm is fixed, with the measured numbers and the `varchar` consequence; adjust the row's state column, which reads `fixed, both arms`.
- Run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- Build (`dotnet build Dataphor.slnx`) and run the targeted tests: `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests"`, and with `DATAPHOR_TEST_MSSQL` set, `--filter "FullyQualifiedName~MSSQLVersionMatrixTest"`. Name the filters in the handoff.
