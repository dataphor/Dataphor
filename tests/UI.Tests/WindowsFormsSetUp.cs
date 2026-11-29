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
	/// Runs once before every fixture of this assembly, and makes an exception thrown inside a Windows Forms message
	/// handler a test failure rather than a dialog.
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
		}
	}
}
