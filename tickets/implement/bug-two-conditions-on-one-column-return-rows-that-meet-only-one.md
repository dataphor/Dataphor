description: Asking for rows with two conditions on the same column, such as "above 2 and above 4" or "equal to 2 and below 4", can return rows that meet only one of them, or fail with an error when one of the values compared with is missing.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/RestrictTables.cs, src/engine/DAE/Runtime.Instructions/RestrictNode.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/ScanTable.d4, docs/modernization-plan/known-defects.md, docs/migration-notes/d4-language/comparing-and-ordering-values.md
difficulty: medium
repro: verified
severity: wrong-result
likelihood: normal-use
----
# A range the engine reads along an order combines two conditions on one column wrongly

A restriction the engine evaluates itself is often answered by reading along an order from the start of a range to its end (`ScanTable`). It takes at most two conditions on a column. Where the two are not one lower and one upper bound, it keeps the wrong one.

## Reproduced

2026-12-25, `dataphor d4 run --in-process`, a table in `System.Temp` with `I : Integer { nil }` holding 1, 2, 2, 3, 4, 5 and rows with no `I`.

| Asked | Wrong now | Wrong with the prototype below |
|---|---|---|
| Every ordered pair of `=`, `<`, `<=`, `>`, `>=` with (2, 4), (4, 2) and (3, 3), counting rows | 28 of 75 | 0 |
| Every ordered pair with one value missing (`LN : Integer := nil`) and the other 4 | 42 of 50, all *A nil was encountered where a value was expected* | 0 |
| The first 75 again through `TestBackwardsNavigable`, which walks both ways and compares rows | 28 of 75 | 0 |

Examples: `I = 2 and I < 4` returns 1, 2, 2, 3; `I > 2 and I > 4` returns 3, 4, 5. `Decimal` and `String` columns do the same.

## Cause

- `ScanTable.ResolveKeys` keeps the greater of two upper bounds and the lesser of two lower bounds. Of an equality and a comparison it keeps the comparison. It compares the two values before asking whether either is missing.
- `RestrictNode.DetermineScanConditions` calls an equality with a comparison an *open* condition, which gives the range one end where it needs two.
- The table in the comment above `DetermineIsScanable` states the same wrong rules.

## A correction to the original report, and a second fault

The report said `<` and `>` are rewritten as `<=` and `>=` where the type has `Pred` and `Succ`. No shipped type has either operator: `DetermineIsScanable` is the only place in the engine and libraries that names them. So exclusive bounds are the ordinary path, and `Integer` tests them.

The rewrite does run if an application declares an operator of that name for its own purposes, and then it changes the query. With `create operator Succ(const AValue : Integer) : Integer begin result := AValue + 10; end;`, `I > 2` over 2, 4 and 20 returns one row, not two. `ScanTable` handles exclusive bounds itself, so the rewrite can go. Measured: two rows without it.

## Correction

This was built in a separate worktree and measured as above. The coverage scripts `ScanTable`, `Sorts`, `Cursors`, `NodeOptimization`, `TestSargabilityWithConversion` and `SemiTables`, and the fixture `DeviceSupportedAlgorithmTest`, were selected against it: 8 tests ran and passed. Nothing of it is in the tree.

In `ResolveKeys`, keep the array sizing, its nil-skipping entry and its two `NOTE:`s. Replace the loop over the order's columns, which now covers only the columns that have conditions, and add the helper:

```csharp
for (int index = 0; index < Node.ClosedConditions.Count + Node.OpenConditions.Count; index++)
{
	Schema.OrderColumn orderColumn = Node.Order.Columns[index];
	ColumnConditions conditions = (index < Node.ClosedConditions.Count ? Node.ClosedConditions : Node.OpenConditions)[orderColumn.Column];

	// Every condition has to hold, so each one narrows the range, an equality at both ends.
	ScanKey lower = null;
	ScanKey upper = null;
	for (int conditionIndex = 0; conditionIndex < conditions.Count; conditionIndex++)
	{
		string instruction = conditions[conditionIndex].Instruction;
		ScanKey bound = new ScanKey(conditions[conditionIndex].Argument.Execute(Program), Instructions.IsExclusiveInstruction(instruction));

		// No row satisfies a comparison with a missing value
		if (bound.Argument == null)
		{
			_isContradiction = true;
			return;
		}

		if (!Instructions.IsLessInstruction(instruction) && ((lower == null) || IsNarrower(CompareKeyValues(bound.Argument, lower.Argument, orderColumn.Sort.CompareNode), bound)))
			lower = bound;

		if (!Instructions.IsGreaterInstruction(instruction) && ((upper == null) || IsNarrower(CompareKeyValues(upper.Argument, bound.Argument, orderColumn.Sort.CompareNode), bound)))
			upper = bound;
	}

	if ((lower != null) && (upper != null))
	{
		int compareValue = CompareKeyValues(lower.Argument, upper.Argument, orderColumn.Sort.CompareNode);
		if ((compareValue > 0) || ((compareValue == 0) && (lower.IsExclusive || upper.IsExclusive)))
		{
			_isContradiction = true;
			return;
		}
	}

	if (lower != null)
		_firstKeys[index] = lower;

	if (upper != null)
		_lastKeys[index] = upper;
}

/// <summary>Whether a bound replaces the one at the same end of the range, given how far inside that one it is.</summary>
private static bool IsNarrower(int compareValue, ScanKey bound)
{
	return (compareValue > 0) || ((compareValue == 0) && bound.IsExclusive);
}
```

It compares by the order column's own sort, as the scan does (`CompareKeys`), so it no longer compiles a comparison each time a cursor opens.

In `DetermineScanConditions`, one test replaces the existing loop:

```csharp
foreach (ColumnConditions conditions in _conditions)
{
	bool hasEqual = false;
	bool hasLower = false;
	bool hasUpper = false;
	foreach (ColumnCondition condition in conditions)
	{
		hasEqual |= condition.Instruction == Instructions.Equal;
		hasLower |= !Instructions.IsLessInstruction(condition.Instruction);
		hasUpper |= !Instructions.IsGreaterInstruction(condition.Instruction);
	}

	if (hasLower && hasUpper)
		_closedConditions.Add(conditions);
	else
	{
		_openConditions.Add(conditions);
		_openConditionsUseFirstKey = hasLower;
	}

	if (!hasEqual)
		_scanCondition = conditions;
}
```

A column with an equality is a single point, so it need not be the last column of the scan order or ascending.

Out of scope: `DetermineIsScanable` still counts an equality with a comparison as the one range a scan may have, so `A = 1 and A < 5 and B < 5` tests every row. That is correct, and slower than it could be.

## Filed separately

`bug-an-equality-with-a-missing-value-finds-the-row-with-a-nil`, in `fix/`: `SeekTable` breaks the same rule about missing values. It is at another site, and the engine's own generated key lookups may depend on it. Do not change `SeekTable` here.

## TODO

- Make the two changes above, and delete the `Pred`/`Succ` loop from `DetermineIsScanable`.
- Rewrite the comment above `DetermineIsScanable` (the promotion lines and the table of pairs) as the one rule, and correct the open and closed definitions above `DetermineScanConditions`. The remark in `DetermineRestrictionAlgorithm` that says `DetermineIsScanable` "is what rewrites a < or a > into its inclusive form" goes too.
- Extend `ScanTable.d4` without editing its existing lines. Use `TestRestriction` over a table with duplicates and nils for each kind of pair: equality with each comparison, two upper bounds, two lower bounds, equal values with one bound exclusive, and both orders of writing. Add a missing value first and second, one `Decimal` or `String` pair, and one `TestBackwardsNavigable`. Its second expression must itself go backwards: a range on the key does, an `or` does not. The scripts run from the runtime layout, so rebuild the solution after editing.
- Cover the `Succ` case there too, and drop the operator afterwards.
- Add the next free K number to `known-defects.md` (K82 was the last on 2026-12-25), covering both faults.
- Add a migration note beside the *A range condition the engine evaluates itself* row in `comparing-and-ordering-values.md`, naming `Succ` and `Pred` in `Look for`. The page had 2,187 words of its 4,000. Run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- Build `Dataphor.slnx`, then run the scripts and the fixture listed under *Correction*, in parallel parts. Where a server is available, add `AnEngineAlgorithmOverADeviceSequenceAnswersWhatTheEngineAnswers` on both live fixtures.
