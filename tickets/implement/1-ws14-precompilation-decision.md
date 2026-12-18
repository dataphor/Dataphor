description: Remove the switched-off experiment that compiled small query expressions into .NET code, now that the research it was built for has finished and the owner has decided against keeping it. The measurements it produced stay in the report; only the code and the benchmark that drove it go.
architecture: docs/modernization-plan.md#ws14-research-compiled-catalog-and-precompilation
files: src/engine/DAE/Runtime.Instructions/CompiledScalarNode.cs, src/engine/DAE/Compiling/Visitors/CompileScalarExpressionVisitor.cs, src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/CompiledScalarExpressionTest.cs, tests/DAE.Server.Tests/CoverageScripts.cs, tests/Dataphor.Benchmarks/ExpressionCompilationBenchmarks.cs, tests/Dataphor.Benchmarks/Program.cs, tests/Dataphor.Benchmarks/README.md, tests/goldens/registered-classes.txt, docs/precompilation-research.md, docs/perf-baseline.md, docs/modernization-plan.md, AGENTS.md, tools/docs-size-check/README.md
difficulty: medium
----
Decided `the owner, 2026-12-17`: revert the experiment, and store the column index where we can. This ticket is the first half - the revert. The second half, remembering a column's position inside the engine's own column-reference node, is `remember-a-columns-position-per-row-type`, which names this ticket as its prerequisite. The decision is already recorded in [the plan's WS14 section](../../docs/modernization-plan.md#ws14-research-compiled-catalog-and-precompilation) and in decision D13; nothing further is owed there.

## What is being removed, and why it is safe to remove

Workstream 14 asked whether compiling parts of the engine into .NET code would make it meaningfully faster. To answer the expression half of that question, `research-scalar-expression-compiler` built a prototype: an extra compilation phase that replaces an eligible scalar expression subtree in a query plan with one plan node holding a delegate built by `System.Linq.Expressions`. It has always been off unless the `DATAPHOR_COMPILE_SCALAR_EXPRESSIONS` environment variable is set, nothing in the product sets it, and everything in it is `internal` to the engine assembly on purpose, so no application and no custom C# extension can have built against it. [docs/precompilation-research.md](../../docs/precompilation-research.md) holds everything it measured and that page is what the project keeps.

Two things about the prototype are worth knowing before touching it, because they decide what the diff may and may not do:

- **It is reachable from D4 by name.** `System.CompiledScalarNode` is a row of `tests/goldens/registered-classes.txt`, the inventory of every plug-in class name a D4 `class "..."` string can resolve. Removing the class removes that row, and the golden has to be regenerated rather than hand-edited. Because the class was added on this branch and never shipped in any release, no application can name it, so this is not a compatibility break and owes no migration note.
- **The revert list in the report is one item out of date.** It names "the two project-file lines" - the `<Compile Include>` entries the prototype added to `src/engine/DAE/DAE.csproj` and `tests/DAE.Server.Tests/DAE.Server.Tests.csproj`. `build-globbing-cleanup` (`925d44cb`) has since replaced those explicit lists with globs, so there are no project-file lines to remove. Verify that rather than hunting for them.

## What stays

- **Every number in the report.** The page is the record of the research and the decision was made against it. It is edited to say that the prototype has been removed and that its numbers are what remains, not to drop anything it measured.
- **`ShouldEmitIL`.** That `Sessions` column and the session-info member behind it predate the prototype by a decade and a half, are inert, and are a protocol and system-table surface. Do not touch them.
- **The template-instance extraction in `tests/DAE.Server.Tests/CoverageScripts.cs`.** The prototype's fixture made `BuildTemplateInstance` and `Execute` static and `internal` so that it could share them; reverting that shape would be churn. Narrow both back to `private static` once nothing outside the file calls them, and fix the doc comment that says what they are shared with.

## Edge cases & interactions

- **The compiler phase is the one engine-behaviour risk in the diff.** The gated call sits at the end of `Compiler.OptimizeNode`, after the device-support and access-path passes. With the switch off it walked nothing, so removing it cannot change a plan - but it is the last of five phases and the `#if USEVISIT` / `#else` pair around it has to come out whole, with the surrounding phases left exactly as they are. Verified by the coverage scripts named below and by `StatementChangeCheckTest`, which compares compiled statements and reports how many changed.
- **The registered-class golden is regenerated, never edited.** `RegisteredClassInventoryTest` reads the `DAERegisterAttribute` of every assembly in the runtime layout and compares it with the golden; `DATAPHOR_UPDATE_REGISTERED_CLASSES=1` makes it write the file and then **fail on purpose**, so the run after the write is what proves it. The golden feeds the documentation gate `tools/docs-d4-check/check_d4.py`, so run that afterwards too. Verified by running both.
- **Six doc comments in other fixtures cite the deleted fixture by name** as the precedent for reaching an internal type by reflection instead of adding `InternalsVisibleTo`: `tests/Common.Tests/EndpointDescriptorTest.cs`, `tests/DAE.Server.Tests/ClientFileNamesTest.cs`, `tests/DAE.Server.Tests/MSSQLBinaryParameterTest.cs`, `tests/DAE.Server.Tests/SQLTextEmitterTest.cs`, `tests/DAE.Server.Tests/StatementChangeCheckTest.cs` and `tests/UI.Tests/EditInstanceFormTest.cs`. Each has to cite the fixtures that remain instead; a dangling name in a comment is how the next reader loses an afternoon. Verified by grepping the tree for the deleted names when the diff is finished - no hit may remain outside `tickets/` and `docs/precompilation-research.md`'s historical account.
- **The benchmark program is a program, not a test project.** Removing a class from it means removing its entry in `Program.EveryBenchmarkClass`, the per-class job that states its iteration count, and the two calls `Program.Main` makes around every class to turn the prototype's process-wide switches off and to dispose the class's shared server. Nothing may be left referring to a type that is gone, and the program must still run end to end. Verified by building and by one `--filter '*EngineBenchmarks*'` run, which is about 100 seconds; the whole program is about six minutes today and is not owed here.
- **Four documents describe the program as having three classes** (`AGENTS.md`, `docs/perf-baseline.md`, `tests/Dataphor.Benchmarks/README.md` and the head table of `docs/precompilation-research.md`), with wall-clock figures that change back when the third goes. The last ticket in this area had to fix exactly this set in review because only one of the four had been brought forward; bring all four at once and keep the catalog half's recorded run cost as the record of the run it was measured in. Verified by reading each of the four against the tree.
- **`tools/docs-size-check/README.md` records a word count for each ungated page, and both of the pages this ticket edits are stale there already** - `docs/precompilation-research.md` is recorded at 3,249 words and measures 6,749, `docs/perf-baseline.md` at 3,779 and measures 3,824 (both by the tool's own rule, `prose_words`, on 2026-12-18). Re-measure both rows after editing, and grep for the old figures elsewhere before trusting that the table is the only copy. Verified by re-running `check_size.py` and by that grep.
- **No migration note, and no architecture-page edit.** Nothing an application, a deployment script or a custom extension can see changes: the class and its switches are internal, the environment variable was never a supported setting, and the registered-class row never shipped. `docs/architecture/sessions-processes-plans.md` already says execution is plan-node interpretation with no IL generation, which this makes unconditionally true again; it needs no edit. State both conclusions in the handoff so the reviewer does not have to re-derive them.

## Tests

No new test. This removes a switched-off code path and the fixture that was its equivalence check; what is left is the shipped interpreter, which the coverage corpus already covers, and the removal is exercised by running that corpus rather than by a test of its own. Deleting `CompiledScalarExpressionTest` is the point of the ticket, not a test cut to justify: it exists only to compare the prototype's answers with the interpreter's, and with the prototype gone it has nothing to compare.

Targeted run for the implement stage (name the filters used in the handoff):

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~RegisteredClassInventoryTest|FullyQualifiedName~StatementChangeCheckTest|Name=ScanTable|Name=NodeOptimization|Name=Tables|Name=Views"
python tools/docs-d4-check/check_d4.py docs --classes tests/goldens/registered-classes.txt
python tools/docs-size-check/check_size.py
python tools/docs-link-check/check_links.py docs
```

The four coverage scripts are the ones the deleted fixture ran that most exercise the compiler phase being removed and the plan shapes it used to rewrite; the two fixtures cover the regenerated golden and the compiled-statement comparison.

## TODO

### Phase 1 - the code

- Delete `src/engine/DAE/Runtime.Instructions/CompiledScalarNode.cs` and `src/engine/DAE/Compiling/Visitors/CompileScalarExpressionVisitor.cs`.
- Remove the gated fifth phase from `Compiler.OptimizeNode` (`src/engine/DAE/Compiling/Compiler.cs`, the `if (CompiledScalarNode.Enabled)` block and the comment above it), leaving the four phases around it untouched.
- Confirm there are no project-file lines to remove, and say so in the handoff.
- Delete `tests/DAE.Server.Tests/CompiledScalarExpressionTest.cs`.
- In `tests/DAE.Server.Tests/CoverageScripts.cs`, narrow `BuildTemplateInstance` and `Execute` back to `private static` and correct the doc comment that names the deleted fixture.
- Fix the six doc comments in other fixtures that cite the deleted fixture by name.
- Delete `tests/Dataphor.Benchmarks/ExpressionCompilationBenchmarks.cs` and remove every reference to it from `tests/Dataphor.Benchmarks/Program.cs` and the `EngineBenchmarks` doc comment that points at it.
- Build (`dotnet build Dataphor.slnx`) and grep the tree for the removed names.

### Phase 2 - the golden

- With the runtime layout built, regenerate `tests/goldens/registered-classes.txt` (`DATAPHOR_UPDATE_REGISTERED_CLASSES=1` with `RegisteredClassInventoryTest`), read the diff - it should be the single `System.CompiledScalarNode` row - then re-run the fixture without the variable so that a pass is a pass.
- Run `check_d4.py` against the regenerated golden.

### Phase 3 - the documents

- `docs/precompilation-research.md`: the opening paragraph that says the prototype exists in the tree becomes the record that it existed and was removed, with the decision and its date; the recommendation section says what was decided rather than proposing it, and drops the pointer to the blocked ticket; the "How to regenerate these numbers" section loses the second filter line and the class's export; the head tables' wall-clock lines come back to two classes. Keep every measured number.
- `docs/perf-baseline.md`, `AGENTS.md` and `tests/Dataphor.Benchmarks/README.md`: the program has two classes again, with the run costs that go with that.
- `docs/modernization-plan.md`: the `research-expression-compilation-spike` row says the benchmark class was removed with the prototype and the page is what records what it measured. (The decision itself is already in that section and in D13 - do not restate it a third time.)
- Re-measure the two rows in `tools/docs-size-check/README.md` and grep for the old figures.

### Phase 4 - validate and hand off

- Run the targeted set above; if a failure is plainly pre-existing, follow the pre-existing-failure protocol rather than chasing it here.
- Hand off to review with: the filters run, the golden's diff, the conclusion that no migration note and no architecture-page edit is owed, and the fact that `remember-a-columns-position-per-row-type` is the other half of the decision and is waiting on this.
