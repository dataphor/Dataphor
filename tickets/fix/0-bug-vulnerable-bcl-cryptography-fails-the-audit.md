description: A security advisory published on 2026-12-09 covers a package the build pulls in indirectly, Microsoft.Bcl.Cryptography 10.0.2, and CI's dependency audit now fails every Debug build on it. Raise the package to a version the advisory does not cover.
architecture: docs/modernization-plan.md#ws11-security
files: Directory.Packages.props, .github/workflows/build.yml
----
# CI's dependency audit fails on Microsoft.Bcl.Cryptography 10.0.2

**Found by the gardener, 2026-12-09 19:45.** The Debug job of `Build and test` failed at `da9a1635` (run 48453583970) in the step *Audit packages for known vulnerabilities*, which is the gate described under *The dependency audit* in `AGENTS.md`. The code at that commit is not the cause. The last green Debug audit was at `8cdd9847`, and nothing between the two commits changed a package. The advisory itself is new:

- `Microsoft.Bcl.Cryptography` **10.0.2**, severity **High**, https://github.com/advisories/GHSA-jhxf-6qff-p2jg
- It reaches 33 projects transitively: the client, server, stores, hosts, libraries, the Windows programs and the test projects, for both `net10.0` and `net10.0-windows`.

Every push fails CI until this is fixed, which hides any real regression behind it, so this ticket goes ahead of the queue.

## What to do

1. Find which direct references bring `Microsoft.Bcl.Cryptography` in (`dotnet nuget why Dataphor.slnx Microsoft.Bcl.Cryptography`), and find the first patched version the advisory names.
2. Prefer raising the direct package that brings it in, if a release of that package already depends on a patched version. If none does, add a pin for `Microsoft.Bcl.Cryptography` itself. `Directory.Packages.props` has `CentralPackageTransitivePinningEnabled` set to false, so a pin means adding a direct `PackageReference` where it is needed, or turning transitive pinning on. Read that file's comments first: they record why each version is held where it is, and why transitive pinning is off. Record the reason for whichever choice you make, beside the version.
3. Run both audit commands from `AGENTS.md` locally, and read their output rather than trusting the exit code. Then build, and run the tests nearest the changed dependency (the store contract and the transport-security fixtures, if the package is in the crypto path they use).
4. If raising the package changes a runtime file in the layout or the install image, that is expected. The image build's layout-superset check covers it.

No migration note is needed unless a shipped assembly's dependency changes in a way an extension author would see.
