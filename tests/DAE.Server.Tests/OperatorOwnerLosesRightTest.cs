/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What an operator or a view can still do once its owner has lost a right it was written with, and which rights its
	/// caller needs. The project's owner decided on 2026-12-24 that both go on working, and docs/users-guide/security.md,
	/// "Determination of Rights", states it.
	/// </summary>
	[TestFixture]
	public class OperatorOwnerLosesRightTest : InProcessTestFixture
	{
		/// <summary>The operator goes on working for its owner and for others; text it evaluates as it runs is checked against the caller.</summary>
		/// <remarks>
		/// The revoke marks the owner's operators to be compiled again by the next call, and ExecuteAs compiles its script every
		/// time, so the first call after the revoke is the one that would be refused if that compile checked the owner's rights.
		/// </remarks>
		[Test]
		public void AnOperatorKeepsTheRightItWasWrittenWith()
		{
			ExecuteScript
			(
				"CreateUser('Author', 'Author', '');\r\n" +
				"CreateUser('Caller', 'Caller', '');\r\n" +
				"create table SecretT { ID : Integer, key { ID } };\r\n" +
				"grant { Select } on SecretT to user \"Author\";\r\n"
			);
			ExecuteAs("Author", "create operator ReadSecret() : Integer begin result := Count(SecretT); end;");
			ExecuteAs("Author", "create operator EvaluateSecret() : Integer begin result := Evaluate('Count(SecretT)') as Integer; end;");
			ExecuteScript("grant { Execute } on ReadSecret() to user \"Caller\";");
			ExecuteAs("Author", "EvaluateSecret();");

			ExecuteScript("RevokeRightFromUser('General.SecretTSelect', 'Author');");

			AssertRefused("Author", "var LCount : Integer := Count(SecretT);");
			Assert.DoesNotThrow(() => ExecuteAs("Caller", "ReadSecret();"), "another user's call");
			Assert.DoesNotThrow(() => ExecuteAs("Author", "ReadSecret();"), "the owner's call");
			AssertRefused("Author", "EvaluateSecret();");
		}

		/// <summary>A view goes on working too, for a plan taken from the plan cache as for a new one; the caller's right to the view is checked on every call.</summary>
		/// <remarks>Each text is run three times: the second run is the first that takes its plan from the cache.</remarks>
		[Test]
		public void AViewKeepsTheRightItWasWrittenWith()
		{
			ExecuteScript
			(
				"CreateUser('ViewAuthor', 'ViewAuthor', '');\r\n" +
				"CreateUser('ViewCaller', 'ViewCaller', '');\r\n" +
				"create table ViewedT { ID : Integer, key { ID } };\r\n" +
				"grant { Select, Delete } on ViewedT to user \"ViewAuthor\";\r\n"
			);
			ExecuteAs("ViewAuthor", "create view ViewedV ViewedT;");
			ExecuteScript("grant { Select, Delete } on ViewedV to user \"ViewCaller\";");

			ExecuteScript("RevokeRightFromUser('General.ViewedTSelect', 'ViewAuthor'); RevokeRightFromUser('General.ViewedTDelete', 'ViewAuthor');");

			for (int run = 1; run <= 3; run++)
			{
				Assert.DoesNotThrow(() => RunCached("ViewCaller", "Count(ViewedV);"), "read, run {0}", run);
				Assert.DoesNotThrow(() => RunCached("ViewCaller", "delete ViewedV;"), "delete, run {0}", run);
			}

			ExecuteScript("revoke { Select } on ViewedV from user \"ViewCaller\";");
			RunCached("Admin", "Count(ViewedV);");
			AssertUnauthorized(() => RunCached("ViewCaller", "Count(ViewedV);"));
		}

		/// <summary>A view needs the caller's right to read the device, and to write to it for a change, whoever compiled the plan.</summary>
		[Test]
		public void ACachedPlanOverAViewChecksTheCallersRightToTheDevice()
		{
			ExecuteScript
			(
				"CreateUser('DeviceReader', 'DeviceReader', '');\r\n" +
				"CreateUser('DeviceStranger', 'DeviceStranger', '');\r\n" +
				"create device RightsDevice class \"System.MemoryDevice\";\r\n" +
				"create table DeviceT in RightsDevice { ID : Integer, key { ID } };\r\n" +
				"create view DeviceV DeviceT;\r\n" +
				"grant { Read } on RightsDevice to user \"DeviceReader\";\r\n" +
				"grant { Select, Delete } on DeviceV to user \"DeviceReader\";\r\n" +
				"grant { Select } on DeviceV to user \"DeviceStranger\";\r\n"
			);

			AssertUnauthorized(() => RunCached("DeviceStranger", "Count(DeviceV);"));
			RunCached("DeviceReader", "Count(DeviceV);");
			AssertUnauthorized(() => RunCached("DeviceStranger", "Count(DeviceV);"));

			AssertUnauthorized(() => RunCached("DeviceReader", "delete DeviceV;"));
			RunCached("Admin", "delete DeviceV;");
			AssertUnauthorized(() => RunCached("DeviceReader", "delete DeviceV;"));
		}

		/// <summary>Runs the text on a session of the user's own, through the plan cache, which ExecuteAs does not use.</summary>
		private void RunCached(string userID, string statement)
		{
			SessionInfo info = new SessionInfo(userID, "");
			info.DefaultLibraryName = "General";
			IServerSession session = Server.Connect(info);
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(info));
				try
				{
					process.Execute(statement, null);
				}
				finally
				{
					session.StopProcess(process);
				}
			}
			finally
			{
				Server.Disconnect(session);
			}
		}

		private void ExecuteAs(string userID, string script)
		{
			ExecuteScript(String.Format("ExecuteAs(\"{0}\", '{1}', '');", script, userID));
		}

		private void AssertRefused(string userID, string script)
		{
			AssertUnauthorized(() => ExecuteAs(userID, script));
		}

		private void AssertUnauthorized(TestDelegate action)
		{
			Exception caught = Assert.Catch(action);
			Assert.That(FindError(caught, (int)ServerException.Codes.UnauthorizedRight), Is.Not.Null, caught.ToString());
		}
	}
}
