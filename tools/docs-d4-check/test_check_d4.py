"""Tests for check_d4: the rule by which a written class name resolves, and the gate's own guards.

Run with: python -m unittest discover -s tools/docs-d4-check
"""

import contextlib
import io
import os
import shutil
import tempfile
import unittest

import check_d4


# What the engine's class list holds for these tests: two names sharing a suffix, so that an
# ambiguous reference has something to be ambiguous between.
REGISTERED = [
    "System.MemoryDevice",
    "MSSQLDevice.MSSQLDevice",
    "PGSQLDevice.SharedNode",
    "MSSQLDevice.SharedNode",
]


def names_in(markdown):
    """The class names check_d4 reads out of one document's D4 blocks."""
    return [name for _line, name in check_d4.class_names(markdown)]


def block(*lines):
    return "```d4\n%s\n```\n" % "\n".join(lines)


class ResolutionTest(unittest.TestCase):
    def setUp(self):
        self.index = check_d4.ClassIndex(REGISTERED)

    def test_an_unqualified_name_resolves_to_the_registered_name_it_is_a_suffix_of(self):
        # `class "MSSQLDevice"` is what docs/reference/libraries/SQLDevice.md writes, and a running
        # engine resolves it: the name index holds each registered name under every suffix of
        # itself that begins at a qualifier boundary.
        self.assertEqual(["MSSQLDevice.MSSQLDevice"], self.index.matches("MSSQLDevice"))

    def test_a_rooted_name_matches_the_whole_registered_name_and_nothing_else(self):
        self.assertEqual(["System.MemoryDevice"], self.index.matches(".System.MemoryDevice"))
        self.assertEqual([], self.index.matches(".MemoryDevice"))

    def test_a_name_no_registered_class_ends_with_matches_nothing(self):
        self.assertEqual([], self.index.matches(
            "Alphora.Dataphor.DAE.Device.Memory.MemoryDevice,Alphora.Dataphor.DAE"))

    def test_a_suffix_two_registered_classes_share_is_ambiguous_rather_than_resolved(self):
        self.assertEqual(
            ["MSSQLDevice.SharedNode", "PGSQLDevice.SharedNode"],
            sorted(self.index.matches("SharedNode")))

    def test_the_comparison_is_case_sensitive(self):
        # Verified against a running engine: `class "system.memorydevice"` fails with
        # *Class alias "system.memorydevice" not found*, the index being a plain dictionary.
        self.assertEqual([], self.index.matches("system.memorydevice"))


class ExtractionTest(unittest.TestCase):
    def test_only_a_d4_block_is_read(self):
        prose = 'A page may write `class "Bogus"` in prose or in another language\'s block.\n'
        self.assertEqual([], names_in(prose))
        self.assertEqual([], names_in('```text\nclass "Bogus"\n```\n'))
        self.assertEqual(["System.MemoryDevice"], names_in(block('class "System.MemoryDevice"')))

    def test_the_reported_line_is_the_class_names_own_line(self):
        # A finding sends a reader to a line, and on a long page the line the fence opens on is not the
        # line to send them to: the prototype behind this tool reported that one and cost a reader
        # minutes. Carriage returns are in the document because half the tree has them, and the line
        # numbers are the file's either way.
        page = ('Prose.\r\n\r\n```d4\r\n'
                'create device Sales\r\n    class "MSSQLDevice.MSSQLDevice";\r\n```\r\n')
        self.assertEqual([(5, "MSSQLDevice.MSSQLDevice")], check_d4.class_names(page))

    def test_an_unclosed_fence_runs_to_the_end_of_the_file(self):
        # A D4 block nobody closed is still an example, so its names are checked; and a D4 fence
        # inside an unclosed block of another kind is part of that block and not an example.
        self.assertEqual(["Bogus"], names_in('```d4\nclass "Bogus"\n'))
        self.assertEqual([], names_in('```\nstill inside\n```d4\nclass "Bogus"\n'))


class ClassListTest(unittest.TestCase):
    def test_an_empty_inventory_is_exit_2_and_never_a_pass(self):
        # The worst failure this design could have is an inventory that came back short: every
        # example in the tree would be reported as a defect. One that came back *empty* would be
        # worse still - the check would pass by checking nothing - so it is a usage error.
        folder = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, folder, True)
        os.makedirs(os.path.join(folder, "docs"))
        empty = os.path.join(folder, "empty.txt")
        with open(empty, "w", encoding="utf-8") as stream:
            stream.write("# a header and nothing else\n")
        with contextlib.redirect_stderr(io.StringIO()) as stderr:
            with self.assertRaises(SystemExit) as raised:
                check_d4.main([os.path.join(folder, "docs"), "--classes", empty])
        self.assertEqual(2, raised.exception.code)
        self.assertIn("names no class", stderr.getvalue())


if __name__ == "__main__":
    unittest.main()
