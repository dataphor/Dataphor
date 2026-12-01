description: Fill in the search-words field for the entries about forms and the Windows client in the list of changes existing applications will notice, and record which page each one belongs on. This completes the field for all two hundred and forty-three entries.
prereq: debt-migration-notes-look-for-extensions-rest
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migration-notes.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md
difficulty: medium
----
## Scope

The `## Forms and the Windows client` section of `docs/migration-notes.md`: **37 entries, 5,104 words** (measured 2026-11-30). With this ticket every one of the record's 243 entries has a `Look for` cell and a page assignment, which is what `debt-split-the-migration-notes` needs to run.

Scope is defined by state, not by line number: `python tools/docs-migration-notes/check_notes.py` lists the empty cells, and `look_for_candidates.py` prints each entry's backtick-quoted tokens. Read `tools/docs-migration-notes/README.md` for the cell format, the `nothing literal - …` form and the declared page set, and follow the conventions the earlier tickets in this chain settled.

## What this section holds

The versioned settings folders; form, node-type and library file formats keeping their shapes; the `ClientConfigurationName` alias setting; the order chooser of a derived browse form; the control classes that are now `ToolStripMenuItem` and `ContextMenuStrip`; `BuildContextMenu` widening to protected; context-menu disposal; a `DBFile` subclass in another assembly; opening a held file; script actions compiled by Roslyn and no longer sharing an assembly; the new `ScriptCompiler` class; a `BaseForm` subclass in another assembly; `showlinkaction` opening its URL; `Frame.Filter`'s editor; the removed code-access-security attributes; `WindowsClient.exe` on .NET 10 and its missing configuration file; the in-process alias with network endpoints; the ASP.NET Core shared runtime; the client drawing at the display's real resolution; the tray configuration utility; the instance editor's store-class box; a detail source starting its own application transaction; a form holding a `texteditor` element; `copyaction` and `pasteaction` through the clipboard; a fixed number of dots in a form document; the two control members that answer in the display's dots; the development environment's Help and About items; the development environment drawing at the display's real resolution; the design-time dialogs; its icons, panes and tree indentation; a data-bound tree's indentation; the query analyzer's plan diagram; and the order and key definition editors.

Most belong on `forms-and-the-windows-client.md`. The entries about the control and Frontend classes an extension subclasses go to `extensions-user-interface.md`; the shared-runtime entry is a deployment fact.

## The second-level split this section is expected to need

`forms-and-the-windows-client.md` is the page most likely to pass the 4,000-word limit, and the entries about drawing at the display's real resolution are a coherent block of roughly ten - the client, the development environment, the design-time dialogs, the data-bound tree, the plan diagram, the two control members and a fixed number of dots in a form document. If the page's total passes the limit, split exactly there: `forms-and-the-windows-client.md` keeps the rest and `forms-and-the-windows-client/high-resolution.md` takes that block, which is the parent-beside-a-folder shape `docs/architecture/` already uses. Record the child page in `pages.tsv` and name it in the handoff; do not create it if the parent's total does not need it.

## Edge cases & interactions

- **Form documents are the one artifact in this record that is searched as data, not as source.** The search words for a form entry are what a `.dfd` or `.dfdx` file contains - an element name (`showlinkaction`, `texteditor`, `copyaction`, `pasteaction`, `schedule`), a node property, a metadata tag - not the C# class that implements it. Where an entry is about both, lead with the document spelling and add the class name after it.
- **An entry about a fixed number of dots has no single literal.** The one saying a fixed number of dots in a form document is read as a dot on a 96-dots-per-inch display affects every form that sets a size. Its cell should name the document attributes a form would carry a fixed size in, so a reader can grep their forms for them; if there is no such attribute name, use the `nothing literal` form and say to look for any explicit size in a form document.
- **The `ClientConfigurationName` setting lives in a connection alias, not in a form.** A deployment's alias list contains it. It is still a search word, and the entry goes where its artifact is.
- **Several entries are about the development environment, not about an application.** They affect nobody's application unless they extend Dataphoria. Keep the cells, and assign them to `extensions-user-interface.md` rather than to the forms page, so a reader checking an application is not sent through them.
- **Do not edit any existing cell**; changing a `Change` cell changes its `pages.tsv` key.
- **Line endings.** CRLF working copy, LF index, no byte-order mark. Check with `git diff --stat`.

## TODO

- Read `tools/docs-migration-notes/README.md` and the cells written by the earlier tickets in this chain.
- Run `check_notes.py` to list this section's empty cells, and `look_for_candidates.py` for its candidate tokens.
- Fill the `Look for` cell for every entry in the section, and add a `pages.tsv` line for each.
- Run `check_notes.py` once more over the whole document: **no empty `Look for` cell anywhere, all 243 entries keyed and assigned to a declared page**, and the per-page word totals reported. Split any page over 4,000 words into a parent beside a folder of its own name - `forms-and-the-windows-client/high-resolution.md` is the expected one.
- Run `python tools/docs-link-check/check_links.py docs` and `python tools/docs-size-check/check_size.py`; both clean and unchanged.
- In the handoff: confirmation that all 243 entries are filled and assigned, the final per-page word totals, which pages needed a second level, how many entries use the `nothing literal` form across the whole record, and anything `debt-split-the-migration-notes` should know before it moves the text.
