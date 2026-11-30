/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Linq;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client.Controls;
using Alphora.Dataphor.Dataphoria.Analyzer;
using Alphora.Dataphor.Dataphoria.Visual;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// Where the query analyzer's plan surface puts a node box, given the row height and indentation it is working in.
	/// </summary>
	/// <remarks>
	/// <para>
	/// This is the one subsystem of either Windows program that computes its own coordinates instead of letting a layout
	/// engine do it, so it is the one place where "the display's resolution" is arithmetic that can be got wrong rather
	/// than a property somebody forgot to set. <see cref="TreeSurface"/> reads its row height and its indentation three
	/// times each - to place a node's box, to paint the lines leading to that box, and to decide how far one keyboard or
	/// scroll-bar step moves - so the thing worth pinning is that a box lands exactly where that arithmetic says, and
	/// not at a raw design dot count.
	/// </para>
	/// <para>
	/// The surface's two settable sizes hold <em>device</em> dots, defaulted from a design dot count through
	/// <see cref="DisplayScale"/>, so this case assigns them what they would hold on a 200 % display -
	/// <c>DisplayScale.Dots(design, 2.0)</c> - and asserts the geometry that follows. That overload is how the rule is
	/// exercised at all in this assembly, which <c>WindowsFormsSetUp</c> pins resolution-unaware at 96 dots per inch on
	/// purpose: there the one-argument conversion is the identity in every number.
	/// </para>
	/// <para>
	/// The gutters between the boxes and a box's own width are not settable and are converted once for the process, so
	/// they are their design values here however this case drives the other two. That split is deliberate rather than an
	/// oversight in the case: what it can show is that the surface's geometry is a function of the numbers it is given
	/// (a half-converted surface would put a box at a design dot offset while scrolling it by a device dot one), and
	/// what it cannot show is a whole surface at 192 dots per inch - that was measured by hand, and the numbers are in
	/// the ticket and on docs/architecture/high-resolution-dataphoria.md.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class PlanSurfaceGeometryTest
	{
		/// <summary> A plan of one chain, so that each node is one level deeper and one row further down than the last. </summary>
		private const string PlanXml =
			"<Plan><Cursor Description=\"Cursor\"><Order Description=\"Order\">" +
			"<BaseTableVar Description=\"BaseTableVar\" DeviceSupported=\"true\" /></Order></Cursor></Plan>";

		private static readonly string[] _nodeOrder = { "Plan", "Cursor", "Order", "BaseTableVar" };

		[Test]
		public void ANodeBoxLandsWhereTheConvertedArithmeticPutsIt()
		{
			// What the two properties hold on a 200 % display, which is what makes this case say something that the
			// process's own resolution cannot.
			int rowHeight = DisplayScale.Dots(TreeSurface.DefaultRowHeight, 2.0);
			int indent = DisplayScale.Dots(TreeSurface.DefaultIndent, 2.0);
			Assert.That(rowHeight, Is.EqualTo(80), "the row height a 200 % display gives");
			Assert.That(indent, Is.EqualTo(80), "the indentation a 200 % display gives");

			int gutterWidth = DisplayScale.Dots(TreeSurface.GutterWidth);
			int gutterHeight = DisplayScale.Dots(TreeSurface.GutterHeight);
			int nodeWidth = DisplayScale.Dots(TreeSurface.NodeWidth);

			using (Form host = new Form())
			using (PlanTree tree = new PlanTree())
			{
				// Tall enough that every row of the plan is visible at the row height above: the surface only creates a
				// box for a row it would draw.
				host.Size = new Size(900, 600);
				tree.RowHeight = rowHeight;
				tree.Indent = indent;
				host.Controls.Add(tree);
				host.CreateControl();

				tree.Set(XDocument.Parse(PlanXml).Root);
				tree.Nodes[0].Expand(true);
				tree.PerformLayout();

				IDictionary<string, SimplePlanNodeBox> boxes = new Dictionary<string, SimplePlanNodeBox>();
				foreach (Control child in tree.Controls)
					if (child is SimplePlanNodeBox box)
						boxes.Add(box.Text, box);
				Assert.That(boxes.Keys, Is.EquivalentTo(_nodeOrder), "one box per node of the plan");

				for (int row = 0; row < _nodeOrder.Length; row++)
				{
					SimplePlanNodeBox box = boxes[_nodeOrder[row]];
					// Each node of this plan is the only child of the one above it, so its level is its row.
					Assert.That
					(
						box.Bounds,
						Is.EqualTo
						(
							new Rectangle
							(
								(row * indent) + (gutterWidth / 2),
								(row * rowHeight) + (gutterHeight / 2),
								nodeWidth,
								rowHeight - gutterHeight
							)
						),
						"the box for " + _nodeOrder[row]
					);
				}
			}
		}
	}
}
