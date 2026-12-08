description: A data grid column asked to be a given number of characters wide came out narrower than that many characters of its own text, so four-digit years and ten-character dates lost their last character; the measurement now adds the fixed padding that drawing a string carries, so the characters asked for fit.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/Element.cs, src/windows/Frontend.Client.Windows/BaseElement.cs, src/windows/Frontend.Client.Windows/Grid.cs, src/windows/Frontend.Client.Windows/Search.cs, src/windows/Frontend.Client.Windows/StaticElement.cs, src/windows/Frontend.Client.Windows/Tree.cs, src/windows/Frontend.Client.Windows/Lookup.cs, src/windows/Frontend.Client.Windows/WindowsInterfaces.cs, tests/UI.Tests/CharacterWidthTest.cs, docs/migration-notes/forms-and-the-windows-client.md, docs/migration-notes/forms-and-the-windows-client/saving-in-the-designer.md, docs/migration-notes/extensions-user-interface.md, docs/architecture/frontend.md, docs/architecture/high-resolution.md, docs/contributing/node-type-checklist.md, docs/contributing/running-the-samples.md
repro: verified
----
# A column asked for N characters now holds N characters

## What landed

`Element.GetAverageCharPixelWidth` measured the 62-character sample `A..Za..z0..9`, divided by 62 and truncated, and every element that sized itself from a character count multiplied that one number by its own count. `Graphics.MeasureString` answers `N x advance + overhead` - it adds a fixed layout padding whole and once, however short the string - so dividing by 62 handed a short string 1/62 of the padding it would be drawn with, and the truncation threw away up to a further dot per character.

The two are now measured apart, by the new `CharacterWidths` struct in `Element.cs`: it measures `AverageChars` and `AverageChars + AverageChars`, reads the per-character advance off the slope and the overhead off the remainder, and `DotsFor(n)` answers `ceil(n x advance + overhead)`. All six elements that counted characters go through it - `AlignedElement`'s natural and maximum width, the grid column, the tree, the search column and `StaticText`'s wrap width. Every public member the ticket named is kept and answers the rounded-up advance, so an extension that calls one gets a number no smaller than before; `IWindowsSearch` gains its new member with a default implementation so that an out-of-tree implementation still compiles. Implement commit: `ticket(implement): bug-grid-column-clips-its-last-character`.

The cost, recorded as a migration note rather than mitigated: every element sized in characters is a little wider, 13 dots for a ten-character element and 29 for a thirty-character one at 96 dots per inch, so a form laid out tightly against the old numbers reflows.

## Review findings

### Checked and sound

**The arithmetic, re-measured independently rather than taken from the handoff.** Measured 2026-12-08 under this host's own GDI+ (Microsoft Sans Serif 8.25 point, so the absolute figures are not the client's Segoe UI ones): advance 6.5638, overhead 3.6666, and the decomposition predicts `MeasureString` of three copies of the sample at 1224.5375 against a measured 1224.537 - exact, as the implementer claimed. Two things the two-point slope could have been poisoned by, both ruled out: `MeasureString(string, Font)` does **not** wrap the 124- and 186-character strings the measurement and the check use (a wrap would have flattened the slope), and the model does not under-predict at any length a form could declare - `DotsFor(n)` was checked against `MeasureString` of n digits at n up to 500, not just the 60 the new fixture walks.

**The engine that measures is the engine that draws**, which is the way this fix could have been subtly wrong. `DBGrid` draws cell text with `Graphics.DrawString` and measures with `Graphics.MeasureString`, the same pair `CharacterWidths.Measure` uses, so the overhead the model adds is overhead the drawing really spends. (It is *not* the pair a native edit control uses, which is one of the reasons the new ticket below needs a reproduction pass rather than a patch.)

**The cell-padding claim, read at the site rather than trusted.** `DBGrid.UpdateHeader` builds each header column at `column.Width + (_cellPadding.Width << 1)`, and both `PaintHeaderCell` and the cell paint deflate by one `CellPadding.Width` per side, so the drawn text area is `column.Width` exactly and `GridColumn.GetPixelWidth` is right to add no padding. The comment the implementer left there says so correctly.

**No form document can gain a `characterwidths` attribute.** Followed into `BOP/Serializer.GetPublishMethod`: a read-only property that is not a constructor source returns `PublishMethod.None` on both branches a struct-typed member can take, and `Grid.CharacterWidths` carries `[Publish(PublishMethod.None)]` explicitly besides. `FormDocumentRoundTripTest` and `NodeTypeRegistrationTest` pass, which is what the implementer put them in the set for.

**No new failure mode from the struct's zero value.** A `CharacterWidths` that has not been measured answers 0 from `DotsFor`, which is exactly what `_width * 0` answered before, at the same points in the activation order - the field is assigned where the old `int` was in all five classes.

**Every call site converted.** Grepped the Windows client for any remaining character-count multiplication (`* _width`, `_width *`, `* Width`): none left. The one surviving per-character measurement is `LookupBase`'s, which nothing reads (below).

**The documentation reflects the new reality, and its figures are exact.** Re-measured with the project's own counter rather than trusting the quoted numbers: `extensions-user-interface.md` 3,977 words, `forms-and-the-windows-client.md` 3,238, the new `saving-in-the-designer.md` child 1,147, and 19 `nothing literal` cells over 10 pages - every figure the ticket, `tools/docs-migration-notes/README.md` and `docs/migrating-to-4.0.md` state. The three documents that had stated the old arithmetic as the rule are corrected, and both `node-type-checklist.md` rows now say what is true.

### Fixed in this pass

- **A stale comment the diff left behind.** `StaticElement.cs` still told the reader that `SetLabelText` "multiplies it by the font's average character width" - the exact sentence this ticket corrected in three other documents and in `BaseElement.cs`. Rewritten to name `CharacterWidths.DotsFor` and what it is used for there (the width the text wraps at).
- **The by-hand check the ticket owes was not written where the by-hand pass will read it.** The handoff says the Year and JoinedOn columns are the two things to look at and that `docs/contributing/running-the-samples.md` carries the procedure, but that page's list of what to look for was never given them - and this project's convention is to add a fixed defect to that list with the "and so a sighting now is a new finding" wording (the calendar popup and the status-bar hint line are both on it that way). Added, with the note that this one wants checking at 100 % as well, the shortfall having been there at every scaling.

### Filed

**`fix/bug-an-elements-width-leaves-no-room-for-its-border`** - a real defect, reachable now, at a site this ticket did not look at. `AlignedElement.GetControlNaturalWidth` answers `DotsFor(_width)` and `TitledElement.InternalLayout` ends in `Control.Bounds = bounds`, so a number computed for the *text* becomes the control's **outer** width - and every bordered control in the client library defaults to `BorderStyle.Fixed3D`, 2 dots a side. Measured 2026-12-08 offscreen: a `TextBox` given `DotsFor(4)` has 26 dots of client area where four digits need 28.9, and `DotsFor(10)` gives 66 against 66.7. Thirty characters escape only because digits bank enough slack to cover the border, so whether a width clips depends on the value's own glyphs. The client already does this correctly one class away - `SearchColumn.PixelWidth` adds `DisplayScale.Dots(BorderWidth)` for "the border and button the search box puts around its text" - which is what makes the aligned element the site that forgot.

Filed rather than fixed here for two reasons. It is a different root cause from this ticket's (who owns the gap between a control's bounds and the area it draws in, not what a character count is worth), and the measurement above compares a client width against GDI+ while a text box is drawn by the native edit control through GDI, so what a user actually sees in each wrapped control has to be established before the number is changed. The ticket carries that, the chrome that varies by control, and the generalized case worth having over the `AlignedElement` node types - which is the rung above a point fix, and is the half of this class nothing pins today.

### Tripwires parked at the site

- `Tree.cs` - the tree's natural **height** adds the control's *horizontal* chrome (`Control.Width - clientSize.Width`), not its vertical. The same number today, a tree view's border being as thick across as it is down; a `NOTE:` at the site says what the term wants if that ever stops being true.
- `Lookup.cs` - `LookupBase` measures an average character width that nothing in the assembly reads, behind a `protected` property an extension could. Left exactly as it was: deleting a protected member buys nothing a user can see and costs a migration note. A `NOTE:` now says it is unread and that anything which ever reads it wants `CharacterWidths` instead, so the next reviewer does not re-derive this. The implementer suggested filing it; it is below the filing bar - no anchor beyond general hygiene, and no behaviour depends on it.

### Considered and deliberately not changed

- **`GetControlMinWidth` answers one advance (7 dots) rather than `DotsFor(1)` (11).** The last place a character count becomes dots without going through `DotsFor`. Deliberate, and the site comment says so; it is a layout *floor*, reached only when a container squeezes an element below its natural size, where clipping is already the contract. Changing it would move the minimum of every aligned element with no test to say what that should be. Folded into the new ticket as one of the three widths to settle together instead.
- **The `IWindowsSearch` default interface member**, which the implementer flagged as the one judgement call wanting a second opinion. It stands. The alternative - a bare interface member - breaks every out-of-tree implementation at compile time, for a member the client's own `Search` overrides anyway; the default's per-read measurement therefore never runs in this repository, and a compat shim that costs nothing in-tree is the right trade against a documented break.
- **The two new test cases, both kept.** `AYearFitsInFourCharactersAndADateInTen` is close to the 1..60 loop at n=4 and n=10, which is the kind of restatement a review cuts - kept because the project's rule is that a bug fix owes its reproduction, and because its glyphs (`/`, `1`, `9`) are not the loop's `0`. No case was added: the defect found above is at another site and is filed with the generalized case it wants, which is worth more than a third case here.
- **`CharacterWidths` is not declared a `readonly struct`** though its fields are readonly. No `readonly struct` exists anywhere in `src/`, so leaving it matches the codebase, and adding the modifier later is not a breaking change.
- **The `<doc/>` remarks on the three `Width` interface members** ("the width is approximate and based on the average character width of the current font") were read and left: still accurate after the fix, and those strings are the Frontend node reference's own published text.

### Nothing found in these categories, and why

- **No correctness defect in the diff itself.** Every one of the six converted sites is one expression whose old and new forms were compared by hand, the new type's two members were re-derived from first principles above, and the degenerate cases (zero characters, an unmeasured struct, a negative width) all answer what they answered before.
- **No resource or cleanup finding.** `GetCharacterWidths` disposes the `Graphics` it creates, `Measure` creates none, and the one site that measures per call (`StaticText.SetLabelText`) was already holding a `Graphics` in a `try`/`finally` and still is.
- **No regression.** `tests/UI.Tests` passes whole, including the three recorded geometry lists that would move if any element's size had changed where it should not have.

## What is still owed, unchanged by this review

**Nobody has seen this on a screen.** Measured offscreen at 96 and 192 dots per inch and asserted at 96 in a resolution-unaware test process. `35.1-ui-samples-run-applications` saw the defect in `Sample.Rental`'s Year column and the account browse's JoinedOn column, and those two columns are now on the list in `docs/contributing/running-the-samples.md`. A grid cell is not reachable through UI Automation, so `WindowsClientSmokeTest` cannot be extended to cover it.

**The second arm of the original report is elsewhere.** The `statictext` laid out shorter than its font and the trigger caption drawn as *Assign Gri* were measured not to be this arithmetic and are `fix/bug-static-text-and-trigger-captions-are-cut`.

**The `// TODO: Localize this!` above `GetAverageCharPixelWidth` stands.** `AverageChars` is still a Latin alphabet plus digits, so an element whose text is in a script that sample does not represent is sized against the wrong characters. Unchanged by this ticket and not a new concern.

## What was run

```
dotnet build Dataphor.slnx
dotnet test tests/UI.Tests --no-build
python tools/docs-migration-notes/check_notes.py
python tools/docs-size-check/check_size.py
python tools/docs-link-check/check_links.py docs
```

Build 0 errors, no warning in any changed file. `tests/UI.Tests` 253 passed, 0 failed, 40 s - the one-ring-wider set for a diff that is entirely in `Frontend.Client.Windows` and this project, run once. After the review's own edits (comments and one documentation page) the build was repeated and the four fixtures covering the touched files re-run: 63 passed. Documentation tools: 277 entries on 22 pages 0 errors, 46 files 0 over the limit, 4,180 links 0 errors.
