description: The installer's documentation check is failing because one sentence in the user's guide security page links to a page the installer does not ship, so the link is dead for anyone reading the installed copy. Point it at a page that does ship.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: docs/users-guide/security.md, docs/users-guide/command-line-tools.md, installer/image/InstallImage.csproj, tools/docs-link-check/check_links.py
difficulty: easy
review: skip
repro: verified
----
# Fix: the security guide links to a page the installer does not ship

Filed by the gardener 2026-12-07; reproduced and the replacement text verified the same day.

## The failure

The `Installer` workflow's step **Installed documentation links** has been red since c0e1de23 (`ticket(implement): bug-a-rebuild-still-loses-role-permissions-on-operators`), which added the offending link, and is red again at bfbd6cd1 (its review). It was green at a24f2099. Range: **a24f2099..bfbd6cd1**. CI run 47995555625:

```
artifacts/image/release/docs/users-guide/security.md:219: error: missing file: ../architecture/command-line-tools/command-groups/catalog-group.md
494 files scanned, 3663 links checked, 1 errors, 0 pending, 17 external
```

`build.yml` and `docs.yml` stay green, correctly: the link resolves in the repository. The install image ships only the product's own user-facing documentation - `docs/users-guide/`, `docs/developers-guide/`, `docs/reference/`, `docs/images/`, the glossary, the bibliography and an index written for the image - and deliberately not `docs/architecture/`, the modernization plan, the migration notes or `AGENTS.md`. Those lists are the `DataphorImageDocFolder` and `DataphorImageDocFile` item groups in `installer/image/InstallImage.csproj`, whose comment records why. So a link out of that set is dead in an installed Dataphor, and the workflow step exists exactly to catch it (see its comment at `.github/workflows/installer.yml:99`).

## Root cause

One link, at `docs/users-guide/security.md:219` - the paragraph that begins **"An operator's rights are named for the catalog it was created in."** Its last sentence reads:

> Register the libraries and replay their per-library exports before the server-state script, which is the order [dataphor catalog rebuild](../architecture/command-line-tools/command-groups/catalog-group.md) uses.

`docs/architecture/command-line-tools/command-groups/catalog-group.md` is one of this repository's own documents and is not installed. Nothing else in the shipped set leaves it: the reproduction below reports this one error and no others.

## The correction

The same material has a page that *does* ship: `docs/users-guide/command-line-tools.md`, whose `dataphor catalog rebuild` section (line 217) describes the command and states the ordering this sentence appeals to - registrations first, then each `--script` file in the order given. Every other user's-guide page that needs this reference already links there, so this is the established pattern rather than a new one: `docs/users-guide/administration.md:61` and `docs/users-guide/troubleshooting.md:72` both write the link as `` [`dataphor catalog rebuild`](command-line-tools.md#dataphor-catalog-rebuild) ``.

Replace, in `docs/users-guide/security.md` (exactly one occurrence):

```
[dataphor catalog rebuild](../architecture/command-line-tools/command-groups/catalog-group.md)
```

with

```
[`dataphor catalog rebuild`](command-line-tools.md#dataphor-catalog-rebuild)
```

Nothing else in the paragraph changes; the claim it makes is unaffected and stays measured.

**Rejected alternative.** `InstallImage.csproj`'s comment records the house rule for a shipped page that needs one of this repository's documents: name the document and its repository-relative path in prose, in a code span, and do not make it a link - never an absolute `github.com/...` URL, which the link checker counts as external without fetching and which would point at whatever `master` becomes later. That rule is for material with no shipped equivalent. Here there is a shipped page covering the same command, so linking to it is strictly better than a bare path, and it matches what the neighbouring pages already do.

**Do not** add `docs/architecture/` to the image. That exclusion is deliberate and is the thing this check defends.

## Reproduction, and how to verify without building the image

The ticket as filed asked for `dotnet build installer/image/InstallImage.csproj -c Release` before running the check. Don't: that is a self-contained publish of seven programs, 231 MB per configuration as measured in `InstallImage.csproj`, and it is above the runner's ten-minute idle kill. The check only reads the image's `docs/` folder, so assembling that folder by hand from the same two item groups reproduces CI exactly. Verified 2026-12-07: the run below produced the identical error line and the identical `494 files scanned, 3663 links checked` counts as CI run 47995555625, so the hand-assembled set has the same composition as the image's `docs/`.

Run it from the repository root (Bash; a few seconds):

```bash
D="$TMPDIR/imagedocs"; rm -rf "$D"; mkdir -p "$D"
for f in users-guide developers-guide reference images; do cp -r "docs/$f" "$D/$f"; done
cp docs/glossary.md docs/bibliography.md "$D/"
cp installer/image/docs-README.md "$D/README.md"
python tools/docs-link-check/check_links.py "$D"
```

Before the edit it reports the one error above and exits 1. After the edit, verified: `494 files scanned, 3663 links checked, 0 errors, 0 pending, 17 external`, exit 0. Delete the temporary folder afterwards.

Then run the repository-wide check that `docs.yml` gates, which must stay green:

```bash
python tools/docs-link-check/check_links.py docs
```

CI's `Installer` job builds the real image and runs the same checker on the next push, which is the final confirmation; the runner pushes after this stage, so watch that run (`gh run list --branch modernization`).

## What this ticket does not need

- **No test.** The reproduction is the CI gate itself: the *Installed documentation links* step in `.github/workflows/installer.yml` already runs `check_links.py` over the built image on every push, and that step is what caught this. There is nothing to add.
- **No migration note.** A documentation link is not something an application, a deployment script or a custom C# extension could notice; it changes no class name, operator, setting, error code, file name or assembly name.
- **No architecture page and no size check.** `docs/users-guide/` is not under the 1,500-word `docs/architecture/` cap, and no architecture text is being added.
- **No build and no `dotnet test` run**, because no source file changes.

## One thing to know about this file

`tickets/backlog/NEXT/debt-tighten-create-server-and-create-right-defaults.md` lists `docs/users-guide/security.md` in its `files:`. It is a different site in the same file - the defaults of `create server` and `create right` - and it sits in the owner's parking folder. There is no overlap with this paragraph and nothing to coordinate.

Source hygiene: `docs/users-guide/security.md` has **no byte-order mark** and **LF** line endings (measured 2026-12-07). Keep both; a single-string replacement does.

## TODO

- Replace the single occurrence of `[dataphor catalog rebuild](../architecture/command-line-tools/command-groups/catalog-group.md)` in `docs/users-guide/security.md` with `` [`dataphor catalog rebuild`](command-line-tools.md#dataphor-catalog-rebuild) ``, leaving the rest of the paragraph, the file's LF line endings and its absent byte-order mark as they are.
- Assemble the shipped documentation set as above and run `python tools/docs-link-check/check_links.py` over it; expect `0 errors` and exit 0. Delete the temporary folder.
- Run `python tools/docs-link-check/check_links.py docs` and confirm it is still clean.
