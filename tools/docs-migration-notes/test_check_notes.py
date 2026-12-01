"""Tests for check_notes: the things here that branch and can go wrong quietly.

Everything else in the tool reads a file and prints it, and is checked by running
it over the real record. These are not: a row's cell count is read through an
escape rule that two rows of the record shipped on the wrong side of, an entry's
identity is a hash whose whole purpose is to notice an edit that a positional key
would have swallowed, and the page totals have to agree with the word count of
the gate that will measure those pages. The last three cases are the review
pass's own findings, kept as their reproductions.

Each case points the tool at a temporary folder with --root, so the real
configuration (the declared pages, the limit) is what gets exercised and nothing
is written into docs/.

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


def record(*rows):
    return "# Migration notes\n\n## A section\n\n" + HEADER + "".join(rows)


def row(change, look_for="", what="do something"):
    return "| done | %s | %s | %s |\n" % (change, look_for, what)


def pages(*lines):
    return "section\tkey\tpage\tfirst_words\n" + "".join(line + "\n" for line in lines)


class CheckNotesTest(unittest.TestCase):
    def tree(self, files):
        root = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, root, True)
        for relative, text in files.items():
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

        This is the rule the whole column rests on: the insertion point for the
        new cell is counted in unescaped pipes, so a row read the other way would
        have had its `Look for` cell inserted in the middle of another cell.
        """
        escaped = "A switch `--logging on\\|off` and a pipe `a \\| b`"
        self.assertEqual(len(check_notes.split_cells(row(escaped).strip())), 4)
        code, output = self.run_main({
            check_notes.RECORD: record(row(escaped)),
            check_notes.PAGES_TSV: pages(),
        })
        self.assertEqual(code, 0, output)
        self.assertIn("1 entries, 0 filled, 1 to fill, 0 errors", output)

    def test_a_bare_pipe_in_a_code_span_grows_the_row_a_cell_and_is_an_error(self):
        """The defect two entries of the record shipped with.

        GitHub splits the row before it parses the code span, so the row renders
        with an extra column. Both halves have to be reported: the pipe, which is
        the cause, and the cell count, which is what a reader sees.
        """
        bare = "A switch `--logging on|off`"
        self.assertEqual(len(check_notes.split_cells(row(bare).strip())), 5)
        code, output = self.run_main({
            check_notes.RECORD: record(row(bare)),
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
        difference between a two-second fix and an entry that silently loses the
        page it was assigned.
        """
        changed = "The engine moved, and then this sentence was edited"
        code, output = self.run_main({
            check_notes.RECORD: record(row(changed, look_for="`DAE.csproj`")),
            check_notes.PAGES_TSV: pages("A section\tdeadbeef0000\tdocs/migration-notes/d4-language.md\t%s"
                                         % check_notes.first_words(changed)),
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
            check_notes.RECORD: record(row("Same text twice", look_for="`X`"), row("Same text twice", look_for="`X`")),
            check_notes.PAGES_TSV: pages("A section\t%s\tdocs/migration-notes/d4-language.md\tSame text twice"
                                         % check_notes.entry_key("Same text twice")),
        })
        self.assertEqual(code, 1, output)
        self.assertIn("Change cell is identical to the entry at line", output)

    # -- what the page totals have to agree with -----------------------------

    def test_an_entry_is_counted_the_way_the_size_check_counts_its_line(self):
        """The page totals predict a gate that counts the row's pipes as words.

        check_size.py measures the pages once the split lands, and to `wc -w` -
        which is its rule - the pipes of `| a | b |` are words. Counting the
        cells alone understates every entry by the row's five pipes, so a page
        measured at the limit would land over it.
        """
        line = row("A change of four words", look_for="`X`", what="do something").strip()
        entries, findings = check_notes.parse(record(row("A change of four words", look_for="`X`")))
        self.assertEqual(findings, [])
        self.assertEqual(entries[0].words, len(line.split()))

    # -- the section filter --------------------------------------------------

    def test_a_section_name_matching_nothing_is_an_error_not_an_empty_report(self):
        """A mistyped --section reads exactly like a section with no work left."""
        code, output = self.run_main({
            check_notes.RECORD: record(row("An entry", look_for="`X`")),
            check_notes.PAGES_TSV: pages(),
        }, "--section", "A sectoin")
        self.assertEqual(code, 1, output)
        self.assertIn("no section named 'A sectoin'", output)

    def test_an_assignment_for_an_entry_that_is_gone_is_reported_as_stray(self):
        code, output = self.run_main({
            check_notes.RECORD: record(row("An entry that stayed", look_for="`Thing`")),
            check_notes.PAGES_TSV: pages("A section\tdeadbeef0000\tdocs/migration-notes/d4-language.md\tsomething else entirely"),
        })
        self.assertEqual(code, 1, output)
        self.assertIn("matches no entry of the record", output)


if __name__ == "__main__":
    unittest.main()
