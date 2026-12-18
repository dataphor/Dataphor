# System.EncryptPassword

**Declarations**

```d4
create operator .System.EncryptPassword(const APassword : System.String) : System.String
 class "System.SystemEncryptPasswordNode" static tags { DAE.IsRemotable = "False", DAE.IsDeterministic = "False" };
```

**Remarks**

Returns the encrypted version of the specified string.

This operator is for the passwords the server has to be able to send to a back end - a device user's, a server link user's and a device's own - which it must therefore be able to recover. It is **not** for an account's login password: that is stored as a one-way hash, produced by [System.HashPassword](System.HashPassword.md), and the operators that take a stored account password refuse what this operator returns.

**Using System.EncryptPassword**

```d4
select EncryptPassword("MyPassword");
```

```text
EE0ixxdSnzyfSyw2APBOtG8=
```

**See Also**

[Administration, Security](../../../users-guide/security.md) \| [Catalog Object Security](../../../developers-guide/d4-catalog.md#security) \| [Catalog Element Security](../../../developers-guide/d4-catalog.md#security-1) \| [System.ChangePassword](System.ChangePassword.md) \| [System.CreateUser](System.CreateUser.md) \| [System.DropUser](System.DropUser.md) \| [System.CreateDeviceUserWithEncryptedPassword](System.CreateDeviceUserWithEncryptedPassword.md) \| [System.CreateUserWithEncryptedPassword](System.CreateUserWithEncryptedPassword.md) \| [System.HashPassword](System.HashPassword.md) \| [System.SetPassword](System.SetPassword.md) \| [System.SetEncryptedPassword](System.SetEncryptedPassword.md)
