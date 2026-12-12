description: The last of the recorded SQL Server checks that still fail for a reason of their own - subtracting two far-apart dates overflows in the database - and then a final count of the whole set, so the recorded list of expected failures says what is actually true and who owns each one.
prereq: bug-mssql-device-comparetext-does-not-ignore-case
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/goldens/devices/MSSQL/Query.Extend.Time.sql
difficulty: medium
repro: verified
----
This is the last of the five tickets the fix stage of this slug split into, and it has two jobs: one remaining translation defect, and the reconciliation of the whole set.

## Arm one: subtracting two DateTimes overflows in the database

`libraries/MSSQLDevice/Source/SystemCatalog.d4` line 193 maps `System.iSubtraction(System.DateTime, System.DateTime)` to `cast(DateDiff(s, {{1}}, {{0}}) as bigint) * 10000000`. The `cast` is applied to `DateDiff`'s **result**, and `DateDiff` returns an `int`, so the overflow happens before the cast can help: a span over about 68 years is more seconds than an `int` holds.

Device-coverage check 590 has two such rows - `DateTime(2099,10,3) - DateTime(1901,10,3)` is 72,319 days and `DateTime(2063,4,4) - DateTime(1969,7,9)` is 34,237 - and records SQL Server's own complaint: *The datediff function resulted in an overflow. The number of dateparts separating two date/time instances is too large. Try to use datediff with a less precise datepart.*

Measured 2026-12-11 against SQL Server 2016 LocalDB, comparing the subtraction over a device table with the same subtraction over literals:

| rows | the device | the engine |
|---|---|---|
| `DateTime(2003,10,31) - DateTime(2003,10,30)` | `864000000000` ticks | `864000000000` ticks |
| `DateTime(2099,10,3) - DateTime(1901,10,3)` | raises | `6248361600000000000` ticks |

**Two things measured so that neither is re-investigated.** The whole-second granularity of that map is *not* a defect: a D4 `DateTime` selected from a tick count carrying a fraction of a second comes back truncated to the whole second in the engine too (measured: `DateTime.Ticks(632031984305000000).Ticks` is `632031984300000000`), so `DateDiff(s, …) * 10000000` loses nothing D4 keeps. And the row that overflows reported *Unable to open cursor.* rather than the `datediff` message when it was measured by hand, which is the defect `1-bug-a-failed-device-query-breaks-the-next-statement` fixes showing its cost - the corpus saw the real message only because its statement has a different shape.

**Two routes, and the version floor is already decided.** `DateDiff_big(s, {{1}}, {{0}}) * 10000000` is the direct fix; `DATEDIFF_BIG` arrived in SQL Server 2016, and the supported minimum is SQL Server 2022 (plan decisions D15 and Q12), so that is allowed by a decision already taken. The caution is the one the comment above `System.ToString(System.DateTime)` (around line 645) records: these maps are registered outside the script's own version branches, so a map using 2016-era T-SQL stops the device working against a server below that, which the project does not promise but which a deployment may have. The version-independent alternative is to compute from whole days and the remainder - there is a commented-out attempt at line 195 that was reaching for this. Either is acceptable; say which you took and why.

## Arm two: reconcile the roll-up with what is actually true

By the time this ticket runs, four tickets have changed the device and the engine's cursor handling. The last measurement of the whole set was made in the fix stage on 2026-12-11 and is now out of date in every direction. What this arm owes:

- **One clean measurement of the corpus**, on a database emptied at the start, recorded in `LiveDeviceTest`'s own remarks the way the 2026-12-10 measurement is: how many checks apply, of each kind, how many pass and how many fail. The fix stage's baseline to compare against: **962 apply (210 `Type`, 752 `Operator`), 709 pass, 253 fail**, with 29 test tables left in the database.
- **`LiveDeviceTest.KnownFailureFamilies` rewritten to the measured truth.** Every family in it must name the ticket that owns it, and a family that is fixed must be removed rather than left matching nothing - the whole point of that list is that a family which disappears, or a new one that arrives, fails the run instead of being absorbed.
- **A statement of what is left and why**, in the handoff and in the fixture's remarks. The roll-up will not reach zero and must not be made to: the residue is owned elsewhere, as the table below records.

## Where every failure went

The fix stage re-measured all 253 failures of the 2026-12-11 run and placed each one. Of the 253, **198 were the engine's cursor defect** - 125 checks whose own statement was destroyed by it and 73 that failed only because an earlier check had left its table in the database - and those belong to `1-bug-a-failed-device-query-breaks-the-next-statement`. The other 55 are these, by `DeviceCase.ID` as the corpus holds it today (read `DeviceCase` for `ID`, `Name` and `Sequence`; the `/*<n>ID, */` comments have drifted):

| checks | owner |
|---|---|
| 614, 718, 719, 720, 721, 198, and the suffix half of 199 | `2-bug-mssql-device-counts-bytes-where-d4-counts-characters` |
| 227 | `3-bug-mssql-device-renders-values-as-text-the-engine-does-not` |
| 590 | **this ticket** |
| 146, 148, 170, 431, 509, 552, 558, 559, 560, 561, 724, 725, 770, 772, 773, 798, 922, 923, 931, 932, 945, 946, 949, 950 | `tickets/blocked/device-corpus-expectations-the-engine-contradicts`, arm one - the device and the engine agree and the recorded expectation disagrees with both |
| 71, 100, 366, 371, 568, 611, 612, 918, 955, 1001, 1003, 1182 | the same ticket, arm two - the check's own text cannot compile or names something that is not there |
| 224, 225, 368, 388, 391, 751, 752, 761, 762, and the case half of 199 | `tickets/blocked/device-pushdown-comparison-and-order-semantics` |
| 70 | `tickets/backlog/feat-let-a-sql-device-key-a-binary-column` |

Three checks **pass** on this device and should start failing once ticket 3 lands, which is correct rather than a regression: 717 (`NameFromGuid`) and 996 (`ToString(Money)`), whose recorded expectations agree with the wrong map rather than with the engine, and nothing else. Record them against `device-corpus-expectations-the-engine-contradicts`, which carries the ruling on both.

**Ticket 3 has landed, and it was three checks rather than two.** Measured 2026-12-12 against SQL Server 2016 LocalDB after it: 717, 996 and also **988** (`ToString(Boolean)`, whose expectation records `True` and `False` where the engine answers the lower-case D4 keywords) fail, and 227 (`Guid.ReadValue`) passes. All four moves are already applied to `LiveDeviceTest.KnownFailureFamilies`, with the three failures pointed at that blocked ticket, so this ticket's arm two inherits a list that is current: **63 failures, the families naming 43 and the 20 of the table above left**. A fourth check of the same kind is coming and is not done: 994 (`ToString(Decimal)`) passes today against an answer the engine contradicts, and `tickets/fix/bug-sql-devices-render-a-decimal-with-trailing-zeros` owns correcting the map that makes it so - if that lands before this ticket, expect 994 in the list too.

And one check's verdict is a reminder not to generalise between the two devices: `Avg(Integer)` (57, 58, 250) is an arm-one entry of that blocked ticket because it fails on PostgreSQL, and it **passes** on SQL Server. The expectation question is the same; the symptom is not.

## TODO

- Correct the `System.iSubtraction(System.DateTime, System.DateTime)` map (line 193). Measure the two rows of the table above before and after.
- Regenerate any golden the map changes - `tests/goldens/devices/MSSQL/Query.Extend.Time.sql` is the likely one (`DATAPHOR_UPDATE_DEVICE_GOLDENS=1` rewrites the files and fails the run anyway) - and read the new file to confirm it says what you intended.
- Add a case to `LiveDeviceTest` comparing `iSubtraction(DateTime,DateTime)` over a device table with the same subtraction over literals, with a span over 68 years in it. Read the expectation from the engine at run time, the way `EveryRenderingMapReturnsTheTextTheEngineReturns` does, so the case needs no ruling on any recorded expectation.
- Add a migration note: a subtraction of two far-apart DateTimes on a SQL Server device used to raise and now answers. `Look for` has nothing literal for the operator itself - say how to tell instead. Run `python tools/docs-migration-notes/check_notes.py` after.
- Run the corpus once on an emptied database and record the counts.
- Rewrite `LiveDeviceTest.KnownFailureFamilies` against that run: one entry per family that really remains, each naming its owner from the table above, and nothing left matching nothing. Replace the 2026-12-10 measurement in the fixture's remarks with the new one, and cut the paragraphs about the cascade, which will no longer be true.
- Say in the handoff what the final count is, which families remain, and which of them are waiting on a ruling rather than on work.
- Targeted tests: `LiveDeviceTest`, `MSSQLDeviceTranslationGoldenTests`, `DeviceTranslationGoldenTests`, by `--filter`. Name the filters in the handoff.
