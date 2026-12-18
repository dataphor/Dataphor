# System.CreateUserWithEncryptedPassword

**Declarations**

```d4
create operator .System.CreateUserWithEncryptedPassword(const AUserID : System.UserID, const AUserName : System.String, const AEncryptedPassword : System.String)
 class "System.SystemCreateUserWithEncryptedPasswordNode" static tags { DAE.IsRemotable = "False", DAE.IsFunctional = "False" };
create operator .System.CreateUserWithEncryptedPassword(const AUserID : System.UserID, const AUserName : System.String, const AEncryptedPassword : System.String, const AGroupName : System.String)
 class "System.SystemCreateUserWithEncryptedPasswordNode"
    static tags
    { 
        
        DAE.IsRemotable = "False", 
        DAE.IsFunctional = "False", 
        DAE.IsDeprecated = "True"
    };
```

**Remarks**

Creates a user with the password specified by the already-stored password.

The value given must be one [System.HashPassword](System.HashPassword.md) produced, or the empty string for an account with no password. Anything else is refused with error 106216, including the value [System.EncryptPassword](System.EncryptPassword.md) returns, which was what this operator took before release 4.0 and which no login matches now.

**Using System.CreateUserWithEncryptedPassword**

```d4
select HashPassword("Password");
```

```text
$D4P1$210000$Y4Zsrq/CRRyXhqpuOi3paQ==$DoDkStZ+Qg6p4UWquYY7zlkdNoxB89fw+Mu7/uyspYo=
```

```d4
CreateUserWithEncryptedPassword
(
  "JS1",
  "JohnSmith1",
  "$D4P1$210000$Y4Zsrq/CRRyXhqpuOi3paQ==$DoDkStZ+Qg6p4UWquYY7zlkdNoxB89fw+Mu7/uyspYo="
);

DropUser("JS1");
```

**See Also**

[Administration, Security](../../../users-guide/security.md) \| [Catalog Object Security](../../../developers-guide/d4-catalog.md#security) \| [Catalog Element Security](../../../developers-guide/d4-catalog.md#security-1) \| [System.CreateRight](System.CreateRight.md) \| [System.CreateRole](System.CreateRole.md) \| [System.CreateUser](System.CreateUser.md) \| [System.ChangePassword](System.ChangePassword.md) \| [System.AddUserToRole](System.AddUserToRole.md) \| [System.DropUser](System.DropUser.md) \| [System.GrantRightToUser](System.GrantRightToUser.md) \| [System.HashPassword](System.HashPassword.md) \| [System.RemoveUserFromRole](System.RemoveUserFromRole.md) \| [System.RevokeRightFromUser](System.RevokeRightFromUser.md) \| [System.RevertRightForUser](System.RevertRightForUser.md) \| [System.SetEncryptedPassword](System.SetEncryptedPassword.md) \| [System.SetPassword](System.SetPassword.md) \| [System.SetUserName](System.SetUserName.md) \| [System.UserExists](System.UserExists.md) \| [System.UserHasRight](System.UserHasRight.md)
