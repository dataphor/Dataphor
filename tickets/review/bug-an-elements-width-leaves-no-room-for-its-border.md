description: A data entry box asked to be a given number of characters wide was given exactly enough room for the characters and nothing for the frame drawn around them, so the very narrowest boxes cut their value off; the one place that ignored the frame now allows for it, like the places that already did.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/BaseElement.cs, src/windows/Frontend.Client.Windows/TextBox.cs, tests/UI.Tests/AlignedElementWidthTest.cs, docs/migration-notes/forms-and-the-windows-client/element-sizes.md, docs/migration-notes/extensions-user-interface.md, docs/architecture/frontend/layout.md
repro: verified
----
# One place now owns the frame, and all four character-count elements draw the characters they were sized for

## What the change is

`AlignedElement` is where a declared count of characters becomes a control's **outer** width, and it was answering the text width with nothing allowed for what the control draws around that text. It now has two protected members and all three of its width answers go through them:

- `TextWidth` - `CharacterWidths.DotsFor(_width)`, the text alone.
- `GetControlChromeWidth()`, virtual - `Control.Width - Control.DisplayRectangle.Width`, what the control spends on itself between its outer width and the area its content gets.
- `GetControlNaturalWidth`, `GetControlMinWidth` (an override here for the first time) and `GetControlMaxWidth` each add the chrome; `GetControlMaxWidth` only in its `maxwidth > 0` branch, the other branch answering the screen's working area as before.

`NumericTextBox` and `DateTimeBox` lost their three width overrides each. Each kept **one** override - `GetControlChromeWidth`, adding the frame of the text box inside the composite control - and each `LayoutControl` now takes the inner box's floor from `TextWidth + TextBoxChromeWidth` rather than from `base.GetControlNaturalWidth()`, which after this change is the outer width and would double-count. So six overrides became two, and the three width answers are all at the base class.

`Image` and `File` derive from `TitledElement` rather than `AlignedElement` and are untouched; neither sizes itself from a character count.

## Where the ticket's own measurement did not hold, and what I did instead

The implement ticket said to leave the two composite elements alone - "measured, the digits fit by 6 dots at 96 … park it as a `NOTE:` tripwire". **That is not what the new fixture measures.** With the area taken as the *inner edit control's formatting rectangle* - which is what text is actually drawn in - a `numerictextbox` and a `datetimebox` declared **one** character wide were each a dot short of a digit, exactly as the plain `textbox` was. The failing run is recorded below.

So I treated the inner box's frame as part of the same root cause rather than as a tripwire: one override each, and both elements grow by 4 dots. This is a deliberate departure from the ticket on the strength of a measurement that contradicts it, and it is the thing to check first in review. The migration-notes entry says both elements move, where the ticket predicted they would not.

What survives as a tripwire is smaller and different from the one the ticket proposed: **a native edit control formats its text two dots inside its own client area, and `Control.DisplayRectangle` does not report that.** `GetControlChromeWidth` cannot see it (the only way to ask is `EM_GETRECT` on a realised window, and a width member runs before the control is realised), and the gap between the two text engines covers it several times over. Parked as a `NOTE:` on `GetControlChromeWidth` in `src/windows/Frontend.Client.Windows/BaseElement.cs`, with the revisit condition - a font or theme that brings GDI and GDI+ together - and a pointer to the fixture that would say so.

## What moved, measured

Measured at 96 dots per inch in the test process, which is pinned resolution-unaware:

| control | chrome before | chrome now | element grows by |
|---|---|---|---|
| `DBTextBox` (`textbox`) | 0 | 4 | 4 dots |
| `DBText` (`text`) | 0 | 0 | nothing |
| `NumericScrollBox` (`numerictextbox`) | 18 | 22 | 4 dots |
| `DateLookup` (`datetimebox`) | 21 | 25 | 4 dots |

For scale, `DotsFor` in the client's own font at 96: 11 dots for 1 character, 18 for 2, 32 for 4, 73 for 10, 209 for 30, 413 for 60.

## The test, and what it verifies

One new fixture, `tests/UI.Tests/AlignedElementWidthTest.cs`, four cases - one per element that sizes itself from a character count. Each case sweeps every count from 1 to 60, pins the control to exactly the dots the shipped `GetControlNaturalWidth` computes (the worst case: what an element gets when it is the widest thing in its container), drives the shipped `LayoutControl`, and asserts that the area the control actually draws text in holds that many digits.

| Case | What it verifies |
|---|---|
| `APlainTextBoxDrawsTheCharactersItWasSizedFor` | a `textbox` sized for N characters has a formatting rectangle wide enough for N digits. **This is the reproduction**: it failed at 1 character against the shipped code. |
| `ATextElementDrawsTheCharactersItWasSizedFor` | the same for a `text` element, whose control is a label with no chrome, so its drawn area is exactly what the arithmetic answered |
| `ANumericTextBoxDrawsTheCharactersItWasSizedFor` | the same for a `numerictextbox`, measured on the text box inside the scroll box. Also failed at 1 character. |
| `ADateTimeBoxDrawsTheCharactersItWasSizedFor` | the same for a `datetimebox`, measured on the text box inside the lookup box. Also failed at 1 character. |

Shape, all of it deliberate and documented in the fixture's own remarks:

- **The need is measured with the engine that draws.** `TextRenderer.MeasureText(..., NoPadding)` - GDI - for the three native edit controls, because that is what they draw with and because the width arithmetic is calibrated with GDI+, which lays the same digits out about 15 % wider. Crossing the two by accident is how the original report came out a character worse than the defect is. The label alone is measured with `Graphics.MeasureString`: it has no chrome, so its area is exactly `DotsFor(N)`, and comparing that against the engine `DotsFor` was calibrated with is the tight comparison rather than the loose one (stricter than what reaches the screen, a label drawing with GDI too).
- **The area is the formatting rectangle (`EM_GETRECT`), not the client rectangle.** Those two dots are the whole of the reproduction: measured by its client area, a one-character box looks like a fit. This is the only P/Invoke in `tests/UI.Tests`; it is a read and changes no window state.
- **Digits**, for the reason `CharacterWidthTest` gives: a count of characters is a count of *average* characters, and digits are no wider than average in the fonts a Windows control is given. No letter sweep - a 26-character prefix of the sample is the whole uppercase alphabet, well above average, so it would not be a fair test of the promise.
- **No dot count is asserted anywhere.** Both sides of every comparison are read from the same control at the same moment.
- Every element is driven **dormant** - no host, no session, no form. Two private fields activation would fill (`ControlElement._control`, `TitledElement._characterWidths`) are set by reflection, which throws with a sentence naming the field if either is renamed; the same shape as `TextElementSizeTest.DormantTrigger`.

The reproduction, against the code before the change:

```
Failed ADateTimeBoxDrawsTheCharactersItWasSizedFor
  a datetimebox declared 1 characters wide is computed at 32 dots and draws its text in 5, where 1 digits need 6
Failed ANumericTextBoxDrawsTheCharactersItWasSizedFor
  a numerictextbox declared 1 characters wide is computed at 29 dots and draws its text in 5, where 1 digits need 6
Failed APlainTextBoxDrawsTheCharactersItWasSizedFor
  a textbox declared 1 characters wide is computed at 11 dots and draws its text in 5, where 1 digits need 6
Passed ATextElementDrawsTheCharactersItWasSizedFor
```

Three failures, one at count 1 in each case and nowhere else in the range - so the deficit really is confined to the bottom of the range, as the ticket said, just one element wider than it said. All four pass after the change.

No other test was added. Nothing else here has branching logic a test would pin: the two composite overrides are one addition each, and `CharacterWidthTest` already owns the arithmetic.

## Use cases to validate

- A `textbox` with `width="1"` or `width="2"` - a one-letter code column, a two-letter state - shows its character whole at 100 % display scaling. Same for a `numerictextbox` and a `datetimebox` at those widths.
- A `textbox` with `width="10"` over a ten-character value shows all ten, now because the arithmetic allows for the frame rather than because two text engines happen to disagree in its favour.
- A form laid out tightly against the old sizes: every `textbox`, `numerictextbox` and `datetimebox` on it is 4 dots wider, so a container sized to just hold a row of them may want a few more dots.
- A derived edit form over a table with `Frontend.Width` tags still draws every value whole; nothing on a form of ordinary widths should look different beyond those few dots.
- A custom C# element that sizes itself from a character count has one documented member to call (`GetControlChromeWidth`) instead of re-deriving the frame or forgetting it.

## Documentation

Both pages the ticket named were **at their word caps**, so each was cut the way the project's own rules prescribe rather than squeezed. Re-measure rather than trusting these numbers.

- `docs/migration-notes/forms-and-the-windows-client.md` stood at 3,716 words of 4,000 and a 293-word entry would not fit. Cut `forms-and-the-windows-client/element-sizes.md` - *How big an element on a form is*, three entries: the character-count arithmetic entry, this one and the schedule-size entry. Parent now 2,952, child 1,158. The two moved entries' `pages.tsv` lines were repointed and a line added for the new entry; both indexes (`docs/migration-notes.md`, `docs/README.md`) carry the child, and `docs/migrating-to-4.0.md` now names both of that page's children where it named neither.
- `docs/architecture/frontend.md` stood at 1,490 words of 1,500 - ten words of headroom for a sentence or two. Cut `docs/architecture/frontend/layout.md` - *How big an element on a form is* - carrying the whole layout paragraph unaltered plus the two new paragraphs (who owns the difference between a control's outer bounds and its drawn area, and that the two measuring engines are not the same one). `frontend.md` keeps a one-sentence pointer in the style of its resolution pointer; it is now 1,271 words and the child is 555. Indexed in `docs/README.md`.
- `docs/migration-notes/extensions-user-interface.md` took the extension-visible entry in place (3,615 to 3,889 of 4,000): the two new protected members, the three width answers that now include the chrome, the overrides the two composites lost and the one each gained, and what a subclass that called `base.GetControlNaturalWidth()` must do instead.
- `python tools/docs-migration-notes/check_notes.py` (302 entries, 26 pages, 0 errors), `python tools/docs-size-check/check_size.py` (51 files, 0 over) and `python tools/docs-link-check/check_links.py` (4,211 links, 0 errors) all pass.
- `tickets/complete/bug-grid-column-clips-its-last-character.md` was left alone, as the ticket directed. Its "Not this ticket" paragraph still carries the original cross-engine numbers; the corrected account is in this handoff and on the architecture page.

## Known gaps - what review should look at

- **The departure above.** Whether the composites should have grown by 4 dots rather than been left with a tripwire is a judgement call I made against the ticket's stated instruction, on a measurement the ticket's own numbers disagree with. If review prefers the ticket's call, the two `GetControlChromeWidth` overrides come out and the fixture's two composite cases have to be weakened - which I would argue against, because the weakening would be asserting against the client rectangle, and that is exactly the measurement that hid the defect in the first place.
- **96 dots per inch only.** `tests/UI.Tests` is pinned resolution-unaware (`WindowsFormsSetUp`), so nothing in this stage measured 192. The fix stage reported the same 4 dots at 192 from an out-of-tree program; I did not re-run it. The claim in the migration note - that the frame is device dots the control draws for itself and so does not grow with the scaling - rests on that earlier measurement plus the fact that nothing in the new code path multiplies by `DisplayScale`.
- **Nobody has looked at a running form.** No hosted form, no screenshot, no by-hand pass in this stage; the evidence is the fixture and the chrome measurements. `docs/contributing/running-the-samples.md` carries the by-hand procedure.
- **`GetControlMaxWidth` with no `maxwidth` changed for the two composites**, from "the screen's working area plus the chrome" to "the screen's working area". Intended (the ticket calls it a hair's difference) and nothing measured notices, but it is a behaviour change with no test on it, because a maximum of a whole screen is not a number any layout here is sensitive to.
- **`Image` was deliberately not swept in.** It declares `imagewidth` in dots rather than characters and its control is a `BorderedControl`, so the frame comes out of the declared number there too - but a pixel count naming the box rather than the picture is a defensible reading and nothing measured says a picture is clipped. Not a finding; recorded so it is not re-discovered as one.
- **`docs/architecture/frontend.md` is no longer near its cap** after the split, and the new `frontend/layout.md` has about 950 words of room, so the next layout ticket has somewhere to write.

## Tests run

Build: `dotnet build Dataphor.slnx` - 0 errors, both before and after (no new warnings from the changed files).

Targeted set, as the implement stage's rule asks - the new fixture plus the existing fixtures covering the changed files:

```
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~AlignedElementWidthTest|FullyQualifiedName~CharacterWidthTest|FullyQualifiedName~TextElementSizeTest|FullyQualifiedName~ScheduleElementSizeTest|FullyQualifiedName~WindowsFormConstructionTest|FullyQualifiedName~ControlConstructionTest"
```

14 of 14 passed. No regression testing was run here; that is review's, and the ring to widen into is the rest of `tests/UI.Tests` - `FormDocumentNodeTreeTest` and `DataphoriaFormConstructionTest` in particular, which build node trees and recorded geometry. No pre-existing failure was seen, so `tickets/.pre-existing-error.md` was not written.
