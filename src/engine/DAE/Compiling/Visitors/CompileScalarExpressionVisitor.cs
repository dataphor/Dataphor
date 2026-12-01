/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using Alphora.Dataphor.DAE.Runtime.Instructions;

namespace Alphora.Dataphor.DAE.Compiling.Visitors
{
	/// <summary>
	/// WS14 research prototype: replaces each eligible scalar expression subtree with a
	/// <see cref="CompiledScalarNode"/> wrapping a compiled delegate. Run from
	/// <see cref="Compiler.OptimizeNode"/> only while the prototype's switch is on.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Its position in OptimizeNode is the whole point: it runs <b>after</b> DetermineAccessPathVisitor, so by then
	/// DetermineDeviceVisitor has decided which subtrees a device will execute and marked them DeviceSupported, and
	/// PrepareJoinApplicationTransactionVisitor and the access-path pass have built what they build. Running earlier would
	/// compile predicates the SQL Server device was about to translate into SQL, which would be both slower and wrong.
	/// </para>
	/// <para>
	/// The substitution is done in PreOrderVisit rather than PostOrderVisit, and that is not a free choice: PostOrderVisit
	/// reaches a parent only after its children have already been replaced, so the largest eligible subtree would never be
	/// recognized - its children would by then be wrappers, which are not in the eligible set. Top-down, each parent still
	/// sees the original subtree under it. A parent's own Nodes collection is iterated by InternalBindingTraversal after
	/// PreOrderVisit returns, so replacing entries here is safe.
	/// </para>
	/// <para>
	/// Because the traversal then walks into the wrapper and on into the subtree it kept, the depth counter below is what
	/// stops a subtree from being wrapped twice - once as a whole and again one operation at a time. The same counter skips
	/// the whole subtree under a device-supported node, and that is a correctness condition rather than an optimization;
	/// see <see cref="IsSkipped"/>.
	/// </para>
	/// </remarks>
	internal class CompileScalarExpressionVisitor : PlanNodeVisitor
	{
		/// <summary>How many skipped nodes this traversal is currently inside; nothing below one is considered again.</summary>
		private int _skipDepth;

		/// <summary>Whether this node's whole subtree is off limits, so that the counter is raised for the length of it.</summary>
		/// <remarks>
		/// A wrapper, because the traversal walks on into the subtree it kept and that subtree is already compiled.
		/// <para>
		/// A device-supported node, because the device executes that whole subtree and the plan nodes under it are never
		/// executed, so compiling one is wasted prepare time - and worse than wasted. DeviceSupported is set per node, and a
		/// device-supported RestrictNode's own condition is <em>not</em> device-supported, so without this the condition of a
		/// restriction the catalog or an SQL device runs would be replaced. Device translation type-tests those children -
		/// <c>restrictNode.Nodes[1] is InstructionNodeBase</c> in ServerCatalogDevice.TranslateRestrictNode, and the two
		/// sargability sites in RestrictNode - and a wrapper is not one, so a translation that read a wrapped condition would
		/// report the node unsupported. That is not only slower: the re-translation path is Program.EnsurePrepared, which
		/// re-prepares a device node whose DeviceNode a device-supported parent cleared, and it ignores the unsupported
		/// result, leaving the node to be executed by the device with a null DeviceNode.
		/// </para>
		/// </remarks>
		private static bool IsSkipped(PlanNode node)
		{
			return (node is CompiledScalarNode) || node.DeviceSupported;
		}

		public override void PreOrderVisit(Plan plan, PlanNode node)
		{
			if (IsSkipped(node))
			{
				_skipDepth++;
				return;
			}

			if (_skipDepth > 0)
				return;

			// Only children are replaced, so a plan whose root is itself an eligible expression compiles nothing. Deliberate:
			// a root scalar expression is evaluated once, which is not what this prototype is measuring.
			for (int index = 0; index < node.NodeCount; index++)
			{
				CompiledScalarNode compiled = CompiledScalarNode.TryCompile(node.Nodes[index]);
				if (compiled != null)
					node.Nodes[index] = compiled;
			}
		}

		public override void PostOrderVisit(Plan plan, PlanNode node)
		{
			// Nothing in this pass changes DeviceSupported or a node's type, so this answers for the same nodes PreOrderVisit
			// raised the counter for.
			if (IsSkipped(node))
				_skipDepth--;
		}
	}
}
