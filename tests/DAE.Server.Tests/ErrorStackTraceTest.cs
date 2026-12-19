/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// That an error passed on unchanged through the engine keeps the stack it was thrown with, from the frame that raised it
	/// to the entry point of the call.
	/// </summary>
	/// <remarks>
	/// The stack is an error's server context (<c>DataphorException.GetServerContext</c>). Two seams used to restart it
	/// with <c>throw &lt;the same object&gt;;</c>: <c>PlanNode.Execute</c>'s catch, on every plan node the error crossed,
	/// and the <c>WrapException</c> methods every engine API call ends with. One case covers both, because an error raised
	/// by a D4 <c>raise</c> crosses each: the raise node's own <c>Execute</c> and the statement block's, then
	/// <c>ServerStatementPlan.Execute</c>'s <c>WrapException</c>.
	/// </remarks>
	[TestFixture]
	public class ErrorStackTraceTest : InProcessTestFixture
	{
		[Test]
		public void AnErrorPassedOnUnchangedKeepsTheFrameThatRaisedIt()
		{
			// Error builds a User-severity DataphorException, which every plan node and the engine seam pass on as the same object.
			DataphorException error = Assert.Throws<DataphorException>(() => Process.Execute("raise Error('boom');", null));

			string stackTrace = error.StackTrace;
			Assert.That(stackTrace, Does.Contain("RaiseNode.InternalExecute"), "the frame the error was raised in");
			Assert.That(stackTrace, Does.Contain("ServerProcess.Execute"), "the entry point of the call");
		}

		/// <summary>
		/// A handler that re-raises the error it caught - a bare <c>raise;</c>, or <c>raise</c> of its own error variable -
		/// passes that error on unchanged, so the error keeps the frame of the raise that first threw it as well as gaining
		/// the frame of the re-raise.
		/// </summary>
		[TestCase("try raise Error('boom'); except raise; end;", TestName = "{m}(bare raise)")]
		[TestCase("try raise Error('boom'); except on E : Error do raise E; end;", TestName = "{m}(raise of the handler variable)")]
		public void ReRaisingTheCaughtErrorKeepsTheFrameOfTheFirstRaise(string script)
		{
			DataphorException error = Assert.Throws<DataphorException>(() => Process.Execute(script, null));

			string stackTrace = error.StackTrace;
			int raiseFrames = stackTrace.Split("RaiseNode.InternalExecute").Length - 1;
			Assert.That(raiseFrames, Is.EqualTo(2), "the frame of the first raise and of the re-raise, in:\r\n" + stackTrace);
		}
	}
}
