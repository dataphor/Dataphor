description: A form, control or device that a customer extends in their own assembly can fail to start, because several places in the product look up their built-in pictures and scripts against whichever assembly the object's class happens to live in rather than the one the files are actually in.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Dataphoria/Dataphoria.cs, src/windows/Dataphoria/TextEditor/D4Editor.cs, src/windows/ConfigurationUtility/ApplicationForm.cs, src/windows/ConfigurationUtility/ConfigForm.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, src/windows/DAE.Client.Controls/DBFile.cs, src/engine/DAE/Device.Catalog/CatalogStore.cs
repro: static
severity: edge-case
likelihood: unusual
tradeoffs: Every remaining site is dormant - nothing in this repository extends any of these classes from another assembly - so a maintainer may reasonably wait until a customer extension actually trips one, especially since each of the named projects is being converted anyway and the fix is one line at each site.
----
# A built-in picture or script looked up against the wrong assembly

## What goes wrong

Several classes in the product carry files inside their own assembly - a warning icon, a toolbar bitmap, a SQL or D4 script that seeds a catalog - and read them back at run time. The lookup has to say which assembly to read from, and these places say "the assembly of the class of this object". That is the right answer only as long as nobody derives from the class. Derive from it in a different assembly, as a customer extension would, and the lookup goes to *that* assembly, the file is not there, and the read returns nothing: the object then fails while it is being constructed, usually with a confusing error that names the picture reader rather than the missing file.

This is not new on .NET 10 - it behaves the same way on .NET Framework - and it is not reachable from anything in this repository today, because every class that is derived from here is derived from inside its own assembly.

**It was reached once, which is how it was found.** `ui-controls-port` could not write a test that derived from the data-aware file control, because constructing such a subclass threw. It fixed that control and two design-time forms beside it (see `ticket(implement): ui-controls-port` and the *Forms and the Windows client* entry in `docs/migration-notes.md`). This ticket is the rest of the same fault elsewhere in the tree. `ui-windows-client-assembly` then struck the Windows client's base form from the list below for the same reason: `BaseForm.EmbedErrors` read the warning icon for its error button from `GetType().Assembly`, so a subclass in another assembly threw while embedding the errors a form opened with.

## The rule to hold

Ask the *assembly a known class lives in*, not the assembly of the object's run-time class. In C# that is `typeof(SomeClassInThisAssembly).Assembly`, and `Strings` in the control library is the example to copy. `GetType().Assembly` is wrong for this purpose in any class that can be derived from, which is any public non-sealed one.

**There is one place where the run-time class is the right answer, and it must not be "fixed".** `CatalogStore` reads `Alphora.Dataphor.DAE.SystemStoreCatalog.sql` from the assembly of the catalog *store* object it was given, and each of the three stores (SQLite, MSSQL, PGSQL) embeds its own copy of that file - verified. The rule is therefore about intent, not about the spelling: using the run-time class is correct exactly when each derived class is expected to bring its own copy of the file, and wrong when the file lives in one assembly only. A plain text search cannot tell these apart, which is why this is a ticket rather than a build-time check.

## Where it is

Each of these reads a file that exists in one assembly only, so each breaks a subclass declared elsewhere:

- The IDE: its own image loader, and the D4 editor's.
- The tray configuration tool: the application form's icon and bitmap loader, and the configuration form's window icon.
- The MSSQL and PostgreSQL devices, each reading the `SystemCatalog.d4` and `SystemCatalog.sql` scripts that seed a new catalog. These are the most exposed of the set: a device is a registered class, and deriving from a shipped device in a customer assembly is a supported thing to do.

Two near misses worth reading while the sites are open, neither a file lookup: the server's catalog device and the IDE's about box both report "the version of the assembly of this object's class", which a subclass in another assembly would answer with its own version rather than the product's.

## What done looks like

Every site above names its own assembly through a class in it, the `CatalogStore` case is left alone with a comment saying why it is different, and `docs/migration-notes.md` gains an entry for each class whose subclass starts working - a customer who worked around one of these by overriding the method can drop the override.

Most of the named projects are not converted yet. Converting a project is a reasonable moment to fix its sites in passing; whoever does should strike them from this list rather than leave it claiming more than is left.
