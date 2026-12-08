description: Saving a screen in the visual designer no longer writes out the errors from the last time it was opened or the values the running program handed it, and a screen that already contains one of those now says which element to delete instead of reporting an internal error with no detail.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/Form.cs, src/client/Frontend.Client/Data.cs, src/engine/Base/BOP/Deserializer.cs, src/engine/Base/BOP/BOPException.cs, src/engine/Base/BOP/BOPException.resx, tests/UI.Tests/FormSaveRuntimeStateTest.cs, docs/architecture/frontend.md, docs/migration-notes/forms-and-the-windows-client.md, docs/migration-notes/extensions-user-interface.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
# Review: a save no longer writes two members no document can hold, and an unreadable one says what it is

Three arms, all landed as the ticket specified. The change is 31 lines of product code across five files; the rest is one new test fixture and the documentation the project's rules require.

## What changed

| Site | Change |
|---|---|
| `FormInterface.ErrorList` (`src/windows/Frontend.Client.Windows/Form.cs:115`) | `[Publish(PublishMethod.None)]` added beside the `[Browsable(false)]` it had, with a comment saying why BOP published a read-only list in the first place |
| `Source.Params` (`src/client/Frontend.Client/Data.cs:1485`) | the same attribute, with a comment pointing at `Source.DataView` three hundred lines above as the precedent |
| `Deserializer.FindMemberInstance` (`src/engine/Base/BOP/Deserializer.cs:230`) | a qualifier whose member value is null now throws `BOPException` naming the qualifier, the instance's type and the whole qualified name, instead of returning null for both callers to dereference |
| `BOPException.Codes` / `.resx` | new code `101116`, `QualifierHasNoValue`, appended after `TypeNameMismatch = 101115`. The unused `101104` was left unused, as the ticket directed |

The serializer was left alone: `GetPublishMethod`'s `IList`-before-writability ordering is how a node's `Children` are published.

## What to test, and what it showed

`tests/UI.Tests/FormSaveRuntimeStateTest.cs` is new - the fixture the ticket that follows this one (`bug-form-designer-save-writes-the-forms-runtime-state`) will add to. No server, no session and no window; three cases, 160 ms together.

| Case | What it verifies | Measured before the fix |
|---|---|---|
| `ASaveDoesNotWriteTheFormsErrorList` | a form document deserialized into a `FormInterface`, `EmbedErrors` called with one exception (the gesture `Session.ReportErrors` performs), serialized through the designer's own serializer: no `errorlist` element in the result | failed, the save writing `<errorlist.exception helplink="" hresult="-2146233088" source="" />` |
| `ASaveDoesNotWriteASourcesRuntimeParameters` | a source in that document given one `DataParams` entry, serialized: no `params` element | failed, the save writing `<params.dataparam modifier="In" name="AID" />` inside `<source>` - the exact element the ticket measured |
| `ADocumentCarryingRuntimeStateReportsWhichElementAndMember` | a literal document that already carries `<errorlist.exception .../>`: exactly one recorded error, not a `NullReferenceException`, naming `errorlist`, `FormInterface` and `errorlist.exception` | failed with `NullReferenceException` at `Deserializer.cs:455`, which is the bare report an author saw |

Each case was run against the unfixed code and seen to fail for the right reason. The parameter arm needed a second pass to confirm: its first pre-fix run failed on a bug in the case itself (`Deserializer.InstancesByName` is discarded by `EndFixups` before `Deserialize` returns, so the case now walks `Children` for the source instead), so the attribute was removed from `Data.cs`, the project rebuilt, that one case run - it failed with the measured element - and the attribute put back. The restore is in the diff as a no-op; `git diff src/client/Frontend.Client/Data.cs` should show only the comment and the attribute.

**Targeted test runs, both green:**

```
dotnet build Dataphor.slnx                                                                          0 errors
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FormDocumentNodeTreeTest|FullyQualifiedName~FrontendClientSerializationTest|FullyQualifiedName~FormCustomizationSaveTest"
                                                                                                    117 passed, 2 s
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~FormDocumentCorpusTest|FullyQualifiedName~FormCustomizationTest|FullyQualifiedName~InstanceConfigurationTest|FullyQualifiedName~InstanceManagerTest|FullyQualifiedName~ConveyorTest|FullyQualifiedName~AliasManagerTest"
                                                                                                    144 passed, 25 s
```

The second filter is the one that matters for the deserializer change: `InstanceConfigurationTest` and `AliasManagerTest` are the other BOP readers and writers in the tree (`.d4l` descriptors, `ServerConfigurations.config`, `Aliases.config`), and the 54-document round trip plus `FormCustomizationTest`'s merges are the form-document side. No pre-existing failure surfaced; `tickets/.pre-existing-error.md` was not written.

`FormDocumentRoundTripTest` needed no change, as the ticket predicted: it never activates a form and no document in the repository carries either element.

## For the reviewer - where to look hardest

- **The deserializer arm is the one with reach.** It is on the path every BOP document in the product takes, not only form documents. Its control flow is unchanged - the old `NullReferenceException` and the new `BOPException` are both caught by the same `catch (Exception)` in each of the two callers and recorded in `Errors`, with the element or attribute kept as unread content - so nothing that loaded before loads differently. Worth confirming that reading rather than taking it from here.
- **A null qualifier was previously only ever an error.** The fix narrows nothing: a document whose qualifier resolved to a value walks exactly as before, and one whose qualifier was null got an NRE recorded and its content skipped. If there is a BOP caller that *depended* on `FindMemberInstance` returning null, I did not find it - there are two call sites and both dereference the result immediately.
- **The second loop iteration was also unguarded.** `LInstance.GetType()` on a null instance would have thrown from inside the loop for a two-deep qualified name; the new check runs before the next iteration, so that path is covered too. No document in the tree has a two-deep qualified name, so this is reasoning rather than measurement.
- **Error code `101116` is a compatibility surface addition.** Additive only; no existing code, message or signature changed. Both the `Codes` enum and `BOPException.resx` carry it, and the resx kept its no-trailing-newline, CRLF, no-byte-order-mark state.
- **Source hygiene.** Every file kept its tabs, CRLF endings and byte-order-mark state (`Deserializer.cs` has one, the other four do not; the new test file has one, as its siblings in `tests/UI.Tests` do).

## Documentation

- `docs/architecture/frontend.md` gained a paragraph beside the reader/writer one, stating the rule: a save writes what the document holds, BOP publishes a public list whether or not its property can be written, so a run-time-only member has to be marked. The page went 885 → 1,083 words of its 1,500 cap; `python tools/docs-size-check/check_size.py` reports 0 over.
- Two migration-notes entries, each with its `Look for` cell and its `pages.tsv` line: `forms-and-the-windows-client.md` (what a form document saw, terms `errorlist.`, `params.`, `101116`) and `extensions-user-interface.md` (the BOP surface, terms `BOPException`, `101116`, `QualifierHasNoValue`, `PublishMethod.None`, `Params`). `python tools/docs-migration-notes/check_notes.py` reports 273 entries on 21 pages, 0 errors, and the README's invented-symbol cross-check finds no term of either cell that the entry's own row does not contain.

## Review findings

- **Tripwire, parked as a `NOTE:` at the top of `FormSaveRuntimeStateTest`**: the fixture names its two members outright and nothing in the suite would find a third, the corpus walk never activating a form. The generalization - a walk over the node-type table asserting every published list is one a document can hold - needs a way to tell "authorable" from "only has a value while the form runs" that nothing in the code carries, so it is a conditional concern rather than work now. The architecture paragraph is the other half of that guard: it states the rule a reviewer of a new node member would read.
- The out-of-date entry count in `tools/docs-migration-notes/README.md` (it says 263 entries dated 2026-12-08; `check_notes.py` counted 271 before this ticket's two) was left alone - that line is a dated measurement and the file tells readers to re-measure rather than quote it.

## Known gaps

- **The parameter arm is still latent in the product.** It needs the live designer attached to a form the running client opened, which is also where `bug-live-form-designer-save-drops-what-it-could-not-load` lives. The fixture reproduces it at the serializer, which is the layer the behaviour is at, but nobody has driven the live designer by hand to see the element appear and then not appear.
- **Nothing was driven through the real user interface.** The reproduction the ticket records was measured with a hosted server and a real `host.Open()`; this ticket's fixture is the cut-down form of it, so the path from `Node.AfterActivate` through `Session.ReportErrors` to `EmbedErrors` is reasoned from the code rather than exercised. Exercising it means a `FormInterface` root, a `HostedInstance` and about five seconds - and the ticket's warning that a host without a `FormInterface` root opens a modal dialog nothing in a test run will close.
- **The author-facing half of the third arm is untested end to end.** The fixture asserts the recorded error's text; whether Dataphoria's Errors/Warnings pane shows that text legibly for a document carrying the element was not looked at.
