/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
#define INVERTEXCEPTIONDESCRIPTIONS

using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Text;

namespace Alphora.Dataphor
{
	public class AssertionException : Exception
	{
		public AssertionException(string message, params object[] arguments) : base(String.Format(message, arguments)) {}
		public AssertionException(string message, Exception inner, params object[] arguments) : base(String.Format(message, arguments), inner) {}
	}

	/// <summary> Error handling routines. </summary>
	public sealed class Error
	{
		/// <summary> Warns the developer of a non-critical condition. </summary>
		/// <remarks> Warn is only called if DEBUG is defined. </remarks>
		[System.Diagnostics.Conditional("DEBUG")]
		public static void Warn(string message, params object[] arguments)
		{
			System.Diagnostics.Trace.WriteLine(String.Format(message, arguments));
		}

		/// <summary> Throws an "internal error" assertion exception for an unexpected critical condition. </summary>
		public static void Fail(string message, params object[] arguments)
		{
			throw new AssertionException("Internal Error: {0}", String.Format(message, arguments));
		}

		/// <summary> Warns the developer of a non-critical condition. </summary>
		/// <remarks> AssertWarn is only called if DEBUG is defined. </remarks>
		[System.Diagnostics.Conditional("DEBUG")]
		public static void AssertWarn(bool condition, string message, params object[] arguments)
		{
			if (!condition)
				Warn(message, arguments);
		}

		/// <summary> Throws an "internal error" assertion exception for an unexpected critical condition. </summary>
		public static void AssertFail(bool condition, string message, params object[] arguments)
		{
			if (!condition)
				Fail(message, arguments);
		}

		/// <summary> Throws an "internal error" assertion exception for an unexpected critical condition. </summary>
		/// <remarks> DebugAssertFail is only called if DEBUG is defined. </remarks>
		[System.Diagnostics.Conditional("DEBUG")]
		public static void DebugAssertFail(bool condition, string message, params object[] arguments)
		{
			if (!condition)
				Fail(message, arguments);
		}
	}

	/// <summary> Sundry exception related utilitary routines. </summary>
	public sealed class ExceptionUtility
	{
		private static void InternalBriefDescription(StringBuilder builder, Exception exception)
		{
			if (exception.InnerException != null)
				InternalBriefDescription(builder, exception.InnerException);
				
			if (builder.Length > 0)
				builder.Append("\r\n----\r\n");
			builder.Append(exception.Message);
		}
		
		/// <summary> Builds a string containing a brief description of a given exception. </summary>
		public static string BriefDescription(Exception exception)
		{
			#if INVERTEXCEPTIONDESCRIPTIONS
			StringBuilder builder = new StringBuilder();
			InternalBriefDescription(builder, exception);
			return builder.ToString();
			#else
			Exception current = exception;
			while (current != null)
			{
				if (builder.Length > 0)
					builder.Append("; ");
				builder.Append(current.Message);
				current = current.InnerException;
			}
			return builder.ToString();
			#endif
		}
		
		private static void InternalDetailedDescription(StringBuilder builder, Exception exception, HashSet<Exception> described)
		{
			described.Add(exception);
			if (exception.InnerException != null)
				InternalDetailedDescription(builder, exception.InnerException, described);
				
			if (builder.Length > 0)
				builder.Append("\r\n");

			DataphorException dataphorException = exception as DataphorException;
			if (dataphorException != null)
			{
				builder.AppendFormat("{0}:{1} --->\r\n{2}", dataphorException.Severity.ToString(), dataphorException.Code.ToString(), dataphorException.Message);
				string details = dataphorException.GetDetails();
				if (details != String.Empty)
					builder.AppendFormat("\r\n---- Details ----\r\n{0}", details);
				details = dataphorException.GetServerContext();
				if (details != String.Empty)
					builder.AppendFormat("\r\n---- Server Context ----\r\n{0}", details);
				else
					AppendStackTrace(builder, exception);
			}
			else
			{
				builder.AppendFormat("{0} --->\r\n{1}", exception.GetType().Name, exception.Message);
				AppendStackTrace(builder, exception);
			}

			// An attachment already described - the exception itself, or one an attachment cycle leads back to - is
			// left out rather than described again, so a cycle ends.
			foreach (Exception cleanupFailure in GetCleanupFailures(exception))
				if (!described.Contains(cleanupFailure))
				{
					builder.Append("\r\n---- While cleaning up afterwards ----");
					InternalDetailedDescription(builder, cleanupFailure, described);
				}
		}

		private static void AppendStackTrace(StringBuilder builder, Exception exception)
		{
			if (exception.StackTrace != null)
				builder.AppendFormat("\r\n---- Stack Trace ----\r\n{0}", exception.StackTrace);
		}

		/// <summary> Builds a string containing a detailed description of a given exception. </summary>
		/// <remarks> Each level is followed by the cleanup failures attached to it (see <see cref="AttachCleanupFailure"/>). </remarks>
		public static string DetailedDescription(Exception exception)
		{
			#if INVERTEXCEPTIONDESCRIPTIONS
			StringBuilder builder = new StringBuilder();
			// Compared by identity, whatever Equals an exception type overrides; this namespace's own ReferenceEqualityComparer hashes through GetHashCode, which a type can override too.
			InternalDetailedDescription(builder, exception, new HashSet<Exception>(System.Collections.Generic.ReferenceEqualityComparer.Instance));
			return builder.ToString();
			#else
			try
			{
				return exception.ToString();
			}
			catch
			{
				return BriefDescription(exception);
			}
			#endif
		}
		
		public static string StringsToCommaList(List<string> strings)
		{
			StringBuilder builder = new StringBuilder();
			for (int index = 0; index < strings.Count; index++)
			{
				if (index > 0)
					builder.Append(", ");
				builder.AppendFormat(@"""{0}""", strings[index]);
			}
			return builder.ToString();
		}
		
		public static string StringsToCommaList(string[] strings)
		{
			StringBuilder builder = new StringBuilder();
			for (int index = 0; index < strings.Length; index++)
			{
				if (index > 0)
					builder.Append(", ");
				builder.AppendFormat(@"""{0}""", strings[index]);
			}
			return builder.ToString();
		}
		
		public static string StringsToList(List<string> strings)
		{
			StringBuilder builder = new StringBuilder();
			for (int index = 0; index < strings.Count; index++)
				builder.AppendFormat(@"{0}", strings[index]);
			return builder.ToString();
		}
		
		public static string StringsToList(string[] strings)
		{
			StringBuilder builder = new StringBuilder();
			for (int index = 0; index < strings.Length; index++)
				builder.AppendFormat(@"{0}", strings[index]);
			return builder.ToString();
		}
		
		public static void AppendMessage(StringBuilder builder, int indent, Exception exception)
		{
			for (int index = 0; index < indent; index++)
				builder.Append("\t");
				
			#if USEDETAILEDEXCEPTIONDESCRIPTION
			builder.AppendLine(ExceptionUtility.DetailedDescription(exception));
			#else
			builder.AppendLine(exception.Message);
			#endif
			if (exception.InnerException != null)
				AppendMessage(builder, indent + 1, exception.InnerException);
		}
		
		public static void AppendMessage(StringBuilder builder, int indent, string message)
		{
			for (int index = 0; index < indent; index++)
				builder.Append("\t");

			builder.AppendLine(message);
		}

		/// <summary>
		/// For a method that decides what a caught exception is passed on as: if <paramref name="passedOn"/> is
		/// <paramref name="caught"/> itself, rethrows it here, keeping the stack it was thrown with; otherwise returns
		/// <paramref name="passedOn"/>, a replacement, for the caller to throw.
		/// </summary>
		/// <remarks>
		/// <c>throw caught;</c> on an exception that has already been thrown restarts its stack at that line, losing every
		/// frame between the fault and the catch; a bare <c>throw;</c> keeps them but is only available inside the catch
		/// itself. The rethrow here appends the current frames after a <c>--- End of stack trace from previous location ---</c>
		/// line. A replacement starts its own stack where the caller throws it, and keeps the caught exception, with its
		/// stack, as its inner exception.
		/// </remarks>
		// NOTE: the kept stack runs through every plan node frame down to the fault, which D4 call depth (MaxCallDepth) bounds; if a deep recursion ever makes a server context or stack trace unwieldy in the client dialog or the log, cap it where it is shown (DataphorFaultUtility.ExceptionToFault, DetailedDescription), not by dropping the stack here.
		public static Exception RethrowIfUnchanged(Exception caught, Exception passedOn)
		{
			if (Object.ReferenceEquals(passedOn, caught))
				ExceptionDispatchInfo.Throw(caught);
			return passedOn;
		}

		// The key in Exception.Data under which the cleanup failures attached to an exception are kept, as a List<Exception>.
		private const string CleanupFailuresKey = "Alphora.Dataphor.CleanupFailures";

		/// <summary> Runs <paramref name="work"/>, then <paramref name="cleanup"/> however the work ended. </summary>
		/// <remarks>
		/// If the work fails, its exception propagates unchanged, with its stack. If the cleanup then fails too, the
		/// cleanup's exception is attached to the work's (see <see cref="AttachCleanupFailure"/>) and handed to
		/// <paramref name="reportCleanupFailure"/>, rather than replacing it as a <c>finally</c> block would. If the work
		/// succeeds, a failure of the cleanup propagates as it is: it is then the only error.
		/// </remarks>
		public static void RunThenCleanup(Action work, Action cleanup, Action<Exception> reportCleanupFailure = null)
		{
			// A catch and not a finally: only a catch can see which exception is in flight, and `throw;` inside it keeps that exception's stack.
			try
			{
				work();
			}
			catch (Exception failure)
			{
				CleanupAfterFailure(failure, cleanup, reportCleanupFailure);
				throw;
			}
			cleanup();
		}

		/// <summary> Runs <paramref name="work"/> and returns its result, running <paramref name="cleanup"/> however the work ended. </summary>
		/// <remarks> The rule is <see cref="RunThenCleanup(Action, Action, Action{Exception})"/>'s. </remarks>
		public static T RunThenCleanup<T>(Func<T> work, Action cleanup, Action<Exception> reportCleanupFailure = null)
		{
			T result;
			try
			{
				result = work();
			}
			catch (Exception failure)
			{
				CleanupAfterFailure(failure, cleanup, reportCleanupFailure);
				throw;
			}
			cleanup();
			return result;
		}

		/// <summary>
		/// For a catch block that cleans up and then rethrows: runs <paramref name="cleanup"/>, and attaches any failure of
		/// it to <paramref name="failure"/> and hands it to <paramref name="reportCleanupFailure"/>. Never throws.
		/// </summary>
		public static void CleanupAfterFailure(Exception failure, Action cleanup, Action<Exception> reportCleanupFailure = null)
		{
			try
			{
				cleanup();
			}
			catch (Exception cleanupFailure)
			{
				// A cleanup that rethrows a stored error can throw the very exception in flight, which is no second failure.
				if (!Object.ReferenceEquals(cleanupFailure, failure))
				{
					AttachCleanupFailure(failure, cleanupFailure);
					ReportCleanupFailure(reportCleanupFailure, cleanupFailure);
				}
			}
		}

		/// <summary>
		/// Records <paramref name="cleanupFailure"/> on <paramref name="failure"/> as a failure that happened while cleaning
		/// up after it, so that whatever shows <paramref name="failure"/> in detail shows it too. Never throws.
		/// </summary>
		/// <remarks>
		/// The record is kept in <see cref="Exception.Data"/>, in this process only: no fault contract carries it, so an
		/// exception that crosses the wire arrives without it. Where it cannot be kept, the cleanup failure is written to
		/// the trace instead, because this runs while an error is already in flight and must not replace it.
		/// </remarks>
		public static void AttachCleanupFailure(Exception failure, Exception cleanupFailure)
		{
			if (cleanupFailure == null || Object.ReferenceEquals(cleanupFailure, failure))
				return;

			// NOTE: a DataphorException copy constructor (DataphorException(Exception) and its subclasses') flattens an exception into a new one without its Data, so an attachment on the exception it copies is lost; if a lost attachment is ever reported, have the copy constructor carry CleanupFailuresKey over.
			try
			{
				IDictionary data = failure?.Data;
				if (data != null && !data.IsReadOnly)
				{
					object recorded = data[CleanupFailuresKey];
					if (recorded == null)
					{
						data[CleanupFailuresKey] = new List<Exception> { cleanupFailure };
						return;
					}

					if (recorded is List<Exception> cleanupFailures)
					{
						cleanupFailures.Add(cleanupFailure);
						return;
					}
				}
			}
			catch
			{
				// Data refused the record; fall through to the trace.
			}

			TraceCleanupFailure(cleanupFailure);
		}

		/// <summary> The cleanup failures recorded on <paramref name="exception"/>, oldest first; empty when there are none. Never throws. </summary>
		public static IReadOnlyList<Exception> GetCleanupFailures(Exception exception)
		{
			try
			{
				if (exception?.Data?[CleanupFailuresKey] is List<Exception> cleanupFailures)
					return cleanupFailures.ToArray();
			}
			catch
			{
				// An exception type whose Data throws has no attachments to show.
			}
			return Array.Empty<Exception>();
		}

		private static void ReportCleanupFailure(Action<Exception> reportCleanupFailure, Exception cleanupFailure)
		{
			if (reportCleanupFailure == null)
				return;

			try
			{
				reportCleanupFailure(cleanupFailure);
			}
			catch
			{
				TraceCleanupFailure(cleanupFailure);
			}
		}

		private static void TraceCleanupFailure(Exception cleanupFailure)
		{
			try
			{
				System.Diagnostics.Trace.WriteLine(String.Format("Failure while cleaning up after another failure:\r\n{0}", DetailedDescription(cleanupFailure)));
			}
			catch
			{
				// The trace is the last place left to put it.
			}
		}
	}

	/// <summary>
	/// Runs a sequence of cleanup steps that must all run, and reports the first of their failures with every later one
	/// attached to it (see <see cref="ExceptionUtility.AttachCleanupFailure"/>).
	/// </summary>
	public sealed class CleanupErrors
	{
		/// <summary> Runs <paramref name="step"/>; a failure of it is recorded, not thrown. </summary>
		public void Run(Action step)
		{
			try
			{
				step();
			}
			catch (Exception exception)
			{
				Add(exception);
			}
		}

		/// <summary> Records <paramref name="exception"/>: the first one recorded becomes <see cref="Exception"/>, and each later one is attached to it. </summary>
		public void Add(Exception exception)
		{
			if (exception == null)
				return;

			if (_exception == null)
				_exception = exception;
			else
				ExceptionUtility.AttachCleanupFailure(_exception, exception);
		}

		private Exception _exception;
		/// <summary> The first failure recorded; null when nothing failed. </summary>
		public Exception Exception { get { return _exception; } }

		/// <summary> Throws <see cref="Exception"/> if anything failed, keeping the stack it was first thrown with. </summary>
		public void ThrowIfAny()
		{
			if (_exception != null)
				ExceptionDispatchInfo.Throw(_exception);
		}
	}
}
