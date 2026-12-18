# System.CreateDeviceUserWithEncryptedPassword

**Declarations**

```d4
create operator .System.CreateDeviceUserWithEncryptedPassword(const AUserID : System.UserID, const ADeviceName : System.Name, const ADeviceUserID : System.String, const AEncryptedDevicePassword : System.String)
 class "System.SystemCreateDeviceUserWithEncryptedPasswordNode" static tags { DAE.IsRemotable = "False", DAE.IsFunctional = "False" };
create operator .System.CreateDeviceUserWithEncryptedPassword(const AUserID : System.UserID, const ADeviceName : System.Name, const ADeviceUserID : System.String, const AEncryptedDevicePassword : System.String, const AConnectionParameters : System.String)
 class "System.SystemCreateDeviceUserWithEncryptedPasswordNode" static tags { DAE.IsRemotable = "False", DAE.IsFunctional = "False" };
```

**Remarks**

`CreateDeviceUserWithEncryptedPassword` creates a device user for the user specified by `AUserID` in the device specified by `ADeviceName`. The device user will use the login specified by `ADeviceUserID`, and the password specified by the encrypted string `AEncryptedDevicePassword`. Additional connection parameters can be specified using `AConnectionParameters`.

`AEncryptedDevicePassword` must be the empty string, or a value [System.EncryptPassword](System.EncryptPassword.md) returned **on this instance**: a value sealed by another instance is refused saying so, and anything else is refused naming the operator that produces one. Nothing else is accepted - in particular not the reversible form a 3.1 server's `EncryptPassword` produced, which is no longer a stored password anywhere.

For information on device user mappings and connection strings, refer to the [Basic Connectivity](../../../developers-guide/devices.md#basic-connectivity) section of the Dataphor Developer's Guide.

**Using System.CreateDeviceUserWithEncryptedPassword**

```d4
CreateUser("JS1", "John Smith", "Password");
create device Sales
    class "MSSQLDevice.MSSQLDevice"
    attributes { "ServerName" = "(local)", "DatabaseName" = "Sales" };
select EncryptPassword("DevicePassword");
CreateDeviceUserWithEncryptedPassword
(
 "JS1",
 "Sales",
 "SYSTEM",
 "$D4S1$LYc3mIznAH4Cu2mDgU6J6a2NlDQwa7Ye0dPiiGr24YbJWmuJOdH772vi"
);
```

```text
$D4S1$LYc3mIznAH4Cu2mDgU6J6a2NlDQwa7Ye0dPiiGr24YbJWmuJOdH772vi
```

The value `EncryptPassword` returns differs on every call and between instances, so copy the one the `select` above actually printed rather than this example's.

**See Also**

[Administration, Security](../../../users-guide/security.md) \| [Catalog Object Security](../../../developers-guide/d4-catalog.md#security) \| [Catalog Element Security](../../../developers-guide/d4-catalog.md#security-1) \| [Devices](../../../developers-guide/d4-catalog.md#device) \| [System.ChangeDeviceUserPassword](System.ChangeDeviceUserPassword.md) \| [System.CreateDeviceUser](System.CreateDeviceUser.md) \| [System.DeviceUserExists](System.DeviceUserExists.md) \| [System.DropDeviceUser](System.DropDeviceUser.md) \| [System.SetDeviceUserConnectionParameters](System.SetDeviceUserConnectionParameters.md) \| [System.SetDeviceUserID](System.SetDeviceUserID.md) \| [System.SetDeviceUserPassword](System.SetDeviceUserPassword.md)
