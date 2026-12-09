description: Dataphor's "current date and time" is documented to be the Dataphor server's clock, held still for the length of a transaction, but when the expression was handed down to a SQL Server or PostgreSQL database it became that database's clock instead - so a timestamp Dataphor had just stored never compared equal to "now". Both devices have stopped translating those operators.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/SystemCatalog.d4, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLOperators.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/MSSQL/Query.Restrict.CurrentTime.sql, tests/goldens/devices/PGSQL/Query.Restrict.CurrentTime.sql, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/devices-and-connections.md, docs/users-guide/dataphor-service.md, docs/modernization-plan.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
## What changed

Six operator maps are gone, three from each SQL device's `SystemCatalog.d4` - `System.DateTime()`, `System.Date()` and `System.Time()`. Each is replaced at its own site by a four-line comment saying why the operator is deliberately unmapped and ending *Do not add a map here*, so the next reader of either file meets the reason rather than an unexplained gap. The PostgreSQL file also carried a commented-out `SQLCallOperator` map for `now()` directly above the live one; that went with it, since a commented-out map for an operator we have just stopped mapping is an invitation.

With no map, `SQLDevice.Translate` takes the branch it already had for an unsupported operator that is functional, repeatable and context-literal (`libraries/SQLDevice/Source/SQLDevice.cs`, around line 1780): it compiles and evaluates the expression in the engine and substitutes the value through `FromScalar`, which for a non-literal value adds a query parameter. So the engine's value reaches the database as a parameter and **the expression is still pushed into the device** - measured, see below. No engine code changed; `DateTimeNode`, `DateNode` and `TimeNode` were already correct.

`MSSQLDevice.MSSQLToday`, an unregistered C# device-operator class that translated to `Round(GetDate(), 0, 1)`, is deleted. Its name appeared nowhere but its own declaration (re-checked by `grep` over the whole tree).

## What was measured, and how

Everything below was run on this machine: SQL Server 2016 LocalDB (`sqllocaldb start MSSQLLocalDB`) for the live half, and the recording connection of `TestFramework.SQLRecorder` - which needs no server at all - for the generated SQL of both devices. **Docker was not running on this machine, so no PostgreSQL server was reachable**; see *What is not proved* below.

**The defect, reproduced before the change.** One D4 statement - so one transaction, which is what makes `DateTime()` a constant - creating a `DateTime` column on a SQL Server device, inserting `DateTime()`, and comparing the stored value with `DateTime()` both in a form the device translates and through a local variable:

```
indexer=False exists=False engine=True stored=639323462470000000 now=639323462470000000
```

The stored value *is* the engine's `DateTime()` - identical tick counts - and the comparison the device answered was still false, because `GetDate()` carries the milliseconds that the engine's whole-second value does not. One machine, one clock, no time zone needed. After the change, from a clean database: `indexer=True exists=True engine=True`.

**The pushdown, before and after, for both devices.** Through `D4ToSQL('<device>', '<query>')` against a device whose connection class is the recorder, over a table with a `DateTime`, a `Date` and a `Time` column:

| | SQL Server | PostgreSQL |
|---|---|---|
| before | `where ("T1"."Stamp" = GetDate())` | `where ("T1"."Stamp" = (now()::timestamp))` |
| | `where ("T1"."Calendar" = cast(floor(cast(GetDate() …` | `where ("T1"."Calendar" = (now()::date))` |
| | `where ("T1"."Clock" = cast(cast(GetDate() …` | `where ("T1"."Clock" = DAE_DTTimePart(now()::timestamp))` |
| after | `where ((("T1"."Stamp" = @P1) and ("T1"."Calendar" = @P2)) and ("T1"."Clock" = @P3))` | the same text |

So the restriction is still the database's to answer, with three parameters where there were three clock readings. Nothing fell back to engine-side evaluation of the whole restriction, which is what the ticket asked to be confirmed rather than assumed.

**The device-coverage corpus against a real SQL Server.** The 1,180-case corpus of `TestFramework.Coverage.Devices`, run through the command-line engine with `TestMSSQLDevice.d4`'s third statement patched out *in a copied library folder only* (that statement cannot succeed on any version; `test-pre-3-1-scripts-policy` owns it). Before: cases 70, 133, 224, 225, 761, 762 fail - the six the fixture's remark records. After: **133 is gone** and the other five are unchanged, each owned by another open ticket. Case 133 is `System.DateTime`/sequence 100, the current-time case. Its `System.Date` sibling did not fail on this machine before the change either, the device's `Date()` having given the same day as the engine's; it was the latent instance the ticket described.

## Tests, and what each one verifies

- **`tests/goldens/devices/{MSSQL,PGSQL}/Query.Restrict.CurrentTime.sql`**, from one new case in the shared corpus of `DeviceTranslationGoldenTests` (`Query.Restrict.CurrentTime`: `AllTypes where (Stamp = DateTime()) and (Calendar = Date()) and (Clock = Time())`) - that neither device translates any of the three operators, and that the restriction is still pushed down with a parameter marker per operator. This is the regression guard that actually runs in CI: both live fixtures below are skipped where no database server is configured, so without this nothing at all would notice the maps being put back. It also covers PostgreSQL, which nothing else here could. No existing golden moved - the update run wrote 27 files and `git status` showed only the two new ones, confirming the ticket's claim that the goldens do not move.
- **`LiveDeviceTest.TheDeviceFindsARowStoredWithTheCurrentTime`** - that a value stored through a SQL Server device as `DateTime()` is still found by a restriction on `DateTime()`, in one statement so that the two calls are *required* to agree. The D4 raises an error carrying both tick counts, so a failure reads as the defect did rather than as a bare `false`.
- **`LivePGSQLDeviceTest.TheDeviceFindsARowStoredWithTheCurrentTime`** - the same, word for word, against a PostgreSQL device. It uses a `DateTime` column and not a `Time` one deliberately: a `Time` column on that device cannot be compared on the server for a reason of its own (`bug-pgsql-device-time-is-timestamp`).

Both live cases were checked by mutation: with the SQL Server `System.DateTime()` map put back and the solution rebuilt, `TheDeviceFindsARowStoredWithTheCurrentTime` fails with *the row stored with DateTime() was not found by a restriction on DateTime(): stored 639323470040000000 ticks, the engine's DateTime() 639323470040000000 ticks* and the golden case fails on line 4. The map was then restored from a saved copy and the tree re-verified - `grep` finds no `GetDate` or `now()` in either device's `SystemCatalog.d4`, and the whole targeted set passes again.

No test was added for the deleted `MSSQLToday`: it was unreachable dead code, and the compiler is what enforces its absence.

## Known-failure records that moved

- `LivePGSQLDeviceTest.KnownFailureFamilies`: the `bug-device-current-time-comes-from-the-database-clock` entry (pattern `current time values were not retrieved properly`) is **deleted**, not repointed. Unlike the `Binary` entry beside it, nothing replaces the message - the cause is gone rather than changed - and a pinned pattern that no longer matches would fail the fixture outright for anyone with a PostgreSQL server, where a deleted entry leaves the roll-up warning still carrying the text if it somehow persists. A new paragraph in the fixture's remarks says exactly that, and that the removal is unconfirmed against a live PostgreSQL server.
- `LiveDeviceTest`'s remark on `KnownFailureTicket`: re-measured from six failing corpus cases to five, with `System.DateTime/100` named as the one that now passes.

## Documentation

- `docs/migration-notes/devices-and-connections.md` gains an entry (both consequences: a catalog built before this change keeps the old maps, because a device's maps are written once at first registration and kept under its `DAE.Registered` tag, so the new behaviour arrives with a catalog rebuild or with dropping and re-creating the device; and an application that got the database server's clock from one of these operators inside a pushed-down expression now gets the Dataphor server's transaction start time - a correct answer, but a changed one). `Look for`: `` `DateTime()`, `Date()`, `Time()`, `GetDate`, `MSSQLToday` ``. `tools/docs-migration-notes/pages.tsv` gains its line, and the existing Npgsql entry's now-stale clause about the three operators was corrected and its key updated there (`python tools/docs-migration-notes/check_notes.py`: 284 entries, 0 errors).
- `docs/users-guide/dataphor-service.md`: the current-time bullet is out of *What still fails* for the PostgreSQL device, replaced by a paragraph saying the family has gone, what it was, and that it has not been re-measured against PostgreSQL. The sentence above the list that said "the first three" now says "the first two".
- `docs/modernization-plan.md`: the `test-device-live` row's clause naming this ticket now says **fixed** and gives the re-measured count.
- No architecture page needed text: nothing about how the system fits together changed, only which operators a device claims.

## What is not proved

- **Nothing was run against a live PostgreSQL server.** Docker's daemon was not answering on this machine (`Bad Gateway for API route` from the pipe), so there was no server to point `DATAPHOR_TEST_PGSQL` at. What *is* proved for that device: the SQL it generates, through the translation goldens, which is where the `now()` calls were; and that its `SystemCatalog.d4` still parses and registers, since the golden fixture starts the device and would have failed otherwise. What is not: that a PostgreSQL server accepts the parameter the device now binds for a `timestamp` comparison, and that the corpus's two current-time cases pass there. The PostgreSQL fixture's new case and its removed failure family both carry a NOTE saying so.
- **The corpus's own two cases are still unreachable through the fixture.** `System.DateTime`/100 and `System.Date`/100 pass, but only with `TestMSSQLDevice.d4`'s third statement disabled; the script is unchanged in the tree, and `test-pre-3-1-scripts-policy` owns whether it may be repaired. Expect them to pass once it is reachable.
- **The corpus's `System.Time` case is still `Enabled` false**, so nothing exercises the `Time()` path against a real server on either device. The golden case is what covers its translation.
- **One line of another open ticket is now stale, deliberately.** `tickets/fix/bug-pgsql-device-time-is-timestamp.md` lists eleven PostgreSQL translations to reconcile, the first being `System.Time()` → `DAE_DTTimePart(now()::timestamp)`. That map is gone, so its list has ten. That ticket already says so in its own words - it carries a section written for whichever of the two landed second - so it was left alone rather than edited from here.

## What a reviewer should look at first

- The four replacement comments in the two `SystemCatalog.d4` files: they are the only thing stopping someone re-adding a map, and each sits inside a `String.Format` template, so a literal `{` or `}` in one would break the device's registration at run time rather than at build time. There are none; the devices start in four fixtures, which is the check.
- Whether the new golden case earns its place beside the live cases, or reads as the same behaviour tested twice. The argument for it is that the live cases prove the *value* on a real server and are skipped without one, while the golden proves the *translation* always and on both devices; a reviewer who disagrees would cut the golden, not the live cases.
- Whether deleting the PostgreSQL known-failure family outright, with no server to confirm it, is the right call against keeping it with a NOTE as the `Binary` entry beside it was kept.

## Commands run

```
dotnet build Dataphor.slnx
DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~DeviceTranslationGoldenTests"
DATAPHOR_TEST_MSSQL=… dotnet test tests/DAE.Server.Tests --no-build --filter "Name~Transaction.Atomicity|Name~TimeLibrary|FullyQualifiedName~MSSQLVersionMatrixTest"
python tools/docs-migration-notes/check_notes.py
python tools/docs-size-check/check_size.py
python tools/docs-link-check/check_links.py
```

Results: build 0 errors (the three warnings are pre-existing, in `ServerLinkUserRollbackTest.cs` and `ApplicationTransactionTest.cs`); 12 passed and 5 skipped in the first filter (the five are the PostgreSQL fixture, with no server, plus the SQL Server corpus roll-up, which is a recorded known failure reported as a warning); 22 passed and 3 skipped in the second (the three skips are `fragment` manifest entries); the three document checks clean (0 errors, 0 pages over the limit, 0 broken links). The second filter is the coverage scripts for the area the diff touches: the three `Transaction.Atomicity.Test*MSSQL*` scripts go through a SQL Server device, `TimeLibrary` covers the current-time operators in the engine, and `MSSQLVersionMatrixTest` starts a live device, which is what runs `SystemCatalog.d4`. No whole test project and no part command was run; that widening is review's.

No pre-existing failure surfaced, so `tickets/.pre-existing-error.md` was not written.
