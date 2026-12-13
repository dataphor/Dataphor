description: A substring or removal that starts at the end of a piece of text used to make a query fail when the table lived in a SQL Server database, where Dataphor itself answers the empty string. Three of the translations the SQL Server device uses now ask for a length that cannot go negative.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LiveDeviceTest.cs, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, tools/docs-migration-notes/pages.tsv
difficulty: easy
----
## What changed

Three operator maps in `libraries/MSSQLDevice/Source/SystemCatalog.d4` computed the length argument of T-SQL's `SUBSTRING` by subtracting the caller's position (and, for `Remove`, the count too) from `DataLength` of the value. That subtraction goes negative whenever the position reaches the end of the value - an empty column, or a position at or past the end - and T-SQL refuses a negative length outright, so the query failed with *Invalid length parameter passed to the LEFT or SUBSTRING function* where the engine answers the empty string and does not raise.

Each of the three now passes T-SQL's largest integer, `2147483647`, as the length, which means "the rest of the value": `SUBSTRING` clamps a length longer than what remains.

- `System.SubString(System.String, System.Integer)`
- `System.Remove(System.String, System.Integer, System.Integer)` - second arm only; the first arm already passed the caller's position through
- `SQLDevice.SubString(SQLDevice.SQLText, System.Integer)` - the same over the device's unbounded text (`ntext`)

A seven-line comment above the first of them carries the why: what the constant means, what the subtraction did, and - because the previous ticket on this file was about byte counts - the explicit instruction **not** to narrow these to a true character count. A length larger than what remains is what makes T-SQL return the rest of the value, so a true character count would make this defect more reachable, not less.

Nothing else changed. The three-argument `SubString` maps pass the caller's length through and the engine refuses a negative one before the device sees it. The commented-out `System.IString` block lower in the file was left alone (it computes with `Len`, not `DataLength`, so the edit could not reach it even by accident, and nothing registers it). The PostgreSQL device passes no computed length at all and was not touched.

## Tests

| test | what it verifies |
|---|---|
| `LiveDeviceTest.EveryCharacterCountingMapReturnsWhatTheEngineReturns` - three expressions appended to `CharacterCountExpressions` (`SubString({0}, 1)`, `SubString({0}, 3)`, `Remove({0}, 0, 1)`) | the reproduction. Each row's value is asked of both the Unicode and the single-byte column through the device, and of the engine as a literal, and the two answers must match. `SubString({0}, 1)` and `Remove({0}, 0, 1)` reach the defect on row 4, the empty string; `SubString({0}, 3)` reaches it on row 9, `"ab"` over the single-byte column, where `DataLength` is 2 rather than 4. |

No new fixture and no new golden case: a translation golden pins the *text* of the emitted SQL, and what this ticket is about is whether the server accepts it, which only the live case shows. `tests/goldens/devices/MSSQL/Query.Extend.OperatorTranslation.sql` holds no `SubString` expression, so no golden changed - and the golden fixtures were run to show that.

That helper's `<remarks>` was amended: the list is no longer "every expression that counts characters" but the maps whose translation does arithmetic over a value's length, which is the shape that has now gone wrong twice. The case keeps its name, per the fix ticket.

### What was run

Built `dotnet build Dataphor.slnx` (0 errors) before each run.

- `--filter "FullyQualifiedName~LiveDeviceTest.EveryCharacterCountingMapReturnsWhatTheEngineReturns"`, with `DATAPHOR_TEST_MSSQL` set to `Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI` against SQL Server 2016 LocalDB. **Both directions were seen**, which matters here because the case ignores itself when that variable is unset: with the three maps reverted to the old subtraction *and the solution rebuilt*, it fails with `SqlException: Invalid length parameter passed to the LEFT or SUBSTRING function`; with the correction in place it passes.
- `--filter "FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|FullyQualifiedName~DeviceTranslationGoldenTests"` - 14 passed, goldens unchanged.

**One thing worth knowing before you run this yourself.** `SystemCatalog.d4` is an *embedded resource* of `AlphoraMSSQLDevice.dll`, not a file read off disk at run time. A `dotnet test --no-build` after editing that script therefore runs the previous build's catalog and tells you nothing - the first "before" run here passed for exactly that reason. Rebuild between an edit to that file and the test.

## Known gaps, honestly

- **The migration note's claim about when a deployment picks the correction up is reasoned, not measured.** The script is a template applied with `alter device` when the device is created, so the maps are written into a catalog at that moment; the note says an existing deployment therefore needs its device recreated or its catalog rebuilt. That follows from how the script is applied, but no upgrade of an existing catalog was performed to watch it happen.
- **The constant was verified against SQL Server 2016 LocalDB only** (the measurements in the fix ticket, re-confirmed by the test run). The clamping behaviour of `SUBSTRING` with an over-long length is documented T-SQL and is very old, but no other server version was tried.
- **Row 9 is the only row that reaches the `SubString({0}, 3)` arm through the single-byte column**, so the new expressions' coverage of the single-byte path is one row wide. That is inherent to reusing the existing row list rather than a gap introduced here.
- The live case ignores itself without `DATAPHOR_TEST_MSSQL`, so CI's run of it proves nothing about this fix unless CI sets that variable. Worth a glance when reading the CI result for this commit.

## Documentation

One entry appended to `docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md` (now 8 entries), with its `pages.tsv` assignment line (key `a78f3bcaa7f5`). `python tools/docs-migration-notes/check_notes.py` reports 326 entries on 30 pages, 0 errors; `python tools/docs-size-check/check_size.py` reports 58 files checked, 0 over the limit. The `Look for` cell uses the `nothing literal` form - there is no string an application would contain that distinguishes an affected call from an unaffected one - and names the failure message instead, which is what an affected application's author will actually have seen.

No architecture page changed: the fix corrects a translation, it does not change how anything fits together.

## What a reviewer might want to look at

- The wording of the new comment block in the `.d4`, which is the only place the "do not narrow this to a character count" constraint is recorded. If it reads as advice rather than as an instruction, the next ticket on this file will undo this one.
- Whether three expressions is the right number in `CharacterCountExpressions`. Every expression in that list is evaluated for every row and every column, so each one added costs a round trip per row per column; three was chosen as the smallest set that reaches all three corrected maps.
