description: The SQL Server database adapter could not subtract two dates more than about sixty-eight years apart - the database refused the query outright - and that is fixed; the list of test checks this adapter is still expected to fail has also been re-measured, and every one of them now names the ticket that owns it.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/DeviceCoverageCorpus.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/MSSQL/Query.Extend.Time.sql, tests/goldens/devices/PGSQL/Query.Extend.Time.sql, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, docs/migrating-to-4.0.md, docs/modernization-plan/known-defects.md, tools/docs-migration-notes/README.md, AGENTS.md
repro: verified
----
The last of the five tickets the SQL Server operator arm was split into. Landed in `ticket(implement): bug-mssql-device-operator-coverage-failures`; this page adds the review pass.

## What landed

**Arm one - the subtraction map.** `System.iSubtraction(System.DateTime, System.DateTime)` in `libraries/MSSQLDevice/Source/SystemCatalog.d4` was `cast(DateDiff(s, {1}, {0}) as bigint) * 10000000`. The cast reached `DateDiff`'s *result*, and `DateDiff` itself returns an `int`, so a span over about 68 years is more seconds than it can hold and SQL Server answered *The datediff function resulted in an overflow* rather than a value - the whole query failed, so no application ever got a wrong number out of it. It is whole days plus the seconds inside the last day now:

```
(cast(DateDiff(dd, {1}, {0}) as bigint) * cast(864000000000 as bigint)
  + cast(DateDiff(s, DateAdd(dd, DateDiff(dd, {1}, {0}), {1}), {0}) as bigint) * 10000000)
```

`DateDiff(dd, ...)` counts date boundaries rather than elapsed days, so the remainder is measured from the right operand shifted by that many whole days - which lands on the left operand's own date, leaving a difference of two times of day that is under a day in absolute value and so cannot overflow either. `DateDiff_big` was weighed and declined: these maps are registered outside the script's version branches, which is the reason the note above `System.ToString(System.DateTime)` already gives for declining `FORMAT`, and the form taken is right on every version rather than right only from SQL Server 2016 on. The map's own comment carries the measurements and the declined alternative.

**Arm two - the roll-up, re-measured and fully re-attributed.** `LiveDeviceTest.KnownFailureFamilies` is rewritten: 21 families, covering all 62 remaining corpus failures, each failure attributed exactly once, and **not one of them a wrong translation any longer**. Nothing names this ticket or `test-pre-3-1-scripts-policy` any more; 49 of the 62 wait on one of two blocked rulings and the other 13 have a work ticket each.

## Measured

Reproduced independently in this review on 2026-12-12 against SQL Server 2016 LocalDB (13.0.4001.0, collation `SQL_Latin1_General_CP1_CI_AS`), from the fixture itself, on a database the fixture empties at the start of the run:

| | implement stage | this review |
|---|---|---|
| checks that apply | 962 (210 Type, 752 Operator) | 962 (210 Type, 752 Operator) |
| recorded a result | 962 | 962 |
| pass | 900 | **900** |
| fail | 62 (5 Type, 57 Operator) | **62 (5 Type, 57 Operator)** |

Where the 62 sit:

| Checks | Owner | Waiting on |
|---|---|---|
| 27 | `tickets/blocked/device-corpus-expectations-the-engine-contradicts`, arm one | a ruling: the device and the engine agree, the recorded expectation disagrees with both |
| 12 | the same ticket, arm two | a ruling: the check's own text cannot compile or names a table or operator that is not there |
| 10 | `tickets/blocked/device-pushdown-comparison-and-order-semantics` | a ruling: what a comparison or an ordering pushed into a database owes the engine |
| 12 | `tickets/backlog/bug-a-doomed-sql-server-transaction-goes-unnoticed` | work |
| 1 | `tickets/backlog/feat-let-a-sql-device-key-a-binary-column` | work |

## Tests

- `LiveDeviceTest.TheDeviceSubtractsTwoFarApartDateTimes` - the reproduction. Five pairs over a device table, each compared with the engine's answer for the same two values read at run time, so the case needs no ruling on corpus check 590's own recorded expectation.
- `DeviceTranslationGoldenTests` case `Query.Extend.Time`, new `DS` column, both devices' goldens regenerated - that the device really does push the subtraction into the server, and the exact SQL it pushes. No golden covered this operator before.
- `LiveDeviceTest.TheDeviceCoverageCorpusRunsAgainstTheServer` - the 21 rewritten families.

## Review findings

Read the implement diff first with fresh eyes, then the handoff. Everything below was read in the code and, where it says measured, run.

**Verified rather than taken on trust.** Four claims the handoff asked the reviewer to lean on hardest, and what checking them showed.

- **The reproduction reproduces.** The old translation string was restored in place, the solution rebuilt, and the case run: `TheDeviceSubtractsTwoFarApartDateTimes` fails, on exactly rows 2 and 3, with *the device raised "Runtime error: Exceptions occurred while executing SQL command."* for both far-apart pairs and nothing for the other three rows. `MSSQLDeviceTranslationGoldenTests.EveryGeneratedStatementMatchesItsGolden` fails on the same build, which is the other half of the pair the fixture's remarks claim: the golden pins that the subtraction is pushed down at all, and the live case pins that what is pushed answers what the engine answers. The file was then restored byte for byte (MD5 compared) and rebuilt.
- **The attribution of all 62 failures is exact, including the 19 the handoff flagged as inherited from the fix stage's table rather than re-measured.** Each of the 62 failure blocks of the measured roll-up was matched against all 21 family patterns: **every failure is matched by exactly one family, every family matches at least one failure, and the check ids each family's comment names are exactly the ids that family matches** - 12, 14, 3, 1, 2, 4, 1, 1, 1, 2, 2, 1, 1, 2, 1, 1, 2, 6, 2, 2 and 1, summing to 62. So the breadth of the two widest patterns (`Invalid numeric value`, `Conversion failed when converting`) costs nothing today: neither reaches another failure. The 19 checks' *semantic* owner still rests on the fix stage's measurement; what this review adds is that the pattern-to-id mapping behind it is right.
- **Both blocked tickets really do claim what the fixture points at them.** All 39 checks the fixture attributes to `device-corpus-expectations-the-engine-contradicts` are named in that ticket's body or its appended sections - checked check by check, not by slug.
- **Check 463 is absent from the family list for a good reason, not a gap.** It is in that blocked ticket's arm two, so its absence from a complete attribution looked wrong; it is absent because `bug-a-decimal-literal-with-an-exponent-fails-to-compile` landed on 2026-12-11, the engine compiles `1e18d` now, and the check runs and passes. Recorded in the blocked ticket so the next reader does not have to re-derive it.

**Fixed in this pass (minor).**

- **`DeviceCoverageCorpus.AssertTheRecordedFailureFamilies` still claimed what the handoff says was corrected.** The implement stage corrected one of the three copies of "a family that is fixed, *or a new one in place of a recorded one*, is reported rather than absorbed" - the code only checks that each recorded pattern matches, so a brand-new failure is reported in the warning and asserted nowhere. The shared helper's own summary and `LivePGSQLDeviceTest`'s both still carried it; both now say which half is guaranteed and point at the paragraph that says why the rest is deliberately not asserted. Correcting the prose rather than adding the assertion is the implement stage's call and stands: the same remarks record a measured reason not to pin the count or the completeness to one server, and CI runs at most SQL Server 2019.
- **`AGENTS.md`'s historical figure for the 2026-12-10 run contradicted every other record of it, and is settleable.** It said "254 ... and 172 of those were one cascade", against 253 and 198 in the fixture, in this ticket and in `tickets/complete/bug-a-failed-device-query-breaks-the-next-statement.md`. The handoff left it alone as un-re-measurable; it does not need re-measuring. 962 applicable less 709 passing is 253, and the cascade's own three components as that ticket records them - 113 *Unable to open cursor.*, 12 *Object reference not set to an instance of an object.* and 73 colliding on a leftover table - sum to 198. The 254/172 pair came from `debt-the-device-corpus-loses-the-results-before-its-first-failure`'s own earlier run of the same day; the 253/198 pair was reproduced case for case in that ticket's review. `AGENTS.md` now carries the reproduced pair with the arithmetic that supports it.
- **The `nothing literal` figure the implement stage re-measured into `docs/migrating-to-4.0.md` matched neither candidate measurement.** It said "twenty-five entries on fourteen pages ... measured with the checker's own parser". Run through `check_notes.py`'s own parser the count is **22 cells on 12 pages**; the `grep` command the page tells its reader to run returns **26 hits on 15 pages**. The 25/14 pair is the grep's hits over the fourteen pages the list happened to name, and the list was short by one page - `devices-and-connections.md`, whose entry uses the phrase in its prose while its `Look for` cell names error codes. The page now states the grep's figure, because the grep is what it tells the reader to run, names that page, and explains the four-hit difference: three cells name some terms and say `nothing literal` for what is left over, one is prose. `tools/docs-migration-notes/README.md`'s parenthetical saying the grep runs "two higher" than the script was stale for the same reason and now says why the two differ, with both figures (22 and 28, pages plus index) and the date.

**Recorded as a tripwire rather than filed.**

- **Whether a corrected device operator map owes a row in the known-defects register is unsettled, and the asymmetry is now visible where a reader meets it.** The five tickets of this arm and their PostgreSQL siblings each recorded their correction as a migration-notes entry and took no `K` row, while K51 - a PostgreSQL column-type read accessor that truncated a value - took one, and the review of `bug-a-failed-device-query-breaks-the-next-statement` ruled that an *engine* defect found during the port gets a row. Not filed: three earlier reviews of this same arm reached the same conclusion, and adding one row here would leave four of the five missing, so this is one decision to make once rather than a row the next such ticket owes. A `NOTE:` at the top of `docs/modernization-plan/known-defects.md` now says that, so the next reviewer reads it instead of re-discovering it.

**Checked and judged sound, with the reason, rather than filed.**

- **The arithmetic of the new map.** `DateDiff(dd, b, a)` is the difference of the two date parts, so the shifted right operand lands on the left operand's date and the remainder is a difference of two times of day; the sum is the exact tick difference at whole-second granularity. The bound in the comment holds: the widest span a T-SQL `datetime` can carry, 1753-01-01 to 9999-12-31, is about 3.01 million days and 2.6e18 ticks against a `bigint`'s 9.2e18. Nothing in the file shares the overflow class - the only other `DateDiff` maps are `MonthsBetween` and `YearsBetween`, whose results cannot overflow an `int`, and `iSubtraction(Time, Time)` counts milliseconds inside a day.
- **The whole-second granularity.** The comment's claim that D4 keeps no finer is borne out in the engine: every `DateTime`, `Date` and `Time` selector in `src/engine/DAE/Runtime.Instructions/DateTimeNodes.cs` returns `new DateTime(ticks - (ticks % TimeSpan.TicksPerSecond))`, and this device's own `DateTime.ReadTicks` map is built from `datepart` seconds, so the device is whole-second on both sides. Unchanged from the old map either way.
- **The fifth copy of the drop-table format string.** The new case follows the fixture's established shape - a `<X>TableName` constant, an `<X>TableCreation()` builder and the drop inline in a `finally` - which four cases already use. Extracting a one-line helper across five call sites of a 1,400-line fixture buys less than it churns, and the ticket was right to read like its neighbours.
- **The new case's table does not outlive a failure.** The drop is in a `finally` and the creation is outside the `try`, matching the fixture's other cases; the deliberate old-map run above left no table behind.
- **`AssertTheRecordedFailureFamilies` not asserting the count.** Already argued at the site and in the fixture's remarks, with a measured reason (collation- and version-dependence, and CI below the supported floor). A reviewer who wants the assertion would be making a different call, not correcting an oversight, and it would be its own ticket.
- **The new map's comment is 29 lines for one line of code.** Within this file's idiom rather than over it: the `ToString(Time)` and `ToString(Money)` notes a few hundred lines down run the same length for the same reason, and every paragraph of this one says something the string cannot - the defect, why the shape, the declined alternative and why, the granularity, and the tripwire.
- **File sizes.** `LiveDeviceTest.cs` is 1,402 lines (`wc -l`) against its PostgreSQL sibling's 1,983, and this ticket added about 120 net. No size-debt claim.
- **Scope.** Adding the `DS` column rather than only regenerating a golden, which the handoff flags as the one place the ticket went past its instructions, was the right call and is now demonstrated: no golden covered this operator, and on the old-map build the golden is what fails alongside the live case.

**Filed.** Nothing. Every finding was either fixed here or is already owned by a ticket on the board; nothing in the diff needed a new one.

**Not re-run after the fixes.** The fixes above are XML doc comments and Markdown only, so the build is what covers them; `dotnet build Dataphor.slnx` is clean at 0 errors after each of them.

## Commands run

All in the foreground with output streamed, with `DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI'`:

```
dotnet build Dataphor.slnx                                                     # 0 errors
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~MSSQLVersionMatrixTest|FullyQualifiedName~MSSQLStoreContractTests|FullyQualifiedName~MSSQLTextParameterTest" --logger "console;verbosity=normal"
python tools/docs-migration-notes/check_notes.py                               # 317 entries on 30 pages, 0 errors
python tools/docs-size-check/check_size.py                                     # 56 files, 0 over the limit
```

One ring wider than the implement stage's set and run once: its own fixtures plus the other fixtures over the same device and the connection class it shares with the catalog store - **53 tests, 52 passed, 1 skipped, 2 m 36 s**. The skip is the corpus case, which reports its roll-up as an NUnit warning that the console prints as `Skipped`; that is the pass. Then the two deliberate old-map runs described above (one case, then the SQL Server goldens), each a few seconds. No PostgreSQL server is configured here, so `LivePGSQLDeviceTest` reported itself ignored; the PostgreSQL device was not changed and its golden was regenerated by the implement stage.

**No pre-existing failure was met.** Nothing was written to `tickets/.pre-existing-error.md`.

## Where the records are

- **Migration note** on `docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md`, `Look for` in the `nothing literal` form because the operator is `-` between two `DateTime` expressions.
- **Tripwire** at the map in `libraries/MSSQLDevice/Source/SystemCatalog.d4`: each operand is written into the SQL three times where the old map wrote it once, so an operand that is a function call is evaluated three times per row; what to do if that ever shows up as slow, and that it would be a change to how a translation string is substituted rather than to this string.
- **Tripwire** at the top of `docs/modernization-plan/known-defects.md`: the unsettled question of whether a corrected device operator map owes a row there.
- **Appended to `tickets/blocked/device-corpus-expectations-the-engine-contradicts`**: that the SQL Server arm is finished and that ticket now owns 39 of its 62 remaining failures, the verification behind that number, and three corrections to its own text - check 463 has left arm two because the engine defect behind it landed, check 1003's data is `"1,2,14"` rather than `"1,2,3"`, and which of its counts are the PostgreSQL-only figures.
- **`AGENTS.md`**'s `LiveDeviceTest` paragraph: eight extra cases rather than seven (9 in the fixture), 62 failures, where all 62 sit, and the corrected 2026-12-10 figures.

## One thing a human may still want to settle

`tickets/fix/bug-sql-devices-render-a-decimal-with-trailing-zeros` will make corpus check 994 (`ToString(Decimal)`) fail where it passes today, against an answer the engine contradicts. When it lands, the family list needs one more entry pointed at `device-corpus-expectations-the-engine-contradicts`, and that ticket's arm one becomes 28 checks. Both the fixture's remarks and the blocked ticket say so at the place a reader will meet it; nothing here is blocked on it.
