description: When a script walks the rows of a table and something inside the loop changes the loop variable, every later turn of the loop reads that changed value instead of the next row, silently and without an error. The same loop over a list behaves correctly, and the developers' guide already describes the correct behaviour.
prereq: split-the-assignment-ownership-fixture
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs, src/engine/DAE/Runtime.Instructions/ListNodes.cs, tests/DAE.Server.Tests/AssignmentValueOwnershipSlotTest.cs, docs/migration-notes/d4-values.md, docs/migration-notes/extensions-engine/value-ownership.md, docs/architecture/value-lifetime.md, docs/developers-guide/d4-imperative-statements.md
difficulty: medium
repro: verified
----
## What happens

A `foreach` over a cursor and a `foreach` over a list disagree about what their loop variable holds after something in the body has written to it. Over a list, the next turn puts the next element in the variable, so the write affects only the turn it happened on. Over a cursor, nothing puts the next row in the variable: the loop fills a row object once before the iteration starts, stores *that object* in the variable's slot, and then refills the same object in place on each turn. So a write to the variable replaces what the slot holds, the filling and the reading come apart, and every later turn reads what was written instead of the row it is on.

No error is raised and nothing is left behind. The script simply processes the wrong row.

**This was open as a question about whether to change D4 at all. It is not one: the developers' guide already specifies the behaviour the fix produces.** [docs/developers-guide/d4-imperative-statements.md](../../docs/developers-guide/d4-imperative-statements.md), under *Foreach Statement*, gives the expansion the compiler is meant to produce, and its cursor arm assigns the loop variable **inside** the loop:

```bnf
while LCursor.Next() do
begin
    <qualified identifier> := LCursor.Select();
    <statement>;
end;
```

Its list arm does the same (`<qualified identifier> := <expression>[LIndex];` inside the `for`). The list branch of the engine implements that; the cursor branch does not. So this is the implementation diverging from its own written specification in one branch, not a semantics change needing a decision - which settles the first of the two things the fix ticket said had to be settled, and is why this is an `implement/` ticket rather than a `blocked/` one. Note that the guide's expansion is about *which row the variable holds each turn*; it is pseudo-code from before the value-ownership work and says nothing about who releases what, so do not read `:=` there as mandating a release per turn. See *Why a plain store* below.

## Three sites, not one

The lending code exists in three hand-kept copies, and all three have the defect:

| Site | Form | Reachable |
| --- | --- | --- |
| `ForEachNode.InternalExecute`, `src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs` | the `foreach … do <statement>` statement | yes |
| `ListForEachNode.Iterate`, `src/engine/DAE/Runtime.Instructions/ListNodes.cs` | the `foreach … do <expression>` expression, which builds a list | yes |
| `TableForEachNode.InternalExecute`, `src/engine/DAE/Runtime.Instructions/ListNodes.cs` | the same expression returning a table | no - the compiler never builds one |

The third is unreachable and kept only because `DAERegister.GetClasses()` publishes it as the D4 class name `System.TableForEachNode`; the accepted-tradeoff `NOTE:` above it records that and ends with exactly the hazard this ticket runs into - *"the three hold one copy each of the same lending code and a fix applied to only two of the three is the thing to prevent."* Apply the change at all three. The third cannot be tested, because nothing can reach it; that is what the standing `NOTE:` is for.

## Measured

All figures below are from `modernization` at `6bfb30fa`, driving the built CLI rather than a fixture:

```
artifacts/layout/debug/bin/dataphor.exe d4 run <script> --in-process --instance <name> \
  --library-directory <a copy of artifacts/layout/debug/Libraries> --instance-directory <a temp folder>
```

with `DATAPHOR_INSTANCE_DIRECTORY` set to the same temp folder, and `raise Error(…)` used to get a value back out of a script.

**The statement form.** Over a cursor, a 2-row source, writing to the variable on the first turn only and recording the `ID` each turn saw:

```
var LR : row { ID : Integer, B : Binary };
var LSeen : String := '';
var LCount : Integer := 0;
foreach LR in cursor(table { row { 1 ID, Binary('00F1') B }, row { 2 ID, Binary('00F2') B }, key { ID } }) do
begin
	LCount := LCount + 1;
	if LCount = 1 then
		LR := row { 9 ID, Binary('0009') B };
	LSeen := LSeen + LR.ID.ToString();
end;
```

`LSeen` is `'99'`. The equivalent loop over a two-element list gives `'92'` - the write, then the second element. Over a 3-row source, all three shapes of the cursor loop give `'999'`: a variable the script declared with an explicit `cursor(…)`, the same with a plain table expression (which the compiler also routes through the cursor branch), and `foreach var LRow in …`, where the loop pushes the slot itself.

**The expression form.** The same divergence, reached through an operator writing back through a `var` parameter, which is the only way an expression can write to the loop variable:

```
create operator ZStampR(var ARow : row { ID : Integer }) : Integer
begin
	result := ARow.ID;
	ARow := row { 9 ID };
end;
// over a 3-row table LT:
var LR : typeof(LT[]);
var LLc : list(Integer) := foreach LR in cursor(LT) do ZStampR(var LR);
```

`LLc` is `{1, 9, 9}`. The list equivalent (`foreach LR2 in { 1, 2, 3 } do ZStampI(var LR2)`) is `{1, 2, 3}`.

## The fix

One line at each of the three sites: store the loop's row into the slot **inside** the iteration rather than once before it. At each site the `Poke` that stands before the `while` stays where it is - removing it would change the empty-source case - and a second one goes at the top of each turn:

```csharp
while (CursorNext(program, cursor))
{
	try
	{
		// Select row...
		program.Stack.Poke(stackIndex, row);
		CursorSelect(program, cursor, row);
		…
```

Measured with exactly that three-line change applied and the solution rebuilt: the statement form's `'99'` became `'92'`, the three 3-row shapes' `'999'` became `'923'`, the expression form's `{1, 9, 9}` became `{1, 2, 3}`, and each list equivalent was unchanged. A loop over an empty cursor still leaves a variable the script declared nil, before and after.

Placing the store **before** `CursorSelect` rather than after is the recommendation, and the reason is only that it makes the invariant true for the whole turn: *the loop variable's slot holds the loop's current row from the top of every turn.* The two orders are equivalent in every measurable way, because the slot and the select name the same row object. Keep or reword the `// Select row...` comment so it covers both lines.

Whether the `Poke` before the `while` should then be dropped is a judgement call: it is no longer needed to put the row in the slot, but it is what the `finally`'s `Poke(stackIndex, null)` is balanced against and what makes the zero-row case behave. Leaving it is the smaller change and what was measured. If you drop it, re-measure the empty-source case.

### Why a plain store

`Stack.Poke`, not `Stack.PokeOwned`. The loop *lends* the slot its row and goes on using it, so the loop must not release what the slot holds: over turns on which the body wrote nothing, the slot holds the loop's own row, and releasing that would leave the cursor selecting into a disposed row. Closing the leak instead would mean releasing the slot's value only when it is not the row the loop lent - `Stack.IsSameValue` exists and is public - and that is the design the accepted-tradeoff `NOTE:` on `AssignmentNode`'s borrowed branch records as deliberately not taken. Do not reopen it here.

### The leak is the same size

Measured, 3 rows and one assignment per turn into a row with one `Binary` column, reading `StreamCount()` either side of the loop: **3 streams left behind, before the change and after, and the same 3 for the list equivalent in both.** The change moves when each displaced value is orphaned - from the next store in the body to the top of the next turn - without changing how many are. That matters because `AVarOperandGivenTheCallersLoopVariableLeavesTheLoopsValueAlone` asserts the call shape and the direct-assignment shape leak *equally* rather than asserting a count, and both are plain stores into the same slot, so that case holds. It passed with the change applied.

### Nothing in the repository depends on the old behaviour

Seven `foreach` statements in the shipped D4 libraries under `libraries/`, and the `foreach` uses in `tests/libraries`; none writes to its loop variable. `foreach row in …` cannot: writing a column there is rejected at compile time with *"Target of an assignment must be a variable."*

## What to pin

One case in the slot fixture that `split-the-assignment-ownership-fixture` produces - next to `AssigningToTheVariableOfAForEachOverACursorLeavesTheLoopIntact`, which is this behaviour's own neighbourhood and already carries both loop-variable shapes of the script. The new case asserts what each turn **saw**, which is what no case asserts today: those cases count iterations with a separate variable, so they pass over stale rows.

Two shapes, in one `Assert.Multiple` so neither hides the other: the cursor loop and its list equivalent, each writing to the loop variable on the first turn and accumulating what each turn read, each expected to walk every element. One case covers the plain assignment and the `var` write-back, since both are plain stores into the same slot - but add the expression form as a third shape, because it is a second code site with its own copy of the loop and a case that only covers the statement form would leave it unguarded.

Assert on what the loop saw, not on the stream count: the count is unchanged by this fix and is already pinned by the cases around it.

While you are there, `AssigningToTheVariableOfAForEachOverACursorLeavesTheLoopIntact`'s `<remarks>` says *"Assigning to a foreach loop variable is a programming error - the next iteration overwrites it"*. That is the behaviour this ticket creates; today it is false for the cursor form. The sentence stands once the fix lands, so leave it - but check it reads as a statement of the rule rather than of something the case pins, since it is the new case that pins it.

## Prose that becomes wrong, and must change in the same commit

**`src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs`, the `NOTE:` on `AssignmentNode`'s borrowed branch (around line 1652).** It currently explains that what such an assignment displaces is leaked, and then that *"what follows the assignment differs by loop: over a list the next iteration overwrites the slot with the next element, while over a cursor it does not - ForEachNode fills its one row before the iteration rather than inside it, so the slot keeps what was stored here and every later iteration reads that instead of its own row (bug-a-cursor-loop-variable-stays-stale-once-written)"*, and its second paragraph says the same of the `var` write-back. Reword so that it says the one thing that is then true of both loops - the next turn overwrites the slot, which is where the displaced value is orphaned - and drop the ticket citation. Keep the accepted tradeoff itself, which is unchanged: the leak, its measured size, and that collecting it would mean the loop releasing what its slot holds whenever that is not the value it lent.

**`docs/migration-notes/extensions-engine/value-ownership.md`, the `done` entry about passing a loop variable to a `var` parameter (line 16).** Its closing passage says *"Over a cursor it does not: that loop fills its row once, before the iteration rather than inside it, so the variable keeps the operator's value for the rest of the loop and every later iteration reads that instead of its own row - which is what a plain assignment to a cursor loop variable has always done, and is filed separately as `bug-a-cursor-loop-variable-stays-stale-once-written`."* That becomes false. Correct it to say that both loops now behave the same way and point at the new entry below.

## The new migration-note entry

An application can notice this, so it owes an entry in the same commit. It belongs on **`docs/migration-notes/d4-values.md`** - the page for value lifetime, rows, cursors and assignment, which already carries the entry about what a `foreach` loop variable holds *after* a loop. That page is 1,461 of its 4,000 words (measured with `python tools/docs-size-check/check_size.py --limit 1`), so there is room.

State it in the terms an application is searched in: a `foreach` over a cursor or a table whose body assigns to the loop variable, or hands it to an operator's `var` parameter, now sees the next row on the next turn instead of keeping what was written; such a script used to process one row repeatedly and report nothing. `Look for` is `foreach`. The `What to do` cell should say that a script written against the old behaviour - one that assigned to its loop variable and *relied* on reading that value on later turns - must keep its own variable instead, and that a script that was silently skipping rows will start covering them.

Run `python tools/docs-migration-notes/check_notes.py` afterwards. The entry has literal `Look for` terms, so the *What will have changed under you* chapter of `docs/migrating-to-4.0.md` needs nothing.

## Architecture text

Optional, and keep it to one clause. [docs/architecture/value-lifetime.md](../../docs/architecture/value-lifetime.md) line 16 describes the loan - *"a `foreach` lends its loop variable the row or element the iterator owns and goes on reading that value"* - and does not say that the loan is renewed on every turn, which is the invariant this fix restores and the thing a reader needs in order to see why the cursor branch was wrong. That page is **1,392 of its 1,500 words**, so there are about 108 words of headroom: add a clause, not a paragraph, and run `python tools/docs-size-check/check_size.py`.

`docs/developers-guide/d4-imperative-statements.md` needs no change. It already describes the fixed behaviour; it is the specification this ticket restores.

## TODO

- Add the per-turn `program.Stack.Poke(stackIndex, row)` inside the iteration at all three sites: `ForEachNode.InternalExecute` in `ImperativeNodes.cs`, and `ListForEachNode.Iterate` and `TableForEachNode.InternalExecute` in `ListNodes.cs`. Keep or reword the `// Select row...` comment to cover both lines.
- Reword the `NOTE:` on `AssignmentNode`'s borrowed branch so that it no longer claims the two loops differ, and drop the ticket citation; keep the accepted tradeoff and its measured size.
- Add the new case to the slot fixture next to `AssigningToTheVariableOfAForEachOverACursorLeavesTheLoopIntact`: three shapes in one `Assert.Multiple` - the statement form over a cursor, the same over a list, and the expression form over a cursor through a `var` write-back - each asserting what every turn saw.
- Correct the closing passage of the `value-ownership.md` entry at line 16 and point it at the new entry.
- Add the new entry to `docs/migration-notes/d4-values.md` with `Look for` of `foreach`, then run `python tools/docs-migration-notes/check_notes.py`.
- Optionally add one clause to `docs/architecture/value-lifetime.md` line 16 saying the loan is renewed at the top of every turn; then run `python tools/docs-size-check/check_size.py`.
- Preserve each file's indentation (tabs), line endings (CRLF) and byte-order-mark state.
- Build, then run the targeted set and report the filters used:

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~AssignmentValueOwnership|FullyQualifiedName~ContainerValueOwnershipTest|FullyQualifiedName~OperandOwnershipShapeTest|FullyQualifiedName~BufferedOperatorColumnOwnershipTest|FullyQualifiedName~CursorTest|Name=LanguageConstructs|Name=Operators|Name=OperatorText|Name=DeferredConstraintChecking"
```

  That set passed 50 cases with the three-line change applied and no test added (measured on `modernization` at `6bfb30fa`, before the fixture split; the split renames classes, so widen `FullyQualifiedName~AssignmentValueOwnership` to whatever the three fixtures are called if the prefix changes).
- Re-measure and record in the handoff: the three statement-form shapes, the expression form, each list equivalent, the empty-cursor case, and the stream delta for the cursor and list assignment shapes. The repro scripts above are enough to reproduce every figure.
