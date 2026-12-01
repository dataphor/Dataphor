description: Fill in the search-words field for the second half of the entries about the D4 language, the catalog and libraries in the list of changes existing applications will notice, and record which page each one belongs on.
prereq: debt-migration-notes-look-for-d4
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migration-notes.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md
difficulty: medium
----
## Scope

The remaining entries of the `## D4, catalog and libraries` section of `docs/migration-notes.md` whose `Look for` cell is still empty - **34 of the section's 69**, the first 35 having been filled by `debt-migration-notes-look-for-d4`.

Scope is defined by state, not by line number: `python tools/docs-migration-notes/check_notes.py` lists the empty cells. The cell format, the `nothing literal - …` form and the declared page set are in `tools/docs-migration-notes/README.md`; read it, and read the cells the previous ticket wrote in this section, so the two halves read as one page when they are moved.

## What this half holds

The tail of the section: statements narrowing a table on the in-memory device, table assignment evaluating its source once, JSON depth and rendering through `System.Internet`, server links and dead remote sessions, transaction isolation reaching a back end, partial commit and the work that follows it, rolled-back changes to device settings, column defaults and constraints, row and transition constraints, session operators, repeated `alter ... alter class` statements, the catalog operators that drop and alter objects, type-check and handler changes reaching an open form, the `.` operator's printed parentheses, stopping a process after `ExecuteAsync`, the value-lifetime changes an application can see (binary and graphic values, lists, copies, by-value parameters), the removed `iRedefine` operators, `DropLibrary`, prepared statements recompiling, tags on created objects and on views, `Script` on a scalar type, the one remaining client type in `Frontend.ClientTypes`, `AttachLibrary` and the readable `System.Error` value.

Expect these to land mostly on `d4-language.md`, `d4-transactions.md` and `d4-values.md`, with `catalog-and-libraries.md` taking the library and client-type entries. The four entries about a change reaching a form that is already open are a judgment call: they are about the *engine telling a client*, and an application would be searched for the D4 handler or type it declares, so they belong with the D4 pages rather than with forms - but say in the handoff if the entries read otherwise once you have them in front of you.

## Edge cases & interactions

- **The value-lifetime entries are the hardest in the record to give search words to.** They describe the engine giving a value back at the right time; an application contains no symbol for that. Most will need the `nothing literal - …` form, and the "how to tell instead" should name the D4 shape that is affected - an operator with a `var` parameter, a `foreach` over a declared variable, a `Binary` or `Graphic` column written through its representation - so a reader can grep their own D4 for the shape rather than for a name.
- **Do not let `nothing literal` become the easy answer.** An entry that names an operator, a type, a tag or an error code has a search word even if its subject is a behaviour change. Check the candidate list before concluding there is nothing.
- **`Frontend.ClientTypes` is a catalog table an application's rebuild scripts may insert into**, and the removed `Web` and `Silverlight` rows are literal values a script would contain. Those row values are search words.
- **Removed operators and classes are search words even though nothing new replaces them** - `iRedefine`, `System.RedefineNode`, `System.RowRedefineNode`, `SQLDevice.SQLRedefineNode`. An application or a rebuild script containing one of these will fail, which is exactly the case this field exists to find.
- **Keep the section's two halves consistent.** If the previous ticket settled a convention - how a class prefix is marked, how an error code is written - follow it rather than inventing a second one.
- **Do not edit any existing cell**, and do not revisit the first half's cells; a disagreement goes in the handoff.
- **Line endings.** CRLF working copy, LF index, no byte-order mark. Check with `git diff --stat`.

## TODO

- Read `tools/docs-migration-notes/README.md` and the `Look for` cells the previous ticket wrote in this section.
- Run `check_notes.py` to list the remaining empty cells, and `look_for_candidates.py` for their candidate tokens.
- Fill the `Look for` cell for every remaining entry of the section, and add a `pages.tsv` line for each.
- Run `check_notes.py` again: no empty cell left in this section, every entry keyed and assigned, and note the per-page word totals. If a page has passed 4,000 words, split it into a parent page beside a folder of its own name and reassign - do not raise the limit.
- Run `python tools/docs-link-check/check_links.py docs` and `python tools/docs-size-check/check_size.py`; both clean and unchanged.
- In the handoff: the count filled, how many used the `nothing literal` form, the page distribution and per-page totals, any page already over the limit, and any entry that fitted none of the declared pages.
