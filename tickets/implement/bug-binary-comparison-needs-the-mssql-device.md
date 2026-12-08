description: A table whose key is a column of pictures or documents can hold only one row - a second, different value is refused as a duplicate - and on a server set up for SQL databases without the SQL Server part loaded, asking whether two such values differ fails with an internal error instead of answering. Both happen because the engine has no way to put two such values in order, and this ticket gives it one.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Schema/SystemCatalog.d4, src/engine/DAE/Runtime.Instructions/BinaryNodes.cs, libraries/SQLDevice/Documents/Register.d4, tests/libraries/TestFramework.Coverage.Scripts/Documents/StreamValues.d4, tests/DAE.Server.Tests/coverage-manifest.json, tests/DAE.Server.Tests/ReferenceSignatureGoldenTest.cs, tests/goldens/reference/system-library/operators, docs/migration-notes/d4-language.md
difficulty: medium
repro: verified
----
## Read the slug as historical

The slug says "needs the MSSQL device" and that is wrong; it is kept because it is cited from five places outside this ticket (`tests/libraries/TestFramework.Coverage.Scripts/Documents/StreamValues.d4`, `tests/DAE.Server.Tests/LiveDeviceTest.cs`, `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`, `docs/modernization-plan.md` and three other tickets), and renaming it would be churn through all of them. The cause is in the engine and reproduces with no device library registered at all.

## One root cause

`src/engine/DAE/Schema/SystemCatalog.d4` declares `iEqual(Binary, Binary)` and `iEqual(Graphic, Graphic)` and **no ordering operator for either type** - no `iCompare`, `iNotEqual`, `iLess`, `iInclusiveLess`, `iGreater` or `iInclusiveGreater`. The 3.x reference pages say the same (`docs/reference/system-library/operators/System.iCompare.md` lists seventeen overloads and neither type is among them), so this is a defect the port inherited and not one it introduced.

Two visible consequences follow from that one gap, and this was measured rather than inferred (2026-12-08, `modernization` at `3803fd2c`, through `artifacts/layout/debug/bin/dataphor.exe d4 run --in-process`):

**A key that has no columns.** When a table variable is declared with no `key` clause, the compiler infers one from every column that supports comparison - `Compiler.CompileTableVarKeys`, which asks `Compiler.SupportsComparison` per column, and that asks for an **exact** `iCompare` overload (`new OperatorBindingContext(..., "iCompare", ..., isExact: true)` at `src/engine/DAE/Compiling/Compiler.cs:3234`). For `Binary` and `Graphic` there is none, so such a column is left out of the key. A table whose *only* columns are of those types therefore gets `key { }`, which permits exactly one row:

```
create table BOnlyProbe { B : Binary };   -->   key {  }
create table GOnlyProbe { G : Graphic };  -->   key {  }
create table BKeyProbe { I : Integer, B : Binary };  -->  key { .I }
```

and so

```
var LT : table { B : Binary } := table { row { Binary('0001') B }, row { Binary('0002') B } };
```

fails with `Runtime error: Internal Index Error: "Duplicate key violation."` on a **bare** server - no library registered, no device in the picture. Registering `SQLDevice` changes nothing about this: the exact resolution never sees `SQLDevice.MSSQLBinary`'s overloads, and the key is still `key { }` (measured both ways).

**An operator pointing at an assembly that need not be loaded.** `libraries/SQLDevice/Documents/Register.d4:48` declares `create type MSSQLBinary like System.Binary` and then six comparison operators over classes in the **MSSQLDevice** assembly (`MSSQLDevice.MSSQLMSSQLBinaryNotEqualNode` and five siblings, in `libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLInstructionNodes.cs`). `libraries/SQLDevice/SQLDevice.d4l` requires only `System` and `Connection`, so a server can have the shared library and not the SQL Server one. `like System.Binary` gives `MSSQLBinary` conversions to and from `Binary`, and because the engine offers no `iNotEqual(Binary, Binary)` at all, the compiler resolves `<>` on two plain `Binary` values through that conversion and binds to the `MSSQLBinary` overload. At run time:

```
Class alias "MSSQLDevice.MSSQLMSSQLBinaryNotEqualNode" not found.
```

`=` is unaffected - `iEqual(Binary, Binary)` is an exact match. Everything else (`<>`, `<`, `>`, `<=`, `>=`, `?=`, and ordering by such a column) takes the broken route. That is the configuration the engine's own coverage harness runs in, which is how it was found: `StreamValues.d4` had to be written with `not(A = B)` throughout and its comment at line 132 says so.

## Four recorded instances, all of this one cause

- A bare in-process server: the table literal above.
- A server with `SQLDevice` registered and `MSSQLDevice` not: the class-alias error above.
- The SQL Server device's coverage corpus, live (verified 2026-11-25, SQL Server 2016 LocalDB): device case 70 in `tests/libraries/TestFramework.Coverage.Devices/Documents/InsertDeviceCase.d4` creates `ListBinaryTestTable` through `CreateListTable({"Binary"})` - which emits `create table ListBinaryTestTable { Binary1 : Binary };`, **no key clause** - inserts one value and asserts that the *same* value is refused and a *different* one accepted. The different one is refused: `Violation of insert transition for constraint "Key" defined on table "...ListBinaryTestTable"`. That is the empty key again, on a device table.
- The same case on the PostgreSQL device, identically, on PostgreSQL 13, 14, 16 and 18 (verified 2026-11-26, `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`). The two devices share only `libraries/SQLDevice` and the engine, which is the evidence that nothing device-specific is involved.

## The fix, prototyped and measured

The shape is the fourth of the four the previous stage listed - give the engine its own `Binary` and `Graphic` comparisons - plus the one edit that shape forces in `SQLDevice`. **Both halves must land in the same commit**: the engine half alone breaks `SQLDevice` registration, measured (see *The ordering the `like` clause forces* below).

A prototype of exactly this was built, built clean and driven on 2026-12-08; it was reverted before this ticket was written, so the tree is at `3803fd2c` behaviour. What it produced is recorded below so that implementation re-measures rather than re-derives.

**Engine, `src/engine/DAE/Runtime.Instructions/BinaryNodes.cs`.** Six new `BinaryInstructionNode` subclasses beside the existing `BinaryEqualNode`: `BinaryCompareNode`, `BinaryNotEqualNode`, `BinaryLessNode`, `BinaryInclusiveLessNode`, `BinaryGreaterNode`, `BinaryInclusiveGreaterNode`. `DAERegister.GetClasses` (`src/engine/DAE/Register.cs`) registers every `PlanNode` subclass of the assembly as `System.<name>`, so the class aliases `System.BinaryCompareNode` and the rest come for free with no registration edit.

`BinaryCompareNode` carries one `public static int Compare(Program, Schema.IDataType, object, object)` that the other five call, with the two shapes a binary value arrives in handled the way `BinaryEqualNode` already handles them: a fast path when both operands are `byte[]`, otherwise a stream each (`program.StreamManager.Open(..., LockMode.Exclusive)` for a `StreamID`, else `((IScalar)DataValue.FromNative(...)).OpenStream()`), both closed in `finally`. The ordering is **unsigned bytewise, shorter prefix first** - `ReadByte` returning -1 at the end of the shorter stream compares below any byte, which is what the `byte[]` path's length tie-break must also do. Nil propagates, as everywhere else (`#if NILPROPOGATION`).

That ordering is not a choice made here by fiat. It is the ordering of the only implementation in the tree (`MSSQLMSSQLBinaryCompareNode.Compare`), of SQL Server's `varbinary`/`image` and of PostgreSQL's `bytea`, and it agrees with `BinaryEqualNode` - which matters more than any of those, since `iCompare = 0` and `iEqual` must never disagree.

**Engine, `src/engine/DAE/Schema/SystemCatalog.d4`.** Twelve `create operator` lines - the six operators for each of `Binary` and `Graphic` - each placed in its own operator's group between the `Money` and the `Name` entry, which is where the group's existing `iEqual` entries for the two types sit relative to `Name`. Twelve matching `grant usage ... to role User` lines beside the existing `grant usage on iEqual(Binary, Binary)`.

**`libraries/SQLDevice/Documents/Register.d4`.** Comment out the `iCompare(MSSQLBinary, MSSQLBinary)` declaration the way `iEqual` is already commented out, and repoint the other five at the new engine classes - `class "System.BinaryNotEqualNode"` and so on - exactly as the neighbouring `SQLText` block already points at `System.String*Node`. The type `SQLDevice.MSSQLBinary` keeps its name, its tags and all seven operator signatures; the seven `grant usage` lines are unchanged and all still resolve. No cross-library class alias is left.

### The ordering the `like` clause forces

This is the part that is easy to get wrong, and the prototype found it the hard way. `create type MSSQLBinary like System.Binary` generates, for the new type, the `iEqual` **and the `iCompare`** of the type it is like - and nothing else. Today `System.Binary` has only `iEqual`, which is why the register script's `iEqual` line is commented out and its `iCompare` line is not. Add `iCompare(Binary, Binary)` to the engine and the `like` clause starts generating `iCompare(MSSQLBinary, MSSQLBinary)` too, and registering `SQLDevice` then fails at its own declaration:

```
The operator "SQLDevice.iCompare" already has a definition for the signature "(SQLDevice.MSSQLBinary, SQLDevice.MSSQLBinary)".
```

Deleting the whole block instead does not work either: the `grant usage on iNotEqual(MSSQLBinary, MSSQLBinary)` line then fails with *No signature for operator "iNotEqual" matches the call signature ... exactly*, because `like` does not generate the five derived operators. Commenting out `iCompare` and repointing the five is the combination that registers.

### What the prototype answered

All of this on a bare server unless said otherwise:

- `table { row { Binary('0001') B }, row { Binary('0002') B } }` builds; `BOnlyProbe` infers `key { .B }`, `GOnlyProbe` infers `key { .G }`.
- `<>`, `<`, `>`, `?=` all answer on plain `Binary`, and `?=` on equal values is 0.
- Stream-backed values (10,801 bytes, so well past the inline threshold): `?=` answers, a value compares -1 against a longer value it is a prefix of, nil propagates, and **the comparisons leak no stream** - `Diagnostics.StreamCount()` was the same before and after, holding only the three live variables' streams.
- `order by { B }` over a `Binary` column sorts `AQ==`, `AQIC`, `AQID` - bytewise, shorter prefix first.
- With `SQLDevice` registered: the library registers, `<>` on plain `Binary` answers, and the `iCompare(MSSQLBinary, MSSQLBinary)` grant resolves.
- With `MSSQLDevice` registered on top: `MSSQLBinary`'s `<>`, `<`, `>=` and `?=` all answer, and a `SQLDevice.MSSQLBinary`-only table infers `key { .M }`.

## The one behaviour change to declare

**A keyless table variable with a `Binary` or `Graphic` column alongside other comparable columns gets a wider inferred key.** Measured: `create table T { I : Integer, B : Binary };` infers `key { .I }` today and `key { .I, .B }` after. That is a *weaker* constraint - a table that today refuses two rows sharing an `I` would accept them if their `B` differed - so an application with a keyless table of that shape can notice it.

This is not avoidable and is not a side effect to be engineered away: the whole point of the fix is that such a column *is* comparable, and excluding it from the key is the bug. Where the column is the only one, the change is strictly a repair (`key { }` -> a real key). Declare it, do not hide it. It needs an entry on `docs/migration-notes/d4-language.md` whose `Look for` names `create table` with no `key` clause plus `Binary` / `Graphic`; the second thing that entry must say is that `SystemCatalog.d4` runs **only on a first-time run for a given catalog store** (`Engine.RegisterCatalog`, guarded by `_firstRun`), so an instance created before this change keeps the old operator set until its catalog is rebuilt from scripts - the same note `docs/migration-notes/d4-language.md`'s `System.ErrorConveyor` entry already makes about a declaration living in the catalog.

Nothing else on the compatibility list moves: no signature changes, no class alias is removed (`MSSQLDevice.MSSQLMSSQLBinary*Node` stay registered and buildable even though the shipped script no longer names them - leave them, with a `NOTE:` at the top of `MSSQLInstructionNodes.cs` saying the shipped register script points at the engine's classes now and that these stay because they are registered D4 class names an application could name), no file format, no error code, no WCF contract, no port.

## The reproduction this owes

Project rule: a bug fix owes its reproduction, at the lowest layer that shows it. That is a D4 coverage script, not a C# fixture. There is no `BinaryLibrary.d4` to extend, so add one script - suggested name `BinaryComparison.d4` in `tests/libraries/TestFramework.Coverage.Scripts/Documents/`, with a `{ "script": "BinaryComparison", "status": "pass" }` entry in `tests/DAE.Server.Tests/coverage-manifest.json` (that manifest entry is the only registration a coverage script needs; the library's `.d4l` lists no documents). One block per behaviour, in the house style of `StreamValues.d4` - a comment saying what the block pins, then assertions that `raise Error` with the figures:

- the arm-2 reproduction: a table literal of two rows whose only column is a distinct `Binary`, and the same for `Graphic`;
- the inferred key is the `Binary` column (read it back through `Script('...')`, which is how it was measured here) - this is the mechanism, and it is what would silently regress;
- `?=`, `<>`, `<`, `<=`, `>`, `>=` over small values, including the prefix case and the equal case, and agreement with `=` (if `A = B` then `A ?= B` must be 0 and `A <> B` must be false);
- the same over a stream-backed value, with `Diagnostics.StreamCount()` either side of the comparisons asserting the comparison holds nothing afterwards - the stream branch of `Compare` is a different code path from the `byte[]` branch and only the large case reaches it;
- nil propagation on each operator;
- `order by` a `Binary` column, asserting the bytewise, shorter-prefix-first order.

Do **not** write a C# fixture for any of this, and do not add cases to `TestFramework.Coverage.Devices` - device case 70 is the device-side assertion and it already exists.

## Tests and goldens that react

`ReferenceSignatureGoldenTest` fails on the prototype, exactly as it is designed to. Measured: six goldens under `tests/goldens/reference/system-library/operators/` need regenerating (`System.iCompare.d4`, `System.iGreater.d4`, `System.iInclusiveGreater.d4`, `System.iInclusiveLess.d4`, `System.iLess.d4`, `System.iNotEqual.d4`) plus `tests/goldens/reference/system-library/operator-inventory.txt` (`System.iCompare` goes from 17 overloads to 19). `DATAPHOR_UPDATE_REFERENCE_GOLDENS=1` writes them; read the diff rather than trusting it.

Then the second assertion - golden against the published 3.x page - reports five pages as *disagrees with the catalog and nothing records it*: `System.iGreater.md`, `System.iInclusiveGreater.md`, `System.iInclusiveLess.md`, `System.iLess.md`, `System.iNotEqual.md`. `System.iCompare.md` is not among them because it already has a `TagsOlderThanTheProduct` entry that absorbs it. Two things to settle there, and the fixture's own remarks say how:

- The existing `ReferenceDifferenceFamily.OverloadsAddedAfterPublication` doc comment claims every extra overload in the catalog "is in the 2008 import or in 3.1" and that `SystemCatalog.d4` differs from `418a5d45` only by the two removed `iRedefine` operators. This change makes that claim false and the comment must be corrected in the same commit.
- These overloads are added *by this port*, which is `ReferenceVerdict.Changed` territory, not `PreThreeOne`: that verdict's contract is "the page is updated to the generated text and `docs/migration-notes.md` gains an entry in the same commit". So append the two new declarations to each of the six pages' `Declarations` block and let the assertion pass on the text rather than on a table entry - and keep `System.iCompare.md`'s existing entry, whose `TagsOlderThanTheProduct` difference is separate and unchanged. If the page edits turn out to need a table entry anyway, a *new* family (overloads this port added) is the honest record; do not reuse `OverloadsAddedAfterPublication`, whose whole content is the claim that the port added none.

`tests/libraries/TestFramework.Coverage.Scripts/Documents/StreamValues.d4` lines 132-137 carry the paragraph explaining why every comparison in that script is written `not(A = B)`. The reason is gone once this lands. Either switch those comparisons to `<>` and replace the paragraph with one line saying the script used to need the workaround and why it no longer does, or keep `not(A = B)` and say plainly that it is now only a style the script was written in. Switching is better: it exercises the new operators from a script that is already in the suite.

`tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs:295` lists this slug as a known-failure family matching the `ListBinaryTestTable` key violation. If a PostgreSQL server is reachable (`DATAPHOR_TEST_PGSQL`), run `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest"` and, if case 70 passes, remove that family entry in this commit. **No PostgreSQL and no SQL Server was reachable from the machine this ticket was written on** (Docker did not answer), so this is the one claim here that is `static` rather than measured. The reasoning, for whoever can run it: neither device maps `System.Binary`'s comparison operators at all (`libraries/MSSQLDevice/Source/SystemCatalog.d4` and `libraries/PGSQLDevice/Source/SystemCatalog.d4` map `SQLDevice.MSSQLBinary`'s but not `System.Binary`'s), so the key check's `iEqual(System.Binary, System.Binary)` is evaluated in the engine rather than pushed into SQL - which is already how corpus cases 63-69 compare a `Binary` read back from a device table, and they pass live. So the expectation is that case 70 passes with no device change. If it does not, the missing device maps are the next place to look, and adding them belongs to this ticket rather than a new one. `tests/DAE.Server.Tests/LiveDeviceTest.cs:91` mentions this slug in prose only; case 70 is unreachable on SQL Server until `test-pre-3-1-scripts-policy` is ruled on, so leave that fixture alone.

## Tests to run

Per the project's stage rule, implement runs targeted tests only. Build first (`dotnet build Dataphor.slnx`), then:

- the new script: `dotnet test tests/DAE.Server.Tests --no-build --filter "Name=BinaryComparison" --logger "console;verbosity=normal"`
- the golden pass: `--filter "Name~ReferenceSignature"`
- the scripts that cover key inference, sorts and stream-backed values, which the prototype ran green: `--filter "Name=StreamValues|Name=Serialization|Name=SerializationTypes|Name=JoinKeyInference|Name=KeyAffectingUpdate|Name=Sorts|Name=Types|Name=Devices|Name=DeferredConstraintsWithKeys|Name=ScanTable"` (10 cases, 43 s on the prototype; `Serialization` is a known failure against `test-pre-3-1-scripts-policy` and skips)

Name the filters used in the handoff. Review widens this one ring; do not run the part commands.

## What is deliberately not in scope

- **Removing `SQLDevice.MSSQLBinary`.** `bug-mssql-binary-column-cannot-take-a-value` already weighs that question and says it needs the `blocked/` route. This ticket keeps the type exactly as published and only changes which classes implement its operators.
- **Device-operator maps for `System.Binary`'s comparisons** in either SQL device, unless the live PostgreSQL run above shows the key check needs them. Without them the comparison is done in the engine, which is correct, just not pushed down.
- **Deleting the `MSSQLDevice.MSSQLMSSQLBinary*Node` classes.** They are registered D4 class names.

## TODO

### Phase 1 - the fix

- Add the six comparison nodes to `src/engine/DAE/Runtime.Instructions/BinaryNodes.cs`, with one shared static `Compare` and both value shapes handled as `BinaryEqualNode` handles them; unsigned bytewise, shorter prefix first, nil propagating, every stream closed in `finally`.
- Add the twelve `create operator` lines and twelve `grant usage` lines to `src/engine/DAE/Schema/SystemCatalog.d4`, each in its own operator's group between the `Money` and `Name` entries. Preserve the file's byte-order mark, tabs and CRLF.
- In `libraries/SQLDevice/Documents/Register.d4`, comment out the `iCompare(MSSQLBinary, MSSQLBinary)` declaration and repoint the other five at `System.Binary*Node`. Leave the type, the tags and all seven grants alone. No byte-order mark on this file; keep it that way.
- Add the `NOTE:` at the top of `libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLInstructionNodes.cs` saying why those classes stay.
- `dotnet build Dataphor.slnx` must be clean, and registering `SQLDevice` and then `MSSQLDevice` on a fresh in-process instance must both succeed - check that before going on, because it is the half the engine change breaks.

### Phase 2 - the reproduction

- Write `tests/libraries/TestFramework.Coverage.Scripts/Documents/BinaryComparison.d4` with the blocks listed under *The reproduction this owes*, one per behaviour, and add its manifest entry.
- Run it, and run the ten targeted scripts above.

### Phase 3 - goldens, docs and the stale comments

- Regenerate the six operator goldens and the operator inventory with `DATAPHOR_UPDATE_REFERENCE_GOLDENS=1`, and read the diff.
- Update the six reference pages' `Declarations` blocks, correct the `OverloadsAddedAfterPublication` doc comment's claim, and get `ReferenceSignatureGoldenTest` green.
- Add the migration-notes entry to `docs/migration-notes/d4-language.md` (wider inferred key; catalog rebuilt from scripts needed on an existing instance) and run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- Rewrite the `StreamValues.d4` comment at lines 132-137 and, preferably, switch its comparisons to `<>`.
- If a PostgreSQL server is reachable, run `LivePGSQLDeviceTest` and drop this slug's known-failure family when case 70 passes; if not, say so in the handoff and leave the entry.
