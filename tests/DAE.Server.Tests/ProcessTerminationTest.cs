/*
	Dataphor
	© Copyright 2000-2026 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>Stopping a process from outside it, which is what the D4 operator StopProcess does.</summary>
	[TestFixture]
	public class ProcessTerminationTest : InProcessTestFixture
	{
		/// <summary>The process's owner can stop it between the two halves of TerminateProcess; the caller asked for a
		/// stopped process and has one, so nothing is raised.</summary>
		[Test]
		public void TerminatingAProcessItsOwnerHasAlreadyStoppedDoesNotThrow()
		{
			ServerProcess process = (ServerProcess)Session.StartProcess(new ProcessInfo(Session.SessionInfo));
			Engine engine = process.ServerSession.Server;
			Session.StopProcess(process);

			Assert.DoesNotThrow(() => engine.TerminateProcess(process));
		}

		/// <summary>The other order: both sides had read the session before either disposal, so the process is disposed
		/// twice. TerminateProcess relies on the second one doing nothing.</summary>
		[Test]
		public void StoppingAProcessASecondTimeDoesNotThrow()
		{
			IServerProcess process = Session.StartProcess(new ProcessInfo(Session.SessionInfo));
			process.BeginTransaction(IsolationLevel.Isolated);
			process.Execute("var LValue := 1;", null);
			Session.StopProcess(process);

			Assert.DoesNotThrow(() => Session.StopProcess(process));
		}
	}
}
