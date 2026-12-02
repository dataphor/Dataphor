description: In the development environment, pressing F1 with a word selected in a script should open the reference page for that word, the way pressing F1 on an operator name used to open its help topic. Today it opens the front page of the documentation and leaves the reader to find the word themselves.
architecture: docs/modernization-plan.md#ws8-documentation
files: src/windows/Dataphoria/Dataphoria.cs, src/windows/Dataphoria/TextEditor/TextEditor.cs, src/windows/Dataphoria/FormDesigner/FormDesigner.cs, src/windows/Dataphoria/Analyzer/Analyzer.cs, docs/reference/system-library/operators/
tradeoffs: It is a convenience on a surface no shipped application depends on, the mapping from a keyword to a page is guesswork wherever the keyword is not an operator name, and a reader who lands on the documentation index is already two clicks from the page - so a maintainer may well decide the index is good enough.
----
# F1 opens the reference page for the word under the cursor

## What exists now

The development environment's F1 collects a *keyword* at every place it is pressed and hands it to `Dataphoria.InvokeHelp(keyword)`. That keyword was meant for a compiled help file's keyword index, which the product no longer has; so `InvokeHelp` now drops the keyword and opens the documentation index (the installed `docs\README.md`, or the project's address on the web when no installed copy is there). That is honest, and it is what `ui-dataphoria-help-points-at-the-docs` settled - but the keyword is still being collected and still being thrown away.

The keywords, by where F1 is pressed:

| Where | The keyword it passes |
|---|---|
| The main window | `Dataphoria` |
| The Dataphor Explorer tree | `Dataphor Explorer` |
| The errors and warnings list | the selected error's numeric code, e.g. `130103`, or `Errors and Warnings` when the selection is not a Dataphor error |
| The query analyzer | `Analyzer` |
| The form designer | the selected palette item's class name, or the type name of the selected tree node or property-grid object - qualified with the node type table's namespace when that table knows it, e.g. `Frontend.Grid` |
| The script editor (D4 text) | the selected text, or the word under the cursor, or the designer's own id when there is no word |

## Why this is worth doing

The documentation now has a page per thing for most of those keywords: 322 pages under `docs/reference/system-library/operators/`, named `System.<Name>.md`, and `docs/reference/error-codes.md` for a code. So the script editor's gesture - put the cursor on `ToString` or select `System.Abs` and press F1 - can land on exactly the right page, which is the gesture people who used the old help file remember. Nothing has to be written for it: the pages exist and the keyword is already in hand.

## What it should do

Pressing F1 with a word that names something the documentation has a page for opens that page. Pressing F1 anywhere else keeps today's behaviour, unchanged, and opens the index. Specifically:

- A word that names a System library operator opens that operator's page, whether the user wrote it bare (`Abs`) or qualified (`System.Abs`).
- An error code opens the error-codes page. Landing the reader on the section for that code's range is better than the top of the page, if that is cheap.
- A form-designer class name opens the Frontend components page or the page for that component, once there is one per component - `docs/reference/frontend-nodes/` currently holds only its `README.md`, so for now the index of that section is the honest target.
- Anything with no page - `Dataphoria`, `Dataphor Explorer`, `Analyzer`, a word that is not a name of anything - opens the documentation index, exactly as today. A wrong page is worse than the index, so a guess that is not a match must not be made.
- All of it has to work for both of the places the documentation can be: the installed `docs\` folder beside `bin\`, and the copy on the web when no installed copy is there. The second means building a URL rather than a file path, and the two have to agree on which page they name.

## Open questions for whoever picks this up

- How the keyword-to-page mapping is held. A directory probe against the installed `docs\reference\...` tree needs nothing checked in but cannot answer for the web case; a small table shipped with the environment answers both but goes stale against the documentation.
- Whether case and the `System.` prefix should be normalised before matching, and whether a D4 keyword (`select`, `create table`) should reach the grammar page.
- Whether the selected-text case should match a multi-word selection at all, or only a single identifier.
