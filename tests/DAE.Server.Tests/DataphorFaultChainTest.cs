/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Contracts;
using Alphora.Dataphor.DAE.NativeCLI;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// Everything a server tells a client about a failure crosses as a <see cref="DataphorFault"/> built by
	/// <see cref="DataphorFaultUtility"/>, and a failure is a chain: an outer error saying what the server was doing over
	/// an inner one saying what actually went wrong. These tests drive chains whose levels mix Dataphor exceptions with
	/// foreign ones (a .NET runtime exception, or one from a third-party component a host-implemented operator called)
	/// through both directions of the translation and assert that the chain comes back the same length, level for level.
	/// </summary>
	/// <remarks>
	/// One shape-driven test rather than a case per instance: the defect this fixture was written for was the class "a
	/// level is dropped when the types in the chain are mixed", not any one chain. A foreign level is wrapped in a
	/// DataphorException on the way out, so it comes back reporting the application error code and severity Application
	/// rather than its own type - that is the design, pinned here as well, so that a change to it has to be deliberate.
	/// No engine and no connection: the utility is a static class over plain exceptions, which is the lowest layer that
	/// shows the behaviour.
	/// </remarks>
	[TestFixture]
	public class DataphorFaultChainTest
	{
		[TestCaseSource(nameof(ChainShapes))]
		public void ARoundTripKeepsEveryLevelOfAChain(Level[] levels)
		{
			Exception source = Build(levels);

			Exception result = DataphorFaultUtility.FaultToException(DataphorFaultUtility.ExceptionToFault(source));

			AssertChain(levels, result);
		}

		/// <summary>
		/// The list form - a plan's compiler warnings travel through it - is the second copy of the same wrapping, so it
		/// gets one case over a short list of mixed chains rather than the whole shape table again.
		/// </summary>
		[Test]
		public void ARoundTripOfAListKeepsEveryLevelOfEveryChain()
		{
			Level[][] shapes =
			{
				new[] { Foreign("first outer"), Dataphor("first inner", 101) },
				new[] { Dataphor("second outer", 102), Foreign("second middle"), Dataphor("second inner", 103) },
				new[] { Foreign("third only") }
			};

			List<Exception> results =
				DataphorFaultUtility.FaultsToExceptions
				(
					DataphorFaultUtility.ExceptionsToFaults(shapes.Select(Build))
				);

			Assert.That(results, Has.Count.EqualTo(shapes.Length), "the list gained or lost an entry");
			for (int index = 0; index < shapes.Length; index++)
				AssertChain(shapes[index], results[index]);
		}

		/// <summary>
		/// A level that recorded no server context on the server has none on the client: the stack the client threw the
		/// rebuilt error with is shown as a stack trace, never as the server's.
		/// </summary>
		[Test]
		public void AReceivedErrorDoesNotShowTheReceiversStackAsTheServerContext()
		{
			DataphorException sent = ThrowAndCatch(new DataphorException(ErrorSeverity.User, 101, "boom"));

			DataphorException received = ThrowAndCatch(RoundTrip(sent));

			Assert.That(received.GetServerContext(), Is.Empty);
			string description = ExceptionUtility.DetailedDescription(received);
			Assert.That(description, Does.Not.Contain("---- Server Context ----"));
			Assert.That(description, Does.Contain("---- Stack Trace ----\r\n" + received.StackTrace));
		}

		/// <summary>
		/// A server that relays another server's error - over a server link, say - passes on the server context it was given,
		/// whether it sends the error as it is or copies it first, and does not replace it with its own stack.
		/// </summary>
		[Test]
		public void ARelayedErrorKeepsTheOriginalServerContext()
		{
			const string originalContext = "   at Original.Server.Frame()";
			DataphorException sent = new DataphorException(ErrorSeverity.User, 101, "boom", null, originalContext, null);

			DataphorException relayed = ThrowAndCatch(RoundTrip(sent));
			DataphorException received = ThrowAndCatch(RoundTrip(relayed));

			Assert.That(received.GetServerContext(), Is.EqualTo(originalContext), "relayed as it is");
			Assert.That(new DataphorException(relayed).GetServerContext(), Is.EqualTo(originalContext), "copied");
			Assert.That(new DataphorException(relayed, null).GetServerContext(), Is.EqualTo(originalContext), "copied with an inner exception");
			Assert.That(ExceptionUtility.DetailedDescription(received), Does.Contain("---- Server Context ----\r\n" + originalContext));
		}

		/// <summary>
		/// The native interface sends the server's stack for every Dataphor error, recorded or not, unlike a DataphorFault. It is
		/// taken explicitly where the error is wrapped, because GetServerContext does not supply it.
		/// </summary>
		[Test]
		public void ANativeClientIsSentTheServersStack()
		{
			DataphorException raised = ThrowAndCatch(new DataphorException(ErrorSeverity.User, 101, "boom"));

			NativeCLIException received = NativeCLIFaultUtility.FaultToException(NativeCLIFaultUtility.ExceptionToFault(NativeCLIUtility.WrapException(raised)));

			Assert.That(raised.StackTrace, Is.Not.Empty);
			Assert.That(received.GetServerContext(), Is.EqualTo(raised.StackTrace));
		}

		private static DataphorException RoundTrip(DataphorException exception)
		{
			return DataphorFaultUtility.FaultToException(DataphorFaultUtility.ExceptionToFault(exception));
		}

		/// <summary>Gives the exception a stack trace, which it has only once it has been thrown.</summary>
		private static DataphorException ThrowAndCatch(DataphorException exception)
		{
			try
			{
				throw exception;
			}
			catch (DataphorException caught)
			{
				return caught;
			}
		}

		/// <summary>One level of a chain: how to build it, and what it must report once it has come back.</summary>
		public sealed class Level
		{
			public Level(string message, int expectedCode, ErrorSeverity expectedSeverity, string expectedClassName, Func<Exception, Exception> build)
			{
				Message = message;
				ExpectedCode = expectedCode;
				ExpectedSeverity = expectedSeverity;
				ExpectedClassName = expectedClassName;
				_build = build;
			}

			public string Message { get; }
			public int ExpectedCode { get; }
			public ErrorSeverity ExpectedSeverity { get; }
			public string ExpectedClassName { get; }

			private readonly Func<Exception, Exception> _build;

			/// <summary>Builds this level over an already-built inner exception, or over null for the innermost level.</summary>
			public Exception Build(Exception inner)
			{
				return _build(inner);
			}
		}

		private static IEnumerable<TestCaseData> ChainShapes()
		{
			yield return Shape("one Dataphor level", Dataphor("only", 101));
			yield return Shape("three Dataphor levels", Dataphor("top", 101), Dataphor("middle", 102), Dataphor("bottom", 103));
			yield return Shape("foreign outermost over a Dataphor inner", Foreign("outer"), Dataphor("inner", 101));
			yield return Shape("Dataphor outermost over a foreign inner", Dataphor("outer", 101), Foreign("inner"));
			yield return Shape("foreign over foreign", Foreign("outer"), Foreign("inner"));
			yield return Shape("Dataphor over foreign over Dataphor", Dataphor("top", 101), Foreign("middle"), Dataphor("bottom", 102));
			yield return Shape("foreign over Dataphor over foreign", Foreign("top"), Dataphor("middle", 101), Foreign("bottom"));
			yield return Shape("foreign over a typed Dataphor inner", Foreign("outer"), TypedDataphor("inner", 101));
		}

		private static TestCaseData Shape(string name, params Level[] levels)
		{
			return new TestCaseData((object)levels).SetArgDisplayNames(name);
		}

		/// <summary>A Dataphor exception, which crosses as itself and keeps its own code and severity.</summary>
		private static Level Dataphor(string message, int code)
		{
			return
				new Level
				(
					message,
					code,
					ErrorSeverity.User,
					"DataphorException",
					inner =>
						inner == null
							? new DataphorException(ErrorSeverity.User, code, message)
							: new DataphorException(ErrorSeverity.User, code, message, inner)
				);
		}

		/// <summary>
		/// A Dataphor exception of a derived type, so that the switch on the class name in the other direction is driven
		/// across a wrapped level and not only at the root of a chain. Its six-argument constructor takes a
		/// DataphorException inner, so this level is only ever built innermost.
		/// </summary>
		private static Level TypedDataphor(string message, int code)
		{
			return
				new Level
				(
					message,
					code,
					ErrorSeverity.User,
					"ServerException",
					inner =>
						inner == null
							? new ServerException(ErrorSeverity.User, code, message, null, null, null)
							: throw new InvalidOperationException("a typed Dataphor level can only be built innermost")
				);
		}

		/// <summary>
		/// Anything that is not a Dataphor exception. It is wrapped on the way out, so it comes back as a
		/// DataphorException reporting the application error code and severity Application, keeping only its message.
		/// </summary>
		private static Level Foreign(string message)
		{
			return
				new Level
				(
					message,
					DataphorException.ApplicationError,
					ErrorSeverity.Application,
					"DataphorException",
					inner =>
						inner == null
							? new InvalidOperationException(message)
							: new InvalidOperationException(message, inner)
				);
		}

		/// <summary>Builds the chain described outermost-first, by building the innermost level first.</summary>
		private static Exception Build(Level[] levels)
		{
			Exception result = null;
			for (int index = levels.Length - 1; index >= 0; index--)
				result = levels[index].Build(result);
			return result;
		}

		private static void AssertChain(Level[] expected, Exception actual)
		{
			List<Exception> actualLevels = new List<Exception>();
			for (Exception current = actual; current != null; current = current.InnerException)
				actualLevels.Add(current);

			Assert.That
			(
				actualLevels.Count,
				Is.EqualTo(expected.Length),
				() => String.Format("the chain changed length: expected {0}, got {1}", Describe(expected), Describe(actualLevels))
			);

			for (int index = 0; index < expected.Length; index++)
			{
				Level level = expected[index];
				Exception actualLevel = actualLevels[index];
				string where = String.Format("level {0} of {1}", index, Describe(expected));

				Assert.That(actualLevel, Is.InstanceOf<DataphorException>(), where);
				Assert.That(actualLevel.GetType().Name, Is.EqualTo(level.ExpectedClassName), where);
				Assert.That(actualLevel.Message, Is.EqualTo(level.Message), where);
				Assert.That(((DataphorException)actualLevel).Code, Is.EqualTo(level.ExpectedCode), where);
				Assert.That(((DataphorException)actualLevel).Severity, Is.EqualTo(level.ExpectedSeverity), where);
			}
		}

		private static string Describe(IEnumerable<Level> levels)
		{
			StringBuilder result = new StringBuilder();
			foreach (Level level in levels)
				result.AppendFormat("[{0}:{1}]", level.ExpectedClassName, level.Message);
			return result.ToString();
		}

		private static string Describe(IEnumerable<Exception> exceptions)
		{
			StringBuilder result = new StringBuilder();
			foreach (Exception exception in exceptions)
				result.AppendFormat("[{0}:{1}]", exception.GetType().Name, exception.Message);
			return result.ToString();
		}
	}
}
