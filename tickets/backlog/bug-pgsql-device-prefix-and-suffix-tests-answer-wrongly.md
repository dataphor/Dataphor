description: For a table held in a PostgreSQL database, Dataphor answers "does this text begin with that text" and "does this text end with that text" wrongly in two cases - when the text looked for is empty, and when it appears more than once in the value.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/goldens/devices/PGSQL/Query.Extend.OperatorTranslation.sql
difficulty: medium
repro: static
severity: wrong-result
likelihood: normal-use
tradeoffs: Both cases are narrow - an empty pattern, or a pattern that repeats inside the value - so a deployment can have run on these operators for years without meeting either, and the fix is in a device's operator maps, which only reach an existing installation through a catalog rebuild.
----
## The two wrong answers

`libraries/PGSQLDevice/Source/SystemCatalog.d4` lines 848 and 849 translate the two operators that ask whether one piece of text is at the start or the end of another:

```
System.StartsWith(System.String, System.String)
  case when (char_length({{1}}) <> 0 and position({{1}} in {{0}}) = 1) then 1 else 0 end
System.EndsWith(System.String, System.String)
  case when (char_length({{1}}) <> 0 and position({{1}} in {{0}}) = char_length({{0}}) - char_length({{1}}) + 1) then 1 else 0 end
```

Two things are wrong with them, and neither is about counting characters - `char_length` counts characters correctly and PostgreSQL does not pad a comparison with blanks:

- **An empty pattern answers false, where the engine answers true.** The `char_length({{1}}) <> 0` guard is there because PostgreSQL's `position` answers 0 rather than 1 when asked where the empty string is, so without the guard both operators would answer false for an empty pattern as well. With it they answer false deliberately. The engine answers true: every piece of text begins and ends with nothing, which is also what .NET's own `String.StartsWith("")` says.
- **`EndsWith` asks where the pattern is *first* found, so a pattern that repeats answers false.** `position` reports the first occurrence, and the right-hand side of that comparison is the position the *last* occurrence would be at, so the two agree only when there is one occurrence. `EndsWith('abcabc', 'abc')` is false on this device and true in the engine.

A suffix and a prefix test rather than arithmetic over a found position is what answers both - `right({{0}}, char_length({{1}})) = {{1}}` and `left({{0}}, char_length({{1}})) = {{1}}`, which need no case for the empty pattern because `right(x, 0)` and `left(x, 0)` are both the empty string - but the shape is the implementer's to choose and to measure. Note that PostgreSQL compares `text` and `varchar` values without padding either side with blanks, so a pattern that is the value plus a trailing blank compares unequal there and needs nothing done about it; the SQL Server device had to append a character to both sides of the same comparison for exactly that reason, and this device does not.

## How this was found, and what would confirm it

`bug-mssql-device-counts-bytes-where-d4-counts-characters` fixed both of these on the **SQL Server** device, where they were measured against a live server: before the fix `EndsWith` on that device answered false for every value it was given and `StartsWith('', '')` was false, and after it both agree with the engine on eleven values, including `EndsWith('abcabc', 'abc')`. The corpus case that fixture and this device share then regenerated `tests/goldens/devices/PGSQL/Query.Extend.OperatorTranslation.sql`, and what that file shows is the text above: the same two defects, in this device's own SQL.

So this is read off the generated SQL and off the same defect measured on the other device, not run against a PostgreSQL server. What would confirm it is one run of the sibling live case below against a server - the device's answer beside the engine's, for an empty pattern and for `'abcabc'` ending with `'abc'`.

## The test this owes, which is the greater part of it

`LiveDeviceTest.EveryCharacterCountingMapReturnsWhatTheEngineReturns` (SQL Server) asks the device and the engine the same question about `Length`, `PadLeft`, `PadRight`, `EndsWith`, `StartsWith`, `LastIndexOf`, `LastPos`, `IndexOf` and `Pos` over eleven values and two column types, reading every expectation from the engine at run time, so it needs no ruling about any recorded expectation. **`LivePGSQLDeviceTest` has no sibling of it**, which is why these two defects were found by reading SQL rather than by a test. Give it one: that is a general test over a whole family of operators, and it catches this class of defect on this device now and after future edits, where a point fix to two lines catches only these two cases.

The expectation-reading pattern transfers unchanged. Two things differ on this device and have to be decided rather than copied: whether it has a per-column escape hatch worth asking about the way the SQL Server case asks about `Storage.NativeDomainName` (that case uses it because a `String` column is two bytes a character there unless a column asks otherwise, which is the defect it was written for), and which of the eleven values are worth keeping - the two that exist for T-SQL's blank-padded comparison have nothing to prove here.

## What a reader should not conclude

The case-sensitivity of these two operators is **not** this ticket. Whether a comparison a device pushes into a server owes the engine's answer about case is the open question of `tickets/blocked/device-pushdown-comparison-and-order-semantics`, which names `StartsWith` and `EndsWith` among its evidence on both devices. The two defects above are wrong under every collation and need no ruling.
