description: For a table held in a SQL Server or PostgreSQL database, asking Dataphor for the part of a piece of text after a position that is past its end makes the query fail with a database error, where Dataphor itself answers with the empty string - and an empty value fails for every position.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs
difficulty: easy
severity: wrong-result
likelihood: normal-use
repro: verified
tradeoffs: It fails loudly rather than answering wrongly, which is the better of the two failure modes, and it needs a start position past the end of the value - so a deployment whose columns are never empty and whose substring positions are always inside the value never meets it.
----
## What was measured

Measured 2026-12-12 against SQL Server 2016 LocalDB, comparing each expression over a column of a device table with the same expression over the same value written as a literal, which the engine answers:

| expression | the device | the engine |
|---|---|---|
| `SubString(S, 1)` where `S` is `''` | raises *Exceptions occurred while executing SQL command* | `''` |
| `Remove(S, 0, 1)` where `S` is `''` | raises the same | `''` |
| `SubString("ab", 5)` | not measured over a column | `''` |

The engine returns the empty string and does not raise - which is also what device-coverage checks 770, 772 and 773 are about from the other side: those three expect a *throw* for an index out of range, which neither the engine nor either device does, and they belong to `tickets/blocked/device-corpus-expectations-the-engine-contradicts`. This ticket is not that question. It is that where the engine answers, the device fails.

## One root cause, two maps on each device

Both maps compute the length argument of the server's own substring function by subtracting the caller's start position from the value's length, and nothing stops the result going negative:

- `libraries/MSSQLDevice/Source/SystemCatalog.d4` line 611, `System.SubString(System.String, System.Integer)`: `SubString({{0}}, {{1}} + 1, DataLength({{0}}) - {{1}})`, and line 615, `System.Remove(System.String, System.Integer, System.Integer)`, which subtracts two. T-SQL refuses a negative length outright (*Invalid length parameter passed to the substring function*). The same shape is on line 675 for the device's unbounded text type and on the two maps inside the block commented out at line 698, which is registered by nothing.
- `libraries/PGSQLDevice/Source/SystemCatalog.d4` has the same shape with `char_length` in place of `DataLength`, and PostgreSQL refuses a negative count the same way (*negative substring length not allowed*). Not measured against a server; read from the file.

The byte count in the SQL Server maps is **not** the defect and must not be "fixed" here. `DataLength` is twice the character count on that device's Unicode columns, so the length argument it computes is too large rather than too small, and a length larger than what is left of the value is exactly what both servers want: they return the rest of the value. That over-estimate is what keeps an ordinary `SubString(col, n)` working on a non-empty value today, so narrowing it to a true character count would make this defect *more* reachable, not less. `bug-mssql-device-counts-bytes-where-d4-counts-characters` left these three maps alone deliberately and says so in the handoff.

What the maps want is a length that cannot go negative: either a guard around the subtraction, or no subtraction at all - both servers accept a length far larger than any value, so a constant (T-SQL's `int` maximum, `2147483647`) says "the rest of it" in one token and makes the arithmetic unnecessary. Measure whichever is taken: on both servers, against an empty value, a start position past the end, and a start position inside the value.

## The test it owes

The reproduction belongs beside the sibling cases that already read their expectation from the engine at run time: `LiveDeviceTest.EveryCharacterCountingMapReturnsWhatTheEngineReturns` for SQL Server, which already walks a value list that includes the empty string - adding `SubString` and `Remove` to its expression list is the whole of it there - and whatever `LivePGSQLDeviceTest` has by then for PostgreSQL (`bug-pgsql-device-prefix-and-suffix-tests-answer-wrongly` owes it a sibling of that case).
