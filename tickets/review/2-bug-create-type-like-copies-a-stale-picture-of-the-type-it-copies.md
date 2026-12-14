description: A type declared as a copy of another type used to remember what that other type looked like the first time the statement ran, so running the same statement again rebuilt the copy from the old picture. It now copies the other type as it stands at that moment.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Server/ServerProcess.cs, tests/DAE.Server.Tests/HeldPlanStalenessTest.cs, docs/migration-notes/d4-language/prepared-plans-and-the-plan-cache.md, tools/docs-migration-notes/pages.tsv, docs/modernization-plan/known-defects.md
repro: verified
----
# What landed

`Compiler.CompileCreateScalarTypeStatement` no longer writes anything into the statement it compiles. The definitions a `like` clause copies from the liked type now go into working collections that start as copies of the statement's own lists, and every read below the generation block reads those instead of the statement:

- `representations` (a `RepresentationDefinitions`) for the liked-representation loop and the `As<liked type>` fallback, read by the host-implemented loop, the D4-implemented loop and the dead `USETYPEINHERITANCE` block. A generated definition is still inserted ahead of the caller's own, so the like representation is still the new type's default representation.
- `constraints`, `specials` and `defaultDefinition` for the three blocks that copy those, read by their respective compile loops.
- `classDefinition` for the conveyor a class type inherits from its parents, read by the `if (classDefinition != null)` block and by `node.ScalarType.ClassDefinition = classDefinition`.

The three guards that ask "does this collection already hold one of this name" now ask it of the working collection, so a caller's own definition still wins over a generated one and the `As<liked type>` fallback still fires when the caller has taken the natural name — exactly as on a first compilation, which is the only compilation a statement as parsed ever had.

`Compiler.HasGeneratedRepresentation` is deleted with its remarks: with nothing written into the statement there is no earlier output for it to recognise.

# How it was verified

**The reproduction was run both ways, not inferred.** The new case `HeldPlanStalenessTest.TestAHeldCreateTypePlanCopiesTheLikedTypeAsItStandsNow` passes against the fix. Then the constraint arm alone was put back the way it was (the write *and* the read, so the behaviour was genuinely the old one rather than a type with no constraint), the solution rebuilt, and the case failed with the liked type's old constraint in the child's create script:

```
create constraint Len ((.System.Length(.General.HPLikeParent3.ReadValue(.General.HPLikeChild4.ReadHPLikeChild4(.value))) <= 5))
```

where `<= 3` is what the liked type carried by then. The other seven cases of the fixture passed in that state, which is what says the case is specific. `Compiler.cs` was then restored from a byte copy taken before the revert and rebuilt; `git diff` on it shows only the intended change.

So the ticket's `repro: static` is now `verified`.

# What the reviewer should test

One test was added and nothing was deleted.

| Test | What it verifies |
|---|---|
| `HeldPlanStalenessTest.TestAHeldCreateTypePlanCopiesTheLikedTypeAsItStandsNow` | A `create type ... like` plan executed a second time builds the new type from the liked type's constraint as it is then, not as it was at the first execution. The instrument is the create script the catalog emits for the child: `<= 3` present and `<= 5` absent. |

The existing `TestAHeldCreateTypePlanBuildsTheTypeItsStatementDescribes` is the guard on the other half — it fails loudly if a second system-provided representation ever appears again — and its remarks were reworded, since they named the deleted method.

No test was added for the other four arms (representations, default, specials, inherited conveyor). Each is the same change, a constraint is the only one whose before and after read legibly in one script, and the ticket said so explicitly. That is the judgement most worth a second opinion.

# Known gaps and things left standing

- **The inherited-conveyor arm is covered by inspection and by the corpus, not by a case of its own.** The only `create type ... from class` in the whole tree is `Dynamic` in `libraries/System.Internet/Documents/Register.d4`, and it has no parent types, so the branch that copies a parent's conveyor is not exercised by any D4 in the repository. The `Internet` and `DynamicEvaluation` coverage scripts were run and pass, which covers the class-type path itself; the *inherited* conveyor has no coverage before or after this change. Not filed as a gap ticket — the arm is three renamed reads of a local whose value is identical on a first compilation.
- **The `NOTE:` in `ServerProcess.RecompileStatementPlan`'s remarks was corrected only where it named the conveyor.** It now says two sites rather than a few, names the two that remain (a metadata tag the compiler computes, an indexer expression's resolved by-clause), and records that the conveyor was a third until this ticket. Everything else in it stands, including the deep-clone answer it proposes for the general problem — which is `debt-compiling-a-statement-must-not-change-the-statement`'s subject, not this ticket's. The sibling remark on `RecompileExpressionPlan` ("its remarks' two notes apply here unchanged") was left alone: it is still true.
- **One change beyond the ticket's task list, and it should be checked.** The K49 row of `docs/modernization-plan/known-defects.md` named `Compiler.HasGeneratedRepresentation` twice — in its prose and in its files column — and that method no longer exists, so a reader of the register would grep for it and find nothing. Both mentions were corrected minimally: the prose now says the guard was the fix *then* and that this ticket removed the reason for it, and the files column names `CompileCreateScalarTypeStatement`. The rest of the row, which is the record of what K49 measured, was not touched. If the reviewer would rather the register froze what was true when the row was written, this is the edit to undo.
- **Nothing was parked as a tripwire.** The one thing considered — that the working collections copy the statement's lists on every compilation of every `create type`, including the common case with no `like` clause where nothing is generated — is three empty-list allocations against a compilation that builds a scalar type, its representations, its comparison operators and two conversions. Not measured, and not worth measuring; said here rather than as a `NOTE:` because there is no condition under which it becomes work.

# What was run

`dotnet build Dataphor.slnx` — 0 errors, 203 warnings (all pre-existing; the same count the sibling ticket's review recorded).

Targeted tests only, per the project's fix-and-implement rule, in two runs:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=HeldPlanStalenessTest|Name=PreparedPlanRecompileTest|Name=SchemaCacheInvalidationTest|Name=CreateStatementTagRerunTest|Name=Types|Name=Types.CompoundEquality|Name=Types.Coordinate|Name=Types.Length|Name=LibraryTypes|Name=SerializationTypes|Name=DML|Name=ImplicitConversions|Name=Sorts|Name=Aggregates|Name=References|Name=EventHandlers|Name=SecurityLibrary|Name=Domains|Name=LibraryDomains|Name=SerializationDomains"
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=Internet|Name=DynamicEvaluation"
```

The first: 44 cases, 41 passed, 3 skipped, 1 m 13 s. The three skips are the coverage scripts `Domains`, `LibraryDomains` and `SerializationDomains`, each a `known-failure` recorded in `tests/DAE.Server.Tests/coverage-manifest.json` against `test-pre-3-1-scripts-policy`; the run reports 3 matched, 0 mismatched, 0 unexpectedly passing, so they failed in their recorded way. Pre-existing and already tracked — nothing written to `tickets/.pre-existing-error.md`.

The second: 2 cases, both passed, 13 s. Added because this ticket touches the class-type conveyor arm and these two are the only scripts that register a `from class` type.

The coverage-script set is every script in the manifest that creates a scalar type with a `like` clause, plus the fixtures the ticket named. No part command and no regression ring — that is review's, which knows to widen it. Suggested ring for review: these, plus the rest of the `Types.*` and `Serialization*` scripts and the fixtures over what a create statement leaves behind (`DeviceOperatorMapDefaultClassTest`, `ViewTagPrecedenceTest`, `CatalogRollbackSnapshotTest`).

Docs checkers: `python tools/docs-migration-notes/check_notes.py` reports 349 entries on 34 pages and 0 errors; `python tools/docs-size-check/check_size.py` reports 63 files and 0 over the limit. The migration-notes page measures 1,863 words of its 4,000-word cap after the new entry.

# The migration note

One entry, on `docs/migration-notes/d4-language/prepared-plans-and-the-plan-cache.md` where the held-plan rows already live, with its `pages.tsv` line (key `9c09dbdc90b8`). `Look for` is `` `create type`, `like`, `105236` `` — all three appear in the entry's own row, per the cross-check in `tools/docs-migration-notes/README.md`. The entry carries the measured before-and-after from the reproduction above and says what an application can now notice: a re-used `create type ... like` plan can produce a type the first execution did not, one whose liked type has since lost a constraint for instance. It also records that the earlier half of this defect — the duplicate system-provided representation that failed with error 105236 — stays fixed, since the row's `Look for` sends a reader who greps `105236` here.

No architecture text and no new known-defects row, for the reasons the sibling ticket `bug-the-compiler-writes-into-the-statement-at-two-more-sites` gives; the architecture page's word count was not re-measured, because nothing was added to it.
