# docs-link-check — broken-link checker for the Markdown docs

Checks every link and image reference in the Markdown files under `docs/` (or any folder you name) and reports the ones that point at nothing: a missing file, a file name with the wrong letter case, a missing heading anchor, a path that leaves the repository. It was the acceptance check for the documentation conversion (`docs-convert-asciidoc`), and CI runs it: the *Documentation links* step of `.github/workflows/docs.yml`, the docs workflow that also gates the architecture page size, because `build.yml` ignores `docs/**` on purpose. That step names no exemptions: every link under `docs/` must resolve, and it passes `--installed-set` so that a page the installer ships cannot link to one it leaves out, and `--index-coverage` so that a page of a set an index promises to list in full cannot go unlisted. It needs nothing beyond Python 3: one file, standard library only, no network.

## Run it

```
python tools/docs-link-check/check_links.py                       # checks docs/
python tools/docs-link-check/check_links.py docs
python tools/docs-link-check/check_links.py C:\temp\docs-out --list-external
python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt
python tools/docs-link-check/check_links.py docs --index-coverage
python -m unittest discover -s tools/docs-link-check               # its tests
```

`ROOT` arguments default to `docs`; every `*.md` file under each root is scanned. Output is one line per finding, `path:line: error|pending|external: message`, with paths relative to the repository root and forward slashes, then a summary line (files scanned, links checked, errors, pending, external). Exit code 0 when there are no errors, 1 when there are, 2 for bad arguments (a root that is not a folder, an unreadable pending file, a pending file without a `target` column, an unreadable installed-set file or one that names nothing).

- `--pending FILE` — a tab-separated file with a header row and a column named `target` (other columns are ignored). Each target is a path relative to the root being checked, so one list serves both `docs/` and a scratch conversion folder; with several roots, each target is tried against each root. A link to a file that does not exist, whose resolved path is listed, is reported as `pending` instead of `error`. This is how a link to a page a conversion or a split has not written yet passes until that page exists, without the whole check being turned off. A listed target that exists is simply a valid link. Nothing in this repository uses the option today: the documentation conversion it was written for has landed, and CI gates `docs/` with no exemptions.
- `--installed-set FILE` — the folders and files an installer ships, as paths relative to the root being checked: one per line, a trailing `/` taking the whole folder and anything else naming one file, with blank lines and lines starting with `#` ignored. A page the set holds may link only to targets the set holds, because those are the only ones that exist in an installed product: a link from one of them to anything else is an error (`not installed: … is outside the set … declares`) although it resolves in the repository. A page the set does not hold is checked exactly as it is without the option. A listed path that does not exist is an error too, reported against the list file and the line it is on — a shipped folder renamed without editing the list would otherwise empty the set, and an empty set makes the rule pass by checking nothing. With several roots, each entry is resolved against each root. This repository passes `installer/image/installed-docs.txt`, which is not a copy of the rule kept beside the checker but the installer's own declaration of what it ships: `installer/image/InstallImage.csproj` reads the same file to decide what to copy into the install image, so the two cannot drift. The product's documentation is checked twice over, this option reporting such a link from the source tree and the `Installer` workflow's run over a built image reporting it as a plain missing file.
- `--index-coverage` — check that every page of the page sets declared in `INDEXED` in `check_links.py` is linked from each index that claims, in prose, to list the whole set. Today those are the architecture pages (`docs/architecture/`, promised by `docs/README.md`: "One page per subsystem, under `architecture/`") and the migration notes (`docs/migration-notes/`, promised by `docs/migration-notes.md` and by `docs/README.md`). The sets are declared in the file rather than passed on the command line because which sets exist is a property of this repository's documentation, as `RETIRED_HOSTS` is. A page of a set that an index does not link is an error against the page, at line 0 (`not indexed: no link to it from docs/README.md`); so is a declaration whose folder is missing, whose folder holds no page, or whose index cannot be read — a renamed folder would otherwise empty the set and the rule would pass by checking nothing, the same guard `--installed-set` has for a listed path that is gone. The index's links are **resolved**, not matched as a path prefix: `architecture/devices.md` written from `docs/README.md`, `/docs/architecture/devices.md` written from anywhere, a link carrying a `#fragment` or a `?query`, and a percent-encoded path all count as listing the page. A wrong-case link does not, so such a link draws two findings, the ordinary wrong-case one and this one; comparing case-insensitively instead would let a link that fails on GitHub count as listing the page. The rule asks only whether a link exists: a page listed twice passes, and so does one listed under the wrong parent — where a page sits in the list is a matter for a reader and a reviewer, not for this check. A link written inside a code fence or a code span is not a link here (see *What is checked*), so a page "listed" only inside an example is reported. `docs/architecture.md` is deliberately not declared an index of the architecture set: by its own convention it links the parent pages only and never a child, so requiring it would report every child page of every split. The check runs **once** over the repository rather than once per root, so a second root cannot report the same page twice. The `Installer` workflow's run over a built install image must not pass the option: that image carries neither set, and its `docs/README.md` is the shipped substitute index.
- `--list-external` — print each external link (`http:`, `https:`, `mailto:`, `ftp:`). By default they are only counted. External links are never fetched and never fail the check, with one exception: a link whose host is one of the retired hosts listed in `RETIRED_HOSTS` is an error, because those hosts answer nothing and the link can only open a browser error. A link with any other scheme is an error.

## What is checked

Link sources, outside fenced code blocks (three or more backticks or tildes, closed by the same character at least as many times; an unclosed fence runs to the end of the file), indented code blocks, inline code spans and HTML comments:

- inline links and images, `[text](dest "title")`, `![alt](dest)`, including `<dest with spaces>`;
- reference definitions, `[label]: dest`;
- autolinks, `<https://…>` and `<name@host>` (always external);
- `href="…"` and `src="…"` attributes of raw HTML tags (pandoc writes sized images, figures and some tables as HTML).

Not links, and not reported: footnote labels (`[^1]` and the `[^1]:` that starts a footnote; a link inside a footnote's text is checked), GitHub alerts (`> [!NOTE]`), reference-style uses (`[text][label]`; the definition is what is checked), text escaped as `\<a href=…>`, and bare URLs that GitHub turns into links (not counted).

For each internal link:

- The `?query` and `#fragment` are split off and the path is percent-decoded (`%20` is a space). An empty path is the current file. A relative path resolves from the file's folder; a leading `/` resolves from the repository root (the folder holding `.git`), as GitHub does. When a root is not inside a repository, the root itself is the boundary.
- The target must exist **with exactly that case**: each path component is compared with the real directory listing, because Windows ignores case and GitHub does not. A wrong-case link is an error naming the component.
- A path that leaves the repository (`../` past its root) is an error.
- A folder is a valid target (GitHub shows its `README.md`); a fragment on a folder link is checked against that `README.md`.
- With `--installed-set`, a link from a page inside the set to a target outside it is an error. The checks above win where both apply: a target that is missing or has the wrong case is reported as that, and one finding per link is enough.
- A fragment on a `.md` target must be one of that file's anchors: the GitHub slugs of its headings, plus the values of any raw HTML `id="…"` or `name="…"` attribute. Fragments are compared exactly, so `#Foo` against the heading "Foo" (slug `foo`) is an error, which is stricter than a browser. Fragments on other targets are not checked.

For each external link:

- Nothing is fetched, so a link to a host that is merely broken today is not reported. The one check is the host: a destination with a `scheme://authority` whose host is a host in `RETIRED_HOSTS` in `check_links.py`, or a subdomain of one, is an error. `RETIRED_HOSTS` names hosts that are gone for good — today, the website of the company that used to sell this product. The authority is taken apart rather than searched for, so `notalphora.com` is not `alphora.com` and neither is `alphora.com.example.org`, and userinfo and a port (`http://user@host:8080/x`) do not hide the host. A `mailto:` has no authority and so is never matched, which keeps a mail address at a retired host an ordinary external link.

With `--index-coverage`, one rule that is not about a link pointing at nothing but about a page an index leaves out: every page of a declared set must be linked from each index that claims to list the set. The option's bullet above has the sets, what counts as a link to a page, and what the rule deliberately does not ask.

Files are read as UTF-8 with or without a byte-order mark, and CRLF line endings are handled; line numbers are those of the file. A file that is not valid UTF-8 is an error (`cannot read as UTF-8`), as is a fragment link into one.

## Heading anchors

Headings are ATX (`#` to `######`, optional closing `#`s) and setext (`===` or `---` under a paragraph) headings outside code blocks and HTML comments. The heading's rendered text is taken (inline code keeps its text without backticks; emphasis markers, link destinations, images, HTML tags and backslash escapes go; HTML entities are decoded) and turned into a slug with the `github-slugger` rule that GitHub uses:

- lower-case the trimmed text;
- remove every character that is not a letter, a mark, a number, a space, `-` or `_` (so all other punctuation, symbols and control characters go: `User’s Guide` → `users-guide`);
- replace each space with `-` (`Two  spaces` → `two--spaces`);
- within one file the first heading with a slug keeps it and later ones get `-1`, `-2`, … (skipping any value a real heading already took).

`slugify(text)` and `heading_slugs(markdown_text)` (the slugs of a whole document, in order, duplicates resolved) are importable, so the conversion tooling computes the same anchors: add `tools/docs-link-check` to `sys.path` and `import check_links`.

Known simplifications: headings inside block quotes and list items are not anchors; a list item's indented continuation is treated as prose rather than as an indented code block; link destinations must be on one line; HTML attribute values must be quoted (`href=x.md` without quotes is not seen).

```
NOTE: reachability - whether anything at all links a page - is still unchecked here, and still a
conditional concern rather than a defect: no orphan page has ever turned up, and the way to re-take the
figure is three lines (collect every .md under docs/, 573 of them on 2026-12-14, collect every relative
link target in all of them, subtract). What this note used to anticipate has happened and was answered
a different way. The architecture pages needed the rule that tools/docs-migration-notes/check_notes.py
carried as a one-off for its own set, and rather than a second copy of it the two became
--index-coverage above, declared once for both sets. That rule is a stricter question than reachability
and the one that was actually being broken: the ten architecture pages missing from docs/README.md for
weeks were reachable from docs/architecture.md and from their own parents the whole time, so a
reachability check would have passed them. Revisit this note if the first orphan page turns up.
```

```
NOTE: nothing checks a docs/ path written inside a source comment. Ninety such citations in C# under
src/ and tests/ name thirty distinct pages (measured 2026-12-13 with
grep -rhoE "docs/[a-z0-9./-]+\.md" --include=*.cs src tests), and all thirty resolve today; a path in a
// comment is a link to nothing, so a page renamed, split or deleted leaves them pointing nowhere and
both this checker and the compiler stay quiet. Twice so far a split has had to re-point them by a grep
read hit by hit - devices.md and operand-ownership.md. If one of those greps ever misses, resolving
those paths is a few lines beside the loop above rather than a tool of its own. Note what it would not
catch either way: a citation re-pointed to the wrong half of a split, where both halves exist.
```
