"""Tests for check_notes: the things here that branch and can go wrong quietly.

Everything else in the tool reads a file and prints it, and is checked by running
it over the real record. These are not: a row's cell count is read through an
escape rule that two rows of the record shipped on the wrong side of, an entry's
identity is a hash whose whole purpose is to notice an edit that a positional key
would have swallowed, and a page nothing links to is the one way a page drops out
of a reader's pass over an application without the link check seeing it.

Each case points the tool at a temporary folder with --root, so the real
configuration (the declared pages, the column names) is what gets exercised and
nothing is written into docs/.

Run with: python -m unittest discover -s tools/docs-migration-notes
"""

import contextlib
import io
import os
import shutil
import tempfile
import unittest

import check_notes

HEADER = "| Status | Change | Look for | What to do |\n|---|---|---|---|\n"

PAGE = "docs/migration-notes/d4-language.md"
LINK = "- [D4 language](migration-notes/d4-language.md)\n"


def page(*rows):
    return "# Migration notes: D4 language\n\nWhat this page covers.\n\n" + HEADER + "".join(rows)


def row(change, look_for="`Thing`", what="do something"):
    return "| done | %s | %s | %s |\n" % (change, look_for, what)


def pages(*lines):
    return "page\tkey\tfirst_words\n" + "".join(line + "\n" for line in lines)


def assignment(change, page_path=PAGE, key=None):
    """A pages.tsv line for `change`, by default with the key it really hashes to."""
    return "%s\t%s\t%s" % (page_path, key or check_notes.entry_key(change), check_notes.first_words(change))


class CheckNotesTest(unittest.TestCase):
    def tree(self, files):
        """A temporary tree: the index, the documentation index, `files` over them.

        Both indexes have to link every page or each case would also report the
        page it is about as unreachable.
        """
        seeded = {check_notes.INDEX: "# Migration notes\n\n" + LINK, check_notes.README: "# Docs\n\n" + LINK}
        seeded.update(files)
        root = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, root, True)
        for relative, text in seeded.items():
            if text is None:
                continue
            path = os.path.join(root, *relative.split("/"))
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "w", encoding="utf-8", newline="") as stream:
                stream.write(text)
        return root

    def run_main(self, files, *extra):
        """main() against a temporary tree; returns (exit code, printed output)."""
        root = self.tree(files)
        with contextlib.redirect_stdout(io.StringIO()) as output:
            code = check_notes.main(["--root", root] + list(extra))
        return code, output.getvalue()

    # -- the escape rule -----------------------------------------------------

    def test_escaped_pipes_are_content_and_the_row_is_four_cells(self):
        """`\\|` inside a code span is content, in a row that holds two of them.

        This is the rule the whole `Look for` column rests on: cells are counted
        in unescaped pipes, so a row read the other way would have its cells
        misread and its search terms taken from the middle of another cell.
        """
        escaped = "A switch `--logging on\\|off` and a pipe `a \\| b`"
        self.assertEqual(len(check_notes.split_cells(row(escaped).strip())), 4)
        code, output = self.run_main({
            PAGE: page(row(escaped)),
            check_notes.PAGES_TSV: pages(assignment(escaped)),
        })
        self.assertEqual(code, 0, output)
        self.assertIn("1 entries on 1 pages, 0 errors", output)

    def test_a_bare_pipe_in_a_code_span_grows_the_row_a_cell_and_is_an_error(self):
        """The defect two entries of the record shipped with.

        GitHub splits the row before it parses the code span, so the row renders
        with an extra column. Both halves have to be reported: the pipe, which is
        the cause, and the cell count, which is what a reader sees.
        """
        bare = "A switch `--logging on|off`"
        self.assertEqual(len(check_notes.split_cells(row(bare).strip())), 5)
        code, output = self.run_main({
            PAGE: page(row(bare)),
            check_notes.PAGES_TSV: pages(),
        })
        self.assertEqual(code, 1, output)
        self.assertIn("bare pipe inside a code span", output)
        self.assertIn("row has 5 cells, its table's header has 4", output)

    # -- the entry key -------------------------------------------------------

    def test_an_edited_entry_is_reported_as_changed_not_dropped(self):
        """An assignment made for text that has since been edited must say so.

        The key is the hash of the Change cell, so an edit orphans the
        assignment. Reporting it as *changed* - and naming the new key - is the
        difference between a two-second fix and an entry whose line silently
        answers for text nobody wrote. The split itself landed in this state
        until the seventeen entries whose text it rewrote were re-keyed.
        """
        changed = "The engine moved, and then this sentence was edited"
        code, output = self.run_main({
            PAGE: page(row(changed)),
            check_notes.PAGES_TSV: pages(assignment(changed, key="deadbeef0000")),
        })
        self.assertEqual(code, 1, output)
        self.assertIn("entry text has changed under key deadbeef0000", output)
        self.assertIn("it is now %s" % check_notes.entry_key(changed), output)

    def test_an_entry_whose_change_text_is_a_duplicate_is_reported(self):
        """Identical Change text hashes alike, so one assignment answers for both.

        Without this the second entry's missing page assignment is satisfied by
        the first entry's line and goes unreported - the one way an entry can
        lose its page silently.
        """
        code, output = self.run_main({
            PAGE: page(row("Same text twice"), row("Same text twice")),
            check_notes.PAGES_TSV: pages(assignment("Same text twice")),
        })
        self.assertEqual(code, 1, output)
        self.assertIn("Change cell is identical to the entry at", output)

    def test_an_assignment_for_an_entry_that_is_gone_is_reported_as_stray(self):
        code, output = self.run_main({
            PAGE: page(row("An entry that stayed")),
            check_notes.PAGES_TSV: pages("%s\tdeadbeef0000\tsomething else entirely" % PAGE),
        })
        self.assertEqual(code, 1, output)
        self.assertIn("matches no entry of the record", output)

    def test_an_entry_assigned_to_another_page_is_reported(self):
        """The invariant the `page` column exists for after the split.

        An entry moved from the page its line names - by hand, or by an append
        put under the wrong heading - is what makes a `Look for` grep of one page
        miss a change that affects the artifact that page is named for.
        """
        change = "An entry that moved"
        code, output = self.run_main({
            PAGE: page(row(change)),
            check_notes.PAGES_TSV: pages(assignment(change, page_path="docs/migration-notes/d4-values.md")),
        })
        self.assertEqual(code, 1, output)
        self.assertIn("is on docs/migration-notes/d4-language.md, not docs/migration-notes/d4-values.md", output)

    # -- what a landing entry has to carry -----------------------------------

    def test_an_entry_with_no_look_for_cell_is_an_error(self):
        """The back-fill is finished, so an empty cell is a rule that was skipped.

        It was a report while the back-fill ran and each ticket used the list as
        its work queue. Now an entry with no search terms is an entry a pass over
        an application cannot find, which is the whole point of the column.
        """
        code, output = self.run_main({
            PAGE: page(row("An entry with nothing to search for", look_for="")),
            check_notes.PAGES_TSV: pages(),
        })
        self.assertEqual(code, 1, output)
        self.assertIn("empty Look for cell", output)

    # -- reachability --------------------------------------------------------

    def test_a_page_no_index_links_is_an_error(self):
        """The one failure the link check cannot see.

        It reports a link that points at nothing; a page that nothing points at
        is reported by nothing, and a reader picking pages off the index never
        learns it exists.
        """
        change = "An entry on a page nothing links to"
        code, output = self.run_main({
            PAGE: page(row(change)),
            check_notes.PAGES_TSV: pages(assignment(change)),
            check_notes.INDEX: "# Migration notes\n\nNo links at all.\n",
            check_notes.README: "# Docs\n\nNo links at all.\n",
        })
        self.assertEqual(code, 1, output)
        self.assertIn("no link to it from docs/migration-notes.md", output)
        self.assertIn("no link to it from docs/README.md", output)

    def test_a_table_row_on_the_index_is_an_error(self):
        """An entry appended to the index is an entry no page holds."""
        code, output = self.run_main({
            PAGE: page(row("A real entry")),
            check_notes.PAGES_TSV: pages(assignment("A real entry")),
            check_notes.INDEX: "# Migration notes\n\n" + LINK + "\n" + HEADER + row("An entry in the wrong place"),
        })
        self.assertEqual(code, 1, output)
        self.assertIn("the index holds a table row", output)


if __name__ == "__main__":
    unittest.main()
