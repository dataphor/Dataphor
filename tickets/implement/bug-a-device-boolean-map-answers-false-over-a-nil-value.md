description: When a column of a table held in a SQL database holds nothing at all, the yes/no questions Dataphor can ask about it come back as "no" instead of "no answer", which is what Dataphor itself answers. The worst of it is a filter: asking for the rows whose yes/no column holds nothing finds none of them, where Dataphor finds them all.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, libraries/SQLDevice/Source/SQLOperators.cs, libraries/PGSQLDevice/Source/SystemCatalog.d4, libraries/MSSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/goldens/devices/MSSQL/, tests/goldens/devices/PGSQL/, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md
difficulty: hard
repro: verified
----
## What D4 answers, and what a SQL device answers

D4 has three truth values, not two: an operator handed a value that is absent answers "absent" rather than true or false. Every string operator in the engine does this - `src/engine/DAE/Runtime.Instructions/StringNodes.cs`, where each node begins by returning null if any argument is null, under the `NILPROPOGATION` compiler constant that `src/engine/DAE/DAE.csproj` defines in every configuration.

A SQL device throws that third answer away, in two different places, and the ticket needs both of them closed to answer anything differently. Everything below was measured on 2026-12-14 against PostgreSQL 16.2 and SQL Server 2016 LocalDB; the route is in the two memory notes on driving the engine and on a local PostgreSQL cluster, and the exact statements are in **How it was measured** at the foot of this ticket.

## The root cause: one shared decision, in four places

The shared SQL layer has to turn a *condition* into a *value* whenever a Boolean-typed expression appears where SQL wants a value rather than a test - a select-list column, the argument of a function. It does that with

```sql
case when <condition> then 1 else 0 end
```

and in both SQL dialects a condition over an absent value is neither true nor false, so it falls to the `else` and the device answers 0, which the device reads back as D4 `false`. **That `else` is where three-valued logic becomes two-valued**, and it is one decision written out in four places:

| Site | What it converts |
|---|---|
| `libraries/SQLDevice/Source/SQLDevice.cs:588` | the whole statement, when the plan itself is Boolean-valued |
| `libraries/SQLDevice/Source/SQLDevice.cs:1021` | `TranslateExtractColumnNode`, its sub-select path |
| `libraries/SQLDevice/Source/SQLDevice.cs:1145` | `TranslateExpression`, the general wrap - the one almost everything goes through |
| `libraries/SQLDevice/Source/SQLOperators.cs:1568` | `SQLBooleanToString`, which renders a Boolean as text with `case when <value> = 0 then 'false' else 'true' end` - so the text of an absent Boolean is `true` |

The opposite direction - a stored Boolean *used as* a condition, written `<value> = 1` - is already right and must not be touched: `NULL = 1` is unknown, and a row a condition cannot answer for is excluded, which is what the engine does too.

### What that costs today, measured

**A filter over a Boolean column that holds nothing finds no rows.** On a table held in a PostgreSQL device with a column `F : Boolean { nil }` and one row whose `F` is absent, `Count(T where IsNil(F))` answered **0**; the engine answers 1, and the row really is stored as SQL `NULL` (confirmed with `psql`). The argument of `IsNil` is a Boolean expression in value position, so it goes through the wrap above and reaches the server as

```sql
where case when ("T1"."F" = 1) then 1 else 0 end  is null
```

which is `0 is null` and never true. The same shape on SQL Server answers 0 as well. This is the arm that matters most: it is a restriction that silently returns the wrong rows, over an ordinary nilable Boolean column, with nothing in the D4 to suggest it - whereas the operator arm below needs an absent text value *and* a test read out as a value.

**The text of an absent Boolean is `true`.** `ToString` over a Boolean the device evaluated answered `true` for a row whose value is absent, where the engine answers nothing at all. That is `SQLBooleanToString`: `NULL = 0` is unknown, so it falls to its own `else`.

Reading a stored nilable column *as itself* is **not** affected and must stay that way: `T[1 by { ID }].F` came back absent, the plain column reference needing no conversion.

## The second cause: eighteen operator maps that flatten before the layer sees them

Eleven translation tags in the PostgreSQL device's operator map and seven in the SQL Server device's are themselves written `case when <some condition> then 1 else 0 end`, so they answer 0 for an absent argument before the shared layer gets anything to preserve. Counted 2026-12-13 and re-counted 2026-12-14 with `grep -c "then 1 else 0 end"` over each device's `SystemCatalog.d4`.

- `libraries/PGSQLDevice/Source/SystemCatalog.d4`, eleven: `IsUpper(String, Integer)`, `IsLower(String, Integer)`, `ToBoolean(String)`, `StartsWith(String, String)`, `EndsWith(String, String)`, `IsDigit(String, Integer)`, `IsDigit(String)`, `IsLetter(String, Integer)`, `IsLetter(String)`, `IsLetterOrDigit(String, Integer)`, `IsLetterOrDigit(String)`.
- `libraries/MSSQLDevice/Source/SystemCatalog.d4`, seven: the same list without the three the SQL Server device does not map - `ToBoolean(String)` and the two single-argument `IsDigit`/`IsLetter`/`IsLetterOrDigit` overloads it leaves to the engine (it maps only the two-argument form of each).

**All eleven PostgreSQL maps are wrong, `ToBoolean` included** - the question the old ticket left open is answered: `ToBoolean(nil as String)` in the engine is absent, and the device answered `false`.

A map that emits a *condition* rather than a value - `Like`, `Matches`, `IsNil` and every comparison, all of which are C# classes marked truth-valued - needs no change of its own: the shared layer wraps it, so fixing the layer fixes those. The rule to write down is that one: **a translation string that yields a value flattens on its own; a map that yields a condition is the shared layer's to convert.**

### Why both halves are needed - the measurement that settles it

The eleven PostgreSQL maps were asked of a row whose `String` column is absent, each answer read beside the engine's answer for the same operator over `nil as String`, through three builds of the same commit (`5c74e8fa`):

| Build | What the eleven answered |
|---|---|
| HEAD, unchanged | `false` for all eleven; the engine answers absent for all eleven |
| Shared layer alone made three-valued | still `false` for all eleven - the map had already flattened it |
| Shared layer **and** the eleven maps | absent for all eleven, matching the engine |

A present value answers identically before and after: over `'Alphora'`, all ten maps that accept it (every one but `ToBoolean`) gave the same answers in the HEAD build and the fixed build.

## The fix to make

**One helper on `SQLDevice`, called from the three sites in `SQLDevice.cs`, that emits the three-valued form:**

```sql
case when <condition> then 1 when not (<condition>) then 0 else null end
```

Measured as answering `NULL` for an unknown condition on both servers, and 1 or 0 exactly as before otherwise. The `<condition>` text appears twice, which is the one cost; see **What to watch** below. `SQLBooleanToString` is the fourth caller and wants the same treatment in its own shape - keep `'false'` and `'true'` where the value is 0 or 1 and answer SQL `null` otherwise, so that the engine's own absent answer is what comes back.

A helper rather than four copies both removes the duplication this ticket is about and leaves the seam that `tickets/backlog/feat-pgsql-device-native-boolean-columns` wants: that ticket proposes making exactly this conversion a virtual method a device can override, and names `SQLDevice.cs:1125` at an older commit (the general wrap, now line 1145) as one of its sites. Writing the helper as `protected virtual` gives that ticket its hook for free; do not go further and add the device override, which is its work and its compatibility argument.

**Then a nil guard on each of the eighteen translation strings**, which is the form measured on both servers:

```
case when ({0}) is null [or ({1}) is null] then null when <the existing condition> then 1 else 0 end
```

- One `is null` test per argument the translation string actually mentions, so the single-argument maps get one and the two-argument maps two.
- It goes in as a new *first* `when` arm; the rest of the translation is unchanged, which keeps the diff readable and keeps each map's own correction history intact.
- These tags are a `.d4` script with doubled braces, so the text written in the file is `({{0}}) is null`.
- `then null` types itself from the other arms on both servers; no cast is needed.

A scripted edit is the right tool for eighteen one-line changes of identical shape - see the memory note on mechanical edits - but read every one of the eighteen afterwards: each of these maps has been corrected before and two of them are being rewritten again by a ticket in `backlog/` (below).

## What to watch

**The emitted SQL grows, and the figure to quote is measured.** Asking a PostgreSQL device for a Boolean value built out of `and` over a column, at four nesting depths, the whole statement went from 141, 162, 204 and 288 characters to 176, 218, 302 and 470. It is not exponential, because `and` and `or` are translated as *conditions* and so are not themselves wrapped - the duplication happens once per Boolean *value* position, not once per operator. Nested value positions (`IsNil(IsNil(x))`) would double twice, which is possible and not idiomatic.

**The obvious way to keep that growth off the ordinary case is `PlanNode.IsNilable`** (`src/engine/DAE/Runtime.Instructions/PlanNode.cs:159`): emit the two-arm form where the node cannot be absent and the three-arm form where it can. It is a maintained characteristic rather than a vestige - `InstructionNode.cs:140` propagates it from the operands, so `EndsWith(S, 'ora')` is nilable exactly when `S` is, and `ExtendNode` carries it onto the computed column. That is attractive and **unmeasured**: this ticket measured only the unconditional three-arm form. If you take the gate, prove it on both halves of the reproduction (a nilable column must still answer absent) and treat "cannot tell" as nilable; if the gate turns out to be unreliable for any of the three sites, drop it and accept the growth, which is a few hundred characters of SQL and not a reason to leave a wrong answer in place.

**An alternative was considered and not taken.** Instead of guarding eighteen translation strings, the maps could emit a bare condition and be marked truth-valued, letting the shared layer do the one conversion - which is the cleaner shape and would make the whole class unrepresentable. It needs a new tag beside `Storage.TranslationString` (today `SQLDevice.GetDefaultOperatorClassDefinition` reads only that tag and `Storage.ContextLiteralParameterIndexes`), it rewrites all eighteen map texts rather than extending them, and it is unmeasured. The guard is what was measured end to end, so it is what this ticket asks for; if the implementer wants the other shape, it is a `debt-` ticket of its own with this one as evidence, not a widening of this one.

**An application can write its own `Storage.TranslationString`**, so an application-defined Boolean map has the same hole and the shared-layer fix will not close it. That belongs in the migration note as something to look for, not in the code.

**Two tickets touch these same maps and neither blocks this one.** `tickets/backlog/bug-a-sql-device-case-test-disagrees-with-the-engine` rewrites `IsUpper` and `IsLower` on both devices and says in as many words that it must leave the absent-value answer as it finds it or land after this ticket - so after this lands, its rewrite has to carry the guard forward. `tickets/backlog/feat-pgsql-device-native-boolean-columns` is the seam note above. Neither is a `prereq:`.

## What the tests owe

Both live device fixtures already have the right case to extend, and `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs:1207` names this ticket as the owner of the gap: `EveryCharacterCountingMapReturnsWhatTheEngineReturns` in each fixture reads every expectation from the engine at run time by applying the same operator to the same value written as a literal, so neither becomes a second oracle beside the device-coverage corpus (decision D2). Adding a row whose text column is absent reaches the operator half of this ticket in both fixtures at once.

**A column the compiler will accept an absent value in is spelled `{ nil }`** - `create table T in <device> { ID : Integer, S : String { nil }, key { ID } }`. The old ticket recorded this as an unsolved obstacle; it is not one. Both spellings in the tree work (`String { nil }` and `String nil { default ... }`, `tests/libraries/TestFramework.Coverage.Scripts/Documents/TestProject.d4:61` and `TableLibrary.d4:174`), and the device creates the column nullable and stores the absent value as SQL `NULL`. Note that this changes the fixtures' table declaration, so check that the added row does not disturb the other expressions the case asks - over an absent value every one of them answers absent on both sides, which is the point.

The filter arm needs its own case, because no character-counting expression reaches it: a table on the device with a nilable `Boolean` column, one row whose value is absent, and `where IsNil(<that column>)` read beside what the engine answers for the same restriction. Put it in both live fixtures beside the other one. A translation golden pinning the `where` clause over a nilable Boolean column would make that honest about what is really pushed down, as the golden beside `EveryCharacterCountingMapReturnsWhatTheEngineReturns` does - `tests/goldens/devices/*/Query.Restrict.Nil.sql` today restricts on a nilable *Integer* column, which is truth-valued and does not show this.

No new unit test for the helper itself: the goldens pin its text and the live cases pin its answer.

**Nothing in the device-coverage corpus contradicts the fix** - checked 2026-12-14 for a recorded expectation of `false` for an absent argument of any of these operators, and there is none. Corpus check 565 (`System.IsNil_System_Generic_`) does exercise the shared wrap, over an absent Integer column, and its answer does not move: `is null` over a column is true or false and never unknown.

## What else moves

**The goldens.** Ten files under `tests/goldens/devices/` contain the two-arm text (`grep -l "then 1 else 0 end"`, five per device: the two `DML.Insert*`, `Query.Extend.OperatorTranslation`, `Query.Extend.Time` and `Table.CreateFromKeylessWithRow`). Whether each actually moves depends on the `IsNilable` decision above. Read each change rather than regenerating blind - a golden that moves where the expression cannot be absent is the gate not working.

**A migration note is required**: an application notices this. The closest page is `docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md`, and the `ToString` arm arguably belongs on `values-rendered-as-text.md` beside it. **That page is at 3,617 words of the 4,000-word cap** (measured 2026-12-14) and the entries on it run to about 400 words each, so one more of normal size overflows it: plan on splitting the page, or on two shorter entries across the two pages. Run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py` after writing. The `Look for` cell has no single literal for the filter arm - an application contains `IsNil(` over a Boolean column of a device-held table, with nothing distinguishing it from `IsNil` over any other column - so use the `nothing literal - <how to tell instead>` form there, and name the eighteen operators for the map arm. Say in the "what to do" cell what every entry on that page says: operator maps are catalog data under the device's `DAE.Registered` tag, so a catalog built before this change keeps the old maps.

**Architecture text is optional and probably should not be added here.** `docs/architecture/devices.md` is at 1,488 words of a 1,500-word cap, so even a pointer line needs that page trimmed first, which is work of its own. Carry the explanation on the new helper's own remarks instead - what the three arms are for, and the rule about which maps are the layer's to convert and which are their own.

## How it was measured

A throwaway PostgreSQL 16.2 cluster on a spare port, and a `dataphor d4 run --in-process` over a copy of `artifacts/layout/debug/Libraries`, one copy and one instance directory per build. The before/after builds are a `git worktree` at `5c74e8fa` with only the files under test changed, the one library project rebuilt (`libraries/SQLDevice/Source/DAE.Device.SQL.csproj`, about 4 s; `libraries/PGSQLDevice/Source/DAEDevicePGSQL.csproj`, about 4 min cold), and the single assembly dropped into the copied library folder - the tree itself was never touched. `SystemCatalog.d4` is an embedded resource of the device assembly, so a translation-string change travels the same way.

Three facts worth keeping for whoever re-measures:

- **The shared wrap is invisible to `D4ToSQL` until you look for it.** Reading the device's SQL for `T add { EndsWith(S, 'ora') R }` shows the map's own `case` nested *inside* a second one - that outer one is the wrap, and it is why patching the map alone changed nothing.
- **Do not measure a Boolean through `ToString`.** The first probe read each answer with `IfNil(<expr>.ToString(), '<nil>')`, and the whole probe, `ToString` included, was pushed into the device - so what it reported was `SQLBooleanToString`'s answer, not the Boolean's. That is how the fourth site was found, but it means the clean probe has to pull the row into a local variable first and ask `IsNil(LRow, 'R')`, so that the engine answers the question about the device's answer.
- **The T-SQL half of each claim is one `sqlcmd` away** and needs no device: `declare @f bit = null;` and then the four `case` shapes side by side told the whole dialect story in one round trip.

## TODO

- Add the three-valued condition-to-value helper to `SQLDevice` as a `protected virtual` method and route `SQLDevice.cs:588`, `SQLDevice.cs:1021` and `SQLDevice.cs:1145` through it; give it remarks covering the three arms and the value-versus-condition rule.
- Decide the `IsNilable` gate: prove it on a nilable and a non-nilable Boolean expression, or drop it and take the SQL growth. Record which, and why, in the handoff.
- Give `SQLBooleanToString` the same treatment in its own shape, so that an absent Boolean renders as nothing rather than as `true`.
- Add the nil guard to the eleven translation strings in `libraries/PGSQLDevice/Source/SystemCatalog.d4` and the seven in `libraries/MSSQLDevice/Source/SystemCatalog.d4`; read all eighteen after the edit.
- Extend `EveryCharacterCountingMapReturnsWhatTheEngineReturns` in `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs` and in `tests/DAE.Server.Tests/LiveDeviceTest.cs` with a row whose text column is absent, declaring that column `{ nil }`, and say in each case's remarks what the row is for.
- Add the filter case to both live fixtures: a nilable `Boolean` column, a row whose value is absent, and `where IsNil(<column>)` read beside the engine's answer.
- Add or extend a translation golden that pins the `where` clause over a nilable Boolean column, and take the resulting golden changes under `tests/goldens/devices/`, reading each one.
- Write the migration-note entry (or entries), splitting the page if it goes over the cap, and run `check_notes.py` and `check_size.py`.
- Build (`dotnet build Dataphor.slnx`) and run the targeted tests: the two live device fixtures by name with `DATAPHOR_TEST_PGSQL` and `DATAPHOR_TEST_MSSQL` set, the two device translation golden fixtures, and the coverage scripts that exercise nil (`NilLibrary`, `_3VLProofs`, `TableLibrary`, `TestProject`). Name the filters used in the handoff.
