# PGSQLDevice

The SQL device for PostgreSQL. It is one of the two database back ends this release supports, and like every specific SQL device it describes only how PostgreSQL's dialect differs from the Common SQL the [SQLDevice](SQLDevice.md) library translates D4 into. The device it registers is written `class "PostgreSQLDevice.PostgreSQLDevice"` in a `create device` statement, and it reaches the server through the [PGSQLConnection](PGSQLConnection.md) library.

This library has no chapter in the 2007 documentation — it is new in this release — so this page records only what the descriptor, the registered classes, the library's own files and the device's own source state. The device accepts the settings of the generic SQL device and eight of its own, listed below.

## Definition

**Version**

3.0.0.0

**Requisites**

| Name | Version |
|---|---|
| System | \* |
| SQLDevice | \* |
| PGSQLConnection | \* |

**PGSQLDevice Files**

| Name | Is Assembly |
|---|---|
| AlphoraPGSQLDevice.dll | True |

### Registered Assemblies

AlphoraPGSQLDevice

### Registered Classes

The library registers its classes in the `PostgreSQLDevice` namespace, built by reflecting over the types in its assembly, so the full list is not reproducible from the source tree. The names that appear in D4 in this repository, each qualified with that namespace, are:

- `PostgreSQLDevice` — the device itself, named in a `create device` statement.
- `PostgreSQLConnectionStringBuilder` — the device's default `ConnectionStringBuilderClass`.
- The device scalar types and operators the device's own catalog script (`libraries/PGSQLDevice/Source/SystemCatalog.d4`, applied when a device of this class is created) maps: `PostgreSQLBinary`, `PostgreSQLBoolean`, `PostgreSQLByte`, `PostgreSQLDate`, `PostgreSQLDateTime`, `PostgreSQLGraphic`, `PostgreSQLGuid`, `PostgreSQLIndexOf`, `PostgreSQLMSSQLBinary`, `PostgreSQLMoney`, `PostgreSQLPos`, `PostgreSQLPower`, `PostgreSQLRetrieve`, `PostgreSQLString`, `PostgreSQLText`, `PostgreSQLTime`, `PostgreSQLToBigInt`, `PostgreSQLToBit`, `PostgreSQLToDecimal288`, `PostgreSQLToMoney` and `PostgreSQLUnion`.

## Documentation

### Settings

The following table lists the settings available only for the PostgreSQL device. The settings available to every SQL device are listed under [Settings](SQLDevice.md#settings) on the SQLDevice page and apply here as well. These settings are configured using the attributes of the class definition, as in the examples below; the format is `"AttributeName" = "Value"`.

| Attribute Name | Possible Values | Meaning |
|---|---|---|
| `Server` | `<host name or address>` | The PostgreSQL server to connect to. The default value for this attribute is `127.0.0.1`. |
| `Port` | `<port number>` | The port that server listens on. The default value for this attribute is `5432`. |
| `Database` | `<database name>` | The database within that server to connect to. The default value for this attribute is `postgres`, the stock database a PostgreSQL installation creates. |
| `SearchPath` | `<schema search path>` | The schema search path to use on connections to the target system. It is passed through to the driver as a connection parameter rather than issued as a statement. The default value for this attribute is an empty string, which leaves the target system's own default search path in force. |
| `MajorVersion` | `<integer>` | Records the major version of the target system. The default value for this attribute is 9. Only the first component of a PostgreSQL version number is held, so the value distinguishes 9 from 10 but not 9.4 from 9.6, and nothing in this release reads it to vary the SQL the device emits. |
| `ShouldDetermineVersion` | `true` or `false` | Indicates whether the device should auto-determine the version of the target system when it starts, overwriting `MajorVersion` with what the server reports. The default value for this attribute is false. |
| `ShouldEnsureDatabase` | `true` or `false` | Determines whether the database named by the `Database` attribute should be created on the target system if it does not exist. The default value for this attribute is true. |
| `ShouldEnsureOperators` | `true` or `false` | Determines whether the support operators that the device's generated SQL calls should be created on the target system if they do not exist. The default value for this attribute is true. |

## Example

The simplest device definition, which connects to a PostgreSQL server on the local host as the stock `postgres` user and database:

```d4
create device PGSQLTestDevice
    reconciliation { mode = { command }, master = device }
    class "PostgreSQLDevice";

CreateDeviceUser("System", "PGSQLTestDevice", "postgres", "the_password");
CreateDeviceUser("Admin", "PGSQLTestDevice", "postgres", "the_password");

EnsureDeviceStarted("PGSQLTestDevice");
```

`Server` and `Database` attributes name another host or database:

```d4
create device PGSQLTestDevice
    reconciliation { mode = { command }, master = device }
    class "PostgreSQLDevice"
    attributes
    {
        "Server" = "my.host.or.ip",
        "Database" = "my_database_name"
    };
```

**See Also**

[SQLDevice](SQLDevice.md) | [PGSQLConnection](PGSQLConnection.md) | [Devices](../../developers-guide/devices.md) | *Devices (architecture)* (`docs/architecture/devices.md` in the source repository)
