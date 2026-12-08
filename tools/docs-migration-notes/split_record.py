#!/usr/bin/env python3
"""Split the single-file migration-notes record into one page per artifact kind.

Run once, by `debt-split-the-migration-notes`. It reads the committed record and
`pages.tsv`, writes one page per target under `docs/migration-notes/`, and rewrites
`pages.tsv` without its now-meaningless `section` column. It is kept rather than
thrown away so that the move can be *re-verified*: `--revision` names the revision
to read the record from, so a reviewer can regenerate the pages from the
pre-split commit and diff them against what landed. It has no default, because the
only revision it can read is the one *before* the split: at and after it
`docs/migration-notes.md` is the index rather than the record, and `pages.tsv` has
lost the `section` column this reads.

Two edits are made to an entry's text, and no others:

* **Link depth.** A relative link in an entry was written from `docs/`; from a
  page it needs `../`, and from a child page `../../`. Thirteen entries carry one.
* **Cross-references the split breaks.** An entry that points at another entry by
  position (`the entry below`, `the next section`) or by the record's `##` heading
  (`see *Platform and deployment*`) names nothing a reader can follow once the
  target is on another page, or once the headings are gone. Each such reference is
  rewritten to name its target and to link the page holding it; `REFERENCES` below
  is the whole list, and every one of them must match exactly once or the run
  fails. A positional reference whose target lands on the *same* page is left
  alone: the split preserves record order within a page, so it still points the
  right way, and rewriting it would make this commit a rewrite rather than a move.

Everything else moves byte for byte, which the run proves rather than asserts: the
multiset of the record's rows, each transformed by the two rules above, must equal
the multiset of the rows written out.

Python 3 standard library plus `git` on the path. See README.md in this folder.
"""

import argparse
import io
import re
import subprocess
import sys
from pathlib import Path

import check_notes

RECORD = "docs/migration-notes.md"
PAGES_TSV = "tools/docs-migration-notes/pages.tsv"
PAGE_ROOT = "docs/migration-notes"

# The record's rows are CRLF in the working copy and the new pages must match;
# `.gitattributes` sets no `text` rule for Markdown, so what is written is what
# lands in the index.
NEWLINE = "\r\n"

COLUMNS = "| Status | Change | Look for | What to do |"
SEPARATOR = "|---|---|---|---|"

# ---------------------------------------------------------------------------
# The pages: the heading and the one sentence of scope each carries above its
# table. The order is the order a reader walks an application - D4, catalog and
# libraries, devices, forms, extensions, deployment, tools, build - and it is the
# order of the index's list and of docs/README.md's.

PAGE_TEXT = (
    ("d4-language.md",
     "D4 language",
     "D4 statements, expressions and operator signatures, the D4 class names the shipped libraries register, and the error codes an application's handlers test."),
    ("d4-language/printed-and-scripted-d4.md",
     "Printed and scripted D4",
     "The D4 text the server writes out rather than runs: a stored create script, `ScriptCatalog()` and `Script` output, and the emitter's spelling and tag order."),
    ("d4-language/defaults-checks-and-handlers.md",
     "Defaults, checks and handlers",
     "A column's or a table's default, check and event handler, and what a client outside the server - a form, in practice - is told about them while it is running."),
    ("d4-transactions.md",
     "D4 transactions and rights",
     "Transactions, application transactions, isolation levels, commit and rollback, and rights and object ownership."),
    ("d4-values.md",
     "D4 values",
     "What an application sees of value lifetime: binary and graphic values, lists, rows, cursors and assignment."),
    ("catalog-and-libraries.md",
     "Catalog and libraries",
     "The catalog store, `.d4l` descriptors, registering, attaching, upgrading and dropping libraries, the System library's version, and library assemblies and their dependencies."),
    ("devices-and-connections.md",
     "Devices and connections",
     "The SQL Server, PostgreSQL and ODBC devices and connections, the ones that are parked, and what reaches a back end differently."),
    ("forms-and-the-windows-client.md",
     "Forms and the Windows client",
     "Form documents and node behaviour, script actions, the Windows client's own behaviour, and drawing at the display's real resolution."),
    ("extensions-engine.md",
     "Extensions: the engine",
     "Public engine, compiler and runtime types a custom C# extension builds against."),
    ("extensions-engine/value-ownership.md",
     "Extensions: value ownership",
     "Who owns a value a plan node is handed or hands back: the const-operand rule, stack-slot ownership and scope exit, and list and row elements."),
    ("extensions-catalog.md",
     "Extensions: the catalog",
     "The catalog device session, the store abstraction and schema object identity."),
    ("extensions-client-and-protocol.md",
     "Extensions: protocol and hosting",
     "What a program that *hosts* a server contains: the WCF contracts and service classes, the hosts, and the server-side connection and session surface."),
    ("extensions-client-and-protocol/client-and-provider.md",
     "Extensions: client and provider",
     "What a program that *connects* to a server contains: the client classes and their channels, the keep-alive, the alias list, the native CLI client and the ADO.NET provider."),
    ("extensions-user-interface.md",
     "Extensions: the user interface",
     "The controls, the Frontend client and the development environment's public surface."),
    ("extensions-platform.md",
     "Extensions: assemblies and the platform",
     "Assembly names, versions and strong names, .NET APIs that are gone or throw at run time, and third-party package versions."),
    ("deployment-and-hosting.md",
     "Deployment and hosting",
     "The host executables and the Windows service, instance folders and settings, ports and secured connections."),
    ("command-line-tools.md",
     "Command-line tools",
     "The `dataphor` tool's commands and the five 3.1 executables."),
    ("building-from-source.md",
     "Building from source",
     "The repository layout, the projects and the packages."),
)

PAGE_ORDER = [page for page, _, _ in PAGE_TEXT]

# ---------------------------------------------------------------------------
# The cross-references the split breaks: (expected page, old text, new text).
# The page is asserted, so a reference rewritten to link the wrong page fails the
# run rather than shipping. A link in `new` is written relative to the page's own
# folder, which is why the expected page is part of each entry.

REFERENCES = (
    ("catalog-and-libraries.md",
     "(its own entry below)",
     "(its own entry on [devices-and-connections.md](devices-and-connections.md))"),
    ("catalog-and-libraries.md",
     "are in the device's own entry below and in",
     "are in the device's own entry on [devices-and-connections.md](devices-and-connections.md) and in"),
    ("catalog-and-libraries.md",
     "The PostgreSQL *device* now ships again too - see the entry below.",
     "The PostgreSQL *device* now ships again too - see its entry on [devices-and-connections.md](devices-and-connections.md)."),
    ("deployment-and-hosting.md",
     "fails with error 130103 (see the next section)",
     "fails with error 130103 (its own entry is on [d4-language.md](d4-language.md))"),
    ("extensions-client-and-protocol/client-and-provider.md",
     "All of this mirrors `DATAPHOR_INSTANCE_DIRECTORY` and `InstanceManager.InstanceDirectory` above.",
     "All of this mirrors `DATAPHOR_INSTANCE_DIRECTORY` and `InstanceManager.InstanceDirectory`, whose entry is on [deployment-and-hosting.md](../deployment-and-hosting.md)."),
    ("extensions-platform.md",
     "the engine assembly version, 4.0.0.0 (see *D4, catalog and libraries*)",
     "the engine assembly version, 4.0.0.0 (see the `System` library's own entry on [catalog-and-libraries.md](catalog-and-libraries.md))"),
    ("extensions-client-and-protocol.md",
     "`CustomServiceHost` is gone for good (see *Platform and deployment*, `UseServiceConfiguration`).",
     "`CustomServiceHost` is gone for good (see the `UseServiceConfiguration` entry on [deployment-and-hosting.md](deployment-and-hosting.md))."),
    ("extensions-client-and-protocol.md",
     "(see the secured-connection entries under *Platform and deployment*)",
     "(see the secured-connection entries on [deployment-and-hosting.md](deployment-and-hosting.md) and [client-and-provider.md](extensions-client-and-protocol/client-and-provider.md))"),
    ("extensions-platform.md",
     "the server assembly referenced it too until the row below removed its one user)",
     "the server assembly referenced it too until the removal of the `Alphora.Dataphor.DAE.REST` types, on [extensions-engine.md](extensions-engine.md), took away its one user)"),
    ("extensions-engine.md",
     "evaluate its source twice (see *D4, catalog and libraries*)",
     "evaluate its source twice (see the table-assignment entry on [d4-values.md](d4-values.md))"),
    ("extensions-user-interface.md",
     "the program is resolution-aware now (see *Forms and the Windows client*)",
     "the program is resolution-aware now (see the entries on this page about the development environment's resolution)"),
    ("deployment-and-hosting.md",
     "as their own entry under *Platform and deployment* describes",
     "as their own entry on this page describes"),
    ("forms-and-the-windows-client.md",
     "The development environment draws at the display's real resolution too; the entries below it carry that.",
     "The development environment draws at the display's real resolution too; the entries for that are on [extensions-user-interface.md](extensions-user-interface.md)."),
)

_LINK = re.compile(r"\]\((?!\.\./)(?![a-z][a-z0-9+.-]*:)(?!#)(?!/)([^)]+)\)")
_SEPARATOR_ROW = re.compile(r"^\|(?:\s*:?-{3,}:?\s*\|)+$")


def repo_root():
    return Path(__file__).resolve().parents[2]


def read_at_revision(revision, path):
    """The file's text at `revision`, read as bytes so nothing renormalizes it."""
    raw = subprocess.run(["git", "show", "%s:%s" % (revision, path)], cwd=str(repo_root()),
                         check=True, stdout=subprocess.PIPE).stdout
    return raw.decode("utf-8")


def read_working(path):
    with io.open(str(repo_root().joinpath(*path.split("/"))), encoding="utf-8", newline="") as stream:
        return stream.read()


def data_rows(text):
    """The record's data rows, in order, as raw lines with no terminator."""
    rows = []
    for raw in text.split("\n"):
        row = raw.rstrip("\r")
        if not row.startswith("|") or _SEPARATOR_ROW.match(row) or row.strip() == COLUMNS:
            continue
        rows.append(row)
    return rows


def change_cell(row):
    """The row's Change cell, as check_notes.entry_key hashes it."""
    return check_notes.split_cells(row)[1].strip()


def depth_prefix(page):
    """The `../` prefix a link written from `docs/` needs when read from `page`."""
    return "../" * (page.count("/") + 1)


def rewrite_links(row, page):
    """Repoint the entry's own relative links, which were written from `docs/`."""
    prefix = depth_prefix(page)
    rewritten = []

    def replace(match):
        rewritten.append(match.group(1))
        return "](%s%s)" % (prefix, match.group(1))

    return _LINK.sub(replace, row), rewritten


def build(revision):
    """The text of every page and of pages.tsv, verified against the record."""
    record_text = read_at_revision(revision, RECORD) if revision else read_working(RECORD)
    pages_text = read_at_revision(revision, PAGES_TSV) if revision else read_working(PAGES_TSV)

    assignment = {}
    order = []
    for number, line in enumerate(pages_text.replace("\r\n", "\n").split("\n"), 1):
        line = line.rstrip("\t ")
        if not line or number == 1:
            continue
        fields = line.split("\t")
        if len(fields) != 4:
            raise SystemExit("%s:%d: %d tab-separated fields, expected 4 - section, key, page, first_words. "
                             "Three of them means --revision names a commit at or after the split, which retired the "
                             "section column; pass the commit before it." % (PAGES_TSV, number, len(fields)))
        _, key, page, first_words = fields
        if not page.startswith(PAGE_ROOT + "/"):
            raise SystemExit("%s:%d: %s is not under %s/" % (PAGES_TSV, number, page, PAGE_ROOT))
        assignment[key] = (page[len(PAGE_ROOT) + 1:], first_words)
        order.append(key)

    rows = data_rows(record_text)
    print("%d rows in the record, %d assignments in %s" % (len(rows), len(assignment), PAGES_TSV))

    # The two transforms, row by row, with the destination each row's key names.
    applied = {old: 0 for _, old, _ in REFERENCES}
    links = []
    by_page = {}
    transformed = []
    changed = set()
    changed_by_link = changed_by_reference = 0
    for row in rows:
        key = check_notes.entry_key(change_cell(row))
        if key not in assignment:
            raise SystemExit("no assignment for key %s (%s)" % (key, row[:90]))
        page, _ = assignment[key]
        moved, targets = rewrite_links(row, page)
        if targets:
            changed_by_link += 1
            changed.add(row)
            links.extend((page, target) for target in targets)
        final = moved
        touched = False
        for expected, old, new in REFERENCES:
            if old not in final:
                continue
            if page != expected:
                raise SystemExit("reference %r is on %s, expected %s" % (old[:50], page, expected))
            if final.count(old) != 1:
                raise SystemExit("reference %r occurs %d times in one row" % (old[:50], final.count(old)))
            final = final.replace(old, new)
            applied[old] += 1
            touched = True
        if touched:
            changed_by_reference += 1
            changed.add(row)
        transformed.append(final)
        by_page.setdefault(page, []).append(final)

    missing = [old for old, count in applied.items() if count != 1]
    if missing:
        raise SystemExit("these references did not match exactly once: %s" % "; ".join(repr(m[:60]) for m in missing))

    print("%d of %d rows changed text: %d had a relative link repointed (%d links), %d had a broken cross-reference rewritten"
          % (len(changed), len(rows), changed_by_link, len(links), changed_by_reference))
    for page, target in sorted(links):
        print("    link: %s -> %s%s" % (page, depth_prefix(page), target))

    unknown = sorted(set(by_page) - set(PAGE_ORDER))
    if unknown:
        raise SystemExit("pages.tsv names pages this script has no heading for: %s" % ", ".join(unknown))

    written = {}
    for page in PAGE_ORDER:
        if page not in by_page:
            raise SystemExit("no entry is assigned to %s" % page)
        title, scope = next((t, s) for p, t, s in PAGE_TEXT if p == page)
        body = ["# Migration notes: %s" % title, "", scope, "",
                "Part of the [migration notes](%smigration-notes.md); that page is the index and says how to use these." % depth_prefix(page),
                "", COLUMNS, SEPARATOR]
        body.extend(by_page[page])
        written[page] = NEWLINE.join(body) + NEWLINE

    # The proof: every row of the record, transformed, appears exactly once in the
    # pages, and every row of the pages comes from the record. Counted as a
    # multiset so that a row duplicated onto two pages fails rather than passing
    # a set comparison.
    out_rows = [row for page in PAGE_ORDER for row in data_rows(written[page])]
    if sorted(out_rows) != sorted(transformed):
        raise SystemExit("the rows written out are not the record's rows transformed")
    print("verified: %d rows in, %d rows out, multisets equal" % (len(transformed), len(out_rows)))
    for page in PAGE_ORDER:
        print("    %-52s %3d entries (pages.tsv: %d)"
              % (page, len(by_page[page]), sum(1 for k in order if assignment[k][0] == page)))

    # pages.tsv loses its `section` column: the headings it named are gone, and
    # the page an entry is on is what there now is to check it against. The key
    # and the opening words are taken from the row **as written**, not from the
    # record: an entry whose text the two transforms above touched hashes
    # differently, and a line carrying its old key would read as an edit nobody
    # made. Seventeen entries are in that position.
    lines = ["page\tkey\tfirst_words"]
    for page in PAGE_ORDER:
        for row in by_page[page]:
            change = change_cell(row)
            lines.append("%s/%s\t%s\t%s" % (PAGE_ROOT, page, check_notes.entry_key(change),
                                            check_notes.first_words(change)))
    tsv = NEWLINE.join(lines) + NEWLINE

    return written, tsv


def main(argv=None):
    parser = argparse.ArgumentParser(description="Split the migration-notes record into one page per artifact kind.")
    parser.add_argument("--revision", metavar="REV", required=True,
                        help="read the record and pages.tsv at this revision, which has to be the commit before the split (no default; see this script's docstring). --revision '' reads the working copy, for a worktree checked out there")
    parser.add_argument("--out", metavar="DIR",
                        help="write the pages below DIR instead of the repository (for re-verification)")
    parser.add_argument("--dry-run", action="store_true", help="verify and report, write nothing")
    args = parser.parse_args(argv)

    root = repo_root()
    written, tsv = build(args.revision or None)
    if args.dry_run:
        return 0
    base = Path(args.out) if args.out else root
    for page, text in written.items():
        path = base.joinpath(*(PAGE_ROOT.split("/") + page.split("/")))
        path.parent.mkdir(parents=True, exist_ok=True)
        with io.open(str(path), "w", encoding="utf-8", newline="") as stream:
            stream.write(text)
    tsv_path = base.joinpath(*PAGES_TSV.split("/"))
    # --out writes into an empty folder, where this file's directory does not exist yet.
    tsv_path.parent.mkdir(parents=True, exist_ok=True)
    with io.open(str(tsv_path), "w", encoding="utf-8", newline="") as stream:
        stream.write(tsv)
    print("wrote %d pages and %s" % (len(written), PAGES_TSV))
    return 0


if __name__ == "__main__":
    sys.exit(main())
