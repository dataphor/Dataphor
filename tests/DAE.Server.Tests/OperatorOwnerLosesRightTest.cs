/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What an operator can still do once its owner has lost a right it was written with. The project's owner decided on
	/// 2026-12-24 to keep the behaviour of 3.1, and docs/users-guide/security.md, "Determination of Rights", states it.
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

		private void ExecuteAs(string userID, string script)
		{
			ExecuteScript(String.Format("ExecuteAs(\"{0}\", '{1}', '');", script, userID));
		}

		private void AssertRefused(string userID, string script)
		{
			Exception caught = Assert.Catch(() => ExecuteAs(userID, script));
			Assert.That(FindError(caught, (int)ServerException.Codes.UnauthorizedRight), Is.Not.Null, caught.ToString());
		}
	}
}
