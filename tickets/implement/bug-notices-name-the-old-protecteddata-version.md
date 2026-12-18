description: The licence notice the product installs still lists an old version of one of the third-party components it ships, so every installer build since the component was upgraded fails the check that holds the notice to what is actually installed. One line of the notice names the wrong version number.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: THIRD-PARTY-NOTICES.txt, tools/notices-check/check_notices.py, Directory.Packages.props, .github/workflows/installer.yml
difficulty: easy
repro: verified
review: skip
----

## What fails

The `Installer` workflow's *Third-party notices* step, in the *Build the MSI (Release)* job, has failed on every push since `3f7ad8c1` (`ticket(implement): security-instance-key`) with the same two findings:

```
THIRD-PARTY-NOTICES.txt: add a component list entry for System.Security.Cryptography.ProtectedData/10.0.15: D4Runner.deps.json names it, and no entry covers it
THIRD-PARTY-NOTICES.txt:101: remove this component list entry: nothing in the image ships System.Security.Cryptography.ProtectedData/9.0.21
51 components, 2 shipped files, 6 licence texts, 999 image files accounted for, 2 findings
```

Runs 50211231071, 50214490812 and 50217727430 are the three completed failures; the last green `Installer` run is the commit before `3f7ad8c1`. Every `Installer` run stays red until this lands. Nothing else in the workflow fails - the solution builds, the image is assembled and the MSI is produced; the notices step is the last gate before the artifact upload.

## Root cause, confirmed

`security-instance-key` moved `System.Security.Cryptography.ProtectedData` from 9.0.21 to 10.0.15 in `Directory.Packages.props` (line 169) because `src/engine/Server/Server/InstanceSecretProtector.cs` needs it, and did not update the matching entry in the component list of `THIRD-PARTY-NOTICES.txt`. The notice is written by hand - `tools/notices-check/README.md` says why it is not generated - and `tools/notices-check` is what holds it to what is built, in both directions. So one version bump produces two findings: the version that ships is undisclosed, and the version disclosed does not ship.

Both directions are settled. Every `project.assets.json` under `artifacts/obj/` resolves this package at 10.0.15 and nothing resolves 9.0.21 - 56 occurrences, one version - so no other package pulls the old version in transitively, and 10.0.15 is the only version the image can contain. Confirmed again against a freshly built Release image: `artifacts/image/release/bin/*.deps.json` and `artifacts/layout/release-shipped-packages.txt` together name exactly one version of it, 10.0.15. The licence is unchanged (MIT, same copyright line), so only the version token moves.

## The fix

One line of `THIRD-PARTY-NOTICES.txt` - line 101, inside the component list. Exactly one occurrence of this byte string in the file:

```
System.Security.Cryptography.ProtectedData/9.0.21       MIT
```

becomes

```
System.Security.Cryptography.ProtectedData/10.0.15      MIT
```

`/10.0.15` is one character longer than `/9.0.21`, so the entry loses one pad space and the licence column stays where its neighbours have it, at offset 56. Nothing else on the line changes, and no other line changes.

**Preserve the file's bytes.** `THIRD-PARTY-NOTICES.txt` has a UTF-8 byte-order mark and CRLF line endings throughout (486 lines, no bare line feed). An edit that rewrites the whole file through a tool that normalises newlines or drops the mark is a change to 486 lines and to the installed artifact. The replacement above is unique in the file as a byte string, so the safest edit is an in-place replacement of those bytes.

## Verification

Already done, on this working tree, and reproducible in about a minute:

- `dotnet build installer/image/InstallImage.csproj -c Release` - 55 s incrementally here, 0 errors.
- `python tools/notices-check/check_notices.py artifacts/image/release` - reproduces both CI findings exactly, same line number and same 999-file count, exit 1.
- The same command with the one-line fix applied reports `51 components, 2 shipped files, 6 licence texts, 999 image files accounted for, 0 findings`, exit 0.

**Build the image before running the check.** An image left over from before the version bump still carries the old version in its `.deps.json` files, so the check run against it reports the findings whatever the notice says - which looks like the fix not working. The image folder is the one `DataphorImageDir` names, so take it from MSBuild rather than spelling it:

```
$image = dotnet msbuild installer/image/InstallImage.csproj -p:Configuration=Release -getProperty:DataphorImageDir
python tools/notices-check/check_notices.py $image.Trim()
```

## No new test, and no migration note

The reproduction of this bug is `tools/notices-check` itself: it fails before the change and passes after it, at the lowest layer that shows the behaviour, and `installer.yml` already runs it on every push. A unit test asserting that the notice names 10.0.15 would pin a constant that the next upgrade of this package has to edit anyway, and would not catch the next instance of the same mistake in a different entry - that is `debt-notices-check-catches-pinned-version-drift`, filed from this ticket.

No migration note: the change corrects a disclosure to match what already ships, so no application, deployment script or extension can observe a difference in behaviour, and the component itself was introduced by `security-instance-key`.

`review: skip` is set because the whole change is one version token in a disclosure file, the replacement bytes are given above, and the check that decides whether it is right has been run both ways on a real built image. There is no judgment left in it and nothing a regression could reach.

## TODO

- Replace the single occurrence of the byte string above in `THIRD-PARTY-NOTICES.txt`, preserving the byte-order mark and CRLF endings; confirm the file still has 486 CRLF line endings and no bare line feed, and that only line 101 differs from HEAD.
- Build the Release install image and run `tools/notices-check/check_notices.py` against the folder `DataphorImageDir` names; it must report 0 findings and exit 0.
