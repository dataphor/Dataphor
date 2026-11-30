/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Runtime.Data;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// A System.Error value read by a client program: what the client says an error value holds, against what the engine
	/// itself says about the same value.
	/// </summary>
	/// <remarks>
	/// <para>
	/// An error value is a .NET exception, and the type was declared with the general-purpose object serializer (BOP) as
	/// its conveyor until 4.0 - which cannot represent an exception at all. So reading one worked inside the server and
	/// failed in every client program, with "Unable to construct for type (Alphora.Dataphor.DataphorException).", and
	/// everything that reports an error as data came back empty: the development environment's three windows for a
	/// stopped program, and reconciling a database device. The type is declared with ErrorConveyor now, which conveys
	/// the error information as the fault the network layer already uses for an exception.
	/// </para>
	/// <para>
	/// Every case asks the same question twice - once through the client stack and once on the engine's own process - and
	/// asserts that the two agree about the four things an error value's D4 representation exposes: its severity, code,
	/// message and inner error. What is pinned is therefore "the client sees the error value the engine has", which is
	/// the property the conveyor exists to have; there is no reference runtime to transcribe from. Each case also names
	/// what it expects, because agreement alone would be satisfied by both sides being broken the same way.
	/// </para>
	/// <para>
	/// This is the lowest layer at which a value is conveyed - no socket, no host, no port. CoreWcfProtocolTest covers
	/// the transport above it, which only marshals the calls this stack already makes.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class ErrorValueClientTest : ClientStackTestFixture
	{
		/// <summary>An evaluated error value, which is the one-statement shape a script window asks for.</summary>
		[Test]
		public void TestTheClientReadsAnEvaluatedErrorValue()
		{
			ErrorShape throughClient = EvaluateError(ClientProcess, "Error('boom')");
			ErrorShape throughEngine = EvaluateError(EngineProcess, "Error('boom')");

			Assert.That(throughClient, Is.EqualTo(throughEngine), "The client stack and the engine must say the same thing about an error value.");
			Assert.That(throughClient.Message, Is.EqualTo("boom"), "The client did not read the message the error was built with.");
			Assert.That(throughClient.Severity, Is.EqualTo(ErrorSeverity.User.ToString()), "Error(AMessage) builds a user error.");
			Assert.That(throughClient.Code, Is.EqualTo(DataphorException.ApplicationError), "Error(AMessage) builds an error with the application error code.");
			Assert.That(throughClient.InnerMessage, Is.Null, "The error was built with no inner error.");
		}

		/// <summary>An error value in a column, which is the shape every window that lists errors reads.</summary>
		[Test]
		public void TestTheClientReadsAnErrorValueFromACursor()
		{
			ExecuteScript("create table ErrTbl { ID : Integer, E : Error, key { ID } };");
			ExecuteScript("insert table { row { 1 ID, Error('boom') E } } into ErrTbl;");

			ErrorShape throughClient = SelectError(ClientProcess, "select ErrTbl", "E");
			ErrorShape throughEngine = SelectError(EngineProcess, "select ErrTbl", "E");

			Assert.That(throughClient, Is.EqualTo(throughEngine), "The client stack and the engine must say the same thing about an error value in a column.");
			Assert.That(throughClient.Message, Is.EqualTo("boom"), "The client did not read the message the stored error was built with.");
		}

		/// <summary>
		/// A caught host error, whose inner error is a bare framework exception rather than a DataphorException - the
		/// ordinary case, not a corner one: TryExceptNode assigns whatever it caught to the error variable, and the
		/// debugger reads that same variable.
		/// </summary>
		[Test]
		public void TestTheClientReadsTheInnerErrorOfACaughtHostError()
		{
			ExecuteScript("create table CaughtTbl { ID : Integer, E : Error, key { ID } };");
			// Divided by a variable rather than by the literal 0, so that the division is the running program's and not
			// something the compiler could fold before the try is entered.
			ExecuteScript
			(
				@"begin
					var LZero := 0;
					try
						var LX := 1 div LZero;
					except
						on LE : Error do
							insert table { row { 1 ID, LE E } } into CaughtTbl;
					end;
				end;"
			);

			ErrorShape throughClient = SelectError(ClientProcess, "select CaughtTbl", "E");
			ErrorShape throughEngine = SelectError(EngineProcess, "select CaughtTbl", "E");

			Assert.That(throughClient, Is.EqualTo(throughEngine), "The client stack and the engine must say the same thing about a caught host error.");
			// The inner error is the half BOP could never carry, and a conveyor that dropped it would still agree with
			// the engine on the other three fields.
			Assert.That(throughClient.InnerMessage, Is.Not.Null, "The client lost the inner error of a caught host error.");
			Assert.That(throughClient.InnerMessage, Is.Not.Empty, "The client read an inner error with no message.");
		}

		/// <summary>What a System.Error value's D4 representation exposes, with the inner error named by its message.</summary>
		private readonly record struct ErrorShape(string Severity, int Code, string Message, string InnerMessage);

		/// <summary>
		/// Describes the exception that is an error value's native representation the way D4 describes it.
		/// </summary>
		/// <remarks>
		/// The fallbacks for an exception that is not a DataphorException are the accessor nodes' own
		/// (SystemErrorReadSeverityNode and SystemErrorReadCodeNode in Runtime.Instructions/SystemNodes.cs): severity
		/// Application and code 500000. Read here rather than through D4 because D4 reads the value on the server, which
		/// is the side that was never broken - the point is what the *client* made of the bytes it was sent.
		/// </remarks>
		private static ErrorShape ShapeOf(object nativeValue)
		{
			Exception exception = (Exception)nativeValue;
			DataphorException dataphorException = exception as DataphorException;
			return
				new ErrorShape
				(
					(dataphorException == null ? ErrorSeverity.Application : dataphorException.Severity).ToString(),
					dataphorException == null ? DataphorException.ApplicationError : dataphorException.Code,
					exception.Message,
					exception.InnerException == null ? null : exception.InnerException.Message
				);
		}

		private static ErrorShape EvaluateError(IServerProcess process, string expression)
		{
			using (IDataValue value = process.Evaluate(expression, null))
				return ShapeOf(value.AsNative);
		}

		private static ErrorShape SelectError(IServerProcess process, string expression, string columnName)
		{
			IServerCursor cursor = process.OpenCursor(expression, null);
			try
			{
				Assert.That(cursor.Next(), Is.True, "The cursor gave no row to read the error value from.");
				using (IRow row = cursor.Select())
					return ShapeOf(row[columnName]);
			}
			finally
			{
				process.CloseCursor(cursor);
			}
		}
	}
}
