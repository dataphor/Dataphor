/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System.Threading;
using System.Windows.Forms;

using NUnit.Framework;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// Runs once before every fixture of this assembly, and settles two pieces of per-process state the fixtures here
	/// depend on: an exception thrown inside a Windows Forms message handler becomes a test failure rather than a
	/// dialog, and the screen resolution every control is built at is 96 dots per inch whatever the display is.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Windows Forms otherwise answers an exception raised inside a window procedure with a thread-exception dialog,
	/// which in a test run is a case waiting for someone to close a window nobody is looking at - and a hang costs the
	/// whole run, not one case. Any fixture here can raise one: creating a control's handle dispatches messages to it,
	/// and <c>AttachedDataViewTest</c> drains the queue outright.
	/// </para>
	/// <para>
	/// It has to be here rather than in the fixture that cares, because the mode is per-thread and
	/// <see cref="Application.SetUnhandledExceptionMode(UnhandledExceptionMode)"/> refuses to change it once any control
	/// has been created on that thread. Measured 2026-11-28: NUnit runs every <c>[Apartment(ApartmentState.STA)]</c>
	/// fixture of this assembly on one and the same thread, and this setup fixture on that thread too, before the first
	/// of them - so a fixture setting the mode itself works only while it happens to run first, and the next fixture
	/// added above it alphabetically would break it. If this call ever throws, that shared-thread arrangement has
	/// changed, which is worth a failure rather than a silent catch.
	/// </para>
	/// </remarks>
	[SetUpFixture]
	[Apartment(ApartmentState.STA)]
	public class WindowsFormsSetUp
	{
		[OneTimeSetUp]
		public void SetUpAssembly()
		{
			Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);

			// Every control built here is built at 96 dots per inch, on any display, so that a geometry assertion is a
			// statement about the code rather than about the machine running it. Without this the resolution changes
			// part way through a run: the Windows client is resolution-aware since ui-client-dpi-mode but this process
			// is not, and the first fixture to touch WPF - ClipboardActionTest, through System.Windows.Clipboard, and
			// FormDocumentNodeTreeTest through the scheduling nodes - makes the process aware as a side effect of
			// initialising WPF. Measured 2026-11-29 on a 192-dot-per-inch display: without this call, and only in a run
			// including one of those two, nine controls of the client's dialogs came out at the live font size inside
			// parents still at their 96-dot-per-inch coordinates, so WindowsFormConstructionTest's recorded geometry
			// passed alone and failed in the full run. Process awareness can only be set once and only before the first
			// window, which is what this fixture guarantees, so WPF's own later attempt is then a no-op. The assertion is on
			// the state that results rather than on the call's own answer, which is also false when the process is already
			// unaware for a reason of its own - harmless, and not worth failing a whole namespace over.
			Application.SetHighDpiMode(HighDpiMode.DpiUnaware);
			Assert.That(Application.HighDpiMode, Is.EqualTo(HighDpiMode.DpiUnaware), "this process is resolution-aware, so every geometry recorded here would be measured at the display's own scaling");
		}
	}
}
