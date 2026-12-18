# System.SetEncryptedPassword

**Declarations**

```d4
create operator .System.SetEncryptedPassword(const AUserID : System.UserID, const AEncryptedPassword : System.String)
 class "System.SystemSetEncryptedPasswordNode" static tags { DAE.IsRemotable = "False", DAE.IsFunctional = "False" };
```

**Remarks**

`SetEncryptedPassword` sets the specified user's password to the specified already-stored password.

The value given must be one [System.HashPassword](System.HashPassword.md) produced, or the empty string to leave the account with no password. Anything else is refused with error 106216, including the value [System.EncryptPassword](System.EncryptPassword.md) returns, which was what this operator took before release 4.0 and which no login matches now.

**Using System.SetEncryptedPassword**

```d4
select HashPassword("aNewPassword");
```

```text
$D4P1$210000$xYdxPK3CM07go8L9Ij400Q==$t/OQKPrcVo+z6Tpg/ANsOiP8xXflHntd5y/1WA73L90=
```

```d4
CreateUser("JS1", "John Smith", "aPasswordToUse");
SetEncryptedPassword("JS1", "$D4P1$210000$xYdxPK3CM07go8L9Ij400Q==$t/OQKPrcVo+z6Tpg/ANsOiP8xXflHntd5y/1WA73L90=");
DropUser("JS1");
```

**See Also**

[Administration, Security](../../../users-guide/security.md) \| [Catalog Object Security](../../../developers-guide/d4-catalog.md#security) \| [Catalog Element Security](../../../developers-guide/d4-catalog.md#security-1) \| [System.CreateUser](System.CreateUser.md) \| [System.CreateUserWithEncryptedPassword](System.CreateUserWithEncryptedPassword.md) \| [System.DropUser](System.DropUser.md) \| [System.HashPassword](System.HashPassword.md) \| [System.UserExists](System.UserExists.md)
