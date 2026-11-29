description: Copying a row to the clipboard and pasting it back no longer works, because the way the data was packed for the clipboard is a feature the current .NET runtime has switched off.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/ClipboardAction.cs, tests/UI.Tests/WindowsFormsSetUp.cs, tests/libraries/TestFramework.Controls/Documents/ProbeControls.dfd
repro: verified
----
# A form's copy and paste actions put an exception on the clipboard instead of a row

Seen on screen in `35.2-ui-windows-client-runs`, 2026-11-29, on the probe form `tests/libraries/TestFramework.Controls/Documents/ProbeControls.dfd` against a server reached over a network alias.

A form document can carry a `copyaction` and a `pasteaction`, each with `dataargument` children naming the columns to move. Pressing Copy appears to work: afterwards the clipboard really does report the action's format, `DataphorData` by default. Pressing Paste then fails with

```
System.InvalidCastException
Unable to cast object of type 'System.NotSupportedException' to type 'Alphora.Dataphor.Frontend.Client.Windows.SerializableParamData'.
   at Alphora.Dataphor.Frontend.Client.Windows.PasteAction.InternalExecute(...) in src\windows\Frontend.Client.Windows\ClipboardAction.cs
```

and the user gets the client's exception dialog.

## The one thing that must change

`CopyAction.InternalExecute` puts a `SerializableParamData` on the clipboard and `PasteAction.InternalExecute` takes one off it, both through `Clipboard.SetData` / `Clipboard.GetData` with a private format name. A custom clipboard format carrying a .NET object is serialized with BinaryFormatter, and .NET 9 and later refuse it. `Clipboard.GetData` does not throw: it catches the refusal and hands back the `NotSupportedException` object, which is why the copy looks successful and only the paste fails, and why nothing reported a problem until a form actually pasted.

So the payload has to become something the runtime will carry. `SerializableParamData` and the `DataParamSerializer` beside it already reduce a `DataParams` to names, type names and native values, which is most of the work; what is left is choosing a representation (a string the clipboard can hold without BinaryFormatter is the obvious family) and writing both ends against it.

## What the choice has to respect

- **It is an interchange format.** Two Dataphor clients copy and paste between each other, and a 3.1 client and a 4.0 client will not understand each other's payload whatever is chosen. That is acceptable - the plan already says a 3.1 client is not expected to talk to a 4.0 server - but it should be a decision rather than an accident, and it belongs in the migration notes.
- **`ClipboardFormatName` is a published property** of both nodes, defaulting to `DataphorData`. An application may have set it to something of its own. Whether a changed payload should also change the default name, so that a 3.1 payload is never mistaken for a 4.0 one, is part of the decision.
- **Values can be any scalar the engine has**, including ones whose native representation is a byte array. Whatever is chosen has to carry those.

## What is already in place

- The notifier defect that hid this one is fixed: `PasteAction.Activate` now gives its `ClipboardChangeNotifier` a window and joins the clipboard viewer chain, so the trigger becomes enabled when a copy happens. Before that fix the Paste trigger was permanently disabled and the failure here could not be reached at all.
- The probe form is the reproduction by hand: start the `ProbeControls` application, press **Copy Row**, then **Paste Row**.
- An automated reproduction is straightforward and should come with the fix, in `tests/UI.Tests` (which is already `[Apartment(ApartmentState.STA)]` where it needs to be): put a `SerializableParamData` on the clipboard under a test format name and read it back. That case fails today.

## Not in scope

The image element's own copy and paste (`ImageAspect.WMCopy` / `WMPaste` in `src/windows/DAE.Client.Controls/ImageAspect.cs`) are a different path with a different fault - they work in some states and silently do nothing in others, which the node type checklist records. Do not fold them in without measuring them first.

## Gardener note (2026-11-29)

The owner was using the desktop and the clipboard while `35.2` drove the client, and believes this result may be an artifact of that. The screenshot argues against it (an interfering copy leaves `GetData` returning null or another type, not a `NotSupportedException` object), but do not rely on the desktop observation. **Write the automated reproduction first** - put a `SerializableParamData` on the clipboard under a test format name in an STA test and read it back, with no window and no desktop interaction - and run it before changing any product code. If it passes, the defect is not real: say so in the ticket, record what the test showed, keep the test, and complete without changing `ClipboardAction.cs`. If it fails with the `NotSupportedException` result, proceed as written. Treat `35.2`'s notes on the `image` element's copy and paste as unreliable for the same reason; they are out of scope here.
