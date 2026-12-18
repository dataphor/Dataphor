description: Three links inside the Developer's Guide chapter on the catalog opened the wrong one of two same-named sections - one sent a reader looking for the grant and revoke statements to an overview paragraph, and two "see References" links pointed at the very subsection they sit in - and now open the sections their sentences mean.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/developers-guide/d4-catalog.md
repro: verified
review: skip
----
# What was wrong

`docs/developers-guide/d4-catalog.md` has three heading texts that appear twice - `Security` (an *Objects* subsection, then the chapter section with the `grant`/`revoke`/`revert` syntax), `Metadata` (an *Objects* subsection, then a *Scalar Types* subsection) and `References` (a *Table Variables* subsection, then the chapter section on reference constraints). A Markdown renderer gives the second of each pair a `-1` fragment. Three in-page links used the plain fragment where their sentences meant the second heading:

- "For a complete description of the grant, revoke, and revert statements, see [Security]" reached the *Objects* overview, which has no statement syntax.
- "For a complete description of references, refer to [References]" and "For a complete description of the \<references definition\> production rule, refer to [References]" both sat under the *Table Variables* `References` subsection and linked to it.

# What changed

- Those three links now end `#security-1`, `#references-1` and `#references-1`, reaching `## Security` and `## References`.
- An HTML comment directly above `## Security` records, as an accepted tradeoff, that renaming the duplicated headings was weighed and declined (about 100 links across 40 files rewritten to fix three, and the duplicates come from the original AsciiDoc and are each clear in place), with the revisit condition: a third same-named heading arriving. It is greppable as `NOTE: accepted tradeoff`.
- Nothing else: every other link into the six headings was read against its sentence when the ticket was filed and is right (the 38 operator pages' "Catalog Object Security" and "Catalog Element Security" pairs, the three `#metadata` links from other pages, the native-accessor table's "Metadata Tag Name" header, and the 58 existing `-1` links).

The file kept its state: no byte-order mark, CRLF in the working tree (LF in the index), 2,073 lines with every line ending CRLF after the edit.

# Verification

No test was added: the change is three link fragments and a comment, and a gate that flagged links to a duplicated heading would flag the 38 correct "Catalog Object Security" links as well.

- `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt --index-coverage` - 588 files, 4,452 links, 0 errors. This confirms `#security-1` and `#references-1` resolve in the page.
- `python tools/docs-d4-check/check_quotes.py` - 6 quoted statements, 0 errors (run because the chapter is near the quoted-source blocks; it does not cover this page's links).
- `python tools/path-hygiene-check/check_paths.py` - clean.

No .NET build or test run: the change touches only a Markdown page, which no project compiles and no test reads.

# Known gaps

None for this ticket. The link checker only proves that a fragment exists, not that it is the section the sentence means, so a future same-named heading added between the two of a pair would silently move a `-1` target; the comment above `## Security` is the reminder for whoever adds one.
