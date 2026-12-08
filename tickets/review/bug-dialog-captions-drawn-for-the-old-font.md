description: Four captions in the connection alias editor were cut off because the boxes holding them were drawn for a font the product stopped using years ago; the boxes now fit the text and the dialog grew to match.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/Forms/EditAliasForm.cs, tests/UI.Tests/ControlConstruction.cs, tests/UI.Tests/WindowsFormConstructionTest.cs, docs/migration-notes/forms-and-the-windows-client.md, tools/docs-migration-notes/pages.tsv
----
# Four captions in the alias editor are no longer cut off

## What changed, in one paragraph

The connection alias editor - **Add** on the Windows client's connection form - showed three explanatory paragraphs clipped at the bottom and a check box reading "Client-Side Logging Enabl". All four are absolute coordinates drawn for 8-point MS Sans Serif and drawn ever since in 9-point Segoe UI. The three paragraphs now size themselves to their text (`AutoSize` with the width pinned by `MinimumSize` and `MaximumSize`), the check box is wide enough for its glyph and its one line, the fields below each paragraph moved down, and the dialog and its containers grew by 46 dots. The geometry pass in `tests/UI.Tests` that recorded the three clipped paragraphs is now empty, and `ControlConstruction.CaptionFits` learned the check-box glyph so the pass can see the fourth kind of defect it was blind to.

Every number came from the implement ticket's measured tables and was re-measured here at both 96 and 192 dots per inch; none was changed.

## Why self-sizing rather than taller boxes

This is the decision worth re-reading before touching the file. The dialog carries a 96-by-96 `AutoScaleMode.Dpi` baseline, so a fixed box sized at exactly the height the text needs at 96 is still short at 192: a wrapped line of 9-point Segoe UI is 15 dots tall at 96 but 32 at 192, so the shortfall is two dots per line and nothing in the suite can see it (`WindowsFormsSetUp` pins the whole `UI.Tests` assembly at 96 on purpose). `MinimumSize` and `MaximumSize` *are* scaled by the resolution pass, so one width written once holds at both. The rejected alternatives - a font baseline, or rebuilding the tab pages on a `TableLayoutPanel` - are argued out in the implement ticket and in `docs/architecture/high-resolution.md`; please don't re-derive them.

## Measured, at both resolutions

Constructed through a throwaway probe (recipe below), at 96 and at a real 192 on this 200 %-scaled machine. `needs` is `TextRenderer.MeasureText` wrapped to the control's width, the same measure the geometry pass uses; `preferred` is `GetPreferredSize(Size.Empty).Width`.

| Caption | at 96: box / needs | at 192: box / needs |
|---|---|---|
| `label6`, host-and-instance paragraph | 276 x 85 / 75 | 552 x 166 / 160 |
| `label12`, endpoint-configuration paragraph | 276 x 69 / 60 | 552 x 134 / 128 |
| `label10`, in-process heading | 278 x 37 / 30 | 556 x 70 / 64 |
| `cbClientSideLogging`, the check box | 184 wide / 178 preferred | 368 wide / 350 preferred |

The window itself: client area 325 x 549 and outer 341 x 588 at 96 with the session-information grid hidden, against 341 x 542 before - the 46 dots the Connect tab's content gained. At 192 it is 650 x 1098 client, 676 x 1169 outer. Shown, the content panel docks to 325 x 500 at 96 and 650 x 1012 at 192, both taller than their contents, so nothing scrolls.

Four renderings (`Control.DrawToBitmap`, both tabs at both resolutions) were read and all four captions are complete in every one.

## What to validate

- **Open the dialog.** Start the Windows client, **Add** on the connection form. The Connect tab's first paragraph should end "...to determine the port for the instance." with nothing sliced, the second "...configuration file for the named endpoint.", the check box should read **Client-Side Logging Enabled** in full, and the In-Process tab's heading should show both of its lines. On a display scaled above 100 %, the same.
- **The dialog still works.** Nothing but geometry changed - no handler, no property, no serialization - but the fields all moved, so a quick pass of: type an alias name, fill Host and Instance, flip to In-Process and back, press **Advanced >>** twice. The Advanced button's arithmetic is relative and was deliberately left alone; it should still grow and shrink the window around the property grid.
- **The recorded lists.** `WindowsFormConstructionTest._captionsNarrowerThanTheirText` is now `new string[0]`. That is an assertion, not an absence: a caption that stops fitting fails the pass naming the control.
- **`EditAliasForm.resx` was not touched**, per the ticket - `WindowsClientResourceTest` expects it to hold exactly its one entry, and it passes.
- **`AutoScaleMode`/`AutoScaleDimensions` are untouched and in their original order.** The file was edited as text, never opened in a designer. `ScalingBaselineTest` passes.

## Tests

**No new test fixture, and that is deliberate** - the reproduction already existed and is now the assertion:

| Test | What it verifies |
|---|---|
| `WindowsFormConstructionTest.EveryChildFitsWhereItIsDrawn` (list emptied) | The three paragraphs were its three recorded entries; with them self-sizing, the list is empty and any caption that stops fitting fails the pass by name. |
| `ControlConstruction.CaptionFits`, new width arm | The check box was invisible to the old pass, which measured text against the control's *whole* width. The arm reports a `CheckBox` or `RadioButton` whose `GetPreferredSize(Size.Empty).Width` exceeds its width. |

The new arm was **proved not to be dead**: with `cbClientSideLogging.Size` put back to `168, 17` and everything rebuilt, `EveryChildFitsWhereItIsDrawn` failed with `Extra (1): < "EditAliasForm.cbClientSideLogging" >`. The file was restored immediately and the diff is byte-identical to before that experiment.

## Known gaps - please weigh these

- **The 192-dot-per-inch half is not covered by anything automated.** `UI.Tests` is pinned at 96, so the measurements above at 192 are a by-hand result that will not be re-checked by CI or by the next ticket. If the client's font or a Segoe UI metric changes, the 96 half fails loudly and the 192 half fails silently. Making the geometry pass see a second resolution is a real piece of work and is not in this ticket.
- **The new width measure is unconstrained**, so it takes one unwrapped line. A check box whose caption is *meant* to wrap would be reported here even where it does not clip. None in the three assemblies wraps; the remarks say to constrain the measure if one ever does.
- **Buttons are deliberately out of the width measure.** Including them would report three that draw their captions in full - `NewInstanceButton` 45 against 47 preferred, `AdvancedButton` 88 against 89, `EditInstanceForm.FRemoveLibraryDirectoryButton` 58 against 59 - the one or two dots being padding a button's preferred size reserves beyond what it draws. The three measurements are in the method's remarks so the next reader does not re-derive them.
- **Two edits beyond the ticket's TODO list**, both because this change made existing comments wrong:
  - `_childrenOutsideTheirParent`'s comment said the content panel "keeps the 325x625 it was built with inside a 325x503 client area"; those are now 325x671 and 325x549. The entry itself is unchanged, as the ticket required.
  - `AssertEveryChildFitsWhereItIsDrawn`'s remarks justified the wrapped measure with a 2026-11-29 measurement over "three wrapped labels of `EditAliasForm`" - which are exactly the three that now size themselves, so the measurement is no longer reproducible as written. A parenthetical says so rather than deleting the reasoning.
- **`cbIsUserAlias` is still an `AutoSize` control that comes out about twice as wide as its text at 192** (1016 dots inside a 650-dot panel before it is shown, 508 once shown). That is the documented, harmless excess in `docs/architecture/high-resolution.md`, pre-existing and untouched; this ticket deliberately did not add a second one by making the check box `AutoSize`.

## Tripwire parked at the site

A self-sizing paragraph cannot be clipped, but it *can* overlap the fields beneath it if a future font makes it taller, and the geometry pass never compares siblings - it asks only whether a child is inside its parent and whether a fixed caption fits its own box. The room is small: 3 dots at 96 between the host-and-instance paragraph and the Host field (10 at 192). A `NOTE:` at `label12` in `EditAliasForm.cs` carries this with the condition - if the client's font changes again, re-measure this dialog rather than trusting the pass - alongside the explanation of why the three are self-sizing.

## Documentation

- One migration-note entry appended to `docs/migration-notes/forms-and-the-windows-client.md`, with a `nothing literal - ...` `Look for` cell (no application names this dialog). It explicitly records that the resolution entry's "identical to 3.1, pixel for pixel at 100 %" claim now has this one exception. The entry is registered in `tools/docs-migration-notes/pages.tsv` as the tooling requires; `python tools/docs-migration-notes/check_notes.py` reports 266 entries on 21 pages, 0 errors.
- No architecture-page change: `docs/architecture/high-resolution.md` already describes the baseline and the `AutoSize` behaviour, and `python tools/docs-size-check/check_size.py` reports 45 files, 0 over the limit.

## Build and tests run

- `dotnet build Dataphor.slnx` - 0 errors.
- `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~WindowsFormConstructionTest|FullyQualifiedName~ScalingBaselineTest|FullyQualifiedName~ControlConstructionTest|FullyQualifiedName~DataphoriaFormConstructionTest|FullyQualifiedName~WindowsClientResourceTest"` - 13 passed, 0 failed, 4 s. All three construction fixtures run because `ControlConstruction` is shared between them.

No pre-existing failures were met.

## How to re-measure at 192 by hand

Needed if any of the numbers above are in doubt; the suite cannot do it.

- A throwaway console program in the scratchpad referencing `artifacts/bin/Frontend.Client.Windows/debug/*.dll` copy-local, with an `AppDomain.AssemblyResolve` hook over its own output directory, and the rest of `artifacts/bin/UI.Tests/debug/*.dll` copied in beside it (`BaseForm`'s resource manager reaches `CoreWCF.Primitives` through an assembly attribute).
- Run it twice out of one build: plain, and with `Application.SetHighDpiMode(HighDpiMode.SystemAware)` as the first statement. This machine is at 200 % scaling, so the second run is a real 192.
- Construct the form, read `.Handle`, `CreateControl()`, then walk the children reading `Bounds` against `TextRenderer.MeasureText(text, font, new Size(width, Int32.MaxValue), TextFormatFlags.WordBreak)` and `GetPreferredSize(Size.Empty)`.
- `Show()`, `Application.DoEvents()`, then `Control.DrawToBitmap` to a PNG per tab - readable directly, and what found the check box in the first place.
