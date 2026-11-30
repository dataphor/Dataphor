description: When the visual form designer opens a screen whose data cannot be loaded, saving that screen writes the failure into the screen's own file — including a setting that switches the data off permanently. The next person to open the screen gets a blank one even after the original problem is fixed.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Dataphoria/FormDesigner/FormDesigner.cs, src/client/Frontend.Client/Data.cs, src/windows/Frontend.Client.Windows/Form.cs, src/engine/Base/BOP/Serializer.cs, tests/UI.Tests/FormDocumentRoundTripTest.cs
difficulty: medium
repro: verified
severity: corruption
likelihood: normal-use
tradeoffs: Both arms are states a form really is in, and a designer that writes what the tree says is the simplest rule there is; the fix has to decide, member by member, which of a node's settings are part of the document and which are only true while it is running, and getting that list wrong loses a setting someone relies on.
----
# A designer save writes run-time state into the form document

The form designer edits a **live** node tree: it builds the form, activates it, and shows the real controls in a pane. *Save* serializes that same activated tree back to the document. So anything the nodes picked up while running is written to the file as if the author had put it there.

Two such things were found by hand on 2026-11-30 (`ui-dataphoria-form-designer`), both with one gesture: open a form whose data source cannot open, press Save, make no edits at all.

## Arm one: a source that failed to open is written back switched off

`Source.InternalUpdateView` (`src/client/Frontend.Client/Data.cs`, the `catch` around `_dataView.Open`) sets `Enabled = false` when opening the data view throws. That is the right thing to do at run time — it stops the rest of the form asking a source that is not there. But `Enabled` is an ordinary published setting, so the save writes `enabled="False"` onto that element.

The saved form is then **permanently broken**: the source stays switched off on every later load, including after whatever made it fail has been fixed, and nothing in the document says why.

Measured on `samples/Sample.Components/Documents/Sample01.dfd`, opened in a session where its `beginscript` could not compile. The saved file gained `enabled="False"` on `Source1`, which the original does not have.

## Arm two: the form's error list is written as document content

`FormInterface.ErrorList` (`src/windows/Frontend.Client.Windows/Form.cs`) holds whatever errors the form collected while loading and activating. It is a public list property, so the serializer writes it out as child elements. The same save added this to the document:

```xml
<errorlist.compilerexception code="105210" details="" helplink="" hresult="-2146233088"
    line="3" linepos="22" locator="" servercontext="" severity="Application"
    source="Alphora.Dataphor.DAE" />
```

Reopening that document is worse than it sounds. The element names no node type, so the load drops it — and the only thing the user is told is a bare **"Object reference not set to an instance of an object."** in the Errors/Warnings pane, with no file, no element and no line. (The same pane reports a genuinely unknown element clearly — *"Class (notarealnode) not found."* — so this is a different path failing, not the normal one.)

**Reviewed 2026-11-30.** The review of `ui-dataphoria-form-designer` raised the likelihood from `unusual` to `normal-use`. Any failure to open the source reproduces arm one, and a source that does not open is an ordinary state for a form in a designer: the designer is the development tool, and a developer edits forms on machines where that application data is not set up, or before the data exists, or against a catalog that differs from production. Saving is then the whole point of having opened the designer. The severity is unchanged.

## What a fix has to decide

The two arms share one cause — the designer persists the activated tree — so the question is the same for both: which members of a node are part of the saved document, and which are only true while the form is running? The serializer's rule today is "every published read/write member, plus every public list". Candidates:

- mark the run-time-only members so the serializer skips them (the mechanism BOP already has for this is what the fix should use, rather than a new one);
- or have the designer serialize from a tree that was never activated.

Whichever is chosen, the list of run-time-only members is the risky part: call a real setting run-time-only and saving quietly stops writing it.

## How to know it is fixed

`FormDocumentRoundTripTest` in `tests/UI.Tests` cannot see either arm: it deserializes and reserializes without ever activating a form, which is exactly the step that introduces the state. The reproduction needs an activated tree — a form whose source cannot open — and then the assertion is that a save adds neither `enabled="False"` nor an `errorlist.*` element.

## How it was found

By hand, in the development environment, against a redirected copy of the runtime layout. The source failed to open because two sample libraries registered in the same instance each declare an operator of the same name, which made an unqualified call in the sample's own script ambiguous — an accident of the test set-up, not a product defect, but any failure to open the source reproduces this.
