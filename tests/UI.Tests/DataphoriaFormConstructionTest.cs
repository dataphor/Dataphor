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
	/// whether each can be put on screen in isolation, which is where the docking failure was. It also calls
	/// <see cref="ControlConstruction.AssertEveryChildFitsWhereItIsDrawn"/>, which records this assembly's geometry at
	/// 96 dots per inch: three entries, all of them an artefact of constructing a form designer through the one
	/// constructor this pass can reach. It is what the high-resolution work is diffed against, and it has already earned
	/// that: <c>ui-dataphoria-dpi-mode</c> made this program draw at the display's real resolution, and these lists are
	/// how "nothing moved at the ordinary display scaling" was checked rather than asserted - the one caption that was
	/// recorded as clipped came right with the scaling baseline that ticket gave the About box, and nothing else moved.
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
		/// The types neither pass in this fixture may construct, each for a reason of its own rather than because it
		/// fails. Both cases below pass this array, so the two can never disagree about which types are held back.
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

		/// <summary>
		/// The children that fall outside the parent drawing them, recorded rather than tolerated. Measured 2026-11-30
		/// at 96 dots per inch; all three are the same artefact at one site rather than anything a user sees.
		/// </summary>
		/// <remarks>
		/// <para>
		/// <see cref="Alphora.Dataphor.Dataphoria.FormDesigner.CustomFormDesigner"/> has two constructors, and the
		/// parameterless one - commented "dummy constructor for MDI menu merging?" since 2008, and the only one this
		/// pass can reach - runs the base designer's generated layout, which sizes the window 818 by 637, and then its
		/// own, four lines long, which sets Size back to 300 by 300. The menu strip and the tool strip are then outside
		/// the 284-by-261 client area that leaves, and the form panel that area leaves room for is 284 by 39, which is
		/// less than the 17-by-80 a vertical scroll bar is by default. The constructor the program actually uses is
		/// <c>CustomFormDesigner(IDataphoria, string)</c>, and nothing reachable from it is laid out this way.
		/// </para>
		/// <para>
		/// This list is also the guard on one line of <see cref="Alphora.Dataphor.Dataphoria.FormDesigner.FormPanel"/>:
		/// its two scroll bars are constructed hidden, because a docked control that is not visible is not laid out
		/// again, so bars that were visible for one layout kept the bounds that layout gave them for good. Verified
		/// 2026-11-30 by taking the two lines out: this case then reports both of the form designer's bars and the
		/// custom designer's horizontal one as well, all three from a layout at nothing by nothing.
		/// </para>
		/// </remarks>
		private static readonly string[] _childrenOutsideTheirParent =
		{
			"CustomFormDesigner.FMenuStrip",
			"CustomFormDesigner.FToolStrip",
			"CustomFormDesigner.VScrollBar"
		};

		/// <summary>
		/// The fixed-size captions too narrow for their own text, recorded rather than tolerated or widened. Empty, and
		/// asserted both ways so that one appearing is a diff. Measured 2026-11-30 at 96 dots per inch.
		/// </summary>
		/// <remarks>
		/// It held one entry, <c>AboutForm.FLabel1</c>: coordinates drawn for 8-point MS Sans Serif, drawn ever since in
		/// 9-point Segoe UI, so that caption wrapped to one line more than it had room for - the same cosmetic defect the
		/// Windows client has in three places, where <c>bug-dialog-captions-drawn-for-the-old-font</c> owns it.
		/// <c>ui-dataphoria-dpi-mode</c> cleared it by giving the About box the 6-by-13 font baseline its twelve siblings
		/// already carried, which is the compensation for exactly that font change: measured, the window grows from 354
		/// by 471 to 413 by 543 at 96 dots per inch and the label from 336 to 392 wide, which is enough for its text.
		/// Nothing was widened by hand, and this list is what showed the baseline did the work.
		/// </remarks>
		private static readonly string[] _captionsNarrowerThanTheirText = new string[0];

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

		[Test]
		public void EveryChildFitsWhereItIsDrawn()
		{
			ControlConstruction.AssertEveryChildFitsWhereItIsDrawn
			(
				typeof(BaseTree).Assembly,
				_childrenOutsideTheirParent,
				_captionsNarrowerThanTheirText,
				_typesNotConstructedHere
			);
		}
	}
}
