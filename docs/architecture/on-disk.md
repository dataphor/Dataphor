# On disk

Where a deployment's files live: binaries, libraries, instance configuration, catalog store and client aliases. Part of the [Dataphor architecture](../architecture.md).

`<install>` is `%ProgramFiles%\Alphora\Dataphor 4\` for a product the MSI installed — 64-bit Program Files, and a folder that carries the major version, so that a 3.x installation stays where it is and is untouched by a 4.0 install. The installer also writes the folder it chose to `HKLM\Software\Alphora\Dataphor\4`, value `InstallFolder`, which is where a deployment script should read it from. The same three folders are the build's install image, `artifacts\image\<debug|release>\`, so what is tested is shaped like what is installed.

| Location | Content |
|---|---|
| `<install>\bin\` | Binaries, the native SQLite interop library beside them, and the .NET runtime itself: the installed product is a self-contained publish, so the machine needs no runtime installed first |
| `<install>\Libraries\<Name>\` | Shipped libraries, one folder each, holding the library's own files and the assembly the build copies in. A *sibling* of the binaries' folder, not a child: a server started for an instance the machine does not know registers it with `<install>\Libraries` as its library directory, which resolves only if the binaries are one level down |
| `<install>\docs\` | The product's documentation as Markdown — the three guides, the glossary and the bibliography, with `README.md` as the index. The repository's own documents (architecture, the modernization plan, the migration notes) are deliberately not installed |
| `<install>\LICENSE` | The product licence, the same text the installer's licence page shows |
| `%ProgramData%\Alphora\Dataphor\4\Instances\ServerConfigurations.config` | Instance list (the whole folder is redirected by `DATAPHOR_INSTANCE_DIRECTORY`); every setting in it is documented in [Instance Configuration](../users-guide/dataphor-service.md#instance-configuration) |
| `%ProgramData%\Alphora\Dataphor\4\Instances\<name>\Catalog\` | Catalog store file |
| `%ProgramData%\Alphora\Dataphor\4\Instances\<name>\LibraryData\`, `…\Data\`, `…\Log\` | Per-instance library data (documents device), `SimpleDevice` tables, logs |
| `%ProgramData%` and `%AppData%` `…\Alphora\Dataphor\4\Aliases.config` | Machine and user client aliases; the client has always carried the major version here, and `Instances` is a folder beside it. The pair is replaced by a **single** `Aliases.config` in one folder where `DATAPHOR_ALIAS_DIRECTORY` or `AliasManager.AliasDirectory` names one - a private configuration has no machine level to merge over - which is how a portable client, a side-by-side configuration and the user-interface smoke test avoid creating these two folders at all |
