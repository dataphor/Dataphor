#!/usr/bin/env python3
"""Check that no tracked file carries a network share path or a machine-local absolute path.

This repository is public, so no tracked file may name an internal server, a
network share or a path on somebody's own machine. Searching for the names
themselves is not an option - writing that list into a tracked file is the very
thing the rule forbids - so this looks for the *shape* of a path that should
never appear, not for any particular organization.

Python 3 standard library only, no network. See README.md in this folder for the
rules and for what to do when the check fails: remove the path, do not add an
exemption.
"""

import argparse
import re
import subprocess
import sys
from pathlib import Path

# ---------------------------------------------------------------------------
# Configuration. Each of these values lives here and nowhere else.

# Shape one - a network share path, looked for in every tracked text file. Two
# arms, because a UNC path reaches a tracked file in two forms: written plainly
# (XML, PowerShell, prose) or escaped inside a C-style string literal.
#
# Every piece of this was arrived at by running it over the whole tree, and the
# reasoning has to stay here, because the obvious simplification of it reports
# eleven matches rather than three:
#
# - The separator after the host must be a *single* backslash (`\\(?!\\)` in the
#   plain arm). That is what separates a real UNC path from a C-style escaped
#   string of relative segments: "..\\..\\..\\Dataphor.snk" has a doubled
#   backslash after every segment, so it does not match.
# - The host must be two characters or more, because a one-character host is what
#   an escape pair looks like: the character class [^"\\\r\n] in the vendored
#   jQuery copies under legacy/ is two backslashes, `r`, a backslash, `n` - host
#   `r`, share `n`. That was 8 of those 11 matches, in 8 files.
#   NOTE: the cost is a stated hole - a share on a single-character machine name
#   is not matched. Widening the host to one character re-admits the jQuery
#   matches and every other regular-expression character class in the tree, which
#   is the worse trade; if it ever has to be matched, exclude those files instead.
# - The escaped arm measured 0 matches over the tree and is the form a hardcoded
#   UNC default inside C# source would take, which the plain arm cannot see.
# - The negative lookahead after the leading pair keeps the plain arm from firing
#   at the front of a `\\\\`-escaped literal, which the escaped arm owns, and
#   from matching `\\/`.
#
# If one of these patterns is changed, re-run it over the whole tree and over
# test_check_paths.py's fixtures before believing the result.
HOST = r"[A-Za-z0-9][A-Za-z0-9._-]+"          # two characters or more
SHARE = r"[^\\/:*?\"<>|\s]"                   # one character Windows allows in a share name
SHARE_PATH_PLAIN = re.compile(r"\\\\(?![\\/])(" + HOST + r")\\(?!\\)" + SHARE)
SHARE_PATH_ESCAPED = re.compile(r"\\\\\\\\(?![\\/])(" + HOST + r")\\\\(?!\\)" + SHARE)

# Shape two - an absolute path rooted at a drive letter, looked for in build
# files only. A *single* letter before the colon is the whole trick: it keeps
# http:, https: and file: out, and those are what a build file is full of (every
# xmlns="http://schemas.microsoft.com/..."). Without the single-letter rule the
# same scan reports hundreds of matches, essentially all of them XML namespace
# declarations.
DRIVE_PATH = re.compile(r"(?<![A-Za-z0-9_])[A-Za-z]:[\\/]")

# The files shape two applies to, compared case-insensitively - which is also how
# `.pubxml.user` is covered, through `.user`. `.pubxml` is here although nothing
# in the tree has one: it is where a publish wizard writes a deployment address
# for a web project, and the incident this tool guards against was that same
# wizard writing ClickOnce PublishUrl and InstallUrl properties straight into a
# .csproj.
#
# NOTE: prose and comments outside build files legitimately use example paths -
# docs/users-guide/command-line-tools.md shows a configuration file holding
# `C:\Program Files\Alphora\Dataphor\Libraries`, and that is right there. Scripts
# are deliberately out of scope for the same reason, although the tracked .ps1,
# .cmd, .bat, .yml and .json files measured clean of drive-letter paths on
# 2026-12-12: a script's help block is prose, and the first documented example
# path in one would be a false positive. Recorded so that widening this set later
# is a decision rather than a re-discovery.
BUILD_SUFFIXES = (
    ".csproj", ".vbproj", ".vcxproj", ".wixproj", ".proj", ".props", ".targets",
    ".sln", ".slnx", ".slnf", ".user", ".pubxml",
    # The installer's WiX sources belong here too: every file in the install image
    # is named by a `Source` attribute in one of them, which is exactly where a
    # hand-edited absolute path would sit. Measured 2026-12-12: the three tracked
    # .wxs files hold no drive-letter path, so this adds coverage, not findings.
    ".wxs", ".wxi",
)

# Host names the project's own documentation uses as a generic example, mapped to
# the reason each is allowed, and compared case-insensitively because Windows
# host names are. This is an allowlist of *placeholders*, which is not what the
# privacy rule forbids: the rule forbids writing down real internal names, and
# these are the project's own invented ones.
# NOTE: this entry is tied to the example that the ClickOnce deployment
# documentation and installer/clickonce/Publish-WindowsClient.ps1 use for a
# deployment address. Changing the example there means changing this.
PLACEHOLDER_HOSTS = {
    "fileserver": "the generic example deployment address in the ClickOnce deployment documentation",
}

# Repository-relative path prefixes excluded from the scan entirely, forward
# slashes, each mapped to the reason it is excluded. Nothing goes in here to make
# a real leak pass: the answer to a finding is to remove the path. The case it was
# expected to need - the generic example paths in the vendored WiX 3.5 targets
# files - is gone, because installer-msi deleted that whole directory.
#
# The one entry is the file that cannot be written any other way. Prose about a
# share path is written with its parts in angle brackets, which the patterns
# cannot match, but a test *of* the patterns has to hold the real shape - so this
# check's own test file is ten findings against itself, and the gate was red on
# the commit that added it. Exempting that one file is what keeps its fixtures
# readable as the literal shapes under test.
# NOTE: the cost is that this is the only tracked file the gate never reads, and
# it is the file most likely to be filled with host-name-shaped examples. Invent
# the names in it; never paste a real one.
EXEMPT_PREFIXES = {
    "tools/path-hygiene-check/test_check_paths.py":
        "this check's own fixtures, which have to hold the shapes it looks for",
}

# A NUL byte in this many leading bytes means the file is binary and is skipped.
# NOTE: that makes a tracked UTF-16 text file invisible to this check, since every
# ASCII character in one carries a NUL byte. No UTF-16 file is tracked today
# (measured 2026-12-12: of 4,395 entries, 4,034 decode as text and all 360
# binaries are images, fonts or documents), so nothing readable is lost; a
# UTF-16 file added later would need this rule extended rather than the gate
# trusted.
BINARY_SNIFF_BYTES = 8192

# The mode `git ls-files -s` gives a gitlink - a submodule entry. These are
# dropped before anything tries to open them: tess/ is exactly such an entry and
# is a directory on disk, so without this rule the unreadable-file finding below
# would fail the check on every single run. Its contents are correctly out of
# scope - they are not this project's files, and git ls-files does not list them.
GITLINK_MODE = "160000"

# ---------------------------------------------------------------------------
# Findings

# Every finding fails the check; there is no reported-but-allowed kind. A path
# the gate could not open is an error for the same reason a scan of nothing is:
# the file was not checked.
ERROR_KINDS = ("share", "drive", "unreadable", "empty")


class Finding:
    def __init__(self, path, line, kind, message):
        self.path, self.line, self.kind, self.message = path, line, kind, message

    @property
    def is_error(self):
        return self.kind in ERROR_KINDS

    def __str__(self):
        if not self.path:
            return self.message
        if self.line is None:
            return "%s: %s" % (self.path, self.message)
        return "%s:%d: %s" % (self.path, self.line, self.message)


class Report:
    def __init__(self):
        self.findings = []
        self.files = 0          # text files scanned
        self.binary = 0         # tracked files skipped as binary
        self.exempt = []        # (prefix, reason) for each prefix that suppressed a file

    @property
    def errors(self):
        return sum(1 for finding in self.findings if finding.is_error)


class GitError(Exception):
    """git could not list the tracked files, so nothing was checked."""


# ---------------------------------------------------------------------------
# The tracked files

def repo_root():
    """The repository root, derived from this script's own path.

    The script is tools/path-hygiene-check/check_paths.py, so the root is two
    folders above its own: the tool runs from any working directory.
    """
    return Path(__file__).resolve().parents[2]


def tracked_files(root):
    """[(mode, repository-relative path)] for every entry `git ls-files` lists.

    The tracked set is exactly the right scope and it is free: it excludes
    artifacts/, every bin/ and obj/, and the contents of the tess submodule.
    Raises GitError rather than returning an empty list, so that a missing git or
    a root that is not a work tree fails the check instead of passing it.
    """
    try:
        completed = subprocess.run(
            ["git", "ls-files", "-s", "-z"],
            cwd=str(root), stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    except OSError as error:
        raise GitError("cannot run git: %s" % error)
    if completed.returncode != 0:
        detail = completed.stderr.decode("utf-8", "replace").strip().splitlines()
        raise GitError("git ls-files failed in %s: %s" % (
            root, detail[-1] if detail else "exit status %d" % completed.returncode))
    entries = []
    for record in completed.stdout.split(b"\0"):
        if not record:
            continue
        # `<mode> SP <object> SP <stage> TAB <path>`, and with -z the path is raw
        # bytes rather than quoted, so surrogateescape round-trips it back to
        # open().
        head, tab, path = record.partition(b"\t")
        if not tab:
            raise GitError("cannot parse git ls-files output: %r" % record[:80])
        entries.append((head.split(b" ")[0].decode("ascii", "replace"),
                        path.decode("utf-8", "surrogateescape")))
    return entries


# ---------------------------------------------------------------------------
# Checking

def _read_bytes_or_none(path):
    try:
        with open(path, "rb") as stream:
            return stream.read()
    except OSError:
        return None


def _is_build_file(shown, build_suffixes):
    lowered = shown.lower()
    return any(lowered.endswith(suffix) for suffix in build_suffixes)


def _exempting_prefix(shown, exempt_prefixes):
    for prefix in exempt_prefixes:
        if shown == prefix or shown.startswith(prefix.rstrip("/") + "/"):
            return prefix
    return None


def scan_text(shown, text, report, build_suffixes, placeholder_hosts):
    """Append a finding for every bad path shape in one decoded text file.

    A finding prints the regular expression's own match rather than the line it
    sits on. The match is bounded at one character of the share name or one
    character past the drive letter, so the output locates the leak without
    reprinting it - and this check's output goes to the log of a public CI run,
    on a commit that already carries the content.
    """
    build = _is_build_file(shown, build_suffixes)
    # splitlines() handles CRLF, which most files here have, and lines are
    # 1-based so a number matches what an editor shows.
    for number, line in enumerate(text.splitlines(), 1):
        for pattern in (SHARE_PATH_PLAIN, SHARE_PATH_ESCAPED):
            for match in pattern.finditer(line):
                if match.group(1).lower() in placeholder_hosts:
                    continue
                report.findings.append(Finding(
                    shown, number, "share", "network share path (%s)" % match.group(0)))
        if not build:
            continue
        for match in DRIVE_PATH.finditer(line):
            report.findings.append(Finding(
                shown, number, "drive",
                "absolute path with a drive letter (%s)" % match.group(0)))


def check(root=None, files=None, build_suffixes=BUILD_SUFFIXES,
          placeholder_hosts=None, exempt_prefixes=None):
    """Check every tracked text file below `root`. Returns a Report.

    `files` is the [(mode, path)] listing to check instead of asking git, which
    is what lets the tests exercise this function against a temporary tree
    without making one a repository.
    """
    root = Path(root) if root is not None else repo_root()
    placeholder_hosts = PLACEHOLDER_HOSTS if placeholder_hosts is None else placeholder_hosts
    exempt_prefixes = EXEMPT_PREFIXES if exempt_prefixes is None else exempt_prefixes
    placeholder_hosts = {host.lower(): reason for host, reason in placeholder_hosts.items()}
    entries = tracked_files(root) if files is None else list(files)
    report = Report()
    exempted = {}
    for mode, shown in entries:
        if mode == GITLINK_MODE:
            continue
        prefix = _exempting_prefix(shown, exempt_prefixes)
        if prefix is not None:
            exempted[prefix] = exempt_prefixes[prefix]
            continue
        data = _read_bytes_or_none(root.joinpath(*shown.split("/")))
        if data is None:
            report.findings.append(Finding(shown, None, "unreadable", "cannot read"))
            continue
        if b"\0" in data[:BINARY_SNIFF_BYTES]:
            report.binary += 1
            continue
        report.files += 1
        # errors="replace" rather than guessing at the encoding of the older
        # ANSI-ish sources: the shapes looked for are pure ASCII, so a
        # replacement character can never hide one.
        text = data.decode("utf-8", "replace")
        scan_text(shown, text, report, build_suffixes, placeholder_hosts)
    if not report.files:
        # A gate that silently inspects nothing is worse than no gate.
        report.findings.append(Finding("", None, "empty", "no text files scanned"))
    report.exempt = sorted(exempted.items())
    report.findings.sort(key=lambda finding: (finding.path, finding.line or 0))
    return report


def main(argv=None):
    parser = argparse.ArgumentParser(
        description="Check that no tracked file carries a network share path or a machine-local absolute path.")
    parser.add_argument("--root", metavar="DIR",
                        help="check the tracked files of DIR instead of this repository")
    args = parser.parse_args(argv)
    if args.root is not None and not Path(args.root).is_dir():
        parser.error("not a directory: %s" % args.root)
    try:
        report = check(root=args.root)
    except GitError as error:
        print(error)
        return 1
    for finding in report.findings:
        print(finding)
    for prefix, reason in report.exempt:
        print("%s: exempt (%s)" % (prefix, reason))
    print("%d files scanned, %d skipped as binary, %d findings" % (
        report.files, report.binary, len(report.findings)))
    return 1 if report.errors else 0


if __name__ == "__main__":
    sys.exit(main())
