description: Eight small dialogs the form designer opens now react to the Enter and the Escape key, so a user can accept or cancel them from the keyboard instead of reaching for the mouse. Review the two-line change in each, the test that presses both keys, and the migration-note page that had to be split to make room for the entry.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/DAE.Client.Controls/Design/AdornExpressionDesigner.cs, src/windows/DAE.Client.Controls/Design/Editor.cs, tests/UI.Tests/DialogKeyTest.cs, docs/migration-notes/extensions-user-interface.md, docs/migration-notes/extensions-user-interface/design-time-dialogs.md, tools/docs-migration-notes/pages.tsv, docs/migration-notes.md, docs/README.md, docs/migrating-to-4.0.md
repro: verified
----
# The design-time dialogs with an OK and a Cancel button now answer Enter and Escape

Eight dialogs in `src/windows/DAE.Client.Controls/Design/` each got the same two statements - `AcceptButton = <the OK button>` and `CancelButton = <the Cancel button>` - which is the whole of what Windows Forms reads to decide what the Enter and the Escape key mean. Nothing else about any dialog moved: no geometry, no tab order, no new control, no handler.

## What changed, file by file

- `Design/AdornExpressionDesigner.cs` - `NameValueEdit` (the tag editor) and `MetaDataEditForm` (the metadata editor), both after their `Click` hook-ups, as the fix ticket described. `NameValueEdit`'s pair sits immediately before `ResumeLayout(false)`; `MetaDataEditForm`'s sits after the last `Click` hook-up and before the `_metaData = tempValue` block, because that block is between the hook-ups and that form's `ResumeLayout`.
- `Design/Editor.cs` - the six dialogs with an OK/Cancel pair: `AdornColumnExpressionEdit` (internal), `ConstraintEdit`, `OrderColumnDefinitionEdit`, `OrderDefinitionEdit`, `KeyColumnDefinitionEdit` and `KeyDefinitionEdit`. In each, the pair is between that form's own `AutoScaleDimensions` and `ClientSize` lines, which is where `MultiLineEditForm` and `PasswordEdit` already have theirs.
- `AbstractCollectionBrowse` with its four browse subclasses, and `DefaultDefinitionEditForm`, are untouched on purpose - no button of theirs carries a `DialogResult` at all, so there is nothing for the two properties to name. The fixture's remarks and the migration-note entry both say so, so this is a recorded decision rather than an omission.

Line endings, indentation and the absence of a byte-order mark are unchanged in both source files: the edits were applied by a script working on bytes, and reverting the inserted lines reproduced the files at `HEAD` byte for byte (that is how the reproduction below was measured).

## The test, and what it verifies

`tests/UI.Tests/DialogKeyTest.cs` - one new fixture, 16 cases (eight dialogs x two keys), about 2 seconds.

| Case | What it verifies |
|---|---|
| `EnterAcceptsTheDialog(<dialog>)`, eight cases | Pressing Enter on the shown dialog is handled and leaves `DialogResult` at `OK` - that is, Enter does what clicking OK does, validation included |
| `EscapeCancelsTheDialog(<dialog>)`, eight cases | Pressing Escape on the shown dialog is handled and leaves `DialogResult` at `Cancel` |

It asserts behaviour rather than the two properties: each case shows the form offscreen, hands the **focused control** a `WM_KEYDOWN` through `Control.PreProcessMessage` - the path a message loop takes - and reads the dialog's own result back. Going through the focused control is what also shows that a single-line text box does not swallow either key, which is the thing a reader is most likely to doubt.

**It is a real reproduction, measured.** With the sixteen two-line insertions removed and the solution rebuilt, all 16 cases fail, each reporting the key as *not handled at all* with the result still at `None` - the exact symptom the fix ticket measured. The failure messages also name the focused control per dialog, which is how the table below was read off: `TextBox` for five of the eight, `ListView` for `OrderDefinitionEdit` and `KeyDefinitionEdit`, `RadioButton` for `MetaDataEditForm`.

Four mechanics are in the fixture's remarks because each cost a measurement: the form has to be **shown** (`Button.PerformClick` does nothing while the button cannot be selected, so a form with only a window handle reports the key as handled and leaves the result at `None`); not with `ShowDialog`, which would block the test thread; each OK and Cancel handler calls `Close()`, which on a form shown this way **disposes** it, so the result is read immediately and the clean-up is guarded with `if (!form.IsDisposed)` rather than a `using`; and each dialog is constructed over a value its own `OnClosing` validation accepts, because Enter reaches that validation exactly as a click on OK does.

The fixture carries the `NOTE:` the fix ticket asked for - that the case list is hand-maintained, and that the generalising move if it goes stale is a construction-driven sweep in the style of `ControlConstruction`, not a longer list.

`DialogCase`, the per-case record, is `public` rather than `private`: it is a test method's parameter type, and C# refuses a parameter type less accessible than the method. A comment at the declaration says so, so nobody tidies it back.

## Tests run

Build: `dotnet build Dataphor.slnx` - succeeded, no new warnings.

Targeted set, as the project's fix/implement rule asks, run once after the final build:

```
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~DialogKeyTest|FullyQualifiedName~MetaDataEditFormTest|FullyQualifiedName~ControlConstructionTest|FullyQualifiedName~CollectionBrowseListTest|FullyQualifiedName~ScalingBaselineTest"
```

23 passed, 0 failed, about 2 seconds. Those four existing fixtures are the ones that construct or read the two files this ticket changes; `ScalingBaselineTest` matters most of the four, because the `Editor.cs` insertions sit between each form's scaling lines and its `ClientSize` line, and that fixture is what holds every one of those forms to setting its mode before its dimensions and stating its client size.

Documentation gates, all clean: `python tools/docs-migration-notes/check_notes.py` (333 entries on 31 pages, 0 errors), `python tools/docs-size-check/check_size.py` (59 files, 0 over the limit), `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` (4,279 links, 0 errors) and `python tools/path-hygiene-check/check_paths.py` (0 findings).

No regression set was run here - that is review's ring, per the project's stage rule. Nothing in this diff touches the build or test infrastructure, the lexer, the parser or the compiler, so the part commands are not called for.

## The migration note, and the page split it needed

The entry is **not** on `docs/migration-notes/extensions-user-interface.md`, which was measured at 3,889 words against the 4,000-word cap - no room for an entry of normal length. So the page was split by the documented method first, exactly as the fix ticket planned it:

- A new child, `docs/migration-notes/extensions-user-interface/design-time-dialogs.md`, took the three entries about the design-time dialogs a property grid opens - *The order and key definition editors open again*, *The four collection browse dialogs show what they are listing*, and the `MetaDataEditForm` tag-list-columns entry - and this ticket's new entry went on it with them.
- The three moved rows are **byte-identical** to what the parent held, so their `pages.tsv` keys are unchanged; none of the three contained a link, so no link needed repointing for the child's depth and no row needed re-keying.
- `tools/docs-migration-notes/pages.tsv`: the three lines moved to one block in the child's own order, beside the parent's other children's blocks, with the new entry's line (key `724c1fec1339`) after them. The file's one pre-existing bare-line-feed line is untouched.
- The child is linked from `docs/migration-notes.md` and from `docs/README.md`, where both of the parent's other children are listed.
- `docs/migrating-to-4.0.md` said this page has "two sub-pages" and named them in two places; both were updated, and the new child is described there for the reader of that guide's extension step.

Measured after the split: parent 3,385 words, child 907. Both well under the cap.

The entry's `Look for` cell names four form types - `` `NameValueEdit` ``, `` `MetaDataEditForm` ``, `` `ConstraintEdit` ``, `` `KeyDefinitionEdit` `` - which is that page's norm, and the reader it serves is a custom C# extension deriving from one of the eight. No application, form document or deployment can notice the change.

## For a reviewer: what to check, and what to try

- **The one judgement in this ticket is still the widening.** The fix ticket named two dialogs; all eight got the change, because it is one site, one mechanism, one two-line edit, and a test over eight costs what a test over two costs. If a maintainer wants it back to the tag editor and the metadata editor, that is dropping six two-line edits and twelve cases from the fixture - nothing else in the work changes, the migration note's wording aside.
- **Enter now reaches the `Editor.cs` dialogs' `OnClosing` validation.** Six of them throw a `DesignException` for a missing column name, expression or constraint name whenever the result is `OK`, and the keystroke reaches that path the same way a click does - which is what an accept button is for, and is why every case in the fixture is built over a value that validation accepts. Worth a reviewer's eye: with an *empty* required field, Enter now raises the same dialog-blocking exception a click on OK has always raised. That is the pre-existing behaviour of those dialogs, newly reachable from the keyboard, not something this change introduces.
- **By hand, in the development environment** (`artifacts/layout/debug/bin/Dataphoria.exe`): open a derived form in the form designer, pick a grid or a source, and from the property grid open the tag editor, the metadata editor and the order, key and constraint editors. In each: type something, press Enter, and check it is accepted with the value kept; reopen, press Escape, and check it closes with nothing kept. The browse dialogs (orders, keys, constraints, adorn columns) and the default-definition dialog should still close only by their title-bar close box - that is the deliberate gap.
- **Not driven by hand.** The dialogs were exercised only through the test, which presses the key down the same `ProcessDialogKey` path the modal message loop takes but is not a person pressing Enter in the running environment with real focus and a real modal loop. That by-hand pass is the bullet above.
- **One visual consequence is stated from the framework's documented behaviour rather than measured**: assigning `AcceptButton` gives the OK button the default-button border. It is what designating an accept button means in Windows Forms, and the migration note says it; nobody has looked at a screenshot of these eight dialogs since.

## A stale tripwire met along the way, parked not fixed

`tools/docs-migration-notes/README.md` carries a `NOTE:` saying a parent page does not list its own children, and that this holds "while a parent has one or two children"; if a parent grows a third, "give each parent a line listing its children". This ticket gives `extensions-user-interface.md` its third child - **but the condition had already tripped before this ticket**: measured 2026-12-13, `d4-language.md` has four children and `devices-and-connections.md` has five. So the tripwire is stale rather than newly tripped, and acting on it means editing seven parent pages, which is outside this ticket. Left where it is, for a reviewer or the gardener to weigh: the record's readers do arrive from the two indexes, both of which list every child, so nothing is unreachable today.

## Not in this ticket

- The browse dialogs and `DefaultDefinitionEditForm` answering Escape. They have no cancel button to name, and giving them one means deciding what cancelling an already-applied edit means - a design change. Recorded in the fixture's remarks and in the migration-note entry.
