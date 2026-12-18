description: Three links inside the Developer's Guide chapter on the catalog open the wrong one of two same-named sections - one sends a reader looking for the grant and revoke statements to an overview paragraph, and two "see References" links point at the very subsection they sit in - so their targets need correcting.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/developers-guide/d4-catalog.md
repro: verified
review: skip
----
# What is wrong

`docs/developers-guide/d4-catalog.md` has three heading texts that appear twice: `### Security` (line 98, under *Objects*) and `## Security` (line 208, the chapter section with the `grant`/`revoke`/`revert` syntax); `### Metadata` (line 117, under *Objects*) and `### Metadata` (line 694, under *Scalar Types*); `#### References` (line 907, under *Table Variables*) and `## References` (line 1261, the chapter section on reference constraints). A Markdown renderer gives the first of each pair the plain fragment and the second a `-1` suffix.

Every link into those six headings was read against its label and the sentence around it (measured 2026-12-18 with `grep -rhoE '\[[^]]*\]\([^)]*d4-catalog\.md#(security|references|metadata)(-1)?\)' docs` plus the in-page `](#…)` links). Three are wrong, all inside the chapter itself:

- line 70: "For a complete description of the grant, revoke, and revert statements, see [Security](#security)" - reaches the *Objects* overview, which has no statement syntax. It means `## Security`: change to `(#security-1)`.
- line 909: "For a complete description of references, refer to [References](#references)" - sits under `#### References` and links to itself. It means `## References`: change to `(#references-1)`.
- line 933: "For a complete description of the \<references definition\> production rule, refer to [References](#references)" - same: change to `(#references-1)`. The `<references definition>` production is in `## References`.

The original AsciiDoc (`git show 9496c736^:Documentation/DevelopersGuide/D4Catalog.adoc`, lines 103, 1391 and 1418) wrote all three as `<<Security, …>>` / `<<References, …>>`, which matched none of the explicit ids (`D4LGCatalogElements-Security`, `D4LGCatalogElements-References`, …), so the source is no authority here and the sentences decide.

Everything else is right and stays as it is:

- the 38 operator pages' `[Catalog Object Security](…#security)` reach the *Objects* rights table they name; their `[Catalog Element Security](…#security-1)` beside it reaches the chapter section.
- `#metadata` from `docs/reference/tags.md` ("Tags in DDL statements"), `docs/users-guide/tutorial-movie-rental.md` ("For more information about metadata") and `System.ObjectMetaData.md` (listed after "Objects") all mean the general *Objects* subsection.
- in-page line 547, the native-accessor table's "Metadata Tag Name" column header, links `#metadata`; the general subsection, which explains tags, serves it at least as well as the scalar-type `<metadata>` clause, so it is left.
- the 58 links already ending `-1` (keyword links in `d4-lexical-elements.md`, the operator pages' "Catalog Element Security", the tutorial's "References") all mean the chapter sections they reach.

# Renaming the headings - weighed and declined

Giving the six headings distinct texts (say "Catalog Object Security") would make every fragment unambiguous, but it changes six headings readers see and rewrites about 100 links across 40 files to fix three, and the duplicated headings were in the original AsciiDoc and are each clear in place. Declined. Record it at the site so it is not re-filed: put one HTML comment directly above the `## Security` heading at line 208:

`<!-- NOTE: accepted tradeoff - "Security", "Metadata" and "References" each head two sections in this chapter; a link to the second one needs the "-1" fragment (#security-1, #metadata-1, #references-1). Distinct heading texts were weighed and declined on 2026-12-18 as churn across ~100 links; revisit if a third same-named heading arrives. -->`

Preserve the file's line endings and byte-order-mark state (check them before editing).

# Tests

No new test: this is three link fragments in a document. A gate that flags links to a duplicated heading would flag the 38 correct "Catalog Object Security" links too, so there is no class check worth adding. The documentation link checker is the verification.

# TODO

- Change line 70's `](#security)` to `](#security-1)`, and lines 909 and 933's `](#references)` to `](#references-1)`, in `docs/developers-guide/d4-catalog.md`.
- Add the accepted-tradeoff HTML comment above `## Security` (line 208).
- Run `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt --index-coverage` and confirm it passes.
