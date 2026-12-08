/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Service.ConfigurationUtility;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The two decisions the service configuration utility makes before it has a window: what to do about the
	/// machine-wide <em>Run Configuration Utility at Startup</em> registry value, and whether starting a message loop
	/// at all would leave the user anything to look at.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The reproduction for <c>bug-config-utility-needs-elevation</c>. Started without administrative rights, the
	/// shipped program opened that registry value for <em>write</em> as the first thing it did - unconditionally, even
	/// to switch the setting off, whose registry side is the removal of a value that is usually not there at all - and
	/// the resulting SecurityException skipped the notification icon, the menu, the status timer and the window alike.
	/// What the user saw was one untitled message box, and after closing it a process with nothing visible that had to
	/// be killed by hand. The rows below that answer <c>None</c> for a setting that is off, and every row that answers
	/// <c>CannotChange</c>, are exactly the cases that threw.
	/// </para>
	/// <para>
	/// Nothing here constructs <c>ApplicationForm</c> or <c>MainForm</c>, deliberately: that would create a real
	/// notification icon and a real five-second timer, read and write real files under <c>%ProgramData%</c>, and - the
	/// decisive one - take the <em>elevated</em> branch of every decision on CI, where the hosted Windows runner is
	/// elevated. Both forms take these two answers from the classes below, which is where the branching is.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class ConfigurationUtilityStartupTest
	{
		/// <summary>A command line of the shape <c>AppAutoStartRegistration.DesiredValue</c> builds.</summary>
		private const string DesiredCommandLine = @"C:\Program Files\Alphora\Dataphor 4\bin\DAEConfigUtil.exe /s";

		/// <summary>A command line for the same program somewhere else, as an installation moved or renamed leaves behind.</summary>
		private const string SomeOtherCommandLine = @"C:\Dataphor\bin\DAEConfigUtil.exe /s";

		/// <summary>
		/// What has to happen to the Run value, over the stored setting, what the value holds, and whether this process
		/// may write it.
		/// </summary>
		/// <remarks>
		/// Two rows carry the compatibility content. A value that already reads exactly as it should is answered
		/// <c>None</c> and so is never rewritten - its name, its location and the command line it holds are a surface
		/// an installer may also own. And a setting that is off with no value present is answered <c>None</c> rather
		/// than "delete it", which is the common case and the one the shipped program threw on.
		/// </remarks>
		[TestCase(true, DesiredCommandLine, true, AppAutoStartAction.None)]
		[TestCase(true, DesiredCommandLine, false, AppAutoStartAction.None)]
		[TestCase(true, null, true, AppAutoStartAction.Register)]
		[TestCase(true, null, false, AppAutoStartAction.CannotChange)]
		[TestCase(true, SomeOtherCommandLine, true, AppAutoStartAction.Register)]
		[TestCase(true, SomeOtherCommandLine, false, AppAutoStartAction.CannotChange)]
		[TestCase(false, null, true, AppAutoStartAction.None)]
		[TestCase(false, null, false, AppAutoStartAction.None)]
		[TestCase(false, DesiredCommandLine, true, AppAutoStartAction.Unregister)]
		[TestCase(false, DesiredCommandLine, false, AppAutoStartAction.CannotChange)]
		public void TheRunValueIsReadBeforeAnythingIsWritten(bool settingIsOn, string registeredValue, bool isElevated, AppAutoStartAction expected)
		{
			Assert.That(AppAutoStartRegistration.Decide(settingIsOn, registeredValue, DesiredCommandLine, isElevated), Is.EqualTo(expected));
		}

		/// <summary>
		/// A program with neither a notification icon nor a window has nothing the user can see or reach, and must not
		/// get a message loop.
		/// </summary>
		/// <remarks>
		/// The two states come from a silent start and the <em>Show Icon in the System Tray</em> setting: the icon is
		/// visible when that setting is on, and the window is showing when the start was not silent. So the refused row
		/// is a silent start with the icon switched off - which is exactly how the run-at-startup registry value starts
		/// this program, so the shipped version left such a process running at every logon. The other three rows are
		/// every way of having something to show, and all are accepted.
		/// </remarks>
		[TestCase(false, false, false)]
		[TestCase(true, false, true)]
		[TestCase(false, true, true)]
		[TestCase(true, true, true)]
		public void AMessageLoopNeedsSomethingToShow(bool trayIconIsVisible, bool mainFormIsShowing, bool expected)
		{
			Assert.That(ApplicationForm.IsAnythingVisible(trayIconIsVisible, mainFormIsShowing), Is.EqualTo(expected));
		}
	}
}
