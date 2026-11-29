/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What a client tells the server it is called: <see cref="TerminalServiceUtility.ClientName"/> is the name the
	/// remote client reports in a Terminal Services (Remote Desktop) session, and this machine's name otherwise. It is
	/// read in one place, when an out-of-process alias builds its LocalServer.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The pass exists because ui-client-layering reimplemented the session test: it was
	/// System.Windows.Forms.SystemInformation.TerminalServerSession, which is what made the client library need a
	/// Windows Forms reference, and it is now the SM_REMOTESESSION system metric that property is itself implemented
	/// with, guarded by OperatingSystem.IsWindows().
	/// </para>
	/// <para>
	/// The oracle is deliberately not the metric again, which would prove only that the code calls what it calls:
	/// Windows names a remote session's window station RDP-Tcp#&lt;n&gt; and reports it in the SESSIONNAME environment
	/// variable (Console for the machine's own console session), so the variable says independently which kind of
	/// session this run is in. Where it is absent - a service, or a non-Windows host - the case checks only the pair
	/// that holds either way.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Parallelizable]
	public class TerminalServiceUtilityTest
	{
		[Test]
		public void TheClientNameIsTheMachineNameOutsideARemoteSession()
		{
			bool inTerminalSession = TerminalServiceUtility.InTerminalSession;
			string sessionName = Environment.GetEnvironmentVariable("SESSIONNAME");

			if (!String.IsNullOrEmpty(sessionName))
				Assert.That
				(
					inTerminalSession,
					Is.EqualTo(sessionName.StartsWith("RDP-", StringComparison.OrdinalIgnoreCase)),
					"InTerminalSession disagrees with the window station Windows put this process in (SESSIONNAME=" + sessionName + ")."
				);

			if (inTerminalSession)
				// The other half, for a run started from inside a remote session: the client's own name, which is
				// whatever the remote machine reported, and never empty - WTSQuerySessionInformation failing falls back
				// to this machine's name.
				Assert.That(TerminalServiceUtility.ClientName, Is.Not.Empty, "A remote session reported no client name at all.");
			else
				Assert.That(TerminalServiceUtility.ClientName, Is.EqualTo(Environment.MachineName), "Outside a remote session the client name must be this machine's name.");
		}
	}
}
