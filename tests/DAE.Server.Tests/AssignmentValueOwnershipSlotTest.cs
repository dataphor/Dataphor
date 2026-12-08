/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// A stack slot owns the value in it: whatever overwrites a slot releases what it displaced. Assignment did not,
	/// so every assignment to a variable of a type the engine keeps in a managed stream - Binary and Graphic - orphaned
	/// the stream behind the value it replaced, for the life of the session
	/// (bug-assigning-a-binary-variable-leaks-its-stream). AssigningABinaryVariableReleasesTheValueItReplaces and
	/// AssigningARowVariableReleasesTheRowItReplaces are that rule in its plain form, and
	/// AssigningThroughAScalarPropertyReleasesTheValueItReplaces is the same store reached through a scalar type's
	/// property, which compiles to a second write of the same slot.
	/// The rest of the cases are the limits of the rule: slots whose value belongs to something else, which an
	/// assignment must leave alone. AssigningToTheVariableOfAForEachOverACursorLeavesTheLoopIntact is the loan a loop
	/// makes - the loop variable holds the one row value the cursor goes on reading into, and releasing it left the
	/// next iteration selecting into a disposed row. EveryTurnOfAForEachReadsItsOwnRow is the other side of that
	/// loan, and the one case here that is not about streams at all: the loop renews the loan at the top of every
	/// turn, so an assignment in the body reaches only the turn it happened on. The cursor form stored the row once,
	/// before the iteration, and so kept what the body had written for the rest of the loop
	/// (bug-a-cursor-loop-variable-stays-stale-once-written). The three cases from
	/// AssigningAfterAForEachReleasesTheValueItReplaces are the two ends of that loan, each of which the engine got
	/// wrong: the mark on the slot was set and never cleared, so once a loop over a variable the script had declared
	/// itself had finished, every assignment to that variable for the rest of the scope released nothing; and the loop
	/// lent the slot with a store that releases nothing, so starting such a loop orphaned whatever the variable
	/// already held (bug-a-loop-variable-stays-borrowed-after-the-loop).
	/// NestedForEachesOverOneVariableLeaveTheOuterLoopsValueAlone is the case a fix to the second of those could have
	/// broken: two loops over one variable are legal D4, and the inner loop displaces an element the outer loop's
	/// source still owns, so a release there would be a release too many.
	/// The other case that release could have broken is a loop over one of the enclosing operator's own operands,
	/// where the value displaced may be the caller's. That case and the var-operand shape of it are the operand half
	/// of this loan and live in <see cref="AssignmentValueOwnershipOperandTest"/>, which carries the argument for
	/// both. How the stream counting works, and why every case whose script raises also asserts on its error, is on
	/// <see cref="AssignmentValueOwnershipTestBase"/>.
	/// </summary>
	[TestFixture]
	public class AssignmentValueOwnershipSlotTest : AssignmentValueOwnershipTestBase
	{
		[Test]
		public void AssigningABinaryVariableReleasesTheValueItReplaces()
		{
			AssertScriptLeavesNoStreams
			(
				String.Format
				(
					@"
						begin
							var LB : Binary := Binary('0001');
							for LI : Integer := 1 to {0} do
								LB := Binary('0002');
							if LB.Value <> '0002' then
								raise Error('The last assignment did not reach the variable.');
						end;
					",
					AssignmentCount
				)
			);
		}

		[Test]
		public void AssigningARowVariableReleasesTheRowItReplaces()
		{
			AssertScriptLeavesNoStreams
			(
				String.Format
				(
					@"
						begin
							var LR : row {{ B : Binary }} := row {{ Binary('0001') B }};
							for LI : Integer := 1 to {0} do
								LR := row {{ Binary('0002') B }};
							if LR.B.Value <> '0002' then
								raise Error('The last assignment did not reach the variable.');
						end;
					",
					RowAssignmentCount
				)
			);
		}

		/// <summary>
		/// A foreach over a cursor lends its loop variable's slot the one row value it reads each row into, and goes
		/// on reading into that same value, so an assignment to the loop variable must not release it: releasing it
		/// left the next iteration selecting into a disposed row. Both forms of the loop variable are covered, because
		/// they are lent two different slots - one the loop pushes for itself, one belonging to a variable the script
		/// already declared - and are marked as lending them in two different places.
		/// </summary>
		/// <remarks>
		/// Assigning to a foreach loop variable is a programming error - the top of the next turn overwrites it - and
		/// it still leaks the value assigned, so these assertions are that the loop runs to its end and counts every
		/// row, not on the stream count. That the loop also *reads* its own row on every turn is a separate rule, and
		/// EveryTurnOfAForEachReadsItsOwnRow below is what pins it: the counting here is done with a variable of its
		/// own and would pass over a loop walking one stale row. A foreach over a list is not covered: a list operand
		/// is copied into the loop, so the elements it lends belong to that copy and no caller value is at risk.
		/// </remarks>
		[Test]
		public void AssigningToTheVariableOfAForEachOverACursorLeavesTheLoopIntact()
		{
			ExecuteScript("create table ZT in System.Temp { ID : Integer, B : Binary, key { ID } }; insert table { row { 1 ID, Binary('0001') B }, row { 2 ID, Binary('0002') B } } into ZT;");

			// One Assert.Multiple over both forms, so that a form-specific regression is not hidden by the other form's failure.
			Assert.Multiple
			(
				() =>
				{
					AssertForEachSeesBothRows
					(
						"a loop variable the loop declares",
						@"
							begin
								var LCount : Integer := 0;
								foreach var LRow in cursor(ZT) do
								begin
									LCount := LCount + 1;
									LRow := row { 9 ID, Binary('000B') B };
								end;
								if LCount <> 2 then
									raise Error('The loop did not see both rows.');
							end;
						"
					);

					AssertForEachSeesBothRows
					(
						"a loop variable the script declares",
						@"
							begin
								var LRow : row { ID : Integer, B : Binary };
								var LCount : Integer := 0;
								foreach LRow in cursor(ZT) do
								begin
									LCount := LCount + 1;
									LRow := row { 9 ID, Binary('000B') B };
								end;
								if LCount <> 2 then
									raise Error('The loop did not see both rows.');
							end;
						"
					);
				}
			);
		}

		/// <summary>
		/// Every turn of a foreach reads the row or element that turn is on, whatever the body has written to the
		/// loop variable: the loop stores its own value in the slot again at the top of each turn. The cursor form
		/// did not - it filled its one row before the iteration began and stored that row once - so an assignment
		/// anywhere in the body replaced what the slot held for the rest of the loop, and every later turn read the
		/// assigned value instead of its own row, with no error and nothing left behind
		/// (bug-a-cursor-loop-variable-stays-stale-once-written). The expansion in
		/// docs/developers-guide/d4-imperative-statements.md, under Foreach Statement, is the specification: its
		/// cursor arm assigns the loop variable inside the loop, as its list arm does.
		/// Three shapes, because the lending code is held in three hand-kept copies and a fix to two of the three is
		/// the thing to prevent: the statement form over a cursor (ForEachNode), the same statement over a list,
		/// which always behaved this way and is what the cursor form is measured against, and the expression form
		/// over a cursor (ListForEachNode), reached through an operator writing back through a var parameter because
		/// that is the only way an expression can write to the loop variable. The third copy, TableForEachNode, has
		/// the same change and no case: the compiler cannot build one, which the NOTE: at that class records.
		/// </summary>
		/// <remarks>
		/// Each shape records the ID it read and then writes to its loop variable, on the first turn only, so that
		/// every shape reads 1, 2, 3 where the loan is renewed and 1, 9, 9 where it is not, and a regression reports
		/// the sequence the loop saw. That is what no other case here asserts: the cases around this one count their
		/// turns with a variable of their own, so they pass over a loop that walked the same stale row three times.
		/// Not on the stream count, which this rule does not change - an assignment to a
		/// loop variable leaks what it displaces either way, measured equal before and after, and the case above and
		/// the operand fixture's var-operand case are what pin that. One Assert.Multiple over the three shapes, so
		/// one shape's failure does not hide the shapes after it.
		/// </remarks>
		[Test]
		public void EveryTurnOfAForEachReadsItsOwnRow()
		{
			ExecuteScript
			(
				@"
					create table ZW in System.Temp { ID : Integer, B : Binary, key { ID } };
					insert table { row { 1 ID, Binary('00F1') B }, row { 2 ID, Binary('00F2') B }, row { 3 ID, Binary('00F3') B } } into ZW;

					create operator ZTurnsOverACursor() : String
					begin
						result := '';
						var LRow : row { ID : Integer, B : Binary };
						var LTurn : Integer := 0;
						foreach LRow in cursor(ZW) do
						begin
							LTurn := LTurn + 1;
							result := result + LRow.ID.ToString();
							if LTurn = 1 then
								LRow := row { 9 ID, Binary('0009') B };
						end;
					end;

					create operator ZTurnsOverAList() : String
					begin
						result := '';
						var LRow : row { ID : Integer, B : Binary };
						var LTurn : Integer := 0;
						foreach LRow in { row { 1 ID, Binary('00F1') B }, row { 2 ID, Binary('00F2') B }, row { 3 ID, Binary('00F3') B } } do
						begin
							LTurn := LTurn + 1;
							result := result + LRow.ID.ToString();
							if LTurn = 1 then
								LRow := row { 9 ID, Binary('0009') B };
						end;
					end;

					// Reads the ID before it writes, and writes only on the turn that reads row 1, so that the shape
					// matches the two statement forms: over a stale slot the later turns read 9 and leave it alone.
					create operator ZStampRow(var ARow : row { ID : Integer, B : Binary }) : Integer
					begin
						result := ARow.ID;
						if ARow.ID = 1 then
							ARow := row { 9 ID, Binary('0009') B };
					end;

					create operator ZTurnsOverACursorExpression() : String
					begin
						result := '';
						var LRow : row { ID : Integer, B : Binary };
						var LSeen : list(Integer) := foreach LRow in cursor(ZW) do ZStampRow(var LRow);
						for var LIndex : Integer := 0 to LSeen.Count() - 1 do
							result := result + LSeen[LIndex].ToString();
					end;
				"
			);

			// One Assert.Multiple over the three shapes, so that a shape-specific regression is not hidden by another
			// shape's failure.
			Assert.Multiple
			(
				() =>
				{
					Assert.That(TurnsSeenBy("ZTurnsOverACursor()"), Is.EqualTo("123"), "the statement form over a cursor: the loop did not read its own row on every turn.");
					Assert.That(TurnsSeenBy("ZTurnsOverAList()"), Is.EqualTo("123"), "the statement form over a list: the loop did not read its own element on every turn.");
					Assert.That(TurnsSeenBy("ZTurnsOverACursorExpression()"), Is.EqualTo("123"), "the expression form over a cursor: the loop did not read its own row on every turn.");
				}
			);
		}

		/// <summary>
		/// A foreach lends its loop variable's slot for the loop and leaves the slot nil on the way out, so the slot
		/// owns its value again once the loop has finished and an assignment after the loop has to release what it
		/// replaces. All four forms the compiler can produce are covered, because the mark that says a slot is lent
		/// belongs to the variable's symbol rather than to the statement: the statement and the expression shape of
		/// foreach, each over a list and over a cursor.
		/// </summary>
		/// <remarks>
		/// Each form assigns many times over, so that a regression reports a count rather than an off-by-one. The
		/// slot is nil coming out of the loop, so the first assignment displaces nothing and a per-assignment
		/// regression leaks one fewer value than it assigns. One Assert.Multiple over the four forms, so that one
		/// form's failure does not hide the forms after it.
		/// </remarks>
		[Test]
		public void AssigningAfterAForEachReleasesTheValueItReplaces()
		{
			Assert.Multiple
			(
				() =>
				{
					AssertShapeLeavesNoStreams
					(
						"the statement form over a list",
						String.Format
						(
							@"
								begin
									var LB : Binary;
									var LCount : Integer := 0;
									foreach LB in {{ Binary('0001'), Binary('0002') }} do
										LCount := LCount + 1;
									if LCount <> 2 then
										raise Error('The loop did not see both elements.');
									for LI : Integer := 1 to {0} do
										LB := Binary('0003');
									if LB.Value <> '0003' then
										raise Error('The last assignment did not reach the variable.');
								end;
							",
							AssignmentCount
						)
					);

					AssertShapeLeavesNoStreams
					(
						"the statement form over a cursor",
						String.Format
						(
							@"
								begin
									var LR : row {{ B : Binary }};
									var LCount : Integer := 0;
									foreach LR in cursor(table {{ row {{ Binary('0001') B }} }}) do
										LCount := LCount + 1;
									if LCount <> 1 then
										raise Error('The loop did not see the row.');
									for LI : Integer := 1 to {0} do
										LR := row {{ Binary('0002') B }};
									if LR.B.Value <> '0002' then
										raise Error('The last assignment did not reach the variable.');
								end;
							",
							RowAssignmentCount
						)
					);

					AssertShapeLeavesNoStreams
					(
						"the expression form over a list",
						String.Format
						(
							@"
								begin
									var LB : Binary;
									var LL : list(Integer) := foreach LB in {{ Binary('0001'), Binary('0002') }} do 1;
									if LL.Count() <> 2 then
										raise Error('The loop did not see both elements.');
									for LI : Integer := 1 to {0} do
										LB := Binary('0003');
									if LB.Value <> '0003' then
										raise Error('The last assignment did not reach the variable.');
								end;
							",
							AssignmentCount
						)
					);

					AssertShapeLeavesNoStreams
					(
						"the expression form over a cursor",
						String.Format
						(
							@"
								begin
									var LR : row {{ B : Binary }};
									var LL : list(Integer) := foreach LR in cursor(table {{ row {{ Binary('0001') B }} }}) do 1;
									if LL.Count() <> 1 then
										raise Error('The loop did not see the row.');
									for LI : Integer := 1 to {0} do
										LR := row {{ Binary('0002') B }};
									if LR.B.Value <> '0002' then
										raise Error('The last assignment did not reach the variable.');
								end;
							",
							RowAssignmentCount
						)
					);
				}
			);
		}

		/// <summary>
		/// The other end of the same loan: a foreach over a variable that already holds a value displaces that value,
		/// which is the slot's own, so the loop has to release it. One release per loop rather than one per iteration,
		/// because only the first lend displaces a value the slot owns - every later one displaces the row or element
		/// the loop itself lent.
		/// </summary>
		/// <remarks>
		/// The cursor arm asserts that two shapes leave the same number of streams behind rather than asserting a count,
		/// because opening a cursor used to copy every stream-backed value on the stack and never release the copies
		/// (bug-a-cursor-copies-the-stack-and-never-gives-it-back). Both shapes paid that cost equally - one row with one
		/// Binary column is on the stack when the cursor opens either way - so the difference between them was this
		/// defect alone. That is fixed and both numbers are now nought; the comparison is kept because what this case is
		/// about is the difference between the two shapes, which is still the thing being measured.
		/// </remarks>
		[Test]
		public void AForEachOverAVariableThatAlreadyHasAValueReleasesIt()
		{
			Assert.Multiple
			(
				() =>
				{
					AssertShapeLeavesNoStreams
					(
						"over a list",
						@"
							begin
								var LB : Binary := Binary('00FF');
								var LCount : Integer := 0;
								foreach LB in { Binary('0001'), Binary('0002'), Binary('0003') } do
									LCount := LCount + 1;
								if LCount <> 3 then
									raise Error('The loop did not see every element.');
							end;
						"
					);

					int inTheLoopVariable =
						StreamsLeftBy
						(
							@"
								begin
									var LR : row { B : Binary } := row { Binary('00FF') B };
									var LCount : Integer := 0;
									foreach LR in cursor(table { row { Binary('0001') B } }) do
										LCount := LCount + 1;
									if LCount <> 1 then
										raise Error('The loop did not see the row.');
								end;
							"
						);

					int inAnotherVariable =
						StreamsLeftBy
						(
							@"
								begin
									var LR : row { B : Binary };
									var LOther : row { B : Binary } := row { Binary('00FF') B };
									var LCount : Integer := 0;
									foreach LR in cursor(table { row { Binary('0001') B } }) do
										LCount := LCount + 1;
									if LCount <> 1 then
										raise Error('The loop did not see the row.');
								end;
							"
						);

					Assert.That(inTheLoopVariable, Is.EqualTo(inAnotherVariable), "over a cursor: the loop left behind the value its variable already held.");
				}
			);
		}

		/// <summary>
		/// Two foreach loops over one variable, which is legal D4 and runs correctly. The inner loop lends a slot the
		/// outer loop is already lending, and the value it displaces is the row or element the outer loop's source
		/// still owns, so the inner loop must release nothing: this is the case that a release without the compiler's
		/// already-lent answer turns into a release too many.
		/// </summary>
		[Test]
		public void NestedForEachesOverOneVariableLeaveTheOuterLoopsValueAlone()
		{
			Assert.Multiple
			(
				() =>
				{
					AssertShapeLeavesNoStreams
					(
						"over two lists",
						@"
							begin
								var LB : Binary;
								var LCount : Integer := 0;
								foreach LB in { Binary('0001'), Binary('0002') } do
									foreach LB in { Binary('0003'), Binary('0004') } do
										LCount := LCount + 1;
								if LCount <> 4 then
									raise Error('The nested loops did not run four times.');
							end;
						"
					);

					AssertShapeLeavesNoStreams
					(
						"over two cursors",
						@"
							begin
								var LR : row { ID : Integer, B : Binary };
								var LCount : Integer := 0;
								foreach LR in cursor(table { row { 1 ID, Binary('0001') B }, row { 2 ID, Binary('0002') B }, key { ID } }) do
									foreach LR in cursor(table { row { 3 ID, Binary('0003') B }, row { 4 ID, Binary('0004') B }, key { ID } }) do
										LCount := LCount + 1;
								if LCount <> 4 then
									raise Error('The nested loops did not run four times.');
							end;
						"
					);
				}
			);
		}

		/// <summary>
		/// Assigning through a property of a scalar type - LB.Value := ... - compiles to the property's write
		/// accessor applied to the variable and an assignment of its result back to the variable, so the source
		/// expression reads the value the assignment is about to replace. The written value is a new stream, so
		/// the replaced one must still be released exactly once.
		/// </summary>
		[Test]
		public void AssigningThroughAScalarPropertyReleasesTheValueItReplaces()
		{
			AssertScriptLeavesNoStreams
			(
				String.Format
				(
					@"
						begin
							var LB : Binary := Binary('0001');
							for LI : Integer := 1 to {0} do
								LB.Value := '0002';
							if LB.Value <> '0002' then
								raise Error('The last assignment did not reach the variable.');
						end;
					",
					AssignmentCount
				)
			);
		}

		/// <summary>Runs one of the loop forms above, failing with the form's name rather than only the engine's error.</summary>
		private void AssertForEachSeesBothRows(string form, string script)
		{
			Assert.That(() => ExecuteScript(script), Throws.Nothing, form + ": the loop did not survive an assignment to its variable.");
		}

		/// <summary>The IDs one of EveryTurnOfAForEachReadsItsOwnRow's loop operators read, in the order its turns read them.</summary>
		private string TurnsSeenBy(string invocation)
		{
			return (string)Process.Evaluate(invocation, null).AsNative;
		}
	}
}
