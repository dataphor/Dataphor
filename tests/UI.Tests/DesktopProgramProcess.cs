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
using Alphora.Dataphor.DAE.Server;
using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// One of the shipped desktop programs running as a separate program against a server of the test's own, driven
	/// through Microsoft UI Automation: what a smoke test needs to find out that the program still starts and still puts
	/// its windows on screen.
	/// </summary>
	/// <remarks>
	/// <para>
	/// What every one of them needs is here; <see cref="WindowsClientProcess"/> and <see cref="DataphoriaProcess"/> add
	/// what their own program needs to be started without a person, through <see cref="ConfigureStart"/>. The program's
	/// alias list is a single file in a folder of this object's own, which the program finds through
	/// <c>DATAPHOR_ALIAS_DIRECTORY</c> (see <see cref="AliasManager.AliasDirectory"/>) instead of resolving %ProgramData%
	/// and the user's own folder - the machine state that made the deleted client test project unrunnable. And it is
	/// started out of a copy of the runtime layout's <c>bin</c>, with its temporary folder and its instance folder under
	/// this object's root as well, so that nothing it writes lands in the build's output or on the machine.
	/// </para>
	/// <para>
	/// Every wait here is bounded and the process is killed in teardown whether a case passed or not. A program waiting
	/// on a modal dialog nobody will close is the normal failure mode of a user-interface test, and in a continuous
	/// integration job it is a run that hangs until the job times out rather than a case that fails.
	/// </para>
	/// <para>
	/// UI Automation rather than synthetic input, and in particular rather than a click: <c>ui-windows-client-runs</c>
	/// measured (2026-11-29) that neither <c>mouse_event</c> nor <c>SendInput</c> produced a single click against the
	/// Windows client on that machine, while keyboard input arrived normally. An <see cref="InvokePattern"/> reaches a
	/// control through the accessibility bridge and the control's own handler, so it needs none of the operating system's
	/// input plumbing; <see cref="Invoke"/> says so where it is used.
	/// </para>
	/// </remarks>
	public abstract class DesktopProgramProcess : IDisposable
	{
		/// <summary>The copy of the layout's bin folder this class starts the program out of.</summary>
		private const string ProgramFolderName = "ProgramBin";

		/// <summary>How long the program is given to show the window a case is waiting for.</summary>
		/// <remarks>
		/// Generous: a start is a process start, a channel open, a catalog look-up, a form derivation and a form built from
		/// the document. It only bounds how long a program that will never show that window is waited on.
		/// </remarks>
		public const int WindowTimeoutMilliseconds = 120000;

		/// <summary>How long a control is given to appear inside a window that is already up.</summary>
		/// <remarks>
		/// Far shorter than the wait for the window itself: by the time a form's own window exists the rest of it is
		/// being built from what the program already has, so a control that is not there in half a minute is not coming.
		/// It only bounds how long a case that is looking for the wrong name waits before it says so.
		/// </remarks>
		public const int ElementTimeoutMilliseconds = 30000;

		/// <summary>How often a wait looks for what it is waiting for.</summary>
		private const int PollMilliseconds = 100;

		/// <summary>How many times <see cref="Search{T}"/> repeats a search that an element went away under, and how long it waits between.</summary>
		private const int SearchAttempts = 5;
		private const int SearchRetryMilliseconds = 20;

		/// <summary>How long a killed program is given to go.</summary>
		private const int KillTimeoutMilliseconds = 15000;

		/// <summary>The text of the button that expands the exception dialog, by which that dialog is recognized.</summary>
		/// <remarks>
		/// Recognized by its Details button rather than by its title, because <c>ExceptionForm</c> titles itself after the
		/// exception's own type (<c>Alphora.Dataphor.Frontend.Client.ClientException</c>, say) and falls back to its
		/// <c>ExceptionTitle</c> resource only for a null exception - so there is no one title to look for. The button's
		/// text toggles between "&amp;Details &gt;&gt;" and "&lt;&lt; Details", so only this word of it is matched.
		/// </remarks>
		private const string DetailsButtonTextPart = "Details";

		/// <param name="programFileName">The program's own name in the runtime layout's bin folder.</param>
		/// <param name="aliasName">The one alias the private list names, which reaches the server the test started.</param>
		protected DesktopProgramProcess(string rootDirectory, string programFileName, string aliasName)
		{
			_programDirectory = Path.Combine(rootDirectory, ProgramFolderName);
			_programPath = Path.Combine(_programDirectory, programFileName);
			_aliasName = aliasName;

			// Out of a copy, never the layout itself: the Windows client writes a downloaded help file and an application's
			// downloaded assemblies into its own folder, and tools/layout/Layout.csproj mirrors that folder - it deletes
			// what it did not put there - so writing into it makes a build's output depend on whether a test has run.
			// One copy per object rather than one shared by every fixture that starts a program: it is about 70 MB (269
			// files, measured 2026-12-24 in Debug), but starting a server, copying this and setting a fixture up took about
			// 1.6 s together when run alone, the fixtures run one after another, and each deletes its own copy.
			TestFixtureEnvironment.CopyDirectory(TestFixtureEnvironment.BinDirectory, _programDirectory);

			_temporaryDirectory = Path.Combine(rootDirectory, "ProgramTemp");
			Directory.CreateDirectory(_temporaryDirectory);
			_instanceDirectory = Path.Combine(rootDirectory, "ProgramInstances");
			Directory.CreateDirectory(_instanceDirectory);
			_aliasDirectory = Path.Combine(rootDirectory, "ProgramAliases");
			Directory.CreateDirectory(_aliasDirectory);
		}

		private readonly string _programDirectory;
		private readonly string _programPath;
		private readonly string _temporaryDirectory;

		private readonly string _instanceDirectory;
		/// <summary>The folder the program resolves its instance list in; <c>DATAPHOR_INSTANCE_DIRECTORY</c> names it.</summary>
		protected string InstanceDirectory => _instanceDirectory;

		/// <summary>The folder holding the one alias file the program reads; <c>DATAPHOR_ALIAS_DIRECTORY</c> names it.</summary>
		private readonly string _aliasDirectory;

		private readonly string _aliasName;
		protected string AliasName => _aliasName;

		private Process _process;

		/// <summary>Whether the program is still running.</summary>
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
		/// Writes the program's whole alias list: one connection alias, carrying the host, instance and port of the server
		/// the test started, so that nothing has to be discovered through a listener.
		/// </summary>
		/// <remarks>
		/// A plain file write, through the same serializer the program reads the file with, rather than
		/// AliasManager.SaveConfiguration - which would write wherever *this* process resolves its alias directory to, and
		/// would leave the static alias list of the test host changed for every fixture after this one.
		/// OutOfProcessInstance.WriteInstanceList is the same decision for the instance list.
		/// </remarks>
		public void WriteAliasList(HostedInstance instance)
		{
			ConnectionAlias alias = instance.NewAlias(_aliasName);
			// The engine's built-in administrative user with an empty password, which is what every test connects as and
			// what SessionInfo already defaults to. Set all the same, because the user is the one thing about this file a
			// reader will look for; no password is written, an empty one being the default.
			alias.SessionInfo.UserID = "Admin";

			AliasConfiguration configuration = new AliasConfiguration();
			configuration.Aliases.Add(alias);
			configuration.DefaultAliasName = _aliasName;
			configuration.Save(Path.Combine(_aliasDirectory, AliasManager.AliasConfigurationFileName));
		}

		/// <summary>Adds what this one program needs: its command line, and any environment beyond what every program is given.</summary>
		protected abstract void ConfigureStart(ProcessStartInfo startInfo);

		/// <summary>Starts the program.</summary>
		public void Start()
		{
			if (!File.Exists(_programPath))
				throw new InvalidOperationException(String.Format("The program is missing: \"{0}\" does not exist. Build the runtime layout - dotnet build Dataphor.slnx, with the same -c configuration.", _programPath));

			ProcessStartInfo startInfo = new ProcessStartInfo(_programPath);

			// The program's whole view of where its configuration and its scratch files live. Its environment is otherwise
			// this process's, so a developer who has one of these set for their own use has it overwritten here, which is
			// what we want.
			startInfo.Environment[AliasManager.AliasDirectoryVariableName] = _aliasDirectory;
			// Not read by a connection alias, which carries everything a client needs - set so that a program that does
			// resolve an instance for any reason still reads a list of this object's own rather than the machine's.
			startInfo.Environment[InstanceManager.InstanceDirectoryVariableName] = _instanceDirectory;
			// The Windows client caches an application's documents under %TEMP%\Dataphor\WindowsClientCache, which is the
			// one thing it writes outside its own folder; pointing its temporary folder here keeps that inside the run.
			startInfo.Environment["TEMP"] = _temporaryDirectory;
			startInfo.Environment["TMP"] = _temporaryDirectory;

			startInfo.WorkingDirectory = _programDirectory;
			startInfo.UseShellExecute = false;

			ConfigureStart(startInfo);

			_process = Process.Start(startInfo);
		}

		/// <summary>Kills the program and anything it started, and waits for it to go; does nothing the second time.</summary>
		/// <remarks>
		/// Killed rather than asked to close: neither program has a stop path that does not go through a window, and a
		/// window is exactly what a failing case cannot be sure of. Teardown must leave no program behind on any path.
		/// </remarks>
		// NOTE: a test host that dies without running its teardown leaves this program running, where the out-of-process
		// server fixture's child also stops when its standard input reaches end of file. These programs read no input, so
		// giving them the same property means a Windows job object with kill-on-close - worth doing if a leaked program is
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

		/// <summary>Kills the program and removes the copy of the layout it was started out of.</summary>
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
				TestFixtureEnvironment.TryDeleteDirectory(_programDirectory);
			}
		}

		#region Driving it

		/// <summary>Every window of this program: the ones on the desktop, and the ones they own.</summary>
		/// <remarks>
		/// <para>
		/// Both, because a form a program opens from another form is an <em>owned</em> window of it, and automation puts
		/// an owned window under its owner rather than under the desktop: measured, the derived edit form that the Windows
		/// client's browse form opens from its Edit trigger is a child of the browse form's own element, so a case looking
		/// only at the desktop's children never finds it.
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

			Condition isThisPrograms = new PropertyCondition(AutomationElement.ProcessIdProperty, process.Id);
			AutomationElementCollection windows = Search(() => AutomationElement.RootElement.FindAll(TreeScope.Children, isThisPrograms));
			// Not an empty list, which a wait for a window to close would take for the close.
			if (windows == null)
				throw new InvalidOperationException(String.Format("The desktop could not be searched for the windows of process {0}: one of them went away during each of {1} attempts.", process.Id, SearchAttempts));

			foreach (AutomationElement window in windows)
			{
				result.Add(window);
				// Scoped to this window rather than walking the desktop for every window of the process: a descendant search
				// from the root element is a walk of every window on the machine.
				AutomationElementCollection owned = Search(() => window.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window)));
				// Null when the window itself closed between the two searches, which for a wait is "not there any more".
				if (owned != null)
					foreach (AutomationElement child in owned)
						result.Add(child);
			}
			return result;
		}

		/// <summary>Runs a search of the automation tree, repeating it if an element goes away under it; null if one did every time.</summary>
		/// <remarks>
		/// A search throws, rather than leaving the element out, when something it has matched goes away before it has been
		/// brought back - and a program closing one form and opening the next is what these waits spend their time watching.
		/// Measured 2026-12-24 against a program whose windows opened and closed continuously: 40 of 296 searches of the
		/// desktop threw, and repeated like this none of 232 gave up or needed more than two repeats.
		/// </remarks>
		private static T Search<T>(Func<T> search) where T : class
		{
			for (int attempt = 0; attempt < SearchAttempts; attempt++)
			{
				try
				{
					return search();
				}
				catch (ElementNotAvailableException)
				{
					Thread.Sleep(SearchRetryMilliseconds);
				}
			}
			return null;
		}

		/// <summary>Waits for one of this program's windows whose title holds <paramref name="titlePart"/>.</summary>
		public AutomationElement WaitForWindow(string titlePart)
		{
			return WaitFor(() => FindWindow(titlePart), WindowTimeoutMilliseconds, String.Format("a window titled \"{0}\"", titlePart), null);
		}

		/// <summary>One of this program's windows whose title holds <paramref name="titlePart"/>, or null.</summary>
		private AutomationElement FindWindow(string titlePart)
		{
			foreach (AutomationElement window in Windows())
				if (NameOf(window).Contains(titlePart, StringComparison.OrdinalIgnoreCase))
					return window;
			return null;
		}

		/// <summary>Waits for a window to go away - closed by the case, or by the program finishing with it.</summary>
		/// <remarks>
		/// A program that exited has closed the window too, and is reported as a failure rather than as a close: every
		/// case here waits for one of the program's windows to go while the program itself carries on, so an exit is the
		/// diagnosis, and a case that took it for a close would go on to fail on whatever it asserted next instead.
		/// </remarks>
		public void WaitForWindowToClose(string titlePart)
		{
			string waitedFor = String.Format("the window titled \"{0}\" to close", titlePart);
			Stopwatch elapsed = Stopwatch.StartNew();
			while (elapsed.ElapsedMilliseconds < WindowTimeoutMilliseconds)
			{
				FailIfTheProgramGaveUp(waitedFor, null);
				if (FindWindow(titlePart) == null)
					return;

				Pump();
				Thread.Sleep(PollMilliseconds);
			}

			throw Failure(String.Format("The window titled \"{0}\" was still open {1} seconds later.", titlePart, WindowTimeoutMilliseconds / 1000), null);
		}

		/// <summary>The first descendant of <paramref name="root"/> of the given control type whose name is <paramref name="name"/>, waited for.</summary>
		public AutomationElement WaitForElement(AutomationElement root, ControlType controlType, string name)
		{
			return WaitForElement(root, NamedElement(controlType, name), String.Format("the {0} named \"{1}\"", controlType.ProgrammaticName, name));
		}

		/// <summary>The first descendant of <paramref name="root"/> whose automation id - a Windows Forms control's own Name - is <paramref name="automationID"/>, waited for.</summary>
		public AutomationElement WaitForElementByID(AutomationElement root, string automationID)
		{
			return WaitForElement(root, new PropertyCondition(AutomationElement.AutomationIdProperty, automationID), String.Format("the element whose automation id is \"{0}\"", automationID));
		}

		/// <summary>The first descendant of <paramref name="root"/> meeting <paramref name="condition"/>.</summary>
		/// <remarks>
		/// Waited for rather than looked for once: a form is built element by element as its node tree activates, so a
		/// control can be missing for a moment after its window exists.
		/// </remarks>
		/// <param name="description">What is being looked for, in words, for the message of a failure.</param>
		public AutomationElement WaitForElement(AutomationElement root, Condition condition, string description)
		{
			return WaitFor(() => FindElement(root, condition), ElementTimeoutMilliseconds, description, root);
		}

		/// <summary>The first descendant of <paramref name="root"/> of the given control type whose name is <paramref name="name"/>, or null.</summary>
		public static AutomationElement FindElement(AutomationElement root, ControlType controlType, string name)
		{
			return FindElement(root, NamedElement(controlType, name));
		}

		/// <summary>The first descendant of <paramref name="root"/> meeting <paramref name="condition"/>, or null.</summary>
		public static AutomationElement FindElement(AutomationElement root, Condition condition)
		{
			// Null as well when the root itself has gone, which for a wait is "not there yet".
			return Search(() => root.FindFirst(TreeScope.Descendants, condition));
		}

		private static Condition NamedElement(ControlType controlType, string name)
		{
			return
				new AndCondition
				(
					new PropertyCondition(AutomationElement.ControlTypeProperty, controlType),
					new PropertyCondition(AutomationElement.NameProperty, name)
				);
		}

		/// <summary>Looks until something is found, failing the case at the timeout or as soon as the program cannot be going to show it.</summary>
		/// <param name="root">The element whose tree a failure prints, or null for every window of the program.</param>
		// The bound is on elapsed time and not on the number of looks: a look is a call into the program, which answers it
		// on its user-interface thread, so while the program is busy one look can take far longer than the pause after it.
		private AutomationElement WaitFor(Func<AutomationElement> look, int timeoutMilliseconds, string description, AutomationElement root)
		{
			Stopwatch elapsed = Stopwatch.StartNew();
			while (elapsed.ElapsedMilliseconds < timeoutMilliseconds)
			{
				AutomationElement result = look();
				if (result != null)
					return result;

				FailIfTheProgramGaveUp(description, root);

				Pump();
				Thread.Sleep(PollMilliseconds);
			}

			throw Failure(String.Format("Gave up after waiting {0} seconds for {1}.", timeoutMilliseconds / 1000, description), root);
		}

		/// <summary>Fails the case if the program has put its exception dialog up or has exited, rather than letting a wait run out.</summary>
		/// <remarks>
		/// The dialog is treated as a failure of its own because it is the most common real failure and it already carries
		/// the diagnosis: <c>Session.HandleException</c> puts the message and the server-side stack in it, and a case that
		/// only timed out would report "no window" and throw that away. <see cref="Diagnostic(string)"/> prints its text.
		/// </remarks>
		private void FailIfTheProgramGaveUp(string waitedFor, AutomationElement root)
		{
			foreach (AutomationElement window in Windows())
				if (IsTheExceptionDialog(window))
					throw Failure(String.Format("The program raised its exception dialog while this case was waiting for {0}.", waitedFor), root);

			if (!IsRunning)
				throw Failure(String.Format("The program exited while this case was waiting for {0}.", waitedFor), root);
		}

		/// <summary>
		/// Runs an element's default action through its invoke pattern - the control's own handler, reached through the
		/// accessibility bridge rather than through a synthetic click.
		/// </summary>
		/// <remarks>
		/// Deliberately not a click: no synthetic mouse input reached the Windows client on the machine
		/// <c>ui-windows-client-runs</c> measured on, from a resolution-aware process or an unaware one, and why was not
		/// diagnosed. An invoke does not go through the operating system's input plumbing at all, so it is not exposed to
		/// whatever that was; the price is that it proves the control's handler runs, not that a mouse can reach it.
		/// <para>
		/// Never for an element whose handler opens a modal dialog. The call does not return until that dialog closes, every
		/// other automation call to the program waits with it, and no bound here applies to it: DataphoriaSmokeTest records
		/// the case that was given up for this.
		/// </para>
		/// </remarks>
		public void Invoke(AutomationElement element)
		{
			object pattern;
			if (!element.TryGetCurrentPattern(InvokePattern.Pattern, out pattern))
				throw Failure(String.Format("The element named \"{0}\" has no invoke pattern, so this case cannot run it.", NameOf(element)), null);
			try
			{
				((InvokePattern)pattern).Invoke();
			}
			// What an exception in the control's own handler arrives as, with nothing of the original in it; a disabled
			// element is a derived type of the same one.
			catch (InvalidOperationException exception)
			{
				throw Failure(String.Format("Invoking the element named \"{0}\" failed inside the program ({1}).", NameOf(element), exception.GetType().Name), null);
			}
		}

		/// <summary>Sets an element's value through its value pattern, which is how a text box is typed into from outside.</summary>
		public void SetValue(AutomationElement element, string value)
		{
			object pattern;
			if (!element.TryGetCurrentPattern(ValuePattern.Pattern, out pattern))
				throw Failure(String.Format("The element named \"{0}\" has no value pattern, so this case cannot type into it.", NameOf(element)), null);
			((ValuePattern)pattern).SetValue(value);
		}

		/// <summary>Whether this window is the dialog <c>Session.HandleException</c> shows; <see cref="FailIfTheProgramGaveUp"/> says why it matters.</summary>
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

		/// <summary>The exception that fails the running case, carrying <see cref="Diagnostic(string, AutomationElement)"/>.</summary>
		/// <remarks>
		/// NUnit's exception by its full name, because the bare one means Alphora.Dataphor.AssertionException in this
		/// namespace, and that one passes its message through String.Format: a diagnostic quoting any D4 with a brace in it
		/// would be lost to a FormatException.
		/// </remarks>
		private Exception Failure(string problem, AutomationElement element)
		{
			return new NUnit.Framework.AssertionException(Diagnostic(problem, element));
		}

		/// <summary>
		/// Everything there is to say about the program, for the message of a failing assertion: the problem, what became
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

		/// <param name="element">The element whose tree is worth printing, or null for every window of the program.</param>
		public string Diagnostic(string problem, AutomationElement element)
		{
			StringBuilder result = new StringBuilder();
			result.AppendLine(problem);
			result.AppendFormat("The program ({0}) {1}.", _programPath, IsRunning ? "is still running" : "is no longer running");
			result.AppendLine();

			AttachAScreenshot();

			// Whatever goes wrong while the program is being described, the problem above is what the case has to report.
			try
			{
				AppendWhatIsOnScreen(result, element);
			}
			catch (Exception exception)
			{
				result.AppendFormat("The rest could not be read: {0}: {1}", exception.GetType().Name, exception.Message);
				result.AppendLine();
			}

			return result.ToString();
		}

		private void AppendWhatIsOnScreen(StringBuilder result, AutomationElement element)
		{
			foreach (AutomationElement window in Windows())
				if (IsTheExceptionDialog(window))
				{
					result.AppendFormat("Its exception dialog \"{0}\" is up, and says:", NameOf(window));
					result.AppendLine();
					result.AppendLine(TextOf(window));
				}

			AppendProgramState(result);

			result.AppendLine("Its automation tree:");
			if (element != null)
				AppendTree(result, element, 1);
			else
				foreach (AutomationElement window in Windows())
					AppendTree(result, window, 1);
		}

		/// <summary>Appends what a reader needs from this one program that the depth-limited tree does not reach; nothing by default.</summary>
		protected virtual void AppendProgramState(StringBuilder result) { }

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
