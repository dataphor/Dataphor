description: Review the new automated check that stops network share paths and personal machine paths from being committed into this public repository.
architecture: docs/modernization-plan.md#ws12-repository-hygiene
files: tools/path-hygiene-check/check_paths.py, tools/path-hygiene-check/test_check_paths.py, tools/path-hygiene-check/README.md, .github/workflows/hygiene.yml, AGENTS.md, docs/modernization-plan.md
difficulty: easy
----
## What landed

A standard-library Python 3 guard, `tools/path-hygiene-check/check_paths.py` (327 lines), modelled on `tools/docs-size-check/check_size.py`: a Configuration block holding every tunable value, a `Finding`/`Report` pair, `check(root, files, build_suffixes, placeholder_hosts, exempt_prefixes)` taking its configuration as parameters so the tests exercise the real patterns against a temporary tree, and `main()` with `--root` returning 0 clean, 1 on a finding and 2 on a bad argument.

It scans the **tracked** files, from `git ls-files -s -z` in the root, dropping mode-`160000` gitlink entries (the `tess` submodule) before anything tries to open them. A NUL byte in the first 8 KiB means binary and the file is skipped and counted; everything else is decoded as UTF-8 with `errors="replace"`. A tracked file that cannot be opened, a run that scanned zero text files, and any failure of `git ls-files` are each errors — the check never reports clean in those cases.

Two shapes, both exactly the patterns the implement ticket specified, copied rather than rewritten:

- A **network share path** in every tracked text file, in a plain arm and a C-escaped arm. The host must be two characters or more and the separator after it a single backslash in the plain arm; both rules are what hold the tree at 3 matches rather than 11, and the reasoning for each is a comment at the pattern.
- An **absolute path rooted at a drive letter** in build files only (`.csproj`, `.vbproj`, `.vcxproj`, `.wixproj`, `.proj`, `.props`, `.targets`, `.sln`, `.slnx`, `.slnf`, `.user`, `.pubxml`, case-insensitive). A single letter before the colon is what keeps `http:`, `https:` and `file:` out.

Exemptions: `PLACEHOLDER_HOSTS` holds the one invented host name the ClickOnce deployment documentation and `installer/clickonce/Publish-WindowsClient.ps1` use for their example deployment address, compared case-insensitively. `EXEMPT_PREFIXES` is empty and carries the comment saying it is meant to stay empty.

`.github/workflows/hygiene.yml` (new, named `Hygiene`) runs the check and its tests on `ubuntu-latest` with a read-only token, pinned `actions/checkout` SHA matching the other workflows, per-workflow-and-ref concurrency with `cancel-in-progress`, and **no path filter**, with the comment saying why the absent filter is the point and that it must not be added.

Documentation: `tools/path-hygiene-check/README.md`; the `tools/` layout row and a new bullet under *Rules that are easy to break* in `AGENTS.md`; and in WS12 of `docs/modernization-plan.md` a work-item row for this ticket plus the two in-place corrections to the `hygiene-scrub-inherited-identifiers` row (its "no tracked text file now contains a UNC path" claim had gone stale when the ClickOnce deployment work added three example addresses, and "needs no exemption at all" was half right — the drive-letter arm needs none, the share-path arm needs the one placeholder host).

No migration note and no release-checklist entry, for the reasons the implement ticket states: nothing here is observable by a D4 library, a form document, a deployment script or a custom extension, and a check with no path filter has already run on the commit being released.

## How to validate

```
dotnet build Dataphor.slnx                                  # 0 errors, 46 s
python tools/path-hygiene-check/check_paths.py               # 0 findings, exit 0
python -m unittest discover -s tools/path-hygiene-check      # 15 tests
```

The three documentation checks were run as well, because WS12 of the plan was edited: `tools/docs-size-check/check_size.py` (56 files, 0 over), `tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` (4,246 links, 0 errors) and `tools/docs-migration-notes/check_notes.py` (319 entries, 0 errors).

The check over this tree reports **`4034 files scanned, 360 skipped as binary, 0 findings`** — the same division the implement ticket measured, so the tree is clean and the three live example addresses are allowed by the placeholder host rather than by a weakened pattern.

**The guard was confirmed to catch the thing it exists for**, outside the repository: a scratch git repository holding a copy of `src/windows/WindowsClient/Frontend.Client.Windows.Executable.csproj` with an `InstallUrl` naming an invented build host's share and a `PublishUrl` naming an invented developer-local path, pointed at with `--root`. It reported both and exited 1:

```
src/windows/WindowsClient/Frontend.Client.Windows.Executable.csproj:4: network share path (<the share arm's match, cut at one character of the share name>)
src/windows/WindowsClient/Frontend.Client.Windows.Executable.csproj:5: absolute path with a drive letter (E:\)
1 files scanned, 0 skipped as binary, 2 findings
```

The scratch repository was deleted and nothing of it is committed. (The share-path line is paraphrased here rather than quoted for the reason below.)

### Tests added

`tools/path-hygiene-check/test_check_paths.py`, 15 cases, one per behaviour, each building its fixture in a temporary folder and injecting the file listing and — where the case is about one — the configuration:

| Test | What it verifies |
|---|---|
| `test_plain_share_path_is_reported` | the plain arm, and the finding's `path:line: message` shape |
| `test_share_path_escaped_in_a_string_literal_is_reported` | the escaped arm, which the plain arm cannot see |
| `test_escaped_relative_path_is_not_a_share_path` | the single-separator rule, against a real key-file path literal |
| `test_regular_expression_character_class_is_not_a_share_path` | the two-character host rule, against the real vendored jQuery line |
| `test_placeholder_host_is_not_reported_in_any_letter_case` | `PLACEHOLDER_HOSTS`, both letter cases, and that a different host on a neighbouring line still reports |
| `test_drive_letter_path_in_a_build_file_is_reported` | shape two in a `.csproj` |
| `test_drive_letter_path_outside_a_build_file_is_not_reported` | the same text in a `.cs`, a `.md` and a `.ps1` is not a finding |
| `test_url_in_a_build_file_is_not_reported` | the single-letter rule against `http:`, `https:` and `file:` |
| `test_exempt_prefix_suppresses_a_file_that_would_be_reported` | `EXEMPT_PREFIXES`, with the configuration injected, in both directions |
| `test_binary_file_is_skipped_and_counted` | the NUL-byte rule, and that the skip is counted |
| `test_tracked_file_that_cannot_be_read_is_an_error` | a listed but absent path is an *unreadable* finding and an error |
| `test_gitlink_entry_is_dropped_before_anything_opens_it` | the mode rule, without which every run fails on `tess` |
| `test_scanning_no_text_files_is_an_error` | a gate that inspected nothing is not clean |
| `test_crlf_line_numbers_match_what_an_editor_shows` | line numbers on a CRLF fixture |
| `test_a_root_that_is_not_a_work_tree_fails_rather_than_passing` | the only case through `main()`: a git failure never reports clean |

No .NET tests: the change touches no compiled code. The build was run anyway and is clean at 0 errors.

## Known gaps and judgement calls, for the reviewer

- **The check's own documentation cannot contain a working example of what it looks for.** The implement ticket's text carried two literal share-path examples, and with this tool in place that ticket file is itself two findings — which is how the gate was first seen working. Rather than adding a second placeholder host to let prose like that pass, the examples in `README.md`, the `AGENTS.md` bullet and this ticket are written with their parts in angle brackets, which the pattern cannot match, and the README says to do that. **This is the judgement call most worth a second opinion**: the alternative is reserving a couple of obviously generic host names as placeholders, which would be kinder to anyone later writing about a share path and would widen the hole by two implausible names. Note that the consequence is live, not theoretical — any future ticket or document that quotes a share path verbatim turns CI red until it is rewritten, and this stage's own output had to be written around it.
- **The exempt-prefix output has no live example.** `EXEMPT_PREFIXES` is empty, so the `<prefix>: exempt (<reason>)` line prints only under the test's injected configuration. The format is my choice, not the implement ticket's, which specified only the finding lines and the summary; the summary line is exactly as specified and does not count exempt files.
- **`git ls-files -s -z` paths are decoded with `surrogateescape`** so a non-ASCII tracked path round-trips back into `open()`. Every tracked path is ASCII today, so this is untested — there is no fixture for it, and one would have to be built as a real repository rather than an injected listing.
- **A deletion that is not yet staged fails the check locally.** A file git still tracks but that is gone from the working tree is a `cannot read` finding, which is the specified behaviour for a tracked file the gate could not open, and is how this stage's own run behaved between deleting the implement ticket and staging it. CI only sees committed trees, so it costs nothing there; the README says so.
- **Symlink entries (mode `120000`) are not special-cased**, only gitlinks. There is no tracked symlink; one would be read as whatever the checkout put on disk.
- **Shape two's scope is a deliberate hole.** Scripts (`.ps1`, `.cmd`, `.bat`, `.yml`, `.json`) measure clean of drive-letter paths today but are out of scope, because a script's help block is prose. Both the script comment and the README record the measurement so that widening it later is a decision rather than a re-discovery.
- **The workflow's test step is redundant once `debt-tool-tests-not-run-by-ci` lands.** A `NOTE:` on the step says so; it was added now rather than waited for, so this tool does not become another one whose tests nothing runs.
- **Nothing here finds any other inherited name.** A path-shaped check finds a path-shaped leak; the README's *What this check cannot see* section states that and the three other holes (a single-character host name, a UTF-16 text file, a path split across lines, a leak in a commit message).

## Suggested review focus

- The two patterns, against the fixtures and against the whole tree. If either is changed, both runs have to be redone — `python tools/path-hygiene-check/check_paths.py` must stay at 0 findings and the 11-match naive behaviour must not come back.
- Whether the placeholder-versus-angle-brackets call above is the right one.
- The three WS12 edits to `docs/modernization-plan.md`, which correct a row that was accurate when written.
