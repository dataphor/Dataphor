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
	/// <see cref="WindowsFormConstructionTest"/>'s subject, one assembly over, and the reproduction of plan defect K48:
	/// the shell, the script editor and the form designer each own a docked window panel, and every one of them threw
	/// through the docking library on .NET 10 until <c>ui-docking-replace</c> replaced it. The mechanics are in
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
		/// All three are the same defect at one site, the other half of plan defect K48, which
		/// <c>ui-editor-and-docking</c> owns: the form designer's tool box builds an Ascend <c>NavigationPane</c>, whose
		/// renderer reads an image resource of its own, and three of that library's image resources are BinaryFormatter
		/// payloads .NET 10 refuses to read. Nothing in the Dataphor source can fix it - the resources are inside a
		/// binary this tree does not build - and <c>FormDesigner</c>'s constructor builds the tool box, so the two
		/// designers fail with it. Measured 2026-11-29 by <c>ui-docking-replace</c>, which moved them from failing
		/// through the docking library to failing here.
		/// </remarks>
		private static readonly IDictionary<string, string> _typesWhoseConstructionStillFails =
			new Dictionary<string, string>
			{
				// FormDesigner.InitializeDocking builds the tool box, so the designer goes down with it...
				{ "Alphora.Dataphor.Dataphoria.FormDesigner.FormDesigner", AscendImageResource },
				// ...and CustomFormDesigner derives from FormDesigner.
				{ "Alphora.Dataphor.Dataphoria.FormDesigner.CustomFormDesigner", AscendImageResource },
				{ "Alphora.Dataphor.Dataphoria.FormDesigner.ToolBox.ToolBox", AscendImageResource }
			};

		private const string AscendImageResource = "BinaryFormatter serialization and deserialization are disabled";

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
