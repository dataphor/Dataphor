description: When text is held in a SQL Server database, inserting into it at the very end gives an empty answer instead of the joined-up text, and taking a piece of it from a position before the start gives too few characters or fails the query. Dataphor itself answers in all three cases.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/SystemCatalog.d4, src/engine/DAE/Runtime.Instructions/StringNodes.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs
difficulty: medium
repro: verified
severity: wrong-result
likelihood: normal-use
tradeoffs: Each arm needs its translation to clamp the position the engine's own way, which makes three short translation strings into longer ones that a database cannot use an index on quite as readily, and the `Insert` arm - the reachable one - may be rare enough in applications that a maintainer would rather record the divergence than lengthen the SQL for it.
----
## The one thing that is wrong

The engine does not trust the position a caller gives it. Every string operator that takes one pulls it back inside the value first - `src/engine/DAE/Runtime.Instructions/StringNodes.cs`, where `StringSubStringNode`, `StringSubStringTernaryNode`, `StringInsertNode` and `StringRemoveNode` each run the same four lines:

```csharp
int startIndex = (int)argument2;
if (startIndex > stringValue.Length)
    startIndex = stringValue.Length;
else if (startIndex < 0)
    startIndex = 0;
```

So a position past the end of the value means "the end", a position before the start means "the start", and nothing raises.

The operator maps of both SQL devices pass the caller's position straight into the database's own function, which has neither of those rules. Where the position lands outside the value, the device therefore answers something the engine does not - and in one case answers nothing at all.

## The three answers that differ, measured

Measured 2026-12-12 on SQL Server 2016 LocalDB, the SQL written out as each map in `libraries/MSSQLDevice/Source/SystemCatalog.d4` emits it for a six-character value.

| D4 expression over a device column | engine | device |
|---|---|---|
| `Insert(Col, Length(Col), "XY")` - appending | `abcdefXY` | **nil**. `stuff(N'abcdef', 6 + 1, 0, N'XY')` is `NULL`: T-SQL's `STUFF` answers null for a start position past the last character, and D4's position plus one is exactly one past it when the caller means "at the end" |
| `Insert(Col, -1, "XY")` | `XYabcdef` | **nil**, the same way |
| `SubString(Col, -1, 3)` | `abc` | `ab`. `SubString(N'abcdef', -1 + 1, 3)` counts the three positions 0, 1, 2 and only two of them are in the value, so the answer is one character short - and two short for a position of -2, and so on |
| `Remove(Col, -1, 1)` | `bcdef` | **the query fails** with *Invalid length parameter passed to the substring function* (SQL Server message 536). The map's first half is `SubString({0}, 1, {1})`, and a negative position is a negative length |

The two-argument `SubString`, which the ticket `bug-a-device-substring-past-the-end-of-a-value-fails` corrected, agrees in all of these: its length argument is now T-SQL's largest integer, and a start position at or below zero simply yields the whole value, which is what the engine answers too. `iIndexer` - `Col[-1]` - agrees as well, both answering the empty string. Those two are the evidence that this is one missing rule rather than four unrelated oddities: the maps that happen to agree are the ones whose shape makes the clamping unnecessary.

## How an application reaches it without writing a negative number

Two ways, and the first needs no unusual input at all.

**Appending with `Insert`.** `Insert(Col, Length(Col), Suffix)` is how D4 says "put this on the end", and the position it computes is exactly the one `STUFF` answers null for. An application doing that over a table held in a SQL Server device gets nil for every row.

**A position that came from a search.** `IndexOf` and `Pos` answer -1 when the pattern is not in the value, and both are pushed into this device, so `SubString(Col, IndexOf(Col, Needle), 3)` sends -1 into the map for every row that does not contain the needle. The engine answers the first three characters for those rows; the device answers two.

Nothing in either case is exotic, and neither reads as wrong at the call site, which is why the wrong answers are worth more than the failure: the `Remove` arm fails loudly and is noticed, and the `Insert` and `SubString` arms quietly answer something else.

## What is expected

Each of these expressions, evaluated over a column held in a SQL Server or PostgreSQL device, answers what the same expression answers over a value the engine holds. The engine's clamping is the specification - it is what the operators' own nodes do and what the reference documentation describes - so the maps are what change, not the engine.

Two things to settle while doing it, which is why this is a `fix/` ticket rather than an implement one.

**Whether the PostgreSQL device has all three arms.** Its maps have the same shape (`libraries/PGSQLDevice/Source/SystemCatalog.d4`, the `System.SubString`, `System.Insert` and `System.Remove` entries over `System.String`), and PostgreSQL's `substring` raises on a negative length rather than answering, so at least the `Remove` arm is expected to be there too. None of it was measured - no PostgreSQL cluster was running when this was written - and it should be, both before and after, because the fix has to be written twice and the two servers' out-of-range behaviour is not the same.

**Whether `IsUpper` and `IsLower` belong here.** Both take a position and both translate to `Ascii(SubString({0}, {1} + 1, 1))`, which answers null outside the value where the engine answers something. They are the same missing rule in a fifth place, and whether their answers actually differ from the engine's was not measured.

## Two records that need correcting with it

**The device-coverage corpus's known-failure comment.** `KnownFailureFamilies` in `tests/DAE.Server.Tests/LiveDeviceTest.cs` groups fourteen corpus cases under `device-corpus-expectations-the-engine-contradicts` and describes them as cases "where the device and the engine agree and the recorded expectation disagrees with both". That is true of thirteen of them and **not** of case 509, `System.Insert(String,Integer,String)` with an index out of range: there the device answers nil, the engine answers a string, and the corpus asks for a refusal, so all three disagree. The corpus's own expectation is still the unsettled question that ticket carries - the engine does not refuse and nothing here proposes making it - but case 509 is a live divergence between the device and the engine sitting inside a family whose comment says there is none, and the comment has to stop saying that whichever way the fix goes.

**The migration notes.** Each arm that changes is a change an application can notice and owes an entry on `docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md`, where the two-argument `SubString` correction already has one.
