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
	/// stops a subtree from being wrapped twice - once as a whole and again one operation at a time.
	/// </para>
	/// </remarks>
	internal class CompileScalarExpressionVisitor : PlanNodeVisitor
	{
		/// <summary>How many wrappers this traversal is currently inside; nothing below one is considered again.</summary>
		private int _insideCompiled;

		public override void PreOrderVisit(Plan plan, PlanNode node)
		{
			if (node is CompiledScalarNode)
			{
				_insideCompiled++;
				return;
			}

			if (_insideCompiled > 0)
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
			if (node is CompiledScalarNode)
				_insideCompiled--;
		}
	}
}
