/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Compiling;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// The source text a compile error carries, read by a client program: that it survives the trip across the fault the
	/// server sends, and that it is appended to the error's details exactly once on the way.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A compile error reaches a client as part of the plan descriptor - the server turns <c>plan.Messages</c> into faults
	/// in <c>RemoteServerProcess.GetPlanDescriptor</c> and the client turns them back in <c>LocalPlan.Messages</c> - so
	/// preparing a statement that will not compile is what drives both directions of
	/// <see cref="Contracts.DataphorFaultUtility"/> over a real compile error. That round trip is the only part of this
	/// feature no in-engine test sees, and it is where a second append would show: the fault carries the <c>Details</c>
	/// *field*, which never held the source, so the rebuilt exception appends it once from the <c>Context</c> member.
	/// </para>
	/// <para>
	/// This is the lowest layer at which a fault is built and read back - no socket, no host, no port.
	/// <see cref="CoreWcfProtocolTest"/> covers the transport above it, which only marshals the calls this stack already
	/// makes, and <see cref="DataphorFaultChainTest"/> covers the translation itself over hand-built chains.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class CompileErrorSourceClientTest : ClientStackTestFixture
	{
		[Test]
		public void TestTheClientReadsTheSourceOfACompileError()
		{
			// Three lines, so that the window either side of the failing line carries something the error's own message does
			// not: the message names the unknown identifier, and only the source can name the line above it.
			string statement =
				"begin\r\n"
					+ "\tvar LClientSourceNeighbour := 1;\r\n"
					+ "\tvar LClientSourceFailure := NoSuchIdentifierInClientSource;\r\n"
					+ "end;";

			IServerStatementPlan plan = ClientProcess.PrepareStatement(statement, null);
			try
			{
				Exception firstError = plan.Messages.FirstError;
				Assert.That(firstError, Is.Not.Null, "the statement compiled, so there is no error to read a source off");
				Assert.That(firstError, Is.InstanceOf<CompilerException>(), firstError.ToString());

				CompilerException error = (CompilerException)firstError;
				Assert.That(error.Context, Is.Not.Null, "the compile error reached the client with no source text");
				Assert.That
				(
					error.Context,
					Does.Contain("LClientSourceNeighbour"),
					"the client did not get the line above the failing one, which only the source window carries"
				);
				Assert.That(error.Context, Does.Contain("NoSuchIdentifierInClientSource"), "the failing line itself is missing from the source");

				// Appended once. A second copy would mean the source had been flattened into the fault's Details as well as
				// carried in its own member, which is what makes a round trip double it.
				Assert.That(Occurrences(error.GetDetails(), "Source:"), Is.EqualTo(1), error.GetDetails());
			}
			finally
			{
				ClientProcess.UnprepareStatement(plan);
			}
		}

		private static int Occurrences(string text, string value)
		{
			int result = 0;
			for (int index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
				result++;
			return result;
		}
	}
}
