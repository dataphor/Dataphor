description: Dataphor's "current date and time" is documented to be the Dataphor server's clock, held still for the length of a transaction, but when the expression is handed down to a SQL Server or PostgreSQL database it becomes that database's clock instead - so a timestamp Dataphor has just stored never compares equal to "now".
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/SystemCatalog.d4, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLOperators.cs, libraries/SQLDevice/Source/SQLDevice.cs, src/engine/DAE/Runtime.Instructions/DateTimeNodes.cs, docs/reference/system-library/operators/System.DateTime.md, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs
repro: verified
----
## What D4 promises

`DateTime()`, `Date()` and `Time()` with no arguments are the engine's current-time operators, and the published reference says exactly what they mean (`docs/reference/system-library/operators/System.DateTime.md`):

> Note that when the `DateTime` operator is invoked within a transaction, it will return the date and time of the start time of the outermost transaction. This allows the `DateTime` operator to have the *repeatable* characteristic, although it is still non-deterministic.
>
> Note also that the `DateTime` operator invoked with no arguments will always return the server date and time, regardless of whether the invocation occurs server-side, or in a client-side context.

The engine implements that: `DateTimeNode` (`src/engine/DAE/Runtime.Instructions/DateTimeNodes.cs`) returns the outermost transaction's start time, truncated to the whole second, and `DateNode` and `TimeNode` do the same for their parts. `ActualDateTime()` is the operator that reads the clock afresh each time, and it is declared `DAE.IsRepeatable = "False"` so that it cannot be used where a repeatable value is needed. So inside one transaction, `DateTime()` is a constant - which is what lets an application store it in a row and then find the row again by it.

## What a device does instead

Both SQL devices register an operator map that replaces the engine's value with the database server's clock:

| Where | Operator | Translated to |
|---|---|---|
| `libraries/MSSQLDevice/Source/SystemCatalog.d4`, line 538 | `System.DateTime()` | `GetDate()` |
| the same file, line 539 | `System.Date()` | `cast(floor(cast(GetDate() as decimal(28,8))) as DateTime)` |
| the same file, line 153 | `System.Time()` | `cast(cast(GetDate() as decimal(28,8)) - floor(cast(GetDate() as decimal(28,8))) as DateTime)` - two separate clock readings in one expression |
| `libraries/PGSQLDevice/Source/SystemCatalog.d4`, line 517 | `System.DateTime()` | `(now()::timestamp)` |
| the same file, line 518 | `System.Date()` | `(now()::date)` |
| the same file, line 119 | `System.Time()` | `DAE_DTTimePart(now()::timestamp)` |

Wherever an expression containing one of these is pushed into a device - a `where` clause, a key lookup, a comparison with a value read from a device table - the value is no longer the Dataphor server's transaction start time. It is a different clock, read at a different moment, at the database's own resolution and in the database's own time zone; and it is not repeatable, so two occurrences in one statement can differ.

**The difference is enough to break an equality on the same machine, with one clock.** Measured on `modernization` at 4dada84f on 2026-12-08 against SQL Server 2016 LocalDB, through a SQL Server device holding a `System.DateTime` column. One statement stores `DateTime()` in the table and then compares the stored value with `DateTime()` twice - once in a form the device translates, once through a local variable so that the engine evaluates it:

```
in-device=false in-engine=true stored=639323398840000000 now=639323398840000000
```

The two tick counts are identical - the stored value *is* the engine's `DateTime()` - and the comparison the device answers is still false, because `GetDate()` carries the milliseconds that the engine's whole-second value does not. A time zone or a second machine is not needed; a millisecond is enough.

The same thing on PostgreSQL was captured as SQL by `device-pgsql-port` (2026-11-26, recorded on `bug-mssql-device-live-coverage-failures`), where the server logged the pushed-down comparison:

```sql
select case when ((select "T3"."DateTime1" from "ListDateTimeTestTable" as "T3" where ...) <> (now()::timestamp)) then 1 else 0 end ...
```

In the device-coverage corpus this is case `System.DateTime`/sequence 100, which fails on every run of a SQL Server device (measured four times here: `Device Case 133 failed: System.DateTime current time values were not retrieved properly.`) and, together with its `System.Date` sibling, on every run against PostgreSQL. The corpus case is sound: it stores `DateTime()` and asserts the stored value still equals `DateTime()`, which is precisely the repeatability the reference promises, and the identical case against the in-memory device passes (measured: `stored` and a second call both `12/8/2026 3:13:20 PM`, `equal=true`).

The `System.Date` case does not fail on this SQL Server because the device's `Date()` gives the database server's *date*, which is the same day as the engine's - until a run straddles midnight or the database sits in another time zone, which is what made it fail against PostgreSQL in a container at UTC with the measuring machine at UTC-7. So that one is a latent instance of the same defect rather than a second defect.

The corpus's `System.Time` case is recorded with `Enabled` false, so nothing exercises the `Time()` translation at all.

## What is not wrong

Two things the earlier ticket raised and that measurement has now ruled out.

**It is not precision loss in the column.** The SQL Server device's `System.DateTime` mapping truncates every value it reads to whole seconds by design (recorded on `feat-mssql-datetime2-column-mapping`), and the engine's `DateTime()` is already whole seconds, so this value round-trips through a `datetime` column exactly - measured: stored and read-back tick counts equal, and the row in SQL Server reads `2026-12-08 15:15:41.000`. Whether `datetime` is the right column type for a D4 `DateTime` in general is that backlog ticket's question, not this one's.

**It is not an engine defect.** `DateTime()` evaluated in the engine is repeatable and second-truncated, exactly as documented.

## The fix

Stop translating these three operators, in both devices: delete the three `System.DateTime()`, `System.Date()` and `System.Time()` entries from each device's `SystemCatalog.d4`. The engine's value then reaches the database as a parameter, with the pushdown intact, because `SQLDevice.Translate` already does that for an unsupported operator that is functional, repeatable and context-literal (`libraries/SQLDevice/Source/SQLDevice.cs`, the branch around line 1780): it compiles and evaluates the expression in the engine and substitutes the value. All three operators qualify - nilary, so context-literal, and `DateTime()` is repeatable by declaration. `ActualDateTime()` and its siblings are `DAE.IsRepeatable = "False"` and are mapped by neither device, so they keep stopping the pushdown, which is correct for an operator whose value changes on each evaluation.

Confirm that is what happens rather than assuming it: after the change, the pushed-down comparison must still be pushed down (a parameter, not a `GetDate()`), and the corpus case must pass. If a device turns out not to parameterize it and the restriction stops being pushed down at all, that is a correctness-for-speed trade a `NOTE:` at the site should record; say so in the handoff either way.

Nothing in `tests/goldens/devices/` mentions `GetDate` or `now()`, so the translation goldens do not move.

**This is visible to a deployment in two ways, and both belong in the migration notes.** A device's operator maps are catalog data, written when the device starts, so an existing catalog keeps the old maps until it is rebuilt - the same property `bug-pgsql-device-time-is-timestamp` records for its own translation strings. And an application that today gets the database server's clock from `DateTime()` inside a pushed-down expression will get the Dataphor server's transaction start time instead; where the two machines' clocks or time zones differ, that is a changed answer - a correct one, but changed.

`MSSQLToday` in `libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLOperators.cs` translates something to `Round(GetDate(), 0, 1)` and is registered by nothing (checked 2026-12-08: the name appears nowhere but its own declaration). It is the same mistake in dead code; delete it in this ticket rather than leaving the next reader to wonder.

## One shared line with another open ticket

`bug-pgsql-device-time-is-timestamp` lists `System.Time()`'s PostgreSQL translation as one of eleven translations it has to reconcile with the column type it picks for a D4 `Time`. That ticket owns the question of what a `Time` column is on PostgreSQL; this one owns the question of whose clock a current-time operator means. If this ticket lands first, that entry is simply gone and that ticket has ten; if the other lands first, the entry it rewrites still has to be deleted here. Whichever order, do not re-add a map for `System.Time()`.

## TODO

- Reproduce on a SQL Server (`sqllocaldb start MSSQLLocalDB` is enough) - one statement that creates a table with a `DateTime` column on a SQL Server device, inserts `DateTime()`, and compares the stored value with `DateTime()` both through the device and through a local variable - and record the two answers before changing anything.
- Delete the `System.DateTime()`, `System.Date()` and `System.Time()` operator maps from `libraries/MSSQLDevice/Source/SystemCatalog.d4` and from `libraries/PGSQLDevice/Source/SystemCatalog.d4`.
- Delete the unregistered `MSSQLToday` operator class.
- Confirm against a live server that the engine's value is now passed as a parameter and the expression is still pushed into the device; if it is not, record what happens instead at the site.
- Add the reproduction as a case in `tests/DAE.Server.Tests/LiveDeviceTest.cs` and its PostgreSQL sibling `LivePGSQLDeviceTest.cs` - store `DateTime()` through the device and assert the stored value equals `DateTime()` in a form the device translates - beside the byte-array cases those fixtures already carry. They are gated on `DATAPHOR_TEST_MSSQL` and `DATAPHOR_TEST_PGSQL`, so a run with no server skips them.
- The device-coverage corpus's own cases (`System.DateTime`/100 and `System.Date`/100) will pass after this; they are reached only once `test-pre-3-1-scripts-policy` rules on the one broken statement of `TestMSSQLDevice.d4`, so do not change that script here. Say in the handoff that those two cases are expected to pass once it is reachable.
- Repoint the known-failure record that names the ticket this one was split out of: the `KnownFailureFamilies` entry for `current time values were not retrieved properly` in `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`, and the remark in `tests/DAE.Server.Tests/LiveDeviceTest.cs`. This family is expected to be gone entirely after the fix, so follow whatever that fixture does with a family that no longer appears (its remarks say what, and the `Binary` entry beside it is the worked example of a family that went away).
- Add the migration-note entry on the page under `docs/migration-notes/` that owns device behaviour, naming both consequences - the catalog rebuild and the changed clock - with a `Look for` cell naming what an application would contain (`DateTime()`, `Date()` or `Time()` in an expression over a table in a SQL Server or PostgreSQL device), then run `python tools/docs-migration-notes/check_notes.py`.
- Build, then run the two live device fixtures by name with `--filter` plus the device translation goldens; name the filters in the handoff.
