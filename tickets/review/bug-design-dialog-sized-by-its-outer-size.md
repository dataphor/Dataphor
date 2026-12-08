description: Two small dialogs the form designer opens came out too small on a screen set above 100 %: one had the edge of its OK and Cancel buttons shaved off, and the other put both buttons below the bottom of the dialog, where a user could not click them without dragging it bigger. Both are fixed, along with two cut-off captions in the second one.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/DAE.Client.Controls/DisplayScale.cs, src/windows/DAE.Client.Controls/UnsafeNativeMethods.cs, src/windows/DAE.Client.Controls/Design/AdornExpressionDesigner.cs, tests/UI.Tests/ScalingBaselineTest.cs, tests/UI.Tests/DisplayScaleTest.cs, docs/architecture/high-resolution.md, docs/architecture/high-resolution-dataphoria.md, docs/migration-notes/extensions-user-interface/resolution-and-dots.md, tools/docs-migration-notes/pages.tsv, docs/modernization-plan.md, docs/contributing/running-the-samples.md
repro: verified
----
# The two design-time dialogs state their size as a client area

## What changed

**A primitive, `DisplayScale.ClientSizeForWindow(int style, int exStyle, bool hasMenu, int width, int height)`** in `src/windows/DAE.Client.Controls/DisplayScale.cs`. It calls `AdjustWindowRectExForDpi` on an empty rectangle with a `dpi` of **96** - the resolution a design dot count is written for - which grows the rectangle by the non-client chrome a window of that style would have at 96 dots per inch, and subtracts that width and height from the window size asked for. What comes back is therefore a client size *in design dots*, for the one `AutoScaleMode.Dpi` pass to multiply like any other coordinate in the form. The style pair is a parameter rather than taken from a `Form` because `Control.CreateParams` is protected: only the form itself can read its own style. A false return throws `Win32Exception` rather than guessing a chrome, because a silent fallback would quietly restore the defect the member exists to prevent.

**The import**, `AdjustWindowRectExForDpi`, is declared beside the others in `src/windows/DAE.Client.Controls/UnsafeNativeMethods.cs`, over the `NativeMethods.RECT` already there. It is the only import in that file with `SetLastError = true`, which the comment at the site explains - it is what makes the `Win32Exception` say anything.

**The two call sites**, in `src/windows/DAE.Client.Controls/Design/AdornExpressionDesigner.cs`, in place of each `Size = new System.Drawing.Size(TagFormWidth, TagFormHeight)` and in the same position in the constructor:

```csharp
CreateParams parameters = CreateParams;
ClientSize = DisplayScale.ClientSizeForWindow(parameters.Style, parameters.ExStyle, false, TagFormWidth, TagFormHeight);
```

`TagFormWidth` and `TagFormHeight` keep the values and the meaning they have always had - a window size, at 96 dots per inch - so the change is exactly the identity at 96 with no derived number anywhere. The comment at `NameValueEdit` says that the line has to come after anything that would change the style the chrome is computed from, and that nothing above it does: neither form assigns `FormBorderStyle` and neither carries a menu.

**The second arm**: `_labelComment.Height = 15` and `_labelTags.Height = 15` are deleted. Each label now takes the framework's default height - measured 23 at 96 and 46 at 192 - which holds the line of text at both. The long `NOTE:` blocks at all three sites, which recorded the defect and the decision to leave it, are gone, replaced by the short comments the statements need.

## The measurement, after the fix

Repeated by the fix ticket's own recipe on 2026-12-08, on this machine's 200 % display (`AppliedDPI` 192), with one throwaway console program in the session scratchpad run twice out of one build - once resolution-unaware and once system-aware - against the built `Alphora.Dataphor.DAE.Client.Controls.dll`. Each form was moved offscreen, its handle created and `CreateControl()` called, then every child's bounds compared with its parent's client area and with `TextRenderer.MeasureText(child.Text, child.Font)`. The program was deleted afterwards and wrote nothing into the repository.

| | 96: `Size` / client | 192: `Size` / client | outside the client area | caption cut off |
|---|---|---|---|---|
| `NameValueEdit` | 300x200 / 284x161 | 594x393 / **568x322** | none at either | none at either |
| `MetaDataEditForm` | 323x300 / 307x261 | 640x593 / **614x522** | none at either | none at either |

568x322 and 614x522 are **exactly twice** the 96 client areas, which is what the whole fix was for; the 96 column is identical to the shipped numbers the fix ticket recorded. The chrome `AdjustWindowRectExForDpi` answered for a default form style at 96 was **16 by 39** on this machine, exactly as the fix ticket measured, in both the unaware and the aware run.

Compare the shipped numbers at 192, from the fix ticket's own verified measurement: 574x329 / 548x258 with the tag editor's OK and Cancel running x 400 to 550 in a 548-wide area, and 620x529 / 594x458 with the metadata editor's group box 20 dots past the right edge and its buttons at y 468 to 514 in an area 458 tall.

At 96 the only numbers that moved in either dialog are the two labels, from a height of 15 to the framework's 23. Nothing a user sees moves with them: `_labelComment` now occupies y 20 to 43 with its text box starting at y 43, and `_labelTags` y 74 to 97 with the list view at y 97 - exactly adjacent in both cases, no overlap, and a label has no border or background of its own.

**No fixture can hold the 192 behaviour, and this is why.** `tests/UI.Tests` pins its whole process resolution-unaware in `WindowsFormsSetUp`, deliberately, so that a recorded geometry is a statement about the code rather than about the machine - and at 96 dots per inch the shipped code and the fix are indistinguishable in every number. The table above is the evidence for 192, as it was for `ui-dataphoria-dpi-mode`. What *is* held automatically is the source-text invariant and the primitive's identity, below.

## Tests

| Test | What it verifies |
|---|---|
| `ScalingBaselineTest.EveryFormCarryingABaselineStatesItsClientSize` | **The reproduction.** Over every source the fixture's own baseline regex matches, a line-anchored `Size =` with no receiver but `this.` or `base.` is a hit, and the set of hits must equal the one recorded exception. **Confirmed failing at HEAD**: the regex matches `AdornExpressionDesigner.cs` lines 68 and 208 as well as `ErrorListView.cs` line 171, so the `Is.EquivalentTo` reports the design file. Because it walks the files the baseline list is built from rather than a list of its own, a dialog added later is covered for free |
| `DisplayScaleTest.TheClientSizeForAWindowLeavesItTheOuterSizeAskedFor` | The identity the whole fix rests on: the client size `ClientSizeForWindow` answers for an outer size, assigned to a form of that style, leaves `Form.Size` exactly that outer size. Five sizes, the two dialogs' own first. Asserted as a round trip rather than against the 16-by-39 of chrome measured here, so a Windows theme with thicker borders cannot fail it - and the round trip is also what says the conversion agrees with the one Windows Forms itself does when it turns a client size into a window size |

`ErrorListView.cs` is recorded as the one exception in `_statingAnOuterSize`, matched both ways, with its reason in the fixture's idiom: it is a `UserControl`, which has no non-client chrome, so there is nothing for an outer size to include and the two spellings mean the same thing there.

**Nothing else got a test.** The two label deletions have an effect at 96 that no pass records (a label height no assertion mentions) and an effect at 192 that is unreachable in this assembly; `ControlConstruction.AssertEveryChildFitsWhereItIsDrawn` already holds the clipped-caption class at 96 with its list asserted both ways, and it still reports an empty caption list.

**Commands run** - build first, targeted only, no part command and no whole project:

- `dotnet build src/windows/DAE.Client.Controls/DAE.Client.Controls.csproj` then `dotnet build Dataphor.slnx` - 0 errors, and no new warning from any file in this diff.
- `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~ScalingBaselineTest|FullyQualifiedName~DisplayScaleTest|FullyQualifiedName~ControlConstructionTest|FullyQualifiedName~WindowsFormConstructionTest|FullyQualifiedName~MetaDataEditFormTest|FullyQualifiedName~DataphoriaFormConstructionTest"` - **12 passed**, 4.9 s. The last four fixtures are the 96-dot-per-inch geometry and construction records that say nothing moved there.
- `python tools/docs-size-check/check_size.py` - 45 files, 0 over the limit. `python tools/docs-migration-notes/check_notes.py` - 264 entries, 0 errors. `python tools/docs-link-check/check_links.py` - 4,172 links, 0 errors.

No pre-existing failure was met, so `tickets/.pre-existing-error.md` was not written.

## What a reviewer should look at

- **The `_outerSize` regex is a text match, and a form can state an outer size in spellings it does not see.** `Width = `, `Height = `, `SetBounds(...)` and `Bounds = ` on the form itself would all go past it, as would a `Size` assignment continued from the line above. The two spellings that exist in this tree are covered and the guard is cheap, but it is a tripwire rather than a proof - recorded here rather than as a `NOTE:` because the right place for it is the fixture's own remarks, which say what the regex matches and why.
- **`hasMenu` is passed `false` at both sites and the `true` path is unexercised.** Neither form carries a menu, and Windows Forms' own client-size-to-window-size computation passes `false` unconditionally, so `false` is also what keeps the round-trip identity above exact. A form that gained a menu strip would need `true` and would then be outside the identity the test asserts. The comment at `NameValueEdit` names a menu among the things the line has to come after.
- **The `Win32Exception` arm is unreachable with valid arguments** and is not tested. It is there so that a chrome is never guessed.
- **Two scaling facts that this fix did not cause, isolated so review need not re-derive them.** At 192 the two text boxes come out 296 wide against 150 at 96, and 39 tall against 23, rather than at exactly double. That is `TextBox` under `AutoScaleMode.Dpi`, not anything here: a bare `Form` with a 96-by-96 `AutoScaleMode.Dpi` baseline and one `TextBox` at `Left = 20, Width = 150`, with no Dataphor code in it at all, produces the identical 296 by 39 (measured in a second throwaway program, also deleted). Separately, `MetaDataEditForm`'s anchored children - the comment text box and the tag list - come out 4 dots short of double inside the group box because their `Anchor` layout redistributes after the scale pass. Nothing is outside its parent and no caption is cut off in either case.

## Out of scope, left deliberately

`MetaDataEditForm` sets no `AcceptButton` and no `CancelButton`, so Enter and Escape do nothing in it. The fix ticket ruled this out of scope - it changes the keyboard behaviour of a published form rather than its geometry - and now that the buttons are on screen and clickable it costs a user a mouse click rather than a drag. It is two statements away. **Review's call whether it is worth a ticket**; nothing in this diff touches it, and the plan's high-resolution row now records that it is still open.

## Documentation

- **`docs/architecture/high-resolution.md`** gains the rule in its paragraph on the dialogs carrying a baseline: a dialog of that kind states its size with `ClientSize`, never with `Size`, with the 16-by-39 against 26-by-71 measurement as the reason the outer size cannot be converted instead, and `ErrorListView` named as the invariant's one exception. 1,440 words against the 1,500 cap after the edit, measured with `check_size.py --limit 0`; the sibling page is 1,315 after losing its sentence and the migration page 1,661 against its 4,000.
- **`docs/architecture/high-resolution-dataphoria.md`** loses the accepted-tradeoff sentence in its shared-library paragraph. The tradeoff has been paid off rather than accepted, so that page now says the twelve design dialogs each state a client size and points at the rule.
- **`docs/migration-notes/extensions-user-interface/resolution-and-dots.md`** gains one entry, with a `tools/docs-migration-notes/pages.tsv` line for its key. `Look for`: `NameValueEdit`, `MetaDataEditForm`, `TagFormWidth`, `TagFormHeight`, `DisplayScale` - every term appears in the row, checked with the README's own cross-check script.
- **Two stale records were corrected in the same pass**, both found by grepping the tree for the ticket slug. `docs/modernization-plan.md`'s high-resolution row said the two dialogs were an accepted tradeoff with this ticket carrying the decision; it now records the fix, the primitive, the measured numbers and the `AcceptButton` gap left open. `docs/contributing/running-the-samples.md`'s "known, and not what you are looking for" line listed the overhang as something a by-hand pass should ignore; that item is gone and the line now names two things rather than three.

No entry was added to `docs/modernization-plan/known-defects.md`: that register carries none of this folder's scaling defects, and the sibling `bug-collection-browse-dialogs-show-no-columns` added none either.
