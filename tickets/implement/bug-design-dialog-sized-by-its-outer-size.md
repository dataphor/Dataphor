description: Two small dialogs the form designer opens come out too small on a screen set above 100 %: one has the edge of its OK and Cancel buttons shaved off, and the other puts both buttons below the bottom of the dialog, where a user cannot click them without dragging it bigger. Fix both, and the two cut-off captions in the second one.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/DAE.Client.Controls/Design/AdornExpressionDesigner.cs, src/windows/DAE.Client.Controls/DisplayScale.cs, src/windows/DAE.Client.Controls/UnsafeNativeMethods.cs, tests/UI.Tests/ScalingBaselineTest.cs, tests/UI.Tests/DisplayScaleTest.cs, docs/architecture/high-resolution.md, docs/architecture/high-resolution-dataphoria.md, docs/migration-notes/extensions-user-interface/resolution-and-dots.md
repro: verified
difficulty: medium
----
# Two design-time dialogs state their size as a window instead of as the area inside it

## What a user sees

The development environment's property grid opens a **Tag Editor** dialog (`NameValueEdit`) and a **Metadata Edit** dialog (`MetaDataEditForm`), both in `src/windows/DAE.Client.Controls/Design/AdornExpressionDesigner.cs`. On a display scaled above 100 % both come out smaller than their own contents were scaled for. On a 200 % display the tag editor's OK and Cancel buttons end two dots past the right edge of the area the dialog can draw in, so the right-hand border line of each is shaved off. The metadata dialog is worse: its group box runs 20 dots past the right edge and its OK and Cancel buttons sit entirely below the bottom edge, so a user has to drag the dialog bigger before either can be clicked - and the dialog sets no `AcceptButton` or `CancelButton`, so Enter and Escape are not a way round it. Two of its captions are cut off as well, for the separate reason in the second arm below.

## The one thing that is wrong

Both dialogs are hand-written constructors that place every child at an absolute `Left` and `Top` and then say how big the dialog is with

```csharp
Size = new System.Drawing.Size(TagFormWidth, TagFormHeight);
```

`Size` is the **outer** size: it includes the non-client chrome - the window border and the caption bar - which Windows has already sized for the display by the time the constructor runs. So the same number leaves a smaller drawable area at a higher resolution, and that smaller area is what the one `AutoScaleMode.Dpi` pass then doubles. Measured 2026-12-08 on a 192-dot-per-inch display, the chrome of these windows is **16 by 39 at 96 dots per inch and 26 by 71 at 192** - the caption bar going 31 to 58 and each border 8 to 13 - so the chrome is *not* linear in the resolution, which is why converting the 300 by 200 through `DisplayScale` is not an option either. The fix is to say what the dialog's drawable area should be rather than what its window should be.

Every other form in the repository that carries the 96-by-96 `AutoScaleMode.Dpi` baseline already does exactly that: of the sixteen sources `ScalingBaselineTest` lists, fourteen assign `ClientSize` (the Windows Forms designer writes `this.ClientSize = …` on its own), these two assign `Size`, and the sixteenth - `ErrorListView` - is a `UserControl`, which has no chrome, so `Size` there means the same thing as `ClientSize`. These two statements are the whole of the defect.

## What was measured

Built against the built control library, twice in one machine session: once resolution-unaware (which answers 96 dots per inch on any display, and is what a program that is not resolution-aware sees) and once system-aware on a 200 % display. Each form was moved offscreen, its handle created and `CreateControl()` called, then every child's bounds compared with its parent's client area and with the height its own text needs in its own live font.

**As shipped:**

| | 96: `Size` / client | 192: `Size` / client | wanted at 192 | outside the client area at 192 |
|---|---|---|---|---|
| `NameValueEdit` | 300x200 / 284x161 | 574x329 / 548x258 | 568x322 | OK and Cancel run x 400 to 550 in a 548-wide area |
| `MetaDataEditForm` | 323x300 / 307x261 | 620x529 / 594x458 | 614x522 | group box to x 614 in 594; OK and Cancel at y 468 to 514 in an area 458 tall |

**With the client size assigned instead, and the two label heights dropped:**

| | 96: `Size` / client | 192: `Size` / client | outside the client area at 192 |
|---|---|---|---|
| `NameValueEdit` | 300x200 / 284x161 - identical to shipped | 594x393 / **568x322**, exactly twice the 96 client area | nothing |
| `MetaDataEditForm` | 323x300 / 307x261 - identical to shipped | 640x593 / **614x522**, exactly twice the 96 client area | nothing, and no caption cut off |

Nothing moved at 96 in either dialog, bar the two label heights the second arm covers.

Two things that fall out of the same runs and matter to whoever writes the fix. **`AdjustWindowRectExForDpi` asked for the chrome at 96 answered exactly 16 by 39**, so a client size derived from `TagFormWidth` and `TagFormHeight` through it was byte-identical, at both resolutions, to one hard-coded as 284 by 161. And **assigning `ClientSize` after the constructor returns does not work**: the scale pass has already run by then, so the assignment is taken literally and the children are left at their doubled coordinates - measured, a probe form came out with a 284-by-161 client area at 192 and five children hanging outside it. The assignment has to be inside the constructor, where the `Size` assignment is now.

## The fix

**A primitive that converts an intended window size at 96 dots per inch into the client size to assign.** `DisplayScale` in `DAE.Client.Controls` is the one place in this code base that does resolution arithmetic and is the lowest Windows Forms assembly in the chain, so a custom C# form node can reach it; this belongs there beside `Dots` and `ScaleImageList`:

```csharp
/// <summary> The client size to assign a window that should be <paramref name="width"/> by
/// <paramref name="height"/> dots across at 96 dots per inch. </summary>
public static Size ClientSizeForWindow(int style, int exStyle, bool hasMenu, int width, int height)
```

It calls `AdjustWindowRectExForDpi` (user32, Windows 10 1607 and later) on an empty rectangle with a `dpi` of 96, which grows the rectangle by the chrome a window of that style would have *at 96 dots per inch*, and subtracts that width and height. The style pair is passed in rather than taken from a `Form`, because `Form.CreateParams` is protected and only the form itself can read it. Declare the import beside the others in `UnsafeNativeMethods`. A false return cannot happen with valid arguments, and a silent fallback would quietly restore the defect this exists to prevent, so throw `Win32Exception` on one rather than guessing a chrome.

**The two call sites**, in place of each `Size` assignment and in the same position in the constructor:

```csharp
CreateParams parameters = CreateParams;
ClientSize = DisplayScale.ClientSizeForWindow(parameters.Style, parameters.ExStyle, false, TagFormWidth, TagFormHeight);
```

This keeps `TagFormWidth` and `TagFormHeight` - both published `public const int` - with the values and the meaning they have now, which is what makes the change exactly the identity at 96 and correct at every scaling without a derived number anywhere. Neither form assigns `FormBorderStyle` or carries a menu, so there is nothing before this line that could change the style the chrome is computed from; a `NOTE:` at one of the two sites should say that the assignment has to come after any property that would.

**Second arm, same constructor: two captions are cut off for a different reason.** `_labelComment.Height = 15` and `_labelTags.Height = 15` fix the height of one line of text. The scale pass doubles them to 30 at 192 while the font that line has to hold grows to 32, so both captions are cut off there and fit at 96. Drop both assignments: each label then takes the framework's default height, measured 23 at 96 and 46 at 192, which holds the text at both. At 96 that is the one number in either dialog that moves, and nothing a user sees moves with it - the caption is drawn at the label's top left either way, the label has no border or background of its own, and 23 is exactly the gap to the control below each one (`_labelComment` at y 20 against a text box at y 43, `_labelTags` at y 74 against a list view at y 97), which is what the labels were drawn at before someone fixed their height by hand. These two are the only assignments of their kind in `src/windows`, so there is no class here to generalize - the fix is to delete two statements.

## The alternatives, and why not

- **Assign `ClientSize = new Size(TagFormWidth, TagFormHeight)`** and accept a dialog 16 dots wider and 39 taller at 100 %. It is the simplest change, and it is what the ticket this came from led with, but it breaks this folder's rule that nothing changes in a program that is not resolution-aware, and it needs a human to accept the bigger dialog. Not needed: the primitive above gets the same scaling with no change at 96.
- **Hard-code `ClientSize = new Size(284, 161)` and `new Size(307, 261)`** - the client areas these windows have at 96. Measured identical to the primitive at both resolutions on this machine, and two lines instead of thirty. Rejected for two reasons rather than one: it leaves `TagFormWidth` and `TagFormHeight` as published constants that nothing reads, which cannot be deleted (a `const` compiled into an extension) and so become two numbers that mean nothing; and the numbers are this machine's chrome rather than a derivation, so a Windows theme with thicker borders would change each dialog's outer size at 96 after all. Worth falling back to only if `AdjustWindowRectExForDpi` turns out to be awkward in this assembly - say so in the handoff if it does, and put a comment at each site saying where the number came from.
- **Lay the two dialogs out with the framework** instead of absolute coordinates. It removes the question rather than answering it, and is much more work than the defect is worth; `bug-collection-browse-dialogs-show-no-columns` has already landed against the other defect found in this folder without doing it either.

## What holds it

Neither dialog can be held by a run-time assertion, because `tests/UI.Tests` pins its whole process resolution-unaware in `WindowsFormsSetUp` - deliberately, so that a recorded geometry is a statement about the code rather than about the machine - and at 96 dots per inch the shipped code and the fix are indistinguishable. The measurements above are the evidence for the behaviour at 192, as they were for `ui-dataphoria-dpi-mode`. Two things *can* be held, and both are worth a case:

- **The invariant, in `ScalingBaselineTest`** - which already walks every `*.cs` under `src/windows` and knows which of them carry the 96-by-96 baseline. A **form** carrying that baseline states its size with `ClientSize`, never with `Size`, because `Size` includes chrome that Windows has already scaled. Match a line-anchored `Size =` with no receiver before it (`^\s*(this\.|base\.)?Size\s*=`), so that `_someControl.Size = …` is not a hit, over the files the fixture's own baseline regex matches - which makes the rule cover any dialog added later for free. This is the reproduction: it fails at HEAD on the two lines named above and passes after. Record the one exception, `src/windows/Frontend.Client.Windows/ErrorListView.cs`, with its reason in the fixture's own idiom - it is a `UserControl`, which has no non-client chrome, so there is nothing for an outer size to include.
- **The primitive, in `DisplayScaleTest`** - at the 96 dots per inch this assembly is pinned at, the client size `ClientSizeForWindow` answers for a given outer size, once assigned to a form of that style, leaves the form's `Size` exactly the outer size asked for. That is the identity the whole fix rests on, and it holds on any theme rather than only on the chrome this was measured against, so it is an assertion rather than a recorded number. A small private `Form` subclass exposing its own `CreateParams` is all it needs.

Nothing else here gets a test. The two label statements are a deletion whose effect at 96 is a number no pass records and whose effect at 192 is unreachable in this assembly; `ControlConstruction.AssertEveryChildFitsWhereItIsDrawn` already holds the clipped-caption class at 96 and its list is asserted both ways.

## Documentation this owes

- **`docs/architecture/high-resolution.md`** (1,234 words against a 1,500 cap, measured 2026-12-08) gains the rule, in its paragraph on the dialogs that carry a baseline: a dialog laid out in absolute coordinates states its size with `ClientSize`, because `Size` is an outer size whose chrome Windows has already scaled and which the scale pass then doubles the remainder of - with the 16-by-39 against 26-by-71 measurement as the reason it cannot be converted instead.
- **`docs/architecture/high-resolution-dataphoria.md`** (1,337 words) loses the accepted-tradeoff `NOTE:` sentence in its shared-library paragraph, which says these two dialogs overhang and that `ClientSize` would change them at 96. That is no longer the position: the tradeoff has been paid off rather than accepted.
- **`docs/migration-notes/extensions-user-interface/resolution-and-dots.md`** (1,233 words against a 4,000 cap) gains an entry. The dialogs are design-time only and the Windows client opens neither, so nothing an application contains is affected - but both forms are public in a shared assembly, an extension could derive from one, and `DisplayScale` gains a public member. `Look for`: `NameValueEdit`, `MetaDataEditForm`, `TagFormWidth`, `TagFormHeight`, `DisplayScale`. Run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py` after both edits.
- The long `NOTE:` blocks at all three sites in `AdornExpressionDesigner.cs` are records of this defect and of the decision to leave it; they go, replaced by the short comments the fix needs.

## Out of scope

`MetaDataEditForm` sets no `AcceptButton` and no `CancelButton`, so Enter and Escape do nothing in it. That is a real gap, it is two statements away, and it is **not** part of this fix: it changes the keyboard behaviour of a published form rather than its geometry, which is a different question from the one this ticket answers. Once the buttons are on screen and clickable it costs a user a mouse click rather than a drag. Mention it in the handoff and let review decide whether it is worth a ticket.

## How to repeat the measurement

No fixture can do this, so it is done by hand, and the recipe is short. Build `src/windows/DAE.Client.Controls/DAE.Client.Controls.csproj`; write a throwaway console project in the session scratchpad with `UseWindowsForms` and `ApplicationHighDpiMode` of `DpiUnaware`, referencing `artifacts/bin/DAE.Client.Controls/debug/Alphora.Dataphor.DAE.Client.Controls.dll` and `…/Alphora.Dataphor.DAE.dll`; have `Main` call `Application.SetHighDpiMode` with `DpiUnaware` or `SystemAware` from its argument before building anything, then construct `new NameValueEdit()` and `new MetaDataEditForm(new MetaData())`, move each offscreen (`ShowInTaskbar = false`, `StartPosition = Manual`, `Location = (-32000, -32000)`), read `Handle`, call `CreateControl()`, and print `Size`, `ClientSize` and every child's `Bounds` against its parent's `ClientSize` and against `TextRenderer.MeasureText(child.Text, child.Font).Height`. Run it twice, once per mode, on a display at 200 %. Rebuilding the library is not enough on its own - rebuild the probe too, or it keeps the copy of the library in its own output folder. Delete the project when done; it writes nothing into the repository.

## TODO

- Declare `AdjustWindowRectExForDpi` in `src/windows/DAE.Client.Controls/UnsafeNativeMethods.cs`, in the idiom of the imports already there, with the `RECT` it needs taken from `NativeMethods` if one is already declared.
- Add `DisplayScale.ClientSizeForWindow(int style, int exStyle, bool hasMenu, int width, int height)` with the summary and remarks the rest of that class is written to: what it is for, that the 96 is the resolution a design dot count is written for, and why the style pair is a parameter rather than a `Form`.
- Replace `NameValueEdit`'s `Size` assignment with the `ClientSize` assignment through it, and cut its long `NOTE:` down to the short comment the statement needs.
- Do the same at `MetaDataEditForm`, and delete `_labelComment.Height = 15`, `_labelTags.Height = 15` and the `NOTE:` that records them, leaving a one-line comment at `_labelComment` saying that a fixed height for one line of text is what cut the caption off at a higher resolution.
- Add the `Size`-against-`ClientSize` case to `tests/UI.Tests/ScalingBaselineTest.cs`, with `ErrorListView.cs` recorded as the one exception and its reason.
- Add the identity case for `ClientSizeForWindow` to `tests/UI.Tests/DisplayScaleTest.cs`.
- Write the architecture rule onto `docs/architecture/high-resolution.md`, take the accepted-tradeoff sentence off `docs/architecture/high-resolution-dataphoria.md`, and run `python tools/docs-size-check/check_size.py`.
- Add the migration-notes entry to `docs/migration-notes/extensions-user-interface/resolution-and-dots.md` and run `python tools/docs-migration-notes/check_notes.py`.
- Build `Dataphor.slnx`, then run the targeted tests with a filter naming only them: `ScalingBaselineTest`, `DisplayScaleTest`, `ControlConstructionTest`, `WindowsFormConstructionTest`, `MetaDataEditFormTest` and `DataphoriaFormConstructionTest` - the last four being the 96-dot-per-inch geometry and construction records that say nothing moved there. Name the filter in the handoff.
- Repeat the 192-dot-per-inch measurement by the recipe above against the finished code and put the numbers in the handoff, including whether anything is outside its parent and whether any caption is cut off. Say in the handoff that no fixture can hold the 192 behaviour and why.
