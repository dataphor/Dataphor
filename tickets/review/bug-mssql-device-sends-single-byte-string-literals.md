description: A search for text containing Chinese, Greek or Cyrillic characters found nothing in a SQL Server database even though the text was stored there; the search text is now written into the query in a form SQL Server reads as Unicode, so those characters survive the comparison.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/Language.TSQL/Emitter.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/DAE.Server.Tests/MSSQLVersionMatrixTest.cs, tests/goldens/devices/MSSQL/Query.Restrict.NonASCIIStringLiteral.sql, tests/goldens/devices/PGSQL/Query.Restrict.NonASCIIStringLiteral.sql, docs/migration-notes/devices-and-connections/column-types-a-device-declares.md, docs/migration-notes/devices-and-connections.md, docs/modernization-plan/known-defects.md, tools/docs-migration-notes/pages.tsv
repro: verified
difficulty: medium
----
## What landed

One behaviour change, at one site. `TSQLTextEmitter` in [libraries/MSSQLDevice/Source/Language.TSQL/Emitter.cs](../../libraries/MSSQLDevice/Source/Language.TSQL/Emitter.cs) gained an `EmitValueExpression` override that writes `N'…'` for a string literal **whose value holds a character above U+007F**, and hands everything else - nulls, decimals, every other token type, and every ASCII string - to `base.EmitValueExpression`, so `SQLTextEmitter`'s null and decimal handling is untouched. A private `NeedsAUnicodeLiteral` helper is the condition. Nothing in the base emitter or the shared SQL emitter changed, so PostgreSQL literals are unaffected.

Why the condition is the value and not the receiving column is a long comment at the site, and it is the part of the diff worth reading: an ASCII literal is correctness-equivalent prefixed or not, while prefixing one loses the index seek against a `varchar` column in a SQL collation (Index Scan and 625 logical reads against Index Seek and 3 - the ticket's measurement, the same one the accepted-tradeoff `NOTE:` on `MSSQLCommand.GetParamTypeDescriptor` records for the parameter half). The comment also states what the fix deliberately leaves: a non-ASCII comparison against an indexed single-byte column scans the index, and deciding from the database's collation instead would need the collation at the emitter.

The documents: the `What to do` cell of the Unicode-column entry on [docs/migration-notes/devices-and-connections/column-types-a-device-declares.md](../../docs/migration-notes/devices-and-connections/column-types-a-device-declares.md) no longer says the defect is open and states what landed, including the two consequences; the `nvarchar` parameter entry on [docs/migration-notes/devices-and-connections.md](../../docs/migration-notes/devices-and-connections.md) took one cross-reference clause (that page is now 3,870 words of its 4,000 cap, the column-types child 1,625); and K47 in [docs/modernization-plan/known-defects.md](../../docs/modernization-plan/known-defects.md) records the third arm as fixed, with the measurements, the two documented consequences and the two sibling sites still open. `tools/docs-migration-notes/pages.tsv` carries the new key for the edited parameter entry - editing a `Change` cell changes its SHA-1 key and `check_notes.py` reports it, which is how that line came to move.

## What to test, and what the tests say

**The behaviour change in one sentence:** a restriction whose comparison value is a non-ASCII string literal now finds its row on SQL Server; an ASCII literal produces byte-for-byte the SQL it produced before; PostgreSQL is unchanged.

Three tests, no more:

| Test | What it verifies |
|---|---|
| `tests/goldens/devices/MSSQL/Query.Restrict.NonASCIIStringLiteral.sql` (new golden, from the new `Query.Restrict.NonASCIIStringLiteral` case in `QueryCases`) | the SQL Server device emits `where ("T1"."Name" = N'中文 αβγ Привет é')` - the prefixed arm |
| `tests/goldens/devices/PGSQL/Query.Restrict.NonASCIIStringLiteral.sql` (new golden, same corpus case) | the PostgreSQL device emits the same literal **bare**, which is what pins the prefix to the one device |
| `MSSQLVersionMatrixTest.ARestrictionOnANonASCIILiteralFindsItsRow` | the live reproduction: `Count(MatrixCreated where Name = "<the probe>")` against a table the device created, through a real SQL Server |

The existing `Query.Restrict.StringLiteralWithQuote` golden is the fourth test and it is the one to check first in the diff: it holds an ASCII literal and **it did not move**. Nothing else in `tests/goldens/devices/` moved either - the whole update run's diff was the two new files and no modification, which was read before committing.

The live case was confirmed to be a reproduction rather than a tautology: with the helper's condition disabled (`if (false && …)`) and the solution rebuilt, it fails with `Expected: 1 / But was: 0`; restored, it passes. That matches the 0-against-1 the fix ticket measured by hand.

No test asserts that the single-byte `Legacy` column matches the probe, and the fix ticket's suggestion that one should was wrong - that column stops matching, legitimately, and asserting the old behaviour would pin an accident. The remark on the new test says so, and the column's declared type stays guarded by `AStorageDomainNameTagStillAsksForASingleByteColumn`.

## What was run

Build: `dotnet build Dataphor.slnx` - 0 errors, 203 warnings (all pre-existing).

Goldens written with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` and the whole `tests/goldens/devices/` diff read, then:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests|FullyQualifiedName~MSSQLVersionMatrixTest|FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~MSSQLTextParameterTest"
```

with `DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI'` and LocalDB started (`sqllocaldb start MSSQLLocalDB`, instance 13.1.4001.0, database collation `SQL_Latin1_General_CP1_CI_AS`): **29 passed, 1 skipped, 0 failed**, 20 s. The skip is `LiveDeviceTest.TheDeviceCoverageCorpusRunsAgainstTheServer`, a recorded known failure that is Skipped either way. `LiveDeviceTest` and `MSSQLTextParameterTest` are in that set because they are the live passes that drive the emitter and the Unicode parameter path; the two golden fixtures and `MSSQLVersionMatrixTest` are the ticket's own.

Documents: `python tools/docs-migration-notes/check_notes.py` - 303 entries, 0 errors. `python tools/docs-size-check/check_size.py` - 52 files, 0 over the limit. `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` - 4,217 links, 0 errors (run because an entry gained a link).

Not run, deliberately: anything wider. The diff touches one device's emitter plus tests and documents, so the regression ring is review's to widen - the suite parts are not warranted by this change.

## Known gaps, for the reviewer

- **The SQL Server a reviewer has may not be the one measured on.** Every number in the code comment, the migration note and K47 came from SQL Server 2016 SP1 Express LocalDB with collation `SQL_Latin1_General_CP1_CI_AS`, which is what this machine has. The *correctness* arm does not depend on the version (the `N` prefix and parse-time conversion are as old as T-SQL); the *plan* arm - 3 reads against 625 - was measured once by the fix stage on that one server and is quoted, not re-measured here.
- **The condition is per-character over the whole value, on every string literal emitted for SQL Server.** That is one pass over a literal's characters at emit time, not per row, and no measurement was taken because the statement text is built once per plan. If a profile ever shows emit-time cost on a statement carrying very many literals, that is where it would be - noted here rather than as a `NOTE:` at the site, the site's comment already being long.
- **Three other places a string literal reaches SQL Server were checked and are out of scope by design**, and a reviewer re-finding them should read these before filing: the hand-built value expressions in the operator maps (`SQLOperators.SQLVersionNumberIsUndefinedOperator`, the boolean-to-string map, `MSSQLOperators`' two empty strings) are ASCII by construction and so emit exactly what they emitted before - verified by reading each, not by a test; `SQLScalarType.ToLiteral` in `libraries/SQLDevice/Source/SQLTypes.cs` has the same cause on a path `MSSQLDevice` keeps dormant (`UseParametersForCursors` is on) and belongs to `bug-sql-device-binary-literals-are-base64-text`, which already carries the string arm as its second arm; and the five bare name literals in the device's own catalog queries belong to `bug-mssql-device-catalog-queries-send-single-byte-name-literals`. Both are in `backlog/`.
- **No tripwire `NOTE:` was added** - the conditional concerns this change has are the two documented consequences, which belong in the migration note where a deployment meets them, and the emit-time cost above.
