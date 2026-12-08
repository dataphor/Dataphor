description: Saving a screen in the visual designer writes out two things that are not part of the screen: the errors from the last time it was opened, and the values the running program handed it. Neither can be read back, so the next person to open that screen is told only "Object reference not set to an instance of an object", with no file, no element and no line.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/Form.cs, src/client/Frontend.Client/Data.cs, src/engine/Base/BOP/Deserializer.cs, src/engine/Base/BOP/BOPException.cs, src/engine/Base/BOP/BOPException.resx, tests/UI.Tests/FormSaveRuntimeStateTest.cs, tests/UI.Tests/FormDocumentRoundTripTest.cs, tests/UI.Tests/NodeTypes.cs, docs/architecture/frontend.md, docs/migration-notes/forms-and-the-windows-client.md, docs/migration-notes/extensions-user-interface.md
repro: verified
----
# A save writes two members no document can hold, and the document it writes cannot be read

The form designer edits a **live** node tree: it builds the form, activates it, and shows the real controls in a pane. *Save* serializes that same tree back to the document, and BOP's rule for what to write is "every published read/write member, plus every public list". Two public lists on the node types are not part of a form document at all - they are filled while the form runs - and because nothing can read either of them back, the document a save produces is one the next load stumbles over.

This is the half of `bug-form-designer-save-writes-the-forms-runtime-state` whose members can simply stop being written: neither has ever been authorable, no document in the repository contains either, and a document that cannot be read back is proof that no application depends on them. The other half - members that *are* real settings which the run time overwrites - stays with that ticket, which waits on this one.

## Arm one: the form's error list is written as document content

`FormInterface.ErrorList` (`src/windows/Frontend.Client.Windows/Form.cs:115`) is a read-only `ErrorList` property - an `ErrorList` is a `List<Exception>` - holding whatever went wrong while the form loaded and activated. BOP's `GetPublishMethod` checks `IList` **before** it checks whether a property can be written, so a read-only list is published like any other: one child element per exception, named for the exception's own class under the member's name.

How it gets filled is worth knowing, because it is not only a deserialization matter: `Node.AfterActivate` (`src/client/Frontend.Client/Node.cs:330`) activates children optimistically, collects each one's exception, and hands the list to `Session.ReportErrors`; the Windows session's override (`src/windows/Frontend.Client.Windows/Session.cs:695`) finds the form interface and calls `EmbedErrors` on it. So **any** node that throws while a form is activating lands in this list, and the form still opens - `Host.Open` returns normally. A form that looks fine therefore carries the list, and a save writes it.

Measured (see *How this was measured*): a form whose source cannot be compiled gains

```xml
<errorlist.compilerexception code="105167" details="" helplink="" hresult="-2146233088"
    line="1" linepos="1" locator="" servercontext="" severity="Application"
    source="Alphora.Dataphor.DAE.Client" />
```

## Arm two: a source's run-time parameters are written as document content

`Source.Params` (`src/client/Frontend.Client/Data.cs:1485`) is a read/write `DataParams` property, which is also an `IList`, so it is published the same way. Authors do not write it: parameters are authored as child `<dataargument>` and `<userargument>` nodes, which `BaseArgument.CollectDataSetParamGroup` collects. `Params` is the *programmatic* surface, and the running client sets it - `FormAction` hands a form's main source the parameters the calling form supplied (`src/client/Frontend.Client/FormAction.cs:715`).

Measured: a source given one parameter gains

```xml
<source expression="TableDee" bop:name="Source1">
  <params.dataparam modifier="In" name="AID" />
</source>
```

The ordinary designer never reaches this - it loads the document itself, and nothing sets `Params` - so this arm is **latent**: it needs the live designer, which is attached to a form the running client already opened. That path is also where `bug-live-form-designer-save-drops-what-it-could-not-load` lives. It is a latent defect rather than a tripwire because the moment that path runs the content is written, and written content is not readable.

## Arm three: the document that results reports a bare null reference

Both arms produce an element whose name is qualified - `errorlist.compilerexception`, `params.dataparam`. `Deserializer.ReadObject`'s child-element loop (`src/engine/Base/BOP/Deserializer.cs:446`) resolves a qualified name through `FindMemberInstance`, which walks the qualifiers by reading each one's member value. When a qualifier's value is **null** - and `_errorList` and `_params` are both null on a freshly constructed node - `FindMemberInstance` returns null, and the next line calls `GetDefaultListMemberName(memberInstance.GetType())` on it. The result is a `NullReferenceException`, which the loop records in `Errors` like any other failure, so the load does not fail: the Errors/Warnings pane simply says **"Object reference not set to an instance of an object."** - no file, no element, no line. The same pane names a genuinely unknown element clearly ("Class (notarealnode) not found."), which is why this reads as a different path failing rather than as the normal report.

This is general, not specific to these two members: **any** `<member.child>` element whose qualifier is null on the instance reports the same thing. It is reachable now, by every document a save has already written this way, and it stays reachable after the two arms above are fixed, because `BOP.UnreadContent` (which landed with `bug-form-designer-save-drops-what-it-could-not-load`) now keeps such an element and writes it back on every later save. An author's way out is to delete the element by hand in Dataphoria's text editor; the point of fixing this arm is that the pane should say which element and which member, so they know what to delete.

## What to do

| Site | Change |
|---|---|
| `FormInterface.ErrorList` (`Form.cs:115`) | `[Publish(PublishMethod.None)]`, beside the `[Browsable(false)]` it already has |
| `Source.Params` (`Data.cs:1485`) | `[Publish(PublishMethod.None)]`; `Source.DataView` three hundred lines above it is the precedent, and the same reason applies |
| `FindMemberInstance` (`Deserializer.cs:231`) | when a qualifier's member value is null, throw a `BOPException` naming the qualifier and the type instead of returning null for the caller to dereference |

The error needs a new code. `BOPException.Codes` runs to `TypeNameMismatch = 101115`; append `101116` rather than filling the unused `101104`, whose history is not known here. Error codes are a compatibility surface: adding one is additive, changing one is not. Suggested text, in the style of its neighbours: `A member named ({0}) of type ({1}) has no value, so the qualified name ({2}) cannot be resolved.`

Leave the serializer alone. `GetPublishMethod`'s ordering - `IList` before writability - is how a node's `Children` are published, so it is not the thing to change; marking the two members is.

## How to know it is fixed

A new fixture in `tests/UI.Tests` - call it `FormSaveRuntimeStateTest`, since the ticket that waits on this one adds to it - with no server, no session and no window, the way `FormDocumentRoundTripTest` needs none:

- a form document deserialized into a `FormInterface`, `EmbedErrors` called with one exception (the gesture `Session.ReportErrors` performs), serialized: no `errorlist` element in the result. Measured at 34 ms before the fix, and it reproduces the defect as it stands.
- a source given one `DataParams` entry, serialized: no `params` element in the result.
- a document that *already* carries `<errorlist.exception .../>` - an old document, which is what an author in the field has - deserialized: the recorded error names the element and the member, and is not a `NullReferenceException`. This is the only case of the three that needs to survive the other two being fixed, so write it against a literal document rather than against a document the save produced.

`FormDocumentRoundTripTest` cannot see any of this and needs no change: it never activates a form and never calls `EmbedErrors`, and no document in the repository carries either element (measured: no `.dfd` or `.dfdx` under `libraries`, `samples` or `tests/libraries` contains `params.` or `errorlist.`).

## How this was measured

By hand on 2026-12-08, with a throwaway fixture in `tests/UI.Tests` built on the pattern of `AttachedDataViewTest`: a `HostedInstance` server, a `DataSession`, a `Frontend.Client.Windows.Session`, `session.CreateHost()`, a form document deserialized through the shipped node-type table into a `FormInterface`, `host.Open()`, then the designer's own serializer over the result. One case, about 5 s. The error-list and parameter arms were then cut down to the no-server form described above, 34 and 37 ms. The fixture was deleted; the reproduction above is what to rebuild.

Two things that cost time and are worth knowing before rebuilding it. The host's root must be a `FormInterface`: the Windows session's `ReportErrors` falls through to `ErrorListForm.ShowErrorList` under `#if DEBUG` when it cannot find one, and that is a **modal dialog nothing in a test run will close** - a hung run rather than a failed case. And `host.Open()` does not throw when a source fails to open, so a case must not be written as if it does.

## TODO

- Mark `FormInterface.ErrorList` `[Publish(PublishMethod.None)]`.
- Mark `Source.Params` `[Publish(PublishMethod.None)]`.
- Make `FindMemberInstance` report a null qualifier as a `BOPException` naming the member, the type and the qualified name; add code `101116` to `BOPException.Codes` and its text to `BOPException.resx`.
- Add `tests/UI.Tests/FormSaveRuntimeStateTest.cs` with the three cases above.
- Add the rule to [the frontend architecture page](../../docs/architecture/frontend.md), beside the paragraph on what a reader and a writer of a form document owe each other: a save writes what the document holds, and a member that only exists while the form runs is marked so the serializer skips it. The page is at 885 of its 1,500 words.
- Add a migration-notes entry to [forms and the Windows client](../../docs/migration-notes/forms-and-the-windows-client.md) (a saved form no longer gains these elements; a document that already has one now reports which element and which member rather than a null reference) and one to [user-interface extensions](../../docs/migration-notes/extensions-user-interface.md) if the new BOP code is something an extension can meet. Each entry needs its `Look for` cell: the literal strings `errorlist.` and `params.` are what an affected document contains. Run `python tools/docs-migration-notes/check_notes.py`.
- Run `python tools/docs-size-check/check_size.py` after editing the architecture page.
- Targeted tests: `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FormDocumentNodeTreeTest|FullyQualifiedName~FrontendClientSerializationTest|FullyQualifiedName~FormCustomizationSaveTest"`, and in `DAE.Server.Tests` the other BOP readers and writers the deserializer change reaches: `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~FormDocumentCorpusTest|FullyQualifiedName~FormCustomizationTest|FullyQualifiedName~InstanceConfigurationTest|FullyQualifiedName~InstanceManagerTest|FullyQualifiedName~ConveyorTest|FullyQualifiedName~AliasManagerTest"`.
