description: Some screens in the product carry small snippets of C# that run when a button is pressed. Nothing checks that those snippets still compile, so a rename anywhere in the client can break one and nobody finds out until a user presses the button. Add the check, and fix the one snippet that is already broken.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/UI.Tests/FormDocumentScriptTest.cs, tests/UI.Tests/NodeTypes.cs, tests/UI.Tests/ScriptCompilerTest.cs, src/client/Frontend.Client/ScriptAction.cs, samples/Sample.Shipping/Documents/RunTest.dfd, docs/migration-notes/extensions-user-interface.md, docs/modernization-plan.md, docs/contributing/node-type-checklist.md
difficulty: medium
----
# Compile every script a shipped form document carries

A form document can carry a `scriptaction` or a `conditionalaction`: a snippet of C# or Visual Basic that the client compiles when the action first fires. Before compiling one, the client writes a field declaration for every named element on the form, so that the snippet can refer to those elements by name (`ScriptAction.BuildNodeReferences`), and the declared type is **the element's own class** rather than the interface the rest of the client talks to it through. So a snippet can reach a member that exists only on the concrete class - and breaks the moment such a member is renamed or removed.

Nothing in the repository compiles any of them. `ScriptCompilerTest` compiles one sample's script and several literals written for the fixture, which covers the compiler and the preprocessor but no shipped document. `FormDocumentNodeTreeTest` builds the node tree of every form document and asks whether each element has a class and each attribute a property, but never looks inside a script. `FormDocumentCorpusTest` asks only whether each document parses as XML.

Two tickets have already had to change a snippet by reasoning rather than by running it. `bug-form-designer-save-writes-the-forms-runtime-state` renamed what `Notebook.ActivePage` means and put the page-that-is-showing on a new member, `SelectedPage`; `libraries/Frontend/Documents/DocumentExpressionEditor.dfd` reads that value from a script and had to be changed in the same commit, and that document is the one behind the development environment's *document expression* dialog, so a wrong guess would have failed every use of that dialog with a compiler error. `bug-schedule-element-has-no-size` reworked the two snippets in `tests/libraries/TestFramework.Controls/Documents/ProbeSchedule.dfd` and its handoff could only say the two assignments were statically sound; its review compiled them by hand.

## What the corpus actually holds (measured 2026-12-13)

The plan ticket's figures were wrong and are corrected here. It counted `datascriptaction` and `dataconditionalaction` as well, and those two carry **D4**, which the server runs - `DataScriptAction.Script` and `DataConditionalAction.Condition` are prepared through a server process, never through `ScriptCompiler`. Only `scriptaction` and `conditionalaction` are compiled by the client.

Counting elements by local name across `libraries`, `samples` and `tests/libraries`:

| | documents | snippets |
|---|---|---|
| form documents (`.dfd`) | 14 | 25 (24 `scriptaction`, 1 `conditionalaction`) |
| customizations (`.dfdx`) | 11 | 14 (all `scriptaction`) |

The corpus itself is 52 form documents and 24 customizations today, not the 54 and 26 the plan ticket quoted; `FormDocumentNodeTreeTest.ExpectedFormCount` and `ExpectedCustomizationCount` are the live figures.

Every one of the 25 is C# - three say `language="CSharp"` and the rest take the default - and none of them sets `scriptdocument`, `references` or `compilewithdebug`. No form document gives its root `<interface>` element a `bop:name`. No form document has two elements sharing a `bop:name`.

## The obstacle is smaller than the plan ticket thought, and a host is not needed

`ScriptAction` walks `HostNode`'s children for the names to declare, and `Node.HostNode` finds the host by walking the owner chain, so the plan ticket read this as a choice between giving the fixture a server and composing the declarations from the document's XML. It is neither. The walk itself takes a node (`BuildNodeReferences(List<string>, StringBuilder, INode)` already does), and `FormDocumentNodeTreeTest` already builds the whole tree of every form document with no host, no session and no server. Handing that tree to the client's own walk gives the real declarations with none of the cost, and without a second copy of `IsValidName`, `GetValidName` and `ScriptVisibleType` living in a test - which is the thing a characterization test must not have, because it can drift from the client's.

**This was measured, not reasoned.** A scratch console program over `artifacts/layout/debug/bin` loaded the shipped node-type table, deserialized each of the 14 documents the way `FormDocumentNodeTreeTest` does, composed the declarations with a throwaway copy of the private walk, and put each snippet through `ScriptAction.ComposeSource` and `ScriptCompiler.Compile`. All 14 trees and all 25 compiles took 5.5 s of a 6 s process, in Debug on this machine. **24 of the 25 compile. One does not** - see below.

Starting the walk at the form's root rather than at a host declares exactly the same fields for this corpus, because `IHost.Children` holds the form root and no form document names its root element. A document that named its root would leave the fixture one field short of the client; that is a boundary for the fixture's remarks, not a case.

## The one snippet that does not compile

`FindCustomerUITest` in `samples/Sample.Shipping/Documents/RunTest.dfd` fails with two errors:

```
Error CS1503: Argument 1: cannot convert from 'Alphora.Dataphor.DAE.IServerProcess' to 'Alphora.Dataphor.DAE.Runtime.IValueManager'
Error CS1061: 'object' does not contain a definition for 'AsString'
```

The script builds a one-column row to hand to `FindNearest`, and it is written against an API that predates 3.0: `Row`'s constructor takes an `IValueManager`, not an `IServerProcess`, and `IRow`'s string indexer answers the native value as `object`, not a `DataValue`. The client's own `FindAction.InternalExecute` (`src/client/Frontend.Client/DataAction.cs`) does precisely this operation in the current spelling, and is the reference for the fix. This is not a port regression: the two API changes are from 3.0, so the script has not compiled for years. It is the same staleness `docs/contributing/node-type-checklist.md` already records in this file - three sites fixed by hand in a review pass, which "has not been seen running, because that sample needs a live SQL Server" - and this is the fourth.

The fix is two substitutions in the `script` attribute, each occurring exactly once in the file, and with them all 25 compile (verified by re-running the probe):

- `DataView.Process, LRowType` becomes `DataView.Process.ValueManager, LRowType`
- `LRow[&quot;Main.Name&quot;].AsString = Host.Session.EvaluateScalar(&quot;RandomProperName()&quot;).AsString;` becomes `((DAE.Runtime.Data.Scalar)LRow.GetValue(&quot;Main.Name&quot;)).AsString = Host.Session.EvaluateScalar(&quot;RandomProperName()&quot;).AsString;`

Assigning the native value through the indexer instead - `LRow[&quot;Main.Name&quot;] = …` - is equally idiomatic in this product (`LookupUtility.FindNearestRow` writes rows that way) and is an acceptable alternative; the `GetValue` spelling is recommended because it is what `FindAction` does for this same operation. The document is CRLF, has no byte-order mark, and declares `encoding="utf-16"` while holding single-byte text: change the two fragments and nothing else, as `FormDocumentRoundTripTest` compares this document against its own saved form.

## Scope: customizations are out, and not for want of effort

A `.dfdx` is a `<dilx>` wrapper over an ancestor expression and a difference document. Its snippets refer to elements of the **merged** form, so composing their declarations needs the merge, and the merge needs a server to resolve the ancestor expression. That is not the real obstacle. Of the 11 customizations that carry a script, 10 belong to `Sample.Rental`, `Sample.Shipping` and `TestFramework.Coverage` - every one of which `FormCustomizationTest.LibrariesNotCarried` records as a library no test server can register ("requires a SQL Server device", "cannot be registered into a usable state"), so even a server-backed fixture would not reach them. The eleventh, `samples/Sample.DetailAdd/Documents/DetailBrowse.dfdx`, is of a carried library, and its ancestor is a *derived* form (`Frontend.Derive('Sample.DetailAdd.Detail', 'Browse', …)`) rather than a document on disk - so reaching that one snippet means a server, a registered library and a derivation. One snippet out of 39 is not worth that.

Record it as a tripwire at the fixture, not as a ticket: a `NOTE:` saying that the customizations' 14 snippets are unchecked, why, and that a scripted customization appearing in a library `FormCustomizationTest` does carry is what would make a server-backed arm worth building. The size case below is what makes a new one visible.

## The seam

Two new public static members, both additive, both following the precedent `ScriptAction.ComposeSource` set - a step of the compile exposed so that it can be exercised without a running form, the repository having no `InternalsVisibleTo` convention to use instead.

```csharp
// src/client/Frontend.Client/ScriptAction.cs
/// <summary>
/// The field declaration per named node under <paramref name="root"/> - what lets a script name the form's elements -
/// with each declared node's assembly added to <paramref name="nodeAssemblies"/> as the walk reaches it.
/// </summary>
public static string ComposeNodeFieldDeclarations(ScriptLanguages language, INode root, IList<Assembly> nodeAssemblies)

// the ConditionalAction class in the same file
/// <summary> The script a condition is compiled as: the condition wrapped in one of this class's two templates. </summary>
public static string ComposeConditionScript(string name, string condition)
```

`BuildNodeReferences(List<string> assemblies)` becomes a call to the first, followed by `AddReferencedAssemblies` for each assembly the walk collected. **Keep duplicates and walk order** in `nodeAssemblies`: the production path calls `AddReferencedAssemblies` once per named node today, and that method appends to a list the compiler de-duplicates by simple assembly name with earlier entries winning, so preserving the call sequence is what keeps the reference list byte-for-byte what it was. `EvaluateCondition` calls the second instead of choosing the template inline, so the one branch - multi-statement when the condition contains `return `, single expression otherwise - has one home.

`ConditionalAction` is the type to look for, never `IConditionalAction`: `DataConditionalAction` implements that interface too and its condition is D4.

## What the fixture asserts

`tests/UI.Tests/FormDocumentScriptTest.cs`, beside its three siblings over the same corpus (`FormDocumentNodeTreeTest`, `FormDocumentRoundTripTest`, `FormDocumentSettingsInventoryTest`), `[Apartment(ApartmentState.STA)]` as they are, no server.

- **One case per form document that carries a script** - 14 cases, named by repository-relative path as the siblings name theirs. Each deserializes the document, composes the declarations once from the tree, then composes and compiles every snippet in it, collecting failures so that a document with four snippets reports all four rather than the first. A failure names the element's `bop:name`, the document, and the compiler's own diagnostics.
- **The scripted corpus is the size it was** - 14 documents and 25 snippets in `.dfd`, 11 and 14 in `.dfdx`. Both halves, so that a scripted customization arriving is noticed even though it is not compiled. A census over the document text, parsed with `XDocument`, matching element **local names** exactly: a substring search is a trap here, `dataconditionalaction` containing `conditionalaction`.
- **Nothing in the corpus needs what this fixture cannot do** - no snippet sets `scriptdocument` (which would need `HostNode.Pipe` to fetch the script). Assert it rather than skipping silently, so that the first one fails the run and someone decides.

The language comes off the node (`IScriptAction` has no `Language`; `ScriptAction` and `ConditionalAction` both do), never hard-coded, so a Visual Basic snippet would be compiled as Visual Basic. The reference list is what `ScriptAction` computes less the part that needs a session, the way `ScriptCompilerTest.ClientReferencePaths` already does it, plus the assemblies the walk collected and the node-type table's own.

`FormDocumentCorpus` in `tests/UI.Tests/NodeTypes.cs` owns the corpus walk and is where the "does this document carry a client-compiled script" predicate goes; the expected counts stay in the fixture, as that file's remarks already ask.

Leave `ScriptCompilerTest` alone except for its `<remarks>`: the paragraph saying "Nothing here covers the node-field walk … those need a node tree, which needs a host" stops being true and should point at the new fixture instead. `AScriptCompilesOnAFormCarryingANodeWhoseClassIsNotPublic` stays - it asserts that `texteditor`'s class really is non-public, which is the point of the reproduction - and it is worth recording in the new fixture's remarks that `tests/libraries/TestFramework.Controls/Documents/ProbeControls.dfd` carries a `texteditor` *and* four snippets, so the real corpus now exercises `ScriptVisibleType` too.

## Edge cases & interactions

| Case | How it is handled | How that is verified |
|---|---|---|
| A `scriptaction` with no script at all (`Script` and `ScriptDocument` both empty) compiles nothing at run time (`HasScript()`) | Skipped, not failed | By inspection: all 38 `scriptaction` elements in the corpus carry a `script` attribute. The size case notices a new one |
| A snippet whose script lives in a document (`scriptdocument`) | Asserted absent, with a message saying what to do | A case of its own (above) |
| A `conditionalaction` with an empty condition never compiles at run time | Skipped | By inspection: the one in the corpus has `condition="true"` |
| `dataconditionalaction` and `datascriptaction`, whose scripts are D4 | Excluded by looking for the concrete `ConditionalAction` and for `IScriptAction`, neither of which the D4 pair satisfies | By the interface hierarchy: `IDataScriptAction` and `IScriptAction` both derive from `IAction` and from each other not at all; `DataConditionalAction` derives from `BaseConditionalAction`, not from `ConditionalAction` |
| An element whose class is not visible outside its assembly (`texteditor`) would fail the whole form's compile with CS0122 | `ScriptAction.ScriptVisibleType`, which the walk already applies | `ProbeControls.dfd`, a real document with both a `texteditor` and four snippets, is one of the 14 cases |
| A `bop:name` containing a dot, which `GetValidName` turns into an underscore | Handled by the walk, which the fixture does not reimplement | By inspection: no scripted document has one, so the corpus does not exercise it. No test |
| Two elements sharing a `bop:name` would declare one field twice (CS0102) | Reported as a compile failure, which is what the client does too | By inspection: no form document in the corpus has a duplicate |
| The form root carrying a `bop:name`, which a host-rooted walk would declare and this one would not | Stated as the fixture's boundary in its remarks | By inspection: no form document names its root |
| `ScriptCompiler` caches a failure as well as a success, keyed on source, references, language and debug flag | Nothing to do: each document's declarations differ, so no two snippets share a key | By inspection of `CompilationKey` |
| 25 compiled assemblies are loaded into the default context for the life of the test host, and a `MetadataReference` is kept per distinct reference path | Accepted; `ScriptCompilerTest` already pays this in the same process, and the measured cost of the whole pass is 5.5 s | Measured |
| The 14 snippets in the 11 customizations stay unchecked | A `NOTE:` tripwire at the fixture and the `.dfdx` half of the size case | See *Scope* above |
| The reference list in a test host is wider than the shipped client's, `ScriptCompiler` adding every assembly the host process was started with | Noted in the fixture's remarks as what this pass does not prove: a snippet that compiles here could still fail in a client that had stopped adding some node's assembly. Narrow in practice - the shipped client's own `bin\` carries every node assembly in the shipped table, so its platform list covers them too; the walk's additions matter only for a node class from an application's own library, which no shipped document uses | By reading `ScriptCompiler.BuildMetadataReferences` and the runtime layout |

## Documentation

- `docs/migration-notes/extensions-user-interface.md` gets one entry for the two new public members, in the shape of the existing `ScriptCompiler`/`ComposeSource` entry a few rows above it ("Two new public members in assembly …", `Look for` naming the member names, `What to do`: nothing). **Keep it to about 70 words**: that page measured 3,743 of its 4,000-word cap on 2026-12-13, and the existing entry it is modelled on is about 70. Run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py` afterwards. The change to `RunTest.dfd` gets no entry - a sample document is not an application surface, and the earlier fixes to this same file got none.
- `docs/modernization-plan.md`: one sentence on the "**L5 covers the documents, not the forms**" cross-cutting bullet of WS3, which already names `FormDocumentNodeTreeTest` and `FormDocumentRoundTripTest`; name the new fixture and what it covers beside them.
- `docs/contributing/node-type-checklist.md`: extend the resolution cell of the `Sample08` row, which already tracks this file's stale-API scripts and says the Shipping fix "has not been seen running" - the fourth site, and that the snippets are now compiled by a fixture rather than read.
- **No architecture page changes.** `docs/architecture/frontend.md` already states the field-per-named-node contract this pass is about, and is at 1,415 of its 1,500-word cap; a new test fixture is not architecture.

## TODO

- Add `ScriptAction.ComposeNodeFieldDeclarations` and route `BuildNodeReferences` through it, preserving the order and the duplicates of the `AddReferencedAssemblies` calls.
- Add `ConditionalAction.ComposeConditionScript` and route `EvaluateCondition` through it.
- Add the scripted-document predicate to `FormDocumentCorpus` in `tests/UI.Tests/NodeTypes.cs`.
- Write `tests/UI.Tests/FormDocumentScriptTest.cs` with the three kinds of case above, the tripwire `NOTE:` for the customizations, and remarks covering the walk-root boundary and the reference-list boundary.
- Fix the two stale fragments in `samples/Sample.Shipping/Documents/RunTest.dfd`, preserving its line endings and its lack of a byte-order mark.
- Update the `<remarks>` of `ScriptCompilerTest` that claim the node-field walk is uncovered.
- Add the migration-note entry, the plan sentence and the checklist sentence; run the docs checkers.
- `dotnet build Dataphor.slnx`, then `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormDocumentScriptTest|FullyQualifiedName~ScriptCompilerTest|FullyQualifiedName~FormDocumentNodeTreeTest|FullyQualifiedName~FormDocumentRoundTripTest"` - the new fixture, the fixture whose boundary it moves, the node-tree walk it reuses, and the round trip that covers the edited document. `FormDocumentCorpusTest` in `tests/DAE.Server.Tests` is deliberately not run: it asks only whether the document parses as XML, which the round trip in the filter above subsumes. Name the filter in the handoff.
- Verify the new fixture earns its keep: reverting `ScriptAction.ScriptVisibleType` to the node's own type should fail `ProbeControls.dfd`'s case, and reverting the `RunTest.dfd` fix should fail that document's case and no other. Say in the handoff whether both were checked.
