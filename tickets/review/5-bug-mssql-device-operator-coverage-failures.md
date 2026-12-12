description: The SQL Server database adapter could not subtract two dates more than about sixty-eight years apart - the database refused the query outright - and that is fixed; the list of test checks this adapter is still expected to fail has also been re-measured and now says who owns every one of them.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/MSSQL/Query.Extend.Time.sql, tests/goldens/devices/PGSQL/Query.Extend.Time.sql, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, tools/docs-migration-notes/pages.tsv, docs/migrating-to-4.0.md, AGENTS.md
----
The last of the five tickets the SQL Server operator arm was split into. Both arms are done: the subtraction map is corrected and the whole device-coverage roll-up is re-measured and re-attributed. **The headline for the reviewer: 62 corpus checks still fail on this device, every one of them is attributed to a named ticket, and not one of them is a wrong translation any longer.**

## Arm one: the subtraction map

`libraries/MSSQLDevice/Source/SystemCatalog.d4`, the `System.iSubtraction(System.DateTime, System.DateTime)` map. It was `cast(DateDiff(s, {1}, {0}) as bigint) * 10000000`; the cast reached `DateDiff`'s *result*, and `DateDiff` itself returns an `int`, so any span over about 68 years is more seconds than it can hold and SQL Server answered *The datediff function resulted in an overflow* rather than a value. It is now whole days plus the seconds inside the last day:

```
(cast(DateDiff(dd, {1}, {0}) as bigint) * cast(864000000000 as bigint)
  + cast(DateDiff(s, DateAdd(dd, DateDiff(dd, {1}, {0}), {1}), {0}) as bigint) * 10000000)
```

`DateDiff(dd, ...)` counts date boundaries rather than elapsed days, so the remainder is measured from the right operand *shifted by that many whole days* - which lands on the left operand's own date, leaving a difference of two times of day that is under a day in absolute value and so cannot overflow either.

**Measured 2026-12-12 against SQL Server 2016 LocalDB**, through the real device (`dataphor d4 run --in-process` over a copied library folder, before and after, each with its own instance directory and a database created from empty), comparing the subtraction over a device table with the same subtraction over literals, which the engine answers:

| Pair | device, before | device, after | engine |
|---|---|---|---|
| `DateTime(2003,10,31) - DateTime(2003,10,30)` | `864000000000` | `864000000000` | `864000000000` |
| `DateTime(2099,10,3) - DateTime(1901,10,3)` | **raised** | `62483616000000000` | `62483616000000000` |
| `DateTime(2063,4,4) - DateTime(1969,7,9)` | **raised** | `29580768000000000` | `29580768000000000` |
| `DateTime(2003,10,30,23,0,0) - DateTime(2003,10,31,1,0,0)` | `-72000000000` | `-72000000000` | `-72000000000` |
| `DateTime(2004,2,4,11,1,1) - DateTime(2004,2,4,11,1,1)` | `0` | `0` | `0` |

**The route taken, and why the other one was declined.** The ticket offered `DateDiff_big` or a version-independent form and said to state which. The version-independent form was taken. `DateDiff_big(s, {1}, {0}) * 10000000` was measured in T-SQL against the same seven pairs - the five above plus both ends of the `datetime` range, `9999-12-31 23:59:59` minus `1753-01-01` and the reverse - and gives this form's answer for every one of them, so the choice is not about correctness. It is declined because the file's own precedent settles it: the note above `System.ToString(System.DateTime)`, written two days ago, declines T-SQL's `FORMAT` for exactly this reason - these maps are registered outside the script's version branches, so a map using newer T-SQL fails at run time on an older server rather than at registration. The supported floor is SQL Server 2022 (plan decisions D15 and Q12, both checked), so `DateDiff_big` would be *allowed*; what it would cost is taking this operator from "right under 68 years" to "never right" on a server below 2016, where the form taken is right everywhere. Taking it would also have contradicted a decision recorded in the same file for the same reason.

Two things measured so they are not re-investigated. Every pair the old map could answer at all, the new one answers identically - checked in T-SQL over seven more pairs including fractional seconds, both signs, and a span just under 68 years - so this corrects the overflow and changes nothing else. And the whole-second granularity is not a defect: `DateTime.Ticks(632031984305000000).Ticks` is `632031984300000000` in the engine (measured, not taken from the ticket), so `* 10000000` loses nothing D4 keeps.

**One figure in the implement ticket was wrong and nothing was built on it.** It recorded the engine's answer for the 198-year pair as `6248361600000000000`; the measured value is `62483616000000000`, two zeros fewer (72,319 days x 86,400 s x 10^7 ticks). The ticket's day counts were right.

## Arm two: the roll-up, re-measured and fully re-attributed

**Measured 2026-12-12 against SQL Server 2016 LocalDB, on a database the fixture empties at the start of the run: 962 checks apply (210 `Type`, 752 `Operator`), 962 recorded a result, 900 pass, 62 fail (5 `Type`, 57 `Operator`), in 1 m 52 s.** Afterwards the database holds only the corpus library's own five tables and not one of the test tables the checks create. The previous measurement was 63 failures; check 590 is the one that moved, which is arm one.

The arithmetic from the 253 of 2026-12-10, now in the fixture's remarks: of the 253, 198 were the cursor defect, 186 of which pass now and 12 of which turned out to be a defect of their own; of the 55 that were not, 8 were the device's (6 character-counting maps, the `Guid` read accessor, and this ticket's subtraction); and 3 started failing in exchange, each on its own recorded expectation. 253 - 186 - 8 + 3 = 62.

**`LiveDeviceTest.KnownFailureFamilies` is rewritten: 21 families, and all 62 failures are attributed exactly once.** Verified mechanically against the measured roll-up - every pattern matches, no check is matched by two families, no check is left out, and no family matches nothing. What the rewrite changed:

- **Nothing names this ticket any more.** Two families did (the 14 `failed to throw on` checks and the 3 `ReadAsString` ones); both are `device-corpus-expectations-the-engine-contradicts`, which is what that blocked ticket asks for in its own *If nothing is decided* section.
- **`test-pre-3-1-scripts-policy` is gone as an owner.** It covered the engine's coverage *scripts*; checks 366 and 371 are rows of the *device* corpus, which that decision explicitly does not cover - the blocked ticket says so in its first paragraph.
- **Eight new families** cover the 19 checks nothing named before: `DayOfWeek` (170), the two outer joins (431, 552), the four `iShiftRight` (558-561), and six families of arm-two text defects (71 and 1182, 100, 568, 611 and 612, 918, 955, 1001 and 1003).
- **One new pushdown family** for 199 and 751, whose wording differs from the collation family's that already caught 752.
- Every family comment now names its check ids, because the corpus's generated ids drift from the `/*<n>ID, */` comments and a reader needs the mapping from the message.

**What is left, and which part of it is work.** 49 of the 62 wait on a ruling, not on code:

| Checks | Owner | Waiting on |
|---|---|---|
| 27 | `tickets/blocked/device-corpus-expectations-the-engine-contradicts`, arm one | a ruling: the device and the engine agree, the recorded expectation disagrees with both |
| 12 | the same ticket, arm two | a ruling: the check's own text cannot compile or names a table or operator that is not there |
| 10 | `tickets/blocked/device-pushdown-comparison-and-order-semantics` | a ruling: what a comparison or an ordering pushed into a database owes the engine |
| 12 | `tickets/backlog/bug-a-doomed-sql-server-transaction-goes-unnoticed` | work |
| 1 | `tickets/backlog/feat-let-a-sql-device-key-a-binary-column` | work |

## What to test, and how it was tested

| Test | What it verifies |
|---|---|
| `LiveDeviceTest.TheDeviceSubtractsTwoFarApartDateTimes` (new) | the reproduction of arm one. Five pairs over a device table - a whole day, the two far-apart pairs of check 590, a negative span whose times of day straddle a date boundary (so the whole-day part and the remainder have opposite signs), and two equal values - each compared with the engine's answer for the same two values read at run time, so the case needs no ruling on check 590's own recorded expectation. It fails on rows 2 and 3 without the map change. |
| `DeviceTranslationGoldenTests` case `Query.Extend.Time`, new `DS` column (both devices' goldens regenerated) | that the device really does push the subtraction into the server, and the exact SQL it pushes. **No golden covered this operator at all** - the ticket expected `Query.Extend.Time.sql` to be the one that changed, and the measurement is that `grep -rl DateDiff tests/goldens/` found nothing - so the column was added rather than only regenerated. Without it the live case above would pass against a device that had quietly stopped translating the subtraction, which is the hazard the same file records twice ("the pair is the guard rather than either half"). The right operand is a literal because `AllTypes` has only one `DateTime` column, which also puts the `DateTime` selector's own map into the recorded SQL. |
| `LiveDeviceTest.TheDeviceCoverageCorpusRunsAgainstTheServer` (rewritten families) | that each of the 21 recorded families still happens. Run twice end to end with the rewritten list. |

**Commands run** (all in the foreground, output streamed; `DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI'`):

```
dotnet build Dataphor.slnx                                                     # 0 errors
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~DeviceTranslationGoldenTests" --logger "console;verbosity=normal"
DATAPHOR_UPDATE_DEVICE_GOLDENS=1 dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests"
python tools/docs-migration-notes/check_notes.py                               # 317 entries on 30 pages, 0 errors
python tools/docs-size-check/check_size.py                                     # 56 files, 0 over the limit
```

The targeted run is **23 tests, all passing, 2 m 22 s** - the nine `LiveDeviceTest` cases and both devices' seven golden cases. The corpus case reports its roll-up as an NUnit warning, which the console prints as `Skipped`; that is the pass. The golden-update run fails by design after writing, and the regenerated files were read: the SQL Server `DS` column carries the new three-term expression and the PostgreSQL one carries its own unchanged `extract(epoch from ...)` map. No PostgreSQL server was configured here, so `LivePGSQLDeviceTest` was not run; the PostgreSQL device was not changed.

**No pre-existing failure was met.** Nothing was written to `tickets/.pre-existing-error.md`.

## Documentation

- **Migration note** on `docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md`, with its `pages.tsv` line. `Look for` takes the `nothing literal` form, because the operator is `-` between two `DateTime` expressions and there is no string to search for; it names what to go on instead and notes that a site that met this knows it as a query that failed with the `datediff` message rather than as a wrong answer.
- **`docs/migrating-to-4.0.md`'s list of `nothing literal` pages** extended, which the notes index's maintenance rule requires of any new entry of that form. Three pages were already missing from it (`d4-language.md`, `column-types-a-device-adopts.md` and, now, this one), and its count was stale, so it was re-measured with the checker's own parser: **25 such entries on 14 pages, 2026-12-12**, against the "twenty entries on eleven pages, 2026-12-09" it carried.
- **`AGENTS.md`**'s `LiveDeviceTest` paragraph: 63 failures to 62, seven extra cases to eight (9 in the fixture), and the attribution sentence replaced with where all 62 sit.

## Where tripwires were parked

- **`libraries/MSSQLDevice/Source/SystemCatalog.d4`, at the map** - a `NOTE:` recording that each operand is now written into the SQL three times where the old map wrote it once, so an operand that is a *function call* is called three times per row; a column costs nothing extra. The goldens' `DS` column shows it, the right operand there being the `DateTime` selector's own scalar function. The note says what the fix would be if it ever shows up as slow (emit the operands once into a derived table or a cross apply), and that it would be a change to how a translation string is substituted rather than to this string.

Nothing else was parked, and no accepted-tradeoff `NOTE:` was found at any site this ticket touches.

## What the reviewer should look at hardest

- **The attribution of the 19 previously unnamed checks is the implement ticket's own table, not a fresh check-by-check measurement.** The fix stage measured all 253 failures on 2026-12-11 and placed each one; this stage verified that every family pattern matches exactly the ids that table names, that nothing is double-counted and that nothing is left over - but it did not independently re-ask the engine for each of those 19. If any single row of that table is wrong, the family comment inherits the error.
- **`DeviceCoverageCorpus.AssertTheRecordedFailureFamilies` does not assert what the fixture used to claim it does.** The remark said a family that disappears *or a new one that arrives* fails the run; the code only checks that each recorded pattern matches the roll-up, so a brand-new failure is reported in the warning and asserted nowhere. The prose was corrected rather than the code, because the same remark records a measured reason not to assert the count or the completeness of the attribution - the set is collation- and version-dependent, and CI runs at most SQL Server 2019. A reviewer who wants the assertion added instead would be making a different call, not correcting an oversight, and it should be its own ticket.
- **`AGENTS.md` still carries a historical figure that disagrees with the fixture.** Its sentence says the 2026-12-10 run was "254 ... and 172 of those were one cascade"; the fixture, this ticket and `tickets/complete/bug-a-failed-device-query-breaks-the-next-statement.md` all say 253 and 198, and 962 - 709 = 253 supports that pair. It was left alone because that run cannot be re-measured now; someone who knows which figure is right should settle it.
- **A fourth expectation failure of the same kind is coming and is deliberately absent from the family list.** Check 994 (`ToString(Decimal)`) passes today against an answer the engine contradicts, and `tickets/fix/bug-sql-devices-render-a-decimal-with-trailing-zeros` owns correcting the map that makes it so. When that lands, 994 starts failing and the family list needs one more entry pointed at `device-corpus-expectations-the-engine-contradicts`; the fixture's remarks say so at the place a reader will meet it.
- **Whether adding the golden column was in scope.** The ticket's TODO said to regenerate the golden the map changes; none existed, so a corpus case was added. That regenerates both devices' `Query.Extend.Time.sql`, which is a wider diff than "regenerate" implies, and it is the one place this ticket went past its instructions.
