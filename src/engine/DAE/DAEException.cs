/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
using System;
using System.Resources;
using System.Reflection;

namespace Alphora.Dataphor.DAE
{
	// Base exception class for all exceptions thrown by the DAE.
	// Exception classes deriving from this class should be marked serializable, and provide a serializable constructor.
	public abstract class DAEException : DataphorException
	{
		// Constructors
		protected DAEException(ResourceManager resourceManager, int errorCode, ErrorSeverity severity, Exception innerException, params object[] paramsValue) : base(resourceManager, errorCode, severity, innerException, paramsValue) {}
		protected DAEException(ErrorSeverity severity, int code, string message, string details, string serverContext, DataphorException innerException) 
			: base(severity, code, message, details, serverContext, innerException)
		{
		}
	}

	public interface ILocatedException
	{
		int Line { get; set; }
		int LinePos { get; set; }
	}
	
	public interface ILocatorException : ILocatedException
	{
		string Locator { get; set; }
	}

	/// <summary>An exception that can carry the source text the error came from.</summary>
	public interface IContextException
	{
		/// <summary>The source around the position this error was raised at, as text to show a person; null where none was available.</summary>
		string Context { get; set; }
	}

	public static class LocatedExceptionExtensions
	{
		public static void SetLocator(this Exception exception, Alphora.Dataphor.DAE.Debug.DebugLocator locator)
		{
			ILocatorException locatorException = exception as ILocatorException;
			if (locatorException != null)
			{
                if (locator != null && (String.IsNullOrEmpty(locatorException.Locator) || locatorException.Locator == locator.Locator))
				{
					locatorException.Locator = locator.Locator;
					// An error with no line stays without one, rather than being given a line of the document that nothing failed on.
					if (locatorException.Line >= 1)
					{
						var position = new Alphora.Dataphor.DAE.Debug.DebugLocator(locator, locatorException.Line, locatorException.LinePos);
						locatorException.Line = position.Line;
						locatorException.LinePos = position.LinePos;
					}
				}
				else
					locatorException.Locator = null;
			}
		}

		/// <summary>Details with the source the error came from after them, in the one wording every exception type shows it in.</summary>
		/// <remarks>
		/// Appended rather than substituted, so that details the exception already carried are not dropped. GetDetails() is the
		/// single place the source has to reach: both client dialogs and the D4 operator
		/// System.Diagnostics.GetDetailedErrorDescription print it through ExceptionUtility.DetailedDescription.
		/// </remarks>
		public static string AppendContext(string details, string context)
		{
			if (String.IsNullOrEmpty(context))
				return details;

			if (String.IsNullOrEmpty(details))
				return "Source:\r\n" + context;

			return details + "\r\n\r\nSource:\r\n" + context;
		}
	}
}
