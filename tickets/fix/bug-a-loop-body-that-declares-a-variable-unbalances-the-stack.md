description: A loop whose body is a single variable declaration - no begin/end around it - quietly corrupts the rest of the routine: variables after the loop read the wrong thing, and the routine either returns nothing or fails with an internal error that names a .NET type.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Language.D4/Parser.cs, src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs, src/engine/DAE/Runtime.Instructions/ListNodes.cs, src/engine/DAE/Compiling/Compiler.cs, docs/developers-guide/d4-imperative-statements.md
repro: verified
severity: wrong-result
likelihood: unusual
tradeoffs: The shape is unusual - a loop whose whole body is a declaration does nothing useful with the variable it declares, so it is almost always a typo for a missing begin/end - and the fix is in how a loop body gets a scope, which is shared ground between the parser, the compiler and four plan nodes rather than a point change at one site.
----
## What happens

A D4 loop takes a single statement as its body, and a variable declaration is a statement. So this is legal D4:

```
foreach LRow in cursor(ZV) do
	var LY : Integer := LRow.ID;
```

A variable declaration takes a slot on the process's stack and relies on the enclosing scope - a `begin ... end` block, an operator body - to give that slot back. There is no scope here: the loop body is the declaration itself. So every turn of the loop takes one more slot and gives none back, and the stack is one slot deeper per turn by the time the loop ends.

Everything after the loop then reads the wrong slot, because a variable reference is compiled as an offset from the top of the stack and the compiler counted on the loop body balancing. What that looks like from a script depends on what happens to be in the slots. Measured on a three-row loop inside an operator, with the statement above as the whole body:

- the operator's own `result` assignment after the loop went somewhere else, so the operator returned nothing and the caller got `Invalid value type "<null>"`;
- and a variable read after the loop produced an internal error naming a .NET type - `Unable to cast object of type 'System.Int32' to type 'Alphora.Dataphor.DAE.Runtime.Data.IRow'` - rather than any D4 error.

Nothing warns at compile time and nothing says the stack is out of balance. The script just stops meaning what it says, part way through.

## Why it is one defect and not three

The engine already knows about this. The three `foreach` plan nodes carry the same hand-written note at the point where they put their loop variable's slot back - `// TODO: Stack imbalance if the iteration statement allocates a variable` - at `ImperativeNodes.cs:451` (`ForEachNode`), `ListNodes.cs:1144` (`ListForEachNode`) and `ListNodes.cs:1474` (`TableForEachNode`). The note has been there since the port began; what is new is that the behaviour has now been run and recorded above.

But `foreach` is not what is wrong. The missing thing is one rule - **a loop body is a scope** - and it is missing in three of the four looping statements rather than in the three plan nodes that happen to carry the note. Which loops take a bare statement as their body is settled in the parser (`src/engine/DAE/Language.D4/Parser.cs`):

| Loop | Body as parsed | Affected |
| --- | --- | --- |
| `foreach ... do <statement>` | a bare statement; the three `foreach` nodes execute it directly | yes - reproduced above |
| `while <condition> do <statement>` | a bare statement (`WhileStatement`, line 3735); `WhileNode` executes it with no stack bookkeeping at all | by inspection |
| `for ... do <statement>` | desugared to a `while` whose body is a `try ... finally` holding the bare statement and the increment; `TryFinallyNode` opens no scope either, and the increment in its `finally` assigns to the loop counter through an offset the body has already shifted | by inspection, and worse than the others for that reason |
| `do <statements> while <condition>` | a `DelimitedBlock`, always - the parser gives this one a block whether the source wrote `begin ... end` or not | no |

Only the `foreach` arm was reproduced live: a `while` or `for` body that declares a variable *and* advances its own counter cannot be written as one statement without an operator that has a side effect, which is why the other two were left at inspection. They are the same code shape and the same absent rule.

The specification already says so. [The developers' guide](../../docs/developers-guide/d4-imperative-statements.md), under *Foreach Statement*, gives the expansion the compiler is meant to produce, and **both** arms of it wrap the body in a block:

```
while LCursor.Next() do
begin
    <qualified identifier> := LCursor.Select();
    <statement>;
end;
```

A `begin ... end` releases what was declared inside it, so a body expanded that way gives its slot back on every turn and the imbalance cannot happen. This is the implementation diverging from its own written expansion, in the same way and at the same statement as `bug-a-cursor-loop-variable-stays-stale-once-written` did - that one was the assignment inside the loop, this one is the block around the body.

## What should happen

A loop whose body declares a variable runs correctly: each turn declares the variable afresh, releases it at the end of that turn, and leaves the stack where it found it, so that the rest of the routine reads the variables it names. The reasonable candidates are the parser or the compiler giving every loop body a block, the way `do ... while` already gets one and the way the documented expansion describes - which would cover every looping statement at once - or each loop node opening and releasing a scope around its body; which of the two is a design question for the fix stage, and whether a one-statement body that declares a variable should instead be rejected at compile time is a third option worth weighing, because such a body can do nothing with what it declares and is nearly always a missing `begin ... end`.

Expected behaviour to pin, at the lowest layer that shows it - a D4 script through the in-process engine harness:

- an operator with a `foreach ... do var ...` body returns the result it assigns after the loop, and a variable read after the loop reads its own value;
- the same for the `while` and `for` forms (the `do ... while` form already gets a block from the parser and needs no case of its own);
- a value of a type the engine keeps in a managed stream, declared in such a body, is released per turn rather than held - the stream count is back where it started once the loop has finished.

## How it was found

Reviewing `bug-a-cursor-loop-variable-stays-stale-once-written`, which moved each `foreach` node's store of its loop variable inside the iteration. The question asked was whether storing once per turn rather than once per loop made this pre-existing imbalance worse, since the store names the slot by the same drifting offset. It does not: the script above was run against the engine with that fix and with it backed out, and both are broken - with the fix the operator returns nothing, without it the read after the loop throws the cast error. Neither arm of that comparison is a correct run, which is this ticket.
