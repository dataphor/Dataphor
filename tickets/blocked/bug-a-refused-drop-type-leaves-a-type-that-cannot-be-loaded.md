description: Dropping a type that something still uses is refused only after parts of the type are already gone, so a program that catches the refusal and carries on is left with a type, and tables using it, that cannot be opened again. Fixing it needs a decision on whether dropping a type may also delete tables, as it sometimes does today.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Schema/Catalog.cs, tests/DAE.Server.Tests/GeneratedOperatorDropTest.cs, docs/developers-guide/d4-catalog.md
difficulty: medium
repro: verified
severity: corruption
likelihood: unusual
needs: decision
question: When a table has a key on a type, should dropping the type be refused, or go on deleting the table and its rows too?
options:
  - A: Refuse to drop a type while any table, type or operator somebody wrote uses it, before changing anything. → fix
  - B: Keep deleting what is deleted today, but decide whether to refuse before changing anything. → fix
recommend: A — a table that only has a column of the type is already protected, so deleting one with a key on it looks accidental.
if-nothing: Dropping a type can go on deleting tables with their rows, and a caught refusal can go on damaging the catalog.
reversible: yes — it is one check in one statement, and going back to B later loses nothing.
confidence: low — 3.1 has the same code, and whether any application's scripts rely on the deletion could not be checked.
checked: 2026-12-25
----
Blocked: the specification is silent on what `drop type` does to objects that use the type. Choosing A or B unblocks it.

# `drop type` decides too late whether it is allowed

Both arms are in `DropScalarTypeNode.InternalExecute` (`src/engine/DAE/Runtime.Instructions/DDLNodes.cs`). It drops the type's constraints, default and special values, then everything the engine generated for the type (`DropGeneratedDependents`), and only then asks whether anything else uses the type (`CheckNoDependents`).

Measured 2026-12-25 with `dataphor d4 run --in-process`, a second process standing for the restart. The engine of `0bbb942f` gives the same results as the one after `bug-dropping-a-types-generated-comparison-stops-the-server-opening`, except that the last line of the first arm (reading and dropping the table) was run on the newer engine only.

## Arm 1: a refusal that was caught leaves a broken type

```
create type T { representation T { X : Integer, Y : Integer } };
create table X { W : Integer, V : T, key { W } };
insert row { 1 W, T(1, 2) V } into X;
begin
	BeginTransaction();
	try
		Execute('drop type T;');
	except
		on E : Error do begin end;
	end;
	CommitTransaction();
end;
```

The drop is refused because `X` uses `T`, but the type's generated operators have gone by then, and D4 does not undo a failed statement inside a transaction. After a restart, both `Count(X)` and `drop table X` fail with *Catalog object header for object id (…) does not exist in the catalog store* (113239). The rows can no longer be reached. The same happens for `create type T like Integer`. A refusal outside a transaction is undone completely.

`refused-alteration-keeps-the-new-definition` settled a related question for `alter table`: a failed statement is not undone. That does not settle this one, because here the result is a catalog that cannot be read, and refusing before the first change needs no undo.

## Arm 2: whether a table goes too depends on its key

| Declared over `create type T like Integer` | `drop type T` |
|---|---|
| `create table X { W : Integer, V : T, key { W } }` | refused, naming `X` |
| `create table X { V : T, key { V } }` | succeeds, and `X` is gone with its rows |

The key makes the table depend on the sort the engine generated for the type, and `DropGeneratedDependents` drops whatever depends on a generated object. A type declared `like` the dropped one goes for the same kind of reason, through its generated conversions.

## The options

**A.** Before the first change, refuse with the existing error 105171 if anything the engine did not generate, and that is not the type's own part, depends on the type. This covers both arms. `ATypeIsStillDroppedWithATypeLikeIt` in `GeneratedOperatorDropTest` records today's behaviour for a `like` type and would have to change. It needs a migration note: a script that drops a type before its tables would have to drop the tables first.

**B.** Work out what the drop script would take, and refuse before the first change if anything else uses the type. The deletion stays as in 3.1, and the Developer's Guide should then say that it happens.
