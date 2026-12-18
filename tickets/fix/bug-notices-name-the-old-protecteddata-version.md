description: The Installer workflow fails at its third-party notices check from 3f7ad8c1 on, because the notices file still lists System.Security.Cryptography.ProtectedData 9.0.21 while the image now ships 10.0.15.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: THIRD-PARTY-NOTICES.txt, Directory.Packages.props
----
## What fails

CI run 50211231071 (Installer, commit 3f7ad8c1 `ticket(implement): security-instance-key`), step *Third-party notices* of *Build the MSI (Release)*:

```
THIRD-PARTY-NOTICES.txt: add a component list entry for System.Security.Cryptography.ProtectedData/10.0.15: D4Runner.deps.json names it, and no entry covers it
THIRD-PARTY-NOTICES.txt:101: remove this component list entry: nothing in the image ships System.Security.Cryptography.ProtectedData/9.0.21
51 components, 2 shipped files, 6 licence texts, 999 image files accounted for, 2 findings
```

`65.4-security-instance-key` moved `Directory.Packages.props` to ProtectedData 10.0.15 and did not update the component list. The last green Installer run is at the commit before 3f7ad8c1.

## Fix

Change line 101 of `THIRD-PARTY-NOTICES.txt` from `System.Security.Cryptography.ProtectedData/9.0.21` to `/10.0.15` (same licence, MIT, same copyright line). Keep the column alignment.

Check that the new version is right: confirm the version in `Directory.Packages.props`, and that no other package still pulls in 9.0.21 transitively (the check reports both directions, so a clean run settles it).

## Test

Build the Release install image and run the check the workflow runs:

```
$image = dotnet msbuild installer/image/InstallImage.csproj -p:Configuration=Release -getProperty:DataphorImageDir
python tools/notices-check/check_notices.py $image.Trim()
```

It must report 0 findings. If the image is not built locally, build it with the commands in `.github/workflows/` for the Installer job.
