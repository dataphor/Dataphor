description: A query on a view gives the wrong rows when the person running it has a temporary session table with the same name as the table the view reads. The view reads their temporary table instead of the real one, with no error.
prereq: bug-an-operator-is-recompiled-with-its-callers-names
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/TableNodes.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Compiling/Plan.cs
repro: verified
severity: wrong-result
likelihood: unusual
tradeoffs: It needs a session table with the same name and library as a stored table that a view reads, the code that does it is original, and an application could conceivably rely on the substitution.
----
# A view reads the caller's session table

## What happens

A session table hides a stored table of the same name in the session that created it. That is meant for the statements the session itself runs. It also happens inside a view, whose expression was written by somebody else.

Measured 2026-12-24 with `dataphor d4 run --in-process`, in one library:

```d4
create table QTab { ID : Integer, key { ID } };
create view QView QTab where ID > 0;
create session table QTab { ID : Integer, key { ID } };
insert table { row { 1 ID }, row { 2 ID } } into QTab;
```

`Count(QView)` answers 2. The stored table is empty, so the answer should be 0.

## Cause

A reference to a view compiles the view's expression again in the caller's plan (`DerivedTableVarNode.DetermineDataType`), and the compiler searches the session's tables before the catalog. The expression names its table in full (`.General.QTab`), which does not help: a session table is registered under the same full name, so `Count(.General.QTab)` counts the session table too.

`Compiler.ReinferViewReferences` compiles the same expression to work out the view's references and will have the same fault. That was read in the code and not tried. Neither was an insert, update or delete through a view, which would change the session table.

## Expected behaviour

A view over a stored table reads that table, whoever queries it. A session view goes on seeing the session's tables.

## What to know before designing it

- The ticket this one waits for gives `Plan` a context in which the session's tables and operators are not searched, for exactly this rule about stored operators. Pushing it around the two compiles named above, for a view that is not a session view, should be enough. That was not tried.
- A stored table cannot be created while the session has a session table of the same name: the error is that its key cannot reference an object that is not contained within a library. Measured, loud, and a different statement, but the same search order causes it.
- `bug-a-repeated-query-on-a-view-is-refused-after-its-owner-loses-a-right` changes the same class.
- `ApplicationTransactionDevice.ResolveSourceOperator` finds an operator by its catalog name in the caller's plan, session operators first. Today a session operator of that name has already won when the caller's statement was compiled, so it makes no difference. Once a view is compiled without the session's operators, that lookup needs the same context.
