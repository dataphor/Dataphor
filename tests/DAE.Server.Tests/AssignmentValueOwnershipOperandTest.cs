/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// A call owns the values handed to its operands: when the call ends it releases every argument value that
	/// nothing else holds, and leaves alone every argument value something else lent it. Whether a call owns the value
	/// it was handed for an operand is a property of the plan node that produced the argument - a node that reads a
	/// stack slot, or a column of a row in one, can lend the value it already holds, where a literal, a conversion or
	/// another call produces one nothing else holds - and not of the operand's modifier, which is all the call used to
	/// look at (bug-an-operator-argument-is-released-by-the-wrong-owner). Reading ownership off the modifier held a
	/// stream for the life of the session on every call with a const operand, which is most calls, and released a
	/// row's own column out from under the row whenever one was read. The four cases from
	/// AConstOperandReleasesTheValueComputedForIt through ARowsColumnReadIntoSomethingThatOwnsItStaysReadable are that
	/// decision in its four shapes.
	/// A parameter's slot is a slot like any other once the call is running, so writing it releases what it displaced,
	/// which is what the three cases from AnOperatorThatAssignsToAVarParameterReleasesTheValueItReplaces assert - the
	/// second of them on the path out of a raise, where the write still has to be collected, and the third for an in
	/// operand, which is passed by value, so the slot holds a copy and it is the copy the write releases.
	/// AnOperatorWithAResultThatAssignsToAnInParameterLeavesTheCallersValueAlone is that copy seen from the caller: a
	/// function whose body writes one of its in operands, where the caller's variable has to come back unchanged and
	/// the copy must not be left behind.
	/// TheSameVariablePassedTwiceByReferenceStillRuns and
	/// TheSameVariablePassedTwiceToConstParametersLeavesNoStreamBehind are the two shapes in which a call used to hand
	/// one caller value to two callee slots. The slot half of the rule - what an ordinary assignment outside a call
	/// owns and releases - is in <see cref="AssignmentValueOwnershipSlotTest"/>.
	/// AForEachOverAnOperandLeavesTheCallersValueAlone is the operand half of the loan that fixture's foreach cases
	/// are about, and the case that fixing them turned up: a loop over one of the enclosing operator's own operands,
	/// where the value displaced may be the caller's. A const operand's value is never the loop's to release - the
	/// call site settles whether the call owns it - and an in operand's is, because the loop writing the slot is what
	/// stops the compiler promoting the operand to const and passing it by reference.
	/// AForEachOverAConstOperandReleasesTheValueComputedForIt is that loop where the caller computed the argument
	/// instead of reading it out of a variable, and the shape in which leaving a const operand's value alone went
	/// wrong: the loop leaves the slot it borrowed nil on every path out, so the hand-back after the call gave the
	/// cleanup that nil and the computed value the call owned was released by nobody - one stream for the life of
	/// the session per call over a Binary or a Graphic
	/// (bug-a-loop-over-a-read-only-parameter-orphans-a-computed-argument). A const operand's slot cannot be
	/// assigned to, so the call no longer hands it back at all and the cleanup reads the value the argument node
	/// produced, which is where that question was already settled; that case's five shapes are the three
	/// constructs that lend a loop variable's slot and the two loans - an in operand, and a row read out of a
	/// variable - that have to go on balancing either side of the change.
	/// The var shape of the lent-argument case passes only because the caller's slot owns the value it passed, and
	/// AVarOperandGivenTheCallersLoopVariableLeavesTheLoopsValueAlone is the shape where it does not: the caller's own
	/// loop variable as the argument, holding a row or element the iterator owns and the loop goes on reading. A var
	/// operand's slot used to be an alias of the caller's whatever the caller passed, so an assignment in the body -
	/// or a foreach inside it - released a value the caller's loop was still using and the loop then read a released
	/// one; a var operand whose caller's slot is borrowed is now copied for the call, so the callee's slot owns
	/// what it releases
	/// (bug-a-var-parameter-written-in-the-body-can-release-a-callers-loop-value). Two of that case's shapes are
	/// measured against the equivalent direct assignment to a loop variable rather than against nought, because the
	/// write-back hands the caller's loop variable the operator's output and the next plain store into that slot
	/// displaces it without releasing it - the same accepted tradeoff as the direct assignment, and now the same size.
	/// The three IfNil cases are the same ownership decision at the one site that sits outside the machinery enforcing
	/// it: a node that overrides InternalExecute(Program) itself is never reached by CleanupOperand, and IfNil copied
	/// the argument it chose and released nothing, so every call over a value the call owned held a stream for the
	/// life of the session (bug-ifnil-leaks-the-value-it-copies); the second is the loan, which that fix must not
	/// start releasing, and the third is that loan where the compiler has rewritten IfNil's own arguments, because
	/// the loan is granted to whichever node sits in the operand slot when the question is asked and asking before
	/// the rewrite granted it to the node underneath a conversion.
	/// The four row-equality cases are the same site again, and the pair of nodes that missed both halves of the rule
	/// at once: nothing asked either argument node to lend, so both copied the row they were handed, and the execute
	/// override then released neither copy - a stream per stream-backed column per side on every comparison, whether
	/// the rows were computed or read out of a variable (bug-row-equality-leaks-the-rows-it-compares). The first
	/// case's four shapes each reach a different part of that fix, the generic row operand among them, which is the
	/// run-time branch that plans a second comparison over the values it has just evaluated; the second case is the
	/// loan, read rather than counted; the third is that loan with the same rewritten argument the IfNil case above
	/// covers, which is where the defect was first found
	/// (bug-row-equality-change-breaks-implicitconversions); and the fourth is the equality the compiler generates
	/// for a compound scalar type, which leaked over the compound row behind the value for the same two reasons.
	/// ACallWhoseLaterArgumentRaisesReleasesTheArgumentsAlreadyEvaluated is the error path of the same operand
	/// cleanup: it used to be skipped altogether when an argument of a call raised, because the execute shapes
	/// evaluated their arguments before entering the try whose finally cleans them up, so every argument evaluated
	/// before the one that raised was orphaned (bug-an-argument-is-orphaned-when-a-later-one-raises).
	/// AFailedCallLeavesAVarOperandEvaluatedBeforeTheRaiseAlone is the limit of that release, and the reason the
	/// failure path cannot reuse the cleanup that runs after a call: a var operand has no callee value to write back
	/// when the call never happened, and writing one runs the type's validate handlers - user D4 - while the
	/// argument's error is unwinding.
	/// How the stream counting works, and why every case whose script raises also asserts on its error, is on
	/// <see cref="AssignmentValueOwnershipTestBase"/>.
	/// </summary>
	// NOTE: 1,241 lines and 21 cases at the split, 1,352 and 22 now - the largest of the three, and the one a new
	// operand-ownership case lands in. If it passes the roughly 1,500 lines at which the undivided fixture was
	// split, the next partition is already visible in the summary above: the ownership decision at the call site
	// (the const, in and var operand cases), the two nodes that override InternalExecute and so sit outside that
	// machinery (IfNil and row equality), and the error path (a later argument raising). Split along those rather
	// than growing the summary.
	[TestFixture]
	public class AssignmentValueOwnershipOperandTest : AssignmentValueOwnershipTestBase
	{
		/// <summary>
		/// A var parameter's slot is an alias of the caller's slot, not a copy, so the body's assignment releases the
		/// value the caller's slot still points at and the write-back after the call is what hands the new value over.
		/// Asserting the value as well as the count is what would catch a later change that gave the callee a copy:
		/// the count would still balance and the caller would silently stop seeing the assignment.
		/// </summary>
		[Test]
		public void AnOperatorThatAssignsToAVarParameterReleasesTheValueItReplaces()
		{
			ExecuteScript("create operator ZReplace(var AB : Binary) begin AB := Binary('0003'); end;");

			AssertScriptLeavesNoStreams
			(
				@"
					begin
						var LB : Binary := Binary('0001');
						ZReplace(var LB);
						if LB.Value <> '0003' then
							raise Error('The call did not hand the assigned value back to the caller.');
					end;
				"
			);
		}

		/// <summary>
		/// The same, for a body that raises after assigning. The value asserted here is the new behaviour: the caller
		/// now sees the callee's last assignment even though the call raised, where before this fix it saw the value
		/// the variable had before the call. The write-back used to sit on the success path only, which is both why
		/// the old value survived and why the assigned one leaked; it now runs on every exit path, and releasing what
		/// an assignment displaces would be a use-after-free without that. docs/migration-notes.md records the change.
		/// </summary>
		[Test]
		public void AnOperatorThatRaisesAfterAssigningToAVarParameterReleasesTheValueItReplaces()
		{
			ExecuteScript("create operator ZRaiseAfterAssign(var AB : Binary) begin AB := Binary('0004'); raise Error('ZRaiseAfterAssign'); end;");

			AssertScriptLeavesNoStreams
			(
				@"
					begin
						var LB : Binary := Binary('0001');
						var LCaught : Integer := 0;
						try
							ZRaiseAfterAssign(var LB);
						except
							on E : Error do
								LCaught := 1;
						end;
						if LCaught <> 1 then
							raise Error('The operator did not raise.');
						if LB.Value <> '0004' then
							raise Error('The raising call did not hand the assigned value back to the caller.');
					end;
				"
			);
		}

		/// <summary>
		/// An in parameter's slot holds a copy the callee owns, so a body that assigns to one releases that copy - and
		/// the cleanup the call ends with releases the operand value too. Both must name the same value, or the call
		/// releases the copy twice; the engine turns a second release of one stream into an error, so this case fails
		/// loudly rather than quietly. An in operand the body never assigns to is promoted to const when the operator
		/// is compiled, so an operand that is still in by the time the call runs is one the body does assign to. The
		/// const case AConstOperandReleasesTheValueComputedForIt is the other shape in which that cleanup releases.
		/// </summary>
		[Test]
		public void AnOperatorThatAssignsToAnInParameterReleasesTheValueItReplaces()
		{
			ExecuteScript("create operator ZReplaceIn(AB : Binary) begin AB := Binary('0005'); end;");

			AssertScriptLeavesNoStreams
			(
				@"
					begin
						var LB : Binary := Binary('0001');
						ZReplaceIn(LB);
						if LB.Value <> '0001' then
							raise Error('A by-value call reached the caller''s variable.');
					end;
				"
			);
		}

		/// <summary>
		/// The same variable passed to two by-reference parameters of one call. Each of the callee's slots gets its
		/// own value, so the body's two assignments release two different values rather than one value twice; the
		/// caller ends with the last write-back, which is what the call did before any of this. Such a call is a
		/// programming error - one of the two writes is always lost - and it still leaks the write that is lost, so
		/// the assertion here is on the value and on the call completing, not on the count.
		/// </summary>
		[Test]
		public void TheSameVariablePassedTwiceByReferenceStillRuns()
		{
			ExecuteScript("create operator ZTwo(var AB : Binary, var AC : Binary) begin AB := Binary('0006'); AC := Binary('0007'); end;");

			ExecuteScript
			(
				@"
					begin
						var LB : Binary := Binary('0001');
						ZTwo(var LB, var LB);
						if LB.Value <> '0007' then
							raise Error('The last write-back did not reach the caller.');
					end;
				"
			);
		}

		/// <summary>
		/// A foreach over one of the enclosing operator's own operands, which is legal D4 and the one shape where the
		/// value the loop displaces may belong to the caller rather than to the slot. Three modifiers, three answers.
		/// A const operand is not the loop's to release at all: its value may have been lent to the call by the
		/// argument that produced it, and the call site settles whether the call owns it. An in operand's slot holds a
		/// value of its own, so the loop releases it - and the loop writing the slot is what keeps the compiler from
		/// promoting the operand to const and passing it by reference, which is how an in operand came to be holding
		/// the caller's own value here. A var operand's slot is an alias of the caller's, which the caller's slot owns
		/// until the write-back after the call, so the loop releases it exactly as an assignment to a var parameter
		/// does.
		/// </summary>
		/// <remarks>
		/// Each shape asserts the caller's value as well as the count, because the failure this guards against is a
		/// release of a value someone else still names: the count balances in that case and the caller's next read
		/// fails with "StreamID (n) not found". The var shape reads nil instead, the loop having nulled the slot whose
		/// final value the write-back hands back.
		/// </remarks>
		[Test]
		public void AForEachOverAnOperandLeavesTheCallersValueAlone()
		{
			ExecuteScript("create operator ZForEachIn(AB : Binary) : Integer begin var LCount : Integer := 0; foreach AB in { Binary('0001'), Binary('0002') } do LCount := LCount + 1; result := LCount; end;");
			ExecuteScript("create operator ZForEachConst(const AB : Binary) : Integer begin var LCount : Integer := 0; foreach AB in { Binary('0001'), Binary('0002') } do LCount := LCount + 1; result := LCount; end;");
			ExecuteScript("create operator ZForEachVar(var AB : Binary) : Integer begin var LCount : Integer := 0; foreach AB in { Binary('0001'), Binary('0002') } do LCount := LCount + 1; result := LCount; end;");

			Assert.Multiple
			(
				() =>
				{
					AssertShapeLeavesNoStreams
					(
						"an in operand",
						@"
							begin
								var LB : Binary := Binary('00FF');
								var LI : Integer := ZForEachIn(LB);
								if LI <> 2 then
									raise Error('The loop did not see both elements.');
								if LB.Value <> '00FF' then
									raise Error('The call did not leave the caller''s value alone.');
							end;
						"
					);

					AssertShapeLeavesNoStreams
					(
						"a const operand",
						@"
							begin
								var LB : Binary := Binary('00FF');
								var LI : Integer := ZForEachConst(LB);
								if LI <> 2 then
									raise Error('The loop did not see both elements.');
								if LB.Value <> '00FF' then
									raise Error('The call did not leave the caller''s value alone.');
							end;
						"
					);

					AssertShapeLeavesNoStreams
					(
						"a var operand",
						@"
							begin
								var LB : Binary := Binary('00FF');
								var LI : Integer := ZForEachVar(var LB);
								if LI <> 2 then
									raise Error('The loop did not see both elements.');
								if not(IsNil(LB)) then
									raise Error('A loop over a var parameter must hand the caller back the nil the slot holds once the loop has finished.');
							end;
						"
					);
				}
			);
		}

		/// <summary>
		/// The same loop over the enclosing operator's own operand, where the caller computed the argument rather
		/// than reading it out of a variable - the shape in which not releasing a const operand's value lost it. A
		/// foreach leaves the slot it borrowed nil on every path out, which is what makes the loop variable nil once
		/// the loop has finished, and the call used to hand its cleanup the slot's final value: the cleanup was given
		/// that nil, released nothing, and the value the call owned was left with no owner - one managed stream for
		/// the life of the session per call over a picture or document value
		/// (bug-a-loop-over-a-read-only-parameter-orphans-a-computed-argument). A const operand's slot cannot be
		/// assigned to, so the call no longer hands it back at all and the cleanup reads the value the argument node
		/// produced, which is where the ownership question was already settled.
		/// </summary>
		/// <remarks>
		/// Three of the shapes are the defect, one per construct that lends a loop variable's slot and is reachable
		/// from the compiler: the foreach statement over a list, the foreach expression over a list
		/// (ListForEachNode) and the foreach statement over a cursor, the last of them over a row rather than a
		/// scalar. The other two balanced before the fix and have to go on balancing: the in operand, whose slot a
		/// body can write and whose hand-back is therefore load-bearing, and the cursor shape with the row read out
		/// of a variable, which is the loan - the caller still owns that value and nothing here may release it.
		/// There is deliberately no var shape with a computed argument: a var argument must be a variable
		/// (ConstantObjectCannotBePassedByReference), so the shape does not exist.
		/// Each shape asserts what the loop saw as well as the count, because a change that balanced the count by
		/// not running the loop at all would otherwise pass.
		/// </remarks>
		[Test]
		public void AForEachOverAConstOperandReleasesTheValueComputedForIt()
		{
			ExecuteScript("create operator ZWalkIn(AB : Binary) : Integer begin var LCount : Integer := 0; foreach AB in { Binary('0001'), Binary('0002') } do LCount := LCount + 1; result := LCount; end;");
			ExecuteScript("create operator ZWalkConst(const AB : Binary) : Integer begin var LCount : Integer := 0; foreach AB in { Binary('0001'), Binary('0002') } do LCount := LCount + 1; result := LCount; end;");
			ExecuteScript("create operator ZWalkConstExpression(const AB : Binary) : Integer begin var LL : list(Integer) := foreach AB in { Binary('0001'), Binary('0002') } do 1; result := LL.Count(); end;");
			ExecuteScript("create operator ZWalkConstRow(const ARow : row { ID : Integer, B : Binary }) : Integer begin var LCount : Integer := 0; foreach ARow in cursor(table { row { 1 ID, Binary('00F1') B }, row { 2 ID, Binary('00F2') B }, key { ID } }) do LCount := LCount + 1; result := LCount; end;");

			Assert.Multiple
			(
				() =>
				{
					AssertShapeLeavesNoStreams
					(
						"an in operand, the argument computed",
						@"
							begin
								var LI : Integer := ZWalkIn(Binary('00FF'));
								if LI <> 2 then
									raise Error('The loop did not see both elements.');
							end;
						"
					);

					AssertShapeLeavesNoStreams
					(
						"a const operand walked by a list foreach, the argument computed",
						@"
							begin
								var LI : Integer := ZWalkConst(Binary('00FF'));
								if LI <> 2 then
									raise Error('The loop did not see both elements.');
							end;
						"
					);

					AssertShapeLeavesNoStreams
					(
						"a const operand walked by the foreach expression form, the argument computed",
						@"
							begin
								var LI : Integer := ZWalkConstExpression(Binary('00FF'));
								if LI <> 2 then
									raise Error('The loop did not see both elements.');
							end;
						"
					);

					AssertShapeLeavesNoStreams
					(
						"a const row operand walked by a cursor foreach, the argument computed",
						@"
							begin
								var LI : Integer := ZWalkConstRow(row { 9 ID, Binary('00FF') B });
								if LI <> 2 then
									raise Error('The loop did not see both rows.');
							end;
						"
					);

					AssertShapeLeavesNoStreams
					(
						"a const row operand walked by a cursor foreach, the row lent by a variable",
						@"
							begin
								var LR : row { ID : Integer, B : Binary } := row { 9 ID, Binary('00FF') B };
								var LI : Integer := ZWalkConstRow(LR);
								if LI <> 2 then
									raise Error('The loop did not see both rows.');
								if LR.B.Value <> '00FF' then
									raise Error('The call did not leave the caller''s row alone.');
							end;
						"
					);
				}
			);
		}

		/// <summary>
		/// A var operand whose argument is the caller's own loop variable, which is the one shape where the slot the
		/// callee writes to holds a value the slot does not own. A var operand's slot is an alias of the caller's, so an
		/// assignment in the body - or a foreach inside it - released whatever that slot held; where the caller passed
		/// its loop variable, the value released is the row or element the iterator owns and the loop goes on reading,
		/// so the loop read a released value one iteration later. The callee cannot tell which it was given: an
		/// operator is compiled once, independently of its call sites. The call site can, and now copies the value for
		/// the callee's slot, so the callee owns what it releases and the caller's loop keeps what the iterator lent it.
		/// </summary>
		/// <remarks>
		/// The two shapes whose body assigns are measured against the equivalent direct assignment to a loop variable
		/// rather than against nought, because the write-back into the loop variable's slot leaks the value it hands
		/// over exactly as that assignment does - the next plain store into the slot displaces it without releasing it,
		/// the accepted tradeoff recorded on the borrowed branch of AssignmentNode. What this case pins is that the two now
		/// leak equally: what went was the double release, not that leak. The read-only and inner-foreach shapes
		/// balance outright, and are what would catch a fix that paid a copy per call on the read path.
		/// </remarks>
		[Test]
		public void AVarOperandGivenTheCallersLoopVariableLeavesTheLoopsValueAlone()
		{
			ExecuteScript("create operator ZVarLoopRowAssigns(var ARow : row { ID : Integer, B : Binary }) begin ARow := row { 9 ID, Binary('0009') B }; end;");
			ExecuteScript("create operator ZVarLoopAssigns(var AB : Binary) begin AB := Binary('0009'); end;");
			ExecuteScript("create operator ZVarLoopRowReads(var ARow : row { ID : Integer, B : Binary }) : String begin result := ARow.B.Value; end;");
			ExecuteScript("create operator ZVarLoopReads(var AB : Binary) : String begin result := AB.Value; end;");
			ExecuteScript("create operator ZVarLoopInnerForEach(var AB : Binary) : Integer begin var LCount : Integer := 0; foreach AB in { Binary('0001'), Binary('0002') } do LCount := LCount + 1; result := LCount; end;");

			Assert.Multiple
			(
				() =>
				{
					AssertShapeLeavesNoStreams
					(
						"over a cursor, the operator only reading the row",
						@"
							begin
								var LR : row { ID : Integer, B : Binary };
								var LCount : Integer := 0;
								foreach LR in cursor(table { row { 1 ID, Binary('00F1') B }, row { 2 ID, Binary('00F2') B }, key { ID } }) do
								begin
									if ZVarLoopRowReads(var LR) <> LR.B.Value then
										raise Error('The operator did not read the row it was given, or the call left it unreadable.');
									LCount := LCount + 1;
								end;
								if LCount <> 2 then
									raise Error('The loop did not see both rows.');
							end;
						"
					);

					AssertShapeLeavesNoStreams
					(
						"over a list, the operator only reading the element",
						@"
							begin
								var LB : Binary;
								var LCount : Integer := 0;
								foreach LB in { Binary('00F1'), Binary('00F2') } do
								begin
									if ZVarLoopReads(var LB) <> LB.Value then
										raise Error('The operator did not read the element it was given, or the call left it unreadable.');
									LCount := LCount + 1;
								end;
								if LCount <> 2 then
									raise Error('The loop did not see both elements.');
							end;
						"
					);

					AssertShapeLeavesNoStreams
					(
						"over a list, with a foreach inside the operator",
						@"
							begin
								var LB : Binary;
								var LCount : Integer := 0;
								foreach LB in { Binary('00F1'), Binary('00F2') } do
								begin
									if ZVarLoopInnerForEach(var LB) <> 2 then
										raise Error('The loop inside the operator did not see both of its elements.');
									LCount := LCount + 1;
								end;
								if LCount <> 2 then
									raise Error('The outer loop did not see both elements.');
							end;
						"
					);

					int throughTheCallOverACursor =
						StreamsLeftBy
						(
							@"
								begin
									var LR : row { ID : Integer, B : Binary };
									var LCount : Integer := 0;
									foreach LR in cursor(table { row { 1 ID, Binary('00F1') B }, row { 2 ID, Binary('00F2') B }, key { ID } }) do
									begin
										ZVarLoopRowAssigns(var LR);
										if LR.B.Value <> '0009' then
											raise Error('The operator''s assignment did not reach the caller''s variable.');
										LCount := LCount + 1;
									end;
									if LCount <> 2 then
										raise Error('The loop did not see both rows.');
								end;
							"
						);

					int directlyOverACursor =
						StreamsLeftBy
						(
							@"
								begin
									var LR : row { ID : Integer, B : Binary };
									var LCount : Integer := 0;
									foreach LR in cursor(table { row { 1 ID, Binary('00F1') B }, row { 2 ID, Binary('00F2') B }, key { ID } }) do
									begin
										LR := row { 9 ID, Binary('0009') B };
										if LR.B.Value <> '0009' then
											raise Error('The assignment did not reach the variable.');
										LCount := LCount + 1;
									end;
									if LCount <> 2 then
										raise Error('The loop did not see both rows.');
								end;
							"
						);

					Assert.That(throughTheCallOverACursor, Is.EqualTo(directlyOverACursor), "over a cursor, the operator assigning: the call left behind more than the same assignment made directly.");

					int throughTheCallOverAList =
						StreamsLeftBy
						(
							@"
								begin
									var LB : Binary;
									var LCount : Integer := 0;
									foreach LB in { Binary('00F1'), Binary('00F2') } do
									begin
										ZVarLoopAssigns(var LB);
										if LB.Value <> '0009' then
											raise Error('The operator''s assignment did not reach the caller''s variable.');
										LCount := LCount + 1;
									end;
									if LCount <> 2 then
										raise Error('The loop did not see both elements.');
								end;
							"
						);

					int directlyOverAList =
						StreamsLeftBy
						(
							@"
								begin
									var LB : Binary;
									var LCount : Integer := 0;
									foreach LB in { Binary('00F1'), Binary('00F2') } do
									begin
										LB := Binary('0009');
										if LB.Value <> '0009' then
											raise Error('The assignment did not reach the variable.');
										LCount := LCount + 1;
									end;
									if LCount <> 2 then
										raise Error('The loop did not see both elements.');
								end;
							"
						);

					Assert.That(throughTheCallOverAList, Is.EqualTo(directlyOverAList), "over a list, the operator assigning: the call left behind more than the same assignment made directly.");
				}
			);
		}

		/// <summary>
		/// An operator with a return type whose body assigns to one of its own in parameters. The compiler promotes an
		/// in operand the body never assigns to to const, which is passed by reference rather than copied, and it read
		/// the wrong operand's symbol to decide that whenever the operator had a result - so an operand the body does
		/// assign to could be promoted, and the body's assignment then released the caller's value out from under the
		/// caller. Two operands and a result is the smallest shape that shows it; the arguments are deliberately two
		/// different variables, because this needs no repeated argument.
		/// </summary>
		[Test]
		public void AnOperatorWithAResultThatAssignsToAnInParameterLeavesTheCallersValueAlone()
		{
			ExecuteScript("create operator ZResultAssignsIn(AB : Binary, AC : Binary) : Integer begin AB := Binary('0008'); result := 1; end;");

			AssertScriptLeavesNoStreams
			(
				@"
					begin
						var LB : Binary := Binary('0001');
						var LC : Binary := Binary('0002');
						var LI : Integer := ZResultAssignsIn(LB, LC);
						if LB.Value <> '0001' then
							raise Error('A by-value call reached the caller''s variable.');
					end;
				"
			);
		}

		/// <summary>
		/// One variable passed to two const parameters of one call. Neither slot can be assigned to - the compiler makes
		/// a const operand's symbol constant - so neither can release anything and neither needs a value of its own.
		/// Giving the second one a copy leaked it: the caller takes a const operand's value back, so nothing released
		/// the copy. This is an ordinary call - two parameters of the same type, the same variable for both - and it is
		/// also what every operator whose body assigns to neither parameter compiles to, because those are promoted
		/// from in to const.
		/// </summary>
		[Test]
		public void TheSameVariablePassedTwiceToConstParametersLeavesNoStreamBehind()
		{
			ExecuteScript("create operator ZTwoConst(const AB : Binary, const AC : Binary) : Integer begin result := 0; if AB.Value = AC.Value then result := 1; end;");

			AssertScriptLeavesNoStreams
			(
				@"
					begin
						var LB : Binary := Binary('0001');
						var LI : Integer := ZTwoConst(LB, LB);
						if LI <> 1 then
							raise Error('The call did not see the value in both parameters.');
					end;
				"
			);
		}

		/// <summary>
		/// A const operand given a value computed for the call - here a Binary selector, the shape every literal large
		/// value takes. Nothing but the call ever names that value, so the call has to release it; it used to release
		/// nothing at all for a const operand, holding one stream per call for the life of the session. Both a function
		/// and a procedure, because the two were different bugs historically - the promotion of a by-value operand to
		/// const read the wrong operand's symbol for every operator with a result until
		/// bug-assigning-a-binary-variable-leaks-its-stream - and a regression could reach one and not the other. The
		/// function's result and the procedure's own raise are the value assertions: a call that stopped seeing its
		/// argument would fail rather than pass quietly.
		/// </summary>
		/// <remarks>
		/// What makes the case worth its run time beyond the two operators it declares: the compiler promotes a
		/// by-value operand the body never assigns to to const, and every comparison, conversion, selector and property
		/// accessor the engine generates for a scalar type declares const outright, so nearly every D4 expression
		/// reaches this decision.
		/// </remarks>
		[Test]
		public void AConstOperandReleasesTheValueComputedForIt()
		{
			ExecuteScript("create operator ZConstSees(const AB : Binary) : Integer begin result := 0; if AB.Value = '0001' then result := 1; end;");
			ExecuteScript("create operator ZConstChecks(const AB : Binary) begin if AB.Value <> '0001' then raise Error('The procedure did not see the value it was given.'); end;");

			Assert.Multiple
			(
				() =>
				{
					AssertShapeLeavesNoStreams
					(
						"a function",
						String.Format
						(
							@"
								begin
									var LSeen : Integer := 0;
									for LI : Integer := 1 to {0} do
										LSeen := LSeen + ZConstSees(Binary('0001'));
									if LSeen <> {0} then
										raise Error('A call did not see the value computed for it.');
								end;
							",
							AssignmentCount
						)
					);

					AssertShapeLeavesNoStreams
					(
						"a procedure",
						String.Format
						(
							@"
								begin
									for LI : Integer := 1 to {0} do
										ZConstChecks(Binary('0001'));
								end;
							",
							AssignmentCount
						)
					);
				}
			);
		}

		/// <summary>
		/// The other side of the same decision, and the path that must keep working: a const operand given a variable is
		/// handed the slot's own value rather than a copy, so the call must release nothing. Releasing it would leave the
		/// caller's variable naming a released stream - which is what reading ownership off the modifier the other way
		/// round would do - and nothing covered this before. The loop repeats the call so that a per-call release reports
		/// a full count, and both the result and the variable are read afterwards.
		/// </summary>
		[Test]
		public void AConstOperandGivenAVariableLeavesTheCallersValueAlone()
		{
			ExecuteScript("create operator ZConstSeesVariable(const AB : Binary) : Integer begin result := 0; if AB.Value = '0001' then result := 1; end;");

			AssertScriptLeavesNoStreams
			(
				String.Format
				(
					@"
						begin
							var LB : Binary := Binary('0001');
							var LSeen : Integer := 0;
							for LI : Integer := 1 to {0} do
								LSeen := LSeen + ZConstSeesVariable(LB);
							if LSeen <> {0} then
								raise Error('A call did not see the variable''s value.');
							if LB.Value <> '0001' then
								raise Error('A call released the caller''s value.');
						end;
					",
					AssignmentCount
				)
			);
		}

		/// <summary>
		/// A by-value operand given a row variable's column. The node that reads a column used to hand over the row's own
		/// value with no way to say otherwise, and by-value cleanup then released it, so the row was left naming a
		/// released stream and the next read of the column failed. The operand is still by value at run time because the
		/// body assigns to it; an operand the body leaves alone is promoted to const, which the two cases above cover.
		/// </summary>
		[Test]
		public void AByValueOperandGivenARowsColumnLeavesTheRowsColumnAlone()
		{
			ExecuteScript("create operator ZByValueReplaces(AB : Binary) begin AB := Binary('0002'); end;");

			AssertScriptLeavesNoStreams
			(
				String.Format
				(
					@"
						begin
							var LR : row {{ B : Binary }} := row {{ Binary('0001') B }};
							for LI : Integer := 1 to {0} do
								ZByValueReplaces(LR.B);
							if LR.B.Value <> '0001' then
								raise Error('A by-value call reached the row''s column.');
						end;
					",
					RowAssignmentCount
				)
			);
		}

		/// <summary>
		/// Reading a row variable's column into something that takes ownership of what it is given - a new variable, an
		/// existing variable, a row selector. This is the worst of the three shapes the one missing fact broke, because
		/// the D4 is entirely ordinary: no operator and no modifier, just reading a field. The read succeeded and then
		/// the receiver and the row both named one value, so whichever was released first left the other naming a
		/// released stream. Every shape reads both the copy and the row's own column afterwards, because a read that
		/// quietly stopped producing a usable value would otherwise balance the count and pass.
		/// </summary>
		[Test]
		public void ARowsColumnReadIntoSomethingThatOwnsItStaysReadable()
		{
			Assert.Multiple
			(
				() =>
				{
					AssertShapeLeavesNoStreams
					(
						"into a new variable",
						String.Format
						(
							@"
								begin
									var LR : row {{ B : Binary }} := row {{ Binary('0001') B }};
									for LI : Integer := 1 to {0} do
									begin
										var LB : Binary := LR.B;
										if LB.Value <> '0001' then
											raise Error('The copy did not carry the column''s value.');
									end;
									if LR.B.Value <> '0001' then
										raise Error('Reading the column released the row''s own value.');
								end;
							",
							RowAssignmentCount
						)
					);

					AssertShapeLeavesNoStreams
					(
						"over an existing variable",
						String.Format
						(
							@"
								begin
									var LR : row {{ B : Binary }} := row {{ Binary('0001') B }};
									var LB : Binary := Binary('0002');
									for LI : Integer := 1 to {0} do
										LB := LR.B;
									if LB.Value <> '0001' then
										raise Error('The assignment did not carry the column''s value.');
									if LR.B.Value <> '0001' then
										raise Error('Reading the column released the row''s own value.');
								end;
							",
							RowAssignmentCount
						)
					);

					AssertShapeLeavesNoStreams
					(
						"into a row selector",
						String.Format
						(
							@"
								begin
									var LR : row {{ B : Binary }} := row {{ Binary('0001') B }};
									for LI : Integer := 1 to {0} do
									begin
										var LS : row {{ B : Binary }} := row {{ LR.B B }};
										if LS.B.Value <> '0001' then
											raise Error('The selected row did not carry the column''s value.');
									end;
									if LR.B.Value <> '0001' then
										raise Error('Selecting the column released the row''s own value.');
								end;
							",
							RowAssignmentCount
						)
					);
				}
			);
		}

		/// <summary>
		/// IfNil, the one node with a const operand that is outside the rule's own machinery: it overrides
		/// InternalExecute(Program) itself, so InstructionNodeBase.CleanupOperand never runs for it, and it copied the
		/// argument it chose and released nothing - one stream for the life of the session per call over a value the
		/// call owned (bug-ifnil-leaks-the-value-it-copies). Both shapes that leaked are here: the first argument
		/// computed, and a nil first argument with a computed replacement, because the two paths read different nodes
		/// and a fix that reached one need not reach the other. Each reads the result afterwards, which is the half
		/// the count cannot see: releasing the chosen value without an independent copy of it would hand back a
		/// released stream and balance the count all the same.
		/// </summary>
		[Test]
		public void IfNilReleasesTheValueComputedForIt()
		{
			Assert.Multiple
			(
				() =>
				{
					AssertShapeLeavesNoStreams
					(
						"a computed first argument",
						String.Format
						(
							@"
								begin
									var LB : Binary;
									var LSeen : Integer := 0;
									for LI : Integer := 1 to {0} do
									begin
										LB := IfNil(Binary('0001'), Binary('0002'));
										if LB.Value = '0001' then
											LSeen := LSeen + 1;
									end;
									if LSeen <> {0} then
										raise Error('IfNil did not return the value computed for it.');
								end;
							",
							AssignmentCount
						)
					);

					AssertShapeLeavesNoStreams
					(
						"a nil first argument",
						String.Format
						(
							@"
								begin
									var LNil : Binary;
									var LB : Binary;
									var LSeen : Integer := 0;
									for LI : Integer := 1 to {0} do
									begin
										LB := IfNil(LNil, Binary('0002'));
										if LB.Value = '0002' then
											LSeen := LSeen + 1;
									end;
									if LSeen <> {0} then
										raise Error('IfNil did not return the replacement computed for it.');
								end;
							",
							AssignmentCount
						)
					);
				}
			);
		}

		/// <summary>
		/// The other side of IfNil's decision, and the path a fix the other way round breaks: given a variable, IfNil
		/// is lent the slot's own value, so it must release nothing. This one passed before the fix and is here to keep
		/// passing - a release here would leave the caller's variable naming a released stream, and the count would
		/// balance either way, so the assertion that matters is that the variable is still readable afterwards.
		/// </summary>
		[Test]
		public void IfNilGivenAVariableLeavesTheCallersValueAlone()
		{
			AssertScriptLeavesNoStreams
			(
				String.Format
				(
					@"
						begin
							var LS : Binary := Binary('0001');
							var LB : Binary;
							var LSeen : Integer := 0;
							for LI : Integer := 1 to {0} do
							begin
								LB := IfNil(LS, Binary('0002'));
								if LB.Value = '0001' then
									LSeen := LSeen + 1;
							end;
							if LSeen <> {0} then
								raise Error('IfNil did not return the variable''s value.');
							if LS.Value <> '0001' then
								raise Error('IfNil released the caller''s value.');
						end;
					",
					AssignmentCount
				)
			);
		}

		/// <summary>
		/// The same loan, where the compiler has rewritten IfNil's own arguments. Two rows whose columns differ by a type
		/// one converts to the other are legal arguments to IfNil, and it gets there by replacing one of its two argument
		/// nodes with the conversion. The loan is granted to whichever node is in the operand slot when the question is
		/// asked, so asking before that rewrite granted it to the node underneath the conversion, and a row conversion is
		/// built out of the row-extend node, which disposes the source row it is handed - destroying the row in the
		/// caller's variable, so the next read of that variable failed. Found reviewing
		/// bug-row-equality-change-breaks-implicitconversions, which is the same defect in the two row-comparison nodes.
		/// The nilable side is left unassigned so that the replacement - the side the conversion wraps - is the one
		/// actually evaluated; the Binary column is what gives the stream count something to measure, and it is the same
		/// type on both sides, which is why the conversion touches only the other column.
		/// </summary>
		[Test]
		public void IfNilWithAnImplicitConversionLeavesTheCallersRowAlone()
		{
			AssertScriptLeavesNoStreams
			(
				String.Format
				(
					@"
						begin
							var LNil : row {{ X : Binary, N : Long }};
							var LReplacement : row {{ X : Binary, N : Byte }} := row {{ Binary('0001') X, ToByte(5) N }};
							var LResult : row {{ X : Binary, N : Long }};
							var LSeen : Integer := 0;
							for LI : Integer := 1 to {0} do
							begin
								LResult := IfNil(LNil, LReplacement);
								if LResult.N = 5 then
									LSeen := LSeen + 1;
							end;
							if LSeen <> {0} then
								raise Error('IfNil did not return the replacement row.');
							if LReplacement.X.Value <> '0001' then
								raise Error('IfNil destroyed the replacement row in the caller''s variable.');
						end;
					",
					RowAssignmentCount
				)
			);
		}

		/// <summary>
		/// Row equality - the pair of nodes outside that same machinery, and the pair that missed both halves of the rule
		/// at once: nothing asked either argument node to lend, so both copied the row they were given, and the execute
		/// override then released neither copy - a managed stream per stream-backed column per side, on every comparison
		/// (bug-row-equality-leaks-the-rows-it-compares). Row equality is what a transition constraint, a key comparison
		/// and in over a row-valued list all compile to, so this is ordinary application code rather than a script that
		/// says = between two rows. All four shapes are here because each reaches a different part of the fix: the
		/// computed rows are released by the half that releases, the variable's row is left alone by the half that asks,
		/// the two-column row is the per-column arithmetic, and the generic row operand is the run-time branch, which
		/// plans a second comparison over the values it has just evaluated and so needs argument nodes that say they are
		/// lending.
		/// </summary>
		[Test]
		public void RowEqualityReleasesTheRowsItCompares()
		{
			ExecuteScript("create operator ZGenericRowsEqual(const ALeft : row, const ARight : row) : Boolean begin result := ALeft = ARight; end;");

			Assert.Multiple
			(
				() =>
				{
					AssertShapeLeavesNoStreams
					(
						"two computed rows",
						String.Format
						(
							@"
								begin
									var LSeen : Integer := 0;
									for LI : Integer := 1 to {0} do
										if row {{ Binary('0001') X }} = row {{ Binary('0001') X }} then
											LSeen := LSeen + 1;
									if LSeen <> {0} then
										raise Error('Equal computed rows did not compare equal.');
								end;
							",
							RowAssignmentCount
						)
					);

					AssertShapeLeavesNoStreams
					(
						"a row variable",
						String.Format
						(
							@"
								begin
									var LR : row {{ X : Binary }} := row {{ Binary('0001') X }};
									var LSeen : Integer := 0;
									for LI : Integer := 1 to {0} do
										if LR = LR then
											LSeen := LSeen + 1;
									if LSeen <> {0} then
										raise Error('A row variable did not compare equal to itself.');
								end;
							",
							RowAssignmentCount
						)
					);

					AssertShapeLeavesNoStreams
					(
						"a two-column row",
						String.Format
						(
							@"
								begin
									var LR : row {{ X : Binary, Y : Binary }} := row {{ Binary('0001') X, Binary('0002') Y }};
									var LSeen : Integer := 0;
									for LI : Integer := 1 to {0} do
										if LR = LR then
											LSeen := LSeen + 1;
									if LSeen <> {0} then
										raise Error('A two-column row variable did not compare equal to itself.');
								end;
							",
							RowAssignmentCount
						)
					);

					AssertShapeLeavesNoStreams
					(
						"a generic row operand",
						String.Format
						(
							@"
								begin
									var LR : row {{ X : Binary }} := row {{ Binary('0001') X }};
									var LSeen : Integer := 0;
									for LI : Integer := 1 to {0} do
										if ZGenericRowsEqual(LR, LR) then
											LSeen := LSeen + 1;
									if LSeen <> {0} then
										raise Error('A generic row operand did not compare equal to itself.');
								end;
							",
							RowAssignmentCount
						)
					);
				}
			);
		}

		/// <summary>
		/// The loan side of row equality, which the count alone cannot see: lending without releasing and releasing
		/// without copying both leave the count in balance, and only a read afterwards tells them apart. So this reads
		/// both: that the comparison answered true every time, and that the columns of both rows are still there to read
		/// once the loop has finished. Two variables rather than one, so that each argument node is a separate loan.
		/// </summary>
		[Test]
		public void RowEqualityGivenVariablesLeavesTheCallersRowsAlone()
		{
			AssertScriptLeavesNoStreams
			(
				String.Format
				(
					@"
						begin
							var LLeft : row {{ X : Binary }} := row {{ Binary('0001') X }};
							var LRight : row {{ X : Binary }} := row {{ Binary('0001') X }};
							var LSeen : Integer := 0;
							for LI : Integer := 1 to {0} do
								if LLeft = LRight then
									LSeen := LSeen + 1;
							if LSeen <> {0} then
								raise Error('Equal rows did not compare equal.');
							if LLeft.X.Value <> '0001' then
								raise Error('The comparison released the left row''s column.');
							if LRight.X.Value <> '0001' then
								raise Error('The comparison released the right row''s column.');
						end;
					",
					RowAssignmentCount
				)
			);
		}

		/// <summary>
		/// The same loan, where the compiler has rewritten the comparison's own arguments. Two rows whose columns differ
		/// by a type one converts to the other compare as equal in D4, and the comparison gets there by replacing one of
		/// its two argument nodes with the conversion. The loan is granted to whichever node is in the operand slot when
		/// the question is asked, so asking before that rewrite grants it to the node underneath the conversion, and the
		/// row-extend node the conversion is built from disposes the source row it is handed - destroying the row in the
		/// variable's slot, so the next read of that variable failed
		/// (bug-row-equality-change-breaks-implicitconversions). Both directions, because the compiler rewrites whichever
		/// side it finds a conversion path for and only one of the two is rewritten, and both variables are read after the
		/// loop, which is the half the stream count cannot see. The Binary column is what gives the count something to
		/// measure at all - a row of number columns has no stream to lose - so the release half stays pinned in the same
		/// case; it is the same type on both sides, which is why the conversion touches only the other column.
		/// </summary>
		[Test]
		public void RowEqualityWithAnImplicitConversionLeavesTheCallersRowsAlone()
		{
			AssertScriptLeavesNoStreams
			(
				String.Format
				(
					@"
						begin
							var LLeft : row {{ X : Binary, N : Long }} := row {{ Binary('0001') X, 5 N }};
							var LRight : row {{ X : Binary, N : Byte }} := row {{ Binary('0001') X, ToByte(5) N }};
							var LSeen : Integer := 0;
							for LI : Integer := 1 to {0} do
							begin
								if LLeft = LRight then
									LSeen := LSeen + 1;
								if LRight = LLeft then
									LSeen := LSeen + 1;
							end;
							if LSeen <> {1} then
								raise Error('Rows whose columns differ by a convertible type did not compare equal.');
							if LLeft.X.Value <> '0001' then
								raise Error('The comparison destroyed the left row.');
							if LRight.X.Value <> '0001' then
								raise Error('The comparison destroyed the right row.');
						end;
					",
					RowAssignmentCount,
					RowAssignmentCount * 2
				)
			);
		}

		/// <summary>
		/// The equality the compiler generates for a compound scalar type - one whose single representation has more than
		/// one property - which leaked the same way and for the same two reasons, over the compound row behind the value
		/// rather than over a row the script wrote. Both shapes are here for the same reason as above, and each reads its
		/// result; the variable shape also reads the variable's property afterwards, which is the half the count cannot
		/// see. The existing coverage of this operator
		/// (tests/libraries/TestFramework.Coverage.Scripts/Documents/Types.CompoundEquality.d4) is all-Integer, so it
		/// cannot see a leak at all - a stream is what a leak costs, and only a stream-backed property has one.
		/// </summary>
		[Test]
		public void CompoundScalarEqualityReleasesTheValuesItCompares()
		{
			ExecuteScript("create type ZCompoundBinary { representation ZCompoundBinary { X : Binary, N : Integer } };");

			Assert.Multiple
			(
				() =>
				{
					AssertShapeLeavesNoStreams
					(
						"two computed compound values",
						String.Format
						(
							@"
								begin
									var LSeen : Integer := 0;
									for LI : Integer := 1 to {0} do
										if ZCompoundBinary(Binary('0001'), 1) = ZCompoundBinary(Binary('0001'), 1) then
											LSeen := LSeen + 1;
									if LSeen <> {0} then
										raise Error('Equal computed compound values did not compare equal.');
								end;
							",
							RowAssignmentCount
						)
					);

					AssertShapeLeavesNoStreams
					(
						"a compound variable",
						String.Format
						(
							@"
								begin
									var LC : ZCompoundBinary := ZCompoundBinary(Binary('0001'), 1);
									var LSeen : Integer := 0;
									for LI : Integer := 1 to {0} do
										if LC = LC then
											LSeen := LSeen + 1;
									if LSeen <> {0} then
										raise Error('A compound variable did not compare equal to itself.');
									if LC.X.Value <> '0001' then
										raise Error('The comparison released the caller''s property.');
								end;
							",
							RowAssignmentCount
						)
					);
				}
			);
		}

		/// <summary>
		/// A call one of whose arguments raises, with an earlier argument that produced a value the call owns. The
		/// arguments used to be evaluated outside the try whose finally cleans them up, so nothing released what the
		/// earlier argument produced and the call orphaned it. All three of the execute shapes that can have an
		/// argument before another one are covered, because each evaluates its arguments in its own code and a fix
		/// applied to one is no evidence about the others: the general shape of a declared operator's call, the
		/// two-argument shape of a generated comparison, and the three-argument shape of a list insert. The
		/// one-argument shape needs nothing - there is no argument before the one that raises.
		/// </summary>
		/// <remarks>
		/// The first shape puts its var operand after the raising argument and asserts that the caller's variable is
		/// neither nil nor changed, which is the half of the rule the count cannot see: the cleanup that runs after a
		/// call writes a var operand's value back to the caller, and there is no such value when the call never
		/// happened. Reusing that cleanup on this path would poke null into the caller's variable - a leak turned into
		/// data loss - so this case fails on the value under that fix and on the count without any fix. Each script
		/// catches its own error in D4 and asserts that it caught one, so a shape that silently stopped raising cannot
		/// pass while testing nothing.
		/// </remarks>
		[Test]
		public void ACallWhoseLaterArgumentRaisesReleasesTheArgumentsAlreadyEvaluated()
		{
			ExecuteScript("create operator ZProbeRaises() : Binary begin raise Error('ZProbeRaises'); end;");
			ExecuteScript("create operator ZProbeRaisesInt() : Integer begin raise Error('ZProbeRaisesInt'); end;");
			ExecuteScript("create operator ZProbeVarLast(const AB : Binary, const AC : Binary, var AD : Binary) : Integer begin AD := Binary('0003'); result := 1; end;");

			// One Assert.Multiple over the three shapes, so that a shape-specific regression is not hidden by another shape's failure.
			Assert.Multiple
			(
				() =>
				{
					AssertShapeLeavesNoStreams
					(
						"a declared operator's call",
						@"
							begin
								var LB : Binary := Binary('0001');
								var LCaught : Integer := 0;
								var LI : Integer := 0;
								try
									LI := ZProbeVarLast(Binary('0002'), ZProbeRaises(), var LB);
								except
									on E : Error do
										LCaught := 1;
								end;
								if LCaught <> 1 then
									raise Error('The call did not raise.');
								if IsNil(LB) then
									raise Error('The failed call nilled the caller''s variable.');
								if LB.Value <> '0001' then
									raise Error('The failed call changed the caller''s variable.');
							end;
						"
					);

					AssertShapeLeavesNoStreams
					(
						"a generated comparison",
						@"
							begin
								var LEqual : Boolean;
								var LCaught : Integer := 0;
								try
									LEqual := Binary('0001') = ZProbeRaises();
								except
									on E : Error do
										LCaught := 1;
								end;
								if LCaught <> 1 then
									raise Error('The comparison did not raise.');
							end;
						"
					);

					AssertShapeLeavesNoStreams
					(
						"a list insert",
						@"
							begin
								var LList : list(Binary) := { Binary('0001') };
								var LCaught : Integer := 0;
								try
									Insert(var LList, Binary('0002'), ZProbeRaisesInt());
								except
									on E : Error do
										LCaught := 1;
								end;
								if LCaught <> 1 then
									raise Error('The insert did not raise.');
								if LList.Count() <> 1 then
									raise Error('The failed insert changed the list.');
							end;
						"
					);
				}
			);
		}

		/// <summary>
		/// The half of a failed call's rule that a stream count cannot see: a var operand evaluated before the argument
		/// that raised is left exactly as the caller left it. The cleanup that runs after a call writes a var operand's
		/// value back to the caller through the type's constraints and validate handlers, which is user D4; a failed
		/// call has no callee value to write back, so running that cleanup on this path would re-validate a value
		/// nothing assigned to - and could raise from inside a handler while the argument's own error was unwinding.
		/// </summary>
		/// <remarks>
		/// The handler counts its own runs in a table rather than changing the value it is given, because a validate
		/// handler that assigns to its operand is validated again and only a handler that stops changing the value
		/// terminates. The count is read once after the variable is assigned and compared with itself after the failed
		/// call, rather than against a literal, so the case does not also encode how many times assigning a variable
		/// validates it. Reusing the after-the-call cleanup on this path makes this case fail with one extra run; the
		/// stream-count case above passes under that same change, which is why this one is here.
		/// </remarks>
		[Test]
		public void AFailedCallLeavesAVarOperandEvaluatedBeforeTheRaiseAlone()
		{
			ExecuteScript("create type ZCounted like String;");
			ExecuteScript("create table ZValidateRuns { Runs : Integer, key { } };");
			ExecuteScript("insert row { 0 Runs } into ZValidateRuns;");
			ExecuteScript("create operator ZCounted_Validate(var AValue : ZCounted) : Boolean begin update ZValidateRuns set { Runs := Runs + 1 }; result := false; end;");
			ExecuteScript("attach operator ZCounted_Validate to ZCounted on { validate };");
			ExecuteScript("create operator ZCountedRaises() : Binary begin raise Error('ZCountedRaises'); end;");
			ExecuteScript("create operator ZCountedVarFirst(var AV : ZCounted, const AB : Binary) : Integer begin result := 1; end;");

			ExecuteScript
			(
				@"
					begin
						update ZValidateRuns set { Runs := 0 };
						var LV : ZCounted := 'a';
						var LAssigned : Integer := ZValidateRuns[].Runs;
						var LCaught : Integer := 0;
						var LI : Integer := 0;
						try
							LI := ZCountedVarFirst(var LV, ZCountedRaises());
						except
							on E : Error do
								LCaught := 1;
						end;
						if LCaught <> 1 then
							raise Error('The call did not raise.');
						if ZValidateRuns[].Runs <> LAssigned then
							raise Error('The failed call ran the type''s validate handler ' + (ZValidateRuns[].Runs - LAssigned).ToString() + ' more time(s).');
					end;
				"
			);
		}
	}
}
