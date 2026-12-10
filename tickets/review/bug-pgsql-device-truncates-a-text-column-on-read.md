description: Reading a long text column from a PostgreSQL database through Dataphor used to cut the value off at eight thousand characters with no error; it now comes back whole. The one-line device change is in, with tests at two layers and the documentation entries.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/goldens/devices/PGSQL/Table.TextColumn.sql, tests/goldens/devices/PGSQL/Query.Extend.TextRead.sql, tests/goldens/devices/MSSQL/Table.TextColumn.sql, tests/goldens/devices/MSSQL/Query.Extend.TextRead.sql, docs/migration-notes/devices-and-connections/column-types-a-device-declares.md, tools/docs-migration-notes/pages.tsv, docs/modernization-plan/known-defects.md
repro: verified
difficulty: easy
----
## What landed

**The fix.** `SQLDevice.SQLText.ReadValue` in [libraries/PGSQLDevice/Source/SystemCatalog.d4](../../libraries/PGSQLDevice/Source/SystemCatalog.d4) was a `Storage.TranslationString` of `cast(<the operand> as varchar(8000))`; it is now `class "SQLDevice.SQLScalarReadAccessor"`, which emits the operand verbatim, so the read of such a column is the bare column. Ten lines of comment above the line record why, including why the SQL Server device next door keeps its cast to `nvarchar(max)` on the equivalent line and why a cast to `text` was weighed and not taken. The comment deliberately contains no braces: the script is run through `String.Format`, so a literal `{0}` in it would be substituted with the device's name.

**Tests, at the two layers the ticket named.**

| Test | What it verifies |
|---|---|
| `Table.TextColumn` in the shared device-translation corpus (`DeviceTranslationGoldenTests`), with goldens for both devices | what each device declares for a `SQLDevice.SQLText` column when it creates a table - `text` on PostgreSQL, `ntext` on SQL Server |
| `Query.Extend.TextRead` in the same corpus, with goldens for both devices | the SQL each device emits to read such a column as a `String`: the bare column on PostgreSQL now, `cast(... as nvarchar(max))` on SQL Server, which is what pins the difference between the two devices as deliberate |
| `LivePGSQLDeviceTest.TheDeviceReadsAWholeTextColumnAsAString` | that the characters survive the whole way into the engine: 9,000 characters written into a PostgreSQL `text` column on the server, that one table reconciled by native name, the value read back as a `String` through `add { (Note).ReadValue() S }`, and its length asserted |

No other test was added. The `NOTE:` the ticket asked for is at the new corpus case, recording that the SQL Server golden printing `ntext` is current, deliberate behaviour rather than a fresh defect.

**Documentation.** A migration-note entry and its `pages.tsv` line, and known-defect row `K51`.

## Measured, both ways

A PostgreSQL 16.2 cluster `initdb`'d on a spare port from the installed binaries (no Docker), the fixtures run with `DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=<port>;Username=postgres;Password='`:

- With the fix: the live case reads all 9,000 characters and passes.
- With the one line reverted to the old cast: the live case fails, `Expected: 9000 / But was: 8000`. So the reproduction really reproduces.

**One trap worth knowing, and it cost a false green here.** The libraries this fixture runs against are copied into the test output when the **test project** is built. Rebuilding only `DAEDevicePGSQL.csproj` after patching `SystemCatalog.d4` leaves the old library in place and the live case passes against the unpatched device - which is exactly what happened on the first attempt to measure the old behaviour. Rebuild the test project (or the solution) to re-measure. The note is in the case's own `<remarks>` as well.

The cluster was stopped and its data directory deleted; nothing was left running and nothing was written outside the scratchpad.

## Tests run, and what was not run

Build: `dotnet build Dataphor.slnx` - succeeded, 0 errors.

Targeted, per the project's stage rule:

```
dotnet test tests/DAE.Server.Tests/DAE.Server.Tests.csproj --no-build \
  --filter "FullyQualifiedName~PGSQLDeviceTranslationGoldenTests|FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|FullyQualifiedName~LivePGSQLDeviceTest"
```

with `DATAPHOR_TEST_PGSQL` pointed at the local cluster: **21 passed, 1 "skipped", 31 s.** The one reported as skipped is `TheDeviceCoverageCorpusRunsAgainstTheServer`, which ends in `Assert.Warn` by design: both of its recorded known-failure families matched and nothing new appeared, so the whole PostgreSQL device-coverage corpus ran against the real server with no new failure from this change. The goldens were then re-run once more after a doc-comment-only edit and a rebuild (12 passed).

Documentation checks: `python tools/docs-migration-notes/check_notes.py` - 304 entries on 26 pages, 0 errors. `python tools/docs-size-check/check_size.py` - 52 files, 0 over the limit.

No regression set was run here: that is review's, and the obvious ring is the rest of `tests/DAE.Server.Tests` device fixtures plus the `SQLDevice`/`Language.SQL` area. No part command was run - the change touches one device's catalog script and two test files, nothing every script goes through.

## Honest gaps, for the reviewer to weigh

- **The migration-note entry went on the child page, not the parent.** The ticket said [docs/migration-notes/devices-and-connections.md](../../docs/migration-notes/devices-and-connections.md), where the SQL Server arm's entry is. That page measured 3,870 words against the 4,000-word cap, so a ~250-word entry would have broken the gate and forced a split inside this ticket. The entry is on [devices-and-connections/column-types-a-device-declares.md](../../docs/migration-notes/devices-and-connections/column-types-a-device-declares.md) (1,625 words before, and the page the `Money` column and Unicode column entries are already on) instead, and nothing was added to the parent, so the parent gained no words and still has no headroom. If the reviewer thinks the entry belongs on the parent, the parent needs a cut first - that is a ticket of its own, not an edit.
- **Only one of the three affected shapes was measured end to end.** The ticket said the same map is reached by a restriction and by a join over such a read; those follow from its being one operator map and from the corpus golden, but no live case exercises them. Adding one would be a second test of the same behaviour, which the project's rule argues against; it is recorded here rather than silently assumed.
- **The plan's `test-device-sql-golden` row says "28 goldens per device".** It is 36 now (34 before this ticket), so the figure was already stale before this change and is staler by two. Left alone deliberately: it is a *Done* record of that ticket's state, and re-measuring numbers quoted in the plan is not this ticket's job. Worth a gardener's pass over the quoted counts.
- The live case asserts the length, not the content. A device that returned 9,000 of the wrong characters would pass it. Length is what the defect was about, and the byte-array and money cases beside it assert content where content was the question.

## What a reviewer should look at first

- The emitted SQL in the four new goldens, read line by line. The SQL Server create really does say `ntext`, and the SQL Server read really does keep its cast; the PostgreSQL read is now the bare column. Nothing else in the 36 goldens per device changed - `git status` showed only the four new files, which is the evidence that no other corpus case went through that map.
- The comment at the fixed line, for the brace rule: anything of the form `{0}` inside `SystemCatalog.d4`, comments included, is a `String.Format` placeholder.
- Whether the live case's expression (`(T add { (Note).ReadValue() S })[1 by { ID }].S`) is the shape worth pinning. It is the shape that was measured to fail at HEAD, which is the argument for it.
