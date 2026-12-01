#!/usr/bin/env python3
"""Print the candidate search terms of each entry of one migration-notes page.

Filling an entry's `Look for` cell is curation, not research: the strings an
application would contain are nearly always already quoted in the entry, and an
entry holds a median of six of them. So this prints each entry's backtick-quoted
tokens in the order they appear, for a reader to keep, drop and reorder - rather
than hunting them out of a page of prose by eye. The back-fill it was written for
is finished; what it serves now is the author of a new entry, who has to fill the
cell in the same commit.

It reads only. Nothing here writes to the record.

Python 3 standard library only, no network. It reads the record through
check_notes.py beside it, so that the two tools cannot disagree about where a
cell ends. See README.md in this folder for what belongs in the cell.
"""

import argparse
import re
import sys
from pathlib import Path

from check_notes import LOOK_FOR, PAGE_ROOT, code_spans, find_pages, first_words, parse, read_text, repo_root, unreadable_reason

# Tokens worth offering as candidates come from the Change and What to do cells.
# The Status cell holds only `done` or `planned`.
CANDIDATE_COLUMNS = ("Change", "What to do")

# A token that is prose rather than a string an application contains. These are
# the ones that recur in the record and are never what to grep for: a cell saying
# to look for `done` or for a bare number helps nobody.
_NOT_A_TERM = re.compile(r"^(?:done|planned|yes|no|true|false|null|[0-9.]+)$", re.IGNORECASE)


def candidates(entry):
    """The entry's distinct backtick-quoted tokens, in the order they appear."""
    found = []
    for column in CANDIDATE_COLUMNS:
        cell = entry.cell(column)
        for start, end in code_spans(cell):
            token = cell[start:end].strip().replace("\\|", "|")
            if token and not _NOT_A_TERM.match(token) and token not in found:
                found.append(token)
    return found


def main(argv=None):
    parser = argparse.ArgumentParser(description="Print the candidate search terms of each entry of a migration-notes page.")
    parser.add_argument("page", nargs="?", help="the page to print, or any unique part of its path; omit to list the pages")
    parser.add_argument("--root", metavar="DIR", help="read the pages from DIR instead of the repository root")
    parser.add_argument("--unfilled", action="store_true", help="print only the entries whose %s cell is empty" % LOOK_FOR)
    args = parser.parse_args(argv)
    if args.root is not None and not Path(args.root).is_dir():
        parser.error("not a directory: %s" % args.root)
    root = Path(args.root) if args.root else repo_root()
    paths = find_pages(root)
    if not paths:
        parser.error("%s: no pages" % PAGE_ROOT)
    if not args.page:
        for path in paths:
            entries, _ = parse(read_text(root.joinpath(*path.split("/"))) or "", path)
            print("%s (%d entries, %d to fill)" % (path, len(entries), sum(1 for entry in entries if not entry.filled)))
        return 0
    matched = [path for path in paths if args.page.lower() in path.lower()]
    if len(matched) != 1:
        parser.error("%s matches %d pages: %s" % (args.page, len(matched), ", ".join(matched or paths)))
    page = matched[0]
    page_path = root.joinpath(*page.split("/"))
    text = read_text(page_path)
    if text is None:
        parser.error("%s: %s" % (page, unreadable_reason(page_path)))
    entries, _ = parse(text, page)
    index = 0
    for entry in entries:
        index += 1
        if args.unfilled and entry.filled:
            continue
        print("[%d] %s:%d  %s" % (index, page, entry.line, first_words(entry.change)))
        terms = candidates(entry)
        print("     candidates: %s" % (", ".join("`%s`" % term for term in terms) if terms else "none - this entry needs the 'nothing literal - …' form"))
        if entry.filled:
            print("     %s: %s" % (LOOK_FOR, entry.look_for))
    return 0


if __name__ == "__main__":
    sys.exit(main())
