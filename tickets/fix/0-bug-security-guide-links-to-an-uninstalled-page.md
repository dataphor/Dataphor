description: The Installer workflow is red since c0e1de23 because the user's guide security page now links to an architecture page that the installer does not ship, so the link is dead in an installed copy.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: docs/users-guide/security.md
----
# Fix: the security guide links to a page the installer does not ship

Filed by the gardener, 2026-12-07.

## The failure

The `Installer` workflow's step **Installed documentation links** fails at c0e1de23 (`ticket(implement): bug-a-rebuild-still-loses-role-permissions-on-operators`) and at bfbd6cd1 (its review); it was green at a24f2099. Range: **a24f2099..bfbd6cd1**. Run 47995555625:

```
artifacts/image/release/docs/users-guide/security.md:219: error: missing file: ../architecture/command-line-tools/command-groups/catalog-group.md
494 files scanned, 3663 links checked, 1 errors, 0 pending, 17 external
```

`build.yml` and `docs.yml` stay green: the link resolves in the repository, but the install image carries only the user documentation (the guides, images, glossary and bibliography), not `docs/architecture/`. That is what this check exists to catch (see the step's comment in `.github/workflows/installer.yml`).

## What to do

Rewrite the sentence at `docs/users-guide/security.md:219` (the paragraph "An operator's rights are named for the catalog it was created in") so it does not link out of the installed set. Point it at a page that ships - the administrator's or command-line material under `docs/users-guide/` if one covers `dataphor catalog rebuild` - or state what the reader needs in place and drop the link. Do not add `docs/architecture/` to the image.

Verify by building the image and running the same check CI runs:

```
dotnet build installer/image/InstallImage.csproj -c Release
python tools/docs-link-check/check_links.py "$(dotnet msbuild installer/image/InstallImage.csproj -p:Configuration=Release -getProperty:DataphorImageDir | tr -d '\r')/docs"
```

plus the repository-wide link check from `docs.yml`. Then confirm the next `Installer` run is green.
