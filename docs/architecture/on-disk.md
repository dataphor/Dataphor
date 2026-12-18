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
| `%ProgramData%\Alphora\Dataphor\4\Instances\<name>\Catalog\` | Catalog store file, and the instance's secret key beside it (below) |
| `%ProgramData%\Alphora\Dataphor\4\Instances\<name>\LibraryData\`, `…\Data\`, `…\Log\` | Per-instance library data (documents device), `SimpleDevice` tables, logs |
| `%ProgramData%` and `%AppData%` `…\Alphora\Dataphor\4\Aliases.config` | Machine and user client aliases; the client has always carried the major version here, and `Instances` is a folder beside it. The pair is replaced by a **single** `Aliases.config` in one folder where `DATAPHOR_ALIAS_DIRECTORY` or `AliasManager.AliasDirectory` names one - a private configuration has no machine level to merge over - which is how a portable client, a side-by-side configuration and the user-interface smoke test avoid creating these two folders at all |

## The instance's secret key

`SecretKey.dat`, in the instance's `Catalog` folder, holds the key under which that instance's recoverable back-end passwords are sealed — a device user's and a server link user's, the two the server has to be able to send to a back end as the password they are. It is 32 random bytes protected with the Windows data protection API at machine scope, with an access rule granting the account the server runs as and the machine's administrators; the server creates it the first time something actually seals a secret, so an instance that holds none has no such file.

Three consequences of where it is.

- **It belongs to the instance, not to the machine.** It sits beside the catalog it protects, so `DATAPHOR_INSTANCE_DIRECTORY` and `--instance-directory` move it with everything else an instance writes, and two instances on one machine have two keys.
- **Copying an instance directory must include it.** A copy of the catalog without the key is a catalog whose back-end passwords cannot be recovered, and a rebuild script carrying sealed values replayed on another machine is refused value by value, saying each was sealed by a different instance. Carrying the key file with the instance directory is what a move or a restore **on the same machine** needs; it does not help on another one, the file being protected for the machine that created it, so there each back-end password has to be set again whether the file was carried or not.
- **It is not protection against a local administrator**, who is granted it by the access rule and could read it in any case. What it buys is that the key is no longer in the binaries and no longer in the catalog: a stolen copy of a catalog is no longer readable with a copy of the software. [Security Posture](../users-guide/security-posture.md) states the whole position.
