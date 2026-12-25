/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System.Diagnostics;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>The shipped Windows client running as a separate program, started straight on one application's own form.</summary>
	/// <remarks>
	/// What makes it startable without a person is its command line: given <c>-alias</c> and <c>-application</c>,
	/// <c>Start.Main</c> goes straight to the application's own form and opens neither the connect form nor the
	/// application list. The rest is <see cref="DesktopProgramProcess"/>'s.
	/// </remarks>
	public sealed class WindowsClientProcess : DesktopProgramProcess
	{
		private const string ProgramFileName = "WindowsClient.exe";

		/// <summary>The client's command line; src/windows/WindowsClient/Start.cs declares the same two as constants.</summary>
		private const string AliasOption = "-alias";
		private const string ApplicationOption = "-application";

		/// <param name="aliasName">The alias the private list names, which is also the instance the client connects to.</param>
		public WindowsClientProcess(string rootDirectory, string aliasName, string applicationID)
			: base(rootDirectory, ProgramFileName, aliasName)
		{
			_applicationID = applicationID;
		}

		private readonly string _applicationID;

		protected override void ConfigureStart(ProcessStartInfo startInfo)
		{
			startInfo.ArgumentList.Add(AliasOption);
			startInfo.ArgumentList.Add(AliasName);
			startInfo.ArgumentList.Add(ApplicationOption);
			startInfo.ArgumentList.Add(_applicationID);
		}
	}
}
