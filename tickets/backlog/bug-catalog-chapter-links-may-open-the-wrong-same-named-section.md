description: The Developer's Guide chapter on the catalog has two sections each called "Security", "Metadata" and "References", and links into it by those names always open the first one, so some of them may take a reader to the wrong section.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/developers-guide/d4-catalog.md, docs/reference/system-library/operators/
repro: static
severity: cosmetic
likelihood: normal-use
tradeoffs: Every link already resolves and the gates pass; the ones sampled look right, so this may be an hour of reading that changes few or no links.
----
# What is wrong

`docs/developers-guide/d4-catalog.md` has three heading texts that appear twice (measured 2026-12-18 with `grep -nE '^#+ (Security|References|Metadata)\s*$' docs/developers-guide/d4-catalog.md`):

- `### Security` (line 98, under the catalog-objects overview) and `## Security` (line 208, the full chapter section)
- `### Metadata` (line 117) and `### Metadata` (line 694)
- `#### References` (line 907) and `## References` (line 1261)

A Markdown renderer gives the first of each pair the plain fragment (`#security`) and the second a suffixed one (`#security-1`). The conversion out of AsciiDoc produced the fragments mechanically, so a link written as `#security` reaches the first heading whether or not the original pointed at the second.

Counts, measured 2026-12-18:

- links from other pages to an unsuffixed one of these fragments: 41 (`grep -rnoE 'd4-catalog\.md#(security|references|metadata)\)' docs | wc -l`)
- links within the page itself: 4 (`grep -noE '\]\(#(security|references|metadata)\)' docs/developers-guide/d4-catalog.md | wc -l`)
- links already to a `-1` fragment: 58 (`grep -rnoE 'd4-catalog\.md#(security|references|metadata)-1\)' docs | wc -l`)

A pruned conversion ticket recorded 23 such links; the 45 above is the current measurement by the commands given, and it includes links that may well be right. A sample of eight: all are the operator pages' "Catalog Object Security" link to `#security`, which reads as meant for the catalog-objects subsection it reaches.

# What is wanted

Each of the 45 links reaches the section its sentence or label means. For each one, read the label and the sentence around it, and if it means the second heading, change the fragment to the `-1` form. The old AsciiDoc (`git show 9496c736^:Documentation/...`) is the authority where it named an explicit anchor.

Worth weighing while there: whether the class should be closed instead, by giving the six headings distinct texts (for example "Catalog Object Security"), which would make every fragment unambiguous. That changes headings readers see and every link to them, so it is a choice to make, not a default.

The rendering of this defect was found during the review of `bug-the-guides-still-carry-damage-from-their-conversion`, whose fix stage set it aside as reading work.
