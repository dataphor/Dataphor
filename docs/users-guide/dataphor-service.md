# Dataphor Service

## Summary

The Dataphor Service allows the Dataphor Server to be run as a Microsoft Windows Service. When hosted as a service, the Dataphor Server can be started and stopped using the Services Manager in the Microsoft Windows environment, or by using the Service Configuration Utility. This utility also allows the various settings of the Dataphor Server to be configured for the service.

This chapter is intended mainly for Dataphor administrators, but the material would be helpful for developers as well. The discussion assumes that the material covered in the first chapter is understood.

## Starting the Dataphor Service

The Dataphor Service can be started from within the Windows service configuration manager snap-in, or from the Dataphor Service Configuration Utility. Information about errors that occur while starting the Dataphor Server appear in the "System" or "Dataphor" event logs. These logs can be viewed using the Event Viewer in the Microsoft Windows environment. This application is available on the Administrative Tools sub-menu of the Start menu in Microsoft Windows.

## Manual Installation

The Dataphor Service is installed automatically by the Dataphor installer, except on a machine where a service of the same name is already registered; [Installing Dataphor](installing-dataphor.md) says what the installer registers and what to do in that case. However, it can also be installed manually by executing `DAEService.exe` with a parameter of `-i` as follows:

```text
DAEService.exe -i
```

Once the service is installed, it will appear in the list of items visible from the Windows service configuration snap-in in Windows. The service can then be managed like any other Microsoft Windows Service, or using the Dataphor Service Configuration Utility.

## Installing Multiple Instances

One computer can run several Dataphor Server instances side by side, from one set of binaries. Each instance has its own entry in the machine instance list and needs its own port number, catalog directory and library directory. To add one:

- From an elevated command prompt, in the directory holding the Dataphor binaries, register a service for the new instance:

  ```text
  DAEService.exe -i -name "Instance 2"
  ```

  This registers an additional Windows service, named `Alphora Dataphor (Instance 2)`, whose command line names the instance.

- Configure the instance. Use the Service Configuration Utility, or edit the instance's entry in `ServerConfigurations.config`, in the `Alphora\Dataphor\4\Instances` folder under the all-users application data directory (the folder carries the major version, so an installation of an earlier major version on the same machine has its own and the two do not interfere). The port number must be unique on the machine, and the catalog and library directories must not be shared with another instance; the library directory of an existing instance can be copied for the new one. Every setting in that file is described under [Instance Configuration](#instance-configuration).

- Start the service. The instance can also be run in a console window first, without starting the service, by running the following in the directory holding the binaries:

  ```text
  DAEService.exe -run -name "Instance 2"
  ```

  Press Ctrl+C to stop it. `DAEServer.exe` is the same program under another name and takes the same switches.

An instance can be run without writing its log, by setting the environment variable `DATAPHOR_SERVER_LOGGING` to `off` before starting either program. It takes `on` and `off`; unset, or set to `on`, a server logs as it always has. With logging off the instance writes no `Log` folder, and an elevated session creates no `Dataphor Server` event-log source and the server writes no Windows event-log entries — which is what it is for: trying a configuration out, or running a server from a script, on a computer that is to be left unmarked. A server whose logging the variable turned off says so as it starts, so an instance with no log says why it has none; so does one whose value was not understood, which logs as usual rather than refusing to start. What the variable does not turn off is the host program's own lifecycle lines — the instance starting, started, stopping and stopped — which a console session prints to its window and an instance running as a Windows service still writes to the `Dataphor` event log where that source already exists. The variable affects only the processes that have it set, and is inherited by the processes they start; the same decision is `--logging` on [`dataphor server run`](command-line-tools.md#dataphor-server-run), which wins over the variable where it is given.

## Instance Configuration

A computer's Dataphor Server instances are listed in one file, `ServerConfigurations.config`. It is an XML file with one entry per instance, carrying that instance's settings as attributes. The Service Configuration Utility edits it, the Dataphor Server reads it when an instance starts, and it can be edited by hand with any text editor.

### Where the file is

The file lives in the `Alphora\Dataphor\4\Instances` folder under the all-users application data directory, normally:

```text
%ProgramData%\Alphora\Dataphor\4\Instances\ServerConfigurations.config
```

There is one such file per computer, shared by every instance on it. The folder name carries the major version, so an installation of an earlier major version on the same computer keeps its own list and the two do not interfere. The folder is created the first time a Dataphor program looks for the list; the file itself appears the first time something saves it.

A single process can be pointed at a different folder by setting the environment variable `DATAPHOR_INSTANCE_DIRECTORY` before it starts. The variable names the folder that holds both the instance list and — unless the instance overrides it — each instance's own data, so a process started with it set reads a list of its own and writes its catalog, logs and device data below that folder, leaving the computer's own list and data untouched. That is how a server is run for testing, or a configuration tried out. The variable affects only the processes that have it set: a server, the Service Configuration Utility and any client that is to see the same list must all be started with the same value.

Two things the variable does not move. The first is the library directory: an entry the server creates in a redirected list is still pointed at the installation's `Libraries` folder, and a running server writes into whichever library directory it is given, so a server meant to leave the installation alone has to be given a library directory of its own as well. The second is the listener: a redirected server that hosts the listener answers out of the list it read itself, so if it takes the computer's listener port it offers its own private instances to every client on the computer. Give such a server `shouldlisten` of `False`, or start it only while the computer's own listener is already running.

### When the file is read and written

An instance's settings are read when that instance starts, and not again. A change to the file takes effect the next time the instance is restarted.

Four things write the file: the Service Configuration Utility, when a configuration is accepted; the instance editor reached from a client's connection-alias dialog; the Dataphoria IDE, when it creates a local instance to work against; and the Dataphor Server itself. A server started for an instance that has no entry in the list **adds one with default settings and saves the file**. That is what makes a first start produce a working instance with no configuration at all. It is also why a mistyped instance name leaves behind an unwanted entry: the server does not report an unknown instance, it creates one.

The listener service — the service that tells a client which port a named instance is on — answers out of this file and not out of the set of running servers. An entry is therefore visible to a client browsing the computer's instances whether or not a server for it is running, and the port the client is given is the port recorded in the entry.

### The settings

Attribute names in the file are all lower case. The defaults below are what the server uses when a setting is absent or empty; an entry that the server or the Service Configuration Utility creates is written with the values noted as such.

| Setting | Default | What it sets |
|----|----|----|
| `name` | none; required | The instance's name |
| `portnumber` | 8061 in an entry the server or the Service Configuration Utility creates; 0 when absent | The TCP port the instance serves clients on |
| `shouldlisten` | `True` | Whether this server also hosts the computer's listener |
| `overridelistenerportnumber` | `0`, meaning the standard listener port 8060 | The port the listener is hosted on |
| `librarydirectories` | the installation's `Libraries` folder in an entry a Dataphor program creates; the `Libraries` folder beside the binaries when empty | Where the instance looks for libraries |
| `instancedirectory` | empty, meaning a folder named after the instance beside the instance list | Where the instance writes its own data |
| `catalogstoreclassname` | empty, meaning the SQLite store | Which store holds the instance's catalog; a SQL Server and a PostgreSQL store also ship |
| `catalogstoreconnectionstring` | empty, meaning `DAECatalog.sqlite` in the instance's `Catalog` folder | How the catalog store connects |
| `devicesettings` | none | Per-instance device properties; see below |
| `requiresecureconnection`, `requiresecurelistenerconnection` | `False` | Whether the instance refuses to start unless its connections are encrypted |
| `securetransport` | `False` | Whether this instance serves its connections encrypted |
| `certificatestorelocation` | `LocalMachine` | Which of the computer's certificate stores the server's certificate is in; `LocalMachine` or `CurrentUser` |
| `certificatestorename` | `My` | Which store inside that location, by name; `My` is the personal store |
| `certificatethumbprint` | empty | The certificate to serve with, named exactly |
| `certificatesubjectname` | empty | The name the certificate is issued to, used when no thumbprint is given |

**Name** (`name`). What identifies the instance: to the `-name` switch on the server's command line, to a client's connection alias, and to the listener. Names are matched without regard to letter case and must be unique within the file. An entry with no name, or with a name an earlier entry already used, is ignored when the list is read, and so is everything else in that entry. A server started with no `-name` switch hosts the instance named `Dataphor`. The Dataphoria IDE, started on a computer whose list is empty, creates an instance named `LocalInstance` on port 8062 and runs it inside its own process.

**Port number** (`portnumber`). The TCP port the instance listens on for client connections. An entry created by the server or the Service Configuration Utility is given 8061. Because several instances can run on one computer, each needs a port of its own, so a second instance has to be given one. The setting has no default of its own: an entry written by hand without it is read as port 0, which is not a port a client can be directed to. Always give one.

**Should listen** (`shouldlisten`). Whether this server, as it starts, also hosts the computer's listener service. `True` unless set otherwise. One listener serves every instance on the computer, which is why its port is fixed, so only the first server to start gets it; the others record in their logs that the port was already in use, which is normal and harmless. Setting this to `False` keeps an instance from ever hosting the listener — useful where a particular instance must not open the shared port — but it does not hide that instance, because the listener answers out of the instance list and so reports every instance in the file. On a computer where no process hosts the listener, clients cannot look instances up by name and must be configured with the instance's host and port directly.

**Override listener port number** (`overridelistenerportnumber`). The port the listener is hosted on when this instance hosts it. `0`, the default, means the standard listener port, 8060. Change it only where 8060 cannot be used, and then change it for every instance and every client on the computer: there is one listener per computer, and a client looking up an instance by name looks on the port it was configured with.

**Library directories** (`librarydirectories`). The folder — or folders, separated by semicolons — the instance searches for available libraries; each sub-folder holding a library descriptor counts as an available library. An entry created by the server or the Service Configuration Utility is given the `Libraries` folder of the installation. When the setting is empty, the instance uses the `Libraries` folder beside its own binaries. An entry that is not a full path is taken as relative to the folder the binaries are in. A running server **writes into its library directory**: it creates folders there and can rewrite library descriptors. A directory that does not exist is created rather than reported, so a mistyped path produces a new empty folder instead of an error, and two instances must never be given the same directory.

**Instance directory** (`instancedirectory`). The folder the instance writes everything of its own into: `Catalog\` for the catalog store file, `Log\` for its logs, and `Data\` and `LibraryData\` for the data its devices persist. Empty, the default, means a folder named after the instance inside the folder that holds the instance list — normally `%ProgramData%\Alphora\Dataphor\4\Instances\<instance name>`. A value that is not a full path is taken as relative to that same folder. Give a full path to put an instance's data somewhere else, for example on another volume.

**Catalog store class name** (`catalogstoreclassname`). Which store keeps the instance's own catalog. Empty, the default, means the SQLite store that ships with Dataphor, and that is what almost every instance should have. A value here is an assembly-qualified .NET class name; a name the server cannot load stops the instance from starting, with error 115107 naming the class. A name belonging to the SQL Server Compact store of earlier releases stops the start with error 115108: that store is no longer supported. The remedy is to clear this setting and the connection string, so that the instance uses the SQLite store, and rebuild the catalog from the application's own scripts.

Two stores other than SQLite ship, for a deployment that must keep its catalog in a database server rather than in a file. The first is for SQL Server:

```xml
<serverconfiguration name="Reporting" portnumber="8071"
	catalogstoreclassname="Alphora.Dataphor.DAE.Store.MSSQL.MSSQLStore,Alphora.Dataphor.DAE.MSSQL"
	catalogstoreconnectionstring="Data Source=SQLHOST;Initial Catalog=DataphorReporting;Integrated Security=SSPI" />
```

The database named in the connection string is created by the server if it is not there, so the account the server runs as needs the right to create it, or the database should be created in advance. Three things to know about this store. It always sets `MultipleActiveResultSets=True` on its connections, whatever the connection string says, because the catalog reads one of its tables while a read of another is still open and SQL Server refuses that otherwise; leave the keyword out of the connection string. Its text columns are written as Unicode, so non-ASCII characters in catalog object, library or user names are safe; a catalog written by a build before release 4.0 wrote them through `varchar` parameters, which stored a question mark in place of every character the database's code page had no room for, and nothing converts those question marks back. And it adds `Encrypt=False` when the connection string mentions neither `Encrypt` nor `TrustServerCertificate`, because the SQL Server client this release uses would otherwise encrypt the connection and then refuse a server whose certificate this machine does not trust - which a connection string written for release 3 never had to say anything about. To encrypt the catalog connection instead, say so and the default gives way: add `Encrypt=True` for a server whose certificate is trusted, or `Encrypt=True;TrustServerCertificate=True` to encrypt without checking it. Which SQL Server versions this store and the SQL Server device have been measured against is below, under [Which SQL Server versions work](#which-sql-server-versions-work).

The second is for PostgreSQL:

```xml
<serverconfiguration name="Reporting" portnumber="8071"
	catalogstoreclassname="Alphora.Dataphor.DAE.Store.PGSQL.PostgreSQLStore,Alphora.Dataphor.DAE.PGSQL"
	catalogstoreconnectionstring="Host=PGHOST;Port=5432;Database=dataphorreporting;Username=dataphor;Password=secret" />
```

The database named in the connection string is created by the server if it is not there, through a connection to the stock `postgres` database that every installation has, so the login needs the right to create a database, or the database should be created in advance. Four things to know about this store. Its connection string is the PostgreSQL driver's own, and **a keyword the driver does not recognise fails the connection** rather than being ignored, so check one written for an older driver against [the driver's documented keywords](https://www.npgsql.org/doc/connection-string-parameters.html); the device has the same property, and the keywords are the same. Its text is stored as the database's encoding, normally UTF-8, so non-ASCII characters in catalog object, library or user names are safe — but a text value containing a NUL character cannot be stored at all, because the server refuses the byte; nothing the engine writes to a catalog contains one. Nothing about encryption was measured, as for the device: the servers this store was measured against accept unencrypted connections, which is what the driver then uses, and a server that requires TLS needs the driver's own keyword (`SSL Mode=Require`) in this connection string. And this store opens one catalog cursor at a time where the other two keep finished cursors open and reuse them, so each catalog read does a little more work; that difference has not been measured against a large catalog. The PostgreSQL versions it was measured against are below, under [Which PostgreSQL versions work](#which-postgresql-versions-work).

SQLite remains the recommendation for every deployment that does not specifically need the catalog in a database server.

**Catalog store connection string** (`catalogstoreconnectionstring`). How the catalog store connects. Empty, the default, means the catalog is kept in a file named `DAECatalog.sqlite` in the `Catalog` folder of the instance directory. In a value given here, the token `%CatalogPath%` is replaced with that `Catalog` folder, which is the way to vary this setting without writing an absolute path into it: `Data Source=%CatalogPath%\DAECatalog.sqlite` is the default spelled out. Leave it empty unless the catalog file has to live somewhere other than its default place, or a store other than SQLite is in use.

**Require secure connection**, **require secure listener connection** (`requiresecureconnection`, `requiresecurelistenerconnection`). `False` unless set otherwise. These two say *do not serve at all unless the connection is encrypted*, where `securetransport` below says *serve encrypted*; the two halves are separate so that an instance can be given a certificate before anything is made to depend on it. **An instance that sets one of these and has nothing encrypting its connections does not start.** It refuses before it opens a port, writing to its own log a message that names the setting, this file, and the two ways out: set `securetransport` and name a certificate, which is the remedy the refusal is really about; or remove the setting from the instance, which changes nothing else about how the instance runs. `requiresecurelistenerconnection` is refused in the same way on an instance that sets `shouldlisten` to `False` and so hosts no listener at all, because what it requires to be encrypted is the connection a *client of this instance* makes, and a client that found this instance through the computer's listener is the case it is about. An instance whose server is hosted by a program of your own that supplies a binding with transport security of its own (`DataphorServiceHostHooks.BuildBindingCall`, with the matching `DataphorServiceUtility.BuildBindingCall` in every client) is left alone by this check, Dataphor having no way to know what such a channel protects; that is what a deployment whose channel these settings cannot describe does.

**There is one exception, and it is worth knowing.** One listener serves the whole computer, so only the first server to start gets its port. An instance that sets `requiresecurelistenerconnection` *and* `securetransport` — a consistent configuration, whose own listener would be encrypted — but which is not the one hosting the computer's listener **warns and starts**, rather than refusing. That happens two ways: the listener port is already in use, or the instance sets `shouldlisten` to `False` and asks to host no listener at all. Either way its own listener is not running, another instance's is, and it has no way to tell whether that one is encrypted; the warning it writes says exactly that, beside the ordinary line about the port where there is one. This is the only place where a setting named *require* does not stop the instance, and it is deliberate: refusing to start the second instance on a computer would be the worse failure of the two.

**Secure transport** (`securetransport`), and the certificate (`certificatestorelocation`, `certificatestorename`, `certificatethumbprint`, `certificatesubjectname`). `False` unless set otherwise. Set `securetransport` to `True` and name a certificate, and the instance serves its connections **encrypted**: its own two endpoints, and the computer's listener where this instance hosts it. One certificate covers both, because one computer's listener and its instances are the same computer and one certificate names it. Nothing else about the instance changes — who may connect is still the ordinary Dataphor login, and the client proves nothing about itself to the server. All five are editable rather than only settable by hand: they are the **Transport Security** box of the instance editor, which the [Service Configuration Utility](#service-configuration-utility) and a client's connection-alias dialog both open. Every client of this instance has to be set to connect encrypted as well - an unencrypted client cannot reach an encrypting server at all - so change both ends together; see [Out-of-process aliases](aliases.md#out-of-process-aliases).

The certificate comes from **the computer's own certificate store** and from nowhere else: there is no setting for a certificate file, because such a file's private-key password would have to be written into this one, which is world-readable. So the certificate has to be imported into the store first. `certificatestorelocation` says which of the two stores (`LocalMachine`, the default, or `CurrentUser`), and `certificatestorename` says which store inside it (`My`, the personal store, by default; any store an administrator created can be named here). Prefer `LocalMachine`: a Windows service normally runs as the computer rather than as a person, and a person's store is unreadable from it.

Name the certificate either exactly, with `certificatethumbprint`, or by the name it is issued to, with `certificatesubjectname`. A thumbprint copied out of the Windows certificate dialog can be pasted in as it stands — the spaces it puts between byte pairs, the invisible mark it puts at the front and its letter case are all disregarded. A subject name matches the name the certificate is issued to, or its whole subject (`CN=host, O=Example`), compared without regard to letter case and **not** as a substring, so `example.com` does not match a certificate issued to `test.example.com`. Where several certificates in the store carry that name — which is the ordinary state of a store during a renewal — the instance serves with the one that expires latest among those currently valid, and writes to its log which one it took. Where both settings are given the thumbprint wins, and the log says the subject name was ignored.

**An instance that sets `securetransport` and cannot load its certificate does not start.** That is deliberate: serving unencrypted connections out of a configuration that asked for encryption is worse than not starting, because nobody would find out. There are five refusals, each naming what to do about it, and each written to the instance's log as well:

| Error | What it means | What to do |
|----|----|----|
| 106224 | `securetransport` is set and neither `certificatethumbprint` nor `certificatesubjectname` names a certificate | Set one of the two, or clear `securetransport` |
| 106225 | The store holds no certificate of that thumbprint or that name | Import the certificate into the store the message names, or correct the store, the thumbprint or the subject name |
| 106226 | The certificate is there but has no private key at all — only its public half was imported, which is what importing a `.cer` file leaves | Import the `.pfx` file, which carries the private key with it |
| 106227 | The certificate and its private key are both there, and **the account the service runs as has no permission on the key** | Grant it: in the Certificates console, right-click the certificate, All Tasks, Manage Private Keys, and add the account the service runs as with read permission. This is the usual first-run failure, a certificate an administrator imported by hand granting only that administrator |
| 106228 | The certificate has expired, or is not valid yet; the message carries both of its dates | Renew it, or name a certificate that is currently valid |

Inside the last thirty days of a certificate's validity the instance also writes a warning to its log on every start, naming the date it expires. That is the only notice before an expiry takes the instance down, so a monitoring setup that watches the server's log is worth having wherever `securetransport` is used.

An instance whose server is hosted by a program that supplies its own binding (`DataphorServiceHostHooks.BuildBindingCall`, above) is left entirely alone: none of these five settings is read and nothing is refused. The two arrangements must not be mixed — a program that replaced the binding did so because the product could not do what it needed.

**The administrator password warning.** Not a setting, but the other thing a server says about its own security as it starts, and it is worth knowing before the first warning arrives. The built-in `Admin` user is created with **no password** when an instance's catalog is first created, and no right can ever be revoked from `Admin`, so an instance nobody has given it a password accepts a full-rights login from anyone who can reach its port. A server whose `Admin` account still has no password therefore writes a warning to its own log every time it starts, naming the ways to set one: run `dataphor server set-admin-password --instance <name>` against the stopped instance (see [Command-Line Tools](command-line-tools.md#dataphor-server-set-admin-password)), execute `SetPassword('Admin', '<the password>')` against the running one, or edit the `Admin` user in Dataphoria's Manage Users form (see [Security](dataphoria-security.md)). An instance the Windows service created - which is every instance an installation starts with, the service's first start being what creates the instance's catalog - is in exactly that position: that start runs under the service's own account with nobody to ask, so it creates `Admin` with no password and the instance warns about it from then on. A password can only be chosen by the start that *creates* the catalog, so there is nothing to set beforehand and nothing the service could have been told. Once it has a password the warning stops at the next start. Nothing is refused in the meantime - logging in as `Admin` with no password keeps working exactly as it did - so an instance is not taken down by an upgrade over this, and giving the account a password stays the operator's own decision. This warning and the secured-connection one above are two of the things [Security Posture](security-posture.md) gathers: what a deployment of this release does and does not protect, and what to do about each.

### Device settings

A device is the object that maps a library's tables onto an external database server or onto memory, and the connection details it needs usually differ between a production instance and a test one. Instead of editing the application's D4, those details can be given per instance as device settings.

Each setting names a device, one property of that device, and the value to give it. Settings are written as elements inside the instance's own element:

```xml
<serverconfiguration name="Reporting" portnumber="8071">
	<devicesettings.devicesetting devicename="MyLibrary.MyDevice" settingname="DatabaseName" settingvalue="ReportingCopy" xmlns="Alphora.Dataphor.DAE.Schema,Alphora.Dataphor.DAE" />
</serverconfiguration>
```

A device's settings are applied as that device starts. The device name has to be spelled as the catalog spells it, library qualifier included, and is matched exactly, letter case and all; the property is one of the device's own published properties, which differ from one kind of device to another — a SQL device, for instance, takes `ServerName` and `DatabaseName`. A setting that cannot be applied, because the property is unknown or will not take the value, is written to the instance's log as error 113248 and the device starts anyway: a mistyped setting shows up as a device behaving as though the setting were absent, not as a failure to start. A setting naming a device the instance never starts is never applied.

### An example

```xml
<?xml version="1.0" encoding="utf-8"?>
<instanceconfiguration xmlns:bop="www.alphora.com/schemas/bop" xmlns="Alphora.Dataphor.DAE.Server,AlphoraDataphorServer">
	<serverconfiguration catalogstoreclassname="" catalogstoreconnectionstring="" instancedirectory="" librarydirectories="C:\Program Files\Alphora\Dataphor 4\Libraries" name="Dataphor" portnumber="8061" />
	<serverconfiguration catalogstoreclassname="" catalogstoreconnectionstring="" instancedirectory="D:\Dataphor\Reporting" librarydirectories="D:\Dataphor\Reporting\Libraries" name="Reporting" portnumber="8071" shouldlisten="False">
		<devicesettings.devicesetting devicename="MyLibrary.MyDevice" settingname="DatabaseName" settingvalue="ReportingCopy" xmlns="Alphora.Dataphor.DAE.Schema,Alphora.Dataphor.DAE" />
	</serverconfiguration>
</instanceconfiguration>
```

This is the shape the writers produce and the shape a hand edit should keep: one `serverconfiguration` element per instance, attribute names in lower case, and the `xmlns` declarations left as they are. A setting whose value is the default for it may be missing altogether, as `shouldlisten` is from the first entry above.

### Upgrading from a file an earlier release wrote

An instance list written by an earlier release is read as it stands; there is no conversion step. Two things are worth knowing about it.

A setting the current server no longer has is ignored, and every other setting on that instance is still read — the file is not rejected and nothing else in it is lost. A file written by release 3.1 is likely to carry two such settings, `useserviceconfiguration` and `allowsilverlightclients`, neither of which exists any more.

Such a setting is then gone from the file the next time anything saves it, because a save writes out the settings the server has, not the ones it read. The same save also drops any setting whose value is the default for it — `shouldlisten`, `overridelistenerportnumber`, `requiresecureconnection`, `requiresecurelistenerconnection`, `securetransport`, `certificatestorelocation`, `certificatestorename`, `certificatethumbprint` and `certificatesubjectname` are written only when they differ from the defaults above — and drops any entry that could not be read, such as one whose name duplicated another's. Keep a copy of the old file if its contents matter.

A file naming the SQL Server Compact catalog store of an earlier release will not start; see the catalog store settings above. Catalogs are rebuilt from the application's own scripts rather than migrated.

## Comparing and sorting in a database

**When Dataphor hands a comparison, a sort or a range check to the database that holds a table, the database's own rules decide the answer.** They are not always Dataphor's. This is what release 3.1 did, and it is kept on purpose: changing it would change which rows an application finds. The reasons and the alternatives are in `docs/architecture/devices/whose-answer-a-device-gives.md` in the source repository. What an application gets:

- **Text follows the database's collation.** Dataphor treats `Smith` and `SMITH` as different text. A database on a case-insensitive collation, which a stock SQL Server uses, treats them as the same: a restriction finds both, a join matches them, and a key refuses the second. The collation also decides the order text comes back in, and what `Max` and `Min` over text answer.
- **SQL Server ignores blanks at the end of text**, whichever collation the database has. `Smith` with a blank after it equals `Smith` there. Dataphor and PostgreSQL treat the two as different.
- **A `Guid` on SQL Server sorts in SQL Server's order**, which starts from the last six bytes. Dataphor sorts a `Guid` as it is written, and so does PostgreSQL.
- **PostgreSQL does not refuse a value outside the range of a `Byte`.** It has no one-byte whole number, so `ToByte(300)` answers 300 in the database where Dataphor refuses it. Dataphor still refuses such a value when it reads one, but a condition or a total worked out in the database can use it.

The same expression can answer differently depending on where it ran. Dataphor sends the database what the database can do and does the rest itself, so adding a condition the database cannot evaluate can move a whole restriction into Dataphor.

What to do about it:

- **To ignore case on any database**, use `CompareText`. It ignores the case of the letters A to Z wherever it runs. For accented and non-Latin letters the database's own rules decide which are the same letter: a PostgreSQL database created with the `C` locale treats `é` and `É` as different, and SQL Server differs from Dataphor in a few rare letters. Test whether its answer is negative, zero or positive, because the size of the number differs.
- **To tell case apart on SQL Server**, create the database with a case-sensitive collation before Dataphor creates its tables there. Do not change the collation under an application that is already running without testing it, because that changes which rows it finds. It does not make blanks at the end count.
- **To get Dataphor's own comparison or order**, copy the rows into a session table and compare or sort them there.

## Which SQL Server versions work

Both of the places Dataphor talks to a SQL Server — the catalog store described above, and the SQL Server **device** an application's libraries use to hold their tables — go through the same connection code, so one answer covers both.

**SQL Server 2022 is the supported minimum.** SQL Server 2019 also works and needs no settings of its own beyond the connection settings below. Older releases are not supported, although nothing in Dataphor refuses them and SQL Server 2016 passes the same tests today; a deployment on one is on its own if a later change breaks it. Support follows roughly the last five years of SQL Server releases, so a version will leave this list as it ages out.

### What was measured, and on what

Each row below was measured by pointing the test suite's live SQL Server passes at that server: the three transaction-atomicity scripts that commit and roll back across a device boundary, the fifteen catalog-store contract cases, the six text-parameter cases that drive both of the ways a parameter is described to the server, the three cases that read the server's version and reconcile a table the device did not create, and the device-coverage pass, which creates a test library's tables and its 1,184 recorded checks on the server through the device and then runs every check that applies to it. Rows 1 to 4 of the table below were measured on 26 November 2026, when that pass stopped at a statement in the test script itself that could not succeed on any version and so checked none of the 1,184 assertions; it drives the checks directly now, one statement each, and **962 of them apply to a SQL Server device**. The first run of those, on 10 December 2026 against SQL Server 2016 LocalDB, reported 254 failures and the latest, on 25 December, reports 57 — see [What the device-coverage checks now say](#what-the-device-coverage-checks-now-say) below, which also says what the 57 are. Allow about two minutes per server for the coverage pass and about a minute for the rest.

| SQL Server | How it was hosted | Version reported | Database collation | Result |
|---|---|---|---|---|
| 2022 | Linux container, SQL login | 16.0.4325.4, Developer Edition | `SQL_Latin1_General_CP1_CI_AS` | **Passes.** Every case passed, and the device-coverage pass stopped where it then did on every version |
| 2019 | Linux container, SQL login | 15.0.4510.2, Developer Edition | `SQL_Latin1_General_CP1_CI_AS` | **Passes**, with no extra code or settings |
| 2019 | Windows, LocalDB, integrated security | 15.0.4382.1, Express Edition | `SQL_Latin1_General_CP1_CI_AS` | **Passes** |
| 2016 | Windows, LocalDB, integrated security | 13.0.4001.0, Express Edition | `SQL_Latin1_General_CP1_CI_AS` | Passes, but below the supported minimum — information, not a promise |
| 2025 | not reached | — | — | **Not measured.** The 2025 Linux container image would not start on the machine available for this measurement: the server process stops with a fatal error before it accepts any connection, on both the Ubuntu 22.04 and 24.04 images and whether run as root or not, so nothing about Dataphor was learned either way |
| 2017 | not reached | — | — | **Not measured.** An instance is installed on the measurement machine but starting its Windows service needs administrator rights the measurement did not have. It sits between two versions that pass |

Every row that was reached reports the same database collation, so **a pass above is a pass on `SQL_Latin1_General_CP1_CI_AS` and not on every collation.** The collation decides what a `varchar` column can hold: a character the collation's code page has no room for is stored as a question mark, silently. That is why Dataphor writes text through Unicode parameters and why **the text columns of a table the device creates are `nvarchar`** - a `String`, `Name` or `IString` column is `nvarchar(n)`, or `nvarchar(max)` where the declared width is over 4,000 characters or the column has no declared width at all, and an `SQLText` column is `ntext`. So a table Dataphor created holds any text an application can hold, on any collation, at twice the space for data that is ASCII; a column that should be single-byte instead asks for that by name, with a `Storage.DomainName = "varchar(n)"` tag on the D4 column, and then holds only what the collation's code page has room for. One more thing goes with the Unicode columns: a comparison whose value is written into the query as a literal rather than passed as a parameter now carries T-SQL's `N` prefix wherever the value holds a character outside ASCII, so a restriction on such a value finds its row in an `nvarchar` column, while a literal that is entirely ASCII is written exactly as it was and an ordinary comparison against an indexed `varchar` column still seeks the index. Two consequences of that land on single-byte columns. A non-ASCII comparison scans such a column's index instead of seeking it, `nvarchar` being the type SQL Server converts towards. And such a column no longer matches a value whose characters its code page could never store - it appeared to before only because the stored text and the literal were converted alike, so the row it returned did not contain the text searched for. What the collation still decides for every column, Unicode or not, is how text *compares*: a stock SQL Server collation is case-insensitive where D4's `String` is case-sensitive, so a restriction or a join pushed into the device can match rows D4 would not. The one exception is `CompareText`, the comparison whose whole job is to ignore case: it used to be handed to the server as an ordinary comparison, so on a case-sensitive collation it found nothing where Dataphor finds a match, and the device folds the case of both sides itself now - so that one comparison answers the same on any collation, give or take the letters whose capitalisation the server and Dataphor map differently. A deployment on a different collation should run the same passes against its own server before trusting the table above.

**Searching for an empty piece of text answers differently on a device.** Dataphor itself answers -1, *not found*. On a SQL Server device `Pos` and `IndexOf` answer 0 instead, and over a `String` column they answer 0 even where the value is absent; on a PostgreSQL device they answer 0 over an `SQLText` column, and `LastPos` and `LastIndexOf` answer the length of the value. These are the answers release 3.1 gave and they are kept on purpose: a filter written `Pos(ASearch, Name) >= 0` goes on showing every row while the search text is empty.

### What the device-coverage checks now say

The device-coverage checks ran against a SQL Server for the first time on 10 December 2026, against SQL Server 2016 LocalDB, and reported 708 passes and 254 failures. Most of those failures turned out to be one defect in Dataphor's own cursor handling and nothing about the device: a query the server refused left the session unable to run the statement after it, which among other things left test tables behind in the database for every later check that needed one to collide with. That is fixed. Re-measured on 25 December 2026 against the same server: of the **962 checks that apply — 210 that round-trip a value of a D4 type, 752 that push one operator into the server — 905 pass and 57 fail**, and no test table is left behind. The figure was 63 until thirteen checks whose own text had a mistake in it, a missing quote or a misspelled table name, were corrected. All 57 have been gone through one at a time, and they are of three kinds.

**44 of the 57 are expected to fail, and will go on failing.** For 32 of them the reason is the answer written into the check. The checks were recorded against a database device rather than against Dataphor itself, and where the two disagree Dataphor's own answer is the right one. The check then keeps the answer it was recorded with and stands on the list of expected failures; nothing is changed to satisfy it. Examples are a day of the week counted from 1 where Dataphor counts from 0, a time recorded without its AM or PM, and 255 shifted right by 3 recorded as 32 where the answer is 31.

**The other twelve of the 44 got the answer they wanted, and no change to Dataphor can make them pass against a SQL Server.** Each is a check that asks the server to convert text that cannot be converted and expects to be told so, and each is told so. SQL Server answers a failure of that kind by throwing the whole transaction away; since 12 December 2026 Dataphor notices that and says so, rolling back every open transaction level and reporting a transaction failure on the device — before then it reported the statement as successful with the work gone, which was a defect and is the one thing here that was fixed. What still fails is the rest of the check: it runs in one transaction from the creation of its table to the removal of it, so the next thing it asks of the database is refused with *The server has discarded this transaction*. Making these twelve pass would mean changing how all 962 checks run, so they stay as they are.

**Ten more are expected to fail because the server compares and sorts by its own rules.** Each records Dataphor's answer, and the server's is the one an application gets: see [Comparing and sorting in a database](#comparing-and-sorting-in-a-database). Eight turn on whether two pieces of text differing only in case count as the same, `StartsWith` and `EndsWith` among them. The other two are the order of `Guid` values. **The last three** need a table whose rows differ only in a `Binary` column, which no SQL device can hold.

None of this is new breakage: every one of these had been true of the device for as long as the checks have existed, and nothing was running them. Treat the table above as what it says — the device connects, creates its database, creates and reads its tables — rather than as a statement that every operator Dataphor pushes into SQL Server gives the answer Dataphor would.

Three things the measurement confirmed on every version it reached, each of which is the first thing to fail against a server nobody has tried: the device reads the server's version correctly from `serverproperty('productversion')` and does not mistake any of these for SQL Server 7.0, whose dialect it still knows how to emit; the device creates the database named in its definition when that database is absent; and the server-side cursor path — the undocumented `sp_cursoropen` and `sp_cursorfetch` procedures the device uses for every read whose statement begins with `select` — works. A failure in that last one would be the strongest argument for making the device use client-side cursors instead, and there was none.

### Connection settings

The SQL Server client this release uses encrypts by default and then checks the server's certificate, which earlier releases did not. An internal SQL Server usually has a self-signed certificate that the machines connecting to it do not trust, so this is the setting a deployment most often has to add. The device and the catalog store each add `Encrypt=False` for themselves — which is what release 3.1 did — so a device definition or a catalog store connection string carried over from release 3.1 keeps connecting. Anything that connects with the exact text it is given does not.

Measured against SQL Server 2019 and 2022 with a self-signed certificate the client did not trust:

| In the connection string | 2019 | 2022 | What it means |
|---|---|---|---|
| nothing about encryption | fails: *the certificate chain was issued by an authority that is not trusted* | fails, same way | the client encrypts and checks the certificate |
| `Encrypt=False` | connects | connects | unencrypted; what release 3.1 did, and what the device and the catalog store default to |
| `TrustServerCertificate=True` | connects | connects | encrypted, certificate not checked |
| `Encrypt=True;TrustServerCertificate=True` | connects | connects | the same, said explicitly |
| `Encrypt=Strict` | fails before login | fails before login | strict encryption ignores `TrustServerCertificate`, so it needs a certificate the machine really trusts; and 2019 does not support it at all |

A device whose definition names only a server and a database connects to such a server unchanged, through its own `Encrypt=False` — measured against SQL Server 2022. To encrypt a device's connection instead, give the device `ConnectionParameters`, which is applied after that default and overrides it: `"ConnectionParameters" = "Encrypt=True"` for a server whose certificate is trusted, or `"Encrypt=True;TrustServerCertificate=True"` to encrypt without checking it. The catalog store takes the same settings in its connection string, as described under the catalog store above.

### Adopting a schema the device did not create

A device in a reconciliation mode whose master is the device reads the tables already in its database and creates a D4 table variable for each. Three things about that are worth knowing before pointing a device at an existing schema, and all three are the same on every version above.

The D4 name includes the SQL schema: a `dbo` table called `Invoices` becomes `MyLibrary.dbo.Invoices`, not `MyLibrary.Invoices`, unless the device's `Schema` attribute is set to `dbo`, in which case the schema is left out of the name.

Columns of type `datetime2` and `datetimeoffset` **do not reconcile**, and neither does a column of any other type the device does not map - a user-defined type, `hierarchyid`, `sql_variant`, `xml`. A `geography` or `geometry` column does reconcile, as `SQLDevice.MSSQLGeography` or `SQLDevice.MSSQLGeometry`: SQL Server's own bytes for the shape, coordinate system included, which Dataphor reads and writes unchanged but does not interpret and cannot compare - SQL Server cannot compare these types either - so such a column cannot be part of a key, and comparing two values in Dataphor compares their bytes. The device maps `datetime`, `date` and `time`, but not the two types SQL Server added alongside them in 2008, so a table using them reconciles with fewer columns than it has. **Every column the device leaves out is now named**, in two places: the instance log gets a warning per column, naming the table, the column and its SQL type, and the reconciled table variable itself carries a `Storage.ExcludedColumns` tag listing them - for a table whose `datetime2` and `datetimeoffset` columns were dropped, `DateTime2Column datetime2, DateTimeOffsetColumn datetimeoffset`. A table variable with every column mapped carries no such tag. The tag goes on a table variable the reconciliation creates, though: a table variable already in the catalog has its columns, keys and orders brought up to date and not its metadata, so a table reconciled by an earlier release carries no tag however many columns were left out of it - read the log for those. To use such a column from Dataphor, expose it through a SQL Server view that casts it to a type the device maps - `cast(TheColumn as datetime)` for a `datetime2` column, which gives up the sub-second part - and point the device at the view.

The unmapped types above are a limitation rather than a defect: mapping `datetime2` onto Dataphor's `DateTime` would quietly truncate every value to whole seconds, because that is what the device's `datetime` mapping does with the value it reads, and Dataphor has no time-zone-aware type to map `datetimeoffset` to at all.

Two shapes of table are **not adopted at all**, and both turn on the table having no key the device can give it. D4 has no table without a key, so a table that declares no unique index is given one the reconciliation invents over every column of it, and that key is true of what the server returns only because the device reads such a table with `select distinct`. Where the invented key would cover less than the whole table it is a claim the read does not make true, so none is invented and the table is refused, one table at a time: `Reconcile` returns an error row naming the table and what cost it, every other table on the device adopts as before, and an application naming the refused table gets *Unknown identifier*. The two shapes are a table holding a column the device left out - a `datetime2` column, say - and no unique index the device can hold, where the de-duplicating read hides rows that differ only in the column left out; and a table with no unique index of its own that holds a `text`, `ntext` or `image` column, which the device reads as a stream and so cannot compare or put in a key, leaving the key false of the rows the table variable itself reads. Give such a table a unique index in SQL Server over the columns that do identify a row, or expose it through a view that casts the offending column to a type the device maps and can compare - `cast(TheColumn as nvarchar(4000))` for an `ntext` column, say. The cast matters, because **a view is adopted with an invented key too**, a view having no indexes for the device to read: a view that passes a `text`, `ntext` or `image` column straight through is refused exactly as the table is. A table with no unique index of its own that holds a `geography` or `geometry` column is refused as well, with a different error - *the device does not support comparison for the type "SQLDevice.MSSQLGeography" of key column ...* - because the invented key would include the shape, which nothing can compare; the remedy is the same unique index. A table that declares a unique index the device can hold is unaffected whatever else is on it. This arm was measured against PostgreSQL 16.2 rather than against SQL Server, including the view; the two devices share the code.

**A unique index with a `where` clause, or a disabled one, does not count as a unique index here.** Several rows may share its values, so it does not say which row is which. The device leaves it out, writes a warning to the instance log and lists it in the table variable's `Storage.ExcludedKeys` tag, and treats the table by its other indexes: as one with no unique index, where it has no other. Until 25 December 2026 the device took such an index for the table's key, and an update or a delete of one row changed every row that shared its values. Measured on SQL Server 2016. A table variable an earlier release adopted keeps that key until it is dropped and reconciled again.

A text column's width arrives as a count of characters, whether or not the column is Unicode: an `nvarchar(30)` column holds thirty characters in Dataphor as it does on the server, and Dataphor refuses a longer value itself rather than letting SQL Server refuse it on the write. A column the server declared with no bound at all — `varchar(max)` or `nvarchar(max)` — arrives with no length limit of its own, and with the widest default field a reconciled column gets, forty characters.

An adopted column keeps the type it has. The device maps `varchar`, `char`, `nvarchar` and `nchar` all to a D4 `String`, and reconciling changes nothing on the server, so a single-byte column stays single-byte and goes on losing the characters its code page has no room for. To make an adopted schema hold any text, alter those columns to `nvarchar` in SQL Server; no D4 change is needed, and the next reconciliation records the corrected width.

## Which PostgreSQL versions work

This section is about both PostgreSQL pieces: the **device** an application's libraries use to hold their tables, and the **catalog store** that can keep the instance's own catalog in a PostgreSQL database.

**PostgreSQL 14 is the supported minimum.** Versions 14, 16 and 18 were measured and behave identically; 13 was measured too and also behaves identically, but it is past the end of PostgreSQL's own support and is therefore not a supported target. Support follows roughly the last five years of PostgreSQL releases, so a version will leave this list as it ages out. Nothing in Dataphor refuses an older server.

### What was measured, and on what

Each row was measured by pointing the test suite's live PostgreSQL pass at that server. It creates a test library's tables on the server through the device, puts the library's recorded test data in them - 1,184 cases, one per D4 scalar type and per operator, of which 1,062 are switched on - and then runs the ones it decides apply to the device in front of it. Measured 26 November 2026, against the official `postgres` container images, each reached over TCP with a PostgreSQL login. The pass takes about 13 seconds per server.

| PostgreSQL | Version reported | Result |
|---|---|---|
| 18 | 18.7 (Debian) | **Passes**, with the failures listed below |
| 16 | 16.16 (Debian) | **Passes**, identically |
| 14 | 14.25 (Debian) | **Passes**, identically |
| 13 | 13.23 (Debian) | Passes identically, but is below the supported minimum — information, not a promise |

"Identically" is the point of the table: the four servers differed only in which members of one ordering family of test cases failed (five to seven of them, and a different subset each run). That instability has since been fixed — the engine's in-memory device was breaking a tie between two rows with a random value — so the subset no longer varies between runs. Everything else — every type that round-trips, every operator that translates, the database the device creates, the support functions it installs — is the same from 13 through 18. So the version floor above is a support decision, not a measurement of where the device stops working.

The catalog store was measured against 14, 16 and 18 as well, by running the fifteen cases of the catalog store contract — the same fifteen the SQLite and SQL Server stores are held to — against each: **all fifteen passed on every one**, in about two seconds per server. A whole server was also started on a PostgreSQL catalog store on 18.7 and restarted on the catalog it had written, which is what proves the store under a real catalog rather than under the contract alone; the first start took 37 seconds and wrote 1,251 catalog objects, the restart 25 to 26.

Three things the measurement confirmed about the device on every version, each of which is the first thing to fail against a server nobody has tried. The device reads the server's version from `version()` and parses it. Starting the device **creates the database** named in its definition when that database is absent, and installs the fifty-seven `DAE_` support functions it needs into it. And the lock the device takes before every insert into one of its tables — a `for update` clause on a key-check select, which PostgreSQL has to accept in a position SQL Server does not use — both parses and takes a real row lock, checked directly against the server.

### What still fails, and what is not yet proved

Re-measured 25 December 2026 against PostgreSQL 16.2, the run reports **57** failed checks of the **936** that apply — 210 that round-trip a value of a D4 type and 726 that push one operator into the server. Until this release the pass decided that no operator check applied to either SQL device, so it ran the type checks only and said nothing whatever about how a device translates an operator. It runs each check as a statement of its own now, and reports the outcome of every one of them.

**It was 167, and 104 of those were not verdicts.** Each of the 104 was a check whose statement the server is *meant* to refuse — a value out of range, say. The server refused it, and the whole transaction went with it, so the check failed on that loss and never said what it had found. A refused statement costs only itself now, as the end of this section says, and 103 of the 104 pass. The last one had never run to its end before, and turned out to remove its own table twice. That mistake and those in twelve other checks have been corrected since, which brought the figure from 64 to 57.

**None of the 54 operator-check failures is an unexplained fault in the device.** Each was gone through one at a time, against what Dataphor itself answers for the same expression rather than against the check's recorded answer. **30 of them are expected to fail, and will go on failing**, because the recorded answer is not the one Dataphor gives: eleven ask for a refusal Dataphor does not give, and the rest are bit shifts, averages, outer joins, dates read as text and the like, two of them contradicting each other so that no device can pass both. Dataphor's own answer is the right one there; the check keeps the answer it was recorded with, and nothing is changed to satisfy it. Another 22 are expected to fail because the database compares, sorts and checks ranges by its own rules, and its answer is the one an application gets: see [Comparing and sorting in a database](#comparing-and-sorting-in-a-database). 19 of them are a value outside a D4 type's range that PostgreSQL accepts where Dataphor refuses it, and three are text the database compares or orders by its collation. The last two need a table whose rows differ only in a `Binary` column, the first of the two kinds below. One wrong translation was found, and it is fixed: comparing two pieces of text while ignoring their capitalisation was being handed to the server as an ordinary, case-sensitive comparison, so the device answered that `"Alphora"` and `"ALPHORA"` are different text where Dataphor answers that they are the same. None of the rest is new breakage — all of it had been true of the device for as long as the checks have existed, and nothing was running them.

**The three type-check failures** are of two kinds, and neither is new breakage.

- **A table identified by a `Binary` column.** This fails the same way against SQL Server. A table of one `Binary` column written with no `key` clause is created on the device, but the columns Dataphor identifies its rows by are the ones the device itself can compare - and no SQL device can compare a byte array, so such a table is identified by *no* column at all, which in D4 means it holds exactly one row. Storing a second, different value in it is then refused as a duplicate - *Violation of insert transition for constraint "Key"* - where the corpus asks for one row per distinct value. That capability is tracked separately and is not something any release has had. An explicit `key` clause naming such a column is still refused outright when the table is created, with *the device does not support comparison for the type "System.Binary" of key column*.
- **Two checks that expect a `UserID` to ignore case.** They record that two `UserID` values differing only in case are equal. Dataphor compares a `UserID` case-sensitively, as it does a `String`, and so does this database, so the device agrees with Dataphor and the recorded answer is the one that is wrong. They will go on failing, for the same reason as the 30 above. Both pass on SQL Server, but only because the collation measured there ignores case.

One difference is real and not reported by this run at all. A table held on the device **sorts** differently from the same rows sorted by Dataphor, in two of the thirty-four ordering cases. That was measured against PostgreSQL 18.7 in a container; both cases pass on the 16.2 cluster measured here. A D4 `order` over a table held in the database gives the database's order, so what an application sees depends on the server and on the collation the database was created with.

Four families that used to be in this list have gone. The first is `Time` columns, and with it the advice to avoid them. A D4 `Time` value could be written to a PostgreSQL device table but not compared with one: the device declares such a column `time`, while all fifteen of the operators it registered over that column were translated to SQL written for a `timestamp` on 1900-01-01, which PostgreSQL will not compare with a `time` at all. The fifteen are now written for `time`, and were each checked against a live server: eight cases failed with that error on 8 December 2026 and none does now. A `time` column also reconciles now - see [Adopting a PostgreSQL schema the device did not create](#adopting-a-postgresql-schema-the-device-did-not-create) below. Nothing in a database moves: no column type and no stored value changes, and a `Time` value already in such a column was always written correctly and is now comparable as well. The corrected translations are catalog data, which an existing catalog picks up when it is rebuilt - the rebuild this release needs anyway, because the catalog store has moved to SQLite.

The second is current time. A case that stored `DateTime()` (or `Date()`) in a table on the device and then checked the value against a second call to the same operator failed, because the device translated those operators to the *database server's* clock. Both SQL devices now leave all three current-time operators — `DateTime()`, `Date()` and `Time()` — to the Dataphor server's clock, which is what D4 promises, and send the value to the database as a parameter. That was measured against SQL Server, where the case now passes, and in the SQL both devices generate, and the 8 December 2026 run confirmed it against a PostgreSQL server: neither case is in the summary any more, nor in the complete summary of 9 December.

The third is a date, a timestamp or an amount read back as text. Five of the eight translations this device uses to render one of those values as text gave text Dataphor does not produce — a date as `2004-02-04` where Dataphor writes `2/4/2004`, a timestamp without the AM or PM, and an amount with a currency symbol where the canonical form has none. All five were corrected on 11 December 2026, each measured against what Dataphor itself returns for the same value, and four checks that had failed now pass; the four left over are four of the recorded-answer checks counted above. Like the `Time` translations, these are catalog data and arrive with a catalog rebuild.

The fourth is an identifier — a D4 `Guid` — read back as text, or compared with text. This device holds such a column in PostgreSQL's own `uuid` type, which is not a character string and which PostgreSQL will not convert to or from one unasked; all six of the translations over such a column were the shared ones written for a device that holds an identifier *as* a character string, so each one crossed that line without converting. Three failed outright: reading the identifier as text, converting it to text, and making a name out of it. The other three — the three that make an identifier out of text — looked right as long as the value was only read back, and were refused the moment one was compared with a stored identifier, with *operator does not exist: uuid = character varying*. All six convert now, each measured on 11 December 2026 against what Dataphor itself returns for the same value, and two checks that had failed now pass; the one left over is one of the recorded-answer checks counted above, which wants a name made from an identifier to be the identifier's own digits where Dataphor prefixes every name it makes with `Object_`. Catalog data again, so a catalog rebuild is what brings it.

**Read the result for what it covers.** The set the pass decides applies is smaller than the whole corpus, and the reason is worth knowing: a check applies to a device when the device maps the thing it checks. Counted on 10 December 2026 that is 210 of the 252 switched-on type checks and 726 of the 810 switched-on operator checks — the 84 left out are operators this device does not map, so there is nothing to push into the server. Until this release the operator half matched *nothing*, because the query that decides matched a name the engine generates (which carries an internal number) against the name the test library records; the fifteen `Time` operator translations corrected for this release were therefore each measured by hand against a live server instead. With the operator checks running, a green result here would say both that a value of each D4 type survives a round trip through the device and that each operator the device maps gives the answer Dataphor gives.

One further thing is not proved either way: nothing in the test corpus stores a value large enough to need the device's streamed read path, so large `Binary` and `SQLText` values are untested beyond about 200 bytes.

A `Money` column used to hold only two decimal places, because that is what PostgreSQL’s `money` type holds, so a D4 `Money` value with more than two — a unit price, a tax rate — was silently rounded on the way in. The device declares such a column `decimal(28, 8)` now, the same PostgreSQL type it uses for a D4 `Decimal`, and the value survives: `$0.128` is stored and read back as `$0.128`. Nothing on a server is altered by the change, so a `Money` column an earlier release created is still `money` and has to be altered once — `alter table "T" alter column "Amount" type numeric(28,8) using "Amount"::numeric`, which keeps the data — and until it is, a write to it is accepted and goes on rounding while any comparison over it fails with *operator does not exist: money > numeric*. The migration notes *The column types a device declares* (`docs/migration-notes/devices-and-connections/column-types-a-device-declares.md` in the source repository) have the rest.

**A statement the database refuses undoes itself and leaves the transaction usable.** PostgreSQL by itself does not do that: any failed statement makes the rest of its transaction unusable. So the device sets a savepoint before each statement it runs in a transaction and goes back to it when the statement fails. An application that catches such an error can carry on, commit, and keep what it did before the error, as it can on SQL Server. Two errors still cost the transaction, because PostgreSQL asks for the whole of it to be run again: a deadlock and a serialization failure. Dataphor then rolls back every open transaction level on the process and says so - *Transaction failure on device "...". All active transactions have been rolled back.* - and a commit after one raises that same error again rather than reporting a success. SQL Server has failures of its own that cost the transaction (a string that will not convert to a number does; a number too large for its column does not), and they are reported the same way.

The savepoint travels in the same trip to the server as the statement and costs a little time on each one: measured on 24 December 2026 against a server on the same machine, an insert went from 0.11 to 0.20 milliseconds and the read of one row from 0.13 to 0.19. A transaction inside another one is a savepoint too, on this device and on SQL Server's, so rolling back the inner one undoes everything it did in the database, including any SQL sent through `SQLExecute`.

### Connection settings

A device definition names the server, the port and the database, and the login goes on a device user rather than on the device, so that it is stored encrypted:

```
create device MyDevice
	reconciliation { mode = { command }, master = device }
	class "PostgreSQLDevice.PostgreSQLDevice"
	attributes
	{
		"Server" = "dbhost",
		"Port" = "5432",
		"Database" = "mydatabase"
	};

CreateDeviceUser('Admin', 'MyDevice', 'myloginname', 'mypassword');
```

`Port` defaults to 5432 and `Server` to 127.0.0.1, so a device on the same machine can leave both out. `Database` defaults to `postgres`, which is almost never what a deployment wants. `SearchPath` sets the server's schema search path for the device's connections and may be left out. The device creates the database if it is absent, which needs a login with the right to create one; give it an existing database and a login without that right if that is not wanted, and set `"ShouldEnsureDatabase" = "False"`.

Nothing about encryption was measured: the servers in the table above accept unencrypted connections, which is what the driver then uses. A server that requires TLS needs the driver's own keywords, which reach it through the device's `ConnectionParameters` attribute — for example `"ConnectionParameters" = "SSL Mode=Require"`. **One keyword the driver does not recognise now fails the connection** where the driver this device used in release 3.1 ignored it, so a `ConnectionParameters` setting carried over from release 3.1 should be checked against [the driver's documented keywords](https://www.npgsql.org/doc/connection-string-parameters.html).

### Adopting a PostgreSQL schema the device did not create

A device in a reconciliation mode whose master is the device reads the tables already in its database and creates a D4 table variable for each, as on SQL Server. Six of the statements below were measured against PostgreSQL 16.2, by test cases that create a table on the server and then have a device adopt it - that a `boolean` column is left out, that a table whose primary key holds one is refused outright, that a table with no unique index of its own is refused where it holds a `boolean` or a `text` column, that an unbounded `character varying` column arrives usable, and that a table whose name has capital letters in it is found at all. The rest is what the device's own type mapping does, read out of its code rather than measured.

The types the device maps are `smallint`, `integer`, `bigint`, `numeric`, `real`, `double precision`, `money`, `date`, `time without time zone`, `timestamp without time zone`, `uuid`, `character`, `character varying`, `text` and `bytea` - which covers every column type the device itself creates. **Columns of `boolean`, `time with time zone` and `timestamp with time zone` do not reconcile**, and neither does a column of any other type the device does not map - `json`, `jsonb`, an array, an enumerated type, a user-defined type. The two time-zone-aware types are left out because Dataphor has no time-zone-aware type to map them to.

A `boolean` column is left out for a different reason, and this is the one to know about, because a table written for PostgreSQL rather than for Dataphor is likely to have one. The device represents a Dataphor `Boolean` as an integer: that is the column type it creates for one, and the integers 0 and 1 are what it writes into every statement it sends. PostgreSQL compares a `boolean` with an integer in neither direction, so a `boolean` column adopted as a Dataphor `Boolean` could be read and ordered by and nothing else - a restriction, a join, a total over it with `Any` or `All`, a conversion to text or to a number, an insert and an update each failed on the server, which is ten of the twelve operations tried against PostgreSQL 16.2. Such a column was taken until 9 December 2026 and is left out now, so that the rest of the table works and the column that does not is named rather than silent. The remedy below is the way to get the flag, as a Dataphor `Integer`. One shape is the exception: where the `boolean` column is part of the table's primary key or of its only unique index, the index goes with the column and the table then has no key the device can hold, so **the device does not adopt that table at all**. `Reconcile` returns an error row naming the table, the index and the column; every other table on the device adopts as before, and an application naming the refused table gets *Unknown identifier*. The instance log carries the same report, as a warning per excluded column and a warning per dropped index. Until 11 December 2026 such a table adopted instead, with a key the reconciliation had invented over the columns that remained - which hid every row agreeing with another on them and failed every write: measured against PostgreSQL 16.2 over a four-row table, three rows read and an insert refused outright, with nothing anywhere saying the primary key had been dropped. A table variable an earlier release already adopted keeps that invented key until it is dropped and reconciled again, a reconciliation never dropping a key. Reach such a table through the casting view below: a view has no indexes for the device to read, so its table variable gets a key over every column instead - the case the invented key is sound for - and reads every row. Measured against PostgreSQL 16.2 over the four-row table above, all four rows through the view. A table holding a `boolean` column and **no unique index of its own** is refused as well, since 17 December 2026. Nothing is dropped there, so the device used to adopt such a table and give it the same invented key over the columns that remain - which is again a key over part of the table, so the table variable read only one of any set of rows that agree outside the `boolean` column: measured against PostgreSQL 16.2 over a table of three columns holding two rows that differ only in a `boolean`, one row read of the two. `Reconcile` now returns an error row naming the table and the column instead. Reach such a table through the casting view as well.

**A table with no unique index of its own and a `text` or `bytea` column is refused for a related reason**, and this one has nothing to do with columns the device leaves out: those two types reconcile, and the device reads them as a stream rather than as a value of the query, so it cannot compare them and leaves them out of the key it invents. The key was then false of the rows the table variable itself read - measured against PostgreSQL 16.2 over a table declared `(id integer not null, note text)` holding `(1, 'a')` and `(1, 'b')`, it adopted as `key { id }` and read both rows - and the engine identifies the row a cursor is on, and builds the `where` clause of an update or a delete, from a declared key, so a write could act on more than one row. Such a table is refused since 17 December 2026, with `Reconcile` naming the table and the column; a table that declares a unique index of its own is unaffected, large column or not. Give the table a unique index over the columns that do identify a row, or expose it through a view casting the large column to `character varying(n)` - wide enough for the longest value, a cast to a bounded type truncating silently in PostgreSQL. The cast matters: **a view is adopted with an invented key too**, a view having no indexes for the device to read, so a view that passes a `text` or `bytea` column straight through is refused exactly as the table is - measured against PostgreSQL 16.2 over a one-column view of a `text` expression. The same applies to the SQL Server device, whose `text`, `ntext` and `image` columns are the ones it reads as a stream.

**A unique index over a nullable column does not identify a row in PostgreSQL**, which counts two nulls as different: a table declared `unique (a, b)` accepts any number of rows with the same `a` and no `b`. The device makes such an index a *sparse* key, one that is enforced only among rows with a value in every column of it, and gives the table a key over every column as well where it has no other. A table that also has a `text` or `bytea` column is then refused as above, with the index named beside the column. To have the index as an ordinary key, make its columns `not null`, or on PostgreSQL 15 and later declare it `unique nulls not distinct`. A unique index with a `where` clause, or one that PostgreSQL marks invalid, is left out altogether, as on SQL Server. So is every unique index of a table that other tables inherit from (`inherits`), a primary key included: reading the parent returns the rows of its children, which its index does not hold. A partitioned table is not affected. Until 25 December 2026 the device took all of these for ordinary keys, and an update or a delete of one row changed every row that shared its values. Measured on PostgreSQL 13 and 16.

A `time without time zone` column, by contrast, was left out until the same date and is taken now, for a reason that has gone: a Dataphor `Time` column on this device could not be compared on the server at all, so reconciling one would have produced a table variable that could not be restricted or joined on.

**Every column the device leaves out is named**, in the same two places as on SQL Server: a warning per column in the instance log, naming the table, the column and its PostgreSQL type, and a `Storage.ExcludedColumns` tag on the reconciled table variable listing them. A table variable with every column mapped carries no such tag, and a table variable already in the catalog keeps the metadata it has - so a table reconciled by an earlier release carries no tag however many columns were left out of it, and the log is the only report for those. To use such a column from Dataphor, expose it through a PostgreSQL view that casts it to a type the device maps and point the device at the view - `cast(TheColumn as timestamp)` for a `timestamptz` column, which fixes it at the session's time zone, or `TheColumn::integer` for a `boolean` one, which arrives as a Dataphor `Integer` that can be restricted, joined, totalled and read. A cast column of a view is read-only, measured on PostgreSQL 16.2: PostgreSQL makes only a view column that is a plain reference to a base column writable, so an insert or an update of the cast column through the view fails with *cannot update column "..." of view "..."*, and an application that has to write the value needs a rule or an `instead of` trigger on the view.

One thing to expect of a column that does reconcile: a `double precision` column arrives as a Dataphor `Decimal`, which holds fewer digits and a smaller range than the server's own type, so a value near the edge of what `double precision` can hold does not survive being read.

## Uninstalling

The Dataphor Service can be manually uninstalled from the Windows services list by running `DAEService.exe` with the `-u` parameter as follows:

```text
DAEService.exe -u
```

If there is an error during the install or uninstall process, the error message is written to the console and the program exits with a non-zero exit code. Registering and removing a service needs an elevated command prompt.

## Service Configuration Utility

The Service Configuration Utility is a Microsoft .NET application that can be used to start and stop the Dataphor Service, as well as configure the various settings of the Dataphor Server. The application runs as a background process in the system tray. Clicking on this icon will display the main form of the Service Configuration Utility.

### Configuration

The following screen capture displays the main form of the Dataphor Service Configuration Utility:

![Dataphor Service - Configuration Utility - Main Form](../images/dataphor-service-configuration-utility-main-form.png)

To configure the service, click on the Configure button to display the following form:

![Dataphor Service - Configuration Utility - Edit](../images/dataphor-service-configuration-utility-configuration-edit.png)

This form edits the entry for this service's instance in the computer's instance list. Each setting it holds, what it defaults to and when to change it is described under [Instance Configuration](#instance-configuration).

The **Transport Security** box across the bottom of the form holds the instance's encryption settings: **Secure Transport** and **Require Secure Connection**, the certificate's **Store Location** (`LocalMachine` or `CurrentUser`) and **Store Name**, and the **Certificate Thumbprint** and **Certificate Subject Name** that name the certificate itself. A thumbprint can be pasted in exactly as the Windows certificate dialog gives it, spaces and all. The form refuses to save two things, each with a message under the fields: **Secure Transport** set with neither a thumbprint nor a subject name, which is a configuration the instance would refuse to start with; and a thumbprint that is not a hexadecimal value, which is almost always a value pasted from the wrong field. It does **not** refuse **Require Secure Connection** with **Secure Transport** cleared, although an instance configured that way does not start either: that combination is the correct one for an instance whose server is hosted by a program supplying a connection of its own through `DataphorServiceHostHooks.BuildBindingCall`, which this form has no way to know about. It deliberately does not look in the certificate store — the certificate need not be imported yet, and one this form can read is no evidence that the account the service runs as can read it. The server resolves the certificate as it starts, and the five refusals listed under [Instance Configuration](#instance-configuration) say what to do about each.

Accepting the configuration by clicking OK saves the configuration information. Note that configuration options cannot be changed while the Dataphor Server is running. The configuration information will be saved, and a message will be displayed indicating that the new configuration will not be used until the Dataphor Server is re-started.

### Other Options

The following table lists the options available for the Dataphor Service:

| Option | Description |
|----|----|
| Auto Start | Determines whether the Dataphor Service will start automatically when Microsoft Windows starts. |
| Show Icon in the System Tray (Options Menu) | Determines whether to display the Dataphor Service Configuration Utility icon in the system tray. |
| Run Configuration Utility at Startup (Options Menu) | Determines whether to start the Dataphor Service Configuration Utility when Windows starts. |

### Troubleshooting

The following table lists some common problems and remedies.

**Dataphor Service Troubleshooting**

<table>
<colgroup>
<col style="width: 50%" />
<col style="width: 50%" />
</colgroup>
<thead>
<tr>
<th style="text-align: left;">Problem</th>
<th style="text-align: left;">Reason/Suggestions</th>
</tr>
</thead>
<tbody>
<tr>
<td style="text-align: left;"><p><img src="../images/unavailable.png" width="48" height="48" alt="System tray icon: the Dataphor Service is not installed" /> Start, Stop, and Auto Start options are grayed and cannot be selected.</p></td>
<td style="text-align: left;"><p>The Dataphor Service has not been installed.</p>
<p>Install the Dataphor Service, see <a href="#manual-installation">Installing the Dataphor Service</a>.</p></td>
</tr>
<tr>
<td style="text-align: left;"><p><img src="../images/stopped.png" width="48" height="48" alt="System tray icon: the Dataphor Service is stopped" /> Dataphor clients cannot connect to the server.</p></td>
<td style="text-align: left;"><p>Server is stopped.</p>
<p>Start the server.</p>
<p>If the server is running and clients still cannot connect, see the next item.</p>
<p>If the server cannot be started (request times out) try changing the port setting of the server.</p></td>
</tr>
<tr>
<td style="text-align: left;"><p><img src="../images/running.png" width="48" height="48" alt="System tray icon: the Dataphor Service is running" /> Dataphor clients cannot connect to the server.</p></td>
<td style="text-align: left;"><p>Server configuration does not match connect request from client.</p>
<p>Verify the configuration of the server and that the client requests match the port number and host name of the Dataphor Server.</p></td>
</tr>
</tbody>
</table>
