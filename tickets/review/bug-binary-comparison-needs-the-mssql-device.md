description: A table whose key is a column of pictures or documents could hold only one row, and asking whether two such values differ failed with an internal error on a server set up for SQL databases without the SQL Server part loaded. The engine now has its own ordering for both kinds of value, so both work; this is the review of that change.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Runtime.Instructions/BinaryNodes.cs, src/engine/DAE/Schema/SystemCatalog.d4, libraries/SQLDevice/Documents/Register.d4, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLInstructionNodes.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/BinaryComparison.d4, tests/libraries/TestFramework.Coverage.Scripts/Documents/StreamValues.d4, tests/DAE.Server.Tests/coverage-manifest.json, tests/DAE.Server.Tests/ReferenceSignatureGoldenTest.cs, tests/goldens/reference/system-library, docs/reference/system-library/operators, docs/migration-notes/d4-language.md, docs/migration-notes/d4-language/server-links.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md
difficulty: medium
repro: verified
----
## What the defect was, in one paragraph

`src/engine/DAE/Schema/SystemCatalog.d4` declared `iEqual` for `Binary` and for `Graphic` and no ordering operator for either. Two things followed. The compiler infers a keyless table variable's key from every column that has an **exact** `iCompare` overload (`Compiler.SupportsComparison`, called from `Compiler.CompileTableVarKeys`), so a table whose only columns were of those types got `key { }`, which permits exactly one row. And because the engine offered no `iNotEqual(Binary, Binary)`, `<>` over two plain `Binary` values resolved through the conversion that `create type MSSQLBinary like System.Binary` gives and bound to `libraries/SQLDevice`'s declaration over a class in the **MSSQLDevice** assembly, so on a server carrying `SQLDevice` without `MSSQLDevice` it raised `Class alias "MSSQLDevice.MSSQLMSSQLBinaryNotEqualNode" not found` at run time.

## What landed

Both halves are in one commit, which is required: the engine half alone breaks `SQLDevice` registration.

**`src/engine/DAE/Runtime.Instructions/BinaryNodes.cs`** — six new `BinaryInstructionNode` subclasses beside `BinaryEqualNode`: `BinaryCompareNode`, `BinaryNotEqualNode`, `BinaryLessNode`, `BinaryInclusiveLessNode`, `BinaryGreaterNode`, `BinaryInclusiveGreaterNode`. `BinaryCompareNode` carries one `public static int Compare(Program, Schema.IDataType, object, object)` that the other five call. Two paths, as in `BinaryEqualNode`: a byte-array fast path when both operands are `byte[]`, otherwise a stream each (`program.StreamManager.Open(..., LockMode.Exclusive)` for a `StreamID`, else `((IScalar)DataValue.FromNative(...)).OpenStream()`), both closed in `finally`. Unsigned bytewise, shorter prefix first; nil propagating. `DAERegister.GetClasses` registers every `PlanNode` subclass of the assembly as `System.<name>`, so no registration edit was needed and the class aliases `System.BinaryCompareNode` and the rest exist.

**`src/engine/DAE/Schema/SystemCatalog.d4`** — twelve `create operator` lines (six operators × `Binary` and `Graphic`), each between its own operator group's `Money` and `Name` entry, which is where that group's `iEqual` entries for the two types already sat relative to `Name`; and twelve `grant usage ... to role User` lines, each in its group's alphabetical place (Binary before Boolean, Graphic between Decimal and Guid). Byte-order mark, tabs and CRLF preserved.

**`libraries/SQLDevice/Documents/Register.d4`** — the `iCompare(MSSQLBinary, MSSQLBinary)` declaration is commented out the way `iEqual`'s already was, and the other five now name `System.Binary*Node`, exactly as the neighbouring `SQLText` block names `System.String*Node`. A comment above the block says why. The type keeps its name, its tags and all seven operator signatures, and the seven `grant usage` lines are untouched. No byte-order mark, as before.

Why that combination and no other: `like System.Binary` generates the `iEqual` **and the `iCompare`** of the type it is like. Once the engine has `iCompare(Binary, Binary)`, the `like` clause generates `iCompare(MSSQLBinary, MSSQLBinary)` too, and the script's own declaration of it then fails registration with *The operator "SQLDevice.iCompare" already has a definition for the signature*. Deleting the whole block instead fails at `grant usage on iNotEqual(MSSQLBinary, MSSQLBinary)`, because `like` does not generate the five derived operators.

**`libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLInstructionNodes.cs`** — two `NOTE:` comments, no code change. The first says why the seven `MSSQLDevice.MSSQLMSSQLBinary*Node` classes stay (registered D4 class names an application's own script could name). The second is a tripwire: that `Compare` and the engine's are now two implementations of one ordering with nothing holding them in agreement, which costs nothing while neither changes.

## One claim in the implement ticket was wrong, and the script says so

The ticket said the stream branch of `Compare` is reached only by a large value. Measured 2026-12-08 with `Diagnostics.StreamCount()` through `dataphor d4 run --in-process`:

- a value a script **selects** (`Binary('AAEC')`) held in a variable takes out one stream **at every size**, so comparing two such variables walks two streams — the small cases reach the stream branch too;
- a value read back out of a **table column** into a variable takes out **no** stream at every size, a 10,800-byte value included, so comparing two of those takes the byte-array branch.

So size is not what selects the branch; where the value came from is. `BinaryComparison.d4` is written against that, and its header paragraph records the measurement. The byte-array branch would have had **no coverage at all** under the ticket's reading.

## The test added, block by block

`tests/libraries/TestFramework.Coverage.Scripts/Documents/BinaryComparison.d4`, with `{ "script": "BinaryComparison", "status": "pass" }` in `tests/DAE.Server.Tests/coverage-manifest.json` (the only registration a coverage script needs; the library's `.d4l` lists no documents). Each block and what it pins:

| Block | What fails if it regresses |
|---|---|
| two-row table literal over one `Binary` column, and the same for `Graphic` | the arm-2 reproduction: the inferred key is empty again, so the second row is a duplicate-key violation |
| a duplicate is still refused, and a second distinct value still accepted | **not in the ticket's list.** The mirror image: a sort whose comparison never answered 0 would let a keyless `Binary` table hold two rows with the same value, and nothing else in the script would show it, because every other block compares values that differ |
| `Script('<table>')` over three keyless tables — `{ B : Binary }`, `{ G : Graphic }`, `{ I : Integer, B : Binary }` | the mechanism: the key must be `key { .B }`, `key { .G }`, `key { .I, .B }`. This is what would silently regress; the row-count blocks only fail once a key has gone wrong in a way that costs a row |
| `TestBinaryComparison` over ten pairs of selected values, each operator checked against the `?=` answer | the six operators drifting apart from each other or from `=`. The pairs are: equal, a value against itself, differing last byte both ways, a prefix both ways, **0x7F against 0x80 both ways** (a signed byte comparison answers the other way), 0x00 against 0xFF both ways, and a pair of different lengths already differing inside the shorter one |
| the same operator over a 10,800-byte value, including the pair differing only in their last byte | a comparison that stopped early or compared only lengths. Built from 18-byte fragments the way `StreamValues.d4` builds its large values |
| values read out of a table column, small and large, and one of each | the byte-array branch and the mixed branch (`DataValue.FromNative(...).OpenStream()` over the operand that has no stream) |
| nil on all seven operators, both operand positions, asserted with `IsNil` | nil propagation. Asserted with `IsNil` because a comparison with a nil operand yields nil, so `if (LA <> LNil) then raise` would never fire |
| `order by { B }` over five values | the ordering end to end: `AQ== AQIC AQID fw== gA==` — bytewise, shorter prefix first, unsigned |
| one `Graphic` pass over every operator | the declarations, which is all this needs to be: `Binary` and `Graphic` share their nodes, as `StreamValues.d4` records |

Every block records `StreamCount()` before and asserts it back afterwards, and the script asserts its own total at the end, so a comparison that held a stream open fails here rather than in whatever ran next. No C# fixture was added, and nothing was added to `TestFramework.Coverage.Devices` — device case 70 is the device-side assertion and it already exists.

`tests/libraries/TestFramework.Coverage.Scripts/Documents/StreamValues.d4` — the paragraph at its former lines 132-137 explaining the `not(A = B)` workaround is replaced by four lines saying the script was written that way and why it no longer needs to be, and the three comparisons that read naturally as `<>` now are (`LCopy <> LB`, `LLeft <> LLeft`, `LCopy <> LG`, the last of which exercises `iNotEqual(Graphic, Graphic)` from a script already in the suite). The assertions that read *unequal* and were already written with `=` are left alone — rewriting them as `not(A <> B)` would be worse, not better.

## Two judgement calls the reviewer should weigh

**The six reference pages were all updated, iCompare.md included.** `ReferenceSignatureGoldenTest` reported five pages as disagreeing with the catalog and nothing recording it; `System.iCompare.md` was absorbed by its existing `TagsOlderThanTheProduct` entry, as the implement ticket predicted. The ticket's recommendation was to append the two new declarations to each page and let the text comparison pass rather than file a table entry, and that is what landed — but it was applied to `System.iCompare.md` too, which the ticket did not require. The reason: an entry permits a block to differ for *any* reason, so leaving iCompare.md alone would have hidden its two missing overloads behind a tag entry, and a reader of that page would be told the product has 17 overloads when it ships 19. Its entry still holds (its `UserID` line says `tags` where the catalog says `static tags`), and the pass is green. **No table entry and no new difference family was needed**, and the recorded 214-agree / 76-differ counts in the class remarks are unchanged, because the other five pages agreed before and agree now.

**`docs/migration-notes/d4-language.md` had to be cut before its entry would fit.** It stood at 3,893 words against the record's 4,000-word gate (`tools/docs-size-check`), so an entry of any useful length would have failed CI's docs workflow. `tools/docs-migration-notes/README.md` names this page as the one that would want a third child and says the cut is made *before* the append that breaks the gate, with `security-admin-password-warning` as the worked example. So:

- new child `docs/migration-notes/d4-language/server-links.md` (3 entries, 892 words) — the three server-link entries moved off the parent byte for byte: the secured-connection tags, `drop server` / `alter server` / the link user operators, and the statement that no longer fails on a dead link. The parent's `drop device, alter device, drop server, …` entry stays where it is, because its subject is the plan cache rather than links.
- the parent is at 3,471 words with the new entry in it.
- `tools/docs-migration-notes/pages.tsv`: the three moved keys repointed, one line added for the new entry.
- linked from `docs/migration-notes.md` and `docs/README.md` (both checked by `check_notes.py`), listed in `tools/docs-migration-notes/README.md`'s children table, and added to the sub-page list in `docs/migrating-to-4.0.md` line 71.
- `tools/docs-migration-notes/README.md`'s two paragraphs about which pages have been cut and which will want the next child were rewritten, and its record size updated to 259 entries over 20 pages. `extensions-user-interface.md` (3,786 words, no child) is now the page named as wanting the next one.
- `tools/docs-migration-notes/split_record.py` was **not** extended with the new child. It re-verifies the *original* split from the pre-split revision; `deployment-and-hosting/installing-and-the-service.md` already sits outside its list for the same reason.

Nothing was reassigned between pages, and `split_record.py --dry-run` was not run (it needs the pre-split revision and proves nothing about a later child).

## The behaviour change, declared

`create table T { I : Integer, B : Binary };` inferred `key { .I }` and now infers `key { .I, .B }` — a **weaker** constraint, so a table that refused two rows sharing an `I` now accepts them if their `B` differs. Where the column is the only one the change is strictly a repair (`key { }` → a real key). The migration-notes entry carries both, names `create table`, `Binary`, `Graphic` and `MSSQLBinary` in its `Look for` cell, and says the second thing the ticket required: `SystemCatalog.d4` runs only on a first-time run for a given catalog store (`Engine.RegisterCatalog`, guarded by `_firstRun`), so an existing instance keeps the old operator set until its catalog is rebuilt from scripts.

Nothing else on the compatibility list moved: no signature changed, no class alias was removed, no file format, no error code, no WCF contract, no port.

## What was measured, and how

All of it through `artifacts/layout/debug/bin/dataphor.exe d4 run --in-process` over a copy of `artifacts/layout/debug/Libraries` in a temporary instance directory, 2026-12-08:

- bare server, no library: the two-row `Binary` table literal builds; `BOnlyProbe` infers `key { .B }`, `GOnlyProbe` `key { .G }`, `BIProbe` `key { .I, .B }`; `<>`, `?=`, `<`, `>=` all answer on plain `Binary` and `<>` on `Graphic`; `?=` is 0 on equal values and -1 on a prefix.
- `RegisterLibrary('SQLDevice')` on a fresh instance: **registers**, `<>` on plain `Binary` answers, and `SQLDevice.MSSQLBinary`'s `<>` and `?=` answer.
- `RegisterLibrary('MSSQLDevice')` on top: registers, and `MSSQLBinary`'s `<>`, `<`, `>=` and `?=` all answer; a `SQLDevice.MSSQLBinary`-only table infers `key { .M }`. That registration runs `libraries/MSSQLDevice/Source/SystemCatalog.d4`, whose seven `SQLDevice.<op>(MSSQLBinary, MSSQLBinary)` device maps are unchanged and all still resolve.
- 10,800-byte selected values: `?=` answers -1 on the last-byte-changed pair and -1 against a longer value it is a prefix of, nil propagates, and `StreamCount()` is the same before and after the comparisons, holding only the three live variables' streams.
- `order by { B }` over a `Binary` column: `AQ== AQIC AQID` — bytewise, shorter prefix first.

## Tests run, with their filters

Built first (`dotnet build Dataphor.slnx`, 0 errors, 204 warnings, none in the changed files).

- `--filter "Name=BinaryComparison"` — 1 passed.
- `--filter "Name~ReferenceSignature"` — 4 passed, after `DATAPHOR_UPDATE_REFERENCE_GOLDENS=1` regenerated six operator goldens and `operator-inventory.txt` (`iCompare` 17 → 19, the other five 16 → 18; `iEqual` unchanged at 24) and the diff was read: two added declarations per file, between Money and Name, and nothing else. No system table page changed.
- `--filter "Name=StreamValues|Name=Serialization|Name=SerializationTypes|Name=JoinKeyInference|Name=KeyAffectingUpdate|Name=Sorts|Name=Types|Name=Devices|Name=DeferredConstraintsWithKeys|Name=ScanTable"` — 9 passed, `Serialization` skipped as its recorded known failure against `test-pre-3-1-scripts-policy`. 43 s.
- `--filter "FullyQualifiedName~ParserRoundTripCorpusTest"` — 700 passed, 19 skipped, 719 total, so the new script and the changed `SystemCatalog.d4` round-trip.
- **Two fixtures beyond the ticket's list, because a key-inference change reaches them directly**: `--filter "FullyQualifiedName~DeviceTranslationGolden"` (10 passed — the SQL a device would send is unchanged) and `--filter "FullyQualifiedName~FrontendDerivationGoldenTest"` (3 passed, one of which derives all 416 surfaces — no carried library has a keyless table variable with a `Binary` or `Graphic` column, so no derived form moved).
- `python tools/docs-migration-notes/check_notes.py` — 259 entries on 20 pages, 0 errors. `python tools/docs-size-check/check_size.py` — 44 files, 0 over. `python tools/docs-link-check/check_links.py` — 4,163 links, 0 errors. `python -m unittest discover -s tools/docs-migration-notes` — OK.

No pre-existing failure was met, so `tickets/.pre-existing-error.md` was not written.

## Not done, and why

**`LivePGSQLDeviceTest` was not run, so the known-failure family naming this slug at `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs:295` is left in place.** No PostgreSQL and no SQL Server is reachable from this machine: `DATAPHOR_TEST_PGSQL` and `DATAPHOR_TEST_MSSQL` are unset and `docker version` does not answer within two minutes — the same state the implement ticket recorded. The reasoning for whoever can run it is unchanged and still `static`: neither device maps `System.Binary`'s comparison operators, so the key check's `iEqual(System.Binary, System.Binary)` is evaluated in the engine rather than pushed into SQL, which is already how corpus cases 63-69 compare a `Binary` read back from a device table and they pass live. The expectation is that device case 70 passes with no device change. **A reviewer with a PostgreSQL server should run `DATAPHOR_TEST_PGSQL=... dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest"` and drop that family entry if case 70 passes**; if it does not, the missing device maps are the next place to look.

**No device operator maps for `System.Binary`'s comparisons** in either SQL device, per the ticket's scope. Without them the comparison is done in the engine, which is correct, just not pushed down — including the new `iCompare`, so an `order by` on a device table's `Binary` column sorts in the engine.

**`SQLDevice.MSSQLBinary` is unchanged.** `bug-mssql-binary-column-cannot-take-a-value` owns the question of removing it and says it needs the `blocked/` route.

**The `MSSQLDevice.MSSQLMSSQLBinary*Node` classes are kept.** Registered D4 class names.

## Where to look hardest

- `BinaryCompareNode.Compare`'s two branches and the three ways an operand arrives (`byte[]`, `StreamID`, a native value neither). The third reaches `DataValue.FromNative(...).OpenStream()` and the `IScalar` it builds is not disposed — which is exactly what `BinaryEqualNode` has always done, and `StreamCount()` showed no leak either side of a mixed comparison, but it is the line to read twice.
- Whether `iCompare = 0` and `iEqual` can ever disagree. They are separate implementations (`BinaryEqualNode` has its own loop) and the key check uses `iEqual` while key *inference* uses `iCompare`, so a disagreement would make a table that could hold a row it then could not find. The duplicate-key block is what pins it from D4.
- The migration-notes page cut: whether server links are the right three entries to move off `d4-language.md`, and whether the child's scope sentence covers them.
- Whether appending this port's additions to six published reference pages is the call the project wants, against the fixture's standing rule that the pages are the 3.x baseline. Both the family doc comment and the class remarks now say what was done and why; if the answer is no, the alternative is a new difference family (not `OverloadsAddedAfterPublication`, whose whole content is the claim that the port added none) and six entries.
