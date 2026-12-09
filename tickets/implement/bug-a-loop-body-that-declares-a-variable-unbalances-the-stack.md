description: A loop over the rows of a query or the items of a list, whose body is a single variable declaration with no begin/end around it, quietly corrupts the rest of the routine: variables after the loop read the wrong thing, the routine returns nothing, and large values the body made are never given back. One line fixes it, by giving such a body its own scope the way the three other kinds of loop already do and the way the manual says this one does.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs, src/engine/DAE/Runtime.Instructions/ListNodes.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/LanguageConstructs.d4, docs/migration-notes/d4-values.md, docs/developers-guide/d4-imperative-statements.md
repro: verified
difficulty: easy
----
## What is wrong

A D4 loop takes a single statement as its body, and a variable declaration is a statement, so a loop body can be a bare `var`:

```
foreach var LRow in cursor(LZ) do
	var LY : Integer := LRow.ID;
```

A variable declaration takes a slot on the process's stack and relies on the enclosing scope to give that slot back. A `begin ... end` is such a scope: `FrameNode` (`src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs:103`) records the stack depth on the way in and releases everything above it on the way out. A bare declaration as a loop body has no such scope, so each turn of the loop takes one more slot and gives none back. Variable references are compiled as offsets from the top of the stack, so everything after the loop - and the loop's own bookkeeping from the second turn on - reads the wrong slot.

## Measured, at HEAD

Driven through the in-process engine: `artifacts/layout/debug/bin/dataphor.exe d4 run <script> --in-process --instance <name> --library-directory <a copy of artifacts/layout/debug/Libraries> --instance-directory <a temporary folder>`, each script one `begin ... end` ending in a `raise Error` so that the figures reach the console. The three affected shapes, each a three-row loop whose whole body is `var LY : Integer := ...`:

| Script | At HEAD | Expected |
| --- | --- | --- |
| read an `Integer` variable declared before a `foreach` over a cursor | `Unable to cast object of type 'Alphora.Dataphor.DAE.Runtime.Data.Row' to type 'System.Int32'` - a .NET cast error, not a D4 one | `99` |
| the same with `foreach row in cursor(...)` | the same cast error | `99` |
| the same with `foreach var LE in { 1, 2, 3 }` (a list) | `99` becomes `2` - **no error at all, just the wrong number** | `99` |
| an operator that assigns `result := 42` after such a loop | the operator returns nothing: the caller gets `<nil>` | `42` |
| five-turn loop whose body declares a `Binary`, stream count either side of the enclosing block | `before = 0, after = 5` - one managed stream held for the life of the session per turn | `0` and `0` |

The list form is the worst of them: it raises nothing and reports nothing, it just answers wrongly.

**Only `foreach` is affected.** The fix ticket listed `while` and `for` as affected "by inspection"; measured, they are not, and neither is `do ... while`:

| Loop | Body as compiled | Measured at HEAD |
| --- | --- | --- |
| `foreach ... do <statement>` | `CompileForEachStatement` adds the body with `CompileStatement` - no scope | broken, every form |
| `while <condition> do <statement>` | `CompileWhileStatement` adds it with `CompileFrameNode` (`Compiler.cs:1275`) | correct: the variable after the loop read `99` |
| `for ... do <statement>` | desugared by the parser to a `while` whose body is a `try ... finally`; the `while` arm is framed as above, and `CompileTryFinallyStatement` frames each arm of the try as well (`Compiler.cs:1593`) | correct |
| `do <statements> while <condition>` | the parser always gives this one a `DelimitedBlock`, and `CompileDoWhileStatement` frames it too | correct |

So the rule the specification states - [the developers' guide](../../docs/developers-guide/d4-imperative-statements.md) gives the `foreach` expansion with `begin ... end` around the body in both of its arms - is already kept by three of the four loops, at the one place that decides it. `foreach` is the one that does not keep it.

## The one site

`CompileForEachStatement`, `src/engine/DAE/Compiling/Compiler.cs:1493`:

```
node.Nodes.Add(CompileStatement(plan, node.Statement.Statement));
```

becomes

```
node.Nodes.Add(CompileFrameNode(plan, node.Statement.Statement));
```

That is the whole fix, and it was measured: with it applied, every figure in the table above comes out at its expected value, including the stream count (`before = 0, after = 0`), and `while`, `for` and `do ... while` are unchanged. The targeted tests passed with it in the tree - `dotnet test tests/DAE.Server.Tests --no-build --filter "Name=LanguageConstructs|Name=Operators|Name=StreamValues|Name=BinaryComparison|Name=OperatorText|Name=DeferredConstraintChecking|Name=Imperative"` (7 passed) and `--filter "FullyQualifiedName~AssignmentValueOwnershipSlotTest"` (8 passed).

Four things were checked before settling on it, because a frame around a loop body could plausibly have changed something else:

- **The loop variable stays visible inside the body.** Name resolution walks the whole stack window and only consults frames to find where a row context begins (`Symbols.ResolveVariableIdentifier`), so a frame hides nothing. The `for` loop already proves it: its counter is declared outside the frame and both its condition and its increment read it across one.
- **The `foreach row` form still resolves its columns.** `PushFrame(int)` inherits the row-context flag from the frame below it (`src/engine/DAE/StackWindow.cs:25`), so the run of row-context frames is unbroken and `FrameList.RowBase` still points at the outer one. Measured: the `foreach row` script reads `99` with the fix.
- **Declaring a name in the body is no more legal than before.** The duplicate-name check (`Symbols.IsValidVariableIdentifier`) scans the whole window, not the frame, so nothing starts shadowing that could not shadow before.
- **The D4 the server writes out is unchanged.** `FrameNode.EmitStatement` returns its child's statement, so `ForEachNode.EmitStatement` emits the same text it emitted before and no catalog script changes.

## The three TODO comments are not the site

The three `foreach` plan nodes carry a hand-written note where they null their loop variable's slot - `// TODO: Stack imbalance if the iteration statement allocates a variable` at `ImperativeNodes.cs:451`, `ListNodes.cs:1144` and `ListNodes.cs:1475`. Those notes point at the symptom, and two of the three point at code the symptom cannot reach:

- `ImperativeNodes.cs:451` is `ForEachNode`, the statement form, and it is the one the defect is really about. Its note goes away with the fix. Its list arm (`ImperativeNodes.cs:506`) has the same shape and carries no note, and that is the arm the silently-wrong-number case above runs through.
- `ListNodes.cs:1144` (`ListForEachNode`) and `ListNodes.cs:1475` (`TableForEachNode`) are the expression form, `foreach ... do <expression>`, whose body the compiler adds with `CompileExpression` (`Compiler.cs:1393`). An expression cannot declare a variable, so no body of theirs can allocate a slot and the note is describing something that cannot happen. `TableForEachNode` is not built by the compiler at all today (`Compiler.cs:1321` says so). Replace both notes with one line saying the body is an expression, rather than deleting them silently - the next reader will otherwise ask the same question.

## One second-order effect worth knowing about

At HEAD, a `foreach` inside a `begin ... end` leaves its own row in the loop-variable slot when it finishes (the `Poke(stackIndex, null)` in its `finally` nulls whatever is on top, which from the second turn on is one of the leaked slots, not the loop variable). The enclosing block's `ReleaseAbove` then disposes that row, which the loop's own `using` has already disposed. Nothing was observed to fail on it - `Row.Dispose` tolerates it - and the fix removes the condition, so there is nothing separate to do here. It is recorded so that a reviewer meeting the second dispose in the history knows it was seen.

## The test

The project's testing rule buys this ticket its reproduction, and the lowest layer that shows it is a D4 script. `tests/libraries/TestFramework.Coverage.Scripts/Documents/LanguageConstructs.d4` already covers `foreach` in all four of its shapes, around line 167, and already runs as a coverage script (`tests/DAE.Server.Tests/coverage-manifest.json:51`), so no manifest change is needed. Add one block there that pins the rule for **every** looping statement rather than only for the shape that was broken, so that a future loop added without a scope fails here:

- for each of `foreach` over a cursor, `foreach row`, `foreach` over a list, `foreach` over a variable the block declared, `while`, `for` and `do ... while`: a loop whose whole body is a single `var` declaration, and a check afterwards that a variable declared before the loop still holds its own value;
- an operator whose body is such a loop followed by `result := <value>`, called and compared with that value - the shape that returned nothing;
- a loop whose body declares a `Binary`, with `StreamCount()` read either side of the enclosing block and compared - the leak.

The `while` and `do ... while` arms need a body that is one statement *and* advances the condition, or they do not terminate. An operator with a `var` parameter does it in one statement: `create operator ...(var ANum : Integer) : Integer` that increments and returns its parameter, called as `var LY : Integer := Bump(var LN)`. That is how the measurements above were taken.

## The migration note

A D4 script can notice this, so it owes an entry. **Put it on `docs/migration-notes/d4-values.md`, not on `docs/migration-notes/d4-language.md`.** The language page is 3,963 words against the 4,000-word cap that `python tools/docs-size-check/check_size.py` enforces, so an entry there would push it over and turn this ticket into a page split; the values page is at 2,329 words and already holds the two neighbouring `foreach` entries a reader of this one will want, which makes it the better home on its own merits. Say what a script would see change: a variable read after such a loop, an operator's result assigned after one, and the managed streams the body's values held. The `Look for` cell has a literal to name - `foreach` - so it does not need the `nothing literal` form. Run `python tools/docs-migration-notes/check_notes.py` afterwards.

Nothing is owed to the developers' guide: it already documents the expansion with the block in it, and this change makes the implementation agree with what is written there. Nothing is owed to `docs/architecture/`: the scope rule is a statement-compilation detail with no page of its own, and the four compile sites now say it consistently.

## TODO

- Change the body of `CompileForEachStatement` in `src/engine/DAE/Compiling/Compiler.cs:1493` from `CompileStatement` to `CompileFrameNode`, and leave a short comment there saying the rule - a loop body is a scope - and that the other three looping statements already compile their bodies this way.
- Delete the `// TODO: Stack imbalance ...` note at `src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs:451`, which the fix settles.
- Replace the two notes at `src/engine/DAE/Runtime.Instructions/ListNodes.cs:1144` and `:1475` with one line each saying the body of the expression form is an expression and cannot allocate a slot.
- Add the loop-body-is-a-scope block to `tests/libraries/TestFramework.Coverage.Scripts/Documents/LanguageConstructs.d4` covering all four loop forms, the operator-result shape and the stream count, as described above.
- Add the migration-notes entry to `docs/migration-notes/d4-values.md` and run `python tools/docs-migration-notes/check_notes.py`.
- Build (`dotnet build Dataphor.slnx` - a coverage script is run from `artifacts/layout`, so an edited `.d4` needs the build before a `--no-build` test run reads it) and run the targeted tests: `dotnet test tests/DAE.Server.Tests --no-build --filter "Name=LanguageConstructs|Name=Operators|Name=StreamValues|Name=BinaryComparison|Name=OperatorText|Name=DeferredConstraintChecking"` and `--filter "FullyQualifiedName~AssignmentValueOwnershipSlotTest"`. Name the filters used in the handoff.
- Preserve each file's line endings and byte-order-mark state: all of these are CRLF, and `ImperativeNodes.cs` is the only one with a byte-order mark.
