description: A substring or removal that starts at the end of a piece of text used to make a query fail when the table lived in a SQL Server database, where Dataphor itself answers the empty string. Three of the translations the SQL Server device uses now ask for a length that cannot go negative.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LiveDeviceTest.cs, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, tools/docs-migration-notes/pages.tsv
----
## What landed

Three operator maps in `libraries/MSSQLDevice/Source/SystemCatalog.d4` computed the length argument of T-SQL's `SUBSTRING` by subtracting the caller's position (and, for `Remove`, the count as well) from `DataLength` of the value. That subtraction goes negative whenever the position reaches the end of the value - an empty column, or a position at or past the end - and T-SQL refuses a negative length outright, so the query failed with *Invalid length parameter passed to the LEFT or SUBSTRING function* where the engine answers the empty string and does not raise.

Each of the three now passes T-SQL's largest integer, `2147483647`, as the length, which means "the rest of the value": `SUBSTRING` clamps a length longer than what remains.

- `System.SubString(System.String, System.Integer)`
- `System.Remove(System.String, System.Integer, System.Integer)` - second arm only; the first arm already passed the caller's position through
- `SQLDevice.SubString(SQLDevice.SQLText, System.Integer)` - the same over the device's unbounded text (`ntext`)

A comment above the first of them records what the constant means, what the subtraction did, and - because the previous ticket on this file was about byte counts - that these must not be narrowed to a true character count, a length larger than what remains being exactly what makes T-SQL return the rest of the value.

Three expressions were appended to `CharacterCountExpressions` in `tests/DAE.Server.Tests/LiveDeviceTest.cs` (`SubString({0}, 1)`, `SubString({0}, 3)`, `Remove({0}, 0, 1)`), which asks each of them of both the Unicode and the single-byte column through the device and of the engine as a literal and requires the two answers to match. One entry was appended to `docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md` with its `pages.tsv` assignment line.

See `ticket(implement): bug-a-device-substring-past-the-end-of-a-value-fails` for the implementation, and `ticket(fix): bug-a-device-substring-past-the-end-of-a-value-fails` for the measurements the maps were chosen from.

## Review findings

### Read and re-derived, independent of the handoff

- **The engine's contract.** `StringSubStringNode` in `src/engine/DAE/Runtime.Instructions/StringNodes.cs` clamps the start index into `[0, Length]` and returns the remainder, so the empty string past the end and the whole value for a negative position. `StringRemoveNode` clamps the start index the same way and then clamps the length. The corrected maps agree with both, including for a negative position on the two-argument `SubString`, which was not part of the ticket and which the fix happens to make right.
- **No case that worked before answers differently.** Every position the old subtraction produced a non-negative length for was already a length at or beyond what remained, which `SUBSTRING` clamped; the constant is the same clamp reached directly.
- **The third map was untested and is now verified.** Nothing in the suite exercises `SQLDevice.SQLText` - the device's `ntext` type has no test anywhere, which is a gap that predates this ticket - so the `ntext` arm was taken to the server by hand: `SubString(<ntext>, 1, 2147483647)`, `SubString(<ntext>, 4, 2147483647)` and the corrected `Remove` shape, over an empty value, a two-character value and a six-character value, on SQL Server 2016 LocalDB. Every answer is the engine's, and the clamp works on `ntext` exactly as on `nvarchar`. The handoff's claim for this map was reasoned rather than measured; it is measured now.
- **The `System.IString` block really is inert.** Lines 860-936 of the script are inside a `/* */` block comment, so the `Len`-based maps there could not be reached by the edit, as the handoff says.
- **Every map in the live block that does arithmetic over a value's length is covered by the test list.** Those are `Length`, the four `PadLeft`/`PadRight` maps, the two-argument `SubString` and `Remove`; `iIndexer`, `Insert`, `IsUpper`, `IsLower` and the three-argument `SubString` only offset the position and do no length arithmetic. The remark's description of the list is accurate.
- **The device-coverage corpus did not shift.** Its `failed to throw on` family is exactly the fourteen cases its comment names (509, 724, 725, 770, 772, 773, 922, 923, 931, 932, 945, 946, 949, 950) and the roll-up is the same 962/899/63 recorded before the change, so no corpus case flipped in either direction. Worth knowing for the next ticket here: the corpus's own out-of-range `SubString` and `Remove` checks never reached this defect, which is why the live C# case was the right place for the reproduction.

### Fixed in this pass

- **The migration note's `Look for` cell said `nothing literal` where there are literals.** An affected application contains `SubString` or `Remove`; what it does not contain is anything distinguishing a call over a device column from one over an engine value. That is the situation the `Decimal` entry three rows above handles by naming the literal and explaining the narrowing in the cell, and `tools/docs-migration-notes/README.md` reserves the `nothing literal` form for an entry with nothing greppable. The cell now names the two operators and says the device the table is held in is what to check next to each hit; the entry's key is a hash of the Change cell only, so `pages.tsv` is unchanged. `check_notes.py` reports 326 entries on 30 pages, 0 errors, with the `nothing literal` count down from 25 to 24.

### Filed as a ticket

- **`tickets/fix/bug-a-device-text-position-outside-the-value-answers-wrongly.md`** - the mirror of this defect, which this ticket's scope did not cover and which is worse. The engine clamps the caller's position in both directions for all four of these operators; the maps clamp in neither. Measured on SQL Server 2016 LocalDB: `Insert(Col, Length(Col), "XY")` - plain appending - answers **nil** on the device where the engine answers the joined text, because `STUFF` is null for a start position past the last character; `SubString(Col, -1, 3)` answers two characters where the engine answers three; and `Remove(Col, -1, 1)` fails the query with the same message this ticket was about. A negative position needs no unusual input - `IndexOf` and `Pos` answer -1 for a pattern that is not there, and both are pushed into the device - and the appending case needs no negative number at all. The ticket also carries two corrections it has to make: the PostgreSQL device's maps have the same shape and were not measured, and the `KnownFailureFamilies` comment describes corpus case 509 as a case where the device and the engine agree, which this measurement shows they do not.
- Filed as one ticket with three arms rather than three tickets, and at the level of the missing rule rather than the instances: the root cause is one, that the maps do not pull the position inside the value the way the engine's nodes do.

### Checked and deliberately left alone

- **`docs/reference/system-library/operators/System.SubString.md` does not record the clamping** this whole ticket turns on. Documenting the engine's contract there would be worth doing, but this change did not alter engine behaviour, so the page is not out of date - it is merely incomplete, and in the same way for every operator in that family. Left for whoever edits that set, not folded in here.
- **`tests/DAE.Server.Tests/LiveDeviceTest.cs` is 1,434 lines**, measured with `wc -l`, of which this change added fifteen. There is no file-size rule in `AGENTS.md` and the file is one fixture of cohesive live cases; not this ticket's debt.
- **The three new test expressions cost one round trip per row per column each**, 11 rows over 2 columns. Three is the smallest set reaching all three corrected maps on the rows that exist, and the two `SubString` entries reach the defect on different rows, so none is redundant. No test was cut and none added: the reproduction was already at the lowest layer that shows the behaviour, and a translation golden pins emitted SQL text rather than whether the server accepts it.

### Corrections to the handoff, neither of them behavioural

- The handoff says of the three-argument `SubString` maps that "the engine refuses a negative one before the device sees it". The engine does not validate anything in advance: its node throws from `String.Substring` when it evaluates one itself, and when the expression is pushed down the node never runs at all - the server refuses it instead, with the same message. Both ends fail, so there is no divergence, but not for the stated reason.
- The handoff lists "the migration note's claim about when a deployment picks the correction up is reasoned, not measured" as a gap. It is the same claim the three entries above it on that page make about operator maps being catalog data, so it is the page's established account rather than a new assertion; no upgrade was performed here either.

### Nothing found

- No resource, cleanup, type-safety or concurrency finding: the change is one token in each of three catalog-script literals and three lines in a test's data list, and touches no code path that holds a resource.
- No DRY finding beyond one the script cannot fix: the constant is written out three times because a translation string is catalog data and cannot be factored out, which the comment above the first occurrence already says.

## Tests run

Built `dotnet build Dataphor.slnx` first: 0 errors, 203 warnings (unchanged).

One set, one ring wider than the implement stage's single case, with `DATAPHOR_TEST_MSSQL` set to `Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI` so the live cases actually ran rather than ignoring themselves:

```
dotnet test tests/DAE.Server.Tests/DAE.Server.Tests.csproj --no-build \
  --filter "FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests"
```

22 passed, 0 failed, 1 m 50 s. The one skip is `LiveDeviceTest.TheDeviceCoverageCorpusRunsAgainstTheServer` from a run made before the environment variable was set; it was then run on its own and passes, and its roll-up is the one quoted above. `LiveDeviceTest` is the fixture the change touches and the whole SQL-device neighbourhood a regression here would show up in; the two golden fixtures are the other half of the pair that pins what this device pushes into the server. No engine area is in the diff, so no coverage script was re-run beyond the corpus the live fixture drives, and the part commands were not needed - nothing in the diff is build or test infrastructure, lexer, parser or compiler.

The documentation checks: `python tools/docs-migration-notes/check_notes.py` reports 326 entries on 30 pages, 0 errors; `python tools/docs-size-check/check_size.py` reports 58 files checked, 0 over the limit.

No pre-existing failure surfaced, so `tickets/.pre-existing-error.md` was not written.

## Known gaps carried forward

- The constant was verified against SQL Server 2016 LocalDB only, for both the `nvarchar` and the `ntext` arms. `SUBSTRING` clamping an over-long length is long-standing documented T-SQL; no other server version was tried.
- The live case ignores itself when `DATAPHOR_TEST_MSSQL` is unset, so CI's run of it proves nothing about this fix unless CI sets that variable.
- Row 9 is the only row reaching the `SubString({0}, 3)` arm through the single-byte column, so that path's coverage is one row wide - inherent to reusing the existing row list.
- Nothing anywhere exercises `SQLDevice.SQLText`, the device's `ntext` type. This ticket's arm over it was verified by hand rather than by a test, and the same is true of every other map on that type.
