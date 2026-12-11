description: Asking a SQL Server database for a time of day as text gives an answer no application would expect: an afternoon time comes back as a date in 1900 with the seconds missing, and any time in the midnight hour comes back with the hour written as 0 instead of 12. The stored values are correct; only the text read back from the database is wrong, and the same engine expressions evaluated outside the database give the right text.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, tests/goldens/devices/MSSQL/Query.Extend.Time.sql, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs
repro: verified
difficulty: medium
----
<!-- resume-note -->
RESUME: A prior agent run on this ticket did not complete.
  Prior run: 2026-12-10T07:49:53.332Z (agent: claude)
  Log file: C:\Projects\DataphorModernized\modernization\tickets\.logs\bug-mssql-device-time-renders-as-wrong-text.fix.2026-12-10T07-49-53-332Z.log
Read the log to see what was done. Resume where it left off.
If the prior run hit a timeout or repeated error, be cautious not to rush into the same situation.
<!-- /resume-note -->
Three operator maps in `libraries/MSSQLDevice/Source/SystemCatalog.d4` render a date or a time as text, and all three disagree with what the Dataphor engine gives for the same expression. They were found while reviewing `bug-pgsql-device-time-is-timestamp`, which corrected the PostgreSQL device's half of the same subject; the SQL Server device's half was recorded there as something to expect and never filed. All three are at one site - the device's operator map - and share one root cause shape, which is why this is one ticket with three arms.

The engine is the specification here: a D4 `Time` is a .NET `DateTime` whose date part is ignored, the `AsString` read accessor renders it with `DateTime.ToString("T")` (`src/engine/DAE/Runtime.Instructions/NativeAccessorNodes.cs`, `TimeAsStringReadAccessorNode`), and `System.ToString` for a `DateTime` renders `ToString("G")` (`DateTimeAsStringReadAccessorNode`). In the process culture the suite runs in, `"T"` is `h:mm:ss tt` and `"G"` is `M/d/yyyy h:mm:ss tt`. So an application gets one answer when an expression is evaluated in the engine and a different one when the same expression is pushed into a SQL Server device - and which happens depends only on whether the expression sat over a device table.

## Arm one: a time read as text comes back as a date in 1900, without its seconds

`System.Time.ReadAsString(System.Time)` is translated to `Convert(varchar, {0})`. The SQL Server device represents a D4 `Time` as a `datetime` on 1900-01-01 (its `System.Time` selectors build one with `DateAdd(ss, ..., cast(0 as DateTime))`), and `Convert` with no style argument uses T-SQL's default `Mon dd yyyy hh:miAM` form. Measured on SQL Server 2016 LocalDB:

```
select Convert(varchar, Convert(DateTime,'14:30:45'))   -->  Jan  1 1900  2:30PM
```

where the engine gives `2:30:45 PM`. Three things are wrong at once: a date the value does not have, no seconds, and no space before the meridiem. `tests/goldens/devices/MSSQL/Query.Extend.Time.sql` pins this translation as it stands today, so that golden is where a fix for this arm shows up.

## Arm two: a time in the midnight hour renders its hour as 0 on a twelve-hour clock

`System.ToString(System.Time)` is hand-built from `DatePart` calls rather than a `Convert`, and its hour arm is `case when DatePart(hh, {0}) > 12 then DatePart(hh, {0}) - 12 else DatePart(hh, {0}) end`. For an hour of 0 that falls to the `else` branch and renders `0`, so a value anywhere in the midnight hour comes back as `0:00:45 AM` where the engine gives `12:00:45 AM`. Measured on the same server: `DatePart(hh, Convert(DateTime,'00:00:45'))` is `0`, and the arm has no case for it. The meridiem arm is separately correct (`< 12` then `AM`), so only the hour digit is wrong.

A twelve-hour clock has no hour 0: the correct arm maps 0 to 12, 1 through 12 to themselves, and 13 through 23 to hour minus 12.

## Arm three: the same hour arm, in the `DateTime` map

`System.ToString(System.DateTime)`, one line above arm two in the same file, is the same hand-built expression with a date in front of it and carries the identical `> 12` hour arm. So a `DateTime` in the midnight hour renders `3/4/2026 0:00:45 AM` where the engine gives `3/4/2026 12:00:45 AM`. This arm was found by reading rather than measured against a server; the expression is the same arithmetic as arm two, which was measured.

## What a fix has to settle, and what it does not

There is an open question, owned by `tickets/blocked/device-pushdown-comparison-and-order-semantics`, about whether a *conversion* pushed into a database server is promised to give the engine's answer at all - its own conversion arm records a PostgreSQL `Money.AsString` that renders the display form where the engine renders the canonical one. Whoever takes this ticket should read that one, because it is the general question. But none of the three outputs above is a defensible alternative rendering under either answer to it: a time of day does not carry a date, a time rendered to the second does not drop its seconds, and a twelve-hour clock does not show hour 0. So this ticket does not wait on that decision.

Two constraints to respect.

- **The maps are catalog data.** A device's operator maps are written once, when the device is first registered, and kept under the device's `DAE.Registered` tag, so a catalog built before a change keeps the old translation. Changing one needs an entry under `docs/migration-notes/` saying so, in the same commit; `bug-pgsql-device-time-is-timestamp`'s entry on `docs/migration-notes/devices-and-connections.md` is the pattern, including its `Look for` cell and its note that a catalog rebuild is what picks the change up.
- **Do not edit the device-coverage corpus's expected values.** The corpus's own stored expectation for `System.Time.ReadAsString` is a twenty-four-hour form that disagrees with the engine on every device, the in-memory one included; `bug-pgsql-device-operator-coverage-failures` records that, and settling what the corpus ought to expect is not this ticket's job. The corpus's operator checks *do* run against a SQL Server device now - `debt-the-device-corpus-loses-the-results-before-its-first-failure` corrected the applicability query that had matched none of them - and `LiveDeviceTest` records the four checks that fail on these three maps (ids 120, 146, 148 and 798, measured 10 December 2026) as a known-failure family naming this ticket. Read those as corroboration rather than as the reproduction: whichever of the corpus and the engine is right about the text, none of the three outputs above is defensible under either answer, and the reproduction below is what to work from.

## Reproduction

A golden case covers all three arms without a server: `tests/goldens/devices/MSSQL/Query.Extend.Time.sql` already pins arm one, and the `Query.Extend.Time` case in `tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs` is where a `ToString(Clock)` and a `ToString(Stamp)` column would be added to reach arms two and three. The text a server actually returns needs a live SQL Server (`DATAPHOR_TEST_MSSQL`), and the three measurements above were taken by running the generated expressions directly with `sqlcmd` against `(localdb)\MSSQLLocalDB`, which is the cheapest route.
