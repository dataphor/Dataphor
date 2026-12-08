description: The user's guide security page linked to a page the installer does not ship, so the link was dead in an installed copy and the installer's documentation check was failing. It now points at the shipped page that covers the same command.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: docs/users-guide/security.md
----
# Complete: the security guide links to a page the installer does not ship

## What was done

One link replaced in `docs/users-guide/security.md`, line 219 - the paragraph beginning **"An operator's rights are named for the catalog it was created in."** Its closing sentence linked to `../architecture/command-line-tools/command-groups/catalog-group.md`, a document of this repository that the install image deliberately does not ship, so the link was dead for anyone reading the installed documentation.

It now reads `` [`dataphor catalog rebuild`](command-line-tools.md#dataphor-catalog-rebuild) ``, pointing at the shipped user's-guide page whose `dataphor catalog rebuild` section (`docs/users-guide/command-line-tools.md:217`) describes the command and the registration-then-script ordering the sentence appeals to. That is the form `docs/users-guide/administration.md:61` and `docs/users-guide/troubleshooting.md:72` already use, so the page now matches its neighbours.

Nothing else changed: no other text in the paragraph, no change to the claim it makes, and the file keeps its LF line endings and its absent byte-order mark (both asserted by the replacement script before it wrote).

## Validation

No source file changed, so there was no build and no `dotnet test` run.

Reproduced and confirmed the fix with the hand-assembled image documentation set the ticket describes (`docs/users-guide`, `docs/developers-guide`, `docs/reference`, `docs/images`, the glossary, the bibliography and `installer/image/docs-README.md` as `README.md`) - the same composition as the `DataphorImageDocFolder` / `DataphorImageDocFile` item groups in `installer/image/InstallImage.csproj`, which avoids the 231 MB publish that is above the runner's idle kill:

- `python tools/docs-link-check/check_links.py <assembled set>` → `494 files scanned, 3663 links checked, 0 errors, 0 pending, 17 external`, exit 0. The same counts CI run 47995555625 reported, with its one error gone. Temporary folder deleted.
- `python tools/docs-link-check/check_links.py docs` → `551 files scanned, 4159 links checked, 0 errors, 0 pending, 18 external`, exit 0. The repository-wide check `docs.yml` gates is still clean.

**No test added.** The reproduction is the CI gate itself - the *Installed documentation links* step in `.github/workflows/installer.yml` runs this checker over the real built image on every push, and it is what caught the dead link. Nothing to add.

**No migration note**, no architecture page, no size check: a documentation link changes no class name, operator, setting, error code, file name or assembly name, and `docs/users-guide/` is not under the `docs/architecture/` word cap.

## Outstanding

Nothing. The final confirmation is CI's `Installer` job on the next push, which builds the real image and runs the same checker; the hand-assembled run above matched CI's file and link counts exactly, so it is expected green.
