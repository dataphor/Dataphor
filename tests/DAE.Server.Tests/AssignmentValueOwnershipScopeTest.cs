/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// A scope releases the values of the variables it declared, by whichever way control leaves it. That release used
	/// to be a statement the compiler appended to the end of the block, so only control reaching the end of the block
	/// ran it, and a raise, an exit, a break or a continue left every value behind
	/// (bug-an-error-inside-a-block-leaks-its-binary-values). The first six cases are those exits: a raise out of a
	/// block, a raise out of a block caught by the script's own handler, a continue out of a foreach body, a raise out
	/// of an operator body, and - the last two of those six - the one variable such a release can miss, an operator's
	/// result, which the paths that do reach the caller hand over rather than release.
	/// AForEachOverACursorReleasesTheStackItCopied is a fourth owner of values on the stack, beside a slot, a call and
	/// a scope: a cursor, which takes a private copy of the whole stack window it is opened over so that its plan can
	/// read the variables it was compiled against after the scope that opened it has gone. Closing the cursor threw
	/// that copy away without releasing it, so every cursor a script opened held one stream per stream-backed variable
	/// then in scope, for the life of the session (bug-a-cursor-copies-the-stack-and-never-gives-it-back). It is filed
	/// here rather than in a fixture of its own because it is one case and because what it is about is the stack: a
	/// fixture of one case would cost a server start of its own to say the same thing.
	/// The other two owners are <see cref="AssignmentValueOwnershipSlotTest"/> and
	/// <see cref="AssignmentValueOwnershipOperandTest"/>. How the stream counting works, and why every case whose
	/// script raises also asserts on its error, is on <see cref="AssignmentValueOwnershipTestBase"/>.
	/// </summary>
	[TestFixture]
	public class AssignmentValueOwnershipScopeTest : AssignmentValueOwnershipTestBase
	{
		/// <summary>
		/// A block that declares a Binary and then raises, with nothing inside the engine catching the error. The block
		/// is left by the raise rather than through its end, which is the one path the compiled release ever covered.
		/// </summary>
		[Test]
		public void ABlockLeftByARaiseReleasesTheValuesItDeclared()
		{
			AssertRaisingScriptLeavesNoStreams
			(
				@"
					begin
						var LB : Binary := Binary('0001');
						raise Error('ZBlockRaise');
					end;
				",
				"ZBlockRaise"
			);
		}

		/// <summary>
		/// The same raise, caught by a D4 try ... except outside the block that declared the variable, so that the claim
		/// is about the block being left rather than about an error that happens to reach the client.
		/// </summary>
		[Test]
		public void ABlockLeftByARaiseCaughtInD4ReleasesTheValuesItDeclared()
		{
			AssertScriptLeavesNoStreams
			(
				@"
					begin
						var LCaught : Integer := 0;
						try
							begin
								var LB : Binary := Binary('0001');
								raise Error('ZInnerRaise');
							end;
						except
							on E : Error do
								LCaught := 1;
						end;
						if LCaught <> 1 then
							raise Error('The inner block did not raise.');
					end;
				"
			);
		}

		/// <summary>
		/// A loop body that declares a Binary and leaves itself by continue - ordinary, non-error D4, and the shape a
		/// filtering loop is naturally written in. This is the exit path that leaks once per iteration, so the loop runs
		/// three times and the count assertion is arithmetic over all three. LCount asserts that the body ran on every
		/// element and that the continue fired every time.
		/// </summary>
		[Test]
		public void AForEachBodyLeftByContinueReleasesTheValuesItDeclared()
		{
			AssertScriptLeavesNoStreams
			(
				@"
					begin
						var LCount : Integer := 0;
						foreach var LI in { 1, 2, 3 } do
						begin
							var LB : Binary := Binary('0001');
							LCount := LCount + 1;
							if LI < 10 then
								continue;
							LCount := LCount + 100;
						end;
						if LCount <> 3 then
							raise Error('The loop did not continue on each of its three elements.');
					end;
				"
			);
		}

		/// <summary>
		/// An operator body that declares a Binary and raises. An operator's begin ... end body is not the same thing as
		/// a begin ... end statement - the parser hands the body's statement list over directly, so the body's variables
		/// are leftovers in the call's stack window rather than frame variables - and the engine releases them at a
		/// different site, which none of the cases above reaches. The script calls the operator with no block of its own
		/// around it, so the operator body is the only scope in play.
		/// </summary>
		[Test]
		public void AnOperatorBodyLeftByARaiseReleasesTheValuesItDeclared()
		{
			ExecuteScript("create operator ZBodyRaise() begin var LB : Binary := Binary('0001'); raise Error('ZBodyRaise'); end;");

			AssertRaisingScriptLeavesNoStreams("ZBodyRaise();", "ZBodyRaise");
		}

		/// <summary>
		/// A function that assigns its result and then raises. The result is a variable of the body like any other, but
		/// the two sites that release a body's variables have to leave it alone on the path that hands it to the caller,
		/// so it is the one slot a release driven by stack depth can miss. This is the operator-call site.
		/// </summary>
		[Test]
		public void AFunctionLeftByARaiseReleasesTheResultItAssigned()
		{
			ExecuteScript("create operator ZResultRaise() : Binary begin result := Binary('0001'); raise Error('ZResultRaise'); end;");

			AssertRaisingScriptLeavesNoStreams
			(
				@"
					begin
						var LB : Binary := ZResultRaise();
					end;
				",
				"ZResultRaise"
			);
		}

		/// <summary>
		/// The same for the aggregate-call site, whose result slot is filled by one block and read after another: the
		/// initialization assigns it and the aggregation then raises, so the finalization and the read never happen. The
		/// aggregate is invoked over a table literal, so the case needs no table of its own.
		/// </summary>
		[Test]
		public void AnAggregateLeftByARaiseReleasesTheResultItAssigned()
		{
			ExecuteScript
			(
				@"
					create aggregate operator ZAggResultRaise(AValue : Integer) : Binary
					initialization
					begin
						result := Binary('0001');
					end
					aggregation
					begin
						raise Error('ZAggResultRaise');
					end
					finalization
					begin
					end;
				"
			);

			AssertRaisingScriptLeavesNoStreams
			(
				@"
					begin
						var LB : Binary := ZAggResultRaise(AValue from table { row { 1 AValue }, row { 2 } });
					end;
				",
				"ZAggResultRaise"
			);
		}

		/// <summary>
		/// Opening a cursor copies every value on the stack into a stack of the cursor's own, and those copies are the
		/// cursor's to release: closing it threw them away unreleased, holding one stream per stream-backed variable in
		/// scope, per cursor opened, for the life of the session
		/// (bug-a-cursor-copies-the-stack-and-never-gives-it-back).
		/// </summary>
		/// <remarks>
		/// Three Binary variables and two loops, so that a regression reports a count of six rather than something that
		/// could be mistaken for an off-by-one. The source has no stream-backed column of its own, so every stream the
		/// case could count is one the snapshot copied, and the variables are declared before the loops, which is what
		/// puts them in the window the snapshot copies - one declared after the cursor opened was never on the stack to
		/// be copied and never cost anything.
		/// </remarks>
		[Test]
		public void AForEachOverACursorReleasesTheStackItCopied()
		{
			AssertScriptLeavesNoStreams
			(
				@"
					begin
						var LB1 : Binary := Binary('0001');
						var LB2 : Binary := Binary('0002');
						var LB3 : Binary := Binary('0003');
						var LCount : Integer := 0;
						foreach var LRow in cursor(table { row { 1 ID } }) do
							LCount := LCount + 1;
						foreach var LOtherRow in cursor(table { row { 2 ID } }) do
							LCount := LCount + 1;
						if LCount <> 2 then
							raise Error('The loops did not see their rows.');
					end;
				"
			);
		}
	}
}
