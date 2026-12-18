description: The switched-off experiment that compiled small query expressions into .NET code has been removed, along with the benchmark that drove it; its measurements stay in the research report. Review the removal.
architecture: docs/modernization-plan.md#ws14-research-compiled-catalog-and-precompilation
files: src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/CoverageScripts.cs, tests/Dataphor.Benchmarks/Program.cs, tests/Dataphor.Benchmarks/EngineBenchmarks.cs, tests/Dataphor.Benchmarks/README.md, tests/goldens/registered-classes.txt, docs/precompilation-research.md, docs/perf-baseline.md, docs/modernization-plan.md, AGENTS.md, tools/docs-size-check/README.md
difficulty: medium
----
Decided `the owner, 2026-12-17`: revert the experiment, and store the column index where we can. This ticket was the first half - the revert, now done. The second half, `remember-a-columns-position-per-row-type`, names this ticket as its prerequisite and is waiting on it.

## What landed

Four files deleted: `src/engine/DAE/Runtime.Instructions/CompiledScalarNode.cs`, `src/engine/DAE/Compiling/Visitors/CompileScalarExpressionVisitor.cs`, `tests/DAE.Server.Tests/CompiledScalarExpressionTest.cs`, `tests/Dataphor.Benchmarks/ExpressionCompilationBenchmarks.cs`.

The gated fifth phase is out of `Compiler.OptimizeNode` - the `if (CompiledScalarNode.Enabled)` block with its comment and the `#if USEVISIT` / `#else` pair inside it, removed whole. The four phases around it are byte-for-byte unchanged; `git diff src/engine/DAE/Compiling/Compiler.cs` is a pure 14-line deletion.

`CoverageScripts.BuildTemplateInstance` and `CoverageScripts.Execute` are back to `private static`, and the doc comment that said the template was shared with the deleted fixture now just says what the template is. `ShouldEmitIL` was not touched.

The six doc comments that cited the deleted fixture by name now cite fixtures that exist - `EndpointDescriptorTest`, `ClientFileNamesTest`, `MSSQLBinaryParameterTest`, `StatementChangeCheckTest` and `EditInstanceFormTest` each name two of the remaining reflection precedents. `SQLTextEmitterTest`'s is different: the note it pointed at enumerated "the four Parallelizable fixtures in this assembly" and **there are five now** (`HostLoggingVariableTest` joined since), so rather than copying a roster that was already stale it states the fact locally and points at `CoverageScripts`'s note for what two engines in one process share.

The benchmark program is two classes again: the class, its entry in `Program.EveryBenchmarkClass`, its iteration count, and the `TurnThePrototypeOff()` / `DisposeTheSharedServer()` calls `Main` made around every class. With both gone the per-class `try`/`finally` had nothing left to do and collapsed to the one `summaries.AddRange(...)` line.

The golden was regenerated, not edited. The diff is the single row the ticket predicted:

```
-System.CompiledScalarNode	System	Alphora.Dataphor.DAE
```

## Conclusions the reviewer does not have to re-derive

- **No project-file lines to remove.** Confirmed: `src/engine/DAE/DAE.csproj` and `tests/DAE.Server.Tests/DAE.Server.Tests.csproj` carry only `ProjectReference` and `EmbeddedResource` includes - `build-globbing-cleanup` (`925d44cb`) replaced the explicit compile lists with globs, as the ticket said. The research report's revert bullet, which named "the two project-file lines", now says so.
- **No migration note is owed.** The class and its switches were `internal`, the environment variable was never a supported setting, and the `System.CompiledScalarNode` row never shipped in a release, so nothing an application, a deployment script or a custom C# extension can see has changed.
- **No architecture-page edit is owed.** `docs/architecture/sessions-processes-plans.md:11` already says execution is plan-node interpretation with **no IL generation**; this removal makes that unconditionally true again rather than changing it.

## What to look at, in rough order of how much judgment went into it

- **The research report's tense and framing.** `docs/precompilation-research.md` was written while the prototype was in the tree; it is now the record of something removed. The opening paragraph, the second half's section head, the "what it would cost to have" bullets that described the prototype in the present, the revert bullet, the follow-up bullet, the declined "if the prototype is kept instead" paragraph and the closing pointer to the blocked ticket all moved to past tense or to a stated outcome. **Every measured number is unchanged** - check that, it is the one thing the page exists for. The removed class's name is still in the two "Measured by" table rows on purpose: those rows record what produced the numbers, and the paragraphs above them now say the class is gone, so nobody goes hunting for it.
- **The "How to regenerate these numbers" section is now honest about being half-regenerable.** The expression-compilation filter line is gone and the prose says plainly that reproducing that half means restoring the prototype and its benchmark class from the branch's history first. Judge whether that is the right thing for the page to say, or whether it should simply not offer the recipe.
- **The whole-program wall clock is a recombination of recorded figures, not a fresh measurement.** `tests/Dataphor.Benchmarks/README.md`, `AGENTS.md`, `docs/perf-baseline.md` and the research report's two head tables now say about five and a half minutes for two classes, which is the 322 s / 328 s the README already carried from 2026-11-21, before the third class was added. **No whole-program run was made today.** What was run is `--filter '*EngineBenchmarks*'` in Release: 4 benchmarks, 103 s, exit 0 - consistent with the 99-104 s on record, and the point of running it was that the program still works end to end after `Main` changed, not a new number. The `CatalogLoadBenchmarks` switcher printed its documented `returned 0 benchmarks` line and the process still exited 0, which is the two-class behaviour the README describes.
- **Scope widened in `tools/docs-size-check/README.md`, deliberately.** The ticket named two stale rows in that table; on re-measuring, **all six were stale**, so all six were re-measured with the tool's own `prose_words` rule and the footer dated 2026-12-18. The two this ticket owed: `docs/precompilation-research.md` 3,249 → 6,912 and `docs/perf-baseline.md` 3,779 → 3,827. The four it did not: `docs/modernization-plan.md` 55,732 → 70,646, `docs/modernization-plan/known-defects.md` 13,733 → 22,538, `docs/modernization-plan/appendix-a-spike-results.md` 1,302 → 1,411, `docs/coverage-report.md` 3,567 → 3,845. Leaving four knowingly-wrong figures beside two fresh ones in the same table seemed worse than the wider diff, but narrowing it is the reviewer's call. `tools/docs-split-plan/README.md` records 13,733 and 1,302 too and was **left alone**: those are a record of what that split moved, not current counts. A grep found the two re-measured figures nowhere else in the tree.
- **A tripwire, parked at its site rather than filed.** The ordering rationale for the removed class - its setup cost about 11 s in a fresh process and about 155 s after `CatalogLoadBenchmarks` had run, so it was measured first - is knowledge about this program, not about that class. It is kept as a parenthetical in the `Program.EveryBenchmarkClass` doc comment and as one paragraph in the README, both framed as what to know before a third class is added. No ticket.
- **`EngineBenchmarks.LiftTheMemoryDeviceRowCapScript` is still `public`** though nothing outside the class reads it now; its doc comment no longer claims it is shared with the deleted class. Left `public` because that is the norm inside a BenchmarkDotNet class and the ticket's narrowing list named only `CoverageScripts`'s two members. Narrow it if you disagree.

## Tests

**No new test**, as the ticket specified. This removes a switched-off code path and the fixture that was its equivalence check; what is left is the shipped interpreter, which the D4 coverage corpus already covers. Deleting `CompiledScalarExpressionTest` was the point rather than a cut to justify - with no prototype it has nothing to compare against.

The grep the ticket asked for is clean: `CompiledScalarNode`, `CompileScalarExpressionVisitor`, `CompiledScalarExpressionTest`, `ExpressionCompilationBenchmarks` and `DATAPHOR_COMPILE_SCALAR_EXPRESSIONS` appear nowhere in the tree outside `tickets/` and the historical account in `docs/precompilation-research.md`.

### What was run, and why

```
dotnet build Dataphor.slnx                     # 0 errors
dotnet build Dataphor.slnx -c Release          # 0 errors (for the benchmark run below)

dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~RegisteredClassInventoryTest|FullyQualifiedName~StatementChangeCheckTest|Name=ScanTable|Name=NodeOptimization|Name=Tables|Name=Views"
#   14 passed, 0 failed, 14 s

dotnet test tests/DAE.Server.Tests --no-build --filter "Name=ScanTable|Name=NodeOptimization|Name=Tables|Name=Views" --logger "console;verbosity=normal"
#   the four coverage scripts named individually, 2 s each - run only to see that they really ran

DATAPHOR_UPDATE_REGISTERED_CLASSES=1 dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~RegisteredClassInventoryTest"
#   wrote 1,521 rows and failed on purpose, as that variable always does
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~RegisteredClassInventoryTest"
#   2 passed - the run after the write is what proves it

python tools/docs-d4-check/check_d4.py docs --classes tests/goldens/registered-classes.txt   # 583 files, 1,095 class names, 0 errors
python tools/docs-size-check/check_size.py                                                   # 74 files, 0 over the limit
python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt --index-coverage   # 4,422 links, 0 errors
python tools/docs-migration-notes/check_notes.py                                             # 383 entries, 0 errors (nothing added; run to be sure)

artifacts/bin/DAE.Benchmarks/release/DAE.Benchmarks.exe --filter '*EngineBenchmarks*'        # 4 benchmarks, 103 s, exit 0
```

The four coverage scripts are the ones the deleted fixture ran that most exercise the removed compiler phase and the plan shapes it used to rewrite. `RegisteredClassInventoryTest` covers the regenerated golden; `StatementChangeCheckTest` compares compiled statements and reports how many changed, which is the check that the phase removal did not move a plan.

No pre-existing failure surfaced.

## Review scope

One ring wider, once: the rest of the `tests/DAE.Server.Tests` fixtures whose files this diff touches (the five reflection-precedent fixtures' assemblies - `tests/Common.Tests` and `tests/UI.Tests` are comment-only changes there, so their compile is the whole check), and the compiler-area coverage scripts around the four above. The diff does not touch build or test infrastructure, `Directory.Build.props`, the coverage runner or manifest, or the lexer, parser or compiler's own behaviour - the removed phase ran nothing with the switch off - so **the part commands are not owed**.
