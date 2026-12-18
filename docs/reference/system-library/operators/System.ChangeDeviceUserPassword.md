# System.ChangeDeviceUserPassword

**Declarations**

```d4
create operator .System.ChangeDeviceUserPassword(const ADeviceName : System.Name, const AOldPassword : System.String, const ANewPassword : System.String)
 class "System.SystemChangeDeviceUserPasswordNode" static tags { DAE.IsRemotable = "False", DAE.IsFunctional = "False" };
```

**Remarks**

`ChangeDeviceUserPassword` makes it possible for passwords to be changed. By specifying the device, the old password and a new password, this operator changes the password used to access the device for the current user.

`AOldPassword` is matched **exactly as it was typed**: a password stored as `DevicePassword` is not accepted as `devicepassword`. Before 4.0 the comparison ignored case. The new password may be at most 116 bytes long, which is what the catalog store's column leaves for it; a longer one is refused naming the limit.

**Using System.ChangeDeviceUserPassword**

```d4
create device Sales
    class "MSSQLDevice.MSSQLDevice"
    attributes { "ServerName" = "(local)", "DatabaseName" = "Sales" };
CreateDeviceUser("Admin", "Sales", "SYSTEM", "DevicePassword");
ChangeDeviceUserPassword("Sales", "DevicePassword", "NewDevicePassword");
```

**See Also**

[Administration, Security](../../../users-guide/security.md) \| [Catalog Object Security](../../../developers-guide/d4-catalog.md#security) \| [Catalog Element Security](../../../developers-guide/d4-catalog.md#security-1) \| [Devices](../../../developers-guide/d4-catalog.md#device) \| [Users](../../../users-guide/dataphoria-security.md#users) \| [System.CreateDeviceUser](System.CreateDeviceUser.md) \| [System.CreateDeviceUserWithEncryptedPassword](System.CreateDeviceUserWithEncryptedPassword.md) \| [System.DeviceUserExists](System.DeviceUserExists.md) \| [System.DropDeviceUser](System.DropDeviceUser.md) \| [System.SetDeviceUserConnectionParameters](System.SetDeviceUserConnectionParameters.md) \| [System.SetDeviceUserID](System.SetDeviceUserID.md) \| [System.SetDeviceUserPassword](System.SetDeviceUserPassword.md)
