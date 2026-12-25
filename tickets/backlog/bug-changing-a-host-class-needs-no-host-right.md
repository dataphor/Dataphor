description: Installing an operator that runs a .NET class needs a special permission, but changing which .NET class an existing one runs does not, so someone allowed only to alter it can point it at any class the server knows.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, docs/users-guide/security.md
repro: verified
severity: edge-case
likelihood: unusual
tradeoffs: The user must already have been given the right to alter that object, only classes from registered libraries can be named, and 3.1 behaved the same way, so asking for the extra right could stop an existing upgrade script that runs as an ordinary user.
----
# Altering a host class does not ask for the HostImplementation right

## What happens

An operator can run a .NET class instead of a D4 body. Creating one requires the right `System.HostImplementation`. `alter operator X() alter class "Other.Class"` asks only for the right to alter that operator.

Measured 2026-12-24 with `dataphor d4 run --in-process`. The user `Author` had `System.CreateOperator`, and `Alter` and `Execute` on the operator `HB(Integer)`, which was created by `Admin` over `System.IntegerNegateNode`.

- `alter operator HB(Integer) alter class 'System.IntegerAbsNode'` as `Author` succeeded, and `Script` showed the new class.
- `create operator UH(A : Integer) : Integer class 'System.IntegerNegateNode'` as `Author` was refused: *User "Author" does not have access to right "System.HostImplementation"*.

## Where

No alter node in `DDLNodes.cs` checks the right; the create nodes and the compiler's create methods do. The class is changed in two places: `CatalogDeviceSession.AlterClassDefinition`, called by the alter statements of scalar types, devices, and a device's type and operator maps, and `Compiler.AlterBlockClass`, for operators and aggregate operators. Only the operator was run. The others were read in the code; running the same two statements against a device and a scalar type would confirm them.

The create path also checks that the class comes from a library the operator's own library requires (`Plan.CheckClassDependency`). The alter path does not.

## Expected behaviour

Naming a host class needs the same right however it is done. Whether changing only a class's attributes should need it too is open: for a device those are ordinary settings, such as a server name.
