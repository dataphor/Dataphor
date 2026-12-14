description: The small snippets of C# that some product screens carry are now compiled by a test, so a rename in the client that breaks one is caught straight away instead of when a user presses the button. One snippet that had been broken for years is fixed.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/UI.Tests/FormDocumentScriptTest.cs, tests/UI.Tests/NodeTypes.cs, tests/UI.Tests/ScriptCompilerTest.cs, src/client/Frontend.Client/ScriptAction.cs, samples/Sample.Shipping/Documents/RunTest.dfd, docs/migration-notes/extensions-user-interface.md, tools/docs-migration-notes/pages.tsv, docs/modernization-plan.md, docs/contributing/node-type-checklist.md
----
# Compile every script a shipped form document carries

A form document can carry a `scriptaction` or a `conditionalaction`: a snippet of C# that the client compiles the first time the action fires. Before compiling one the client declares a field for every named element on the form, typed as the element's own class, so a snippet can reach a member that exists only on the concrete class — and breaks silently the moment such a member is renamed. Nothing in the repository compiled any of them.

Now `tests/UI.Tests/FormDocumentScriptTest.cs` does, by handing the client's own walk the node tree that `FormDocumentNodeTreeTest` already builds with no server, no session and no host. The whole pass is **16 cases in about 6 seconds**.

## What landed

**Two new public static members, both additive**, following the precedent `ScriptAction.ComposeSource` set — a step of the compile exposed so it can be exercised without a running form:

- `ScriptAction.ComposeNodeFieldDeclarations(ScriptLanguages, INode root, IList<Assembly> nodeAssemblies)` — the field declaration per named node under `root`, collecting each declared node's assembly into `nodeAssemblies` in walk order, repeats included. `BuildNodeReferences(List<string>)` is now a call to it followed by one `AddReferencedAssemblies` per collected assembly, which is what keeps the production reference list byte-for-byte what it was (that method appends to a list the compiler de-duplicates by simple assembly name, earlier entries winning, so the call *sequence* is the thing).
- `ConditionalAction.ComposeConditionScript(string name, string condition)` — the condition wrapped in one of the class's two templates. `EvaluateCondition` calls it instead of choosing the template inline, so the one branch (multi-statement when the condition contains `return `, single expression otherwise) has one home.

`ScriptAction.GetValidName` and `IsValidName` became `private static` so the walk can be; both were already stateless.

**One shipped snippet fixed.** `FindCustomerUITest` in `samples/Sample.Shipping/Documents/RunTest.dfd` did not compile, and had not since 3.0: it built a row with `new Row(DataView.Process, …)` where the constructor takes an `IValueManager`, and wrote through `LRow["Main.Name"].AsString` where the string indexer answers the native value as `object`. Both are now spelt the way the client's own `FindAction.InternalExecute` spells the same operation — `Process.ValueManager`, and `((DAE.Runtime.Data.Scalar)LRow.GetValue("Main.Name")).AsString`. The document keeps its CRLF endings and its lack of a byte-order mark; two fragments changed and nothing else, because `FormDocumentRoundTripTest` compares this document against its own saved form.

**The corpus predicate** (`FormDocumentCorpus.ScriptElements`, `CarriesScript`, `CountScripts`) is in `tests/UI.Tests/NodeTypes.cs` beside the walk it belongs to, matching element **local** names exactly against `{ scriptaction, conditionalaction }`.

## Corpus figures, re-measured this pass

| | documents | scripted documents | snippets |
|---|---|---|---|
| form documents (`.dfd`) | 52 | 14 | 25 (24 `scriptaction`, 1 `conditionalaction`) |
| customizations (`.dfdx`) | 24 | 11 | 14 (all `scriptaction`) |

All 25 are C#; three elements across both halves say `language="CSharp"` and the rest take the default. None sets `scriptdocument`, `references` or `compilewithdebug`. No form document names its root `<interface>` element, and none has two elements sharing a `bop:name`. `datascriptaction` and `dataconditionalaction` carry **D4** and are excluded — they are prepared through a server process, never through `ScriptCompiler`.

## Tests, and what each verifies

| Test | What it pins |
|---|---|
| `FormDocumentScriptTest.CompilesEveryScript`, 14 cases named by repository-relative path | Every snippet in every scripted form document composes and compiles through the client's own three steps. Failures are collected per document, so a document with four snippets reports all four |
| `FormDocumentScriptTest.TheScriptedCorpusIsTheSizeItWas` | The scripted corpus is 14 documents / 25 snippets in `.dfd` and 11 / 14 in `.dfdx`. The customization half is counted and not compiled, so a scripted customization arriving is a decision put in front of a person |
| `FormDocumentScriptTest.NoScriptLivesInADocument` | No snippet in either half sets `scriptdocument`, which would need `HostNode.Pipe` to fetch the script. Asserted rather than skipped silently |

No test was added for the two new members in themselves — they are exercised by the 14 cases above, and a test of a composition step with no document behind it is what `ScriptCompilerTest` already has.

## Verified that the fixture earns its keep

Both reverts the ticket asked for were run:

- **Reverting `ScriptAction.ScriptVisibleType`** to the node's own type fails `ProbeControls.dfd`'s case with `Error CS0122 … 'TextEditor' is inaccessible due to its protection level` on all four of its snippets (`AssignMenus`, `MarkCSharp`, `CSharpConditional`, `ShowLocalPage`), and `ScriptCompilerTest.AScriptCompilesOnAFormCarryingANodeWhoseClassIsNotPublic`. No other case fails. `CSharpConditional` being among them is also the proof that the `conditionalaction` path is really compiled.
- **Reverting the two `RunTest.dfd` fragments** fails that document's case and no other, with exactly the two errors the plan predicted: `CS1503` on the `Row` constructor and `CS1061` on `AsString`.

## What this pass does not prove — flagged honestly

- **The reference list in a test host is wider than the shipped client's.** `ScriptCompiler` adds every assembly the host process started with, so a snippet that compiles here could in principle fail in a client that had stopped adding some node's assembly. Narrow in practice (the client's own `bin\` carries every node assembly in the shipped table), and stated in the fixture's remarks.
- **The walk root is a form root, not a host node.** Identical fields for this corpus, because a host's only child is the form root and no shipped document names its root. A document that named its root would leave this pass one field short of the client — a false *failure*, not a false pass. Stated in the remarks and in `ComposeNodeFieldDeclarations`' own.
- **A compile is not a run.** Nothing here executes a snippet; that needs a server, a form and a message loop.
- **The 14 snippets in the 11 scripted customizations are unchecked** — recorded as a `NOTE:` tripwire at the fixture's count constants, not as a ticket. A `.dfdx` names elements of the *merged* form and the merge needs a server; 10 of the 11 belong to libraries `FormCustomizationTest.LibrariesNotCarried` records as unregisterable on a test server anyway, and the eleventh (`samples/Sample.DetailAdd/Documents/DetailBrowse.dfdx`) derives its ancestor rather than loading it from disk. The `.dfdx` half of the size case is what makes a new one visible.
- **`CompilesEveryScript` deliberately does not assert that the deserializer collected no errors.** `FormDocumentNodeTreeTest` owns that question for the whole corpus and carries the exclusion list for it; a dropped node here is a lost field, which is a compile failure rather than a lenient pass. A comment at the site says so — worth a reviewer's eye, as it is the one place two fixtures could have disagreed.

## Documentation

- `docs/migration-notes/extensions-user-interface.md` — one 72-word entry for the two new public members, modelled on the `ScriptCompiler`/`ComposeSource` entry above it, with its `pages.tsv` line (`e99b183fc90b`). The page measures 3,815 of its 4,000-word cap. `python tools/docs-migration-notes/check_notes.py` reports 352 entries, 0 errors; `python tools/docs-size-check/check_size.py` reports 0 over the limit. No entry for the `RunTest.dfd` change — a sample document is not an application surface, and the earlier fixes to this same file got none.
- `docs/modernization-plan.md` — the WS3 "**L5 covers the documents, not the forms**" bullet now names this fixture beside its two siblings.
- `docs/contributing/node-type-checklist.md` — the `Sample08` row's resolution cell records the fourth site of this file's stale-API staleness and that the snippets are now compiled rather than read.
- No architecture page changed: `docs/architecture/frontend.md` already states the field-per-named-node contract, and a test fixture is not architecture.

## Build and tests run

`dotnet build Dataphor.slnx` — 0 errors.

```
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormDocumentScriptTest|FullyQualifiedName~ScriptCompilerTest|FullyQualifiedName~FormDocumentNodeTreeTest|FullyQualifiedName~FormDocumentRoundTripTest"
```

134 passed, 0 failed, 9 seconds — the new fixture, the fixture whose boundary it moves, the node-tree walk it reuses, and the round trip that covers the edited document. Also run, because this pass edits a page the first of them reads: `--filter "FullyQualifiedName~NodeTypeChecklistTest|FullyQualifiedName~FormDocumentSettingsInventoryTest|FullyQualifiedName~FrontendClientSerializationTest"`, 3 passed. No pre-existing failures met.

`FormDocumentCorpusTest` in `tests/DAE.Server.Tests` was deliberately not run: it asks only whether a document parses as XML, which the round trip in the filter above subsumes.

## For the reviewer

Worth a ring wider: the other `tests/UI.Tests` fixtures that touch the form-document corpus or the Frontend client's serialization, and `tests/DAE.Server.Tests`' `FormCustomizationTest` and `FormDocumentCorpusTest`, since this pass changes a sample document and the shape of `ScriptAction`'s private walk. The production change is meant to be behaviour-preserving — the one thing to check by reading is that the reference list `BuildNodeReferences` builds is still the same list, which rests on the `AddReferencedAssemblies` call sequence being preserved.
