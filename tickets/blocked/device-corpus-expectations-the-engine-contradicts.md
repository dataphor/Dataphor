description: Thirty-four recorded checks of the database-device test corpus disagree with what Dataphor itself answers today, or cannot run at all because their own text is broken. Someone has to say which record wins, and whether that old text may be repaired.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/libraries/TestFramework.Coverage.Devices/Documents/InsertDeviceCase.d4, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/DeviceCoverageCorpus.cs
----
**Blocked category: the specification contradicts itself, and the project's rules forbid resolving it without a ruling.** What unblocks it is one ruling in two parts: **when a recorded expectation of the device-coverage corpus disagrees with what the engine answers today, which of the two is the specification - and may a check whose own text cannot compile be repaired or switched off?** Everything below is measured evidence and a proposed answer; nothing here needs more investigation first.

The rules that make this a ruling rather than a task: `AGENTS.md` and `tickets/rules/10-dataphor.md` both say never to edit an expected value in an existing D4 test script to make it pass, because there is no reference runtime and those assertions are the record of correct behaviour. The owner has already made the matching call once, for the engine's coverage scripts, in `tickets/backlog/test-pre-3-1-scripts-policy`: sixteen scripts that could not have passed on 3.1 either stay recorded as known failures, deleting them was rejected, and whether statements may be repaired "is still the owner's call ... asks for approval in `blocked/` before editing". This ticket is the same question for the *device* corpus, which is a different corpus (rows of a table in `InsertDeviceCase.d4`, not scripts) and was not covered by that decision.

## Why it surfaced now

The device-coverage corpus holds 810 switched-on checks of kind `Operator`, one per D4 operator signature. Until 10 December 2026 not one had ever run against either SQL device, because the corpus's applicability query joined on the wrong spelling of an operator name; `debt-the-device-corpus-loses-the-results-before-its-first-failure` corrected that. The first PostgreSQL run left 66 real failures, and the fix stage of `bug-pgsql-device-operator-coverage-failures` re-measured every one of them on 2026-12-11 against PostgreSQL 16.2 at commit `07b16ee5`, asking of each **what the engine answers for the same expression** - which the original triage, working from error messages alone, could not ask.

Thirty-four of the 66 turned out not to involve the device at all. Ten are device defects and have tickets. Twenty-two are the unsettled pushdown question (`tickets/blocked/device-pushdown-comparison-and-order-semantics`). These thirty-four are this ticket's.

## Arm one: twenty-two checks where the device agrees with the engine and the expectation disagrees with both

Every row was measured twice on 2026-12-11: once on a table held on a live PostgreSQL device, and once in the engine over the same values written as literals. The two agreed in all twenty-two.

| Checks | Operator | What the engine and the device both answer | What the corpus expects |
|---|---|---|---|
| 57, 58, 250 | `Avg(Integer)` | `82.2` over 57, 68, 87, 99, 100 - the engine declares `Avg(AValue : Integer) : Decimal` | `82`, an `Integer` |
| 170 | `DayOfWeek(DateTime)` | `3` for Wednesday 18 June 2003 and `0` for Sunday 1 November 2099 - Sunday is 0 | `4` and `1` - Sunday is 1 |
| 509, 724, 725, 770, 772, 773 | `SubString`, `Insert`, `Remove` with an index or length at the end of the string | a value: `SubString("Alphora", 7)` and `Remove("Alphora", 0, 8)` are both `""`, `Insert("Alphora", 8, "")` is `"Alphora"` | a refusal ("failed to throw on index out of range") |
| 558, 559, 560, 561 | `iShiftRight` over `Byte`, `Short`, `Integer`, `Long` | `31` for `255 >> 3` | `32` |
| 798 | `System.Time.ReadAsString` | `11:01:01 AM` for `Time(11,1,1)` - the engine's accessor is `DateTime.ToString("T")` | `11:01:00`, which does not match its own input either |
| 922, 923, 931, 932 | `ToInteger(Decimal)`, `ToInteger(Money)` | a rounded value: `1` for `0.56`, `10` for `10.000001` | a refusal ("failed to throw on Decimals unrepresentable as numbers") |
| 996 | `ToString(Money)` | `$0.01` and `($1.00)` - the engine's conversion is `decimal.ToString("C")` | `0.01` and `-1.00` |
| 431, 552 | `iLeftJoin`, `iRightJoin` over two tables | the device's result is row-for-row the engine's result, compared as tables in one statement | a literal table that the engine's own result does not equal either |

Two notes on that table. The `Avg` row is the clearest dating evidence: `Avg(AValue : Integer) : Decimal` has been the declaration in `src/engine/DAE/Schema/SystemCatalog.d4` since the initial open-source commit (`361ebd83`), so the expectation predates even the 3.1-era catalog it is being checked against. And the `431`/`552` row was measured by comparing the engine's own left join with the check's expected table inside one D4 statement; both tables carry nils, so part of that disagreement may be the comparison idiom rather than the row set - either way the check cannot pass on any device, which is the point here.

Two further checks belong to this arm by their expectations while also being device defects: 146 and 148 are two sequences of `System.DateTime.ReadAsString` recording two different texts for the same value (`2/4/2004 11:01:01` and `2004-2-4 11:01:01`), and the engine answers a third (`2/4/2004 11:01:01 AM`), so no device can pass both. Check 717's expectation for `NameFromGuid` omits the `Object_` prefix the engine adds. `bug-pgsql-device-renders-dates-and-amounts-as-wrong-text` and `bug-pgsql-device-guid-maps-treat-a-uuid-as-text` correct the device's side of all three and say that these checks stay failing.

## Arm two: twelve checks whose own text cannot compile or names something that is not there

| Check | Operator | The defect in its own text |
|---|---|---|
| 71 | `System.Binary(String)` | its text names `ListBinaryBinaryBinaryTestTable`, which nothing creates |
| 100 | `Ceiling(Decimal)` | the literal `4.` in its insert statement: a trailing point with no digit after it is *Invalid numeric value* to the lexer, by design |
| 366, 371 | `iEqual(Name,Name)`, `iEqual(UserID,UserID)` | their insert statements call `GroupName(String)`, an operator the engine does not have |
| 463 | `iMultiplication(Decimal,Decimal)` | the literal `1e18d`: a `Decimal` literal in exponent form fails to compile, which is a real engine defect filed as `bug-a-decimal-literal-with-an-exponent-fails-to-compile` - this check would run once that lands |
| 568 | `IsSpecial(Binary)` | its insert names a column `Boolean3` where the table it creates has `Boolean2` |
| 611, 612 | `LastIndexOf`, `LastPos` | `{"String", "String", "Integer}` - an unterminated string constant - and an `AfterScript` naming `ListStringStringIntegerTable`, which is not the table's name |
| 918 | `ToGuid(String)` | its `NegativeTest(` call is missing the opening quote of its first argument, so the check does not parse; its data is valid Guids, which a `ToGuid` is not expected to refuse anyway |
| 1001, 1003 | `ToTime(String)`, `ToVersionNumber(String)` | their data includes `"23,12,56"` and `"1,2,3"`, comma-separated forms the engine refuses as well as the server does (measured: the engine raises *String '1/1/0001 23,12,56' was not recognized as a valid DateTime* and *The input string '1,2,3' was not in a correct format*) |
| 1182 | `IsLetter(String)` | its text reads `ListStringIntegerBooleanTestTable` where the table it creates is `ListStringBooleanTestTable` |

None of these twelve has ever run: operator checks were unreachable until 10 December 2026, so there is no evidence any of this text ever compiled. Only 463's defect is the engine's; the other eleven are the corpus's own.

## The proposed answer

**Recommended, in two sentences. For arm one: the engine's behaviour is the specification, and these twenty-two checks are recorded as expected failures naming this ticket, each with a one-line reason, with no expectation edited. For arm two: the eleven corpus-text defects may be repaired - they are typing mistakes in text that has never compiled, not assertions about behaviour - with each repair listed in the implementing ticket's handoff and no expected value touched.**

Why that way round for arm one. The repository's rule is that the behaviour of the working system is the specification, and in every one of the twenty-two the engine and the device agree, with the expectation the only dissenter. Several of the expectations are provably older than the behaviour they contradict (`Avg`). Changing the engine to satisfy them would mean changing the declared result type of `Avg(Integer)`, the base of `DayOfWeek`, whether `ToInteger` rounds or refuses a fractional value, and whether a substring index equal to the string's length is in range - four long-standing, widely reachable semantics, to satisfy a corpus nobody has run, with every existing application written against the current behaviour. That is a much larger and more dangerous change than a documented set of expected failures. If the owner disagrees on any single row, the right shape is one ticket per semantic, not a blanket re-pointing.

Why repairs are proposed for arm two. The distinction the coverage-script decision already draws is between an expectation (never edited) and text that cannot run (repairable with approval). All eleven are the second kind: a missing quote, a column named `Boolean3` instead of `Boolean2`, a table name with a word missing. Repairing one makes a check run for the first time, and what it then asserts is still its original recorded expectation - which may well put it into arm one, and that is information the project wants rather than a problem. The alternative shape, if the owner prefers not to touch the text, is to switch those eleven off: the corpus already has 122 switched-off rows, which carry a leading `Z` in the source script's own naming, so there is a precedent and a mechanism, and switching off is a one-column change that is trivially reversible.

Where the record should live either way: the live device fixtures (`LivePGSQLDeviceTest`, `LiveDeviceTest`) carry a `KnownFailureFamilies` table of regular expressions, each naming the ticket that owns a family, and the roll-up is reported whole as a warning, so nothing is hidden by a pattern. That is where these thirty-four should point once the ruling is in.

## The alternatives, and why they are not the recommendation

**Treat the corpus as the specification throughout and change the engine.** The honest reading of "there is no reference runtime, so these assertions are the record". Rejected as the default because the four semantics above are reachable by every application, because at least one expectation is demonstrably older than the engine declaration it contradicts, and because the corpus contradicts *itself* in the same area (146 against 148; check 423 expects an ordinal case-sensitive `<=` while check 659 expects a case-insensitive `Max`), so it cannot be a consistent oracle on its own. If the owner wants any part of this, the useful form is a short list of rows to re-examine one at a time.

**Edit the twenty-two expectations to what the engine answers.** Forbidden by the project's rules without exactly this ruling, and it would destroy the only record of what 3.1 did in each of those twenty-two places. Not recommended even with approval: the expected-failure list keeps the record and is readable beside the measurement.

**Delete the thirty-four checks.** Cheapest to maintain and the only option that loses information outright. The owner rejected deletion for the coverage scripts for the same reason.

## If nothing is decided

Thirty-four checks of the device-coverage corpus stay failing on the PostgreSQL device, and will start failing on the SQL Server device as soon as its own operator arm runs (`tickets/fix/bug-mssql-device-operator-coverage-failures`). The live fixtures keep attributing them to a device ticket that does not own them, which is the one thing that actively misleads: a reader of the roll-up cannot tell a device defect from a stale expectation. The implementing tickets for the device defects re-point what they can at this slug, so naming it is enough to stop that - the ruling is what decides whether anything else changes. Nothing gets worse with time except the SQL Server duplicate set.

## How reversible

The recommendation's arm one is an expected-failure list: a revert and a re-measure. Arm two's repairs are edits to eleven rows of one D4 document, each one line, each revertible on its own; switching eleven rows off instead is a single column and even cheaper to undo. Nothing proposed here changes a shipped behaviour, which is why it is a ruling to make rather than an outage.

## Appended 12 December 2026 by the fix stage of `bug-mssql-device-operator-coverage-failures`: the ruling now settles both devices, and five more checks belong to it

The corpus is one set of rows shared by both SQL devices, so everything above was expected to repeat on SQL Server. It does. The SQL Server run of 2026-12-11 (962 applicable checks, 709 passing, 253 failing, against SQL Server 2016 LocalDB) was re-measured check by check, and **36 of those 253 failures are this ticket's** - every check of both arms above, with one exception and two reversals noted below, plus five checks the PostgreSQL triage did not reach. So the one ruling this ticket asks for settles both devices at once; there is no second ticket to file for SQL Server.

**Four more checks belong to arm one, and they are the exact siblings of the `ToInteger` row.** Checks 945 and 946 (`ToLong(Decimal)`) and 949 and 950 (`ToLong(Money)`) each record *ToLong(…) failed to throw on … unrepresentable as numbers*. Measured in the engine on 2026-12-11: `ToLong(0.56)` is `1` and `ToLong($0.56)` is `1` - the engine rounds, exactly as it does for `ToInteger`, where the checks expect a refusal. They belong on the same row of arm one's table as 922, 923, 931 and 932, which makes that row eight checks rather than four. (They did not appear in the PostgreSQL triage because the cascade there, or the order the checks ran in, hid them; they are not a SQL Server-specific finding.)

**One more check belongs to arm two: 955, `ToMoney(Decimal)`.** Its insert statement contains the literal `-$2147483,648.00` - a Money literal with a thousands separator inside it. Measured: the engine answers *Column name expected.* for `table { row { 1.0 Decimal1, -$2147483,648.00 Money2 } }`, so the comma ends the column and the row carries three values where the selector expects two, which is the *Row expression cannot be converted to the row type for this table selector: row{Decimal1:System.Decimal, Money2:System.Money}* the check records. Like the other eleven, it has never run on any device.

**One check in arm one passes on SQL Server: `Avg(Integer)` (57, 58, 250).** The expectation question is identical - the engine declares `Avg(AValue : Integer) : Decimal` - but SQL Server's own average comes back in a form the comparison accepts and PostgreSQL's does not. Worth knowing because it is the clearest case of a shared expectation whose *symptom* is platform-specific: a ruling that leaned on "it fails everywhere" would be leaning on something that is not true.

**And two checks run the other way on SQL Server: 717 (`NameFromGuid`) and 996 (`ToString(Money)`) pass there today.** They pass because the SQL Server device's maps are wrong in the same direction as the recorded expectations: measured, that device's `NameFromGuid` omits the engine's `Object_` prefix and its `ToString(Money)` omits the currency symbol, which is what those two expectations record. `tickets/implement/3-bug-mssql-device-renders-values-as-text-the-engine-does-not` corrects both maps and says the two checks stay failing - so once it lands, both devices disagree with both expectations in the same way, as they already do for 146 and 148. Nothing here needs deciding before that lands; it is recorded so the pair is not read as evidence that those expectations are right.

## Appended 12 December 2026 by the review stage of `bug-mssql-device-counts-bytes-where-d4-counts-characters`: one more arm-one check, and this one currently **passes**

**Check 722, `System.Pos(String, String)`, records `Pos("", "") = 0`, and the engine answers `-1`.** Its data rows are `{ "ora", "Alphora", 4 }`, `{ "Dataphor", "Dataphor", 0 }`, `{ "", "", 0 }` and `{ "Alphora", "Dataphor", -1 }`; the third is the one at issue. The engine's `-1` for an empty pattern is written down on purpose rather than inherited: `StringUtility` in `src/engine/DAE/Runtime.Instructions/StringNodes.cs` reads `searchFor == String.Empty ? -1 : stringValue.IndexOf(searchFor)`, and its `LastIndexOf` and both start-index overloads carry the same guard, so the engine answers `-1` for `Pos`, `IndexOf`, `LastPos` and `LastIndexOf` alike. No other check of either corpus asserts an empty pattern: 611 and 612, the only ones over `LastIndexOf` and `LastPos`, are arm two's (their own text does not compile), and nothing covers `IndexOf`.

**What makes this row worth adding is that it is the opposite of every other entry here: the SQL Server device agrees with the expectation and disagrees with the engine, and the check passes.** The device's maps answer `0` because both `MSSQLPos` and `MSSQLIndexOf` translate to `case when <pattern is empty> then 1 else CharIndex(...) end - 1`. Measured 2026-12-12 on SQL Server 2016 LocalDB: changing that arm to `0` - so the operators answer the engine's `-1` - moves the device's whole roll-up from 901 passing and 61 failing to 900 and 62, the one check that moves being 722. So on this row the ruling decides whether a check that passes today should be made to fail, which is a sharper form of the same question and a reason the ruling is worth making rather than leaving the set to grow.

The review that found it reverted its own change rather than pre-empt the ruling, and recorded the evidence at both sites: a `NOTE:` on `MSSQLPos` in `libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLOperators.cs`, and the reason `LiveDeviceTest.EveryCharacterCountingMapReturnsWhatTheEngineReturns` leaves `IndexOf` and `Pos` out of its expression list where the pattern is empty, and only there - that case reads every other expectation from the engine at run time, so covering the empty pattern would decide the ruling by accident. Whichever way the ruling goes, both sites change with it.
