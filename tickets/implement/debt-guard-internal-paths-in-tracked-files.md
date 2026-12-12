description: Add an automated check that stops network share paths and personal machine paths from being committed into this public repository.
architecture: docs/modernization-plan.md#ws12-repository-hygiene
files: tools/path-hygiene-check/check_paths.py, tools/path-hygiene-check/test_check_paths.py, tools/path-hygiene-check/README.md, .github/workflows/hygiene.yml, AGENTS.md, docs/modernization-plan.md, tools/docs-size-check/check_size.py
difficulty: easy
----
## Why this exists

This repository is public, and the rule for it is that no tracked file names a customer, an internal server, a schema or a library belonging to anyone but the project. Two project files were found carrying that kind of detail inside publish settings: a path to an internal file server, a product name that was really a customer's deployment name, and an absolute path on a developer's own machine. Both were scrubbed — the first by `hygiene-scrub-inherited-identifiers`, the second during its review.

The reason it is worth guarding rather than just fixing is how it got there. Nobody typed those paths deliberately; a publishing wizard in the development tools wrote them into the project file as a side effect of someone publishing a build once. That can happen again to any project file at any time, and nothing in the build or the test suite would notice.

Searching for the names themselves is not an option, because writing the list of names to search for into a tracked file is the very thing the rule forbids. The check therefore has to be name-free: it looks for the *shape* of a path that should never appear, not for any particular organization.

## Shape of the work

A standard-library Python 3 script with its own tests, `tools/path-hygiene-check/check_paths.py`, modelled closely on `tools/docs-size-check/check_size.py` — one file, no network, a Configuration block at the top holding every tunable value, a `Finding`/`Report` pair, a `check()` function that takes its configuration as parameters so the tests can exercise the real code against a temporary tree, and a `main()` returning 0 when clean, 1 on a finding and 2 on a bad argument. Read that file before writing this one and follow its shape; it is the house style for a checked-in guard here.

The scope is the **tracked** files, obtained by running `git ls-files -s -z` in the repository root. That is exactly the right scope and it is free: it excludes `artifacts/`, every `bin/` and `obj/`, and the contents of the `tess` submodule (`git ls-files` yields the submodule as a single gitlink entry, not the files inside it — which is correct, they are not this project's files). The root is derived from the script's own path, two folders up, as `check_size.py` derives its own, so the tool runs from any working directory; `--root DIR` points it at another tree, which is what the tests use.

`-s` is there to get the mode of each entry, so that **entries with mode `160000` — gitlinks — can be dropped before anything tries to open them.** This is not hypothetical tidiness: `tess` is exactly such an entry, it is a directory on disk, and without this rule the unreadable-file rule below would make the check fail on every single run. Drop gitlinks, and keep the unreadable finding for an entry that is a file and still cannot be read.

If `git` cannot be run, the root is not a work tree, or `git ls-files` exits non-zero, the check must **fail** with that message, never pass. Likewise a run that scanned zero text files is an error, not a clean result — `check_size.py` has the same rule for a set that matched no files, for the same reason: a gate that silently inspects nothing is worse than no gate.

### What counts as a text file

Read each tracked file as bytes. A NUL byte in the first 8 KiB means binary — skip it. Otherwise decode as UTF-8 with `errors="replace"`: the shapes being looked for are pure ASCII, so a replacement character can never hide one, and this avoids guessing at the encoding of the older ANSI-ish sources. An `OSError` on a tracked file is an *unreadable* finding and an error, because a file the gate could not open is a file it did not check.

Measured on the tree as it stands (2026-12-12): `git ls-files` lists 4,395 entries, which divide into 4,034 text files, 360 binary files and the one `tess` gitlink. Every one of the 360 is genuinely binary — 207 `.png`, 89 `.bmp`, 30 `.ico`, 9 `.gif`, 6 `.jpg`, 3 each of `.eot`/`.ttf`/`.woff`/`.dll`, and one each of `.woff2`, `.snk`, `.pdf`, `.docx`, `.vsdx`, `.doc`, `.chm`. There is no tracked UTF-16 text file, so nothing readable is lost to that rule today. The 4,034 read and decode in 1.24 s on the development machine, so there is no performance question to answer.

### Shape one — a network share path, over every tracked text file

Two arms, because a UNC path reaches a tracked file in two forms: written plainly (XML, PowerShell, prose) or escaped inside a C-style string literal.

```python
HOST = r"[A-Za-z0-9][A-Za-z0-9._-]+"          # two characters or more
SHARE = r"[^\\/:*?\"<>|\s]"                   # one character Windows allows in a share name
SHARE_PATH_PLAIN = re.compile(r"\\\\(?![\\/])(" + HOST + r")\\(?!\\)" + SHARE)
SHARE_PATH_ESCAPED = re.compile(r"\\\\\\\\(?![\\/])(" + HOST + r")\\\\(?!\\)" + SHARE)
```

Those five lines are not a sketch — they were run exactly as written, against each fixture in the *Edge cases & interactions* table and against all 4,034 tracked text files, and they behave as this ticket says. Copy them rather than rewriting them, and if you do change one, re-run both.

Every piece of that is load-bearing and was arrived at by measuring the whole tree; keep the reasoning in the script as comments, because the next reader will otherwise simplify it back into something that reports eleven findings:

- **The separator after the host must be a single backslash** (`\\(?!\\)` in the plain arm). This is what separates a real UNC path from a C-style escaped string of relative path segments: `"..\\..\\..\\..\\Dataphor.snk"` has a *doubled* backslash after every segment, so it does not match. Without this rule the naive pattern finds 11 matches in the tree; with it and the rule below, 3.
- **The host must be two characters or more.** A one-character host is what an escape pair looks like: the character class `[^"\\\r\n]` in the four vendored jQuery copies under `legacy/` is literally two backslashes, `r`, one backslash, `n` — host `r`, share `n`. That accounts for 8 of those 11 matches, in 8 files. The cost is a hole worth stating in a `NOTE:` at the pattern: a share on a single-character machine name is not matched.
- **The escaped arm costs nothing and closes the obvious gap.** Measured 0 matches across the tree, and it is the form a hardcoded UNC default inside C# source would take, which the plain arm cannot see.
- **The negative lookahead after the leading pair** (`(?![\\/])`) keeps the plain arm from firing at the front of a `\\\\`-escaped literal, which the escaped arm owns, and from matching `\\/`.

**Measured result on the tree today: 3 matches, all with the host `fileserver`** — `docs/users-guide/deploying-the-windows-client.md` lines 33 and 59, and `installer/clickonce/Publish-WindowsClient.ps1` line 122. All three are the generic example the ClickOnce deployment documentation uses for a deployment address, and all three must stay. They are handled by the placeholder list below, not by weakening the pattern.

Note while you are there that WS12 of the plan states "No tracked text file now contains a UNC path". That was true when `hygiene-scrub-inherited-identifiers` wrote it and is no longer: the ClickOnce deployment work added those three example paths afterwards. The plan edit in the tasks below corrects it.

### Shape two — an absolute path rooted at a drive letter, in build files only

```python
DRIVE_PATH = re.compile(r"(?<![A-Za-z0-9_])[A-Za-z]:[\\/]")
```

A **single** letter before the colon is the whole trick: it keeps `http:`, `https:` and `file:` out, and those are what a build file is full of (every `xmlns="http://schemas.microsoft.com/..."`). Without the single-letter rule the same scan over the same files reports hundreds of matches, essentially all of them XML namespace declarations. Measured with the rule: **0 matches** over the build-file set today, so this arm starts clean and needs no exemption.

Build files are the extensions `.csproj`, `.vbproj`, `.vcxproj`, `.wixproj`, `.proj`, `.props`, `.targets`, `.sln`, `.slnx`, `.slnf`, `.user` and `.pubxml`, compared case-insensitively (which covers `.pubxml.user` through `.user`). `.pubxml` is in the list although nothing in the tree has one: it is where a publish wizard writes a deployment address for a web project, and the incident this ticket guards against was the same wizard writing ClickOnce `PublishUrl` and `InstallUrl` properties straight into a `.csproj`.

Only build files, because prose and comments elsewhere legitimately use example paths — `docs/users-guide/command-line-tools.md` shows a configuration file holding `C:\Program Files\Alphora\Dataphor\Libraries`, and that is exactly right there. Scripts are **deliberately out of scope** for this arm even though the tracked `.ps1`, `.cmd`, `.bat`, `.yml` and `.json` files are measured clean of drive-letter paths today as well: a script's help block is prose, and the first documented example path in one would be a false positive. Recording the measurement here so that widening the arm later is a decision rather than a re-discovery.

### The two exemption mechanisms

Both go in the Configuration block, both as mappings from the thing exempted to the reason it is exempt, the way `check_size.py` holds `EXCEPTIONS`:

- **`PLACEHOLDER_HOSTS`** — host names that the project's own documentation uses as a generic example, compared case-insensitively because Windows host names are. Today exactly one entry: `fileserver`, for the three sites above. This is an *allow*list of placeholders, which is not the thing the privacy rule forbids — the rule forbids writing down real internal names, and these are the project's own invented ones. A `NOTE:` at the constant should say that it is tied to what the ClickOnce deployment documentation and `installer/clickonce/Publish-WindowsClient.ps1` use as their example, so that changing the example there means changing this.
- **`EXEMPT_PREFIXES`** — repository-relative path prefixes, forward slashes, excluded from the scan entirely, each with its reason. **Empty today**, with the same comment `check_size.py` carries on its empty `EXCEPTIONS`: it is meant to stay empty, and the answer to a finding is to remove the path, not to exempt it. The one case the planning ticket expected to need it — generic example paths in the vendored WiX 3.5 targets files — is gone, because `installer-msi` deleted that whole directory. The mechanism stays because the alternative, the first time a vendored tree with example paths is added, is weakening the pattern, which is much worse; the tests exercise it by passing their own configuration in.

### Reporting

One line per finding, repository-relative path with forward slashes, then a summary, then the exit code — the `check_size.py` output contract:

```
docs/x/y.md:33: network share path (\\fileserver\a)
src/windows/Z/Z.csproj:12: absolute path with a drive letter (C:\)
legacy/a/b.cs: cannot read
no text files scanned
4034 files scanned, 361 skipped as binary, 2 findings
```

A finding prints **the regular expression's own match**, not the line it sits on. That matters here beyond tidiness: the match is bounded at one character of the share or one character past the drive letter, so the output locates the leak without reprinting it. CI logs on a public repository are public, and by the time this check runs the content is already in a public commit — so printing enough to find it is right and printing the rest of it is pointless. Say this in a comment; it is the first thing a reviewer will ask about.

### Where it runs

A new workflow, `.github/workflows/hygiene.yml`, named `Hygiene`, on `ubuntu-latest`, `permissions: contents: read`, with **no `paths` or `paths-ignore` filter at all**. The filter is the point: `build.yml` ignores `docs/**` and `tickets/**`, and `docs.yml` triggers only on an inclusion list of documentation paths, so neither can host a check whose share-path arm covers the whole tree — a leak in a document or in a ticket has to be caught too. Having no filter also means the hazard both of those files carry a `NOTE:` about does not apply here: every push and every pull request gets a run, so this check is safe to require in branch protection. Say so in a comment, so the next person does not add a filter to save twenty seconds.

Two steps, `python3` as `docs.yml` uses (the READMEs say `python`, which is what a Windows developer runs): the check itself, and `python3 -m unittest discover -s tools/path-hygiene-check` for its own tests. Concurrency group per workflow and ref with `cancel-in-progress: true`, as `docs.yml` has: the run is seconds rather than `build.yml`'s eighteen minutes, and the latest run covering the latest tree is what this gate is for.

`tickets/plan/debt-tool-tests-not-run-by-ci.md` is planning a step that *discovers* every `tools/*/test_*.py` and runs it, which would make the explicit test step here redundant. The two are independent and land in either order; leave a `NOTE:` on the test step saying it can go when that discovery step arrives, and do not wait for it — a tool whose tests nothing runs is the gap that ticket exists to close, and this one should not add a fifth instance of it.

### Documentation this change owes

- `tools/path-hygiene-check/README.md`, in the shape of `tools/docs-size-check/README.md`: what the two shapes are and why each is scoped the way it is, how to run it and its tests, the output and exit codes, and — the part that matters — **what to do when it fails**: delete the path, or replace it with the documented placeholder; adding an entry to `EXEMPT_PREFIXES` to make a real leak pass is the wrong answer.
- `AGENTS.md`: the `tools/` row of the *Layout* table gains the new folder beside the other checkers, and *Rules that are easy to break* gains a bullet stating the rule (this repository is public; no tracked file carries a network share path or a developer's own absolute path), naming the command and the workflow that gates it, in the shape the two documentation bullets beside it already have.
- `docs/modernization-plan.md`, WS12: a work-item row for this ticket in the WS12 work-item table, and a correction to the `hygiene-scrub-inherited-identifiers` row, which states both that "No tracked text file now contains a UNC path" and that the check "now needs no exemption at all". The first is out of date and the second is half right — the drive-letter arm needs no exemption, and the share-path arm needs the one placeholder host. Correct both in place; do not rewrite the row.

Two things this change does **not** owe, stated so that neither is added by reflex nor asked for at review:

- **No migration note.** Nothing here is observable by a D4 library, a form document, a deployment script or a custom C# extension — it is a developer-side guard with no runtime, no public type and no file format.
- **No release-checklist entry.** The *Check what is already automated* step of `docs/contributing/release-checklist.md` lists by-hand runs for the checks CI might skip; this one has no path filter, so it has already run on the commit being released.

## Edge cases & interactions

| Case | How it is handled | How it is verified |
|---|---|---|
| A plain UNC path, `\\host\share\…` | Reported | Test |
| A UNC path escaped in a C-style string literal, `"\\\\host\\share"` | Reported by the escaped arm | Test |
| A C-style escaped *relative* path, `"..\\..\\Dataphor.snk"` | Not reported: the separator after the host is doubled | Test, with that literal as the fixture |
| A regular-expression character class, `[^"\\\r\n]` | Not reported: the host would be one character | Test, with the real vendored jQuery line as the fixture |
| A documented placeholder host, any letter case | Not reported | Test, including an upper-case spelling |
| A drive-letter path in a build file | Reported | Test |
| The same text in a `.cs`, `.md` or `.ps1` file | Not reported: shape two is build files only | Test |
| A URL in a build file, `http://`, `https://`, `file://` | Not reported: the drive letter is a single letter | Test |
| `EXEMPT_PREFIXES` covering a path that would otherwise be reported | Suppressed | Test, with the configuration injected |
| A binary file (NUL byte in the first 8 KiB) | Skipped, and counted in the summary | Test |
| A tracked UTF-16 text file | Skipped as binary — the check would go silent on it | Inspection: none is tracked today (measured above); `NOTE:` at the binary rule |
| A file that is not valid UTF-8 | Decoded with `errors="replace"`; the shapes are ASCII so none can be hidden | Inspection |
| A tracked file that cannot be opened | *Unreadable* finding, and an error | Test, with a path listed but absent |
| `git` missing, or the root not a work tree, or `ls-files` failing | The check fails with that message; it never reports clean | Test, with a `--root` that is not a repository |
| Zero text files scanned | An error, as `check_size.py` treats a set that matched no files | Test |
| CRLF line endings, which most files here have | `splitlines()` handles both; line numbers are 1-based and match what an editor shows | Test, on a CRLF fixture |
| The `tess` submodule | Out of scope: `git ls-files` yields the gitlink, not the files inside — and the gitlink itself is dropped by mode, or the unreadable rule fires on a directory every run | Test, on a listing that contains a mode-`160000` entry |
| A path split across two lines | Not matched. Accepted: a path a wizard wrote is on one line | Inspection, stated in the README |
| A finding inside a code fence or a code span in a document | Still a finding, deliberately. The three live sites are inside code spans and are allowed by the placeholder host, not by where they sit | Inspection, stated in the README |
| The working directory the tool is run from | Root derived from `__file__`, as `check_size.py` does | Inspection |
| `installer-msi`, which deleted the vendored WiX 3.5 tree | Already landed; the exemption the planning ticket foresaw is not needed | Measured above: the drive-letter arm finds nothing |
| `debt-tool-tests-not-run-by-ci` | Will make the explicit test step in the new workflow redundant; `NOTE:` on that step | Inspection |
| A leak in a commit *message* rather than a tracked file | Out of scope: nothing mechanical here can see it | Stated in the README |

## Out of scope

Finding *other* inherited names still in the tree. The search that cleaned the two project files looked for one specific organization name, and a path-shaped check finds a different category again. Neither amounts to a general audit of the tracked tree for names belonging to outside parties, and no mechanical check can do that one — it needs a human reading.

## TODO

- Read `tools/docs-size-check/check_size.py`, its `test_check_size.py` and its `README.md` first; this tool follows that shape (257, 173 and 98 lines respectively — expect something of that size).
- Write `tools/path-hygiene-check/check_paths.py`: the Configuration block (`SHARE_PATH_PLAIN`, `SHARE_PATH_ESCAPED`, `DRIVE_PATH`, `BUILD_SUFFIXES`, `PLACEHOLDER_HOSTS`, `EXEMPT_PREFIXES`), the tracked-file listing through `git ls-files -s -z` with gitlinks dropped by mode, the binary and decode rules, `Finding`/`Report`, `check(root=None, files=None, ...)` taking its configuration as parameters, and `main()` with `--root` and the 0/1/2 exit codes.
- Carry the reasoning for each piece of the two patterns as comments at the patterns, including the stated hole for a single-character host name, so that a later simplification cannot quietly re-admit the eleven matches.
- Write `tools/path-hygiene-check/test_check_paths.py` covering the rows marked *Test* in the table above, one case per behaviour, each building its fixture in a temporary directory and injecting the file list and configuration rather than touching the real tree.
- Write `tools/path-hygiene-check/README.md`: the two shapes and their scopes, the run commands, the output and exit codes, what to do when it fails, and the four limits stated in the table above (single-character hosts, UTF-16, multi-line paths, commit messages).
- Add `.github/workflows/hygiene.yml` — no path filter, `ubuntu-latest`, read-only token, the check and its tests, with the comments explaining the absent filter and the future discovery step.
- Run the check over this tree and confirm it reports **0 findings**; run `python -m unittest discover -s tools/path-hygiene-check` and confirm the cases pass.
- Confirm the guard actually catches the thing it exists for: add a share path and a drive-letter path to a scratch copy of a project file outside the repository, point `--root` at it, see both reported, and say in the handoff what the output was. Do not commit that fixture.
- Update `AGENTS.md`: the `tools/` row of the *Layout* table, and a new bullet under *Rules that are easy to break*.
- Update `docs/modernization-plan.md` WS12: the new work-item row, and the two corrections to the `hygiene-scrub-inherited-identifiers` row.
- Preserve each edited file's indentation, line endings and byte-order-mark state; the new Python files follow what the other `tools/` Python files use.
- Do not add a migration note and do not add a release-checklist entry; the reasons are above.
