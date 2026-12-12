description: Reading a date, a timestamp or a money amount back as text out of a PostgreSQL database gave text no Dataphor application would expect. Five of the translations the PostgreSQL support uses now produce exactly what Dataphor itself produces, and a new test reads the expected text out of Dataphor as it runs rather than hard-coding it.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/PGSQL/Query.Extend.Time.sql, tests/goldens/devices/MSSQL/Query.Extend.Time.sql, docs/migration-notes/devices-and-connections/the-postgresql-device.md, docs/migration-notes/devices-and-connections.md, docs/users-guide/dataphor-service.md, docs/migration-notes.md, docs/README.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md, AGENTS.md
----
# A PostgreSQL device renders a date, a timestamp and an amount as the engine renders them - landed

Five operator maps in `libraries/PGSQLDevice/Source/SystemCatalog.d4` now send SQL whose text is byte-identical to what the engine returns for the same value. The engine is the specification: its accessor and conversion nodes carry the rules (`NativeAccessorNodes.cs`, `DateTimeNodes.cs`, `ConversionNodes.cs`), and every one of them was measured rather than read.

| map | was | is now | the engine's rule |
|---|---|---|---|
| `System.Date.ReadAsString(Date)` | `substr(({0})::varchar, 1, 10)` giving `2004-02-04` | `to_char(({0})::date, 'FMMM/FMDD/YYYY')` giving `2/4/2004` | `DateTime.ToString("d")` |
| `System.ToString(System.Date)` | `({0})::date::varchar` giving `2004-12-25` | the same text as its `ReadAsString` sibling | `DateTime.ToString("d")` |
| `System.DateTime.ReadAsString(DateTime)` | `({0})::varchar` giving `2004-02-04 11:01:01` | `to_char(({0})::timestamp, 'FMMM/FMDD/YYYY FMHH12:MI:SS AM')` giving `2/4/2004 11:01:01 AM` | `DateTime.ToString("G")` |
| `System.ToString(System.DateTime)` | `({0})::varchar` | the same text as its `ReadAsString` sibling | `DateTime.ToString("G")` |
| `System.Money.ReadAsString(Money)` | `({0})::money::varchar` giving `$98.60` and `($1.00)` | `(round(({0})::decimal(28, 8), 2))::varchar` giving `98.60` and `-1.00` | `decimal.ToString("F")` |

`System.ToString(System.Money)` is deliberately unchanged: the engine renders that one with `decimal.ToString("C")`, and `({0})::money::varchar` gives `$98.60` and `($1.00)`, which is exactly that text. The two Money maps differ because the engine's own two rules differ, and the catalog script says so at the site.

## What the suite pins

- `LivePGSQLDeviceTest.EveryRenderingMapReturnsTheTextTheEngineReturns` (new): 40 probes - five rows by four column types by the `ReadAsString` and `ToString` maps over each - comparing the text the **server** returns against the text the **engine** returns for the same value written as a literal. The expectation is read from the engine as the test runs, so the case is not a second oracle beside the device-coverage corpus and needs no ruling on the corpus's contradictory expectations. The rows carry the midnight and noon hours in both a `Time` and a `DateTime`, a year below 1000, a three-decimal amount that must round, a negative amount, and an amount over a thousand.
- `DeviceTranslationGoldenTests`, case `Query.Extend.Time` (changed): two Money columns added, so the golden pins that the device pushes all **eight** rendering maps into the server rather than six. Without it a device that quietly left a rendering to the engine would pass the live case against itself. Both devices' golden files were regenerated.

## Documentation

`docs/migration-notes/devices-and-connections.md` was at exactly 4,000 of its 4,000-word cap and had no room for the entry this change owes, so it was split first by the method its existing child pages were made by: the three entries about the PostgreSQL device alone moved to a new child page, `devices-and-connections/the-postgresql-device.md`, with their `pages.tsv` lines, their internal links rewritten for the child's folder, and the child linked from both indexes. Measured after this review's own edits: parent **2,726** words, child **1,772**. `tickets/backlog/debt-split-the-devices-and-connections-migration-notes-page` was the ticket for that split and has been deleted - see *Board* below.

The migration-notes entry is on the child page, with `ReadAsString`, `ToString`, `AsString` and `Storage.TranslationString` in its `Look for` cell and the catalog-rebuild instruction, operator maps being catalog data under the device's `DAE.Registered` tag.

## Review findings

The implement-stage diff is `ticket(implement): bug-pgsql-device-renders-dates-and-amounts-as-wrong-text`. Read before the handoff summary, then measured independently against a scratch PostgreSQL 16.2 cluster and against .NET's own formatting.

### Checked and sound

- **All five translation strings agree with the engine, measured not read.** Each was run through `psql` on a 16.2 cluster and compared with the output of a throwaway .NET program calling `ToString("F")`, `("C")`, `("d")`, `("G")` and `("T")` under `en-US`. They agree at every boundary the handoff lists and at four it does not: zero (`0.00` both sides), both halves of the next rounding midpoint (`0.005` to `0.01`, `-0.005` to `-0.01`), a value using all 28 digits of `decimal(28, 8)`, and `-0.001`, where PostgreSQL's `numeric` has no negative zero and gives `0.00` - and .NET's `"F"` also drops the sign there, so the two still agree. `round(numeric, 2)` does set the result's scale to exactly 2, so `98.6` renders `98.60`.
- **`YYYY` without `FM` is right, and so is `HH12`.** `to_char` pads a year below 1000 to four digits exactly as .NET's `yyyy` does (`1/1/0999` both sides), and `HH12` renders hour 0 as 12, which is the boundary the SQL Server device's hand-built arms got wrong. Fractional seconds truncate on both sides.
- **`to_char` takes no `DateStyle`,** so none of the new rendering maps depends on a cluster setting; and PostgreSQL parses the engine's rendered forms back (`'2/4/2004 11:01:01 AM'::timestamp`, `'1/1/0999'::date`, `'12:00:45 PM'::time`) under the default `MDY`. See the tripwire below for the one place that does turn on the setting.
- **The corpus roll-up is exactly what the handoff claims, re-measured from scratch:** 936 applicable (210 Type, 726 Operator), 767 succeeded, 169 failed (3 Type, 166 Operator). Counted out of the run: 104 *No transaction in progress*, 29 *failed to throw*, 3 matching the `ReadAsString` family pattern, 1 `ToString(Money)`, 2 `GroupName`. Cases 120, 709, 990 and 991 are absent from the failure list, so the four the ticket predicted did flip; 146, 148, 798, 993 and 996 are still there. Both `KnownFailureFamilies` patterns match, which the fixture enforces - `AssertTheRecordedFailureFamilies` fails a pattern that matches nothing.
- **Every corpus expectation the change's prose cites was read out of `InsertDeviceCase.d4` and all the case ids are right.** Worth recording for the next reader, because it is a trap: the `/*NNNID*/` comments in that script are **not** the ids the fixture reports - a row with two sequences gets two ids - so 707 is reported as 709, 796 as 798, 988 as 990, 989 as 991 and 994 as 996. Check 709 does expect `98.60`, `107.50`, `0.98` (the engine's `"F"`), 798 does expect a twenty-four-hour `11:01:00` for `Time(11,1,1)`, and 146 and 148 do expect `2/4/2004 11:01:01` and `2004-2-4 11:01:01` for the same value.
- **The golden-plus-live pair is sound rather than circular.** It only works if the device the golden fixture builds registers the same maps as the live one; `SystemCatalog.d4` has no version-conditional block at all, so it does.
- **The accepted-tradeoff `NOTE:` at the Money site was reworked for the right reason.** Its stated reason for existing was that nothing said which of the engine and the device was right, and three independent records now agree with each other (the engine's accessor node, its conversion node, and corpus check 709's recorded expectation). Its technical objection is honoured: the replacement rounds rather than casting bare, so `$0.128` renders `0.13` and not `0.12800000`. The second `NOTE:` at that site, about the `money` type's lower ceiling, was correctly narrowed rather than deleted - `ToString(Money)` still goes through `money` and still has that ceiling.

### Found and fixed in this pass

- **The count of remaining operator failures was wrong in two places.** The fixture remarks and `AGENTS.md` both said 60; the arithmetic is 166 minus 104, which is **62**, and the figure it replaced (66) was 170 minus 104. Corrected in both.
- **`AGENTS.md` gave the four expectation-contradicting checks to the wrong ticket.** It said they are part of what `bug-pgsql-device-operator-coverage-failures` owns, where the fixture - correctly - points them at `device-corpus-expectations-the-engine-contradicts`. Reworded to match the fixture, so a reader is not sent to the ticket that may not change them.
- **The fixture remarks quoted a value check 996 does not carry.** They said 996 expects `ToString(Money)` to render `98.60`; `98.60` belongs to check 709. Check 996's rows run from `$0.01` expecting `"0.01"` to `-$1.00` expecting `"-1.00"`, so the remark now uses `-$1.00` against the engine's `($1.00)`, which is a pair the check actually holds.
- **The roll-up is written in a *fourth* place, and that one is the user-facing one.** The handoff says the measurement appears in three places and all three were updated together - the fixture remarks, `AGENTS.md` and the ticket. `docs/users-guide/dataphor-service.md`, under *What still fails, and what is not yet proved*, is the fourth, and it still said 173 failures, "104 of the 173", and "66 are real" - and still listed "a date, time or amount read back as the wrong text" among the real failures, which is the defect this very change fixed. Updated: 169, 104 of 169, 62 with the four recorded-expectation checks called out as not verdicts on the device either, and a third *family that has gone* paragraph beside the `Time`-column and current-time ones.
- **The new child page described itself, in three places, as carrying less than it does.** Both indexes and the page's own intro said "the device shipping again, the current driver, and the `Time` column" - omitting the rendering entry the page was split to make room for. All three reworded.

### Parked as tripwires

- **`libraries/PGSQLDevice/Source/SystemCatalog.d4`, above the three `System.ToString` date and time maps.** The maps that go the *other* way - the `AsString` selectors, the `WriteAsString` accessors and `ToDate`/`ToDateTime` - parse with a bare `::date` or `::timestamp` cast, which reads `2/4/2004` by the server's own `DateStyle`: 4 February on a cluster set to `MDY` (the default under an English locale) and 2 April on one set to `DMY`, with no error either way. Measured on 16.2. The dependency predates this change, because the engine has always rendered that ordering; what changed is that the device's own rendering is no longer ISO, so text this device renders and then parses can now be misread where before it could not. Conditional on a deployment's `DateStyle`, so a `NOTE:` at the site and not a ticket - and not testable here without a second, differently configured cluster.
- **`tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`, above the new case.** It and its `LiveDeviceTest` sibling are the same loop over different column lists, about ninety lines written out twice. Weighed and left: the row values genuinely differ (the SQL Server case must not grow a Money column yet, because `ToString(Money)` is a verified defect there), and only the PostgreSQL half can be run on this machine. The `NOTE:` names the moment to factor them - the `ToString(Money)` arm of `bug-mssql-device-operator-coverage-failures`, which adds a Money column to the sibling and so pays for the duplication a second time.

### Noticed and not acted on

- **No ticket was filed, and nothing found met the filing bar.** The two concerns above are conditional and are `NOTE:`s; the one latent defect the implement stage found along the way - `ToString(Money)` on the SQL Server device - is already an arm of `tickets/fix/bug-mssql-device-operator-coverage-failures`, which the site-claim grep finds naming that site, and its measurement there was checked against the regenerated MSSQL golden and holds.
- **No test was added or cut.** The new live case and the regenerated golden are the right pair at the right layer and already cover all eight maps; the defects this pass found are stale prose, which has no test layer, and the `DateStyle` concern is a cluster setting rather than a behaviour the suite can pin.
- **The comment above `System.Money.AsString` is seventeen lines.** Long, but every sentence carries a measurement, a rule the code cannot state, or a "do not do X" that a future reader would otherwise undo. Left.
- **`tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs` is 1,668 lines** (`wc -l`), and two tickets in `implement/` will add to it. No open ticket claims a split of it; it serves no current-release anchor, so nothing was parked.
- **The case `Query.Extend.Time` now covers Money, so its name says less than it does.** Renaming it would delete and recreate both devices' golden files for no behavioural reason. The implement stage weighed this and left it, and the comment above the case says why Money rides there; agreed.
- **`tickets/implement/3-bug-pgsql-device-operator-coverage-failures` predicted this flip** - its own table lists 120, 146, 148, 709, 990 and 991 as this ticket's - and expects 59 of the 66 to remain across three tickets. That arithmetic is its own stage's to re-check against the 62 now standing; nothing in it is wrong today.

### Board

`tickets/backlog/debt-split-the-devices-and-connections-migration-notes-page.md` was deleted: it asked for exactly the page split this ticket's implement commit performed, no `prereq:` anywhere names it, and leaving it on the board would have a later agent split an already-split page. Its *Related* section said the `NOTE:` in `tools/docs-migration-notes/README.md` could go when the split landed; the implement stage rewrote it to record the method instead, which is the more useful outcome and is why it is still there.

## What was run

Build: `dotnet build Dataphor.slnx` - 0 errors, twice (before and after this pass's fixes).

One test set, after the fixes, against a scratch PostgreSQL 16.2 cluster on port 15432:

```
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~DeviceTranslationGoldenTests"
```

28 cases, 27 passed, 1 skipped - which is `TheDeviceCoverageCorpusRunsAgainstTheServer` reporting its roll-up as an NUnit warning by design, not a case that did not run. 1 m 38 s. One ring wider than the implement stage's filter: it adds the MSSQL golden fixture, because this change regenerated an MSSQL golden file, and `DeviceColumnTypeMappingTests`, which ran green in the first pass of the same set before the fixes (94 cases, 93 passed). The corpus case was also run on its own with `--logger "console;verbosity=detailed"` to count the failure families above.

The SQL Server live fixture was not run: nothing in the SQL Server device changed, and the only MSSQL file this ticket touches is the `Query.Extend.Time` golden, which the golden fixture covers and which passes.

Doc checkers, all 0 errors after the fixes: `python tools/docs-migration-notes/check_notes.py` (308 entries, 28 pages), `python tools/docs-size-check/check_size.py` (54 files, 0 over), `python tools/docs-link-check/check_links.py` (4,228 links), `python -m unittest discover -s tools/docs-migration-notes` (9 tests).

## Reproducing it

A scratch cluster from the installed PostgreSQL 16 binaries, no Docker:

```bash
SCR=<scratchpad>
"/c/Program Files/PostgreSQL/16/bin/initdb.exe" -D "$SCR/pgdata" -U postgres --auth=trust -E UTF8
"/c/Program Files/PostgreSQL/16/bin/pg_ctl.exe" -D "$SCR/pgdata" -o "-p 15432 -c listen_addresses=127.0.0.1" -l "$SCR/pg.log" start
```

Stop it with `pg_ctl -D "$SCR/pgdata" -m fast stop` before handing off. Comparing a translation string against .NET takes only `psql -At -c "<the SQL with a literal in place of {0}>"` beside a one-file console project calling `ToString` with the matching format string under `en-US`; the engine side needs no server at all.

## Known gaps

- **The eight maps spell AM, PM and the en-US ordering and separators in SQL, where the engine renders in the process culture,** so device and engine agree only while the engine's culture is an English one. That was already true of the `Time` maps and of all six of the SQL Server device's; the `NOTE:` above `System.ToString(System.DateTime)` says so. Nothing new and no ticket filed - the SQL Server script's note has stood since `bug-mssql-device-time-renders-as-wrong-text` without one, and a third copy would add nothing. A reviewer who thinks a culture-aware rendering is owed should file it once, for both devices.
- **`ToString(Money)` keeps the `money` type's ceiling**, which `ReadAsString` no longer has: an amount between `$92,233,720,368,547,758.07` and `decimal(28, 8)`'s limit stores and compares fine and then fails *bigint out of range* the moment that one map renders it. Recorded in a `NOTE:` at the site, with the remedy and what it would cost.
- **Four corpus checks still fail on the rendering operators, and none of them is this device's translation.** 146 and 148 are two sequences of `System.DateTime.ReadAsString` with two different recorded expectations, so no device can pass both; 798 expects a twenty-four-hour time; 996 expects the `"F"` text from a map the engine renders with `"C"`. `tickets/blocked/device-corpus-expectations-the-engine-contradicts` owns the ruling on all four, and no recorded expectation was edited.
- **Corpus case 993, `ToString(Guid)`, fails with `42883: function lower(uuid) does not exist`** and belongs to `2-bug-pgsql-device-guid-maps-treat-a-uuid-as-text`, next in `implement/`. It is in the roll-up above and is not a regression from this change.
- **One arm of `tickets/blocked/device-pushdown-comparison-and-order-semantics` is settled by this change** and says so in that ticket: its `Money.ReadAsString` example is no longer live. The general question it asks - whether a device owes the engine's answer where no independent record exists - is still open and still that ticket's.
