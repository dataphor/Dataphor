description: The Installer workflow is red again since 6354e169 because the user's guide page on the Dataphor service now links to a migration-notes page that the installer does not ship; this is the second such link in two days, so the fix also adds a check that catches it without building the installer.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: docs/users-guide/dataphor-service.md, tools/docs-link-check/check_links.py, .github/workflows/docs.yml, installer/image/InstallImage.csproj
----
# Fix: the service guide links to a page the installer does not ship

Filed by the gardener, 2026-12-09.

## The failure

The `Installer` workflow's step **Installed documentation links** fails at 6354e169 (`ticket(implement): bug-pgsql-device-money-loses-precision`); it was green at 3a25d7b6. Range: **3a25d7b6..6354e169** (acb756dc, the review commit, will fail the same way unless it removed the link). Run 48246744110:

```
artifacts/image/release/docs/users-guide/dataphor-service.md:257: error: missing file: ../migration-notes/devices-and-connections/column-types-a-device-declares.md
494 files scanned, 3665 links checked, 1 errors, 0 pending, 17 external
```

`build.yml` and `docs.yml` stay green: the link resolves in the repository, but the install image carries only the user documentation (the three guides, the shared images, the glossary and the bibliography - see the `docs\` line at the top of `installer/image/InstallImage.csproj`), not `docs/migration-notes/`.

## This is the second time in two days

`0-bug-security-guide-links-to-an-uninstalled-page` (complete; fixed in 3e6f5fb0/a9fbfaa5) was the same defect from a link into `docs/architecture/`. Both were added by implement stages whose review ran the repository-wide link check, which cannot see this, and the only check that can see it runs after a four-minute MSI build in a separate workflow. So fix the cause, not only the link.

## What to do

1. **The link.** Rewrite the sentence at `docs/users-guide/dataphor-service.md:257` so it does not link out of the installed set: point at a page that ships, or state in place what the reader needs and drop the link. Do not add `docs/migration-notes/` to the image.
2. **The guard.** Make the installed-set rule checkable from the repository, without building the image, and run it where documentation changes are already checked (`.github/workflows/docs.yml`, which runs on `docs/**`): a link from a page that the image installs to a page that it does not must fail. The set of installed folders and files must come from one place - whatever `InstallImage.csproj` uses to choose them - not a second hand-written list that can drift; if that means moving the list into a file both read, do that. The likely shape is an option on `tools/docs-link-check/check_links.py` (it already takes a root folder; it is stdlib Python with its own tests in `test_check_links.py`, which `debt-tool-tests-not-run-by-ci` may be wiring into CI). Prove the guard fails on today's link before you fix the link, and say so in the handoff.
3. **The rule.** Add one sentence to the *Links under `docs/` must resolve* bullet in `AGENTS.md` saying that a page the installer ships may link only to pages it also ships, and naming the command that checks it.

Verify with the new check, the repository-wide check from `docs.yml`, and the installed-image check CI runs:

```
dotnet build installer/image/InstallImage.csproj -c Release
python tools/docs-link-check/check_links.py "$(dotnet msbuild installer/image/InstallImage.csproj -p:Configuration=Release -getProperty:DataphorImageDir | tr -d '\r')/docs"
```

Then confirm the next `Installer` and `Docs` runs are green.
