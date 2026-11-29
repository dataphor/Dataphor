description: Applications put small pieces of C# or Visual Basic directly into their forms and the product compiles them while the form runs; the compiler it used was removed from modern .NET, so it now uses the current one, keeping the same script contract, the same error messages and the same caching.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/Frontend.Client/ScriptCompiler.cs, src/client/Frontend.Client/ScriptAction.cs, src/client/Frontend.Client/Frontend.Client.csproj, Directory.Packages.props, tests/UI.Tests/ScriptCompilerTest.cs, tests/UI.Tests/UI.Tests.csproj, docs/migration-notes.md, docs/modernization-plan.md
difficulty: medium
----
# Review: script actions compiled with the current compiler

Known defect **K8** is fixed. A *script action* is a node in a form document carrying a fragment of C# or Visual Basic; at run time the product wraps the fragment in a class template, generates a public field for every named node in the form, compiles the result into an assembly in memory, instantiates the generated class and calls its `Execute`. That compile went through `System.CodeDom`, which on .NET 10 compiles, warns about nothing, and throws `System.PlatformNotSupportedException: Operation is not supported on this platform.` at run time. It is now Roslyn.

Nothing above the compiler changed: the two class templates, the `#unit`/`#endunit` and `#class`/`#endclass` tokens, the `ScriptBase` base class with its `Action`, `Host`, `Form` and `Interface` properties, the generated node fields, the `Language`, `Script`, `ScriptDocument`, `CompileWithDebug` and `References` properties, and the shape of the error text.

## What was built

**`ScriptCompiler`** (new, public, `src/client/Frontend.Client/ScriptCompiler.cs`, 432 lines) is the whole compile: `Compile(ScriptLanguages language, string source, IList<string> referencePaths, bool withDebug)` returns the assembly, raising `ClientException.Codes.ScriptCompilerError` with the diagnostics on failure. The cache lives here with it. Everything that needs a form stayed in `ScriptAction` — reading the script from the `Script` property or a document through the pipe, preprocessing, composing the template, the node-tree walk that emits the field declarations, and collecting reference paths.

`ScriptAction` lost `_assemblyCache`, `_assemblyCacheLock`, `FindCompilerResults`, `GetCompiledAssembly`'s CodeDom body, `EmbedErrorAnnotatedSourceScript`, `GenerateSpaces` (the last two moved to `ScriptCompiler` unchanged) and the dead private `AssemblyReferenceName`. It gained one public static method, **`ScriptAction.ComposeSource(language, nodeNamespace, script, nodeFieldDeclarations)`**: the preprocessor and the template fill, factored out of `BuildSourceCode` so that a compile can be exercised without a host. `_results` became `_assembly`.

**The compiler**: `Microsoft.CodeAnalysis.CSharp` and `Microsoft.CodeAnalysis.VisualBasic` 5.12.0, declared in `Directory.Packages.props` (newest stable of both on 2026-11-29; the only prerelease in the 5.x line is `5.3.0-2.final`). One syntax tree, a `DynamicallyLinkedLibrary` compilation, emit to a `MemoryStream`, `Assembly.Load(bytes)` into the default load context — which is where an in-memory CodeDom compile also put it, so the generated types keep identity with the loaded node assemblies. With `CompileWithDebug`: `OptimizationLevel.Debug`, a portable program database, and `Assembly.Load(bytes, pdbBytes)`.

**The reference set** is the union of what `ScriptAction` already computed and the host's `TRUSTED_PLATFORM_ASSEMBLIES`, de-duplicated by simple assembly name with the caller's entries winning, and entries that are empty or not files dropped (an assembly loaded from a byte array — which a previously compiled script assembly is — reports no `Location`, and `MetadataReference.CreateFromFile` throws on one).

**Visual Basic's options are written down** rather than inherited from a code provider: `OptionStrict.Off`, explicit on, infer on, compare-text off, empty root namespace. The Visual Basic runtime comes in with the platform assemblies (`Microsoft.VisualBasic` from the Windows Desktop framework and `Microsoft.VisualBasic.Core` from the .NET one, both on `TRUSTED_PLATFORM_ASSEMBLIES`).

**The cache key is now (language, source, the ordered reference list, debug flag)** — it was the generated source alone. That is the defect the item met, and its reproduction is a test (below).

## Use cases to check

- **A form with a C# script action runs it.** `samples/Sample.ScriptAction/Documents/BCLAccess.dfd` is the shipped sample: its script uses `#unit` for imports, `#class` for a type of its own, and `DataContractJsonSerializer`, whose assembly nothing in the client's reference closure names — so it compiles only if the platform assemblies are in the reference set. Its script is the first test case, with one line changed (see gaps).
- **A Visual Basic script action that relies on late binding runs.** `Option Strict Off` is what lets an existing script assign across types and call a member on an `Object`; tightening it would break scripts that compile today.
- **A script that will not compile reports the old error shape**: one line per diagnostic, `"{Warning|Error} {number} at line ({line}) column ({column}): {text}"`, then the whole generated source with a caret and the error number under each position, inside error 201124. Roslyn counts lines and characters from zero and CodeDom counted from one, so every position has one added; a diagnostic with no position in the script keeps CodeDom's line and column 0.
- **Two script actions with the same script text and different `References` each get their own assembly.** The failure before was concrete: a failed compile is cached and re-raised (deliberately — a script that cannot compile must not be recompiled on every execution), so the action whose `References` was missing an assembly handed its failure to the next action with the same text and the right references, which then never compiled and reported an error naming an assembly it did list.
- **`ConditionalAction` still works.** It drives a `ScriptAction` by setting `Script` from one of two expression templates with `Owner` set temporarily; nothing changed for it, and `InvalidateResults` still clears the per-action state when `Script` changes.
- **`ScriptDocument` still does not notice a changed document once compiled.** That is in the property's own description, so the cache change must not accidentally fix it. It does not: the document is re-read only when `InvalidateResults` has cleared the source.

## Tests added

All in `tests/UI.Tests/ScriptCompilerTest.cs`, against `ScriptCompiler` and `ScriptAction.ComposeSource` — the lowest layer each behaviour shows at.

- `CSharpScriptCompilesAndRuns(false)` and `(true)` — the `BCLAccess` script through the real template, instantiated and executed, asserting the text it computes. One case covers the reference set, the preprocessor and the template. The `true` case exists because `CompileWithDebug` takes a different path — its own optimization level, a portable program database, and `Assembly.Load(byte[], byte[])`, which nothing else here reaches, and on .NET 10 an API that compiles is not necessarily one that runs.
- `VisualBasicScriptCompilesWithOptionStrictOff` — a script that narrows from `Object` and calls a member through `Object`. It fails to compile if the option set is tightened.
- `FailedCompileReportsDiagnosticsAndAnnotatedSource` — one known error; asserts the error code, `Error CS0103 at line (L) column (C): ` with L and C **computed from the composed source** rather than written out, the `^CS0103` caret line, and the end-of-script marker.
- `CacheTellsScriptsApartByReferenceList` — the cache reproduction. One source compiled against a list that cannot satisfy it, asserted to fail, then the same source against the real list, asserted to succeed.

**The reproduction was shown failing before the fix**: with `CompilationKey` reverted to comparing and hashing the source alone, `CacheTellsScriptsApartByReferenceList` fails (the second compile re-raises the first's cached `CS0234`/`CS0246` diagnostics) and the other four pass. The key was then restored from a copy and everything passes again.

## Validation run

- `dotnet build Dataphor.slnx` and `dotnet build Dataphor.slnx -c Release`: 0 errors both, and **0 warnings attributable to `Frontend.Client.csproj` or `UI.Tests.csproj`** — no new `SYSLIB`, `CS0618` or `CA1416`. Nothing in the project names the CodeDom compiler any more; the one `System.CodeDom` left in it is `GeneratedCodeAttribute` on the generated resource class, which is an attribute in `System.Runtime`, not the compiler.
- `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~ScriptCompilerTest|FullyQualifiedName~NodeTypeRegistrationTest|FullyQualifiedName~ControlConstructionTest|FullyQualifiedName~FrontendClient"` — 13 passed, 0 failed, 3 s. That is the new fixture plus the node-type registration and control-construction fixtures the ticket named, plus the three other `Frontend.Client` fixtures (serialization, editor attributes, resources) because the diff is in that assembly.
- No pre-existing failure surfaced.

## Payload, for `installer-clickonce-client`

Roslyn costs the runtime layout's `bin\` **24.87 MiB** — measured 2026-11-29 in Debug: 42 files, 26,079,504 bytes, being three assemblies (`Microsoft.CodeAnalysis.CSharp.dll` 6.77 MiB, `Microsoft.CodeAnalysis.VisualBasic.dll` 4.64 MiB, `Microsoft.CodeAnalysis.dll` 2.97 MiB) and 39 localized resource assemblies in thirteen language folders. `bin\` went from 39.75 to 64.64 MiB, +63 %. The 10.5 MiB of resource assemblies are Roslyn's own diagnostic messages, which is what a script author reads in a compile error; a `NOTE` on the package reference in `Frontend.Client.csproj` records that `SatelliteResourceLanguages` would drop them for English-only diagnostics, **if** the ClickOnce payload needs it.

## Lock discipline

One static lock in `ScriptCompiler` guards two dictionaries: the compilation cache and a path-keyed `MetadataReference` cache. It is **never held across a compile** — only across a dictionary access and, the first time a reference path is seen, that file's metadata read. Consequences, both deliberate:

- Two threads can compile the same script at once, as they could before. The one that reaches the cache first wins and the other adopts its result rather than the assembly it just loaded, so the generated types have one identity however the race went. The loser's assembly stays loaded and unreferenced, as it did before.
- The old `lock` around the error enumeration (`// Error enumeration is not concurrent, must lock`) is gone: Roslyn's diagnostics are immutable and the formatting happens once, inside the compile, before the result is published.

## Gaps and judgement calls, for the reviewer

- **The first test case is the sample's script with one line changed.** The sample ends by assigning the computed text to the form's caption, which needs a form; the test assigns it to a static field of the generated class and reads it back. Everything above that line is the sample as checked in. **A script action executing inside a running form is not covered here** — that is `ui-windows-client-runs`' pass over `samples/Sample.ScriptAction`, and this item leaves it there deliberately.
- **The reference list a real form builds is not exercised.** The tests supply the client assembly and its direct references; a running form adds every assembly in the host session's node-type table and the assembly of every node type it declared a field for, both loaded by name from library folders. Reaching those needs a host.
- **`CacheTellsScriptsApartByReferenceList` manufactures its failing list** by shadowing the client assembly: a copy of the test assembly under the file name `Alphora.Dataphor.Frontend.Client.dll`, first in the list, which wins by simple assembly name and leaves `ScriptBase` unfindable. This is a real rule of the new code (the caller's entries beat the platform's) and it is stable by construction, but it is not how an application would meet the defect — an application meets it through a wrong `References` line. The copy is written to `%TEMP%\Dataphor.Tests\ScriptCompilerTest\` and **left behind**: metadata is read through a memory-mapped file that stays open for the life of the process, so it cannot be deleted once compiled against. The next run overwrites it.
- **The debug path proves it loads, not that a stack trace carries line numbers.** `Assembly.Load(byte[], byte[])` and the portable program database are exercised; whether a stack trace out of a failing script shows the script's line is not asserted — it would mean asserting on a stack trace's text.
- **The language version is the compiler's own default**, the newest it supports, rather than what the .NET Framework in-box compiler accepted. A newer version accepts strictly more, so every script that compiled before still compiles; the decision is a comment at the site and a sentence in the migration notes.
- **`MetadataReference` is cached per path for the life of the process.** The platform list alone is a couple of hundred files and every distinct script is compiled against all of them, so this is what keeps a form with many script actions from re-reading the framework. Measured: the first C# compile in a fresh process took 398 ms and the second (same reference paths, different compilation) 130 ms. The cost is a memory map held open per reference path.
- **Roslyn versions are pinned together** because both packages depend on `Microsoft.CodeAnalysis.Common` and a flat library folder cannot load two versions of one assembly. A future bump must move both.

## Documentation

- `docs/migration-notes.md`, *Forms and the Windows client*: the `planned` Roslyn row is replaced by three `done` rows — the compiler swap with the Visual Basic option set and the language version; the cache now telling scripts apart by reference list, language and debug flag, with the fixed defect spelled out; and the two new public members with the removed private one.
- `docs/modernization-plan.md`: `ui-scriptaction-roslyn` is **Done** in the WS6 table with the measurements, and K8 is `fixed` with the `PlatformNotSupportedException` text kept as the record of what it was.
