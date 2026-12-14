/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;

using Alphora.Dataphor.DAE.Debug;
using Alphora.Dataphor.DAE.Language;
using Alphora.Dataphor.DAE.Language.D4;

namespace Alphora.Dataphor.DAE.Server
{
	/// <summary>What <see cref="StatementChangeCheck"/> keeps of a statement so that it can tell later whether the statement changed.</summary>
	/// <remarks>
	/// Two texts rather than one. <see cref="ComparedText"/> is what the comparison compares, with the engine's deliberate
	/// writes scrubbed out of it; <see cref="Text"/> is the statement as it was actually printed, which is what the failure
	/// report shows, so that a reader is shown the statement the caller wrote and not a scrubbed rendering of it.
	/// </remarks>
	internal sealed class StatementSnapshot
	{
		public StatementSnapshot(string text, string comparedText)
		{
			_text = text;
			_comparedText = comparedText;
		}

		private readonly string _text;
		public string Text { get { return _text; } }

		private readonly string _comparedText;
		public string ComparedText { get { return _comparedText; } }
	}

	/// <summary>
	/// A switch, off in every configuration, that watches for the engine changing a statement it was handed. The rule it
	/// watches: compiling or executing a statement leaves the statement as the caller wrote it, so that running the same
	/// statement again does the same thing.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Why the rule matters. A caller runs the same statement more than once - a statement plan a client prepares and executes
	/// again, a plan the engine cached, a library script replayed on a catalog rebuild - and a held statement plan whose
	/// statement changes the catalog is compiled afresh before every execution after the first
	/// (<see cref="ServerStatementPlan.Execute"/>). Every edit the engine makes to the statement is therefore a difference
	/// between one run and the next. Seven such edits had been found one at a time, each by reading the code around the
	/// previous one, and two of them made the second run fail outright; this is the guard that catches the next one while the
	/// test suite runs.
	/// </para>
	/// <para>
	/// Where it watches. <see cref="ServerProcess.CompileStatement"/> takes a snapshot before compiling and compares after,
	/// keeping the snapshot on the plan; <see cref="ServerStatementPlan.Execute"/> compares again after each execution, which
	/// is what catches an edit made while the statement <em>runs</em> rather than while it compiles - AlterDeviceNode holds the
	/// parsed "alter device" statement and builds its operator maps from InternalExecute. An execution that recompiles first is
	/// covered by the same comparison, so <see cref="ServerProcess.RecompileStatementPlan"/> needs no call of its own, and a
	/// plan prepared and never executed is still covered by the post-compile comparison. Each execution compares against the
	/// one snapshot taken at prepare time, so a drift that appears on the fifth execution is still reported as a difference
	/// from what the caller wrote.
	/// </para>
	/// <para>
	/// What it does not watch. An execution that threw: <see cref="ServerStatementPlan.Execute"/> compares after the program
	/// ran, so a statement that a failing execution wrote into before it threw is never compared, and a coverage script's
	/// expected-error cases are therefore outside the check. A compilation that failed <em>is</em> inside it - compiling
	/// collects its errors rather than throwing them (Compiler.Compile), so the comparison after it still runs. Comparing in
	/// the catch as well would also report the statement a half-finished execution left rewritten, which is a fair thing to
	/// want and a different question from the one asked here; no run has been made with it, so what it would report is
	/// unmeasured. An expression plan: <see cref="ServerProcess.PrepareExpression"/> compiles an expression, which
	/// builds no catalog object, and the one expression-level write known is the indexer rewrite exempted below. And a server
	/// in another process - the ones the command-line fixtures and the host fixtures start - never sees the switch, so the
	/// in-process coverage suite is the corpus. Within it the corpus is wide: every statement of every script reaches
	/// <see cref="ServerProcess.CompileStatement"/> as its own <see cref="ServerStatementPlan"/>, because ServerBatch.
	/// PrepareStatement goes straight there and the D4 ExecuteScript operator - which is how most coverage scripts are run -
	/// prepares a script of its own.
	/// </para>
	/// <para>
	/// How a snapshot is taken. Print the statement to D4 text, parse that text back - which is the only deep copy of a D4
	/// syntax tree there is - scrub the copy (<see cref="Scrub"/> says what of), and keep the printed copy's text. Both sides
	/// go through the identical pipeline, so wherever printing and re-reading is not perfectly faithful the two sides are
	/// unfaithful in the same way and the check does not fire on it; ParserRoundTripCorpusTest is what keeps that round trip
	/// honest over the whole .d4 corpus and D4EmitterRoundTripTest over the snippets it cannot reach.
	/// </para>
	/// <para>
	/// A difference is recorded, not thrown. A coverage script may wrap a create in "try ... except", where an exception raised
	/// from inside the execution would be swallowed and the failure lost; and a diagnostic raised from here would need an entry
	/// in the engine's error table, which is a compatibility surface. The test assembly turns the switch on for the whole run
	/// and fails the run from <see cref="Failures"/> in its teardown, so a case that recorded a difference can itself pass
	/// while the run goes red - the recorded locator and line are what say where to look.
	/// </para>
	/// </remarks>
	public static class StatementChangeCheck
	{
		private static volatile bool _enabled;
		/// <summary>Turns the check on. False in every configuration; nothing in the product sets it.</summary>
		public static bool Enabled
		{
			get { return _enabled; }
			set { _enabled = value; }
		}

		// Process-wide, because the switch is: the coverage harness runs each script's server on its own thread and several
		// servers live in one test process, so a failure may be recorded from any thread.
		private static readonly List<string> _failures = new List<string>();
		private static int _skipped;
		private static int _compared;

		/// <summary>Every difference recorded since the last <see cref="Clear"/>, in the order they were recorded.</summary>
		public static IReadOnlyList<string> Failures
		{
			get
			{
				lock (_failures)
					return _failures.ToArray();
			}
		}

		/// <summary>How many times the check gave up on a statement because the emitter or the parser could not round-trip it.</summary>
		/// <remarks>
		/// Occurrences rather than statements: a plan prepared once and executed five times asks five times, and a statement the
		/// pipeline cannot carry is given up on at each of them. A check that is silently skipping everything is worse than no
		/// check, so whatever reads <see cref="Failures"/> reads this too. Non-zero today: one statement of the suite's first
		/// coverage part does not round-trip (measured 2026-12-13); <see cref="Take"/> says what finding it would take.
		/// </remarks>
		public static int SkippedCount { get { return Volatile.Read(ref _skipped); } }

		/// <summary>How many times the check compared a statement against its snapshot and reached an answer.</summary>
		/// <remarks>
		/// What says the check was alive at all. A check nothing calls reports the same "nothing changed, nothing skipped" that a
		/// clean run reports, so a run whose statements never reached <see cref="Verify"/> - a call site dropped, the switch
		/// turned off again, or statements no longer arriving through <see cref="ServerProcess.CompileStatement"/> - is
		/// indistinguishable from a run that found nothing unless this is read beside the other two. Not a gate: a run of
		/// fixtures that prepare no statement plan compares nothing and is right to.
		/// </remarks>
		public static int ComparedCount { get { return Volatile.Read(ref _compared); } }

		/// <summary>Forgets every recorded difference and resets the skip and comparison counts.</summary>
		public static void Clear()
		{
			lock (_failures)
				_failures.Clear();
			Volatile.Write(ref _skipped, 0);
			Volatile.Write(ref _compared, 0);
		}

		/// <summary>What to compare the given statement against later, or null when the check is off or the statement cannot be round-tripped.</summary>
		internal static StatementSnapshot Snapshot(Statement statement)
		{
			if (!_enabled || (statement == null))
				return null;
			StatementSnapshot snapshot = Take(statement);
			if (snapshot == null)
				Interlocked.Increment(ref _skipped);
			return snapshot;
		}

		/// <summary>Records a difference between the given statement as it is now and the snapshot taken of it earlier.</summary>
		/// <param name="stage">What the engine was doing between the snapshot and here - "compiling" or "executing".</param>
		internal static void Verify(Statement statement, StatementSnapshot snapshot, string stage, SourceContext sourceContext)
		{
			if ((snapshot == null) || (statement == null))
				return;

			StatementSnapshot current = Take(statement);
			if (current == null)
			{
				Interlocked.Increment(ref _skipped);
				return;
			}

			Interlocked.Increment(ref _compared);

			if (String.Equals(current.ComparedText, snapshot.ComparedText, StringComparison.Ordinal))
				return;

			string failure =
				String.Format
				(
					"{0} changed the statement at {1}@{2}:{3}.\r\n--- as the caller wrote it ---\r\n{4}\r\n--- after {0} ---\r\n{5}",
					stage,
					((sourceContext == null) || (sourceContext.Locator == null)) ? "(no locator)" : sourceContext.Locator.Locator,
					statement.Line,
					statement.LinePos,
					snapshot.Text,
					current.Text
				);

			lock (_failures)
				_failures.Add(failure);
		}

		/// <summary>The given statement printed, and printed again from a scrubbed copy; null where the emitter or the parser could not handle it.</summary>
		/// <remarks>
		/// Pure, and the whole of what the comparison compares - the unit cases drive this rather than the recording above, so
		/// that proving an exemption narrow costs no process-wide state.
		/// </remarks>
		internal static StatementSnapshot Take(Statement statement)
		{
			try
			{
				string text = new D4TextEmitter().Emit(statement);
				ParserMessages messages = new ParserMessages();
				Statement copy = new Parser().ParseScript(text, messages);
				if (messages.Count > 0)
					return null;
				Scrub(copy);
				return new StatementSnapshot(text, new D4TextEmitter().Emit(copy));
			}
			catch
			{
				// An emitter or parser gap must not fail the suite. The caller counts the skip; SkippedCount is what keeps a
				// check that is silently skipping everything from looking like a clean run.
				// NOTE: this path is reached - the first coverage part skips exactly one statement (measured 2026-12-13), the
				// rest of the suite none - and nothing here says which statement it was, only how many. Chasing that one, or any
				// rise in the count, needs the statement's locator and position recorded here beside the count; Snapshot would
				// have to be given the SourceContext its caller already holds, which is one call site. Not done while the count
				// is one and nothing depends on that statement being compared.
				return null;
			}
		}

		/// <summary>The placeholder a scrubbed-away expression or name is printed as. Any identifier would do - the scrubbed copy is printed but never parsed again.</summary>
		private const string ScrubbedOperand = "ScrubbedByTheStatementChangeCheck";

		/// <summary>Removes from the copy the three things the engine writes into a statement on purpose.</summary>
		/// <remarks>
		/// <para>
		/// An object identifier the compiler is given on purpose. A catalog rebuild hands an object the identifier it had by way
		/// of a DAE.ObjectID tag in the create statement's own metadata, and <c>Plan.GetObjectID</c> takes that tag out as it
		/// reads it (Schema.ObjectIDGenerator.Allocate). The removal is intended, and it is why a re-executed create statement
		/// allocates a fresh identifier. No .d4 or .d4l file in the tree carries that tag (checked 2026-12-13) - it is written
		/// only by the catalog's own emitter during a load, and a load may not reach a statement plan at all - so this arm is
		/// exercised by its unit case and possibly by nothing else.
		/// </para>
		/// <para>
		/// A table indexer the compiler resolves in place. <c>Compiler.CompileIndexerExpression</c> writes three things into the
		/// caller's own "T[x]" expression: the resolved key as a "by" clause, the resolved table in place of the target, and each
		/// term re-emitted from the node it compiled to. The plan node keeps that same expression object and re-emits it
		/// (ExtractRowNode.EmitStatement), which is why a view defined with "T[x]" is stored as ".Library.T[x by { ID }]". That is
		/// long-standing and is what the catalog emits, so it is not in scope to change here; the NOTE at the compiler site says
		/// so from the other end. The rewrite also settles after one compilation - compiling the resolved form again resolves the
		/// same objects and re-emits the same text - so it does not make a second execution mean anything different, which is the
		/// rule this check is guarding.
		/// </para>
		/// <para>
		/// NOTE: this second exemption is wide, and deliberately so. Because the compiler replaces the target and the terms
		/// wholesale rather than editing them, nothing distinguishes its rewrite from any other change to them, so the check is
		/// blind to a change anywhere inside a table indexer's target or terms. What stays compared is the statement around the
		/// indexer and the indexer's arity. If a write into a table indexer ever has to be caught, the answer is to compare
		/// parsed copies rather than printed text, and to exempt the clause only where the caller's copy carried none; that costs
		/// a tree comparator here, which printed text does not.
		/// </para>
		/// <para>
		/// A reference target an adorn clause resolves in place. <c>AdornNode.DetermineDataType</c> replaces the target table
		/// name of each reference an adorn clause creates with the rooted name of the object it resolved, so that later
		/// compilations of the same expression do not depend on the session's current library - the comment at that site says
		/// why, and it is imperative in a remote context, where the unqualified name could be ambiguous. Deliberate, and
		/// settled after one compilation, for the same reasons as the indexer above. The name is scrubbed from every reference
		/// definition, not only an adorn's, so the check is blind to the target name of any reference a statement declares;
		/// everything else about the reference - its name, its columns, its update and delete actions, its tags - stays compared.
		/// </para>
		/// <para>
		/// Anything else a compilation or an execution writes into the statement is a difference this check exists to catch, so
		/// nothing is added here without a reason of the same kind: that the engine writes it deliberately, that the write is
		/// documented at its own site, and that it settles rather than drifting.
		/// </para>
		/// </remarks>
		private static void Scrub(object node)
		{
			if (node == null)
				return;

			if (node is MetaData metaData)
			{
				MetaData.RemoveTag(metaData, "DAE.ObjectID");
				return;
			}

			if (node is ReferencesDefinition references)
			{
				references.TableVarName = ScrubbedOperand;
				// Falls through: the columns, the actions and the update and delete expressions below it are still compared.
			}

			if (node is D4IndexerExpression indexer)
			{
				indexer.HasByClause = false;
				indexer.ByClause.Clear();
				indexer.Expression = new IdentifierExpression(ScrubbedOperand);
				for (int index = 0; index < indexer.Expressions.Count; index++)
					indexer.Expressions[index] = new IdentifierExpression(ScrubbedOperand);
				return;
			}

			if (node is IList list)
			{
				for (int index = 0; index < list.Count; index++)
					Scrub(list[index]);
				return;
			}

			foreach (FieldInfo field in GetWalkableFields(node.GetType()))
			{
				object value = field.GetValue(node);
				if ((value != null) && IsWalkable(value.GetType()))
					Scrub(value);
			}
		}

		private static readonly Dictionary<Type, FieldInfo[]> _fieldCache = new Dictionary<Type, FieldInfo[]>();

		private static FieldInfo[] GetWalkableFields(Type type)
		{
			lock (_fieldCache)
			{
				if (_fieldCache.TryGetValue(type, out FieldInfo[] cached))
					return cached;

				List<FieldInfo> accumulator = new List<FieldInfo>();
				for (Type current = type; (current != null) && (current != typeof(object)); current = current.BaseType)
					foreach (FieldInfo field in current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
						if (!field.IsStatic && IsWalkable(field.FieldType))
							accumulator.Add(field);

				FieldInfo[] result = accumulator.ToArray();
				_fieldCache[type] = result;
				return result;
			}
		}

		// Only the syntax tree is walked: a parsed D4 statement holds nothing else, and bounding the walk this way keeps the
		// reflection off every boxed value and every string the tree carries. Judged on the field's declared type first, to keep
		// a whole class of fields out of the cache, and on the value's runtime type at the field itself, because a field typed
		// as a base class here may hold something outside these namespaces.
		private static bool IsWalkable(Type type)
		{
			if (type.IsValueType || (type == typeof(string)))
				return false;
			if (typeof(IList).IsAssignableFrom(type))
				return true;
			string space = type.Namespace;
			return (space != null) && (space.Equals("Alphora.Dataphor.DAE.Language", StringComparison.Ordinal) || space.StartsWith("Alphora.Dataphor.DAE.Language.", StringComparison.Ordinal));
		}
	}
}
