"""Tests for check_paths: one case per behaviour, each against a temporary tree.

Every case builds its fixture in a temporary folder and hands check() the file
listing - and, where the case is about one, the configuration - so that the real
patterns are what gets exercised and nothing touches the tracked tree. The one
case that goes through main() is the one about git failing, which is the path
main() owns.

Run with: python -m unittest discover -s tools/path-hygiene-check
"""

import contextlib
import io
import os
import shutil
import tempfile
import unittest

import check_paths

FILE_MODE = "100644"


class PathCheckTest(unittest.TestCase):
    def tree(self, files):
        """A temporary tree holding `files` (relative path -> text or bytes)."""
        root = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, root, True)
        for relative, content in files.items():
            path = os.path.join(root, *relative.split("/"))
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "wb") as stream:
                stream.write(content if isinstance(content, bytes) else content.encode("utf-8"))
        return root

    def check(self, files, listing=None, **configuration):
        """check() over a temporary tree built from `files`.

        `listing` overrides the (mode, path) entries, which is how the gitlink
        and unreadable-file cases are written; by default every file in the tree
        is listed as a regular file.
        """
        root = self.tree(files)
        if listing is None:
            listing = [(FILE_MODE, relative) for relative in sorted(files)]
        return check_paths.check(root=root, files=listing, **configuration)

    def lines(self, report):
        return [str(finding) for finding in report.findings]

    # -- shape one: network share paths --------------------------------------

    def test_plain_share_path_is_reported(self):
        report = self.check({"a/b.md": "see \\\\bigbox\\builds\\x for the drop\n"})
        self.assertEqual(self.lines(report), ["a/b.md:1: network share path (\\\\bigbox\\b)"])
        self.assertEqual(report.errors, 1)

    def test_share_path_escaped_in_a_string_literal_is_reported(self):
        """The form a hardcoded UNC default inside C# source takes.

        The plain arm cannot see it: its separator rule requires a single
        backslash after the host, and here every separator is doubled.
        """
        report = self.check({"a/B.cs": 'const string Drop = "\\\\\\\\bigbox\\\\builds";\n'})
        self.assertEqual(self.lines(report),
                         ["a/B.cs:1: network share path (\\\\\\\\bigbox\\\\b)"])

    def test_escaped_relative_path_is_not_a_share_path(self):
        """The separator rule, which is what keeps the tree's key paths quiet."""
        report = self.check({"a/B.cs": 'AssemblyKeyFile("..\\\\..\\\\..\\\\Dataphor.snk")\n'})
        self.assertEqual(self.lines(report), [])

    def test_regular_expression_character_class_is_not_a_share_path(self):
        """The two-character host rule, measured against the real line.

        This is the line from the vendored jQuery copies under legacy/ that a
        one-character host would match, host `r` and share `n`: eight of the
        eleven matches the naive pattern found over the tree.
        """
        report = self.check({"legacy/jquery.js": 'rquickExpr = /[^"\\\\\\r\\n]/\n'})
        self.assertEqual(self.lines(report), [])

    def test_placeholder_host_is_not_reported_in_any_letter_case(self):
        report = self.check({
            "docs/a.md": "`\\\\fileserver\\apps` and `\\\\FileServer\\apps`\n",
            "docs/b.md": "`\\\\otherbox\\apps`\n",
        })
        self.assertEqual(self.lines(report),
                         ["docs/b.md:1: network share path (\\\\otherbox\\a)"])

    # -- shape two: drive-letter paths ---------------------------------------

    def test_drive_letter_path_in_a_build_file_is_reported(self):
        report = self.check({"src/x/X.csproj": "  <PublishUrl>D:\\drops\\x\\</PublishUrl>\n"})
        self.assertEqual(self.lines(report),
                         ["src/x/X.csproj:1: absolute path with a drive letter (D:\\)"])

    def test_drive_letter_path_outside_a_build_file_is_not_reported(self):
        """Shape two is build files only: prose and scripts use example paths."""
        same = "the libraries live in C:\\Program Files\\Alphora\\Dataphor\n"
        report = self.check({"a/B.cs": same, "docs/a.md": same, "tools/a.ps1": same})
        self.assertEqual(self.lines(report), [])

    def test_url_in_a_build_file_is_not_reported(self):
        """The single-letter rule. Without it a build file is nothing but matches."""
        report = self.check({"src/x/X.csproj": (
            '<Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003">\n'
            "  <A>https://example.invalid/a</A>\n"
            "  <B>file:///home/a</B>\n"
        )})
        self.assertEqual(self.lines(report), [])

    # -- the scan's scope and its failure modes ------------------------------

    def test_exempt_prefix_suppresses_a_file_that_would_be_reported(self):
        # A second, clean file, so that the exempted one leaving the scan does not
        # make the scan empty, which is a finding of its own.
        files = {"vendored/t/a.targets": "  <A>C:\\tools\\a</A>\n", "a/b.md": "nothing here\n"}
        self.assertEqual(self.lines(self.check(files, exempt_prefixes={})),
                         ["vendored/t/a.targets:1: absolute path with a drive letter (C:\\)"])
        report = self.check(files, exempt_prefixes={"vendored/t": "example paths in a vendored toolset"})
        self.assertEqual(self.lines(report), [])
        self.assertEqual(report.exempt, [("vendored/t", "example paths in a vendored toolset")])
        self.assertEqual(report.files, 1)

    def test_binary_file_is_skipped_and_counted(self):
        report = self.check({
            "art/a.png": b"\x89PNG\r\n\x1a\n\x00\\\\bigbox\\builds\n",
            "a/b.md": "nothing here\n",
        })
        self.assertEqual(self.lines(report), [])
        self.assertEqual((report.files, report.binary), (1, 1))

    def test_tracked_file_that_cannot_be_read_is_an_error(self):
        """A file the gate could not open is a file it did not check."""
        report = self.check({"a/b.md": "nothing here\n"},
                            listing=[(FILE_MODE, "a/b.md"), (FILE_MODE, "a/gone.md")])
        self.assertEqual(self.lines(report), ["a/gone.md: cannot read"])
        self.assertEqual(report.errors, 1)

    def test_gitlink_entry_is_dropped_before_anything_opens_it(self):
        """tess/ is a submodule and a directory on disk.

        Without the mode rule the unreadable-file finding above would fire on it
        and fail the check on every single run.
        """
        report = self.check({"a/b.md": "nothing here\n"},
                            listing=[(FILE_MODE, "a/b.md"), (check_paths.GITLINK_MODE, "tess")])
        self.assertEqual(self.lines(report), [])
        self.assertEqual(report.files, 1)

    def test_scanning_no_text_files_is_an_error(self):
        report = self.check({"art/a.png": b"\x89PNG\x00\x00"})
        self.assertEqual(self.lines(report), ["no text files scanned"])
        self.assertEqual(report.errors, 1)

    def test_crlf_line_numbers_match_what_an_editor_shows(self):
        report = self.check({"a/b.md": "one\r\ntwo\r\nsee \\\\bigbox\\builds\r\n"})
        self.assertEqual(self.lines(report), ["a/b.md:3: network share path (\\\\bigbox\\b)"])

    def test_a_root_that_is_not_a_work_tree_fails_rather_than_passing(self):
        """The one case through main(): git missing or failing is never a clean run."""
        root = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, root, True)
        with contextlib.redirect_stdout(io.StringIO()) as output:
            code = check_paths.main(["--root", root])
        self.assertEqual(code, 1, output.getvalue())
        self.assertIn("git ls-files failed", output.getvalue())
        self.assertNotIn("findings", output.getvalue())


if __name__ == "__main__":
    unittest.main()
