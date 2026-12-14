description: Nothing checks that the yes/no questions Dataphor pushes into a SQL database come back as "no answer" when the value being asked about is empty. The only guard is someone reading each of the twenty-one places by hand, and a ticket that did read all of them still left three wrong.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceMapComparison.cs, libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/SystemCatalog.d4
difficulty: medium
tradeoffs: The cases need a configured database server to run at all, so they add nothing on a machine without one, and a maintainer may hold that the twenty-one translation strings are catalog data a reader can check by eye more cheaply than a test can - which is exactly the argument that has already failed once, but it is not a silly argument.
----
## What is not checked

A SQL device answers some D4 operators by sending a piece of SQL that computes 1 or 0 - `StartsWith`, `EndsWith`, `IsDigit`, `IsLetter`, `IsLetterOrDigit`, `IsUpper`, `IsLower`, `ToBoolean`. Twenty-one such pieces are written out as text in the two devices' catalog scripts (`libraries/PGSQLDevice/Source/SystemCatalog.d4` and `libraries/MSSQLDevice/Source/SystemCatalog.d4`), eleven on the PostgreSQL device and ten on the SQL Server device.

Every one of them has the same hole available to it. A SQL condition over a value the database holds as null is neither true nor false, and a `case` with two arms sends that unknown to whichever arm is the `else` - so the operator answers a definite `true` or `false` where D4 answers nil. `bug-a-device-boolean-map-answers-false-over-a-nil-value` closed the hole in all twenty-one by adding an `is null` test per argument to each.

**Nothing in the suite would notice if one of them lost that test, and nothing noticed that three of them never had it.** Of the twenty-one, exactly two - `StartsWith` and `EndsWith` - are asked about an absent value by any test: row 12 of `EveryCharacterCountingMapReturnsWhatTheEngineReturns`, in each of the two live device fixtures. The device-coverage corpus asks none of them over a nil. The other nineteen are guarded by reading only.

## The evidence that reading is not enough

That ticket's implement stage read all eighteen pieces it changed, after a scripted edit, and said so. Its review found three more in the same file that the edit had not reached: `IsDigit(String)`, `IsLetter(String)` and `IsLetterOrDigit(String)` on the SQL Server device, which are written the other way round - `case when <the value has a non-digit> then 0 else 1 end` - so an absent value fell to the `else` and came back as D4 **true**, not false. Measured directly against SQL Server (LocalDB) on 2026-12-14:

| what was sent, over a null value | what came back |
|---|---|
| `case when @v like '%[^0-9]%' then 0 else 1 end` | `1` |
| `case when (@v) is null then null when @v like '%[^0-9]%' then 0 else 1 end` | `NULL` |

The review fixed those three. The point of this ticket is that the next edit of any of the twenty-one has the same nothing standing behind it.

## The net this asks for

One row is enough, and one row is what makes it cheap: ask each of these operators about a value that is absent, through the device and through the engine, and require the two answers to agree. Over an absent value the engine answers nil for all of them, so there is nothing to decide and nothing to write down as an expectation - the engine is the oracle, which is the rule the existing device cases follow (`DeviceMapComparison.CompareWithTheEngine`, with `allowNil`, is already the machinery).

Two things keep it honest:

- **Only the absent value.** Asking these same operators about present values drags in whether a comparison a device pushes into the server owes the engine's answer about letter case, which is the open ruling `tickets/blocked/device-pushdown-comparison-and-order-semantics` and must not be decided here by accident. Over nil there is no such question: no collation makes a null anything.
- **Every map, not a sample.** The value of the case is that a reader adding a twenty-second map, or editing one of the twenty-one, cannot leave the hole open quietly. A case asking four of them is barely better than the two there are now.

Both devices need it, because the two scripts hold different lists; the SQL Server device maps ten of the operators and the PostgreSQL device eleven, and `ToBoolean(String)` is on the PostgreSQL side only.

## What it does not cover, and why that is fine

The shared conversion in `libraries/SQLDevice/Source/SQLDevice.cs` - the one that reads a SQL condition as a value - is code rather than catalog, and the translation goldens pin the text it emits for both devices. That half has a net. This ticket is only about the twenty-one pieces of SQL written out as catalog data, which no golden sees, because a `Storage.TranslationString` reaches a generated statement only when an expression actually uses that operator.
