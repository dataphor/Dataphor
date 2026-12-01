#!/usr/bin/env python3
"""Print the candidate search terms of each entry of one migration-notes section.

Filling an entry's `Look for` cell is curation, not research: the strings an
application would contain are nearly always already quoted in the entry, and an
entry holds a median of six of them. So this prints each entry's backtick-quoted
tokens in the order they appear, for a reader to keep, drop and reorder - rather
than leaving each ticket to hunt them out of 14,000 words of prose by eye.

It reads only. Nothing here writes to the record.

Python 3 standard library only, no network. It reads the record through
check_notes.py beside it, so that the two tools cannot disagree about where a
cell ends. See README.md in this folder for what belongs in the cell.
"""

import argparse
import re
import sys
from pathlib import Path

from check_notes import LOOK_FOR, RECORD, code_spans, first_words, parse, read_text, repo_root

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


def section_names(entries):
    names = []
    for entry in entries:
        if entry.section not in names:
            names.append(entry.section)
    return names


def main(argv=None):
    parser = argparse.ArgumentParser(description="Print the candidate search terms of each entry of a migration-notes section.")
    parser.add_argument("section", nargs="?", help="the ## heading to print, or any unique part of it; omit to list the sections")
    parser.add_argument("--root", metavar="DIR", help="read the record from DIR instead of the repository root")
    parser.add_argument("--unfilled", action="store_true", help="print only the entries whose %s cell is still empty" % LOOK_FOR)
    args = parser.parse_args(argv)
    if args.root is not None and not Path(args.root).is_dir():
        parser.error("not a directory: %s" % args.root)
    root = Path(args.root) if args.root else repo_root()
    text = read_text(root.joinpath(*RECORD.split("/")))
    if text is None:
        parser.error("cannot read %s as UTF-8" % RECORD)
    entries, _ = parse(text, RECORD)
    names = section_names(entries)
    if not args.section:
        for name in names:
            of_section = [entry for entry in entries if entry.section == name]
            print("%s (%d entries, %d to fill)" % (name, len(of_section), sum(1 for entry in of_section if not entry.filled)))
        return 0
    matched = [name for name in names if args.section.lower() in name.lower()]
    if len(matched) != 1:
        parser.error("%s matches %d sections: %s" % (args.section, len(matched), ", ".join(matched or names)))
    index = 0
    for entry in entries:
        if entry.section != matched[0]:
            continue
        index += 1
        if args.unfilled and entry.filled:
            continue
        print("[%d] %s:%d  %s" % (index, RECORD, entry.line, first_words(entry.change)))
        terms = candidates(entry)
        print("     candidates: %s" % (", ".join("`%s`" % term for term in terms) if terms else "none - this entry needs the 'nothing literal - …' form"))
        if entry.filled:
            print("     %s: %s" % (LOOK_FOR, entry.look_for))
    return 0


if __name__ == "__main__":
    sys.exit(main())
