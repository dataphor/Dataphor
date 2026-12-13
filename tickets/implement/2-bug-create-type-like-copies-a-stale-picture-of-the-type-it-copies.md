description: A type declared as a copy of another type remembers what that other type looked like the first time the statement ran. Because the engine now compiles such a statement afresh whenever its plan is used again, running the same statement a second time builds the copy from that old picture instead of from the type as it is now.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/HeldPlanStalenessTest.cs, docs/migration-notes/d4-language/prepared-plans-and-the-plan-cache.md
repro: static
difficulty: medium
----
## What the statement does and what goes wrong

`create type X like Y` declares a new scalar type that carries copies of what `Y` has: a representation that wraps a `Y` value, the representations that read `Y`'s value out as a native value, `Y`'s default, `Y`'s constraints, `Y`'s specials, and, for a class type, the conveyor class `Y`'s parents supply. `Compiler.CompileCreateScalarTypeStatement` (`src/engine/DAE/Compiling/Compiler.cs:5830`) builds each of those copies and writes them **into the statement's own parse tree**, each behind a guard that asks "does the statement already have one of this name", and then compiles the statement's lists - which now hold the generated definitions beside the caller's - into the new type.

That works once. On a second compilation of the same statement the guards find the first compilation's own output and skip, so the second run builds the new type out of the picture of `Y` that the **first** run took. A `Y` that gained a constraint, lost one, had one rewritten, or whose representation accessors changed between the two runs is not reflected in what the second run creates. The engine recompiles a held statement plan before every execution after the first, and a query plan on any catalog change, so this is reached in ordinary use rather than in theory.

Read from the code, not measured. What confirms it is the test below.

## Why this is not already fixed

The duplicate-representation half of this was measured and fixed on 2026-12-07, in the review of `bug-a-held-query-plan-keeps-answering-from-a-stale-catalog`. One guard - the flag saying "a like representation has been generated" - was set only where the loop actually inserted a definition, so on a second compilation the flag stayed false and the compiler generated a *second* system-provided representation beside the first, named `As<liked type>`. The type then had two and the compilation failed with `CompilerException` 105236 instead of creating the type. That guard is now `Compiler.HasGeneratedRepresentation` (`:5815`), with its reproduction in `HeldPlanStalenessTest.TestAHeldCreateTypePlanBuildsTheTypeItsStatementDescribes`.

So the second compilation no longer *duplicates* the generated definitions - but it still does not *rebuild* them, which is this ticket. The guard cemented the stale picture rather than removing it, and its own remarks say as much: a definition the caller wrote carries `IsGenerated` false, so the flag exists only to recognise the compiler's own earlier output in the statement.

A `NOTE:` at `ServerProcess.RecompileStatementPlan` (`src/engine/DAE/Server/ServerProcess.cs`, in its remarks) names three places where "compiling writes into the statement it compiles" and judges each of them converging, "a class type's inherited conveyor" among them. That judgement held when it was written; it has since been tripped twice, by the duplicate representation above and by the `adorn` arm of `bug-altered-key-and-order-tags-rewrite-the-create-statement`. The note's own answer - "compile from a copy of the statement, which needs a deep clone of the D4 syntax tree, and there is none" - is a bigger change than this; this ticket takes the narrower one, and the note is to be corrected where it names the conveyor, since that site is fixed here.

## The fix

Stop writing into the statement. Compile from working collections that start as the statement's own and receive the generated definitions, and read those collections where the method reads the statement's today:

- `localStatement.Representations` - generated definitions are inserted into it at `:5937`-`:5975` (both the liked-representation loop and the `As<liked type>` fallback). It is read at the host-implemented-representations loop, at the D4-implemented-representations loop, and by the dead `USETYPEINHERITANCE` block.
- `localStatement.Default` - assigned at the `// Default` block; read where `node.ScalarType.Default` is built.
- `localStatement.Constraints` - added to at the `// Constraints` block; read at the constraint loop.
- `localStatement.Specials` - added to at the `// Specials` block; read at the special loop.
- `localStatement.ClassDefinition` - assigned from the parent conveyor in the `FromClassDefinition` branch at `:5897`; read three times in the `if (localStatement.ClassDefinition != null)` block and once at `node.ScalarType.ClassDefinition = ...`.

The order of the generated representations matters and the working copy must keep it: they are inserted ahead of the caller's, because the like representation has to be the type's default representation (`FindLikeRepresentation`, and `Schema.Representation.IsDefaultRepresentation`). A copy that preserves order and holds the same definition objects is enough - `RepresentationDefinitions` and its siblings derive from `Statements`, which is a plain list with no parent pointer, so a definition may sit in two collections without ill effect (`src/engine/DAE/Language/Language.cs:162`).

With the statement no longer written into, `Compiler.HasGeneratedRepresentation` can never answer true and should be **deleted**, along with its remarks; its reproduction in `HeldPlanStalenessTest` must stay green, and that test's own remarks, which cite the method by name, need rewording to say that nothing is written into the statement rather than that a flag recognises what was.

`CompileCreateScalarTypeStatement` is reached from one place, the statement dispatch in `Compiler.InternalCompileStatement` (`:964`; the registration at `:883` is inside the dead `USESTATEMENTENTRIES` block), so no other caller depends on the statement being filled in.

## What the test should read

A parent type with a constraint, a child created `like` it through a prepared plan, the parent's constraint rewritten between the two executions, and the child built the second time with the **new** expression:

```
create type LikeParent like String { constraint Len Length(value) <= 5 };
```

then, through `Process.PrepareStatement("create type LikeChild like LikeParent;", null)`: execute; `alter type LikeParent { drop constraint Len, create constraint Len Length(value) <= 3 }`; `drop type LikeChild;`; execute again. The create script the catalog emits for `LikeChild` must then carry the `<= 3` form. Before the fix it carries `<= 5`, because the first compilation's copy of the constraint is still sitting in the statement. Check the spelling of the `alter type` and the constraint against `tests/libraries/TestFramework/Documents/DataTypes.d4:18` and `tests/libraries/TestFramework.Coverage.Base/Documents/Types.d4:7`, which are the shapes the corpus uses.

That is one case and it is enough: every arm of this - representations, default, constraints, specials, conveyor - is the same change, and a constraint is the arm whose before and after are legible in one script. `HeldPlanStalenessTest` is the fixture, beside the case named above; it already has `Script` and a `Unique` name helper.

## Edge cases and interactions

- **A statement with no `like` clause.** Nothing is generated and the working collections are the statement's own contents unchanged; the whole generation block is already inside `if (localStatement.LikeScalarTypeName != String.Empty)`. By inspection, and every `create type` in the corpus exercises it.
- **A caller who writes a representation of the same name as one that would be generated.** The guard that reads "does this collection already contain this name" must read the **working** collection, so the caller's own definition still wins and the generated one is still skipped - and the `As<liked type>` fallback still fires when the caller has taken the natural name. This is the behaviour `HasGeneratedRepresentation` was wedged into; it has to come out reading the same as it did on a *first* compilation, which is the only compilation a statement as parsed ever had. Pin nothing new here: `HeldPlanStalenessTest`'s existing case fails loudly if a second system-provided representation appears again.
- **A loading context.** The whole generation block is skipped when `plan.InLoadingContext()` is true, because a type loaded from the catalog store already carries its definitions. The working collections must then be the statement's own, unchanged. By inspection; every server start loads types.
- **A class type whose conveyor comes from its parents.** The `FromClassDefinition` branch assigns the parent's cloned class definition into the statement today, and the three later reads and `node.ScalarType.ClassDefinition` must all see the local. Check that `node.ScalarType.IsDefaultConveyor` still decides the `HostImplementation` right check the same way - it reads the type, not the statement, so it should - and that the `ConveyorRequired` error still fires for a type with no conveyor at all. By inspection.
- **The generated flag on each definition.** `representationDefinition.IsGenerated = true`, and the same on the generated default, constraints and specials, is read by `CompileRepresentation` and friends and ends up on the schema object; the working-collection change must not drop it.
- **The implicit conversions.** The narrowing and widening conversions a `like` type gets are built from `FindLikeRepresentation(node.ScalarType)` - the schema object, not the statement - so they are unaffected, and the `finally` that unwinds them on failure stays as it is. By inspection.
- **What a second execution now produces.** It builds from the parent as it is now, which is the point, and that means a held plan can now produce a type the first execution did not - for instance one whose parent has since lost a constraint. That is the intended behaviour and belongs in the migration note.
- **Interaction with the guard.** `debt-compiling-a-statement-must-not-change-the-statement` waits on this ticket; until it lands, every `create type ... like` in the corpus trips the guard.

## Tasks

- [ ] Introduce the working collections and the class-definition local in `Compiler.CompileCreateScalarTypeStatement` and point every read at them, covering all five lists above.
- [ ] Delete `Compiler.HasGeneratedRepresentation` and its remarks, and reword the `HeldPlanStalenessTest` remarks that name it.
- [ ] Correct the `NOTE:` in `ServerProcess.RecompileStatementPlan`'s remarks where it names "a class type's inherited conveyor" as a site that writes into the statement; leave the rest of the note, including the deep-clone answer it proposes, and say in the handoff what you left standing.
- [ ] Add the case described above to `tests/DAE.Server.Tests/HeldPlanStalenessTest.cs`.
- [ ] Build (`dotnet build Dataphor.slnx`) and run the targeted tests only: `HeldPlanStalenessTest`, `PreparedPlanRecompileTest`, `SchemaCacheInvalidationTest`, `CreateStatementTagRerunTest`, and the coverage scripts that create scalar types (`Types`, `DML` and the others the manifest lists for types), with `--filter`. Name the filters in the handoff.
- [ ] Migration note in the same commit, on `docs/migration-notes/d4-language/prepared-plans-and-the-plan-cache.md`, where the two held-plan rows already live: a re-used `create type ... like` plan now builds from the liked type as it is at that moment. `Look for` should name `create type`, `like` and the error code 105236 that the earlier half of this produced. Run `python tools/docs-migration-notes/check_notes.py`.
- [ ] No known-defects row and no architecture text, for the reasons the sibling ticket `bug-the-compiler-writes-into-the-statement-at-two-more-sites` gives; repeat the measurement of the architecture page's word count only if you intend to add text there.
