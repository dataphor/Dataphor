"""Tests for check_size: one case per behaviour, each against a temporary tree.

Every case points the tool at a temporary folder with --root, so the real
configuration (CHECKED, and each set's limit) is what gets exercised and nothing
is written into docs/.

Run with: python -m unittest discover -s tools/docs-size-check
"""

import contextlib
import io
import os
import shutil
import tempfile
import unittest
from unittest import mock

import check_size


def words(count):
    """A line of `count` whitespace-separated words."""
    return " ".join(["word"] * count)


# One short page per checked set, so that a case about one set does not also
# report the other set's literal path as missing or the other set as empty. A
# case drops a baseline page by giving it None, which is how the missing-path and
# empty-set cases below are written.
BASELINE = {
    "docs/architecture.md": "# Architecture\n",
    "docs/architecture/a.md": "# A\n",
    "docs/migration-notes.md": "# Migration notes\n",
    "docs/migration-notes/a.md": "# A\n",
}


class SizeCheckTest(unittest.TestCase):
    def tree(self, pages=None):
        """A temporary tree holding the baseline pages with `pages` over them."""
        files = dict(BASELINE)
        files.update(pages or {})
        root = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, root, True)
        for relative, text in files.items():
            if text is None:
                continue
            path = os.path.join(root, *relative.split("/"))
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "w", encoding="utf-8", newline="") as stream:
                stream.write(text)
        return root

    def run_main(self, root, *extra):
        """main() against `root`; returns (exit code, printed output)."""
        with contextlib.redirect_stdout(io.StringIO()) as output:
            code = check_size.main(["--root", root] + list(extra))
        return code, output.getvalue()

    def test_page_under_the_limit_passes(self):
        root = self.tree({"docs/architecture/a.md": words(1499) + "\n"})
        code, output = self.run_main(root)
        self.assertEqual(code, 0, output)
        self.assertEqual(output.splitlines(), [
            "architecture pages: 2 files, limit 1500",
            "migration notes: 2 files, limit 4000",
            "4 files checked, 0 over the limit, 0 excepted",
        ])

    def test_page_over_the_limit_fails(self):
        root = self.tree({"docs/architecture/a.md": words(1501) + "\n"})
        code, output = self.run_main(root)
        self.assertEqual(code, 1, output)
        self.assertIn("docs/architecture/a.md: 1501 words (limit 1500: architecture pages)", output)
        self.assertIn("1 over the limit", output)

    def test_each_set_is_measured_against_its_own_limit(self):
        """The reason the tool holds a list of sets rather than one limit.

        The same page length is over the limit in the architecture set and well
        within it in the migration notes', and the finding has to name which
        limit it was measured against or a failure does not say what to fix.
        """
        root = self.tree({
            "docs/architecture/a.md": words(2000) + "\n",
            "docs/migration-notes/a.md": words(2000) + "\n",
        })
        code, output = self.run_main(root)
        self.assertEqual(code, 1, output)
        self.assertIn("docs/architecture/a.md: 2000 words (limit 1500: architecture pages)", output)
        self.assertNotIn("docs/migration-notes/a.md", output)
        self.assertIn("1 over the limit", output)

    def test_limit_overrides_every_set(self):
        """`--limit` is a what-if over the whole gate, not over one set."""
        root = self.tree({
            "docs/architecture/a.md": words(100) + "\n",
            "docs/migration-notes/a.md": words(100) + "\n",
        })
        code, output = self.run_main(root, "--limit", "50")
        self.assertEqual(code, 1, output)
        self.assertIn("docs/architecture/a.md: 100 words (limit 50: architecture pages)", output)
        self.assertIn("docs/migration-notes/a.md: 100 words (limit 50: migration notes)", output)
        self.assertIn("2 over the limit", output)

    def test_fenced_code_is_not_counted(self):
        payload = words(40)
        fenced = (
            "# Title\n"
            "\n"
            "```text\n" + payload + "\n```\n"
            "\n"
            "~~~\n" + payload + "\n"
            "```\n"  # backticks do not close a tilde fence
            + payload + "\n"
            "~~~\n"
            "\n"
            "prose one two\n"
            "\n"
            "```\n"  # unclosed: the rest of the file is code
            + payload + "\n"
        )
        root = self.tree({"docs/architecture/a.md": fenced})
        code, output = self.run_main(root, "--limit", "10")
        self.assertEqual(code, 0, output)

        # The same words outside a fence are prose and break the same limit.
        plain = fenced.replace("```text\n", "").replace("```\n", "").replace("~~~\n", "")
        root = self.tree({"docs/architecture/a.md": plain})
        code, output = self.run_main(root, "--limit", "10")
        self.assertEqual(code, 1, output)
        self.assertIn("docs/architecture/a.md: 165 words (limit 10: architecture pages)", output)

        # A line of backticks whose info string holds a backtick is inline code,
        # not a fence; were it taken for one, the rest of the page would vanish
        # from the count and an oversized page would pass.
        root = self.tree({"docs/architecture/a.md": "``` `x` ```\n" + payload + "\n"})
        code, output = self.run_main(root, "--limit", "10")
        self.assertEqual(code, 1, output)

    def test_a_fence_inside_an_html_comment_is_not_a_fence(self):
        # Comment text is not prose, and a line of backticks inside a comment does
        # not open a code block: taken for one it would swallow the rest of the
        # page and let an oversized page pass the gate.
        commented = "<!--\n```\nnot a fence\n-->\n" + words(1501) + "\n"
        root = self.tree({"docs/architecture/a.md": commented})
        code, output = self.run_main(root)
        self.assertEqual(code, 1, output)
        self.assertIn("docs/architecture/a.md: 1501 words (limit 1500: architecture pages)", output)

    def test_excepted_page_is_reported_but_not_an_error(self):
        root = self.tree({"docs/architecture/a.md": words(1501) + "\n"})
        with mock.patch.dict(check_size.EXCEPTIONS, {"docs/architecture/a.md": "a generated table"}):
            code, output = self.run_main(root)
        self.assertEqual(code, 0, output)
        self.assertIn("docs/architecture/a.md: 1501 words (exception: a generated table)", output)
        self.assertIn("0 over the limit, 1 excepted", output)

    def test_missing_literal_path_is_an_error(self):
        root = self.tree({"docs/architecture.md": None})
        code, output = self.run_main(root)
        self.assertEqual(code, 1, output)
        self.assertIn("docs/architecture.md: missing", output)

    def test_set_matching_no_files_is_an_error(self):
        root = self.tree({"docs/migration-notes.md": None, "docs/migration-notes/a.md": None})
        code, output = self.run_main(root)
        self.assertEqual(code, 1, output)
        self.assertIn("migration notes matched no files", output)


if __name__ == "__main__":
    unittest.main()
