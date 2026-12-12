description: Dataphor can now add, change and remove rows in a PostgreSQL table it took over from an existing database when that table has no rule saying which of its columns identify a row. Every such write used to fail with an error from the server; reading always worked and is unchanged.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/Language.PGSQL/Emitter.cs, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLOperators.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/PGSQL/DML.Insert.ImposedKey.sql, tests/goldens/devices/MSSQL/DML.Insert.ImposedKey.sql, docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md, AGENTS.md, docs/modernization-plan.md
repro: verified
difficulty: medium
----
## What was built

The correction the fix stage specified, unchanged in shape: the PostgreSQL device no longer prints a row-locking clause on a select the server would refuse one on, and the gate sits in the emitter rather than at the translation site.

**The gate.** `TSQLTextEmitter.EmitSelectExpression` (`libraries/PGSQLDevice/Source/Language.PGSQL/Emitter.cs`) now calls `EmitForClause` only when a new `CanCarryLockingClause(SQL.SelectExpression)` says the select can carry one: no `distinct` on the select clause, no group clause, no having clause. The method carries the measured list of what PostgreSQL 16.2 refuses a locking clause beside, and says that the aggregate and `union` shapes the server also refuses are left out because nothing in this device sets `ForSpecifier` on such a select - unreachable rather than allowed - and that widening the gate needs a server rather than a reading of the grammar.

**Two NOTEs replaced or added, no behaviour.** The stale `NOTE` at the `ForSpecifier.Update` line of `PostgreSQLRetrieve.Translate` asked the two questions the fix stage's measurements answered, so it is replaced with the three answers - the clause is accepted nested except beside `distinct`; it locks nothing in the case that decides anything; and `SQLTable` drops it for every top-level cursor - and points at the emitter gate, saying why the gate is there (`distinct` can be set on this same select later, by `SQLProject` and by `SQLJoin`'s semi-join arm). A new `NOTE` at `SQLTable`'s constructor (`libraries/SQLDevice/Source/SQLDevice.cs`) says that the rebuilt statement's select is a plain `Language.SQL.SelectExpression` and so carries none of a dialect's own clauses, with the PostgreSQL locking clause as the live case.

## What was measured

**The new live case, both ways.** Against a throwaway PostgreSQL 16.2 cluster. Before - the device assembly built from a worktree at HEAD (`81972578`) and swapped into `artifacts/layout/debug/Libraries/PGSQLDevice`, the layout restored afterwards and verified identical to the build output - the case fails on the insert with *Exceptions occurred while attempting to validate insert transition for constraint "Keyidnote" defined on table "...public.nokeytest"* carrying `0A000: FOR UPDATE is not allowed with DISTINCT clause`. After, it passes in 209 ms.

**What the server received, after.** With `log_statement = 'all'` on the cluster, the 19 statements naming `nokeytest` in one run of the case carry no locking clause anywhere: the key check in front of the insert goes out as `select case when not(exists((select distinct * from "public"."nokeytest" as "T1" where (("T1"."id" = $1) and (("T1"."note" is null and $2 is null) or ("T1"."note" = $3)))))) then 1 else 0 end`, the update's key check as the same select wrapped in the engine's nested conditional, and the three writes as `insert into "public"."nokeytest"("id", "note") values($1, $2)`, `update "public"."nokeytest" set "note" = $1 where (("id" = $2) and ("note" = $3))` and `delete from "public"."nokeytest" where (("id" = $1) and ("note" = $2))`. The reads go out as `distinct` selects, as they always did.

**Nothing else lost the clause.** In that same run 1,850 statements still carried `for update` - every table that has a key of its own, so its select carries no `distinct` - and **zero** statements carried both `distinct` and `for update`. That is the measurement that says the clause is dropped only where it could not have been printed.

## Use cases this is here for

- A deployment points a PostgreSQL device at an existing schema with `reconciliation { mode = { command }, master = device }`, and one of the tables has no unique index. It adopts with a key over every column tagged `Storage.IsImposedKey`, reads every row as before, and now takes an insert, an update and a delete.
- Inserting a row such a table already holds is still refused - by the engine, with its own message naming the key columns, since a table with no unique index has nothing on the server to enforce the key with.
- A table that has a key of its own is untouched: its key check still goes out with the locking clause.
- The SQL Server device is untouched: it writes the same intent as an `(updlock)` hint on the table reference, which SQL Server accepts beside `distinct`.

## Tests added

| Test | What it verifies |
|---|---|
| `LivePGSQLDeviceTest.TheDeviceWritesToATableWithNoUniqueIndexOfItsOwn` | The reproduction. A server-created table with no unique index, reconciled by name, then: it adopts with one `Storage.IsImposedKey` key; it reads both rows; an insert lands (count 2 to 3); the same insert again is refused by the engine's own key check and lands nothing; an update changes the row; a delete takes it away (count back to 2). Dropped in a `finally`, `Assert.Ignore` where `DATAPHOR_TEST_PGSQL` is unset. |
| `DeviceTranslationGoldenTests` case `DML.Insert.ImposedKey`, with `tests/goldens/devices/PGSQL/DML.Insert.ImposedKey.sql` and `tests/goldens/devices/MSSQL/DML.Insert.ImposedKey.sql` | The statement text for both devices with no server: the `create table` and unique index for a key declared `Storage.IsImposedKey`, and the insert with its key-check select. The PostgreSQL golden shows `distinct` with **no** locking clause; the SQL Server golden shows `distinct` beside `(updlock)`. The pair is what says the correction belongs to the one device, and a golden that moves later says something wider changed. |

No existing golden moved: every other table in the corpus has a key of its own, so no other select is `distinct`.

## Tests run

Build first, `dotnet build Dataphor.slnx`: 0 errors, 203 warnings (the tree's standing set).

- `dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~DeviceTranslationGoldenTests"` - 14 passed, 6 s, both device subclasses. Written first with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` (which wrote 42 files, deleted 0, and fails by design), the diff read - two new files, nothing else - then re-run in compare mode.
- `DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~LivePGSQLDeviceTest"` - 17 passed, 1 reported as skipped, 1 m 42 s. The skipped one is `TheDeviceCoverageCorpusRunsAgainstTheServer`, which ends in `Assert.Warn` by design when every recorded failure family is present; its roll-up matched the recorded families.
- Docs: `python tools/docs-migration-notes/check_notes.py` (318 entries on 30 pages, 0 errors), `python tools/docs-size-check/check_size.py` (0 over the limit; the page this entry landed on is at 3,011 of 4,000 words) and `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` (0 errors).

The cluster was an `initdb` trust-authentication one on port 15432 in the scratchpad, stopped afterwards; the worktree at HEAD was removed and pruned.

**No pre-existing failure was met.** The corpus roll-up's own failures - case 1182 (`System.IsLetter`) and the `ListStringIntegerBooleanTestTable` cascade behind it - appear in earlier tickets' logs under `tickets/.logs/` from today and are untouched by this diff, which cannot reach them: the corpus's tables all have keys of their own.

## Documentation

One migration-note entry on `docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md`, the page that owns which tables a device adopts and with what key, with its `pages.tsv` assignment. Its `Look for` cell takes the `nothing literal - <how to tell instead>` form: there is no string an application contains, and the way to tell is a table variable adopted from a PostgreSQL table with no unique index, which `Script('<library>.<native name>')` shows by its one key carrying `Storage.IsImposedKey`.

Three re-measured figures, all of them made stale by this change: AGENTS.md and `docs/modernization-plan.md` both quoted the translation corpus at 41 cases and now say 42, measured 2026-12-12 with the command AGENTS.md names (`grep -c 'new TranslationCase' ...` is 42, and both golden folders hold 42 files); AGENTS.md's list of what the corpus covers now names the second insert case and why it is there; and `tools/docs-migration-notes/README.md` quoted the record at 316 entries and the `nothing literal` counts at 22 and 28, now 318, 23 and 29 (the entry count was already one behind this ticket).

## What to look at

- **The gate's extent.** It covers `distinct`, group and having - the three clauses the emitter can see on the select it is printing. PostgreSQL also refuses a locking clause beside an aggregate function and beside a `union`; nothing in this device sets `ForSpecifier` on either shape, so they are unreachable today and the `NOTE` says so rather than the code. Whether that is the right line is the judgement most worth a second reader.
- **`CanCarryLockingClause` is `protected virtual`** to match `EmitForClause` beside it, and nothing overrides it. A reviewer who prefers `private` has the whole argument in one line of the file.
- **The duplicate-insert assertion is on message text** (`already has a row`) rather than on the engine's key-violation error code. Error codes are the compatibility surface and would be the stabler assertion; the fixture's siblings assert text, which is why this one does.
- **The new golden records the key-check parameter as `String(20)`** where the column carries `Storage.Length = "10"`. That is the device's default string width - the same 20 that `Employee.Nickname` gets in `Table.Employee.sql` - and is pre-existing behaviour this change neither touches nor explains.
- **The SQL Server half was not re-measured against a server.** The golden shows `distinct` beside `(updlock)`, and that SQL Server accepts the pair is the fix stage's measurement (LocalDB through `sqlcmd`), not this stage's.
- **The update's key check is not in any golden.** Update and delete translation is deliberately out of the corpus (both ask the device for the row), so the nested conditional select quoted above is held only by the live case and by this ticket.
- **Test ring for this stage.** The neighbours a regression would show up in are the two fixtures already run plus `LiveDeviceTest` (the SQL Server live sibling, which shares `libraries/SQLDevice`) and the device-coverage scripts for the two SQL devices; `DeviceColumnTypeMappingTests` and `DeviceMapComparison` read type maps, which this diff does not touch.
