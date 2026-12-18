description: A table can say that the engine should not police one of its uniqueness rules. When a query derives a new table from that one, the derived table forgets that the rule is unpoliced and claims the engine is checking it. Nothing acts on the wrong answer today, but anything that starts reading it will be misled.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/TableNode.cs, src/engine/DAE/Schema/TableVar.cs, src/engine/DAE/Runtime.Instructions/JoinNodes.cs, src/engine/DAE/Runtime.Instructions/ExtendNode.cs, src/engine/DAE/Runtime.Instructions/RenameNode.cs, src/engine/DAE/Compiling/Compiler.cs
tradeoffs: No live reader of the flag sees a derived table variable today, so this is correctness for its own sake; and the honest fix touches every place the engine infers a key - the join inference alone is two dozen decisions about what the combination of two keys claims - which is a wide change in a place where a wrong one is expensive and hard to see.
----
## The two records of one fact

A D4 key may carry the tag `DAE.Enforced = "false"`: the application promises the values are unique and asks the engine not to check. The engine keeps that fact twice - as the tag in the key's metadata, and as `Schema.Key.Enforced`, a C# flag that `Compiler.CompileKeyDefinition` sets from the tag when the key is created and that defaults to `true`.

Key *inference* - what builds the keys of the table variable a query's plan node carries - copies the metadata and drops the flag. `TableNode.CopyKey` (`src/engine/DAE/Runtime.Instructions/TableNode.cs:261`) carries `IsSparse` and inherits the metadata and says nothing about `Enforced`; so does `Schema.TableVar.CopyTableVar` (`src/engine/DAE/Schema/TableVar.cs:2659`). The join, extend and rename nodes build their keys themselves and each decides `IsSparse` for the key it is building, and none of them decides `Enforced`. So every key of every derived table variable reads as policed, whatever its source claimed.

Measured on 2026-12-13 at `936330ca`, through an in-process engine: a base table with `key { U } tags { DAE.Enforced = "false" }` reports `Enforced = false` for that key, and the same key inherited through a `where` reports `true`.

`Compiler.MakeCopiedKeysTheTablesOwn` is the evidence that this has been met before: it exists to re-derive the flag from the metadata for the keys a `create table ... from (expression)` copies, and its remarks say so. It fixes one path. Every other path still loses it.

## Why nothing is wrong today, and what changes that

The flag has few readers, and none of them is handed a derived table variable:

- `Compiler.CompileTableVarKeyConstraints` reads it only for a key that is not inherited, and every inferred key is inherited.
- `NativeTable.AccessPaths` reads it to decide whether a key's order needs completing before a tree is keyed on it, and the tables it is asked about are base tables in the in-memory device, whose keys are the table's own.
- `alter table ... create key` reads it on the key being added.
- The `Keys` catalog operator reports it as a column. This is the one that *would* show the wrong answer to a user, over a derived expression - and it cannot be reached at all right now, for an unrelated reason (`bug-the-keys-of-an-expression-cannot-be-read`).

So the wrong value is dormant rather than harmful. What makes it worth fixing is that the next thing to ask "is this key policed?" about a derived table variable gets a confident wrong answer, and nothing warns. `Compiler.IsOrderUnique` was briefly such a reader: `bug-sorting-by-an-unenforced-key-column-fails` made it ask whether a key is policed, and because the flag cannot be trusted on a derived table variable it read the metadata tag instead, with a remark pointing here. `decide-what-an-unchecked-uniqueness-rule-promises` has since settled that the engine relies on an unenforced key when it plans and orders a table (`docs/reference/tags.md`, `Enforced`), so that predicate asks the question no longer and reads neither record. The workaround is gone, and so is the one reader this ticket was going to unblock.

## What done looks like

**One record of whether a key is policed, which inference cannot drop.** Two shapes, and the first is probably right:

- **Derive the flag.** Make `Schema.Key.Enforced` answer from the key's own `DAE.Enforced` tag rather than from a field, with the setter writing the tag. Every inference path already inherits the metadata, so every one of them gets the right answer with no per-site change, and the two assignments that re-derive it today (`CompileKeyDefinition` and `MakeCopiedKeysTheTablesOwn`) become redundant and go. The hazards to work through: `Schema.Key` is a public type an extension can build, so a setter has to cope with metadata that is not there yet; and a setter that writes `DAE.Enforced = "true"` where no tag existed would add a tag to what the catalog emits for that key, which is a change to printed D4 and to the catalog's own scripts - so the redundant assignments have to go rather than be left writing tags back.
- **Carry the flag at every site.** Mirror what each site already does for `IsSparse`: where a key is copied from one source key, carry its flag; where it is built from two, a key is policed only if both sources are, which is the dual of the `||` the sparse decision uses. That is about two dozen one-line decisions, most of them in `JoinNodes.cs`, each needing the surrounding inference read to know which source key the new one stands for.

Either way the check is the same: an unenforced key inherited through a `where`, a projection, a rename, an `adorn`, each join flavour and a `create table ... from` must all report unpoliced. `tests/libraries/TestFramework.Coverage.Scripts/Documents/JoinKeyInference.d4` is where the join half of that belongs; it already characterizes what each join infers.

No reader goes back to the flag when this lands: the ones that remain are `NativeTable.AccessPaths`, which is only ever asked about a base table's own keys, and the `Keys` catalog operator, which is the one that would show a user the wrong answer and cannot be reached at all yet. That weakens the case for the work without removing it - the record is still wrong, and the next reader of it still gets a confident wrong answer with nothing to warn them.

`TableNode.CopyKey` is also edited by `bug-the-keys-of-an-expression-cannot-be-read`, which is in flight: it gives that method and its order counterpart a `Plan` first parameter, so that the keys and orders of a derived table variable carry a catalog identifier again. That is a different fact at the same site and does not change anything this ticket has to decide; expect the signature, not the body, to have moved.
