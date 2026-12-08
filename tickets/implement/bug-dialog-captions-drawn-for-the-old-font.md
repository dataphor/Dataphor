description: Four captions in the connection alias editor are cut off because the boxes holding them were drawn for a font the product stopped using years ago; make the boxes fit the text and grow the dialog to match.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/Forms/EditAliasForm.cs, tests/UI.Tests/WindowsFormConstructionTest.cs, tests/UI.Tests/ControlConstruction.cs, docs/migration-notes/forms-and-the-windows-client.md
repro: verified
----
# Four captions in the alias editor are cut off

## What a user sees

The connection alias editor - **Add** on the client's connection form - explains each kind of alias in a paragraph of small print above the fields. Three of those paragraphs are taller than the space they are given, so the bottom of the last line is sliced off: one loses a line and a half outright, two lose the descenders of their final line. A fourth caption, the **Client-Side Logging Enabled** check box on the *Connect* tab, is too *narrow* for its own text and reads "Client-Side Logging Enabl".

## Why

These dialogs are laid out by absolute pixel coordinates drawn against 8-point MS Sans Serif, the Windows Forms default of the era. The product has drawn them in 9-point Segoe UI for many years - a taller, wider font - so a paragraph that wrapped to four lines when the coordinates were chosen now wraps to five, and a one-line caption needs more width than its box has. The box was never changed to match.

Measured 2026-12-08 at 96 dots per inch, by constructing the form and reading the live geometry (how, below):

| Caption | Box | Text needs | Short by |
|---|---|---|---|
| `label6`, the host-and-instance paragraph | 276 x 57 | 262 x 75 | 18 tall |
| `label12`, the endpoint-configuration paragraph | 276 x 57 | 275 x 60 | 3 tall |
| `label10`, the in-process heading | 278 x 28 | 265 x 30 | 2 tall |
| `cbClientSideLogging`, the logging check box | 168 x 17 | 178 x 22 | 10 wide |

The check box is new in this ticket; the fix stage found it in a rendering of the dialog. It is the same defect at the same site, and the geometry pass that records the other three is blind to it - `ControlConstruction.CaptionFits` measures a caption's text against the control's **whole** width, where a check box spends its leftmost dozen-odd dots on the glyph. The `NOTE:` in that method already says so.

### The trap: a box sized for 96 dots per inch is still short at 192

This is the finding that decides the shape of the fix. The dialog carries a 96-by-96 `AutoScaleMode.Dpi` baseline, so every coordinate is doubled on a 200 % display. A wrapped line of 9-point Segoe UI is **15 dots tall at 96 dots per inch and 32 at 192** - not 30. So a fixed box grown to exactly the height the text needs at 96 comes out two dots short *per line* at 192.

Measured 2026-12-08, the host-and-instance paragraph in a box grown from 57 to the 75 its five lines need at 96: fits at 96, and **still clipped by 10** at 192. The obvious fix - "make each box taller by the shortfall" - therefore fixes the display almost nobody has a problem on and leaves the high-resolution one broken. Worse, nothing would catch it: `WindowsFormsSetUp` pins the whole `UI.Tests` assembly at 96 dots per inch on purpose, so the geometry pass can never see the 192 case.

### What does hold at both resolutions

A label that sizes itself to its text. Measured 2026-12-08: `MinimumSize` and `MaximumSize` **are** scaled by the resolution pass (a `MaximumSize` of 276 reads back as 552 at 192), so one pair of numbers written once serves every display. An `AutoSize` label with its width pinned by `MinimumSize` and `MaximumSize` keeps the width it was drawn at, takes whatever height its text wraps to in the live font, and cannot be clipped by either - now, at 192, or after some future font change.

The check box is the other way round and wants the opposite treatment: its text is one line, so only its **width** is in question, and a fixed width holds at both resolutions (184 at 96 is 368 at 192, against the 350 the text needs there). Making it `AutoSize` also works visually but is worse - measured, an `AutoSize` control is sized from the live font and *then* scaled, so at 192 it comes out 700 dots wide inside a 584-dot tab page. That is the documented, harmless excess that `cbIsUserAlias` in this same dialog already has (`docs/architecture/high-resolution.md`), but there is no reason to add another.

## The fix

Self-sizing paragraphs, a wider check box, the fields below each moved down, and the dialog grown to match. Every number below was verified: patched into `EditAliasForm.cs`, built, measured at 96 and at 192, and rendered to a picture at 96 with all four captions complete.

**The three paragraphs** - drop the `Size` line, add these three in the designer's alphabetical property order:

| Label | `AutoSize` | `MaximumSize` | `MinimumSize` | comes out (96) | comes out (192) |
|---|---|---|---|---|---|
| `label6` | `true` | `276, 0` | `276, 0` | 276 x 85 (needs 75) | 552 x 166 (needs 160) |
| `label12` | `true` | `276, 0` | `276, 0` | 276 x 69 (needs 60) | 552 x 134 (needs 128) |
| `label10` | `true` | `278, 0` | `278, 0` | 278 x 37 (needs 30) | 556 x 70 (needs 64) |

**The check box** - `cbClientSideLogging.Size` from `168, 17` to `184, 22`. 184 against the 178 it needs leaves six dots of slack so that a machine whose Segoe UI metrics differ by one does not flip it.

**The coordinates that move.** On the *Connect* tab everything between the two paragraphs moves down 28 and everything below the second moves down 40; on the *In-Process* tab everything below the heading moves down 9.

| Control | from | to |
|---|---|---|
| `label12` | `6, 197` | `6, 225` |
| `tbHost` | `87, 67` | `87, 95` |
| `label7` | `6, 70` | `6, 98` |
| `cbInstanceName` | `87, 93` | `87, 121` |
| `label8` | `6, 96` | `6, 124` |
| `label5` | `102, 122` | `102, 150` |
| `label4` | `202, 122` | `202, 150` |
| `tbOverridePortNumber` | `87, 141` | `87, 169` |
| `tbOverrideListenerPortNumber` | `184, 141` | `184, 169` |
| `label2` | `6, 144` | `6, 172` |
| `cbSecurityMode` | `87, 169` | `87, 197` |
| `cbListenerSecurityMode` | `184, 169` | `184, 197` |
| `label3` | `6, 172` | `6, 200` |
| `tbEndpointConfigurationName` | `87, 261` | `87, 301` |
| `label9` | `6, 264` | `6, 304` |
| `cbClientSideLogging` | `9, 293` | `9, 333` |
| `_cbInProcessInstanceName` | `82, 45` | `82, 54` |
| `label11` | `6, 48` | `6, 57` |
| `NewInstanceButton` | `82, 72` | `82, 81` |
| `EditInstanceButton` | `133, 72` | `133, 81` |
| `cbEmbedded` | `11, 108` | `11, 117` |
| `cbIsUserAlias` | `12, 382` | `12, 428` |
| `AdvancedButton` | `12, 405` | `12, 451` |
| `SessionInfoPropertyGrid` | `13, 434` | `13, 480` |

**And the containers that grow**, each by the 46 the *Connect* tab's content gained:

| Container | from | to |
|---|---|---|
| `tpConnectionAlias.Size` | `292, 316` | `292, 362` |
| `tpInProcessAlias.Size` | `292, 316` | `292, 362` |
| `tcAliasType.Size` | `300, 342` | `300, 388` |
| `FContentPanel.Size` | `325, 625` | `325, 671` |
| `ClientSize` | `325, 696` | `325, 742` |

The constructor's own `ClientSize` arithmetic (it shrinks the window to hide the session-information grid) is relative and needs no change; measured, the hidden-grid window comes out 341 x 588 at 96 against 341 x 542 before.

**`AutoScaleMode` and `AutoScaleDimensions` must stay exactly as they are, in that order.** `ScalingBaselineTest` holds it, and a Windows Forms designer rewrites the pair in the opposite order the moment a control is dragged in one - which silently makes the baseline a no-op. Edit this file as text.

## Closing the blind spot in the same change

With the four captions fixed, `WindowsFormConstructionTest._captionsNarrowerThanTheirText` becomes empty. Rather than leave the dialog guarded by nothing, teach `ControlConstruction.CaptionFits` the glyph: for a `CheckBox` or a `RadioButton`, also report the control when `GetPreferredSize(Size.Empty).Width` exceeds its own width.

Measured 2026-12-08 over every public concrete control of all three assemblies the three fixtures cover - `Frontend.Client.Windows`, `DAE.Client.Controls` and `Dataphoria`, the last with its shell held back as that fixture holds it back - comparing the unconstrained preferred width against the control's width reports exactly **four** controls:

| Control | width | preferred | short by |
|---|---|---|---|
| `EditAliasForm.cbClientSideLogging` (CheckBox) | 168 | 178 | 10 |
| `EditAliasForm.NewInstanceButton` (Button) | 45 | 47 | 2 |
| `EditAliasForm.AdvancedButton` (Button) | 88 | 89 | 1 |
| `EditInstanceForm.FRemoveLibraryDirectoryButton` (Button) | 58 | 59 | 1 |

Only the check box is a real defect; the three buttons render their captions in full (confirmed in a rendering of each), the one or two dots being the padding a button's preferred size reserves beyond what it draws. So restrict the new check to `CheckBox` and `RadioButton`, say in the method's remarks that buttons are deliberately out with those three measurements as the reason, and all three fixtures keep an empty recorded list. The new check then costs nothing today and catches the next check-box caption that outgrows its box.

## Rejected, and why - do not re-derive these

- **Grow each box by the shortfall and leave it fixed.** Fixes 96, leaves 192 clipped by two dots per line; measured above. A variant that holds is to size each box at *lines x 16* (the font's height at 96) rather than at the measured need, but nothing in the suite can hold that rule - the geometry pass is pinned at 96 - so it rots silently.
- **Give the dialog a font baseline** (`AutoScaleMode.Font` against 6 x 13), which is the mechanism that exactly compensates for the MS Sans Serif to Segoe UI change and is how the development environment's About box was fixed. `docs/architecture/high-resolution.md` rules it out for the client's dialogs - a font baseline moves the geometry of every one of them on every display, 96 included - and `ScalingBaselineTest` asserts that every client dialog laid out in absolute coordinates carries the 96-by-96 resolution baseline instead. Changing that convention is a `blocked/` decision about the client's scaling, not this ticket.
- **Rebuild the tab pages on a `TableLayoutPanel`** so the fields reflow under the paragraph. Correct, and far more change than a cosmetic defect in one dialog is worth.

## Tripwire to record at the site

A self-sizing paragraph can no longer be clipped, but it can now *overlap* the fields beneath it if a future font makes it taller than the room left for it, and nothing in the geometry pass compares siblings - it only asks whether a child is inside its parent and whether a fixed caption fits its own box. The room left here is small: at 96 the host-and-instance paragraph ends 3 dots above the Host field. Put a `NOTE:` at the site saying so, with the condition: if the client's font ever changes again, re-measure this dialog rather than trusting the pass.

## Documentation

- **A migration-note entry is owed** on `docs/migration-notes/forms-and-the-windows-client.md`: the connection alias editor is taller than in 3.1 and in the earlier 4.0 builds, and four captions that were cut off are now shown in full. Nothing an application contains names it, so use the `nothing literal - <how to tell instead>` form in the `Look for` cell. This matters because the page's resolution entry says the client's dialogs are identical to 3.1 "pixel for pixel" at 100 %, and after this change one of them is not. Run `python tools/docs-migration-notes/check_notes.py` afterwards.
- **No architecture-page change.** `docs/architecture/high-resolution.md` already describes the baseline and the `AutoSize` behaviour this relies on, and it is at 1460 words of its 1500-word cap (measured 2026-12-08), so there is no room for more without splitting the page. The dialog-specific reasoning belongs in the `NOTE:` at the site.

## How to see it, at both resolutions

`UI.Tests` is pinned at 96 dots per inch, so the 192 half of this has to be checked by hand. The recipe, which the fix stage used:

- A throwaway console program in the scratchpad referencing `artifacts/bin/Frontend.Client.Windows/debug/*.dll` copy-local, with an `AppDomain.AssemblyResolve` hook over its own output directory and the rest of `artifacts/bin/UI.Tests/debug/*.dll` copied in beside it (the probe needs `CoreWCF.Primitives`, which `BaseForm`'s resource manager reaches through an assembly attribute).
- Run it twice out of one build: plain, and with `Application.SetHighDpiMode(HighDpiMode.SystemAware)` as the first statement. This machine is at 200 % scaling, so the second run is a real 192-dot-per-inch measurement.
- Construct the form, read `.Handle`, `CreateControl()`, then walk the children reading `Bounds` against `TextRenderer.MeasureText(text, font, new Size(width, Int32.MaxValue), TextFormatFlags.WordBreak)` - the same measure `ControlConstruction` uses - and `GetPreferredSize(Size.Empty)` for the check boxes.
- `Show()`, `Application.DoEvents()`, then `Control.DrawToBitmap` to a PNG per tab, which is readable directly and is what turned up the check box.

## TODO

- Edit `src/windows/Frontend.Client.Windows/Forms/EditAliasForm.cs` as text: the three paragraphs to `AutoSize` with their `MinimumSize`/`MaximumSize` widths, `cbClientSideLogging` to `184, 22`, and the coordinate and container tables above. Leave `AutoScaleMode`/`AutoScaleDimensions` untouched and in their current order, and do not open the file in a designer.
- Add the `NOTE:` at the site: why these three are self-sizing (a box drawn for 8-point MS Sans Serif and drawn in 9-point Segoe UI; a line is 15 dots at 96 and 32 at 192, so a fixed box sized at 96 is short at 192), and the overlap tripwire.
- Preserve the file's encoding and line endings: no byte-order mark, CRLF, tabs. Do not touch `EditAliasForm.resx` - `WindowsClientResourceTest` expects it to hold exactly its one entry.
- Teach `ControlConstruction.CaptionFits` the check-box and radio-button glyph as described, with the remarks saying why buttons are out and carrying the three button measurements.
- Empty `WindowsFormConstructionTest._captionsNarrowerThanTheirText` and rewrite its summary: what the list is for now that it is empty, and that `bug-dialog-captions-drawn-for-the-old-font` cleared it. Leave `_childrenOutsideTheirParent` alone - `EditAliasForm.FContentPanel` is still its one entry.
- Add the migration-note entry and run `python tools/docs-migration-notes/check_notes.py`.
- Build (`dotnet build Dataphor.slnx`), then run the targeted tests: `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~WindowsFormConstructionTest|FullyQualifiedName~ScalingBaselineTest|FullyQualifiedName~ControlConstructionTest|FullyQualifiedName~DataphoriaFormConstructionTest|FullyQualifiedName~WindowsClientResourceTest"`. All three construction fixtures run because `ControlConstruction` is shared.
- Check the 192 half by hand with the probe above, and say in the handoff what the four captions measured at both resolutions. The suite cannot cover it.
