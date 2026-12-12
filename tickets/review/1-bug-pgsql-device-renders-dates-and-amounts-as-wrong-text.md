description: Reading a date, a timestamp or a money amount back as text out of a PostgreSQL database gave text no Dataphor application would expect. Five of the translations the PostgreSQL support uses now render exactly what Dataphor itself renders, and a new test reads the expectation out of Dataphor at run time rather than asserting it in code.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/PGSQL/Query.Extend.Time.sql, tests/goldens/devices/MSSQL/Query.Extend.Time.sql, docs/migration-notes/devices-and-connections/the-postgresql-device.md, docs/migration-notes/devices-and-connections.md, docs/migration-notes.md, docs/README.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md, AGENTS.md
difficulty: medium
repro: verified
----
## What changed

Five operator maps in `libraries/PGSQLDevice/Source/SystemCatalog.d4` now render exactly what the engine renders for the same value. Each was measured against a live PostgreSQL 16.2 cluster rather than read:

| map | was | is now | engine's rule |
|---|---|---|---|
| `System.Date.ReadAsString(Date)` | `substr(({0})::varchar, 1, 10)` → `2004-02-04` | `to_char(({0})::date, 'FMMM/FMDD/YYYY')` → `2/4/2004` | `DateTime.ToString("d")` |
| `System.ToString(System.Date)` | `({0})::date::varchar` → `2004-12-25` | the same text as its `ReadAsString` sibling, byte-identical | `DateTime.ToString("d")` |
| `System.DateTime.ReadAsString(DateTime)` | `({0})::varchar` → `2004-02-04 11:01:01` | `to_char(({0})::timestamp, 'FMMM/FMDD/YYYY FMHH12:MI:SS AM')` → `2/4/2004 11:01:01 AM` | `DateTime.ToString("G")` |
| `System.ToString(System.DateTime)` | `({0})::varchar` | the same text as its `ReadAsString` sibling, byte-identical | `DateTime.ToString("G")` |
| `System.Money.ReadAsString(Money)` | `({0})::money::varchar` → `$98.60`, `($1.00)` | `(round(({0})::decimal(28, 8), 2))::varchar` → `98.60`, `-1.00` | `decimal.ToString("F")` |

`System.ToString(System.Money)` is **unchanged on purpose** and must stay so: the engine renders that one with `decimal.ToString("C")`, and `({0})::money::varchar` gives `$98.60` and `($1.00)`, which is exactly that. The two Money maps differ because the engine's own two rules differ; the `NOTE:` above `Money.ReadAsString` now says that rather than saying the divergence is unsettled.

The accepted-tradeoff `NOTE:` that stood at the Money site was rewritten, not overruled. Its reason for existing was that nothing said which of the engine and the device was right; the device-coverage corpus's own recorded expectation for check 709 (`98.60`, `107.50`, `0.98`) is a third independent record that agrees with the engine exactly, which is the material change in the facts. Its technical objection was also correct and is honoured: the replacement is not a bare cast but a rounding, so `$0.128` renders `0.13` and not `0.12800000`. The second `NOTE:` at that site - the `money` type's lower ceiling - was **narrowed rather than deleted**, because `ToString(Money)` still goes through `money` and so still has that ceiling; `ReadAsString` no longer does. The ticket's instruction read "delete it if the new rendering does not go through money", which assumed both maps changed; only one did.

## What a reviewer should check first

- **The five translation strings against a live cluster, not by reading them.** `tools/docs-size-check` and the goldens cannot tell whether `to_char` says what .NET says. The route is in the *Reproducing it* section below and costs about three minutes.
- **That `System.ToString(System.Money)` was not changed.** It is the one Money map that was already right, and corpus check 996 expects the `F` text from it, so a reviewer chasing 996 would break it. 996 is `device-corpus-expectations-the-engine-contradicts`'s to rule on.
- **The `round()` in the Money map.** `round(numeric, 2)` sets the result's scale to exactly 2, so trailing zeros survive the cast to `varchar` (`98.60`, not `98.6`); verify that on the cluster rather than trusting it. Both rounding midpoints were measured and agree with .NET: `$0.125` → `0.13` and `$0.135` → `0.14`, away from zero on both sides.
- **`YYYY` without `FM` in the date formats.** It is deliberate: .NET's `yyyy` pads a year below 1000 to four digits and PostgreSQL's `YYYY` does too, so `Date(999, 1, 1)` renders `1/1/0999` on both sides. `FMYYYY` would give `1/1/999` and disagree.

## Tests

| test | what it verifies |
|---|---|
| `LivePGSQLDeviceTest.EveryRenderingMapReturnsTheTextTheEngineReturns` (new) | For each of five rows and each of eight maps - `ReadAsString` and `ToString` over a `Date`, a `Time`, a `DateTime` and a `Money` column - that the text the **server** returns equals the text the **engine** returns for the same value written as a literal. 40 probes. The expectation is read from the engine at run time, so the case is not a second oracle beside the corpus and needs no ruling on the corpus's contradictory expectations. Mirrors `LiveDeviceTest.EveryRenderingMapReturnsTheTextTheEngineReturns` (line 541) and adds the `Money` half that one has not. |
| `DeviceTranslationGoldenTests`, case `Query.Extend.Time` (changed) | Two columns added - `ReadAsString(Price) RM, ToString(Price) TM` - so the golden now pins that the device pushes all **eight** rendering maps into the server rather than six. This is the other half of the guard: without it, a device that quietly left a rendering to the engine would pass the live case against itself. Both devices' golden files were regenerated; only the two `Query.Extend.Time` files changed. |

The rows the new case writes carry every boundary the eight maps have: the midnight hour and the noon hour in both a `Time` and a `DateTime` (where a twelve-hour clock has no hour 0 - the defect the SQL Server sibling had at exactly that boundary), a year below 1000, a two-digit month and day, a three-decimal-place amount that must round, a negative amount, and an amount over a thousand where `ToString` groups the digits and `ReadAsString` does not.

No test was added for the catalog script's comments, the migration-notes entry or the page split; the doc checkers cover those.

### What was run

Build: `dotnet build Dataphor.slnx` - 0 errors.

```
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~DeviceTranslationGoldenTests"
```

28 tests, 27 passed, 1 "skipped" - which is `TheDeviceCoverageCorpusRunsAgainstTheServer` reporting its roll-up as an NUnit warning, by design, not a case that did not run. Both `KnownFailureFamilies` patterns I changed matched the roll-up or that case would have failed instead. 2 m 9 s against a scratch PostgreSQL 16.2 cluster.

Doc checkers, all 0 errors: `python tools/docs-migration-notes/check_notes.py` (308 entries), `python tools/docs-size-check/check_size.py` (54 files, 0 over), `python tools/docs-link-check/check_links.py` (4,228 links), `python -m unittest discover -s tools/docs-migration-notes` (9 tests).

The SQL Server live fixture was not run: nothing in the SQL Server device changed, and the only MSSQL file touched is its `Query.Extend.Time` golden, which the golden fixture covers and which passed.

## The corpus roll-up

Measured 2026-12-11 against PostgreSQL 16.2 (a trust-authentication cluster from the installed binaries, port 15432), before and after:

| | before | after |
|---|---|---|
| applicable | 936 (210 Type, 726 Operator) | 936 (210 Type, 726 Operator) |
| passing | 763 | **767** |
| failing | 173 (3 Type, 170 Operator) | **169** (3 Type, 166 Operator) |

The four that flipped are exactly the four the ticket predicted: **120** (`Date.ReadAsString`), **709** (`Money.ReadAsString`), **990** (`ToString(Date)`) and **991** (`ToString(DateTime)`). The four that stay failing are also the predicted ones, and none is now this device's translation:

- **146** and **148** - two sequences of `System.DateTime.ReadAsString` with two different recorded expectations (`2/4/2004 11:01:01` and `2004-2-4 11:01:01`) for the same value, so no device can pass both, and neither is the engine's `2/4/2004 11:01:01 AM`.
- **798** - `Time.ReadAsString`, where the device and the engine both give `11:01:01 AM` and the corpus expects a twenty-four-hour `11:01:00`.
- **996** - `ToString(Money)`, where the device and the engine both give `$98.60` and `($1.00)` and the corpus expects `98.60` and `-1.00`.

No recorded expectation was edited. `tickets/blocked/device-corpus-expectations-the-engine-contradicts` owns the ruling on all four, and the fixture's `KnownFailureFamilies` is pointed there now rather than at `bug-pgsql-device-operator-coverage-failures`. A second pattern was added for 996, which the existing `\.ReadAsString\([A-Za-z]+\) failed` pattern cannot match because the corpus names a conversion failure after the conversion; before this change 996 was failing and recorded in no family at all.

The same measurement appears in three places and all three were updated together: the fixture's `KnownFailureFamilies` remarks, the `DATAPHOR_TEST_PGSQL` paragraph of the root `AGENTS.md`, and this ticket.

## Documentation

`docs/migration-notes/devices-and-connections.md` was at exactly 4,000 of its 4,000 words and had no room for the entry this change owes, so it was split first, by the method its three existing child pages were made by:

- a new child page, `docs/migration-notes/devices-and-connections/the-postgresql-device.md`, carries the three entries that are about the PostgreSQL device alone (the library shipping again, the Npgsql driver move, and the `Time` column);
- their `pages.tsv` lines moved with them, and three entries were re-keyed because the link rewrite changed their text - a link written `](devices-and-connections/x.md)` on the parent is `](x.md)` on the child, and `](../users-guide/...)` is `](../../users-guide/...)`;
- the child is linked from `docs/migration-notes.md` and `docs/README.md`, the parent's intro says the PostgreSQL device has a page of its own, and the one entry left on the parent that pointed at a moved entry (the `MSSQLBinary` one, "the Npgsql entry above") now links across;
- three sentences saying "the `Time` column entry at the end of this page" became "on this page", the new entry having been appended after it.

Measured afterwards: parent **2,726** words (1,274 of headroom), child **1,766**. The `NOTE:` in `tools/docs-migration-notes/README.md` that recorded the parent having no headroom now records the split and the method instead.

`tickets/backlog/debt-split-the-devices-and-connections-migration-notes-page.md` is the filed ticket for that split, and this change has done it. **It is still on the board** - deleting another ticket is not an implement stage's move - so review or the gardener should close it. Its "Related" section also notes that the `README.md` NOTE "can go when the split lands"; it was rewritten rather than removed, because the method it describes is what the next page to fill up needs.

The new entry is on the child page, with `ReadAsString`, `ToString`, `AsString` and `Storage.TranslationString` in its `Look for` cell and the catalog-rebuild instruction, operator maps being catalog data under the device's `DAE.Registered` tag.

## Reproducing it

A scratch cluster from the installed PostgreSQL 16 binaries, no Docker:

```bash
SCR=<scratchpad>
"/c/Program Files/PostgreSQL/16/bin/initdb.exe" -D "$SCR/pgdata" -U postgres --auth=trust -E UTF8
"/c/Program Files/PostgreSQL/16/bin/pg_ctl.exe" -D "$SCR/pgdata" -o "-p 15432 -c listen_addresses=127.0.0.1" -l "$SCR/pg.log" start
```

`pg_ctl start` does not return to an agent shell although the server is up within a second; check `pg.log` in a separate command rather than waiting on it. Stop it with `pg_ctl -D "$SCR/pgdata" -m fast stop` before handing off.

To drive the device by hand: copy `artifacts/layout/debug/Libraries`, then a setup script of `System.RegisterLibrary('Frontend')` and `System.RegisterLibrary('PGSQLDevice')` (each a statement of its own), `SetLibrary('PGSQLDevice')`, `create device Probe reconciliation { mode = { command }, master = device } class "PostgreSQLDevice.PostgreSQLDevice" attributes { "Server" = "127.0.0.1", "Port" = "15432", "Database" = "probe1", "ShouldDetermineVersion" = "True" }`, `CreateDeviceUser('Admin', 'Probe', 'postgres', '')`, `Diagnostics.EnsureDeviceStarted('Probe')`, run through:

```
DATAPHOR_INSTANCE_DIRECTORY=$SCR/inst artifacts/layout/debug/bin/dataphor.exe d4 run --in-process --instance probe --library-directory $SCR/Libraries --instance-directory $SCR/inst <script>
```

Then one measurement script: `create table P4 in Probe { I : Integer, D : Date, DT : DateTime, T : Time, M : Money, key { I } }`, insert the values, and in a `begin ... end` block build one message of `ScriptData('P4 add { ReadAsString(D) RD, ToString(D) TD, ... } over { I, RD, TD, ... }')` beside `ScriptData('(table { row { 1 I, Date(2004, 2, 4) D, ... }, ... }) add { <the same adds> }')` - the first is answered by the server, the second by the engine, because a table literal holds no device table - each wrapped in `try ... except on LError : Error do ... end`, and the whole message delivered by a closing `raise Error(...)`. All 48 renderings agreed exactly, device and engine, across six rows covering the ordinary case, midnight, noon, year 999, both rounding midpoints and a thousands separator.

The corpus run is the other half, and takes about 90 seconds:

```
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest.TheDeviceCoverageCorpusRunsAgainstTheServer" --logger "console;verbosity=detailed"
```

## Known gaps and what is not this ticket's

- **The eight maps spell AM, PM and the en-US ordering and separators in SQL, where the engine renders in the process culture.** So the device and the engine agree only while the engine's culture is an English one. That was already true of the `Time` maps and of all six of the SQL Server device's; the `NOTE:` above `System.ToString(System.DateTime)` says so, and it is the same note the SQL Server script carries. Nothing new, not fixed, and no ticket was filed for it - the SQL Server script's note has stood since `bug-mssql-device-time-renders-as-wrong-text` without one, and filing a third copy would not add anything. A reviewer who thinks a culture-aware rendering is owed should file it once, for both devices.
- **The case `Query.Extend.Time` now covers Money, so its name says less than it does.** Renaming it would delete and recreate both devices' golden files for no behavioural reason; the comment above it says why Money rides there. Weighed and left.
- **`ToString(Money)` on the SQL Server device is a verified defect, found while regenerating the shared golden, and it is not this ticket's.** The MSSQL device emits `Convert(varchar, <money column>)` for *both* its Money rendering maps, and `sqlcmd -S "(localdb)\MSSQLLocalDB" -E -Q "select convert(varchar, cast(98.60 as money)), convert(varchar, cast(-1.00 as money))"` gives `98.60` and `-1.00` - the engine's `"F"`, which is right for `ReadAsString` and wrong for `ToString`, where the engine gives `$98.60` and `($1.00)`. An arm was appended to `tickets/fix/bug-mssql-device-operator-coverage-failures.md` with the measurement, the one site that changes, the SQL Server 2012 `FORMAT` constraint that makes the fix a decision rather than a one-liner, and the note that the SQL Server live rendering case has no Money half, which is why nothing caught it. That ticket's own body predicted the opposite - that `ToString(Money)` would be a corpus-side finding on SQL Server as it is on PostgreSQL - so the arm corrects it. Site-claim grep found that ticket already naming the site, so no new ticket was filed.
- **An arm of `tickets/blocked/device-pushdown-comparison-and-order-semantics` is settled by this change and said so in that ticket.** Its "a conversion pushed into PostgreSQL is not the engine's conversion either" paragraph used `Money.ReadAsString` as its evidence. A sentence was appended saying the example is no longer live, what settled it (three independent records agreeing - the engine's accessor node, its conversion node, and corpus check 709's recorded expectation), and that the *general* question - whether a device owes the engine's answer where no such record exists - is still that ticket's. A human deciding that question should not be weighing a resolved example.
- **Corpus case 993, `ToString(Guid)`, fails with `42883: function lower(uuid) does not exist`** and is `2-bug-pgsql-device-guid-maps-treat-a-uuid-as-text`'s, which is next in `implement/`. It appears in the roll-up above and is not a regression from this change.
- **Two tickets later in `implement/` touch the same two files** - `2-bug-pgsql-device-guid-maps-treat-a-uuid-as-text` and `3-bug-pgsql-device-operator-coverage-failures` both edit `libraries/PGSQLDevice/Source/SystemCatalog.d4` and `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`. Each will move the roll-up figures again, in the fixture remarks and in `AGENTS.md`.
