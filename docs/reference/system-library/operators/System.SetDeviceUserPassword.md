# System.SetDeviceUserPassword

**Declarations**

```d4
create operator .System.SetDeviceUserPassword(const AUserID : System.UserID, const ADeviceName : System.Name, const ADevicePassword : System.String)
 class "System.SystemSetDeviceUserPasswordNode" static tags { DAE.IsRemotable = "False", DAE.IsFunctional = "False" };
```

**Remarks**

`SetDeviceUserPassword` alters a mapping previously created by `CreateDeviceUser`. This only changes the password used to connect to the specified device.

The password may be at most 116 bytes long, which is what the catalog store's column leaves for its stored form; a longer one is refused naming the limit rather than written.

**Using System.SetDeviceUserPassword**

```d4
create device Test
    class "System.MemoryDevice";
CreateDeviceUser("Admin", "Test", "Admin", "secret");
SetDeviceUserPassword("Admin", "Test", "power");
```

**See Also**

[Administration, Security](../../../users-guide/security.md) \| [Catalog Object Security](../../../developers-guide/d4-catalog.md#security) \| [Catalog Element Security](../../../developers-guide/d4-catalog.md#security-1) \| [Devices](../../../developers-guide/d4-catalog.md#device) \| [System.ChangeDeviceUserPassword](System.ChangeDeviceUserPassword.md) \| [System.CreateDeviceUser](System.CreateDeviceUser.md) \| [System.CreateDeviceUserWithEncryptedPassword](System.CreateDeviceUserWithEncryptedPassword.md) \| [System.DeviceUserExists](System.DeviceUserExists.md) \| [System.DropDeviceUser](System.DropDeviceUser.md) \| [System.SetDeviceUserConnectionParameters](System.SetDeviceUserConnectionParameters.md) \| [System.SetDeviceUserID](System.SetDeviceUserID.md)
