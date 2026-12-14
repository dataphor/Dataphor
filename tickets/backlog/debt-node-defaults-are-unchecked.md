description: A form element can claim a default value that is not the value it actually starts with, and nothing checks. Where the claim is wrong, saving a form in the visual designer silently throws a setting away — one shipped form loses the icon on its notification that way. Add the check, then decide one by one what to do about what it finds.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/NotifyAction.cs, src/windows/Frontend.Client.Windows/Grid.cs, src/windows/Frontend.Client.Windows/DataElement.cs, src/engine/Base/BOP/Serializer.cs, tests/UI.Tests/FormDocumentRoundTripTest.cs, tests/UI.Tests/NodeTypeRegistrationTest.cs
difficulty: medium
repro: verified
severity: wrong-result
likelihood: unusual
tradeoffs: Every way of resolving a disagreement changes something — correcting the claim changes what a save writes, correcting the element changes how a form that never mentioned the setting behaves — so a maintainer may well want only the check to land, with the instances it finds recorded and left alone.
----
## What is wrong

A form document is a list of elements and their settings: `<grid source="Main" />`, `<notifyaction tipicon="Info" />`. When the visual form designer saves a form, it writes out every setting whose value differs from the element's default, and leaves out the ones that are at their default — which is what keeps a saved form from growing a hundred redundant settings. An element declares its default twice, in two places that have to agree:

- the value the element really starts with, written in the C# field — `private NotifyIcon _tipIcon;`
- the value it *claims* as its default, written as an attribute the save mechanism reads — `[DefaultValue(NotifyIcon.Info)]`

Nothing checks that the two agree, and they do not always agree. When the claim is wrong in one direction, a save writes out a setting the document never had — harmless noise. When it is wrong in the other, **a save throws a setting away and the form comes back changed**: the save reads the value, compares it with the claimed default, believes it is redundant, and writes nothing; reloading then produces the element's real default, which is a different value.

Verified on 2026-11-30 by `FormDocumentRoundTripTest` (`tests/UI.Tests`), which puts all 54 form documents in the repository through the designer's save path and compares the result with the original. Three instances, in three different shapes:

| Element and setting | What is wrong | What a save does |
|---|---|---|
| `NotifyAction.TipIcon` (`NotifyAction.cs:34`) | claims `NotifyIcon.Info`, but the field has no initializer, so a fresh element is `NotifyIcon.None` | **drops** `tipicon="Info"`, and the notification reloads with no icon |
| `Grid.UseNaturalMaxWidth` (`Grid.cs:1008`) | the claim is attached to the private field, not to the public property the save mechanism reads, so it is never seen | **adds** `usenaturalmaxwidth="False"` to every grid in every form saved |
| `Image.StretchStyle` (`DataElement.cs:468`) | the claim names the `StretchRatio` of one `StretchStyles` enum while the property's type is a different enum of the same name, so the two values never compare equal | **adds** `stretchstyle="StretchRatio"` to every image in every form saved |

Only the first changes a form. The other two write the value the element already has, so the saved form behaves identically — but they are the same mistake with a luckier outcome, and they are why this is a class rather than a one-off.

## Why a check rather than three fixes

The three instances were found because something finally exercised the save path over the whole corpus. Nothing stops a fourth from being introduced tomorrow, and the harmful direction is invisible: the form opens, looks right, saves, and is quietly different. The check is cheap and total — for every element in the shipped node-type table, construct one and compare each published setting's claimed default with the value the fresh element reports. It catches both directions and both of the ways the claim can be unreadable (attached to the wrong member, naming the wrong type), now and after every future edit.

`tests/UI.Tests/NodeTypeRegistrationTest.cs` already constructs every element in the table with no server and no host, so the walk exists; this is a second question asked of each one.

## The decision each instance needs

A disagreement can be resolved in either direction and the two are not equivalent, which is why this ticket does not come with its instances already fixed:

- **Correct the claim** (say `[DefaultValue(NotifyIcon.None)]`): nothing about how any existing form behaves changes, and a save stops dropping `tipicon="Info"`. The declared default is then `None`, which is what a form with no `tipicon` has always shown.
- **Correct the element** (say `private NotifyIcon _tipIcon = NotifyIcon.Info;`): a form that never mentioned `tipicon` starts showing an Info icon where it showed none.

For `TipIcon` the first is the compatibility-preserving answer and the recommended one — existing forms keep behaving exactly as they do, and the save stops losing the setting. The other two instances have no behaviour riding on them at all; correcting their claims simply stops saves adding noise. Whoever takes this should expect the check to find more than three and to need the same judgement on each.

## What happens if we do nothing

Forms keep saving as they do today: three settings' worth of difference, one of which loses a notification's icon on the two documents that set it. No application breaks. The cost is that the next instance will also go unnoticed, and the one after that, and `FormDocumentRoundTripTest`'s difference table will carry each of them as a recorded difference rather than draining.

## Where this was found

`FormDocumentRoundTripTest` records all three in its difference table, with the verdict and the reason at each entry — `AddedUnmatchedDefaultVerdict` and `DroppedWrongDefaultVerdict` name this ticket. Those entries are asserted both ways, so correcting an instance fails its entry until the entry is removed, which is how the table drains.

## The walk this needs is already being built (added 2026-12-13)

`debt-the-settings-a-form-document-can-carry-are-unpinned` builds exactly the walk this ticket asks for: over every element in the shipped node-type table, every setting the save mechanism publishes, generated into a checked-in file (`tests/goldens/form-document-settings.txt`) that a case compares against. It asks the registration question — *which settings does this element accept?* — and leaves the row shape open at the end for the question this ticket asks: *does each setting's declared default agree with the value a fresh element really has?* That is a column in that file, not a second fixture, and whoever takes this ticket should add it there rather than writing a second walk.

That changes nothing about the decision this ticket still needs — each disagreement is resolved either by correcting the claim or by correcting the element, and the two are not equivalent. It only means the measuring is done and what is left is the judgement, one instance at a time, with the file's diff showing which.
