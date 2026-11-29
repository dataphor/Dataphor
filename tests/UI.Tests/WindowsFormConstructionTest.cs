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

		[Test]
		public void EveryControlConstructsAndCreatesItsHandle()
		{
			ControlConstruction.AssertEveryControlConstructsAndCreatesItsHandle(typeof(Session).Assembly, _controlsWithoutAParameterlessConstructor);
		}
	}
}
