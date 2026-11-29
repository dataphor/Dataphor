/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client;
using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The shipped Windows client running as a separate program against a server of the test's own, driven through
	/// Microsoft UI Automation: what a smoke test needs to find out that the client still starts and still puts a form
	/// on screen.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Three things make it startable without a person. The client is given <c>-alias</c> and <c>-application</c>, with
	/// which <c>Start.Main</c> goes straight to the application's own form and opens neither the connect form nor the
	/// application list. Its alias list is a single file in a folder of this fixture's own, which the client finds
	/// through <c>DATAPHOR_ALIAS_DIRECTORY</c> (see <see cref="AliasManager.AliasDirectory"/>) instead of resolving
	/// %ProgramData% and the user's own folder - the machine state that made the deleted client test project unrunnable.
	/// And it is started out of a copy of the runtime layout's <c>bin</c>, with its temporary folder and its instance
	/// folder under this fixture's root as well, so that nothing it writes lands in the build's output or on the machine.
	/// </para>
	/// <para>
	/// Every wait here is bounded and the process is killed in teardown whether a case passed or not. A client waiting
	/// on a modal dialog nobody will close is the normal failure mode of a user-interface test, and in a continuous
	/// integration job it is a run that hangs until the job times out rather than a case that fails.
	/// </para>
	/// <para>
	/// UI Automation rather than synthetic input, and in particular rather than a click: <c>ui-windows-client-runs</c>
	/// measured (2026-11-29) that neither <c>mouse_event</c> nor <c>SendInput</c> produced a single click against this
	/// client on that machine, while keyboard input arrived normally. An <see cref="InvokePattern"/> reaches a control
	/// through the accessibility bridge and the control's own handler, so it needs none of the operating system's input
	/// plumbing; <see cref="Invoke"/> says so where it is used.
	/// </para>
	/// </remarks>
	public sealed class WindowsClientProcess : IDisposable
	{
		/// <summary>The client program's own name in the runtime layout's bin folder.</summary>
		private const string ClientProgramName = "WindowsClient.exe";

		/// <summary>The folder of the runtime layout the client program and its dependencies are in.</summary>
		private const string LayoutBinFolderName = "bin";

		/// <summary>The copy of that folder this class starts the client out of.</summary>
		private const string ClientFolderName = "ClientBin";

		/// <summary>The client's command line; src/windows/WindowsClient/Start.cs declares the same two as constants.</summary>
		private const string AliasOption = "-alias";
		private const string ApplicationOption = "-application";

		/// <summary>How long the client is given to show the window a case is waiting for.</summary>
		/// <remarks>
		/// Generous: a start is a process start, a channel open, an application look-up, a form derivation and a form
		/// built from the document. It only bounds how long a client that will never show that window is waited on.
		/// </remarks>
		public const int WindowTimeoutMilliseconds = 120000;

		/// <summary>How long a control is given to appear inside a window that is already up.</summary>
		/// <remarks>
		/// Far shorter than the wait for the window itself: by the time a form's own window exists the rest of it is
		/// being built from a document the client already has, so a control that is not there in half a minute is not
		/// coming. It only bounds how long a case that is looking for the wrong name waits before it says so.
		/// </remarks>
		public const int ElementTimeoutMilliseconds = 30000;

		/// <summary>How often a wait looks for what it is waiting for.</summary>
		private const int PollMilliseconds = 100;

		/// <summary>How long a killed client is given to go.</summary>
		private const int KillTimeoutMilliseconds = 15000;

		/// <summary>The text of the button that expands the exception dialog, by which that dialog is recognized.</summary>
		/// <remarks>
		/// Recognized by its Details button rather than by its title, because <c>ExceptionForm</c> titles itself after the
		/// exception's own type (<c>Alphora.Dataphor.Frontend.Client.ClientException</c>, say) and falls back to its
		/// <c>ExceptionTitle</c> resource only for a null exception - so there is no one title to look for. The button's
		/// text toggles between "&amp;Details &gt;&gt;" and "&lt;&lt; Details", so only this word of it is matched.
		/// </remarks>
		private const string DetailsButtonTextPart = "Details";

		/// <param name="aliasName">The alias the private list names, which is also the instance the client connects to.</param>
		public WindowsClientProcess(string rootDirectory, string aliasName, string applicationID)
		{
			_clientDirectory = Path.Combine(rootDirectory, ClientFolderName);
			_aliasName = aliasName;
			_applicationID = applicationID;

			// Out of a copy, never the layout itself: the client writes a downloaded help file and an application's
			// downloaded assemblies into its own folder, and tools/layout/Layout.csproj mirrors that folder - it deletes
			// what it did not put there - so writing into it makes a build's output depend on whether a test has run.
			// NOTE: about 67 MB per instance of this class (89 files, measured in Debug), copied in the fixture's one-time
			// setup and removed in its teardown, which is a second or two either way. If a second fixture ever starts a
			// client, share one copy between them rather than taking two.
			TestFixtureEnvironment.CopyDirectory(Path.Combine(TestFixtureEnvironment.LayoutDirectory, LayoutBinFolderName), _clientDirectory);

			_temporaryDirectory = Path.Combine(rootDirectory, "ClientTemp");
			Directory.CreateDirectory(_temporaryDirectory);
			_instanceDirectory = Path.Combine(rootDirectory, "ClientInstances");
			Directory.CreateDirectory(_instanceDirectory);
			_aliasDirectory = Path.Combine(rootDirectory, "ClientAliases");
			Directory.CreateDirectory(_aliasDirectory);
		}

		private readonly string _clientDirectory;
		private readonly string _temporaryDirectory;
		private readonly string _instanceDirectory;

		/// <summary>The folder holding the one alias file the client reads; <c>DATAPHOR_ALIAS_DIRECTORY</c> names it.</summary>
		private readonly string _aliasDirectory;

		private readonly string _aliasName;
		private readonly string _applicationID;

		private Process _process;

		/// <summary>Whether the client is still running.</summary>
		public bool IsRunning
		{
			get
			{
				Process process = _process;
				if (process == null)
					return false;
				try
				{
					return !process.HasExited;
				}
				catch (InvalidOperationException)
				{
					return false;
				}
			}
		}

		/// <summary>
		/// Writes the client's whole alias list: one connection alias, carrying the host, instance and port of the server
		/// the test started, so that nothing has to be discovered through a listener.
		/// </summary>
		/// <remarks>
		/// A plain file write, through the same serializer the client reads the file with, rather than
		/// AliasManager.SaveConfiguration - which would write wherever *this* process resolves its alias directory to, and
		/// would leave the static alias list of the test host changed for every fixture after this one.
		/// OutOfProcessInstance.WriteInstanceList is the same decision for the instance list.
		/// </remarks>
		public void WriteAliasList(HostedInstance instance)
		{
			ConnectionAlias alias = new ConnectionAlias();
			alias.Name = _aliasName;
			alias.InstanceName = instance.InstanceName;
			alias.HostName = HostedInstance.LoopbackAddress;
			// Given, so that the client builds the service URI from it rather than asking a listener where the instance
			// is; this instance serves no listener.
			alias.OverridePortNumber = instance.PortNumber;
			// The engine's built-in administrative user with an empty password, which is what every test connects as and
			// what SessionInfo already defaults to. Set all the same, because the user is the one thing about this file a
			// reader will look for; no password is written, an empty one being the default.
			alias.SessionInfo.UserID = "Admin";

			AliasConfiguration configuration = new AliasConfiguration();
			configuration.Aliases.Add(alias);
			configuration.DefaultAliasName = _aliasName;
			configuration.Save(Path.Combine(_aliasDirectory, AliasManager.AliasConfigurationFileName));
		}

		/// <summary>Starts the client on the application this object was built for.</summary>
		public void Start()
		{
			string program = Path.Combine(_clientDirectory, ClientProgramName);
			if (!File.Exists(program))
				throw new InvalidOperationException(String.Format("The client program is missing: \"{0}\" does not exist. Build the runtime layout - dotnet build Dataphor.slnx, with the same -c configuration.", program));

			ProcessStartInfo startInfo = new ProcessStartInfo(program);
			startInfo.ArgumentList.Add(AliasOption);
			startInfo.ArgumentList.Add(_aliasName);
			startInfo.ArgumentList.Add(ApplicationOption);
			startInfo.ArgumentList.Add(_applicationID);

			// The client's whole view of where its configuration and its scratch files live. Its environment is otherwise
			// this process's, so a developer who has one of these set for their own use has it overwritten here, which is
			// what we want.
			startInfo.Environment[AliasManager.AliasDirectoryVariableName] = _aliasDirectory;
			// Not read by a connection alias, which carries everything the client needs - set so that a client that does
			// resolve an instance for any reason still reads a list of this fixture's own rather than the machine's.
			startInfo.Environment["DATAPHOR_INSTANCE_DIRECTORY"] = _instanceDirectory;
			// The client caches an application's documents under %TEMP%\Dataphor\WindowsClientCache, which is the one
			// thing it writes outside its own folder; pointing its temporary folder here keeps that inside the run.
			startInfo.Environment["TEMP"] = _temporaryDirectory;
			startInfo.Environment["TMP"] = _temporaryDirectory;

			startInfo.WorkingDirectory = _clientDirectory;
			startInfo.UseShellExecute = false;

			_process = Process.Start(startInfo);
		}

		/// <summary>Kills the client and anything it started, and waits for it to go; does nothing the second time.</summary>
		/// <remarks>
		/// Killed rather than asked to close: this program has no stop path that does not go through a window, and a
		/// window is exactly what a failing case cannot be sure of. Teardown must leave no client behind on any path.
		/// </remarks>
		// NOTE: a test host that dies without running its teardown leaves this client running, where the out-of-process
		// server fixture's child also stops when its standard input reaches end of file. The client reads no input, so
		// giving it the same property means a Windows job object with kill-on-close - worth doing if a leaked client is
		// ever actually seen, and not before: a continuous-integration job kills its whole process tree, and on a
		// developer's machine the leak is a visible window.
		public void Kill()
		{
			Process process = _process;
			if (process == null)
				return;
			_process = null;

			using (process)
			{
				try
				{
					process.Kill(entireProcessTree: true);
				}
				// It had already gone, so there is nothing left to kill.
				catch (InvalidOperationException) { }

				process.WaitForExit(KillTimeoutMilliseconds);
			}
		}

		/// <summary>Kills the client and removes the copy of the layout it was started out of.</summary>
		/// <remarks>
		/// The copy is about seventy megabytes, and it is removable where the server's own library copy is not: nothing in
		/// this process ever loaded an assembly out of it. Only after the kill - a folder a running program has files open
		/// in cannot be removed - and through TryDeleteDirectory, so that DATAPHOR_TEST_LOGGING=1 keeps it with the rest
		/// of the run.
		/// </remarks>
		public void Dispose()
		{
			try
			{
				Kill();
			}
			finally
			{
				TestFixtureEnvironment.TryDeleteDirectory(_clientDirectory);
			}
		}

		#region Driving it

		/// <summary>Every window of this client: the ones on the desktop, and the ones they own.</summary>
		/// <remarks>
		/// <para>
		/// Both, because a form the client opens from another form is an <em>owned</em> window of it, and automation puts
		/// an owned window under its owner rather than under the desktop: measured, the derived edit form that the browse
		/// form's Edit trigger opens is a child of the browse form's own element, so a case looking only at the desktop's
		/// children never finds it.
		/// </para>
		/// <para>
		/// Filtered by process id rather than by window title: the title is what a case is usually asserting, and a
		/// window belonging to another program that happens to share a title would make a case pass for the wrong reason.
		/// </para>
		/// </remarks>
		public List<AutomationElement> Windows()
		{
			List<AutomationElement> result = new List<AutomationElement>();
			Process process = _process;
			if (process == null)
				return result;

			AutomationElementCollection windows =
				AutomationElement.RootElement.FindAll
				(
					TreeScope.Children,
					new PropertyCondition(AutomationElement.ProcessIdProperty, process.Id)
				);
			foreach (AutomationElement window in windows)
			{
				result.Add(window);
				try
				{
					// Scoped to this window rather than walking the desktop for every window of the process: a
					// descendant search from the root element is a walk of every window on the machine.
					AutomationElementCollection owned = window.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window));
					foreach (AutomationElement child in owned)
						result.Add(child);
				}
				// It closed between the two searches, which for a wait is "not there any more".
				catch (ElementNotAvailableException) { }
			}
			return result;
		}

		/// <summary>
		/// Waits for one of this client's windows whose title holds <paramref name="titlePart"/>, and fails the case
		/// rather than waiting out the timeout if the client's error dialog appears or the client exits.
		/// </summary>
		/// <remarks>
		/// The error dialog is treated as a failure of its own because it is the most common real failure and it already
		/// carries the diagnosis: <c>Session.HandleException</c> puts the message and the server-side stack in it, and a
		/// case that only timed out would report "no window" and throw that away.
		/// </remarks>
		public AutomationElement WaitForWindow(string titlePart)
		{
			for (int waited = 0; waited < WindowTimeoutMilliseconds; waited += PollMilliseconds)
			{
				foreach (AutomationElement window in Windows())
				{
					if (NameOf(window).Contains(titlePart, StringComparison.OrdinalIgnoreCase))
						return window;
					if (IsTheExceptionDialog(window))
						throw new AssertionException(Diagnostic(String.Format("The client raised its exception dialog instead of showing a window titled \"{0}\". The dialog says:{1}{2}", titlePart, Environment.NewLine, TextOf(window))));
				}

				if (!IsRunning)
					throw new AssertionException(Diagnostic(String.Format("The client exited before showing a window titled \"{0}\".", titlePart)));

				Pump();
				Thread.Sleep(PollMilliseconds);
			}

			throw new AssertionException(Diagnostic(String.Format("No window titled \"{0}\" appeared within {1} seconds.", titlePart, WindowTimeoutMilliseconds / 1000)));
		}

		/// <summary>Waits for a window to go away - closed by the case, or by the client finishing with it.</summary>
		/// <remarks>
		/// A client that exited has closed the window too, and is reported as a failure rather than as a close: every
		/// case here waits for one of this client's windows to go while the client itself carries on, so an exit is the
		/// diagnosis, and a case that took it for a close would go on to fail on whatever it asserted next instead.
		/// </remarks>
		public void WaitForWindowToClose(string titlePart)
		{
			for (int waited = 0; waited < WindowTimeoutMilliseconds; waited += PollMilliseconds)
			{
				if (!IsRunning)
					throw new AssertionException(Diagnostic(String.Format("The client exited while this case was waiting for the window titled \"{0}\" to close.", titlePart)));

				bool found = false;
				foreach (AutomationElement window in Windows())
					if (NameOf(window).Contains(titlePart, StringComparison.OrdinalIgnoreCase))
						found = true;
				if (!found)
					return;

				Pump();
				Thread.Sleep(PollMilliseconds);
			}

			throw new AssertionException(Diagnostic(String.Format("The window titled \"{0}\" was still open {1} seconds later.", titlePart, WindowTimeoutMilliseconds / 1000)));
		}

		/// <summary>The first descendant of <paramref name="root"/> of the given control type whose name is <paramref name="name"/>.</summary>
		/// <remarks>
		/// Waited for rather than looked for once: a form is built element by element as its node tree activates, so a
		/// control can be missing for a moment after its window exists.
		/// </remarks>
		public AutomationElement WaitForElement(AutomationElement root, ControlType controlType, string name)
		{
			for (int waited = 0; waited < ElementTimeoutMilliseconds; waited += PollMilliseconds)
			{
				AutomationElement result = FindElement(root, controlType, name);
				if (result != null)
					return result;

				if (!IsRunning)
					throw new AssertionException(Diagnostic(String.Format("The client exited while this case was looking for the {0} named \"{1}\".", controlType.ProgrammaticName, name)));

				Pump();
				Thread.Sleep(PollMilliseconds);
			}

			throw new AssertionException(Diagnostic(String.Format("No {0} named \"{1}\" appeared within {2} seconds.", controlType.ProgrammaticName, name, ElementTimeoutMilliseconds / 1000), root));
		}

		/// <summary>The first descendant of <paramref name="root"/> of the given control type whose name is <paramref name="name"/>, or null.</summary>
		public static AutomationElement FindElement(AutomationElement root, ControlType controlType, string name)
		{
			try
			{
				return
					root.FindFirst
					(
						TreeScope.Descendants,
						new AndCondition
						(
							new PropertyCondition(AutomationElement.ControlTypeProperty, controlType),
							new PropertyCondition(AutomationElement.NameProperty, name)
						)
					);
			}
			// The window went away between the case's last look and this one, which for a wait is "not there yet".
			catch (ElementNotAvailableException)
			{
				return null;
			}
		}

		/// <summary>
		/// Runs an element's default action through its invoke pattern - the control's own handler, reached through the
		/// accessibility bridge rather than through a synthetic click.
		/// </summary>
		/// <remarks>
		/// Deliberately not a click: no synthetic mouse input reached this client on the machine
		/// <c>ui-windows-client-runs</c> measured on, from a resolution-aware process or an unaware one, and why was not
		/// diagnosed. An invoke does not go through the operating system's input plumbing at all, so it is not exposed to
		/// whatever that was; the price is that it proves the control's handler runs, not that a mouse can reach it.
		/// </remarks>
		public void Invoke(AutomationElement element)
		{
			object pattern;
			if (!element.TryGetCurrentPattern(InvokePattern.Pattern, out pattern))
				throw new AssertionException(Diagnostic(String.Format("The element named \"{0}\" has no invoke pattern, so this case cannot run it.", NameOf(element))));
			((InvokePattern)pattern).Invoke();
		}

		/// <summary>Sets an element's value through its value pattern, which is how a text box is typed into from outside.</summary>
		public void SetValue(AutomationElement element, string value)
		{
			object pattern;
			if (!element.TryGetCurrentPattern(ValuePattern.Pattern, out pattern))
				throw new AssertionException(Diagnostic(String.Format("The element named \"{0}\" has no value pattern, so this case cannot type into it.", NameOf(element))));
			((ValuePattern)pattern).SetValue(value);
		}

		/// <summary>
		/// Whether this window is the dialog <c>Session.HandleException</c> shows - which is a first-class failure for
		/// every case here, and the most common real one.
		/// </summary>
		/// <remarks>
		/// Treated as a failure of its own rather than waited out because it already carries the diagnosis: the dialog
		/// holds the message and the server-side stack, and a case that only timed out would report "no window" and throw
		/// that away.
		/// </remarks>
		public static bool IsTheExceptionDialog(AutomationElement window)
		{
			try
			{
				AutomationElementCollection buttons = window.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
				foreach (AutomationElement button in buttons)
					if (NameOf(button).Contains(DetailsButtonTextPart, StringComparison.Ordinal))
						return true;
				return false;
			}
			catch (ElementNotAvailableException)
			{
				return false;
			}
		}

		/// <summary>Everything the text boxes of a window hold, which for the exception dialog is the whole diagnosis.</summary>
		public static string TextOf(AutomationElement window)
		{
			StringBuilder result = new StringBuilder();
			try
			{
				AutomationElementCollection boxes = window.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
				foreach (AutomationElement box in boxes)
					result.AppendLine(ValueOf(box));
			}
			catch (ElementNotAvailableException)
			{
				result.AppendLine("<the window went away while it was being read>");
			}
			return result.ToString();
		}

		/// <summary>What an element's value pattern holds, or the empty string where it has none.</summary>
		public static string ValueOf(AutomationElement element)
		{
			try
			{
				object pattern;
				if (element.TryGetCurrentPattern(ValuePattern.Pattern, out pattern))
					return ((ValuePattern)pattern).Current.Value ?? String.Empty;
				return String.Empty;
			}
			catch (ElementNotAvailableException)
			{
				return "<the element went away>";
			}
		}

		/// <summary>An element's name, or a note of why it could not be read.</summary>
		/// <remarks>Reading any property of a window that has just closed throws, and a wait looking at every window must not.</remarks>
		public static string NameOf(AutomationElement element)
		{
			try
			{
				return element.Current.Name ?? String.Empty;
			}
			catch (ElementNotAvailableException)
			{
				return "<the element went away>";
			}
		}

		/// <summary>Lets this process's message queue drain between polls, so that an STA wait is not a blocked apartment.</summary>
		private static void Pump()
		{
			Application.DoEvents();
		}

		#endregion

		#region What a person needs to see when a case fails

		/// <summary>
		/// Everything there is to say about the client, for the message of a failing assertion: the problem, what became
		/// of the process, the text of its error dialog if that is what is up, and its whole automation tree.
		/// </summary>
		/// <remarks>
		/// A user-interface failure with no artefact is unfixable from a continuous-integration log, and the log is all a
		/// job leaves behind. A screenshot goes with it, through <see cref="AttachAScreenshot"/>.
		/// </remarks>
		public string Diagnostic(string problem)
		{
			return Diagnostic(problem, null);
		}

		/// <param name="element">The element whose tree is worth printing, or null for every window of the client.</param>
		public string Diagnostic(string problem, AutomationElement element)
		{
			StringBuilder result = new StringBuilder();
			result.AppendLine(problem);
			result.AppendFormat("The client process ({0}) {1}.", Path.Combine(_clientDirectory, ClientProgramName), IsRunning ? "is still running" : "is no longer running");
			result.AppendLine();

			AttachAScreenshot();

			foreach (AutomationElement window in Windows())
				if (IsTheExceptionDialog(window))
				{
					result.AppendFormat("Its exception dialog \"{0}\" is up, and says:", NameOf(window));
					result.AppendLine();
					result.AppendLine(TextOf(window));
				}

			result.AppendLine("Its automation tree:");
			if (element != null)
				AppendTree(result, element, 1);
			else
				foreach (AutomationElement window in Windows())
					AppendTree(result, window, 1);

			return result.ToString();
		}

		/// <summary>Appends one line per element of the subtree, naming its control type, its name and whether it is off screen.</summary>
		/// <remarks>
		/// Depth-limited, because a form's tree is large and what a reader needs is which windows and which controls are
		/// there rather than every cell of a grid.
		/// </remarks>
		private static void AppendTree(StringBuilder result, AutomationElement element, int depth)
		{
			const int MaximumDepth = 6;
			try
			{
				string value = ValueOf(element);
				result.AppendFormat
				(
					"{0}{1} \"{2}\"{3}{4}",
					new String(' ', depth * 2),
					element.Current.ControlType.ProgrammaticName,
					element.Current.Name,
					value.Length > 0 ? " = \"" + value + "\"" : String.Empty,
					element.Current.IsOffscreen ? " (off screen)" : String.Empty
				);
				result.AppendLine();

				if (depth >= MaximumDepth)
					return;

				AutomationElementCollection children = element.FindAll(TreeScope.Children, Condition.TrueCondition);
				foreach (AutomationElement child in children)
					AppendTree(result, child, depth + 1);
			}
			catch (ElementNotAvailableException)
			{
				result.AppendLine("  <the element went away while it was being read>");
			}
		}

		/// <summary>
		/// Saves a picture of the whole desktop and attaches it to the running test, so that a continuous-integration run
		/// leaves behind what a person would have looked at.
		/// </summary>
		/// <remarks>
		/// Best effort and never the reason a case fails: a session with no desktop cannot be photographed, and the case
		/// that is failing has something better to say than that.
		/// </remarks>
		public void AttachAScreenshot()
		{
			try
			{
				Rectangle bounds = Screen.PrimaryScreen.Bounds;
				string path = Path.Combine(TestContext.CurrentContext.WorkDirectory, String.Format("{0}-{1:yyyyMMdd-HHmmssfff}.png", TestContext.CurrentContext.Test.Name, DateTime.Now));
				using (Bitmap picture = new Bitmap(bounds.Width, bounds.Height))
				{
					using (Graphics graphics = Graphics.FromImage(picture))
						graphics.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
					picture.Save(path, ImageFormat.Png);
				}
				TestContext.AddTestAttachment(path, "The desktop when this case failed.");
			}
			catch (Exception exception)
			{
				TestContext.Progress.WriteLine("Could not capture the screen. {0}", exception.Message);
			}
		}

		#endregion
	}
}
