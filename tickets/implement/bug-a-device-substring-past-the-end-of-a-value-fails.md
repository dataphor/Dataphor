description: For a table held in a SQL Server database, asking Dataphor for the part of a piece of text that follows a position past its end makes the query fail with a database error, where Dataphor itself answers with the empty string - and an empty value fails for every position. Three of the translations the SQL Server device uses need a length that cannot go negative.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LiveDeviceTest.cs, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md
difficulty: easy
repro: verified
----
## What fails, and what it should answer

The engine answers the empty string, and does not raise, whenever a substring starts at or past the end of a value. Measured 2026-12-12 with `artifacts/layout/debug/bin/dataphor.exe d4 eval <expression> --in-process`:

| expression | the engine answers |
|---|---|
| `SubString("", 0)` | `''` |
| `SubString("", 1)` | `''` |
| `SubString("ab", 5)` | `''` |
| `Remove("", 0, 1)` | `''` |
| `SubString("abcdef", 1, 2)` | `bc` |
| `Remove("abcdef", 1, 2)` | `adef` |

Pushed into a SQL Server device, the same expressions raise *Exceptions occurred while executing SQL command* instead, because the translation the device emits asks T-SQL for a negative length. Measured 2026-12-12 against SQL Server 2016 LocalDB with `sqlcmd`, on `declare @e nvarchar(4000) = N''; declare @v nvarchar(4000) = N'ab';`:

| T-SQL as the device emits it today | result |
|---|---|
| `SubString(@e, 1 + 1, DataLength(@e) - 1)` | *Msg 537: Invalid length parameter passed to the LEFT or SUBSTRING function.* |
| `SubString(@v, 5 + 1, DataLength(@v) - 5)` | the same |

This is not the question `tickets/blocked/device-corpus-expectations-the-engine-contradicts` asks (device-coverage checks 770, 772 and 773 expect a *throw* for an index out of range, which neither the engine nor either device does). This ticket is the narrower one: where the engine answers, the device must answer the same thing rather than fail.

## The one root cause: three live maps compute a length by subtraction

All three sit in `libraries/MSSQLDevice/Source/SystemCatalog.d4` and compute the length argument of T-SQL's `SUBSTRING` by subtracting the caller's start position (and, for `Remove`, the count as well) from the value's length. Nothing stops the result going negative, and T-SQL refuses a negative length outright.

- line 713, `System.SubString(System.String, System.Integer)`: `SubString({{0}}, {{1}} + 1, DataLength({{0}}) - {{1}})`
- line 717, `System.Remove(System.String, System.Integer, System.Integer)`: `(SubString({{0}}, 1, {{1}} ) + SubString({{0}}, {{1}} + {{2}} + 1, DataLength({{0}} ) - {{1}} - {{2}}))`
- line 824, `SQLDevice.SubString(SQLDevice.SQLText, System.Integer)`: the same expression as line 713, over the device's unbounded text type (`ntext`)

**The byte count in these three is not the defect and must not be "fixed" here.** `DataLength` is twice the character count on this device's Unicode columns, so the length it computes is too *large*, and a length larger than what is left of the value is exactly what T-SQL wants: it returns the rest of the value. That over-estimate is what keeps an ordinary `SubString(col, n)` working on a non-empty value today, so narrowing it to a true character count would make this defect *more* reachable, not less. `bug-mssql-device-counts-bytes-where-d4-counts-characters` left these three alone deliberately and says so in its handoff.

**Nothing else in the tree has this shape.** The two further instances in the same file - line 882 `System.SubString(System.IString, System.Integer)` and line 886 `System.Remove(System.IString, …)` - are inside the block commented out at line 853, which is registered by nothing and already carries a `NOTE:` saying that a defect found by reading those lines is not one a deployment can reach. Leave them as they are. The PostgreSQL device is **not** affected, contrary to the fix ticket's reading of it: its maps pass no computed length at all (`libraries/PGSQLDevice/Source/SystemCatalog.d4` line 672, `SubString({{0}}, {{1}} + 1)`, and line 676, `(SubString({{0}}, 1, {{1}}) || SubString({{0}}, {{1}} + {{2}} + 1))`), and a grep of that file for a subtraction in a translation string finds only `iSubtraction` over two `TimeSpan` values. Do not touch it, and do not take a PostgreSQL prerequisite.

## The correction: a constant length, not a guarded subtraction

Both a guard around the subtraction and dropping the subtraction were considered; **drop it**. T-SQL accepts a length far larger than any value and clamps it to what remains, so T-SQL's `int` maximum, `2147483647`, says "the rest of it" in one token, removes the arithmetic rather than wrapping it in a `case when`, and keeps the translation short enough to read. Measured 2026-12-12 against the same LocalDB instance:

| T-SQL with the constant | result |
|---|---|
| `SubString(@e, 1 + 1, 2147483647)` | `''` |
| `SubString(@v, 5 + 1, 2147483647)` | `''` |
| `SubString(@v, 1 + 1, 2147483647)` | `b` |
| `SubString(@m, 2000000000, 2147483647)` where `@m` is `nvarchar(max)` | `''` - a start plus a length past the `int` range is clamped, not an overflow |
| `len(SubString(@x, 1 + 1, 2147483647))` where `@x` is 5000 characters of `nvarchar(max)` | `4999` |
| `SubString(@a, 0 + 1, 2147483647)` where `@a` is `varchar(50)` | `abcdef` - the single-byte column a deployment opts into with `Storage.NativeDomainName` |
| `(SubString(@a, 1, 1) + SubString(@a, 1 + 2 + 1, 2147483647))` | `adef`, which is `Remove("abcdef", 1, 2)` |
| `SubString(t, 1 + 1, 2147483647)` and `SubString(e, 1 + 1, 2147483647)` over an `ntext` column holding `abcdef` and `''` | `bcdef` and `''` - the line 824 case |

So each of the three maps keeps its shape and replaces only its length argument with `2147483647`. The three-argument `System.SubString(System.String, System.Integer, System.Integer)` map (line 712) needs no change: it passes the caller's length through, the engine refuses a negative length before the device sees it (`SubString("ab", 1, -1)` raises *length ('-1') must be a non-negative value*), and an over-long one agrees - the engine answers `b` for `SubString("ab", 1, 5)` and so does T-SQL.

Two things worth knowing while editing:

- This script is a template applied with `alter device` when the device is created, so the maps are written into a catalog then. An existing deployment picks the correction up when its device is recreated or its catalog rebuilt, not merely by installing a new build. That belongs in the migration note.
- `tests/goldens/devices/MSSQL/Query.Extend.OperatorTranslation.sql` holds no `SubString` expression, so no golden changes. Do not add a translation-golden case for this: a golden pins the text of the SQL, and what this ticket is about is whether the server accepts it, which only the live case below shows.

## The test it owes

The reproduction belongs in the case that already reads its expectation from the engine at run time and already walks a value list including the empty string: `LiveDeviceTest.EveryCharacterCountingMapReturnsWhatTheEngineReturns` (`tests/DAE.Server.Tests/LiveDeviceTest.cs` line 967, over `CharacterCountRows` at line 844 and `CharacterCountExpressions` at line 868). Appending to the expression list is the whole of it - every row is then asked the new expressions over both the Unicode and the single-byte column, and the engine's answer for the same value is the expectation.

Three expressions are enough, and each reaches the defect on a different row (indices picked so the *engine* never raises - a negative index would):

- `SubString({0}, 1)` - fails today on row 4, the empty string: `DataLength('') - 1` is `-1`.
- `SubString({0}, 3)` - fails today on row 9, `ab`, over the single-byte column, where `DataLength` is 2 and the length computed is `-1`; over the Unicode column the byte count hides it, which is itself worth having in the case.
- `Remove({0}, 0, 1)` - fails today on row 4 through the second arm of the `Remove` translation.

The case's name and the remark above `CharacterCountExpressions` both say "counts characters"; after this change these three maps count nothing. Amend that remark to say what the list is really about - maps whose translation does arithmetic over a value's length - rather than renaming the case.

## TODO

- Replace the length argument of the three live maps in `libraries/MSSQLDevice/Source/SystemCatalog.d4` (lines 713, 717 and 824) with `2147483647`, leaving the rest of each translation string, and the commented-out `IString` block, untouched. The file is tabs and CRLF - preserve its indentation, line endings and byte-order-mark state.
- Append the three expressions above to `CharacterCountExpressions` in `tests/DAE.Server.Tests/LiveDeviceTest.cs`, and amend that helper's `<remarks>` so it no longer claims every expression in it counts characters.
- Add one entry to `docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md` in the same commit: a substring or removal that starts at or past the end of a value now answers the empty string on a SQL Server device as the engine does, where the query failed with *Invalid length parameter passed to the LEFT or SUBSTRING function*; the `Look for` cell has no literal an application would contain, so use the `nothing literal - <how to tell instead>` form (an application calling `SubString` or `Remove` over a SQL Server device table where the position can reach the end of the value, or where the column can be empty), and the `What to do` cell says the correction reaches a deployment when its device is recreated or its catalog rebuilt. The page measured 3,178 words of its 4,000-word cap on 2026-12-12, so an entry fits; run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py` afterwards.
- `dotnet build Dataphor.slnx`.
- Run the targeted test: `sqllocaldb start MSSQLLocalDB`, set `DATAPHOR_TEST_MSSQL` to `Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI`, then `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LiveDeviceTest.EveryCharacterCountingMapReturnsWhatTheEngineReturns"`. Confirm it fails before the catalog edit and passes after - the case skips itself, rather than failing, when that variable is unset, so a run that reports no failures proves nothing until you have seen it skip or pass deliberately. Also run `MSSQLDeviceTranslationGoldenTests` and `DeviceTranslationGoldenTests`, which need no server, to show the goldens are unchanged. Name the filters you used in the handoff.
