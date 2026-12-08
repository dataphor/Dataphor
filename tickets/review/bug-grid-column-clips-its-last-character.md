description: A data grid column asked to be a given number of characters wide came out narrower than that many characters of its own text, so four-digit years and ten-character dates lost their last character; the measurement now adds the fixed padding that drawing a string carries, so the characters asked for fit.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/Element.cs, src/windows/Frontend.Client.Windows/BaseElement.cs, src/windows/Frontend.Client.Windows/Grid.cs, src/windows/Frontend.Client.Windows/Search.cs, src/windows/Frontend.Client.Windows/StaticElement.cs, src/windows/Frontend.Client.Windows/Tree.cs, src/windows/Frontend.Client.Windows/WindowsInterfaces.cs, tests/UI.Tests/CharacterWidthTest.cs, docs/migration-notes/forms-and-the-windows-client.md, docs/migration-notes/forms-and-the-windows-client/saving-in-the-designer.md, docs/migration-notes/extensions-user-interface.md, docs/architecture/frontend.md, docs/architecture/high-resolution.md, docs/contributing/node-type-checklist.md
difficulty: medium
repro: verified
----
# A column asked for N characters now holds N characters

## What changed, in one paragraph

`Element.GetAverageCharPixelWidth` measured the 62-character sample `A..Za..z0..9`, divided by 62 and truncated, and every element that sizes itself from a character count multiplied that one number by its own count. `Graphics.MeasureString` answers `N x advance + overhead` - it adds a fixed layout padding whole and once, however short the string - so dividing by 62 handed a short string 1/62 of the padding it would be drawn with, and the truncation threw away up to a further dot per character. The two are now measured apart, by the new `CharacterWidths` struct in `Element.cs`: it measures `AverageChars` and `AverageChars + AverageChars`, reads the per-character advance off the slope and the overhead off the remainder, and `DotsFor(n)` answers `ceil(n x advance + overhead)`. All six elements that counted characters go through it - `AlignedElement`'s natural and maximum width, the grid column, the tree, the search column and `StaticText`'s wrap width.

## What to validate, and how

**The invariant, which is what the fix is.** For every character count from 1 to 60, the dots the client answers are at least what `Graphics.MeasureString` needs to draw that many digits. `CharacterWidthTest` in `tests/UI.Tests` is that case, over a real `DBGrid` with no server; the second case is the two reported instances - `1999` in a four-character column, `11/29/2026` in a ten-character one.

**What a reviewer should check by eye, because no test can.** Nobody has looked at this on a screen. `35.1-ui-samples-run-applications` saw the defect in `Sample.Rental`'s Year column and the account browse's JoinedOn column; `docs/contributing/running-the-samples.md` carries the procedure for driving the samples, and those two columns are the two things to look at. A grid cell is not reachable through UI Automation (`DBGrid` exposes none), so `WindowsClientSmokeTest` cannot be extended to cover it.

**What the numbers are, if a reviewer wants to re-measure.** At 96 dots per inch in `Control.DefaultFont` (Segoe UI 9 point) the advance is 6.806 and the overhead exactly 4, where the shipped per-character value was 6. `1999` needs 30.6 dots against 29 available before and 32 now; `11/29/2026` needs 66.9 against 60 before and 73 now. At 192 the advance is 13.612 and the overhead 8, and the defect was still there (61.3 needed against 59, and 133.9 against 130) - which is why rounding the divide up is not a fix, verified here by making `DotsFor` answer `n x ceil(advance)` and watching both cases of the new fixture fail. The decomposition is exact rather than a fit: the model reproduces `MeasureString` of three copies of `AverageChars` to the float.

**What is deliberately still true.** A value genuinely wider than its declared width still clips: `Frontend.Width = "5"` with the value `WWWWW` needs 61.7 dots where five average characters are 39. No character-count scheme can promise otherwise and this ticket does not change what happens then - the grid still cuts mid-character rather than eliding. Showing an ellipsis instead is a separate appearance decision for every grid in every application and nobody has asked for it.

**Every form is a little wider.** That is the cost of keeping the promise: at 96 dots per inch a ten-character element grows 13 dots and a thirty-character one 29. A form laid out tightly against the old numbers will reflow. There is no mitigation and none is wanted; it is recorded as a migration note instead.

## Tests

| Test | What it verifies |
|---|---|
| `CharacterWidthTest.TheDotsForACountOfCharactersHoldThatManyDigits` | the whole class in one case: for every count from 1 to 60, `CharacterWidths.DotsFor(n)` is at least what `MeasureString` needs for n digits, both read from the same real `DBGrid`. Verified failing against the shipped divide-and-multiply (measured offscreen: it failed for all 60 counts) and against the rounded-up divide (built and run, failed) |
| `CharacterWidthTest.AYearFitsInFourCharactersAndADateInTen` | the two reported instances, as the values a reader of the original report would look for. The date is formatted invariantly on purpose - a machine whose short-date pattern is `d.M.yyyy` would otherwise have the case asserting about eight characters |

No other test was added. The six call sites are one expression each and the compiler carries them; nothing there is worth a case. No existing test needed re-baselining - nothing in the repository recorded a Frontend element's natural size, re-checked on this diff by running the geometry and document fixtures below.

## What I ran

```
dotnet build Dataphor.slnx
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~CharacterWidthTest|FullyQualifiedName~WindowsFormConstructionTest|FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~NodeTypeRegistrationTest|FullyQualifiedName~CalendarPopupGeometryTest|FullyQualifiedName~DisplayScaleTest|FullyQualifiedName~ScalingBaselineTest"
```

Build clean (0 errors, and no new warning in any changed file); 70 cases passed. `FormDocumentRoundTripTest` and `NodeTypeRegistrationTest` are in that set on purpose: the diff adds a **public** property to the `Grid` and `Search` node classes, and a property BOP decided to publish would start writing a `characterwidths` attribute into every form document saved from the designer. It does not - BOP skips a read-only non-`IList` property - and those two are what say so.

Also run: `python tools/docs-migration-notes/check_notes.py` (277 entries on 22 pages, 0 errors), `python -m unittest discover -s tools/docs-migration-notes` (9 pass), `python tools/docs-size-check/check_size.py` (46 files, 0 over the limit), `python -m unittest discover -s tools/docs-size-check` (9 pass), `python tools/docs-link-check/check_links.py docs` (4,180 links, 0 errors).

## The two corrections this ticket carried, both re-confirmed

- **The font is Segoe UI 9 point**, `Control.DefaultFont` on .NET 10, not Microsoft Sans Serif 8.25. So the Year column's clipping is a regression the port introduced by way of the framework's default-font change, while the date column's is as old as the code. `docs/contributing/node-type-checklist.md` carried the wrong font and the conclusion that followed from it, and is corrected there.
- **The cell padding is not taken out of the column's width.** Read at the site rather than taken on trust: `DBGrid.UpdateHeader` builds each header column at `column.Width + (CellPadding.Width << 1)` and the cell drawing deflates by one padding per side, so the text area is `column.Width` exactly. Nothing in `DBGrid` was touched, and a comment at `GridColumn.GetPixelWidth` now says why no padding is added there.

## Public surface

Every public member the ticket named is kept. `Element.GetAverageCharPixelWidth`, `Grid.AverageCharPixelWidth` and `IWindowsSearch.AverageCharPixelWidth` all still answer, now the rounded-up advance - 7 where the client used to say 6, so an extension that calls one gets a number no smaller than before. New: `CharacterWidths` (a struct with `Measure`, `AverageCharPixelWidth` and `DotsFor`), `Element.GetCharacterWidths`, `Grid.CharacterWidths`, `Search.CharacterWidths` and a protected `TitledElement.CharacterWidths`.

`IWindowsSearch` gains a `CharacterWidths` member **with a default implementation**, so an extension that *implements* that interface still compiles; the default measures the search control on each read, and `Search` overrides it with the pair it measured once. That is the one judgement call worth a second opinion - the alternatives were a bare interface member with a documented break, or having `SearchColumn` measure for itself and leave `Search`'s cached value read by nobody.

## Where the documentation went

- **The forms page was full** (3,988 of 4,000 words), so the three form-designer-save entries were cut onto a new child, `docs/migration-notes/forms-and-the-windows-client/saving-in-the-designer.md`, before this ticket's own entry was added. The cut was made by a script that proves each moved row is carried across byte for byte apart from one declared link rewrite (a relative link one folder deeper, twice), and `check_notes.py` reporting no `changed` finding is the second proof. Parent now 3,238 words, child 1,147.
- **The layout entry** is on `docs/migration-notes/forms-and-the-windows-client.md`, with `width`, `maxwidth` and `Frontend.Width` as its search terms.
- **The extensions entry** is on `docs/migration-notes/extensions-user-interface.md`. **That page is now 3,977 words - 23 short of the cap**, so the next entry it is given has to cut a child first. `tools/docs-migration-notes/README.md` is updated to say so, and now names that page rather than the forms page as the next one to want a child; its record scale, children table and nearest-the-limit figures are re-measured.
- `pages.tsv`, `docs/migration-notes.md`, `docs/README.md` and the page list in the *What will have changed under you* chapter of `docs/migrating-to-4.0.md` are all updated - the last because the child carries a `nothing literal` entry, and that list is the one place such an entry can be left short. Its "seventeen entries on nine pages" was already two stale and is re-measured to nineteen on ten.
- **Three tracked documents stated the old arithmetic as the rule** and are corrected: `docs/architecture/high-resolution.md` (which spelled out `_width * AverageCharPixelWidth`), `docs/architecture/frontend.md` (which also attributed the vertical clipping to it), and the two rows of `docs/contributing/node-type-checklist.md` above.

## Known gaps, honestly

- **No on-screen check.** Measured offscreen at 96 and at 192 dots per inch, and asserted at 96 in the test process, which is pinned resolution-unaware (`WindowsFormsSetUp`). Nobody has opened a sample and looked.
- **The second arm of the original report is not here.** The `statictext` laid out shorter than its font and the trigger caption drawn as *Assign Gri* are measured not to be this arithmetic, and are `fix/bug-static-text-and-trigger-captions-are-cut`. This ticket must not be held open for them.
- **`LookupBase` still computes an average character width that nothing reads.** `Lookup.cs:498` sets a private field behind a `protected AverageCharPixelWidth` property that no code in the assembly reads. It was already like that, it is not one of the ticket's six call sites, and deleting it would remove a protected member an extension could be reading - a migration note of its own. Left as it was; a reviewer may want it filed.
- **`StaticText.SetLabelText` measures per call** rather than holding the pair, because it already has a `Graphics` in hand and is the one site with nothing to cache on - it runs when the text changes, not during layout. Every other site measures once, as its control is activated or initialized.
- **The `// TODO: Localize this!` above `GetAverageCharPixelWidth` is untouched**, as the ticket asked. `AverageChars` is still a Latin alphabet plus digits, so an element whose text is in a script that sample does not represent is still sized against the wrong characters. Unchanged by this ticket and not a new concern.
