description: A security advisory published on 2026-12-09 covers a Microsoft cryptography package that this build pulls in indirectly, and the automated security check that runs on every push now fails because of it. Raise that package to the fixed version so the check passes again.
architecture: docs/modernization-plan.md#ws11-security
files: Directory.Packages.props, src/engine/Server/Server.csproj
difficulty: easy
repro: verified
----
# Pin Microsoft.Bcl.Cryptography to 10.0.16

CI's *Audit packages for known vulnerabilities* step (the gate described under *The dependency audit* in `AGENTS.md`) fails the Debug job of `Build and test` on a transitive package. Every push fails until this lands, which hides any real regression behind it, so this ticket runs first.

- Advisory: https://github.com/advisories/GHSA-jhxf-6qff-p2jg, **CVE-2026-128145**, severity **High** (CVSS 7.5). Microsoft's own title is ".NET Denial of Service Vulnerability": JSON and CBOR input that costs far more CPU to validate than its size suggests. It is a .NET-wide servicing advisory rather than a bug in one library - it also names `System.Text.Json`, `System.Formats.Cbor` and the `Microsoft.NETCore.App.Runtime.*` packages.
- Affected: `Microsoft.Bcl.Cryptography` **10.0.0 through 10.0.15**, patched in **10.0.16**. (The 11.x line is affected at 11.0.0 and patched in 11.0.1; this repository is not on it.)

## What was measured, 2026-12-09

Reproduced locally from a clean tree at `5cd08e2c`: `dotnet list Dataphor.slnx package --vulnerable --include-transitive` reports `Microsoft.Bcl.Cryptography 10.0.2 High` in **32 of the 50 projects** in the solution, for both `net10.0` and `net10.0-windows`. It is the only package the audit reports; nothing else in the restore graph is flagged.

`dotnet nuget why Dataphor.slnx Microsoft.Bcl.Cryptography` shows it entering through two direct references, both declared in `Directory.Packages.props`:

```
CoreWCF.Primitives 1.9.2 -> Microsoft.IdentityModel.Tokens 8.19.1 -> Microsoft.Bcl.Cryptography 10.0.2
Microsoft.Data.SqlClient 7.1.2 -------------------------------------> Microsoft.Bcl.Cryptography 10.0.2
```

**Raising either direct package does not fix it**, which is why this ticket pins the transitive package instead. Both were checked against nuget.org's own package metadata:

- `Microsoft.Data.SqlClient` **8.0.0** (the newest release, published 2026-11-26) asks for `Microsoft.Bcl.Cryptography [10.0.15, )` for `net10.0`. A range with only a lower bound resolves to exactly that version, so 8.0.0 would land on 10.0.15 - still inside the affected range. It is also a major bump that splits the client into new `Microsoft.Data.SqlClient.Extensions.Abstractions` and `.Internal.Logging` packages and pulls `Microsoft.Extensions.Caching.Memory` in; none of that belongs in a CI-unblocking fix.
- `Microsoft.IdentityModel.Tokens` **8.25.0** (the newest release) still asks for `Microsoft.Bcl.Cryptography 10.0.2`. `CoreWCF.Primitives` is already on 1.9.2, the newest release, for the reason recorded beside it in `Directory.Packages.props`.

### The pin was tried and it works

Applied experimentally and then reverted, so this ticket starts from a clean tree. One `PackageVersion` entry for `Microsoft.Bcl.Cryptography` 10.0.16 plus **one** `PackageReference` to it in `src/engine/Server/Server.csproj`:

- `dotnet restore Dataphor.slnx` completes with no `NU1xxx` warning and no error.
- `dotnet list Dataphor.slnx package --vulnerable --include-transitive` reports **nothing at all** - all 32 projects clear.
- `dotnet list Dataphor.slnx package --include-transitive` shows `10.0.16` resolved in all 32 projects, one of them as the direct reference.
- `dotnet build libraries/Connection/Source/DAE.Connection.csproj` (which reaches the engine `Server` project) succeeds: 0 errors, 104 warnings, all of them the pre-existing `CA1416` platform warnings in `OLEDBConnection.cs`, and no NuGet warning.

One reference is enough because every project that reaches this package reaches it through the engine `Server` project, directly or through a chain of project references. A `PackageReference` flows to a project's consumers and NuGet takes the highest requested version, so 10.0.16 beats the 10.0.2 that `CoreWCF.Primitives` and `Microsoft.Data.SqlClient` keep asking for - including inside `libraries/Connection/Source/DAE.Connection.csproj`, which references `Microsoft.Data.SqlClient` itself and still resolved 10.0.16 without a reference of its own. Verify this rather than assume it: the audit output above is the check.

### Why not the two alternatives

- **Turning on `CentralPackageTransitivePinningEnabled`** is rejected by the comment that sits on that property today, and the comment is right: it would pin *every* transitive package repository-wide, including the `Microsoft.AspNetCore.*` 2.3.10 assemblies that `src/engine/Server` and `src/engine/Server.Hosting` deliberately replace with the in-box ASP.NET Core 10 ones through a `FrameworkReference`. That property stays `false`; its comment ends with "Turn it on only if a transitive version has to be forced somewhere a framework reference cannot reach", and a direct `PackageReference` reaches here fine.
- **Declaring the reference in `Directory.Build.props`** would add the package to all 50 projects, including ones with no crypto anywhere in their graph, and put an assembly in their output that nothing there needs.

### What the pin adds to the graph: nothing

`Microsoft.Bcl.Cryptography` 10.0.16 declares **no dependencies** for `net10.0` (read from its nuspec on nuget.org; the `net462`, `net8.0` and `netstandard` groups want `System.Formats.Asn1`, which `net10.0` does not). So the pin brings in exactly one assembly and no new transitive edges.

### Runtime layout

`Microsoft.Bcl.Cryptography.dll` already ships: it is in `artifacts/bin/DAE.Service/release_win-x64/`, and the installer's bind-tracking file lists it as an input from the image's `bin` folder. The file name is unchanged, so the install image gains and loses no file; only the file's contents change. Its identity does change - `AssemblyVersion` goes 10.0.0.2 to 10.0.0.16 and `FileVersion` 10.0.225.61305 to 10.0.1626.57010 - and the assemblies built against the old one (`Microsoft.Data.SqlClient` 7.1.2, `Microsoft.IdentityModel.Tokens` 8.19.1) bind to the higher version without a redirect on .NET, which resolves by simple name through `deps.json`. There is exactly one copy in the flat library folder either way, so the two-versions-of-one-assembly failure the `Npgsql` note in `Directory.Packages.props` describes does not apply here. Confirm that with the tests below rather than on this reasoning alone.

## Migration note

Probably none, but make the call explicitly rather than skipping the question. The only thing an outside party could notice is the version of a bundled third-party assembly in the installed `bin` folder; no Dataphor type, operator, class name, error code, file format or contract changes, and an extension compiled against 10.0.0.2 keeps loading. If you decide an entry is warranted, `docs/migration-notes/deployment-and-hosting.md` is the page that owns what ships in the image, and `python tools/docs-migration-notes/check_notes.py` validates it.

## Tests

No new test. This is a package-version change with no behaviour of its own to characterize, and nothing here is a Dataphor code path - the project's testing rule asks for a characterization test when a subsystem's behaviour is ported or changed, and for a bug's reproduction, and the reproduction of *this* bug is the audit command itself, which is already a CI gate. What the existing fixtures are for here is proving the new assembly still loads and the crypto path through it still works.

Run, per the fix/implement rule of targeted tests only:

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests/DAE.Server.Tests.csproj --no-build --filter "FullyQualifiedName~SQLiteStoreContractTests|FullyQualifiedName~MSSQLStoreContractTests|FullyQualifiedName~PGSQLStoreContractTests|FullyQualifiedName~ConnectionSecurityModeTest|FullyQualifiedName~MSSQLStoreConnectionStringTest"
```

`SQLiteStoreContractTests` runs with no external server. `MSSQLStoreContractTests` needs `DATAPHOR_TEST_MSSQL` and `PGSQLStoreContractTests` a PostgreSQL server; both skip cleanly without one, and skipping is an acceptable outcome - say so in the handoff. `ConnectionSecurityModeTest` is the transport-security fixture (`tests/DAE.Server.Tests/ConnectionSecurityModeTest.cs`).

## TODO

- Add a `PackageVersion` entry for `Microsoft.Bcl.Cryptography` at `10.0.16` to `Directory.Packages.props`, in the alphabetical position between `ICSharpCode.TextEditorEx` and the Roslyn pair. Write the comment above it the way every other entry in that file is commented: that this is a transitive dependency of `Microsoft.Data.SqlClient` and of `CoreWCF.Primitives`'s `Microsoft.IdentityModel.Tokens`, that 10.0.16 is the first version outside CVE-2026-128145 (GHSA-jhxf-6qff-p2jg; 10.0.0 through 10.0.15 affected), that neither direct package has a release asking for a patched version - naming what SqlClient 8.0.0 and IdentityModel.Tokens 8.25.0 ask for - and that the pin takes the form of a direct `PackageReference` because `CentralPackageTransitivePinningEnabled` stays off for the reason given at the top of the file.
- Add `<PackageReference Include="Microsoft.Bcl.Cryptography" />` to the existing `ItemGroup` in `src/engine/Server/Server.csproj` that holds `CoreWCF.Primitives` and `Microsoft.Data.SqlClient`. Comment it where it sits: it is there to force the version, not because this assembly's code calls into it, so nobody later removes it as unused. That project file keeps its UTF-8 byte-order mark and CRLF line endings; `Directory.Packages.props` has CRLF and no byte-order mark.
- Restore, then read both audit reports from `AGENTS.md` rather than their exit codes, which are always zero: `dotnet list Dataphor.slnx package --vulnerable --include-transitive` must print no package at all, and `dotnet list Dataphor.slnx package --deprecated --include-transitive` must not have gained an entry. This machine has extra package sources configured, which `AGENTS.md` warns can differ from CI's nuget.org-only restore; the vulnerable finding was reproduced here with them in place, so the report is reliable for this package.
- Confirm `dotnet list Dataphor.slnx package --include-transitive` resolves `10.0.16` in all 32 projects, not only the one carrying the reference.
- Build the solution and run the targeted test command above. Record in the handoff which fixtures ran and which skipped for want of a database server.
- Decide the migration-note question above, and say which way you went and why in the handoff.
