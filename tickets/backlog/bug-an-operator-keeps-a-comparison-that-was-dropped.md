description: When an application replaces the comparison that was generated for its own type, operators written earlier go on using the old one, so the same two values can compare differently in two places.
prereq: bug-dropping-a-types-generated-comparison-stops-the-server-opening
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Plan.cs, src/engine/DAE/Runtime.Instructions/DDLNodes.cs
repro: verified
severity: wrong-result
likelihood: unusual
tradeoffs: A type's comparison is normally replaced straight after the type is created, before anything uses it, and recording the dependency exactly changes what every stored catalog object lists as its dependencies.
----
# An operator keeps a comparison that was dropped

## Reproduction

Measured 2026-12-25 with `dataphor d4 run --in-process`:

```
create type OwnCmp like Integer;
create operator Cmp(const A : OwnCmp, const B : OwnCmp) : Integer begin result := A ?= B; end;
drop operator iCompare(OwnCmp, OwnCmp);
create operator iCompare(const L : OwnCmp, const R : OwnCmp) : Integer begin result := R.Value ?= L.Value; end;
select Cmp(OwnCmp(1), OwnCmp(2));   // -1, the dropped comparison
select OwnCmp(1) ?= OwnCmp(2);      // 1, the replacement
```

With the prerequisite's fix prototyped, `Cmp` still answers -1 after a restart.

## Cause

`Plan.AttachDependency` records a dependency on an operator the compiler generated for a type as a dependency on the type. So dropping the operator finds nothing that depends on it, and is allowed. An operator the application declared itself is recorded exactly, and dropping that one is refused while something uses it. The prerequisite ticket deals with the type's own sorts and device maps, which can be found from the type; it does not deal with operators, constraints, defaults or a declared sort that were compiled against the dropped operator. Only the operator case was run.

## Expected

Either dropping the generated comparison is refused while something compiled against it exists, as it is for a declared one, or those objects use the replacement. Refusing agrees with what the engine does elsewhere.
