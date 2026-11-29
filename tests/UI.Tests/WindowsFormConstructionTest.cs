/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System.Threading;

using NUnit.Framework;

using Alphora.Dataphor.Frontend.Client.Windows;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// Constructs every control and form the Windows client ships and creates its window handle.
	/// <see cref="ControlConstructionTest"/>'s subject, one assembly over: on .NET 10 a control can compile and then fail
	/// at run time, so this is the pass that asks whether the client's screens can be put on screen at all rather than
	/// only whether they build. The mechanics are in <see cref="ControlConstruction"/>, shared between the two.
	/// </summary>
	/// <remarks>
	/// Four of these matter more than the rest, because they are the surface every other failure is seen through:
	/// <see cref="ErrorListView"/>, <see cref="ExceptionForm"/>, <see cref="ErrorListForm"/> and <see cref="BaseForm"/>.
	/// A broken error dialog hides every defect the rest of the Windows client work is trying to find, and the tray
	/// configuration utility reaches the same path.
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class WindowsFormConstructionTest
	{
		/// <summary>
		/// The public concrete controls with no public parameterless constructor, recorded with their signatures rather
		/// than silently skipped so that a control losing or changing its constructor is a diff here. Both are forms
		/// that take what they are opened for.
		/// </summary>
		private static readonly string[] _controlsWithoutAParameterlessConstructor =
		{
			"Alphora.Dataphor.Frontend.Client.Windows.FindReplaceForm(Alphora.Dataphor.Frontend.Client.Windows.FindAction)",
			"Alphora.Dataphor.Frontend.Client.Windows.StatusForm(System.String)"
		};

		/// <summary>
		/// The children that fall outside the parent drawing them, recorded rather than tolerated. Measured 2026-11-29
		/// at 96 dots per inch, and each predates the scaling baselines <c>ui-client-dpi-mode</c> gave these dialogs.
		/// </summary>
		private static readonly string[] _childrenOutsideTheirParent =
		{
			// The content panel of a form nothing ever shows. EditAliasForm's constructor shrinks ClientSize to hide the
			// session-information grid, and the panel, docked Fill, is only re-docked by the first layout of a visible
			// form - so here it keeps the 325x625 it was built with inside a 325x503 client area. An artefact of this
			// pass rather than a defect: shown, the panel docks to the client area at every resolution.
			"EditAliasForm.FContentPanel"
		};

		/// <summary>
		/// The fixed-size captions too narrow for their own text, recorded rather than tolerated or widened. Measured
		/// 2026-11-29 at 96 dots per inch, and each predates the scaling baselines <c>ui-client-dpi-mode</c> gave these
		/// dialogs: all three are coordinates drawn for 8-point MS Sans Serif and drawn ever since in 9-point Segoe UI,
		/// so each wraps to one line more than it has room for. They are cosmetic defects of their own, which
		/// <c>bug-dialog-captions-drawn-for-the-old-font</c> owns; widening a control to shorten this list would hide
		/// the defect rather than fix it. Two of the three are short by only 3 and 2 pixels, so a machine whose Segoe UI
		/// metrics differ by one would fail this list from the other side - which is the intended outcome, this being the
		/// record of what these dialogs measure rather than a tolerance.
		/// </summary>
		private static readonly string[] _captionsNarrowerThanTheirText =
		{
			// 276x57, and its five wrapped lines need 75: the last line and a half of the host-and-instance paragraph.
			"EditAliasForm.label6",
			// 276x57 against 60 needed - the last line of the endpoint-configuration paragraph is cut by 3 pixels.
			"EditAliasForm.label12",
			// 278x28 against 30 needed - the second line of the in-process heading is cut by 2 pixels.
			"EditAliasForm.label10"
		};

		[Test]
		public void EveryControlConstructsAndCreatesItsHandle()
		{
			ControlConstruction.AssertEveryControlConstructsAndCreatesItsHandle(typeof(Session).Assembly, _controlsWithoutAParameterlessConstructor);
		}

		[Test]
		public void EveryChildFitsWhereItIsDrawn()
		{
			ControlConstruction.AssertEveryChildFitsWhereItIsDrawn(typeof(Session).Assembly, _childrenOutsideTheirParent, _captionsNarrowerThanTheirText);
		}
	}
}
