description: The small snippets of C# that some product screens carry are now compiled by a test, so a rename in the client that breaks one is caught straight away instead of when a user presses the button. One snippet that had been broken for years is fixed.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/UI.Tests/FormDocumentScriptTest.cs, tests/UI.Tests/NodeTypes.cs, tests/UI.Tests/ScriptCompilerTest.cs, src/client/Frontend.Client/ScriptAction.cs, samples/Sample.Shipping/Documents/RunTest.dfd, docs/migration-notes/extensions-user-interface.md, tools/docs-migration-notes/pages.tsv, docs/modernization-plan.md, docs/contributing/node-type-checklist.md
----
# Compile every script a shipped form document carries

A form document can carry a `scriptaction` or a `conditionalaction`: a snippet of C# that the client compiles the first time the action fires. Before compiling one the client declares a field for every named element on the form, typed as the element's own class, so a snippet can reach a member that exists only on the concrete class - and breaks silently the moment such a member is renamed. Nothing in the repository compiled any of them.

Now `tests/UI.Tests/FormDocumentScriptTest.cs` does, by handing the client's own walk the node tree that `FormDocumentNodeTreeTest` already builds with no server, no session and no host. The whole pass is 16 cases in about 6 seconds.

## What landed

**Two new public static members in `Alphora.Dataphor.Frontend.Client`, both additive**, following the precedent `ScriptAction.ComposeSource` set - a step of the compile exposed so it can be exercised without a running form:

- `ScriptAction.ComposeNodeFieldDeclarations(ScriptLanguages, INode root, IList<Assembly> nodeAssemblies)` - the field declaration per named node under `root`, collecting each declared node's assembly into `nodeAssemblies` in walk order, repeats included. `BuildNodeReferences(List<string>)` is now a call to it followed by one `AddReferencedAssemblies` per collected assembly.
- `ConditionalAction.ComposeConditionScript(string name, string condition)` - the condition wrapped in one of the class's two templates. `EvaluateCondition` calls it instead of choosing the template inline.

`ScriptAction.GetValidName` and `IsValidName` became `private static` so the walk could be; both were already stateless.

**One shipped snippet fixed.** `FindCustomerUITest` in `samples/Sample.Shipping/Documents/RunTest.dfd` had not compiled since 3.0: it built a row with `new Row(DataView.Process, ...)` where the constructor takes an `IValueManager`, and wrote through `LRow["Main.Name"].AsString` where the string indexer answers the native value as `object`. Both are now spelt the way `FindAction.InternalExecute` spells the same operation - `Process.ValueManager`, and `((DAE.Runtime.Data.Scalar)LRow.GetValue("Main.Name")).AsString`.

**The corpus predicate** (`FormDocumentCorpus.ScriptElementNames`, `ScriptElements`, `CarriesScript`, `CountScripts`) is in `tests/UI.Tests/NodeTypes.cs` beside the walk it belongs to, matching element **local** names exactly against `{ scriptaction, conditionalaction }`.

## Corpus figures

| | documents | scripted documents | snippets |
|---|---|---|---|
| form documents (`.dfd`) | 52 | 14 | 25 (24 `scriptaction`, 1 `conditionalaction`) |
| customizations (`.dfdx`) | 24 | 11 | 14 (all `scriptaction`) |

All 25 are C#; three elements across both halves say `language="CSharp"` and the rest take the default. None sets `scriptdocument`, `references` or `compilewithdebug`. `datascriptaction` and `dataconditionalaction` carry **D4** and are excluded - they are prepared through a server process, never through `ScriptCompiler`.

## Tests

| Test | What it pins |
|---|---|
| `FormDocumentScriptTest.CompilesEveryScript`, 14 cases named by repository-relative path | Every snippet in every scripted form document composes and compiles through the client's own three steps, and the tree carries a snippet for every one the document's text does. Failures are collected per document, so a document with four snippets reports all four |
| `FormDocumentScriptTest.TheScriptedCorpusIsTheSizeItWas` | The scripted corpus is 14 documents / 25 snippets in `.dfd` and 11 / 14 in `.dfdx`. The customization half is counted and not compiled, so a scripted customization arriving is a decision put in front of a person |
| `FormDocumentScriptTest.NoScriptLivesInADocument` | No snippet in either half sets `scriptdocument`, which would need `HostNode.Pipe` to fetch the script |

## What this pass does not prove

- **The reference list in a test host is wider than the shipped client's.** `ScriptCompiler` adds every assembly the host process started with, so a snippet that compiles here could in principle fail in a client that had stopped adding some node's assembly. Narrow in practice, and stated in the fixture's remarks.
- **The walk root is a form root, not a host node.** Identical fields for this corpus, because a host's only child is the form root and no shipped document names its root. A document that named its root would leave this pass one field short of the client - a false *failure*, not a false pass.
- **A compile is not a run.** Nothing here executes a snippet; that needs a server, a form and a message loop.
- **The 14 snippets in the 11 scripted customizations are unchecked** - recorded as a `NOTE:` tripwire at the fixture's count constants, not as a ticket. A `.dfdx` names elements of the *merged* form and the merge needs a server.

## Documentation

- `docs/migration-notes/extensions-user-interface.md` - one 72-word entry for the two new public members, with its `pages.tsv` line (`e99b183fc90b`).
- `docs/modernization-plan.md` - the WS3 "L5 covers the documents, not the forms" bullet names this fixture beside its two siblings.
- `docs/contributing/node-type-checklist.md` - the `Sample08` row's resolution cell records the fourth site of this file's stale-API staleness.
- No architecture page changed: `docs/architecture/frontend.md` already states the field-per-named-node contract, and a test fixture is not architecture.

## Review findings

### Checked

The implement-stage diff (`ticket(implement): debt-no-check-that-a-shipped-forms-scripts-still-compile`) read before the handoff summary. Read in full: the `ScriptAction` refactor against `AddReferencedAssemblies`, `GetReferencedAssemblyNames` and `ScriptCompiler.BuildMetadataReferences`; the new fixture's three cases and every helper; the corpus predicate in `NodeTypes.cs`; the `RunTest.dfd` fragments against `FindAction.InternalExecute`; all four documentation edits against the files they describe. Re-measured independently rather than trusted: the corpus census, the per-element settings, the node-type table's registrations, and the tripwire's claims about `FormCustomizationTest.LibrariesNotCarried`.

### Found and fixed in this pass (one, minor)

**The one assertion the handoff asked a reviewer to look at was reasoned about wrongly, and it was the weakest one.** `CompilesEveryScript` asserted only `Assert.That(snippets, Is.Not.Empty)`, with a comment arguing that the deserializer collecting errors cannot make the pass lenient because "a node it dropped is a field the declarations lose, which is a compile failure here exactly as it is in the client". That holds for a node of any other class, but not for a dropped `scriptaction` or `conditionalaction` itself: its snippet is then simply never compiled, the document's other snippets still compile, and the case stays green. The pass was therefore leaning on `FormDocumentNodeTreeTest` asserting zero errors with a currently-empty exclusion list - a cross-fixture dependency the comment did not name.

Fixed by replacing that assertion with an exact count: `snippets.Count` must equal `CarriedScriptCount(relativePath)`, the number of script elements in the document's own text that carry a non-empty `script` or `condition`. The new helper sits beside `Setting`, the attribute reader it uses, rather than in `FormDocumentCorpus` - the corpus class owns "which documents carry scripts", the fixture owns "what this document's text says about one snippet". The comment now states the real reason instead of the wrong one. The assertion is strictly stronger than the one it replaces and passes on the corpus as it stands, which also proves it is not vacuous: both sides come out at the per-document census figures.

One half-sentence added to `FormDocumentCorpus.ScriptElements`' remarks for the same reason: the remark explained that a document `XDocument` cannot parse is reported as carrying none, and pointed at `FormDocumentCorpusTest` as the parsing guard - but that fixture uses the server-side reader, and what actually stops such a document leaving this pass silently is `TheScriptedCorpusIsTheSizeItWas` counting it. The remark now says so.

### Verified by reading, not changed

- **The reference list `BuildNodeReferences` builds is still the same list** - the one thing the handoff asked be checked by reading. The walk and the assembly collection write to two independent sinks (a `StringBuilder` and a `List<Assembly>`), so hoisting the `AddReferencedAssemblies` calls out of the walk and into a loop after it cannot reorder either sink; each sink's sequence is byte-for-byte what it was. The two layers of de-duplication below it are untouched and confirm the comment at the site: `AddReferencedAssemblies` skips a path already in the list (exact string), and `ScriptCompiler.BuildMetadataReferences` de-duplicates by simple assembly name with the caller's own paths winning. `_referencedAssemblies` is also still rebuilt from scratch on any failure, so a throw mid-walk leaves no half-built list behind.
- **`CollectSnippets`' type tests are the right ones.** Confirmed against the hierarchy: `DataScriptAction : Action, IDataScriptAction` where `IDataScriptAction : IAction`, so `child as IScriptAction` cannot catch it; and `DataConditionalAction : BaseConditionalAction`, not `ConditionalAction`, so `child as ConditionalAction` cannot catch it either. Both carry D4. The namespace a conditional action's snippet is composed with is `ScriptAction`'s, which is what the inner `ScriptAction` the client compiles it through would use.
- **The element-name census is complete.** `libraries/Frontend/Documents/Windows.NodeTypes.dnt` registers exactly four relevant entries - `scriptaction`, `conditionalaction`, `datascriptaction`, `dataconditionalaction` - so no other element name reaches a client-compiled script and the XML census cannot miss a document the tree walk would find.
- **Neither new public method guards its arguments** (`nodeAssemblies` null, `condition` null). Left alone: `ComposeSource`, the precedent both cite, guards nothing either, and adding guards to two of three would be the inconsistency.
- **The test's `AddReferencedAssemblies` duplicates production's algorithm** (referenced names, the assembly's own location, the node-type table's assemblies) because production's needs a session. Six lines, and the divergence it risks is about the reference list rather than about whether documents compile, which is what `ScriptCompilerTest` covers. Left as is; the comment at the site already names it as a deliberate copy "less the part that needs a session".

### Verified by measurement

Re-ran the census independently (an `ElementTree` walk of every `.dfd` and `.dfdx` outside `bin`/`obj`), which reproduces every figure in the handoff: 14 scripted form documents carrying 25 snippets, 11 scripted customizations carrying 14; no element with an empty `script` or `condition`; no `scriptdocument`, `references` or `compilewithdebug` anywhere; exactly three `language="CSharp"`. `tests/libraries/TestFramework.Controls/Documents/ProbeControls.dfd` does carry both a `texteditor` and four snippets, which is what makes the corpus exercise `ScriptAction.ScriptVisibleType`. `FormCustomizationTest.LibrariesNotCarried` does account for 10 of the 11 scripted customizations (`Sample.Rental` 2, `Sample.Shipping` 5, `TestFramework.Coverage` 3), leaving `samples/Sample.DetailAdd/Documents/DetailBrowse.dfdx` as the eleventh - so the tripwire's deferral argument is sound.

`python tools/docs-migration-notes/check_notes.py` - 352 entries on 35 pages, 0 errors. `python tools/docs-size-check/check_size.py` - 64 files, 0 over the limit. `docs/architecture/frontend.md` does already carry the field-per-named-node contract, so the ticket was right not to add one.

### Tests

No test was added or cut. The fixture's three cases each pin a distinct question and none restates the implementation or verifies a mock; the one change was to strengthen an existing assertion, which is where the defect was. No new test is owed for the two new public members - they are exercised by the 14 document cases, and a test of a composition step with no document behind it is what `ScriptCompilerTest` already has.

### Filed as tickets

None, and not for want of looking. The one defect found was a weak assertion in the fixture under review, fixable in three lines at its own site; nothing else surfaced that names a class-level invariant or serves a current-release anchor. The two things that are genuinely conditional - the 14 unchecked customization snippets, and the test host's wider reference list - were already parked by the implement stage as a `NOTE:` tripwire and fixture remarks respectively, which is where they belong.

### Build and tests run

`dotnet build Dataphor.slnx` - 0 errors, before and after the fix.

One ring wider than the implement stage's filter, run once after the fix: the form-document corpus and Frontend-client serialization neighbourhood in `tests/UI.Tests`, because the diff changes `ScriptAction`'s walk, a sample document the round trip compares, and the shared corpus helper -

```
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormDocumentScriptTest|FullyQualifiedName~ScriptCompilerTest|FullyQualifiedName~FormDocumentNodeTreeTest|FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FormDocumentSettingsInventoryTest|FullyQualifiedName~FormCustomizationSaveTest|FullyQualifiedName~FormActivationRoundTripTest|FullyQualifiedName~FormDesignerCopyNodeTest|FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~FrontendClientSerializationTest|FullyQualifiedName~NodeTypeChecklistTest|FullyQualifiedName~NodeTypeRegistrationTest|FullyQualifiedName~RunTimeClassAssemblyTest|FullyQualifiedName~FrontendClientEditorAttributeTest"
```

228 passed, 0 failed, 35 seconds. And the two server-side fixtures over the same corpus, since this pass edits a sample document and the shape of `ScriptAction`'s walk:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~FormCustomizationTest|FullyQualifiedName~FormDocumentCorpusTest"
```

103 passed, 0 failed, under a second. After the comment-only edit to `NodeTypes.cs` the four fixtures that read it were rerun - 125 passed, 0 failed, 6 seconds - rather than the whole set again. No part commands: the change touches neither the build nor the test infrastructure nor the lexer, parser or compiler. No pre-existing failures met.
