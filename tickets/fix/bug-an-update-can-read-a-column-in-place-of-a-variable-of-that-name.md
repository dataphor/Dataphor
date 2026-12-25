description: Updating rows through a combined table expression can add a second copy of a row instead of changing it, with no error, when a variable used to choose the rows has the same name as a column.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/TableNode.cs, src/engine/DAE/Runtime.Instructions/JoinNodes.cs, src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/DAE/Compiling/Symbols.cs
repro: verified
severity: corruption
likelihood: unusual
----
# An update can read a column in place of a variable of that name

To carry out an update through a union, a join, a projection and similar, the engine first looks up the row as it is now. It does that by writing the table expression out as D4 and compiling it again. The second compile sees more names than the statement did, so a variable in the expression can be taken for something else. The lookup then finds nothing, and the update goes wrong.

Found while fixing `bug-an-aggregate-reads-its-own-operand-in-place-of-a-variable-of-that-name`. That is the same kind of mistake at a different place, and its fix does not touch this.

## Measured 2026-12-25

`dataphor d4 run --in-process`, no device. `T { I, K }` holds `(1,10) (2,10) (3,20)`. The key is `{ I, K }` in the first, second and fourth rows below, and `{ I }` in the third. Each case was run beside a control that differs only in the variable's name, or in the extra row variable not being declared; the control for the last row is that of the second.

| Statement | Control | Result |
|---|---|---|
| `var V := 2; update (((T where I >= V) rename { K V }) union ((T where I >= V) rename { K V })) where I = 2 set { V := 77 }` | `(2,10)` becomes `(2,77)` | **`(2,10)` stays and `(2,77)` is added** |
| `var L := 2; var LRow : row { L : Integer } := row { 99 L }; update ((T where I >= L) union (T where I >= L)) where I = 2 set { K := 77 }` | `(2,10)` becomes `(2,77)` | **`(2,10)` stays and `(2,77)` is added** |
| `var V := 2; update (((T where I >= V) rename { K V }) remove { V }) where I = 2 set { I := 7 }` | works | refused: *Value required for column "K"* |
| the second statement with the variable named `ASelectRow` and no row variable | works | refused: *A nil was encountered where a value was expected* |

With the key `{ I }`, the first statement is refused with *another row already has the same values for key* instead of adding a row. An update of the same kind through a join gave the right answer.

The second case needs no rename and no column of the same name in the table: a row variable that has a column named like another variable is enough.

## Where it comes from

Read in the code; the results above fit it, but no fix was tried. `TableNode.CompileSelectNode` compiles `<the emitted expression> where <its key equals ASelectRow>`. Two things put extra names in reach of the emitted expression:

- `ASelectRow` is pushed in a row context before the expression is compiled, so its columns, which are the columns of the result, are found before the caller's variables. Its own name can also collide with a variable.
- `TableNode.PushSymbols` enters a row context and then pushes all the caller's symbols, so the columns of every row variable the caller has become names too. In the original statement they were not.

`EnsureLeftExistsNode` and its siblings in `JoinNodes.cs` push `new` in the same way, and `CompileNode` in `OrderNodes.cs` uses `PushSymbols`. Neither has been seen to fail.

## Expected behaviour

A name in the expression means what it meant in the statement the caller wrote, whatever the columns of the result or of the caller's row variables are called. Only the comparison the engine adds should see the row being looked up.

## Related

`bug-a-running-operator-reads-the-callers-session-table` (backlog) concerns the same compile step but a different question: which tables, rather than which variables, the emitted text can see.
