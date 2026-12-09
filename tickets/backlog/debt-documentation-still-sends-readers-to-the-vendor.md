description: Three places in the written documentation still tell the reader to visit, or download a kit from, the website of the company that used to sell the product. The company is gone, so each is an instruction a reader cannot follow.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/developers-guide/devices.md, docs/users-guide/tutorial-movie-rental.md, tools/editor-support/bbedit/README.md
severity: cosmetic
likelihood: normal-use
tradeoffs: These are three sentences in long documents that still read as a historical record of a product that had a vendor, and a maintainer may reasonably prefer leaving them as period detail over writing replacements that promise something the project does not yet have.
----
# Three documents still send the reader to the vendor's website

WS8's objective is documentation "complete, with working links". These three are links that resolve to a host which answers nothing - measured 2026-12-08, the name resolves and the host redirects to a secure address whose handshake fails with no certificate at all.

| Where | What it says |
|---|---|
| `docs/developers-guide/devices.md`, two sentences around line 33 | Tells the reader to check the vendor's website for the latest list of available devices, and to get the *Dataphor Device Development Kit* from it. |
| `docs/users-guide/tutorial-movie-rental.md`, line 72 | Sends the reader to a page on the vendor's site to download the *Dataphor Storage Device Developer's Kit*. |
| `tools/editor-support/bbedit/README.md`, line 50 | A copyright line and the vendor's address under it, in the attribution footer of a file contributed to the project. |

## Why this is a decision and not an edit

Two of the three do not merely *link* somewhere - they promise the reader a thing to download. A development kit for writing custom storage devices is not something this project has today, so the replacement sentence has to say what a reader should do instead: read the devices chapter and the source of a shipped device, open an issue, or be told plainly that the kit is not available. Deleting the sentence and leaving the reader with nothing is also an answer, and may be the right one - but it should be chosen rather than fallen into.

The third is different in kind: an attribution footer is a record of who wrote a contributed file and when. The project left the equivalent line in the development environment's About box alone for that reason, as a question about a copyright notice rather than about a link. Decide the same way here, or deliberately differently.

## Note for whoever picks this up

The repository's own link checker will not find these and will not notice if more appear: `tools/docs-link-check/check_links.py` counts an external link and never fetches it (it reported 18 external links over `docs/` on 2026-12-08). The source-side guard that does exist, `RetiredDomainTest` in `tests/UI.Tests`, scans only the product's C# and deliberately leaves prose alone. So this set was found by grep and the next one will be too.

`tickets/backlog/feat-tool-vscode-d4-syntax` names the same BBEdit file, but for the grammar inside it rather than its footer; the two do not collide.

`tickets/implement/bug-reference-prose-names-unshipped-devices` edits other sentences on two of the same pages - the *Available Devices* list and the connectivity table on `docs/developers-guide/devices.md`, and the device list in the paragraph immediately after line 72 of `docs/users-guide/tutorial-movie-rental.md`. That ticket says explicitly to leave the vendor-website sentences this ticket owns untouched, so both sets of lines should still be where this ticket describes them. Re-read the two pages before working this one: the line numbers above were measured on 2026-12-08 and that ticket moves text around them.
