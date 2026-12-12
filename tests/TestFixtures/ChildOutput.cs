/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Text;

namespace Alphora.Dataphor.TestFixtures
{
	/// <summary>What a child process wrote to its standard output and standard error, captured as it arrived.</summary>
	/// <remarks>
	/// <para>
	/// Shared by every child this project starts, which differ in how they stop and in the one line each waits for but
	/// not in this: all are drained from the moment they start (a child that fills a pipe buffer nobody reads stops),
	/// all are appended to from a thread that is not the test's, and everything any of them said belongs in the message
	/// of a failing assertion. A further child mode therefore costs no copy of it.
	/// </para>
	/// <para>
	/// Nested in <see cref="OutOfProcessInstance"/>, whose two children were its only callers, until
	/// <see cref="ShippedHostInstance"/> became a third.
	/// </para>
	/// </remarks>
	internal sealed class ChildOutput
	{
		private readonly object _syncHandle = new object();
		private readonly StringBuilder _output = new StringBuilder();
		private readonly StringBuilder _error = new StringBuilder();

		/// <summary>Captures one line of standard output; null, which is how the reader says the stream ended, is ignored.</summary>
		public void AppendOutput(string line)
		{
			Append(_output, line);
		}

		/// <summary>Captures one line of standard error; null, which is how the reader says the stream ended, is ignored.</summary>
		public void AppendError(string line)
		{
			Append(_error, line);
		}

		private void Append(StringBuilder lines, string line)
		{
			if (line == null)
				return;

			lock (_syncHandle)
				lines.AppendLine(line);
		}

		/// <summary>A failing assertion's message: the problem, what the child was and what became of it, and all it said.</summary>
		/// <param name="what">What to call the child in the message - "test server process", "client process".</param>
		/// <param name="path">The program the child is running, which only the class that started it can say.</param>
		/// <param name="state">What became of it, which only the class that started it can say.</param>
		public string Diagnostic(string problem, string what, string path, string state)
		{
			lock (_syncHandle)
				return String.Format
				(
					"{0}{1}The {2} ({3}) {4}.{1}Its standard output:{1}{5}Its standard error:{1}{6}",
					problem,
					Environment.NewLine,
					what,
					path,
					state,
					_output,
					_error
				);
		}
	}
}
