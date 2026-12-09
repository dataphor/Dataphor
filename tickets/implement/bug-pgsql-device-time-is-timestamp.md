description: A column holding a time of day in a PostgreSQL database can be written but not compared, so any part of an application that uses one fails. The fix is to correct the fifteen pieces of SQL the PostgreSQL support generates for times, each of which was written for a date-and-time value rather than a time of day.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceColumnTypeMappingTests.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, docs/users-guide/dataphor-service.md, docs/architecture/devices.md, docs/migration-notes/devices-and-connections.md, docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md
repro: verified
difficulty: medium
----
## The decision this ticket closes

The PostgreSQL device declares a D4 `Time` column as the PostgreSQL type `time`, and then registers, over that column, fifteen operator translations every one of which is written for `timestamp`. The fix ticket set out two coherent shapes - change the column to `timestamp`, or change the translations to produce `time` - and said whoever took it had to choose. **The choice is the translations, and it is not close.** Five measurements made it one-sided:

- **The whole value path is already `time`, and was deliberately made so three tickets ago.** `PostgreSQLTime.FromScalar` hands the driver a `TimeOnly`, its `ToScalar` reads `TimeOnly`, `TimeSpan` and `DateTime`, `GetSQLType` returns `SQLTimeType`, and `PostgreSQLCommand` binds that as `NpgsqlDbType.Time` - each with a comment saying `device-pgsql-port` settled it there. Changing the column to `timestamp` would unwind all four of those and the comments that explain them. Changing the translations touches none of them.
- **The `timestamp` shape is the older one and was never finished.** `PostgreSQLTime.InternalNativeDomainName` returned `datetime` - not a PostgreSQL type at all, so such a column could not be created - until commit `4eeba941` (December 2009) changed it to `time` as part of mapping D4's date and time types onto PostgreSQL's own. That commit did not touch `SystemCatalog.d4`, which still holds the translations written for the `1900-01-01` timestamp representation it replaced. The `// TODO: Support time type` in `FindScalarType` is from the same unfinished change.
- **It is the direction every other type on this device went.** `Date` is `date`, `DateTime` is `timestamp`, `Guid` is `uuid`, and the sibling ticket `bug-pgsql-device-boolean-column-is-an-integer` recommends `boolean` for `Boolean` on the same reasoning. A `Time` that is secretly a timestamp would be the one exception.
- **No column type moves, so no deployment's tables move and no golden moves.** `tests/goldens/devices/PGSQL/Table.AllTypes.sql` keeps `"Clock" time not null`. The other shape would require an `alter table ... type timestamp` per column in every existing schema, which is the cost the `Money` fix on this device has just finished imposing on deployments once.
- **The catalog-rebuild cost the fix ticket worried about is already paid by this release.** An operator map is written once, when the device is first registered, and kept under the device's `DAE.Registered` tag (`Schema.Device.Register` runs `InternalRegister` only when the flag is clear), so a corrected translation reaches an existing catalog only through a catalog rebuild. This release already requires one: the catalog store moved from SQL Server Compact to SQLite and does not convert a `.sdf`, and `bug-device-current-time-comes-from-the-database-clock` has already landed a migration note saying in so many words that a device's operator maps are catalog data and the new behaviour arrives with a rebuild. Reuse that wording.

**And the open sub-question has an answer in the engine's own catalog.** `src/engine/DAE/Schema/SystemCatalog.d4` line 445 declares `operator TimePart(const AValue : DateTime) : Time`, so `System.TimePart(System.DateTime)` is a `Time`-valued operator and its translation must produce a PostgreSQL `time`.

## What is actually broken, measured

Measured 2026-12-09 against PostgreSQL 16.2, in two ways: the generated SQL run directly against a `time` column, and the same expressions run end to end through the engine over a live PostgreSQL device (the `dataphor d4 eval --in-process` route, with `D4ToSQL` for the generated text). Three distinct failure modes, which matters because only the first is visible to the device-coverage corpus.

**Fails outright on the server.**

| D4 | Generated SQL | What PostgreSQL says |
|---|---|---|
| `Clock = Time(11, 2, 1)` | `"Clock" = DAE_DateTimeSelector(1900, 1, 1, 11, 2, 1)` | `42883: operator does not exist: time without time zone = timestamp without time zone` |
| `Clock - Clock` | `(extract(epoch from (("Clock")::timestamp - ("Clock")::timestamp)) * 10000000)` | `cannot cast type time without time zone to timestamp without time zone` |
| `Clock - Span` | `(("Clock")::timestamp + ...)` | the same cast error |
| `WriteHour(Clock, Hour)` | `DAE_DTWriteHour("Clock", "Hour")` | `function dae_dtwritehour(time without time zone, integer) does not exist` |

**Returns the wrong answer with no error, which is worse.** `ReadAsString(Clock)` and `ToString(Clock)` both translate to `substr(({0})::varchar, 12)`. On a `timestamp` that skipped the date and left the time; on a `time` the whole value is only eight characters, so `substr(..., 12)` is **the empty string**. Confirmed through the engine: `LiveTimes add { ReadAsString(Clock) S }` yields an empty `S` for a column holding `14:30:45`.

**Returns a timestamp where a `Time` is wanted, and gets away with it by luck.** `Time.AsString`, `Time.WriteAsString`, `ToTime(String)`, `Time.Ticks`, `Time.WriteTicks` and `TimePart(DateTime)` all produce a timestamp on `1900-01-01`. Each works today *only* because the value is read straight back into the engine, where `PostgreSQLTime.ToScalar` accepts a `DateTime` and throws the date part away. The moment such an expression is compared on the server rather than returned - put it in a `where`, a join or a key lookup - it is the first failure mode again.

Unchanged and verified correct on a `time` column, so leave them alone: `ReadHour`, `ReadMinute` and `ReadSecond` (`date_part('h'/'m'/'s', ...)` works on `time`, and `'m'` really does mean minute there), `ReadTicks`, `iAddition(Time, TimeSpan)`, `Max`/`Min(Time, Time)`, the `iCompare`/`iEqual`/`iLess`/`iGreater` family, `IsSpecial(Time)` and the `Min`/`Max` aggregates.

## The fifteen registrations, with the replacement for each

Every replacement below was run against PostgreSQL 16.2 over a real `time` column and returned the right value. Line numbers are in `libraries/PGSQLDevice/Source/SystemCatalog.d4` at the time of writing; the braces in that file are doubled because the script goes through `String.Format`, so a translation string is written `{{0}}` and reaches the catalog as `{0}`.

| Line | Operator | Replacement translation string |
|---|---|---|
| 143 | `System.Time(Integer, Integer)` | `make_time({{0}}, {{1}}, 0)` |
| 144 | `System.Time(Integer, Integer, Integer)` | `make_time({{0}}, {{1}}, {{2}})` |
| 148 | `System.Time.AsString(String)` | `({{0}})::time` |
| 149 | `System.Time.ReadAsString(Time)` | `to_char({{0}}, 'FMHH12:MI:SS AM')` |
| 150 | `System.Time.WriteAsString(Time, String)` | `({{1}})::time` |
| 151 | `System.Time.Ticks(Long)` | `('00:00:00'::time + ((({{0}} / 10000000) % 86400) \|\| ' s')::interval)` |
| 153 | `System.Time.WriteTicks(Time, Long)` | the same with `{{1}}` |
| 169 | `System.iSubtraction(Time, Time)` | `(extract(epoch from (({{0}}) - ({{1}}))) * 10000000)` - the two `::timestamp` casts removed and nothing else |
| 171 | `System.iSubtraction(Time, TimeSpan)` | the existing string with the `::timestamp` cast removed |
| 274 | `System.ToTime(String)` | `({{0}})::time` |
| 628 | `System.ToString(Time)` | `to_char({{0}}, 'FMHH12:MI:SS AM')` |
| 689 | `System.Time.WriteHour(Time, Integer)` | `(({{0}}) + (({{1}} - date_part('h', {{0}})) \|\| ' h')::interval)` |
| 690 | `System.Time.WriteMinute(Time, Integer)` | the same with `'m'` |
| 691 | `System.Time.WriteSecond(Time, Integer)` | the same with `'s'` |
| 712 | `System.TimePart(DateTime)` | `(({{0}})::time)` |

Four of those - the three `Write*` accessors and `TimePart` - are registered today as `class "SQLDevice.SQLCallOperator"` with an `OperatorName` attribute naming a `DAE_` support function, and become plain `Storage.TranslationString` registrations instead. **Which is why `SystemCatalog.sql` does not change at all, and must not.** The fix ticket expected four SQL functions to need `time`-returning variants. They do not, and giving `DAE_DTTimePart` a `time` return type would be a **startup-breaking** change: `EnsureOperators` runs the whole script in one transaction every time the device starts, and PostgreSQL refuses `create or replace function` when the return type differs - *cannot change return type of existing function* - so the device would fail to start against every database it had ever run against before. Measured. `DAE_DTWriteHour`, `DAE_DTWriteMinute` and `DAE_DTWriteSecond` stay as they are and go on serving `System.DateTime`; `DAE_DTTimePart` becomes unused by the device and stays in the script, because a deployment's view may call it.

Two notes on the choices. `make_time` is PostgreSQL's own three-argument constructor, present since 9.4 and so well below this device's documented floor of 14; the alternative, assembling a string and casting it, is more portable to a PostgreSQL-compatible server but exposed to that server's date style. And `to_char({0}, 'FMHH12:MI:SS AM')` rather than the obvious `({0})::varchar` because **the engine renders a `Time` in twelve-hour form with AM or PM** - `Time(11,1,1).ReadAsString` is `11:01:01 AM`, `Time(0,0,0)` is `12:00:00 AM`, `Time(12,0,0)` is `12:00:00 PM`, `Time(14,30,45)` is `2:30:45 PM` - and a pushed-down operator has to give the same answer as the engine. `to_char` with that format reproduces all five of those exactly, measured. This is the same reasoning the `ToString(Money)` map on this device already carries in a comment beside it, and the same reasoning behind the SQL Server device's hand-built `ToString(Time)`.

## The second arm: a `time` column a device did not create

`ShouldIncludeColumn` and `FindScalarType` in `PostgreSQLDevice.cs` both exclude `time`, and the comment at each site says in as many words that it is excluded *until this ticket settles what a `Time` column on this device means*. This ticket settles it, so the exclusion goes: add `time` and `time without time zone` to `ShouldIncludeColumn`, uncomment the `time` arm of `FindScalarType`, and rewrite both comments - the paragraph about the three excluded spellings should keep only the two time-zone-aware ones, whose reason (D4 has no time-zone-aware type) is unaffected. `time with time zone` and `timestamp with time zone` stay excluded.

Two test cases move with it, both in `DeviceColumnTypeMappingTests` and both needing no server: `ColumnTypeCase.Excluded("time without time zone")` becomes `ColumnTypeCase.Mapped("time without time zone", "System.Time")`, and the remark above the PostgreSQL case list that points at this ticket has to be rewritten. The SQL Server list already has `ColumnTypeCase.Mapped("time", "System.Time")` - that device adopts a T-SQL `time` column as a D4 `Time` and gets away with declaring the column `datetime`, because T-SQL converts between the two implicitly. PostgreSQL does not, which is the whole of this defect.

## The reproduction, and what it does and does not prove

Against a live server the fixture `LivePGSQLDeviceTest` is the reproduction and the ticket says so: `KnownFailureFamilies` holds exactly one entry, this ticket's, matching `operator does not exist: time without time zone <> timestamp without time zone`. Measured on PostgreSQL 16.2, the 1,180-case device-coverage corpus reports **eight** failed cases and every one of them carries that message, so this is the last recorded failure family on this device. **A correct fix therefore makes `TheDeviceCoverageCorpusRunsAgainstTheServer` fail**, on the `Assert.Fail` that fires when the script runs to the end with no families left - which is the entry this ticket drains, and converting that case is part of the work, not an accident.

Three things to know before trusting a green run.

**The corpus is not a sufficient oracle here.** Of the fifteen maps, only the selector comparison is in those eight reported cases. The corpus does carry a case for every one of the others, and they are not in the roll-up - and at least one of them is demonstrably wrong today: the shape of the `System.Time.ReadAsString` case, reproduced by hand through a live device, compares `false` against its own stored expectation because the device returns the empty string. Why those cases do not reach the roll-up is owned by `debt-the-device-corpus-loses-the-results-before-its-first-failure`, which is in `fix/` and is about exactly this - the corpus writes each outcome into a table inside the transaction a device failure rolls back. Do not read "the corpus passes" as "the fifteen maps are right". Verify them directly, with the route below.

**Verify the maps one at a time, through the engine, against a real server.** This is how the before-picture in this ticket was measured and it costs about a minute. `initdb` a throwaway trust-authentication cluster from the installed PostgreSQL 16 binaries at `C:\Program Files\PostgreSQL\16` on a spare port (Docker does not answer on this machine); copy `artifacts/layout/debug/Libraries` to a scratch folder and point `dataphor d4 run --in-process --library-directory <copy> --instance-directory <scratch>` at it; `SetLibrary('PGSQLDevice')` **before** creating the device, or its type maps cannot reference `SQLDevice.MSSQLBinary` and the start fails; `CreateDeviceUser('Admin', '<device>', 'postgres', '')` after creating it; then create a table with `Time`, `DateTime`, `TimeSpan`, `String` and `Integer` columns, insert one row, and `d4 eval` each expression. `D4ToSQL('<device>', '<query>')` gives the generated text without a server at all. Record the after-picture in the handoff in the same shape as the table above.

**Do not edit an expected value in the corpus.** If a Time case newly reports a disagreement once the maps are right - the rendered-string cases and the `Time` arithmetic cases are the candidates, the latter because `time + interval` wraps at midnight in PostgreSQL - that is a finding to write up, with its own ticket if it is a real defect, not a number to change. There is no reference runtime; those assertions are the record.

## Documentation this changes

Four places state the defect as a live limitation and have to stop.

- `docs/users-guide/dataphor-service.md`, under *What still fails and what is not yet proved*: the `Time` columns bullet and the sentence above it that counts eight failed cases, and the reconciliation paragraph further down that says a `time` column does not reconcile and why. The section also carries a *One family that used to be in this list has gone* paragraph from the current-time fix - the same shape for this one.
- `docs/architecture/devices.md`: the PostgreSQL paragraph names this as the one open representation decision on the device and contrasts it with the settled `Money` one. It becomes settled too, in the same two-sentence shape. The page is under its 1,500-word cap; run `python tools/docs-size-check/check_size.py` after editing it.
- `docs/migration-notes/devices-and-connections.md`: two existing entries tell an application to avoid `Time` columns on a PostgreSQL device - the *ships again* entry and the Npgsql entry, whose `Time` columns paragraph states the mismatch outright. Both need correcting, and the change needs an entry of its own: what an application can now do that it could not, that the corrected maps arrive with a catalog rebuild (reuse the `DAE.Registered` wording from the current-time entry on the same page), that no column type and no data moves, and that a `Time` value already stored in such a column is already correct and becomes comparable. The `Look for` cell should name the literal strings an application would contain - `Time`, `TimePart`, `ToTime`, `ReadAsString`, `make_time` - or the `nothing literal` form with how to tell instead.
- `docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md`: the entry about the four newly recognised column types ends by saying `time without time zone` columns are still left out and why. The reconciliation arm changes that, and belongs as an entry on this page rather than on the parent, beside its precedent. Run `python tools/docs-migration-notes/check_notes.py` afterwards.

## A test that pays for itself

The live fixture proves the selector against a real server and nothing proves the other fourteen maps in CI, where no PostgreSQL server is guaranteed. One case in the shared offline corpus closes that: `DeviceTranslationGoldenTests` compiles a D4 expression to device SQL with no server at all, its `AllTypes` table already has `Clock : Time`, `Stamp : DateTime`, `Note : String` and `ID : Integer`, and a case there pins the generated text for **both** SQL devices. Add one query case covering the maps a restriction does not reach - something of the shape `AllTypes add { ReadHour(Clock) H, ReadAsString(Clock) S, WriteHour(Clock, ID) W, TimePart(Stamp) T, ToTime(Note) V }` - and one restriction case for the selector. Generating it writes a SQL Server golden too: read that one before committing it, because it is the first time this device's `Time` translations have been pinned anywhere.

Nothing else. No test for the two switch arms of the reconciliation half beyond the two `DeviceColumnTypeMappingTests` cases that already exist for it, and no new C# case for anything the corpus or a golden covers.

## Neighbours

Three tickets sit in `fix/` on adjacent lines and none claims this one's sites; no `prereq:` is set, because they are independent and serialising them would only delay.

- `bug-pgsql-device-boolean-column-is-an-integer` edits the `System.Boolean` registration at the top of the same `alter device` block in `SystemCatalog.d4`, and the same two switch statements and the same test file for its own reconciliation arm. It is the same question about a different type and the fix ticket for each points at the other. Whichever lands second rebases; neither should touch the other's registration.
- `bug-pgsql-device-truncates-a-text-column-on-read` edits an `SQLDevice.SQLText` translation string in the same file and may add a known-failure family to the same fixture.
- `debt-the-device-corpus-loses-the-results-before-its-first-failure` is why this ticket cannot trust a green corpus run, as above. It will make the roll-up a complete list; until it lands, measure by hand.

## TODO

- Change the fifteen translation strings in `libraries/PGSQLDevice/Source/SystemCatalog.d4` to the replacements in the table above. Leave `SystemCatalog.sql` untouched, and leave the three `DAE_DTWrite*` functions and `DAE_DTTimePart` in it.
- Put a short comment above the `System.Time` block saying what the type is and is not - that the column is `time`, that the maps are therefore written for `time`, and that the `1900-01-01` timestamp shape some of them used to carry belongs to a representation this device abandoned in 2009 - so the next reader does not reintroduce one.
- Add `time` and `time without time zone` to `ShouldIncludeColumn` and uncomment the `time` arm of `FindScalarType` in `PostgreSQLDevice.cs`, and rewrite both deliberately-absent comments so that only the two time-zone-aware spellings remain excluded.
- Turn `ColumnTypeCase.Excluded("time without time zone")` into `ColumnTypeCase.Mapped("time without time zone", "System.Time")` in `DeviceColumnTypeMappingTests`, and rewrite the remark that defers to this ticket.
- Add the two translation cases to `DeviceTranslationGoldenTests`, generate the goldens for both devices with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1`, and read the SQL Server one before committing it.
- Build, then start a throwaway PostgreSQL cluster and measure each of the fifteen maps through the engine, as described above. Record the after-picture in the handoff beside this ticket's before-picture.
- Run the corpus against that cluster. With no failure family left, convert `TheDeviceCoverageCorpusRunsAgainstTheServer`: `KnownFailureFamilies` becomes empty and the case asserts that the script runs to the end, with the warning path and the "record what it does now here" message replaced by whatever the fixture should say when a family comes *back*. Keep the shape honest - the fixture's value is that it fails loudly either way.
- If the corpus reports a case it did not report before, diagnose it and write it up. Do not change an expected value in the corpus script, and do not skip or loosen a case.
- Update the four documentation places listed above, then run `python tools/docs-size-check/check_size.py` and `python tools/docs-migration-notes/check_notes.py`.
- Targeted tests only: `LivePGSQLDeviceTest`, `PGSQLDeviceTranslationGoldenTests`, `MSSQLDeviceTranslationGoldenTests` and `DeviceColumnTypeMappingTests` by name with `--filter`. Name the filters used in the handoff. The wider run is review's.
