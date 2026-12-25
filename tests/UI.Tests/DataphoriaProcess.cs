/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Automation;

using Microsoft.Win32;

using Alphora.Dataphor.DAE.Server;
using Alphora.Dataphor.TestFixtures;
using Alphora.Dataphor.Windows;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The shipped development environment running as a separate program, with a user profile of its own holding one
	/// scratch pad: what a test needs to have it open a script nobody typed, without touching the developer's files.
	/// </summary>
	/// <remarks>
	/// <para>
	/// On connecting, Dataphoria opens <c>ScratchPad.d4</c> from the user's application-data folder and starts saving it
	/// automatically. That is what makes a script runnable here with no typing - and what makes a run dangerous, because
	/// on a developer's machine that file is a real one of theirs: a run that was not redirected would execute whatever
	/// it holds and then write to it.
	/// </para>
	/// <para>
	/// The two folder variables <see cref="DesktopProgramProcess"/> sets do not cover that file, and neither does
	/// <c>APPDATA</c>, which .NET does not read (measured 2026-12-24 on .NET 10). What moves it is <c>USERPROFILE</c>:
	/// Windows resolves the application-data folder from a registry value that is ordinarily
	/// <c>%USERPROFILE%\AppData\Roaming</c>, expanded in the program's own environment. Two things follow. The folder
	/// has to exist under the private profile, or the real one is silently returned; and on a machine whose value is a
	/// literal path - a redirected folder - the variable moves nothing at all, which is what
	/// <see cref="WhyItCannotBeIsolated"/> is for. A case must also read the script back out of the editor before it
	/// executes anything, which is what catches a machine that defeats this in some other way.
	/// </para>
	/// </remarks>
	public sealed class DataphoriaProcess : DesktopProgramProcess
	{
		private const string ProgramFileName = "Dataphoria.exe";

		private const string UserProfileVariableName = "USERPROFILE";

		/// <summary>Where Windows keeps the user's application-data path, unexpanded.</summary>
		private const string UserShellFoldersKeyName = @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders";
		private const string ApplicationDataValueName = "AppData";
		private const string UserProfilePrefix = "%" + UserProfileVariableName + @"%\";

		/// <summary>The automation ids of the script editor and of its result pane, which are the two controls' own names.</summary>
		/// <remarks>
		/// Neither has a value or a text pattern; the automation <em>name</em> of each is its whole text. The result pane is
		/// not in the tree at all until a script has run.
		/// </remarks>
		public const string ScriptEditorID = "FTextEdit";
		public const string ResultPaneID = "FResultPanel";

		/// <param name="aliasName">The alias the private list names, which the connect form opens on because it is the only one.</param>
		/// <param name="script">What the private profile's scratch pad holds, and so what the program opens on connecting.</param>
		public DataphoriaProcess(string rootDirectory, string aliasName, string script)
			: base(rootDirectory, ProgramFileName, aliasName)
		{
			string obstacle = WhyItCannotBeIsolated();
			if (obstacle != null)
				throw new InvalidOperationException(obstacle);

			_profileDirectory = Path.Combine(rootDirectory, "ProgramProfile");
			string scratchPadDirectory = Path.Combine(_profileDirectory, ApplicationDataValue().Substring(UserProfilePrefix.Length), ProductApplicationDataPath());
			Directory.CreateDirectory(scratchPadDirectory);
			File.WriteAllText(Path.Combine(scratchPadDirectory, Dataphoria.Dataphoria.ScratchPadFileName), script);
		}

		private readonly string _profileDirectory;

		/// <summary>Why this machine cannot give the program a user profile of its own, or null if it can.</summary>
		/// <remarks>To be asked before anything is started: a program whose profile is not redirected opens the developer's own scratch pad.</remarks>
		public static string WhyItCannotBeIsolated()
		{
			string value = ApplicationDataValue();
			if (value != null && value.StartsWith(UserProfilePrefix, StringComparison.OrdinalIgnoreCase))
				return null;
			return
				String.Format
				(
					"Dataphoria was not started, because on this machine it would open and save the user's own {0}: the registry value HKEY_CURRENT_USER\\{1}\\{2} is {3}, and only one that begins {4} can be redirected for one program.",
					Dataphoria.Dataphoria.ScratchPadFileName,
					UserShellFoldersKeyName,
					ApplicationDataValueName,
					value == null ? "missing" : "\"" + value + "\"",
					UserProfilePrefix
				);
		}

		private static string ApplicationDataValue()
		{
			using (RegistryKey key = Registry.CurrentUser.OpenSubKey(UserShellFoldersKeyName))
				return key?.GetValue(ApplicationDataValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
		}

		/// <summary>The product's folder below the application-data folder, as <see cref="PathUtility.UserAppDataPath()"/> composes it.</summary>
		/// <remarks>Composed again here because that method must never be called from a test: it returns the real folder, and creates it.</remarks>
		private static string ProductApplicationDataPath()
		{
			return Path.Combine("Alphora", "Dataphor", typeof(PathUtility).Assembly.GetName().Version.ToString(2));
		}

		/// <summary>Writes the program's whole instance list: the server the test started.</summary>
		/// <remarks>
		/// Not to connect with, which the alias list is for. A program that finds the list empty takes this for the first
		/// run on the machine: it adds an instance of its own and asks for an administrator password in a modal window
		/// before the connect form opens.
		/// </remarks>
		public void WriteInstanceList(HostedInstance instance)
		{
			InstanceConfiguration instances = new InstanceConfiguration();
			instances.Instances.Add(HostedInstance.Configuration(instance.InstanceName, instance.RootDirectory, instance.PortNumber, false, instance.ListenerPortNumber));
			instances.Save(Path.Combine(InstanceDirectory, InstanceManager.InstanceConfigurationFileName));
		}

		protected override void ConfigureStart(ProcessStartInfo startInfo)
		{
			startInfo.Environment[UserProfileVariableName] = _profileDirectory;
		}

		/// <summary>The text of the script editor and of the result pane, both of which are below the depth the printed tree stops at.</summary>
		protected override void AppendProgramState(StringBuilder result)
		{
			AppendTextOf(result, "Its script editor", ScriptEditorID);
			AppendTextOf(result, "Its result pane", ResultPaneID);
		}

		private void AppendTextOf(StringBuilder result, string description, string automationID)
		{
			AutomationElement element = null;
			foreach (AutomationElement window in Windows())
				element = element ?? FindElement(window, new PropertyCondition(AutomationElement.AutomationIdProperty, automationID));

			if (element == null)
				result.AppendFormat("{0} is not on screen.", description);
			else
				result.AppendFormat("{0} holds: \"{1}\"", description, NameOf(element));
			result.AppendLine();
		}
	}
}
