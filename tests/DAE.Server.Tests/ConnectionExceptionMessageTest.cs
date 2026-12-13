/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Connection;
using Alphora.Dataphor.DAE.Contracts;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// Every error raised by the connection layer is a <see cref="ConnectionException"/>, and that class optionally
	/// carries the SQL statement that failed. These tests pin the two things that made its messages misreport what
	/// happened: a call passing one string bound the statement-taking overload rather than supplying the message's
	/// parameter, so the parameter the message exists to name came out as a raw placeholder and was reported as the SQL
	/// command instead; and the detail text's guard compared the statement against the empty string rather than testing
	/// for null, so an error raised with no statement at all still claimed a SQL command was executing.
	/// </summary>
	/// <remarks>
	/// The calls below are written exactly as the connection classes write them - a bare string argument, unboxed and
	/// uncast. That is the point of the test: what is being pinned is which constructor overload the C# compiler picks
	/// for that call shape. Casting an argument to <c>object</c>, or passing an explicit <c>object[]</c>, would force
	/// the right overload and so test nothing. The exception class over plain arguments is the lowest layer that shows
	/// the behaviour - no engine, no connection and no database is involved.
	/// </remarks>
	[TestFixture]
	public class ConnectionExceptionMessageTest
	{
		/// <summary>
		/// The shape the seven call sites in the connection classes use: the error code and the one detail the message
		/// names, passed as a bare string. A null <c>Statement</c> is asserted as well, because that - rather than the
		/// rendered text alone - is what says the message-parameter overload bound and not the statement one.
		/// </summary>
		[Test]
		public void AnErrorWithOneStringParameterRendersItIntoTheMessage()
		{
			var unknownType = new ConnectionException(ConnectionException.Codes.UnknownSQLDataType, "SQLByteArrayType");

			Assert.That(unknownType.Message, Is.EqualTo(@"Unknown SQL data type class ""SQLByteArrayType""."));
			Assert.That(unknownType.Statement, Is.Null);

			var nonDeferred = new ConnectionException(ConnectionException.Codes.NonDeferredDataType, "nvarchar");

			Assert.That(nonDeferred.Message, Is.EqualTo(@"Source data type ""nvarchar"" does not support deferred reading."));
			Assert.That(nonDeferred.Statement, Is.Null);
		}

		/// <summary>
		/// A message taking two parameters, the second of which is not a string. This call used to bind an overload
		/// taking a statement and a parameter list, which rendered the message against the wrong argument list and threw
		/// <see cref="FormatException"/> from inside the constructor - so raising this error would have raised a
		/// different one and lost the original. It is also the only coverage any two-parameter message in this class has.
		/// </summary>
		[Test]
		public void AnErrorWithTwoParametersRendersBothIntoTheMessage()
		{
			var overflow = new ConnectionException(ConnectionException.Codes.StringParameterOverflow, "P1", 10);

			Assert.That(overflow.Message, Is.EqualTo(@"String value exceeds length (10) of parameter ""P1""."));
			Assert.That(overflow.Statement, Is.Null);
		}

		/// <summary>
		/// A connection error that does not happen while executing anything must not say that it did. One code is enough:
		/// ConnectionBusy, ConnectionClosed and NoTransactionInProgress all reach the same single detail code path.
		/// </summary>
		[Test]
		public void AnErrorRaisedWithNoStatementReportsNoSQLCommand()
		{
			var busy = new ConnectionException(ConnectionException.Codes.ConnectionBusy);

			Assert.That(busy.Statement, Is.Null);
			Assert.That(busy.GetDetails(), Does.Not.Contain("SQL command"));
		}

		/// <summary>
		/// The one statement-taking constructor that survives still reports its statement. Asserted rather than left to
		/// the type checker because a careless re-removal of that overload would not fail to compile: the call would
		/// silently re-bind to the parameter-list overload and the statement would vanish from the error.
		/// </summary>
		[Test]
		public void AnErrorRaisedWithAStatementStillReportsIt()
		{
			var failed =
				new ConnectionException
				(
					ConnectionException.Codes.SQLException,
					ErrorSeverity.Application,
					new InvalidOperationException("the provider failed"),
					"select 1 from Foo"
				);

			Assert.That(failed.Statement, Is.EqualTo("select 1 from Foo"));
			Assert.That(failed.GetDetails(), Does.Contain("select 1 from Foo"));
		}

		/// <summary>
		/// Why that constructor is kept at all: an error raised against a remote server reaches the client as a
		/// <see cref="DataphorFault"/>, and the statement crosses in a field of its own rather than inside the message,
		/// to be rebuilt through the constructor that takes the whole fault. Nothing else held that round trip -
		/// <c>DataphorFaultChainTest</c> drives the same utility over the levels of a chain and never over a
		/// <see cref="ConnectionException"/> - so either half of the crossing could be dropped and only a reader of the
		/// error on a client would find out.
		/// </summary>
		[Test]
		public void AStatementSurvivesTheCrossingToAClient()
		{
			var raised =
				new ConnectionException
				(
					ConnectionException.Codes.SQLException,
					ErrorSeverity.Application,
					new InvalidOperationException("the provider failed"),
					"select 1 from Foo"
				);

			var received = DataphorFaultUtility.FaultToException(DataphorFaultUtility.ExceptionToFault(raised)) as ConnectionException;

			Assert.That(received, Is.Not.Null, "the fault came back as something other than a ConnectionException");
			Assert.That(received.Statement, Is.EqualTo("select 1 from Foo"));
			Assert.That(received.GetDetails(), Does.Contain("select 1 from Foo"));
		}
	}
}
