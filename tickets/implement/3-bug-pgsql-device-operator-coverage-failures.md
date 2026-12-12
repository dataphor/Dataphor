description: Comparing two pieces of text while ignoring their capitalisation gives the wrong answer when the comparison is handed to a PostgreSQL database. This is also the ticket that finishes the first pass of operator checks against that database, and records which of the remaining failures belongs to whom.
prereq: bug-pgsql-device-renders-dates-and-amounts-as-wrong-text, bug-pgsql-device-guid-maps-treat-a-uuid-as-text
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/SystemCatalog.d4, libraries/MSSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Globalization.d4
difficulty: medium
repro: verified
----
## The defect this ticket fixes

D4 has two text comparisons. `iCompare` and its relatives are ordinal and case-sensitive; `CompareText` is ordinal **ignoring case**. `tests/libraries/TestFramework.Coverage.Scripts/Documents/Globalization.d4` states that rule in as many words and pins it on the engine (`CompareText('COOP', 'coop') = 0`).

The PostgreSQL device maps `System.CompareText(System.String, System.String)` onto `SQLDevice.SQLCompare` - the plain comparison, which the database answers with its own collation (`libraries/PGSQLDevice/Source/SystemCatalog.d4` line 619). So a `CompareText` the device evaluates does not ignore case. Measured 2026-12-11 against PostgreSQL 16.2, over a table on the device:

| Expression | Device | Engine | Corpus check 101 expects |
|---|---|---|---|
| `CompareText("Alphora", "ALPHORA")` | `-1` | `0` | `0` |
| `CompareText("Dataphor", "Alphora")` | `1` | `3` | `1` |
| `CompareText("Alphora", "Dataphor")` | `-1` | `-1` | `-1` |

The first row is the defect: the device answers that two spellings differing only in case are different text, where D4 says they are the same. Correcting it means the comparison the device pushes has to be case-insensitive - the obvious shape is a comparison of `lower()` of both sides, which costs an index unless a deployment has a matching expression index, so measure rather than assume, and say in the handoff what the generated SQL became.

The second row is worth reading before you start, because it decides what "fixed" means. The device returns the sign; the engine returns the difference between the two strings as `String.Compare` computes it (`3`); the corpus records the sign. So a corrected device map that keeps `SQLCompare`'s sign-normalised shape satisfies every row of check 101 and the check flips to passing, while still disagreeing with the engine about the magnitude. That disagreement is the engine's and the corpus's to settle, not this device's - record it in the handoff and leave both alone. Changing the engine's `CompareText` to return a sign is out of scope and would contradict a recorded expectation.

**The SQL Server device has the identical map** (`libraries/MSSQLDevice/Source/SystemCatalog.d4` line 608, and again for `IString` at line 720). Its operator checks have never run, so nothing there is measured, and `tickets/fix/bug-mssql-device-operator-coverage-failures` owns its triage; an arm has been added there naming this map. Do not change it from here without measuring it against a real SQL Server - its collation is case-insensitive by default, which means the same map is wrong there in the opposite direction and may look right on a casual test.

## The record this ticket closes

This slug began as the triage of 66 failing operator checks found when the device-coverage corpus's operator arm first ran against a PostgreSQL device. All 66 were re-measured on 2026-12-11 against PostgreSQL 16.2 at commit `07b16ee5`, each against **what the engine answers for the same expression** rather than against the corpus's recorded expectation alone, which is what the original triage could not do. The run is reproducible with `DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest.TheDeviceCoverageCorpusRunsAgainstTheServer" --logger "console;verbosity=detailed"` against a scratch cluster: 936 applicable checks, 763 passing, 173 failing (3 Type, 170 Operator), of which 104 are the *No transaction in progress for this process* cascade of `bug-a-nested-transaction-is-not-reflected-at-the-database` and 66 are the set below.

The headline of the re-measurement is that **34 of the 66 are not device defects at all**: in 22 of them the device returns exactly what the engine returns and the corpus's recorded expectation disagrees with both, and in 12 the check's own text cannot compile or names something that is not there. Only 10 checks are a wrong translation, and 22 more are the unsettled question of whether a device owes the engine's answer.

| Owner | Checks | Count |
|---|---|---|
| `bug-pgsql-device-renders-dates-and-amounts-as-wrong-text` | 120, 146, 148, 709, 990, 991 | 6 |
| `bug-pgsql-device-guid-maps-treat-a-uuid-as-text` | 227, 717, 993 | 3 |
| this ticket (`CompareText`) | 101 | 1 |
| `device-pushdown-comparison-and-order-semantics` (blocked) - a value outside a D4 type's range that the database accepts | 231, 462, 587, 866-869, 875-878, 888-891, 895-898 | 19 |
| `device-pushdown-comparison-and-order-semantics` (blocked) - a comparison or an order answered by the database's collation | 388, 423, 659 | 3 |
| `device-corpus-expectations-the-engine-contradicts` (blocked) - the device agrees with the engine and the recorded expectation disagrees with both | 57, 58, 170, 250, 431, 509, 552, 558-561, 724, 725, 770, 772, 773, 798, 922, 923, 931, 932, 996 | 22 |
| `device-corpus-expectations-the-engine-contradicts` (blocked) - the check's own text cannot compile or names what is not there | 71, 100, 366, 371, 463, 568, 611, 612, 918, 1001, 1003, 1182 | 12 |

Checks 146 and 148 appear in the first row because the device's text is wrong against the engine, and their *expectations* are in the last two rows' category as well: they are two sequences of one operator expecting two different forms, so neither can pass. The blocked ticket carries them.

Two findings from the re-measurement that are not in that table and that the next reader needs:

**The corpus's `NegativeTest` cannot see a refusal that happens when a row is read.** It runs `Execute('<table expression>;')`, and a bare table expression statement is compiled and never iterated - measured: `Execute('P1 add { ToByte(I) B };')` raises nothing where `Execute('var LX := P1 add { ToByte(I) B };')` raises *Value was either too large or too small for an unsigned byte*. So a check of that shape only ever catches an error raised at compile time or by the server when the statement is opened, which is why the whole range-check family reports "failed to throw" against a device that does in fact refuse the value the moment a row reaches the engine. Any future reading of a "failed to throw" result has to account for that, and it is one reason the range family is the blocked ticket's question rather than a translation to correct.

**`Max(String)` and `Min(String)` in the engine ignore case, where every other D4 String comparison does not.** `StringMinAggregationNode` and `StringMaxAggregationNode` in `src/engine/DAE/Runtime.Instructions/AggregateNodes.cs` compare with `StringComparison.OrdinalIgnoreCase` (introduced in the 2009 upstream commit `b6d4917c`, so it is not a port regression), while `'dataphor' > 'Dataphor'` is true. Measured: `Max` and `Min` over the two values `'Dataphor'` and `'dataphor'` both return `'Dataphor'`. The corpus's check 659 records the case-insensitive behaviour, so by this repository's rule - the behaviour of the working system is the specification - it stays. A `NOTE:` has been added at that site so the next reader does not "correct" it, and the fact is an arm of the pushdown ticket, because it means no collation choice lets a device reproduce D4's `Max(String)`.

## TODO

- Correct `System.CompareText(System.String, System.String)` in `libraries/PGSQLDevice/Source/SystemCatalog.d4` so the comparison the device pushes ignores case, measuring the generated SQL and its answer for each of check 101's five rows against a live cluster. Leave the SQL Server map alone.
- Say in a comment at that site what the two D4 text comparisons are and which one this map serves, so the next reader does not fold it back into the `iCompare` block beside it.
- Add a case to `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs` comparing the device's `CompareText` answer with the engine's for a pair differing only in case - one behaviour, one case. The magnitude disagreement is not a behaviour to pin here.
- Bring the fixture's record up to date, which is the half of this ticket that cannot be done before its two prereqs land. Re-point every `KnownFailureFamilies` entry at its owner in the table above, remove the two that named this slug if nothing is left under them, re-measure the roll-up counts quoted in the fixture's `<remarks>` (today's text quotes 936/763/173 with the pre-split attributions) and rewrite those paragraphs to say what each surviving family is and who owns it. The roll-up is reported whole as a warning, so a run still shows every failure line whether or not a pattern names it - do not add patterns to make the list shorter.
- Check the corpus run once more at the end and record the final counts in the handoff. Expect 120, 227, 709, 990, 991, 993 and 101 to have flipped to passing across the three tickets, and 59 of the 66 to remain, every one of them under a blocked ticket or an already-owned family.
