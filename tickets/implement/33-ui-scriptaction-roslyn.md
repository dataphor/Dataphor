description: Applications put small pieces of C# or Visual Basic directly into their forms and the product compiles them while the form runs; the compiler it uses was removed from modern .NET, so replace it with the current one, keeping the same script contract, the same error messages and the same caching.
prereq: ui-frontend-client-port
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/Frontend.Client/ScriptAction.cs, src/client/Frontend.Client/Frontend.Client.csproj, src/client/Frontend.Client/ClientException.cs, Directory.Packages.props, tests/UI.Tests/, samples/Sample.ScriptAction/Documents/BCLAccess.dfd, docs/migration-notes.md, docs/modernization-plan.md
difficulty: medium
----
# Compile script actions with the current compiler

Fourth work item of WS6, and not optional: the first application to move has script actions in roughly a hundred forms (plan, decision Q6), so a client that cannot compile them cannot run that application at all. This item is known defect **K8**.

A *script action* is a node in a form document carrying a fragment of C# or Visual Basic. At run time the product wraps that fragment in a class template, generates a public field for every named node in the form so the fragment can reach them, compiles the result into an assembly in memory, instantiates the generated class and calls its `Execute`. The compilation goes through `System.CodeDom` (`CSharpCodeProvider`, `VBCodeProvider`), which on .NET 10 compiles, warns about nothing, and then throws at run time — measured 2026-11-28 on a scratch `net10.0-windows` project: `CompileAssemblyFromSource` raises `System.PlatformNotSupportedException: Operation is not supported on this platform.` So K8 is **verified**, not inferred.

Everything above the compiler stays exactly as it is. The template text, the `#unit`/`#endunit` and `#class`/`#endclass` preprocessor tokens, the `ScriptBase` base class with its `Action`, `Host`, `Form` and `Interface` properties, the generated node fields, the `Language`, `Script`, `ScriptDocument`, `CompileWithDebug` and `References` properties, and the error-message shape are the contract applications are written against. The only thing that changes is which compiler turns the generated source into an assembly.

## The shape to build

Split the file at the natural seam. `ScriptAction` keeps everything that needs the form: reading the script (from the `Script` property or a document through the pipe), preprocessing, composing the template, walking the node tree for field declarations, and collecting reference paths. A new class takes the compile:

```csharp
/// <summary>Compiles a script action's generated source into an assembly, and caches the result.</summary>
public static class ScriptCompiler
{
    /// <summary>The assembly for this source, compiled or from the cache. Raises ClientException.Codes.ScriptCompilerError with the diagnostics on failure.</summary>
    public static Assembly Compile(ScriptLanguages language, string source, IList<string> referencePaths, bool withDebug);
}
```

The cache moves here with it. That matters, because the cache as it stands is wrong (below), and because a compiler that takes a source string and a list of paths is testable without a running form — which is the lowest layer that shows this behaviour, and so where the tests belong.

**The compiler.** `Microsoft.CodeAnalysis.CSharp` and `Microsoft.CodeAnalysis.VisualBasic`, versions declared in `Directory.Packages.props` (newest stable; record which, as the other package choices here do). Parse the generated source as one syntax tree, create a `DynamicallyLinkedLibrary` compilation with the reference set below, emit to a `MemoryStream`, and load with `Assembly.Load(bytes)` — the default load context, which is what an in-memory CodeDom compile also did, so the generated types keep identity with the loaded node assemblies and nothing becomes unloadable that was unloadable before. With `CompileWithDebug`, use `OptimizationLevel.Debug`, emit a portable program database and pass both byte arrays to `Assembly.Load(bytes, pdbBytes)` so a stack trace out of a script carries line numbers — which is what `IncludeDebugInformation` bought before.

**Visual Basic options are a compatibility surface.** `VBCodeProvider` compiled source text with the command-line compiler's defaults, and existing scripts may rely on them — late binding above all. Set `OptionStrict.Off`, `OptionExplicit` on, `OptionInfer` on, `OptionCompareText` off, and reference the Visual Basic runtime (`Microsoft.VisualBasic`, in the Windows Desktop framework), so that an existing script that assigns across types or calls a member on `Object` still compiles. Pin `OptionStrict.Off` with a test, because it is the one whose absence would break scripts that compile today and the one a future reader is most likely to tighten.

**The reference set is the part to get right.** CodeDom handed the compiler a command line and the framework came along for free; Roslyn is given nothing and must be told everything, including `System.Runtime` and `System.Private.CoreLib`. Build the list as the union of

1. what `ScriptAction` already computes — the assemblies `Alphora.Dataphor.Frontend.Client` references, the assemblies named one per line in the `References` property, every assembly in the host session's node-type table, and the assembly of every node type the field walk met; and
2. the platform assemblies, from `AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")` split on `Path.PathSeparator`,

de-duplicated by **simple assembly name**, with an entry from (1) winning over one from (2), so that a script compiles against the same assembly it will run against and cannot end up with two identities of one type. The sample at `samples/Sample.ScriptAction/Documents/BCLAccess.dfd` is the measure of whether this is right: its script uses `DataContractJsonSerializer` out of `System.Runtime.Serialization.Json`, which nothing in the client's own reference closure names, so it compiles only if the platform assemblies are in the set.

## The cache is wrong today, and this is the ticket that meets it

`_assemblyCache` is keyed on the generated source text alone (`ScriptAction.cs:176`), but the generated source does **not** contain the `References` property, the language or the debug flag, all three of which change what the compilation means. Two script actions with identical script text and different `References` therefore share one compiled assembly — and because a *failed* compile is cached and re-raised (and that re-raising is deliberate; keep it), the concrete failure is: a script action whose `References` list is missing an assembly fails to compile, and a second script action with the same script text and the correct `References` then gets the first one's cached failure and never compiles, with an error naming an assembly it does list. `repro: static`, with the reproduction written as part of this item.

The fix is one line in the new design: the key is (language, source, the ordered reference list, debug flag). It is a local, obvious fix at the site the item is rewriting, so it lands here with its reproduction rather than becoming a ticket of its own.

## Edge cases & interactions

- **A reference path that is not a file.** `GetReferencedAssemblyNames` turns assembly names into `Assembly.Load(name).Location`, and `Location` is the empty string for an assembly loaded from a byte array — which is exactly what a *previously compiled script assembly* is, and script assemblies can appear in the node-type table's closure. `MetadataReference.CreateFromFile("")` throws. Drop empty and non-existent paths from the set, and do not let one bad entry fail the compile with an exception that does not name it.
- **`Assembly.Load(name)` on an unresolvable name** in the `References` property raises before compilation, as it does today; keep the failure attributable to the named assembly rather than swallowing it.
- **The error text shape.** Today: one line per diagnostic, `"{Warning|Error} {number} at line ({line}) column ({column}): {text}"`, then the whole generated source with a caret and the error number under each reported position, inside `ClientException.Codes.ScriptCompilerError`. Roslyn's `Diagnostic.Id` ("CS0103") is the number, `Location.GetLineSpan().StartLinePosition` gives line and character **zero-based** — add one to each, or every reported position moves by one line and one column from what a developer saw before. Diagnostics are reported only when the compile failed, warnings included, as before. The annotated-source helper and its tab-preserving spacer stay as they are.
- **Both languages share the cache**, so the language must be in the key even though the templates differ: a C# and a Visual Basic action could compose the same text only by accident, but the key is also what `FindCompilerResults` compares, and a type-safe key is cheaper than an argument about it.
- **`ConditionalAction` drives `ScriptAction`** by setting `Script` from one of two expression templates and executing it with `Owner` temporarily set. Nothing changes for it; it must keep working, and its two templates are the reason `InvalidateResults` must still clear the per-action state when `Script` changes.
- **`ScriptDocument`** reads the script from a document through `HostNode.Pipe`, and its documented behaviour is that a change to the document is *not* noticed once compiled. Keep that — it is in the property's own description, and the cache change must not accidentally fix it, because an application may depend on the compile happening once.
- **Delete `AssemblyReferenceName`**: a private method nothing calls, carrying a stale `GAC` comment.
- **Concurrency.** The cache is guarded by one lock today, and the error enumeration is taken under the same lock with a comment saying why. With immutable Roslyn results that second reason is gone, but two forms can still execute script actions on two threads; keep the cache's own lock and say in the handoff what the new lock discipline is.
- **The payload grows.** Roslyn's assemblies ship with the client, which WS9 deploys by ClickOnce. Measure the size the layout's `bin/` gains and report the number; it is the figure `installer-clickonce-client` needs.
- **No obsolete API left behind**: after the change nothing in the project should reference `System.CodeDom`. A build with no `SYSLIB`, `CS0618` or `CA1416` warning new to this project is part of the verification.

## Tests

In the Windows user-interface test project, against `ScriptCompiler` and the composed source — the lowest layer that shows each behaviour:

- **A C# script with a compile unit and a class compiles and runs.** Use the `Sample.ScriptAction` `BCLAccess` script (it exercises `#unit`, `#class`, and a framework type outside the client's reference closure), compile it through the real template, instantiate and execute, and assert the value it computes. This one case covers the reference set, the preprocessor and the template.
- **A Visual Basic script compiles and runs, with `Option Strict` off.** One script that assigns between types and calls a member through `Object`; it fails to compile if the options are tightened.
- **A failed compile reports the old shape.** A script with one known error: assert the message contains `Error CS…`, the one-based line and column of the error in the generated source, and the annotated-source block.
- **The cache reproduction.** Compile a source with a reference list that cannot satisfy it, assert the failure, then compile the *same source* with a reference list that can, and assert it succeeds. This fails before the key change and passes after.
- Nothing for the node-field walk or the preprocessor beyond what the first case covers; a script action executing inside a running form is `ui-windows-client-runs`' pass over `Sample.ScriptAction`, and this item's handoff should name that sample as the end-to-end check it is leaving to that item.

## TODO

- Add `Microsoft.CodeAnalysis.CSharp` and `Microsoft.CodeAnalysis.VisualBasic` to `Directory.Packages.props` and to `Frontend.Client.csproj`, recording the versions.
- Add `ScriptCompiler` with the cache, the reference-set rule, the two language option sets, the emit-and-load step and the diagnostic formatting; point `ScriptAction` at it and delete the `System.CodeDom` code and `AssemblyReferenceName`.
- Key the cache on language, source, ordered reference list and debug flag.
- Write the five test cases; show the cache case failing before the key change.
- `dotnet build Dataphor.slnx` clean in Debug and Release with no new obsolete-API warning in this project; run the new fixture plus the node-type registration fixture and the control-construction fixture; name the filters.
- Measure and report the size the layout's `bin/` gains.
- `docs/migration-notes.md`: script actions are compiled by the current compiler; the Visual Basic option set as it is now fixed; the cache now distinguishes scripts by reference list, language and debug flag (a script action that silently reused another's assembly or failure no longer does); the new public `ScriptCompiler`.
- Mark `ui-scriptaction-roslyn` **Done** in the plan's WS6 table and set the K8 row to fixed, with the `PlatformNotSupportedException` text as the record of what it was.
