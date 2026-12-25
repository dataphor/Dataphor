description: Exporting a catalog as a script leaves out that an application dropped the comparison generated for one of its types, so a script with a replacement comparison fails when it is run to rebuild the catalog.
prereq: bug-dropping-a-types-generated-comparison-stops-the-server-opening
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Schema/Catalog.cs, src/engine/DAE/Schema/ScalarType.cs
repro: verified
severity: wrong-result
likelihood: unusual
tradeoffs: An application normally rebuilds from its own scripts, which do contain the drop, so only a catalog moved by exporting it is affected.
----
# A scripted type forgets that its comparison was dropped

## Reproduction

Measured 2026-12-25 with `dataphor d4 run --in-process`. Create a type, drop its generated `iCompare`, declare another, and ask for `ScriptLibrary('General')`:

```
create type .General.OwnCmp like System.Integer static tags { … };
create operator iCompare(const L : OwnCmp, const R : OwnCmp) : Integer begin result := R.Value ?= L.Value; end;
```

There is no `drop operator` between the two. Creating the type generates an `iCompare` again, so running those two statements on an empty catalog stops with *The operator "General.iCompare" already has a definition for the signature "(General.OwnCmp, General.OwnCmp)"*.

Where the comparison was dropped and not replaced, the script is only the `create type`. It runs, and silently brings the dropped operator back.

## Expected

A script of a type whose generated `iEqual`, `iCompare` or `IsSpecial` was dropped says so, with a `drop operator` after the `create type` and before any replacement. Once the prerequisite lands, a type knows this about itself: its reference to the operator is empty although a type of its kind would have been given one. The text is what `Script`, `ScriptLibrary` and `ScriptCatalog` return; the definition kept in the catalog store must not change.
