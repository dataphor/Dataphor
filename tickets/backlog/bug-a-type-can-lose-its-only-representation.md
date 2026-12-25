description: An application can remove the only description of what a type's values are made of. The statement is accepted, but after the server restarts the type can be neither used nor dropped.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Compiling/Compiler.cs, docs/migration-notes/d4-language/comparing-and-ordering-values.md
difficulty: medium
repro: verified
severity: corruption
likelihood: contrived
tradeoffs: Nobody has a reason to remove a type's only representation and keep the type, so this is reached by mistake, and refusing it adds a check to a statement that otherwise works.
----
# A type can lose its only representation

## Reproduction

Measured 2026-12-25 with `dataphor d4 run --in-process`, before and after `bug-dropping-a-types-generated-comparison-stops-the-server-opening`, with the same result:

```
create type T { representation T { X : Integer, Y : Integer } };
alter type T { drop representation T };
```

Both statements succeed. After a restart the first use of `T` fails with *Errors occurred while attempting to deserialize catalog object id (…)*, caused by *Unable to determine a default conveyor for scalar type "General.T"*. `drop type T` fails in the same way, so the type cannot be removed.

## Cause

The type's values are stored in the form its representation describes. The compiler needs that form when it loads the type, and refuses a definition that has none. `AlterScalarTypeNode.DropRepresentations` (`DDLNodes.cs`) does not ask whether the representation it drops is that one.

Not affected: a type declared `like` another, whose drop is refused because a conversion uses it, and a type with a second representation of its own (measured with one written in terms of the first, where the second was the one dropped).

## Expected

`alter type` refuses to leave a type with no representation to store its values in. One statement that drops such a representation and creates its replacement should be considered: `AlterScalarTypeNode` applies the two in separate steps, and that case was not run.

The migration note on refused operator drops, on the page in `files:`, warns about this. Remove the warning with the fix.
