description: Dropping a type that has both a constraint and a special value failed with an internal error, which made the full test run on CI red. It is fixed, with a test that reproduces it.
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, tests/DAE.Server.Tests/GeneratedOperatorDropTest.cs
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
difficulty: easy
repro: verified
----
# A type with a constraint and a special value can be dropped again

One statement that dropped a type's constraint and then its special value failed with *Could not resolve object for ID (…) and name "TV"*. `drop type` runs such a statement itself, and the `alter type` form failed in the same way.

Dropping the special value drops its generated operators, and `DropOperatorNode.DropDeviceOperatorMaps` looked for device maps by resolving every dependent of the type that the catalog store lists. The constraint was already gone from the type in memory, but the store lists it until the type is stored again at the end of the statement.

`DropDeviceOperatorMaps` now skips a dependent that is a part of another object (`header.CatalogObjectID` is not negative). `GeneratedOperatorDropTest.AConstraintAndASpecialAreDroppedTogether` reproduces the fault through both statements.

## Review findings

**Checked, nothing to change**

- *No device map is missed.* Every override of `CatalogObjectID` under `src/engine/DAE/Schema` was listed: they are constraints, defaults, properties, representations, specials, columns, keys and orders. Catalog objects, device operator maps among them, always answer -1.
- *Other parts of a type.* `alter type` stores the type only at its end, so a default or a representation taken off earlier in the statement could have failed as the constraint did. The condition skips every kind of part, so those are covered too.
- *The same fault elsewhere.* The other callers of `SelectObjectDependents` in `DDLNodes.cs` were read. `DropGeneratedDependents` resolves only generated, session and application-transaction objects, and `drop type` calls it after its `alter type` has stored the type again, so it does not meet the stale entry. This is from reading; the `drop type` half of the new test passes through that call.
- *Tests.* The new test is the bug's reproduction, covers both statements and checks the resulting type; no other was needed. `TheDeviceMapOfADroppedOperatorGoesWithIt` still shows that maps are found and dropped.
- *Documentation.* The method's remarks match the code. No architecture page describes this step. No migration note or known-defect entry is needed, because the fault existed only between commits on this branch.
- *Resource cleanup, performance, type safety.* The change is one added condition. It resolves fewer objects than before and holds no resource.

**Found:** no minor or major defect, so nothing was fixed in this pass and no ticket was filed. No new tripwire; the existing `NOTE:` about loading the type's dependents still holds, and its wording was corrected by the implement stage. That `drop type` can be refused after parts of the type are gone is a separate problem, already tracked by `bug-a-refused-drop-type-leaves-a-type-that-cannot-be-loaded` in `blocked/`.

**Run in Debug:** the solution builds with no errors. 228 of 228 tests passed, and the statement-change check reported no change.

- Fixtures (210 cases), for drops, rollbacks and device maps: `GeneratedOperatorDropTest`, `RolledBackDropTest`, `TypeChangeSummaryTest`, `ColumnChangeRollbackTest`, `CatalogRollbackSnapshotTest`, `DeviceClassAttribute*`, `LibraryDropTransactionTest`, `DeviceColumnTypeMappingTests`.
- Coverage scripts (18), for types, operators, constraints and the catalog: `DML`, `Types`, `Types.CompoundEquality`, `Types.Coordinate`, `Types.Length`, `LibraryTypes`, `Operators`, `OperatorText`, `AggregateOperators`, `AggregateOperatorRecompile`, `Constraints`, `TestAdornedConstraints`, `SerializationTypes`, `SerializationOperators`, `SerializationConstraints`, `SystemCatalog`, `SystemCatalogOperators`, `Transaction.RolledBackDrop`.
- Not run: the rest of the suite, which CI runs, and the tests that need a live database server.
