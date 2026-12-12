/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// The characterization test for WS14's scalar expression compilation prototype: with the prototype switched on, a named
	/// subset of the D4 coverage corpus must still answer exactly the way its <see cref="CoverageManifest"/> entry says it
	/// does with the prototype off.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The lowest layer that shows the behaviour, which is what this project's testing rule asks for: D4 scripts through the
	/// in-process engine, not a client or user-interface test. It reuses <see cref="CoverageScripts"/>'s template-and-copy
	/// machinery rather than a second copy of it, so each script still gets a server of its own copied from one template.
	/// </para>
	/// <para>
	/// Each script in <see cref="Scripts"/> is here for a reason, and the reasons are not all of one kind. ScanTable, Tables
	/// and Views are restriction predicates and extend expressions over real rows, and ScanTable is where the great majority
	/// of the compiling happens; IntegerLibrary, BooleanLibrary and Operators are the operators themselves; _3VLProofs is
	/// three-valued logic, which a compiled form that let a null reach an unboxing cast would get wrong; NodeOptimization
	/// asserts device support through CheckSupported, which is the contract that a subtree a device will execute is never
	/// compiled; and ApplicationTransactions is the pass the prototype's visitor runs after.
	/// </para>
	/// <para>
	/// Conditionals, NilLibrary and Exceptions compile nothing, measured, and are kept for the weaker claim they do support:
	/// that a prepare with the switch on does not break a script built almost entirely of nodes the set excludes - casts, if
	/// expressions, IsNil and string comparisons - which is most D4. They are not evidence about the compiled path, and in
	/// particular NilLibrary is not the nil case: every nil in it arrives through a cast, which ends a subtree. That case is
	/// <see cref="NilPropagatesThroughACompiledSubtreeTheWayItDoesThroughTheInterpreter"/>.
	/// </para>
	/// <para>
	/// Value ownership is not covered from here, deliberately. ScalarAllocation and RowAllocation were in this subset and are
	/// gone from it: both are four-line files holding only comments, so running them with the prototype on asserted nothing
	/// and cost a server start each. The suite's real ownership guards are C# fixtures -
	/// AssignmentValueOwnershipSlotTest, AssignmentValueOwnershipOperandTest, AssignmentValueOwnershipScopeTest,
	/// ContainerValueOwnershipTest, BufferedOperatorColumnOwnershipTest, OperandOwnershipShapeTest and
	/// StreamBackedRepresentationWriteTest - which cannot be driven from this fixture because the prototype's switch is
	/// process-wide; they are run with DATAPHOR_COMPILE_SCALAR_EXPRESSIONS set instead, and this ticket's review notes record
	/// that they pass that way.
	/// </para>
	/// <para>
	/// It also asserts that something was compiled. A fixture that passed because the switch did nothing would be worse than
	/// no fixture, so <see cref="SomethingWasCompiled"/> runs last and holds the run to a positive compiled-subtree count.
	/// </para>
	/// </remarks>
	// Not [Parallelizable], for CoverageScripts' reasons - each case starts a server, and two engines in one process share
	// the engine's static state - and for one of its own: the prototype's switch is process-wide, so a case that ran beside
	// this fixture would be compiled too. The four fixtures in this assembly that are Parallelizable
	// (CliOutputEncodingTest, MSSQLStoreConnectionStringTest, SQLTextEmitterTest, TerminalServiceUtilityTest) start no
	// engine and prepare no plan, so they are unaffected; a new Parallelizable fixture that did would have to be checked
	// against this.
	[TestFixture]
	public class CompiledScalarExpressionTest
	{
		/// <summary>The subset of the coverage corpus run with the prototype on; see the remarks on this class for why each is here.</summary>
		private static readonly string[] Scripts =
		[
			"ApplicationTransactions",
			"BooleanLibrary",
			"Conditionals",
			"Exceptions",
			"IntegerLibrary",
			"NilLibrary",
			"NodeOptimization",
			"Operators",
			"ScanTable",
			"Tables",
			"Views",
			"_3VLProofs"
		];

		public static IEnumerable<TestCaseData> Cases()
		{
			return Scripts.OrderBy(script => script, StringComparer.Ordinal).Select(script => new TestCaseData(script).SetName(script));
		}

		private TestServerInstance _template;
		private string _templateError;
		private CoverageManifest _manifest;

		/// <summary>How many subtrees each script's run compiled, for the run's own report.</summary>
		private readonly SortedDictionary<string, long> _compiled = new SortedDictionary<string, long>(StringComparer.Ordinal);

		[OneTimeSetUp]
		public void BuildTemplate()
		{
			// With the prototype off, deliberately: the template is only a catalog on disk, every script's server re-prepares
			// everything it runs, and building it the way CoverageScripts builds it leaves one variable fewer between the two
			// fixtures' results.
			Prototype.Enabled = false;
			_manifest = CoverageManifest.Load(CoverageScripts.Libraries);

			Stopwatch watch = Stopwatch.StartNew();
			try
			{
				_template = CoverageScripts.BuildTemplateInstance();
			}
			catch (Exception exception)
			{
				_templateError = CoverageScripts.ErrorText(exception);
			}
			TestContext.Progress.WriteLine("Compiled-scalar template instance {0} in {1:F1} s.", _templateError == null ? "built" : "failed: " + _templateError, watch.Elapsed.TotalSeconds);
		}

		[OneTimeTearDown]
		public void WriteSummary()
		{
			try
			{
				Prototype.Enabled = false;
				TestContext.Progress.WriteLine("Compiled subtrees per script, with DATAPHOR_COMPILE_SCALAR_EXPRESSIONS on:");
				foreach (KeyValuePair<string, long> entry in _compiled)
					TestContext.Progress.WriteLine("  {0}: {1}", entry.Key, entry.Value);
				TestContext.Progress.WriteLine("  total: {0}", _compiled.Values.Sum());
			}
			finally
			{
				if (_template != null)
				{
					_template.Dispose();
					_template = null;
				}
			}
		}

		[TestCaseSource(nameof(Cases))]
		[Order(1)]
		public void TheCompiledPathAnswersTheWayTheInterpreterDoes(string script)
		{
			if (_templateError != null)
				Assert.Fail("The coverage template instance could not be built: " + _templateError);

			CoverageEntry entry = _manifest.Entries.FirstOrDefault(candidate => String.Equals(candidate.Script, script, StringComparison.Ordinal));
			if (entry == null)
				Assert.Fail(String.Format("{0} is in this fixture's subset but has no entry in {1}; the corpus changed - correct the subset.", script, CoverageManifest.ResourceName));

			string error;
			long before = Prototype.CompiledSubtreeCount;
			Prototype.Enabled = true;
			try
			{
				// The switch is read at prepare time, so it has to be on before the server starts: a plan prepared with it off
				// stays interpreted for as long as the plan cache holds it.
				error = CoverageScripts.Execute(_template, entry);
			}
			finally
			{
				Prototype.Enabled = false;
			}

			long compiled = Prototype.CompiledSubtreeCount - before;
			_compiled[script] = compiled;
			TestContext.Progress.WriteLine("{0}: compiled {1} subtree(s).", script, compiled);

			Evaluate(entry, error);
		}

		/// <summary>
		/// D4 that puts nil through a compiled subtree of every arity in the set, run identically in both arms.
		/// </summary>
		/// <remarks>
		/// Every nil reaches the operation through a <c>StackReferenceNode</c> - a declared, unassigned variable - because
		/// that is a leaf the prototype compiles. That is the point: the corpus's own nil script puts its nils there with a
		/// cast (<c>nil as Integer</c>), a conversion node is not in the eligible set, and so **NilLibrary compiles nothing
		/// and proves nothing about the compiled nil path** - measured, 0 subtrees. Nil propagation is one of the three
		/// things the prototype could most easily get silently wrong (a compiled form that let a null reach an unboxing cast
		/// would throw where the interpreter returns nil), so this is here rather than in the report as a gap.
		/// </remarks>
		private const string NilScript = @"
begin
	var LInteger : Integer;
	var LBoolean : Boolean;
	var LFive : Integer := 5;

	if not(IsNil(LInteger = LFive)) then raise Error('nil = 5 did not propagate');
	if not(IsNil(LInteger <> LFive)) then raise Error('nil <> 5 did not propagate');
	if not(IsNil(LInteger < LFive)) then raise Error('nil < 5 did not propagate');
	if not(IsNil(LInteger > LFive)) then raise Error('nil > 5 did not propagate');
	if not(IsNil(LInteger <= LFive)) then raise Error('nil <= 5 did not propagate');
	if not(IsNil(LInteger >= LFive)) then raise Error('nil >= 5 did not propagate');
	if not(IsNil(-LInteger)) then raise Error('-nil did not propagate');
	if not(IsNil(LInteger + LFive)) then raise Error('nil + 5 did not propagate');
	if not(IsNil(LInteger - LFive)) then raise Error('nil - 5 did not propagate');
	if not(IsNil(LInteger * LFive)) then raise Error('nil * 5 did not propagate');

	if not(IsNil(not LBoolean)) then raise Error('not nil did not propagate');
	if not(IsNil(LBoolean and true)) then raise Error('nil and true must be nil');
	if (LBoolean and false) <> false then raise Error('nil and false must be false');
	if not(IsNil(LBoolean or false)) then raise Error('nil or false must be nil');
	if (LBoolean or true) <> true then raise Error('nil or true must be true');

	if LFive + LFive <> 10 then raise Error('5 + 5 failed');
	if not(LFive = 5) then raise Error('5 = 5 failed');
end;
";

		/// <summary>
		/// The same D4 in both arms: the interpreter must accept it with nothing compiled, and the prototype must accept it
		/// with something compiled. The off arm is what makes the script's expectations the interpreter's answers rather than
		/// this fixture's belief about them - a wrong expectation fails there first.
		/// </summary>
		[Test]
		[Order(2)]
		public void NilPropagatesThroughACompiledSubtreeTheWayItDoesThroughTheInterpreter()
		{
			if (_templateError != null)
				Assert.Fail("The coverage template instance could not be built: " + _templateError);

			long interpreted = RunOnOwnServer("CompiledScalarNil", false, NilScript)[0];
			Assert.That(interpreted, Is.Zero, "The control arm compiled a subtree, so it was not the interpreted arm.");

			long compiled = RunOnOwnServer("CompiledScalarNil", true, NilScript)[0];
			Assert.That(compiled, Is.GreaterThan(0), "The prototype compiled nothing, so this case proves nothing about nil in a compiled subtree.");
			TestContext.Progress.WriteLine("Nil script: {0} subtree(s) compiled with the prototype on, {1} with it off.", compiled, interpreted);
		}

		/// <summary>The same restriction shape over a table the catalog device restricts in its own SQL, and over one the engine restricts itself.</summary>
		private const string DeviceRestrictionSetup = @"create table TEngineRestriction { ID : Integer, key { ID } };";
		private const string DeviceRestrictionInsert = @"insert table { row { 1 ID } } into TEngineRestriction;";
		private const string DeviceSideRestriction = @"select Objects where ID > 0;";
		private const string EngineSideRestriction = @"select TEngineRestriction where ID > 0;";

		/// <summary>
		/// That nothing under a device-supported node is compiled, which is a correctness condition rather than an optimization.
		/// </summary>
		/// <remarks>
		/// DeviceSupported is set per node, so a device-supported RestrictNode's own condition is <em>not</em> device-supported
		/// and the per-node eligibility check does not stop it; <c>CompileScalarExpressionVisitor</c> skips the whole region
		/// under such a node instead, and says there what reading a wrapped condition does to a device's own translation. Both
		/// arms are the same shape - an integer column against a literal - over <c>Objects</c>, a catalog store table whose
		/// restriction the catalog device translates into SQL, and over a table in the memory device, whose restriction the
		/// engine runs itself. The engine-side arm is what makes the device-side zero mean anything: on its own a zero could as
		/// easily mean the shape was never eligible. Nothing in the corpus covers this pair - the one script that asserts device
		/// support, NodeOptimization, asserts it only for orderings, which hold no scalar expression under them at all.
		/// </remarks>
		[Test]
		[Order(2)]
		public void NothingUnderADeviceSupportedNodeIsCompiled()
		{
			if (_templateError != null)
				Assert.Fail("The coverage template instance could not be built: " + _templateError);

			long[] compiled =
				RunOnOwnServer
				(
					"CompiledScalarDevice",
					true,
					DeviceRestrictionSetup,
					DeviceRestrictionInsert,
					DeviceSideRestriction,
					EngineSideRestriction
				);
			TestContext.Progress.WriteLine("Device-supported restriction: compiled {0} subtree(s); the engine's own: {1}.", compiled[2], compiled[3]);

			Assert.That(compiled[3], Is.GreaterThan(0), "The engine-side restriction compiled nothing, so the device-side zero below proves nothing - the shape is not eligible at all.");
			Assert.That(compiled[2], Is.Zero, "A subtree under a device-supported restriction was compiled; the device will never execute it, and its own re-translation reads the wrapper as unsupported.");
		}

		/// <summary>
		/// Runs each script in turn on one server of its own, with the switch as given, and returns what each one compiled.
		/// </summary>
		/// <remarks>
		/// The count is taken per script and after the server has started, so that neither the catalog load nor an earlier
		/// script in the list is attributed to a later one.
		/// </remarks>
		private long[] RunOnOwnServer(string name, bool enabled, params string[] scripts)
		{
			long[] compiled = new long[scripts.Length];
			using (TestServerInstance instance = new TestServerInstance(name, _template))
			{
				Prototype.Enabled = enabled;
				try
				{
					instance.Server.Start();
					for (int index = 0; index < scripts.Length; index++)
					{
						long before = Prototype.CompiledSubtreeCount;
						instance.ExecuteScript(scripts[index]);
						compiled[index] = Prototype.CompiledSubtreeCount - before;
					}
				}
				finally
				{
					Prototype.Enabled = false;
				}
			}
			return compiled;
		}

		/// <summary>
		/// That the script cases above were the compiled arm. Ordered after them, so a run in which the switch did nothing - a
		/// visitor never reached, an eligibility check that excludes everything - fails here instead of passing everywhere.
		/// </summary>
		[Test]
		[Order(3)]
		public void SomethingWasCompiled()
		{
			long total = _compiled.Values.Sum();
			Assert.That
			(
				total,
				Is.GreaterThan(0),
				String.Format
				(
					"No subtree was compiled over {0} script(s), so these cases passed without exercising the prototype at all. Check that {1} reaches the plans these scripts prepare.",
					_compiled.Count,
					"CompileScalarExpressionVisitor"
				)
			);
		}

		/// <summary>Holds the script's outcome to its manifest entry, the way <see cref="CoverageScripts"/> does.</summary>
		private static void Evaluate(CoverageEntry entry, string error)
		{
			switch (entry.Status)
			{
				case CoverageStatus.Pass:
					if (error != null)
						Assert.Fail(error);
					return;

				case CoverageStatus.KnownFailure:
					if (error == null)
						Assert.Fail(String.Format("{0} passes with the prototype on but is known-failure against {1}; the manifest and this fixture disagree.", entry.Script, entry.Ticket));
					else if (!CoverageManifest.Matches(error, entry.Error))
						Assert.Fail(String.Format("known-failure ({0}): expected the error to contain \"{1}\", but with the prototype on it was: {2}", entry.Ticket, entry.Error, error));
					else
						Assert.Warn(String.Format("known-failure ({0}), failing the same way with the prototype on: {1}", entry.Ticket, error));
					return;

				default:
					// Only these two statuses are in the subset today. A script that changed status needs a decision about
					// whether it still belongs here, which is not one this fixture can make for the next reader.
					Assert.Fail(String.Format("{0} is now {1} in the manifest; decide whether it still belongs in this fixture's subset.", entry.Script, entry.StatusText));
					return;
			}
		}

		/// <summary>
		/// Reaches the prototype's switch and its compiled-subtree count.
		/// </summary>
		/// <remarks>
		/// Both are internal members of an internal class in the engine assembly, which is deliberate: the prototype adds no
		/// public type a custom C# extension could build against, and so owes no migration note. This repository has no
		/// InternalsVisibleTo convention to use instead, and widening the type was explicitly ruled out for the prototype, so
		/// this fixture reads them by reflection. That the prototype is unreachable from outside the engine assembly without
		/// reflection is a finding for the research report, not something to fix by making the node public.
		/// </remarks>
		private static class Prototype
		{
			private const string TypeName = "Alphora.Dataphor.DAE.Runtime.Instructions.CompiledScalarNode";

			private static readonly Type _type =
				typeof(Alphora.Dataphor.DAE.Runtime.Instructions.PlanNode).Assembly.GetType(TypeName, true);

			private static readonly PropertyInfo _enabled = Member(_type.GetProperty("Enabled", BindingFlags.Static | BindingFlags.NonPublic), "Enabled");
			private static readonly PropertyInfo _count = Member(_type.GetProperty("CompiledSubtreeCount", BindingFlags.Static | BindingFlags.NonPublic), "CompiledSubtreeCount");

			private static T Member<T>(T member, string name) where T : class
			{
				if (member == null)
					throw new InvalidOperationException(String.Format("{0} has no static {1}; the prototype's switch or count was renamed.", TypeName, name));
				return member;
			}

			public static bool Enabled
			{
				get { return (bool)_enabled.GetValue(null); }
				set { _enabled.SetValue(null, value); }
			}

			public static long CompiledSubtreeCount
			{
				get { return (long)_count.GetValue(null); }
			}
		}
	}
}
