/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System.Collections.Generic;
using System.Threading;

using NUnit.Framework;

using Alphora.Dataphor.Dataphoria;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// Constructs every control and form the development environment ships and creates its window handle.
	/// <see cref="WindowsFormConstructionTest"/>'s subject, one assembly over, and the reproduction of both halves of
	/// plan defect K48: the shell, the script editor and the form designer each own a docked window panel, and every one
	/// of them threw through the docking library on .NET 10 until <c>ui-docking-replace</c> replaced it; the two form
	/// designers and the tool box they build then threw through the palette's own control suite until
	/// <c>37-ui-toolbox-replace-ascend</c> rebuilt the palette out of a framework list. The mechanics are in
	/// <see cref="ControlConstruction"/>, shared with the other two assemblies' passes.
	/// </summary>
	/// <remarks>
	/// Most of this assembly's controls had never been constructed by anything before this pass; what it covers is
	/// whether each can be put on screen in isolation, which is where the docking failure was. It deliberately does not
	/// call <see cref="ControlConstruction.AssertEveryChildFitsWhereItIsDrawn"/>: that is geometry, these forms have
	/// never been looked at on a modern font, and the list it would record would bury the one thing this pass is about.
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class DataphoriaFormConstructionTest
	{
		/// <summary>
		/// The public concrete controls with no public parameterless constructor, recorded with their signatures rather
		/// than silently skipped so that a control losing or changing its constructor is a diff here. Each takes what it
		/// is built for: the four analyzer boxes take the plan node or cell they draw, the two drag-and-drop menus the
		/// documents being dropped and where, and the element surface the element it wraps.
		/// </summary>
		private static readonly string[] _controlsWithoutAParameterlessConstructor =
		{
			"Alphora.Dataphor.Dataphoria.Analyzer.CellDetailBox(System.String)",
			"Alphora.Dataphor.Dataphoria.Analyzer.DetailedPlanNodeBox(System.Xml.Linq.XElement)",
			"Alphora.Dataphor.Dataphoria.Analyzer.DetailsCellDesignerBox(System.Xml.Linq.XElement)",
			"Alphora.Dataphor.Dataphoria.Analyzer.SimplePlanNodeBox(Alphora.Dataphor.Dataphoria.Visual.TreeNode)",
			"Alphora.Dataphor.Dataphoria.FormDesigner.DesignerTree.DesignerTreeDropMenu(Alphora.Dataphor.Dataphoria.FormDesigner.DesignerTree.DesignerNode, Alphora.Dataphor.Dataphoria.FormDesigner.DesignerTree.DesignerNode, Alphora.Dataphor.Dataphoria.FormDesigner.DropLinePosition, Alphora.Dataphor.Dataphoria.FormDesigner.DropOperation)",
			"Alphora.Dataphor.Dataphoria.ObjectTree.Nodes.Menus.DocumentListDropMenu(Alphora.Dataphor.Dataphoria.ObjectTree.Nodes.DocumentData, Alphora.Dataphor.Dataphoria.ObjectTree.Nodes.DocumentListNode)",
			"Alphora.Dataphor.Dataphoria.ObjectTree.Nodes.Menus.DocumentListFileDropMenu(System.Array, Alphora.Dataphor.Dataphoria.ObjectTree.Nodes.DocumentListNode)",
			"Alphora.Dataphor.Dataphoria.Visual.SingleElementSurface(System.Object, Alphora.Dataphor.Dataphoria.Visual.IElementDesigner)"
		};

		/// <summary>
		/// The types this pass must not construct, each for a reason of its own rather than because it fails.
		/// </summary>
		private static readonly string[] _typesNotConstructedHere =
		{
			// The shell itself. Constructing it reads the user's settings and disposing it saves them, both under
			// %APPDATA%\Alphora\Dataphor\4.0\ - major and minor version, PathUtility.UserAppDataPath() resolving
			// VersionSpecific, unlike the client's major-specific alias folder beside it. Reading creates that folder,
			// so excluding the type is what keeps this pass out of the user's profile, where a test here must not write;
			// excluding only its Dispose would not. Constructing the shell is what the by-hand run of
			// ui-docking-replace does, and the panel it owns is the same DockPanel the two editors below carry, with the
			// same theme, so what this pass would add over them is the settings file.
			"Alphora.Dataphor.Dataphoria.Dataphoria"
		};

		/// <summary>
		/// The types whose construction still fails, each against a substring its failure must carry. Held to failing
		/// rather than skipped: one that starts constructing fails this run as loudly as a new failure does, and
		/// matching the text means a type failing for a different reason is a diff rather than a pass.
		/// </summary>
		/// <remarks>
		/// Empty since <c>37-ui-toolbox-replace-ascend</c>, which closed plan defect K48: every public concrete control
		/// of this assembly now constructs and creates its window handle. It held three entries until then - the form
		/// designer, the custom form designer that derives from it, and the tool box the designer's constructor builds -
		/// all three the same defect at one site, where the tool box built its palette out of a third-party
		/// <c>NavigationPane</c> whose renderer read one of that library's own images, stored as a BinaryFormatter
		/// payload .NET 9 and later refuse to read. The palette is a grouped
		/// <see cref="System.Windows.Forms.ListView"/> of this assembly's own now and the three binaries are out of the
		/// tree. The dictionary stays because it is how this pass records a type
		/// that cannot be put on screen: held to failing with the text its failure carries, so that it beginning to
		/// construct again is a diff here rather than a silent pass.
		/// </remarks>
		private static readonly IDictionary<string, string> _typesWhoseConstructionStillFails =
			new Dictionary<string, string>();

		[Test]
		public void EveryControlConstructsAndCreatesItsHandle()
		{
			ControlConstruction.AssertEveryControlConstructsAndCreatesItsHandle
			(
				typeof(BaseTree).Assembly,
				_controlsWithoutAParameterlessConstructor,
				_typesNotConstructedHere,
				_typesWhoseConstructionStillFails
			);
		}
	}
}
