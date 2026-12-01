/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;

using Alphora.Dataphor.DAE.Compiling;
// Alphora.Dataphor.DAE.Language is deliberately not imported: its Expression and ParameterExpression would be
// ambiguous against System.Linq.Expressions' throughout this file, which is nothing but expression-tree construction.
using Alphora.Dataphor.DAE.Language.D4;
using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Runtime.Data;

using Language = Alphora.Dataphor.DAE.Language;
using Schema = Alphora.Dataphor.DAE.Schema;

namespace Alphora.Dataphor.DAE.Runtime.Instructions
{
	/// <summary>
	/// WS14 research prototype: one plan node standing in for a small scalar expression subtree that has been compiled into
	/// a single delegate. Switched off by default; nothing in the product turns it on.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Why there is anything to compile: <see cref="PlanNode.Execute"/> does a breakability check that may yield to the
	/// debugger, an abort check, a virtual InternalBeforeExecute, a device-support check, a virtual dispatch to
	/// InternalExecute and a try/catch that classifies and relocates any exception - all of that per node, and a restriction
	/// predicate such as "X &gt; 10 and Y &lt;&gt; Z" is five or six nodes that every row of a scan walks. This node
	/// replaces the whole subtree with one such frame plus one delegate call.
	/// </para>
	/// <para>
	/// The original subtree stays as this node's Nodes[0], which is what keeps the rest of the engine behaving as before:
	/// statement emission forwards to it, and the plan-XML writers, BindingTraversal and BindToProcess all walk through to
	/// the real nodes. <see cref="InternalExecute"/> ignores the child and calls the delegate.
	/// </para>
	/// <para>
	/// This is a prototype, not a feature. It is measured by research-expression-compilation-spike, whose report may
	/// recommend reverting it; so it is deliberately one node, one visitor
	/// (<see cref="Alphora.Dataphor.DAE.Compiling.Visitors.CompileScalarExpressionVisitor"/>) and one switch, changes no
	/// file format, catalog column, wire contract or public type, and is internal so that no custom C# extension can build
	/// against it.
	/// </para>
	/// <para>
	/// Two behaviour changes come with it, both behind the default-off switch and both costs of the approach rather than
	/// defects: an error raised inside a compiled subtree reports the subtree root's position rather than the failing
	/// child's, because the only Execute frame left is this node's; and the abort check Execute does per node now happens
	/// once per subtree. The ShouldEmitIL session flag is deliberately left inert - it is a compatibility surface (a column
	/// of the Sessions table, SessionInfo, NativeSessionInfo and the catalog update path) and a session that sets it must
	/// keep getting no behaviour change.
	/// </para>
	/// <para>
	/// The locator coarsening is a cost of the <em>approach</em> and not yet one of this set: no error any of the sixteen can
	/// raise carries a locator in either arm. The three checked arithmetic nodes can raise - on overflow, not on nil - and an
	/// OverflowException is an ArithmeticException, which <see cref="PlanNode.Execute"/>'s handler turns into a
	/// DataphorException of User severity carrying the framework message and <em>no</em> locator at all; every enclosing frame
	/// then passes a User-severity DataphorException through untouched. Nothing else in the set raises. The coarsening becomes
	/// observable the moment the set widens to a node that raises a RuntimeException, a CompilerException or a
	/// NullReferenceException, because those are the three branches of that handler that call Program.GetLocation - which
	/// reads the <em>caught</em> node's Line and LinePos, and with a wrapper in the way that node is this one. Widening the set
	/// therefore owes a differential case on an error's reported line; widening it to division does not buy a locator back.
	/// </para>
	/// </remarks>
	// NOTE: accepted tradeoff - docs/architecture/sessions-processes-plans.md says execution is interpretation of the
	// plan-node tree and that there is no IL generation. That page describes the shipped engine and was left as it is:
	// System.Linq.Expressions does emit IL, but only with this switch on, nothing in the product turns it on, ShouldEmitIL
	// still reads nothing, and the page is 9 words under its 1,500-word cap so a sentence there would mean splitting it for
	// text research-expression-compilation-spike may delete. docs/precompilation-research.md is the page that owns the
	// subject and names this prototype. Revisit if the prototype is ever switched on by default, which is the point at
	// which the architecture page's claim becomes wrong about the product rather than about a measurement switch.
	internal sealed class CompiledScalarNode : PlanNode
	{
		#region The switch and the count

		/// <summary>The environment variable the switch is initialized from; the project's idiom for a switch that exists for measurement.</summary>
		internal const string EnabledVariableName = "DATAPHOR_COMPILE_SCALAR_EXPRESSIONS";

		private static volatile bool _enabled = ReadEnabled();

		/// <summary>Whether the compilation pass runs at all. Default off; settable in-process so one run can measure both arms.</summary>
		// NOTE: reading this is what first touches this type, so with the switch off a process still pays this class's static
		// initialization once - a sixteen-entry dictionary built with reflection, plus the dozen member lookups the emitter
		// holds - at its first prepare. Tens of microseconds against a warm start of about 950 ms
		// (docs/precompilation-research.md), so it is left as it is; if a cold-start measurement ever shows it, move the
		// switch into a holder class of its own so that a switched-off process never initializes the emitter.
		internal static bool Enabled
		{
			get { return _enabled; }
			set { _enabled = value; }
		}

		private static bool ReadEnabled()
		{
			string setting = Environment.GetEnvironmentVariable(EnabledVariableName);
			return String.Equals(setting, "1", StringComparison.Ordinal) || String.Equals(setting, "true", StringComparison.OrdinalIgnoreCase);
		}

		private static volatile bool _hoistColumnIndex = true;

		/// <summary>
		/// Whether an emitted column read memoizes the column index it resolved, or resolves it by name on every row the way the
		/// interpreter does. On by default, because the memo is part of the prototype as it was built; off is the third arm of
		/// research-expression-compilation-spike's measurement, and it is what separates the hoist from the dispatch saving. With
		/// it off a compiled subtree does exactly the per-row work the interpreter does, so the only difference left is the
		/// per-node Execute frame.
		/// </summary>
		/// <remarks>
		/// Read at emit time rather than per row, so that neither arm pays a branch for the other's form: a delegate compiled
		/// while this was off keeps the plain lookup for its whole life. That is the same rule <see cref="Enabled"/> follows - a
		/// cached plan keeps whichever arm compiled it - so a measurement must set both before the plans it measures are
		/// prepared. In-process only, with no environment variable of its own: nothing outside that measurement has any reason
		/// to choose.
		/// </remarks>
		internal static bool HoistColumnIndex
		{
			get { return _hoistColumnIndex; }
			set { _hoistColumnIndex = value; }
		}

		private static volatile bool _countColumnBindings;

		/// <summary>
		/// Whether a memoized column read counts its hits and misses. Off by default, and off while anything is being measured:
		/// it is read once per row, so a measured arm would be timing the counting as well.
		/// </summary>
		/// <remarks>
		/// It exists for the question the NOTE on <see cref="ColumnBindingCache"/> asks: the memo holds one entry matched by
		/// reference, so it pays only where the row type arriving at a site is the same instance row after row, and a site fed
		/// rows whose type is built per row would miss every time. A diagnostic run with this on, outside every measured region,
		/// is how research-expression-compilation-spike answered it.
		/// </remarks>
		internal static bool CountColumnBindings
		{
			get { return _countColumnBindings; }
			set { _countColumnBindings = value; }
		}

		private static long _columnBindingHits;
		private static long _columnBindingMisses;

		/// <summary>How many memoized column reads since the last reset found the row type the site had already resolved against, while <see cref="CountColumnBindings"/> was on.</summary>
		internal static long ColumnBindingHits
		{
			get { return Interlocked.Read(ref _columnBindingHits); }
		}

		/// <summary>How many had to resolve the column index by name again - a site's first row, or a row whose type is a different instance.</summary>
		internal static long ColumnBindingMisses
		{
			get { return Interlocked.Read(ref _columnBindingMisses); }
		}

		internal static void ResetColumnBindingStatistics()
		{
			Interlocked.Exchange(ref _columnBindingHits, 0);
			Interlocked.Exchange(ref _columnBindingMisses, 0);
		}

		private static long _compiledSubtreeCount;

		/// <summary>
		/// How many subtrees have been compiled in this process since the last reset. Without it neither the equivalence
		/// fixture nor a benchmark can tell "the compiled path is correct" from "the compiled path never ran". Cumulative
		/// and process-wide rather than per plan, because that is what both of those callers need.
		/// </summary>
		internal static long CompiledSubtreeCount
		{
			get { return Interlocked.Read(ref _compiledSubtreeCount); }
		}

		internal static void ResetCompiledSubtreeCount()
		{
			Interlocked.Exchange(ref _compiledSubtreeCount, 0);
		}

		#endregion

		#region The node

		// No parameterless constructor, deliberately: PlanNode.Clone builds its copy with Activator.CreateInstance and is
		// documented for pre-chunking nodes only, which this never is - the compilation pass is the last phase of
		// OptimizeNode, after every Clone site has run. A copy with a null delegate would fail later and further away.
		private CompiledScalarNode(PlanNode subtree, ExecuteDelegate execute)
		{
			Nodes.Add(subtree);
			_execute = execute;

			// The wrapper stands exactly where the subtree stood, so it answers for the subtree: the same type, the same
			// characteristics and the same source position - which is what makes the locator this node reports on an error
			// the subtree root's rather than nothing at all. DeviceSupported and CouldSupport stay false: an eligible
			// subtree is one no device will execute.
			_dataType = subtree.DataType;
			IsLiteral = subtree.IsLiteral;
			IsFunctional = subtree.IsFunctional;
			IsDeterministic = subtree.IsDeterministic;
			IsRepeatable = subtree.IsRepeatable;
			IsNilable = subtree.IsNilable;
			IsUniquePreserving = subtree.IsUniquePreserving;
			IsOrderPreserving = subtree.IsOrderPreserving;
			ExpectsTableValues = subtree.ExpectsTableValues;
			IgnoreUnsupported = subtree.IgnoreUnsupported;
			ShouldSupport = subtree.ShouldSupport;
			NoDevice = subtree.NoDevice;
			Modifiers = subtree.Modifiers;
			LineInfo = subtree.LineInfo;
			IsBreakable = false;
		}

		private readonly ExecuteDelegate _execute;

		public override object InternalExecute(Program program)
		{
			return _execute(program);
		}

		/// <summary>Forwards to the subtree, so that everything that reads a plan back as D4 reads what was written.</summary>
		public override Language.Statement EmitStatement(EmitMode mode)
		{
			return Nodes[0].EmitStatement(mode);
		}

		#endregion

		#region Eligibility

		/// <summary>The sixteen node types that can appear in a compiled subtree. Anything else ends it.</summary>
		private enum Kind
		{
			Value,
			StackReference,
			StackColumnReference,
			IntegerEqual,
			IntegerNotEqual,
			IntegerLess,
			IntegerGreater,
			IntegerInclusiveLess,
			IntegerInclusiveGreater,
			IntegerNegate,
			IntegerAddition,
			IntegerSubtraction,
			IntegerMultiplication,
			BooleanNot,
			BooleanAnd,
			BooleanOr
		}

		private sealed class Eligibility
		{
			public Eligibility(Kind kind, int arity, bool overridesBeforeExecute)
			{
				Kind = kind;
				Arity = arity;
				OverridesBeforeExecute = overridesBeforeExecute;
			}

			public readonly Kind Kind;
			public readonly int Arity;
			public readonly bool OverridesBeforeExecute;
		}

		/// <summary>
		/// The closed set, keyed by exact type so that a subclass of one of these is never mistaken for it. Division, div and
		/// mod are left out to keep the set to operations that raise only on overflow, which is the one failure the locator
		/// paragraph on this class shows to be indistinguishable between the two arms; a divide by zero would be too, so this
		/// is a narrowness worth widening first if the set is ever widened at all. Integer and Boolean only, also on purpose:
		/// their runtime values are boxed int and bool that own nothing, which keeps the prototype out of the value-ownership
		/// rules of docs/architecture/value-lifetime.md and docs/architecture/operand-ownership.md.
		/// </summary>
		// Built once and never written again, so concurrent reads need no lock.
		private static readonly Dictionary<Type, Eligibility> _eligibility = BuildEligibility();

		private static Dictionary<Type, Eligibility> BuildEligibility()
		{
			Dictionary<Type, Eligibility> eligibility = new Dictionary<Type, Eligibility>();

			Add(eligibility, typeof(ValueNode), Kind.Value, 0);
			Add(eligibility, typeof(StackReferenceNode), Kind.StackReference, 0);
			Add(eligibility, typeof(StackColumnReferenceNode), Kind.StackColumnReference, 0);

			Add(eligibility, typeof(IntegerEqualNode), Kind.IntegerEqual, 2);
			Add(eligibility, typeof(IntegerNotEqualNode), Kind.IntegerNotEqual, 2);
			Add(eligibility, typeof(IntegerLessNode), Kind.IntegerLess, 2);
			Add(eligibility, typeof(IntegerGreaterNode), Kind.IntegerGreater, 2);
			Add(eligibility, typeof(IntegerInclusiveLessNode), Kind.IntegerInclusiveLess, 2);
			Add(eligibility, typeof(IntegerInclusiveGreaterNode), Kind.IntegerInclusiveGreater, 2);

			Add(eligibility, typeof(IntegerNegateNode), Kind.IntegerNegate, 1);
			Add(eligibility, typeof(IntegerAdditionNode), Kind.IntegerAddition, 2);
			Add(eligibility, typeof(IntegerSubtractionNode), Kind.IntegerSubtraction, 2);
			Add(eligibility, typeof(IntegerMultiplicationNode), Kind.IntegerMultiplication, 2);

			Add(eligibility, typeof(BooleanNotNode), Kind.BooleanNot, 1);
			Add(eligibility, typeof(BooleanAndNode), Kind.BooleanAnd, 2);
			Add(eligibility, typeof(BooleanOrNode), Kind.BooleanOr, 2);

			return eligibility;
		}

		private static void Add(Dictionary<Type, Eligibility> eligibility, Type type, Kind kind, int arity)
		{
			eligibility.Add(type, new Eligibility(kind, arity, OverridesBeforeExecute(type)));
		}

		/// <summary>
		/// Whether the type overrides InternalBeforeExecute, which a compiled subtree would skip. None of the sixteen does;
		/// the check is read once per type here so that widening the set cannot quietly drop that hook - a type that
		/// overrode it would fall back to the interpreter rather than run without it.
		/// </summary>
		private static bool OverridesBeforeExecute(Type type)
		{
			MethodInfo method =
				type.GetMethod
				(
					"InternalBeforeExecute",
					BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
					null,
					new Type[] { typeof(Program) },
					null
				);
			return (method != null) && (method.DeclaringType != typeof(PlanNode));
		}

		// NOTE: the third eligibility condition the ticket asks for - that a node carries no CleanupNodes - cannot be
		// checked in this build. The property is inside "#if USECLEANUPNODES" in InstructionNodeBase and DAE.csproj does not
		// define it, so no instruction node has one and no arity subclass runs one. A build that defined it would have to
		// add the check here.

		// NOTE: a compiled subtree also skips the CleanupOperand call the arity subclasses make per operand, and the set is
		// safe only because of what its values are: an in or const operand's cleanup is DataValue.DisposeValue, which is a
		// no-op on a boxed int or bool, and no operand of the sixteen is declared var, whose cleanup is a write-back to the
		// caller's slot. Neither fact is checked here, because an operator's Signature is a property of the registered
		// operator rather than of the node class and the set is closed to node classes the engine's own system library
		// registers. Widening the set - to a node class a D4 library could bind to an operator of its own through
		// "create operator ... class", or to any type whose values are not boxed primitives - has to check
		// Operator.Signature's modifiers here and reproduce the cleanup in the emitter.

		/// <summary>Whether the whole subtree rooted at this node can be compiled.</summary>
		private static bool IsCompilable(PlanNode node)
		{
			Eligibility eligibility;
			if (!_eligibility.TryGetValue(node.GetType(), out eligibility))
				return false;

			if (eligibility.OverridesBeforeExecute)
				return false;

			// A subtree a device will execute is not ours. CompileScalarExpressionVisitor skips the whole region under a
			// device-supported node and says why; this is the per-node half of that condition, and it is the half that holds
			// if this is ever called from anywhere else. A breakable node is a debugger stepping point that Execute yields
			// at, and compiling one away would silently remove a breakpoint; instruction nodes are not breakable by default,
			// but check rather than assume.
			if (node.DeviceSupported || node.IsBreakable)
				return false;

			if (node.NodeCount != eligibility.Arity)
				return false;

			for (int index = 0; index < node.NodeCount; index++)
				if (!IsCompilable(node.Nodes[index]))
					return false;

			return true;
		}

		#endregion

		#region Compilation

		/// <summary>Compiles the subtree rooted at the given node into one delegate, or returns null if it is not eligible.</summary>
		/// <remarks>
		/// A bare leaf is not compiled: wrapping one would replace a single Execute frame with an Execute frame plus a
		/// delegate call, which is pure overhead, so the root has to be one of the thirteen operations. A compilation that
		/// fails is deliberately not swallowed - OptimizeNode records it as a plan message, which fails the prepare loudly
		/// rather than leaving a measurement run quietly measuring the interpreter.
		/// </remarks>
		internal static CompiledScalarNode TryCompile(PlanNode node)
		{
			Eligibility eligibility;
			if (!_eligibility.TryGetValue(node.GetType(), out eligibility) || (eligibility.Arity == 0))
				return null;

			if (!IsCompilable(node))
				return null;

			ParameterExpression program = Expression.Parameter(typeof(Program), "program");
			ExecuteDelegate execute = Expression.Lambda<ExecuteDelegate>(Emit(node, program), program).Compile();
			Interlocked.Increment(ref _compiledSubtreeCount);
			return new CompiledScalarNode(node, execute);
		}

		private static readonly Expression _nil = Expression.Constant(null, typeof(object));

		// The members the emitted trees reach. Each is checked as it is looked up: a rename in the engine would otherwise
		// leave a null here and fail with an ArgumentNullException from inside Expression.Call, which says nothing about what
		// moved.
		private static readonly PropertyInfo _programStack = Member(typeof(Program).GetProperty("Stack"), "Program.Stack");
		private static readonly PropertyInfo _programValueManager = Member(typeof(Program).GetProperty("ValueManager"), "Program.ValueManager");
		private static readonly PropertyInfo _stackSlot = Member(typeof(Alphora.Dataphor.DAE.Runtime.Stack).GetProperty("Item", typeof(object), new Type[] { typeof(int) }), "Stack[int]");
		private static readonly MethodInfo _copyValue = Member(typeof(DataValue).GetMethod("CopyValue", new Type[] { typeof(IValueManager), typeof(object) }), "DataValue.CopyValue");
		private static readonly PropertyInfo _valueNodeValue = Member(typeof(ValueNode).GetProperty("Value"), "ValueNode.Value");
		private static readonly FieldInfo _stackReferenceLocation = Member(typeof(StackReferenceNode).GetField("Location"), "StackReferenceNode.Location");
		private static readonly FieldInfo _stackReferenceByReference = Member(typeof(StackReferenceNode).GetField("ByReference"), "StackReferenceNode.ByReference");
		private static readonly MethodInfo _booleanNot = Member(typeof(BooleanUtility).GetMethod("Not", new Type[] { typeof(object) }), "BooleanUtility.Not");
		private static readonly MethodInfo _booleanAnd = Member(typeof(BooleanUtility).GetMethod("And", new Type[] { typeof(object), typeof(object) }), "BooleanUtility.And");
		private static readonly MethodInfo _booleanOr = Member(typeof(BooleanUtility).GetMethod("Or", new Type[] { typeof(object), typeof(object) }), "BooleanUtility.Or");
		private static readonly MethodInfo _readColumn = Member(typeof(CompiledScalarNode).GetMethod("ReadColumn", BindingFlags.Static | BindingFlags.NonPublic), "CompiledScalarNode.ReadColumn");
		private static readonly MethodInfo _readColumnMemoized = Member(typeof(CompiledScalarNode).GetMethod("ReadColumnMemoized", BindingFlags.Static | BindingFlags.NonPublic), "CompiledScalarNode.ReadColumnMemoized");

		private static T Member<T>(T member, string name) where T : class
		{
			if (member == null)
				throw new RuntimeException(RuntimeException.Codes.InternalError, String.Format("The compiled scalar expression prototype cannot find {0}.", name));
			return member;
		}

		/// <summary>
		/// The expression for one node, which must reproduce that node's InternalExecute exactly. Each site below names the
		/// class it mirrors; read them against those methods, not against what the operator is supposed to mean.
		/// </summary>
		private static Expression Emit(PlanNode node, ParameterExpression program)
		{
			Eligibility eligibility = _eligibility[node.GetType()];
			switch (eligibility.Kind)
			{
				// ValueNode.InternalExecute returns its own _value. Read through the property rather than captured as a
				// constant, as every mutable member below is: the interpreter re-reads it on every execution, so nothing
				// here can go stale against it.
				case Kind.Value:
					return Expression.Property(Expression.Constant(node, typeof(ValueNode)), _valueNodeValue);

				case Kind.StackReference:
					return EmitStackReference((StackReferenceNode)node, program);

				case Kind.StackColumnReference:
					return EmitStackColumnReference((StackColumnReferenceNode)node, program);

				// ComparisonNodes.cs: IntegerEqualNode, IntegerNotEqualNode, IntegerLessNode, IntegerGreaterNode,
				// IntegerInclusiveLessNode and IntegerInclusiveGreaterNode - each "(int)argument1 <op> (int)argument2".
				case Kind.IntegerEqual:
					return EmitBinary(node, program, (left, right) => Expression.Equal(left, right));
				case Kind.IntegerNotEqual:
					return EmitBinary(node, program, (left, right) => Expression.NotEqual(left, right));
				case Kind.IntegerLess:
					return EmitBinary(node, program, (left, right) => Expression.LessThan(left, right));
				case Kind.IntegerGreater:
					return EmitBinary(node, program, (left, right) => Expression.GreaterThan(left, right));
				case Kind.IntegerInclusiveLess:
					return EmitBinary(node, program, (left, right) => Expression.LessThanOrEqual(left, right));
				case Kind.IntegerInclusiveGreater:
					return EmitBinary(node, program, (left, right) => Expression.GreaterThanOrEqual(left, right));

				// ArithmeticNodes.cs: IntegerNegateNode is "-(int)argument", with no checked block - unlike the three below,
				// which are each "checked((int)argument1 <op> (int)argument2)".
				case Kind.IntegerNegate:
					return EmitUnary(node, program, argument => Expression.Negate(argument));
				case Kind.IntegerAddition:
					return EmitBinary(node, program, (left, right) => Expression.AddChecked(left, right));
				case Kind.IntegerSubtraction:
					return EmitBinary(node, program, (left, right) => Expression.SubtractChecked(left, right));
				case Kind.IntegerMultiplication:
					return EmitBinary(node, program, (left, right) => Expression.MultiplyChecked(left, right));

				// BooleanNodes.cs: BooleanNotNode, BooleanAndNode and BooleanOrNode each hand both arguments straight to
				// BooleanUtility, which implements three-valued logic. Call the same helpers; AndAlso/OrElse would both skip
				// an evaluation D4 does not skip ("D4 does NOT do short circuit evaluation") and get nil wrong.
				case Kind.BooleanNot:
					return Expression.Call(_booleanNot, Emit(node.Nodes[0], program));
				case Kind.BooleanAnd:
					return Expression.Call(_booleanAnd, Emit(node.Nodes[0], program), Emit(node.Nodes[1], program));
				case Kind.BooleanOr:
					return Expression.Call(_booleanOr, Emit(node.Nodes[0], program), Emit(node.Nodes[1], program));

				default:
					throw new RuntimeException(RuntimeException.Codes.InternalError, String.Format("No compiled form for {0}.", node.GetType().Name));
			}
		}

		/// <summary>
		/// StackReferenceNode.InternalExecute: the slot's own value by reference, otherwise a copy. The copy is the
		/// load-bearing half - a bare slot read would hand a caller a value the slot owns
		/// (docs/architecture/value-lifetime.md).
		/// </summary>
		private static Expression EmitStackReference(StackReferenceNode node, ParameterExpression program)
		{
			Expression reference = Expression.Constant(node, typeof(StackReferenceNode));
			Expression slot =
				Expression.Property
				(
					Expression.Property(program, _programStack),
					_stackSlot,
					Expression.Field(reference, _stackReferenceLocation)
				);
			return
				Expression.Condition
				(
					Expression.Field(reference, _stackReferenceByReference),
					slot,
					Expression.Call(_copyValue, Expression.Property(program, _programValueManager), slot)
				);
		}

		/// <summary>
		/// StackColumnReferenceNode.InternalExecute, with the column-name lookup hoisted out of the per-row path unless
		/// <see cref="HoistColumnIndex"/> is off - the one honest optimization this prototype takes, and a finding in itself.
		/// </summary>
		/// <remarks>
		/// That node resolves its column by name on every execution, because the USECOLUMNLOCATIONBINDING branch that would
		/// have bound a column position is compiled out. The lookup is not cheap: Columns.IndexOf takes a lock on the column
		/// list, allocates a List&lt;string&gt; for the ambiguity report and an IntegerList for the matches, and does a
		/// dictionary lookup per namespace depth - a lock and some four allocations per column read per row, measured at 0.28
		/// to 0.36 microseconds a read in docs/precompilation-research.md. So part of any measured gain is this
		/// hoist rather than the dispatch saving, which is why the switch exists: the measurement's middle arm compiles with
		/// the hoist off, leaving the dispatch saving on its own, and the difference between the two compiled arms is the
		/// hoist. Which form is emitted is decided here, once per compiled site, so neither arm pays a per-row branch for the
		/// other.
		/// </remarks>
		private static Expression EmitStackColumnReference(StackColumnReferenceNode node, ParameterExpression program)
		{
			Expression reference = Expression.Constant(node, typeof(StackColumnReferenceNode));
			Expression resolvingIdentifier = Expression.Constant(ResolvingIdentifier(node), typeof(string));
			if (!HoistColumnIndex)
				return Expression.Call(_readColumn, program, reference, resolvingIdentifier);

			return
				Expression.Call
				(
					_readColumnMemoized,
					program,
					reference,
					resolvingIdentifier,
					Expression.Constant(new ColumnBindingCache(), typeof(ColumnBindingCache))
				);
		}

		/// <summary>
		/// The name StackColumnReferenceNode resolves its column by. Mirrors that class's private SetResolvingIdentifier,
		/// which its public Identifier setter calls; the identifier is set while the node is compiled and not afterwards, so
		/// deriving this once here is safe where reading the mutable members above per execution is not.
		/// </summary>
		private static string ResolvingIdentifier(StackColumnReferenceNode node)
		{
			switch (Schema.Object.Qualifier(Schema.Object.EnsureUnrooted(node.Identifier)))
			{
				case Keywords.Parent:
				case Keywords.Left:
				case Keywords.Right:
				case Keywords.Source:
					return Schema.Object.Dequalify(Schema.Object.EnsureUnrooted(node.Identifier));

				default:
					return node.Identifier;
			}
		}

		/// <summary>One row type and the column index resolved in it, held as a pair so that a reader cannot see a torn one.</summary>
		private sealed class ColumnBinding
		{
			public ColumnBinding(Schema.IRowType rowType, int columnIndex)
			{
				RowType = rowType;
				ColumnIndex = columnIndex;
			}

			public readonly Schema.IRowType RowType;
			public readonly int ColumnIndex;
		}

		/// <summary>The hoisted lookup's memory: one entry, per compiled delegate, replaced whole whenever the row type changes.</summary>
		// A cached plan is reused across sessions and may be executed concurrently, so this is written as a single reference
		// assignment: two threads racing recompute the same answer and one of them wins, which costs a lookup and no
		// correctness. Keying on the row type rather than resolving the column at compile time is deliberate - the position
		// a name resolves to is a property of the row that arrives, which is exactly what USECOLUMNLOCATIONBINDING assumed
		// and is switched off for.
		// NOTE: one entry, matched by reference, so the hoist pays only where the row type arriving at a site is the same
		// instance row after row. It is for a scan - Schema.TableType.RowType caches its row type and the rows of a scan
		// carry that one instance - and research-expression-compilation-spike measured that case: 388,922 hits against 13
		// misses on one scan, which is one miss per compiled site and a hit on every row after it, and the hoist was worth
		// 108 to 139 ms of a 393 ms scan (docs/precompilation-research.md). Still open, and the reason this NOTE stays: a
		// site fed rows whose type is built per row would miss every time and cost a ColumnBinding allocation on top of the
		// lookup it was meant to remove, making the compiled arm slower than the interpreter there, and that case is
		// unmeasured. Whoever takes this hoist on its own - which is what that report recommends - owes it a measurement, or
		// a memo keyed on a small array, or a fall back to the plain lookup after a miss.
		private sealed class ColumnBindingCache
		{
			public ColumnBinding Binding;
		}

		/// <summary>
		/// The body of StackColumnReferenceNode.InternalExecute, copied: the column index resolved by name on every row. This
		/// is what a compiled subtree reads a column with when <see cref="HoistColumnIndex"/> is off, and it is deliberately
		/// the interpreter's own lines, so that the arm measured that way differs from the interpreter in nothing but the
		/// per-node Execute frame.
		/// </summary>
		/// <remarks>
		/// Written as methods rather than emitted inline because this is the one leaf whose interpreted form is long enough
		/// that a thirty-node expression tree could not be read against it.
		/// </remarks>
		private static object ReadColumn(Program program, StackColumnReferenceNode node, string resolvingIdentifier)
		{
			IRow row = (IRow)program.Stack[node.Location];
			if ((row == null) || row.IsNil)
				return null;

			return ColumnValue(program, node, row, row.DataType.Columns.IndexOf(resolvingIdentifier), resolvingIdentifier);
		}

		/// <summary>The same with the column index memoized on the row type it was resolved in; see <see cref="ColumnBindingCache"/>.</summary>
		/// <remarks>
		/// The <see cref="CountColumnBindings"/> test is a static read and a predictable branch per row, against a per-row cost
		/// three orders of magnitude larger, and both measured arms were taken with counting off; a third emitted form to avoid
		/// it would be a third copy of this method to keep in step with the interpreter.
		/// </remarks>
		private static object ReadColumnMemoized(Program program, StackColumnReferenceNode node, string resolvingIdentifier, ColumnBindingCache cache)
		{
			IRow row = (IRow)program.Stack[node.Location];
			if ((row == null) || row.IsNil)
				return null;

			ColumnBinding binding = cache.Binding;
			if ((binding == null) || !ReferenceEquals(binding.RowType, row.DataType))
			{
				binding = new ColumnBinding(row.DataType, row.DataType.Columns.IndexOf(resolvingIdentifier));
				cache.Binding = binding;
				if (_countColumnBindings)
					Interlocked.Increment(ref _columnBindingMisses);
			}
			else if (_countColumnBindings)
				Interlocked.Increment(ref _columnBindingHits);

			return ColumnValue(program, node, row, binding.ColumnIndex, resolvingIdentifier);
		}

		/// <summary>The tail the two forms share: the column's value, lent or copied, or nil - and the error the interpreter raises for a name the row does not carry.</summary>
		private static object ColumnValue(Program program, StackColumnReferenceNode node, IRow row, int columnIndex, string resolvingIdentifier)
		{
			if (columnIndex < 0)
				throw new CompilerException(CompilerException.Codes.UnknownIdentifier, resolvingIdentifier);

			if (row.HasValue(columnIndex))
				return node.ByReference ? row[columnIndex] : DataValue.CopyValue(program.ValueManager, row[columnIndex]);

			return null;
		}

		/// <summary>
		/// The shape every unary node in the set has: evaluate the argument, return nil if it is nil, otherwise unbox it to
		/// int, apply the operation and box the result (the NILPROPOGATION branch, which is on).
		/// </summary>
		private static Expression EmitUnary(PlanNode node, ParameterExpression program, Func<Expression, Expression> operation)
		{
			ParameterExpression argument = Expression.Variable(typeof(object), "argument");
			return
				Expression.Block
				(
					typeof(object),
					new ParameterExpression[] { argument },
					Expression.Assign(argument, Emit(node.Nodes[0], program)),
					Expression.Condition
					(
						Expression.ReferenceEqual(argument, _nil),
						_nil,
						Expression.Convert(operation(Expression.Convert(argument, typeof(int))), typeof(object))
					)
				);
		}

		/// <summary>
		/// The shape every binary node in the set has. Both arguments are evaluated before anything is checked, in order,
		/// because that is what BinaryInstructionNode.InternalExecute does: the "||" in the interpreted nil test
		/// short-circuits the test, never an evaluation.
		/// </summary>
		private static Expression EmitBinary(PlanNode node, ParameterExpression program, Func<Expression, Expression, Expression> operation)
		{
			ParameterExpression argument1 = Expression.Variable(typeof(object), "argument1");
			ParameterExpression argument2 = Expression.Variable(typeof(object), "argument2");
			return
				Expression.Block
				(
					typeof(object),
					new ParameterExpression[] { argument1, argument2 },
					Expression.Assign(argument1, Emit(node.Nodes[0], program)),
					Expression.Assign(argument2, Emit(node.Nodes[1], program)),
					Expression.Condition
					(
						Expression.OrElse
						(
							Expression.ReferenceEqual(argument1, _nil),
							Expression.ReferenceEqual(argument2, _nil)
						),
						_nil,
						Expression.Convert
						(
							operation(Expression.Convert(argument1, typeof(int)), Expression.Convert(argument2, typeof(int))),
							typeof(object)
						)
					)
				);
		}

		#endregion
	}
}
