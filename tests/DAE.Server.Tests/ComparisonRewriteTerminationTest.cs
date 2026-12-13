/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Compiling;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// A comparison the engine has no way of making is refused with an error instead of killing the process, a comparison it
	/// can make only by rewriting it in terms of iCompare more than once is still compiled, and a rewrite the engine cannot
	/// even name a signature for is still refused by the compiler's own argument check.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The reproduction of the first arm of debt-a-keyless-table-variable-crashes-the-engine. Where a type has no iEqual of
	/// its own, Compiler.EmitEqualNode rewrites = in terms of iCompare - (left ?= right) = 0 - and hands the rewritten
	/// comparison to Compiler.EmitBinaryNode, which dispatches it back to EmitEqualNode; iLess, iInclusiveLess, iGreater and
	/// iInclusiveGreater rewrite the same way. Nothing bounded that, so a rewrite whose own comparison could not be made
	/// either went round for ever, and any user who can create an operator could arrange it: an iCompare that answers
	/// something other than an Integer is all it takes.
	/// </para>
	/// <para>
	/// What a regression looks like is worth knowing before reading the cases. It is not a failed assertion: an unbounded
	/// rewrite dies on a .NET stack overflow, which no catch can intercept, so the whole test host goes with it and NUnit
	/// reports nothing for any case in the run. A run of this fixture that produces no result at all is the failure, not the
	/// absence of one.
	/// </para>
	/// <para>
	/// Server-free and device-free: the rewrite is the compiler's, and the perverse operator each case declares is ordinary
	/// D4. The same non-termination was reached twice before by other routes - a base table variable with no keys, and a
	/// catalog object whose recorded dependencies were incomplete, which CopiedKeyEnforcementTest covers at its own cause -
	/// and this fixture is the one that reaches it without needing either.
	/// </para>
	/// </remarks>
	// Not [Parallelizable]: it starts a server.
	[TestFixture]
	public class ComparisonRewriteTerminationTest
	{
		/// <summary>One server for the fixture. Each case declares types and operators of its own.</summary>
		private TestServerInstance _instance;

		[OneTimeSetUp]
		public void StartTheServer()
		{
			_instance = new TestServerInstance(nameof(ComparisonRewriteTerminationTest));
			try
			{
				_instance.Server.Start();
			}
			catch
			{
				_instance.Dispose();
				_instance = null;
				throw;
			}
		}

		[OneTimeTearDown]
		public void StopTheServer()
		{
			if (_instance != null)
			{
				_instance.Dispose();
				_instance = null;
			}
		}

		/// <summary>
		/// An iCompare that answers the type it was asked to compare makes every comparison rewrite into exactly the comparison
		/// it started from, so none of the six can ever be made. All six are one behaviour and one case: each reaches the same
		/// re-entry, and &lt;&gt; reaches it through = rather than through a rewrite of its own, which is why it needs no guard.
		/// The message is asserted because it is the whole answer - the comparison is refused naming the operator and the
		/// signature that could not be resolved, rather than the process dying.
		/// </summary>
		[Test]
		public void AComparisonThatRewritesIntoItselfIsRefused()
		{
			_instance.ExecuteScript
			(
				"create type RewriteLoop { representation RewriteLoop { Value : Integer } };"
					+ " create operator iCompare(const AL : RewriteLoop, const AR : Integer) : RewriteLoop begin result := AL; end;"
			);

			AssertRefusedNaming("RewriteLoop(1) = 1", "iEqual");
			AssertRefusedNaming("RewriteLoop(1) <> 1", "iEqual");
			AssertRefusedNaming("RewriteLoop(1) < 1", "iLess");
			AssertRefusedNaming("RewriteLoop(1) <= 1", "iInclusiveLess");
			AssertRefusedNaming("RewriteLoop(1) > 1", "iGreater");
			AssertRefusedNaming("RewriteLoop(1) >= 1", "iInclusiveGreater");
		}

		/// <summary>
		/// The specification the guard turns on: what is refused is re-entry, not depth. An iCompare chain need not land on
		/// Integer in one step, and these two steps do not - RewriteStep compares as a RewriteLast and RewriteLast compares as
		/// an Integer - so each comparison here compiles through two turns of the rewrite and answers correctly. A guard that
		/// bounded the rewrite at one step instead would refuse all of them, which would change what D4 compiles. The last
		/// expression is two independent rewrites in one emit, which must not see each other's key.
		/// </summary>
		[Test]
		public void ARewriteChainThatTerminatesStillCompiles()
		{
			_instance.ExecuteScript
			(
				"create type RewriteStep { representation RewriteStep { Value : Integer } };"
					+ " create type RewriteLast { representation RewriteLast { Value : Integer } };"
					+ " create operator iCompare(const AL : RewriteStep, const AR : Integer) : RewriteLast begin result := RewriteLast(AL.Value - AR); end;"
					+ " create operator iCompare(const AL : RewriteLast, const AR : Integer) : Integer begin result := AL.Value - AR; end;"
			);

			Assert.That(_instance.Evaluate("RewriteStep(5) = 5"), Is.True, "a two-step rewrite of = did not answer that equal values are equal");
			Assert.That(_instance.Evaluate("RewriteStep(5) = 6"), Is.False, "a two-step rewrite of = did not answer that unequal values are unequal");
			Assert.That(_instance.Evaluate("RewriteStep(5) < 6"), Is.True, "a two-step rewrite of < did not answer that the lesser value is less");
			Assert.That(_instance.Evaluate("RewriteStep(5) > 6"), Is.False, "a two-step rewrite of > did not answer that the lesser value is not greater");
			Assert.That(_instance.Evaluate("RewriteStep(5) = 5 and RewriteStep(6) = 6"), Is.True, "two rewrites in one expression did not both compile");
		}

		/// <summary>
		/// An iCompare declared with no return value at all leaves the rewrite a comparison with no type, which is not a
		/// comparison the engine can make either - but it is refused by the compiler's own argument check rather than by the
		/// re-entry guard, and the two must not be confused. Found in the review of
		/// debt-a-keyless-table-variable-crashes-the-engine: the guard keyed the rewrite on the operand types before anything
		/// had checked that each operand had one, so this case answered an internal null reference where it had answered
		/// "Expression expected." before.
		/// </summary>
		[Test]
		public void AComparisonWhoseRewriteHasNoTypeIsRefusedByTheCompiler()
		{
			_instance.ExecuteScript
			(
				"create type RewriteVoid { representation RewriteVoid { Value : Integer } };"
					+ " create operator iCompare(const AL : RewriteVoid, const AR : Integer) begin end;"
			);

			foreach (string expression in new string[]{"RewriteVoid(1) = 1", "RewriteVoid(1) <> 1", "RewriteVoid(1) < 1", "RewriteVoid(1) <= 1", "RewriteVoid(1) > 1", "RewriteVoid(1) >= 1"})
			{
				Exception refusal = Assert.Catch(() => _instance.Evaluate(expression));
				Assert.That
				(
					InProcessTestFixture.FindError(refusal, (int)CompilerException.Codes.ExpressionExpected),
					Is.Not.Null,
					String.Format("{0} was not refused as an expression with no type. {1}", expression, FrontendFixture.FlattenMessages(refusal))
				);
			}
		}

		/// <summary>
		/// That evaluating <paramref name="expression"/> raises, naming <paramref name="operatorName"/> and the signature the
		/// rewrite could not resolve. Which resolution error it is differs between the comparisons - = and &lt;&gt; report that no
		/// signature of iEqual matches, the other four that the operator reference cannot be resolved at all - and that difference
		/// is the compiler's own, not the guard's: writing the same call out by hand, iEqual(RewriteLoop(1), 1) against
		/// iLess(RewriteLoop(1), 1), gives the same two errors. Either ends the recursion, so what is asserted is what both carry.
		/// </summary>
		private void AssertRefusedNaming(string expression, string operatorName)
		{
			Exception refusal = null;
			try
			{
				_instance.Evaluate(expression);
			}
			catch (Exception exception)
			{
				refusal = exception;
			}

			Assert.That(refusal, Is.Not.Null, String.Format("{0} was compiled, so the rewrite reached a comparison the engine can make after all", expression));

			string messages = FrontendFixture.FlattenMessages(refusal);
			Assert.That(messages, Does.Contain(operatorName), String.Format("{0} was refused, but not for the comparison the rewrite could not make. {1}", expression, messages));
			Assert.That(messages, Does.Contain("(General.RewriteLoop, System.Integer)"), String.Format("{0} was refused, but not naming the signature the rewrite asked for. {1}", expression, messages));
		}
	}
}
