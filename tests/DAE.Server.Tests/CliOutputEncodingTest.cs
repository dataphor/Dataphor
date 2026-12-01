/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

using NUnit.Framework;

using Alphora.Dataphor.Cli;
using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>What encoding the dataphor program's output streams carry, measured on the built program.</summary>
	/// <remarks>
	/// <para>
	/// The one thing about this program that <c>Program.Run</c> cannot show, which is how every other case drives it: the
	/// encoding belongs to the process's console, and a fixture that drove the command line in this process would supply
	/// writers of its own and change the test host's console if it set one. So this is the built program with both streams
	/// redirected, reading what it wrote as bytes.
	/// </para>
	/// <para>
	/// The cheapest command line that puts text into a stream at all: a script file that is not there is reported before
	/// anything connects, so no engine is started and nothing of this machine's is read.
	/// </para>
	/// </remarks>
	// [Parallelizable]: the one case starts no engine in this process and shares nothing with another fixture - the
	// program it drives is a child process with a temporary directory of its own.
	[Parallelizable(ParallelScope.Self)]
	[TestFixture]
	public class CliOutputEncodingTest
	{
		/// <summary>Two characters a console code page cannot carry: one it maps to another byte, one it loses outright.</summary>
		/// <remarks>
		/// Measured 2026-11-30, before <c>Program.Main</c> set the encoding: in code page 850 the e-acute reached a
		/// redirected stream as the single byte 0x82 and the euro sign as a question mark - a character destroyed rather
		/// than reported. What that cost is the round trip the user's guide documents, <c>catalog export ... &gt; file.d4</c>
		/// read back by <c>catalog rebuild --script</c>: <c>--output-file</c> writes UTF-8 itself, so the same export by the
		/// two routes disagreed on its own bytes.
		/// </remarks>
		// Spelled as escapes rather than as the characters: this case is about bytes, and nobody reading it should have
		// to trust their editor's encoding to know which two characters it means.
		private const string OutsideEveryCodePage = "caf\u00e9\u20ac";

		private const string ProgramFileName = "dataphor.exe";

		/// <summary>How long the program is given to write what it writes and go.</summary>
		private const int ExitTimeoutMilliseconds = 60000;

		[Test]
		public void TheProgramWritesItsOutputAsUtf8WithNoByteOrderMark()
		{
			string directory = TestEnvironment.NewDirectory("CliOutputEncoding");
			try
			{
				// Named rather than created: what is wanted is the report of a file that is not there, which quotes the path.
				string script = Path.Combine(directory, OutsideEveryCodePage + ".d4");

				byte[] output;
				byte[] error;
				int exitCode = Run(new string[] { "catalog", "rebuild", "--script", script }, out output, out error);

				Assert.That(exitCode, Is.EqualTo(ExitCode.Failure), Diagnosis(output, error));
				Assert.That(error.Length, Is.GreaterThan(0), "the program reported nothing, so this case proves nothing about its bytes");

				// Standard error is the stream this command line writes to; standard output is governed by the same setting,
				// Console rebuilding both of its writers when the output encoding is set.
				Assert.That
				(
					Find(error, Encoding.UTF8.GetBytes(OutsideEveryCodePage)),
					Is.GreaterThanOrEqualTo(0),
					"the program did not write the path it was given as UTF-8: " + Diagnosis(output, error)
				);

				// A mark at the head of a redirected stream is a byte the caller did not ask for, and one that a D4 script
				// fed back to "catalog rebuild --script" would carry into the first batch.
				Assert.That
				(
					Find(error, new byte[] { 0xEF, 0xBB, 0xBF }),
					Is.Not.EqualTo(0),
					"the program wrote a byte-order mark at the head of a redirected stream: " + Diagnosis(output, error)
				);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		/// <summary>Runs the built program and hands back what it wrote on each stream, as bytes.</summary>
		/// <remarks>
		/// Bytes and not text: a <see cref="StreamReader"/> over the pipe would decode them with an encoding of this test's
		/// choosing, which is the thing under test. Both streams are drained at once, on a thread each, because a child that
		/// fills the pipe nobody is reading stops there.
		/// </remarks>
		private static int Run(string[] args, out byte[] output, out byte[] error)
		{
			ProcessStartInfo startInfo = new ProcessStartInfo(Path.Combine(TestFixtureEnvironment.BinDirectory, ProgramFileName));
			foreach (string argument in args)
				startInfo.ArgumentList.Add(argument);
			startInfo.UseShellExecute = false;
			startInfo.CreateNoWindow = true;
			startInfo.RedirectStandardOutput = true;
			startInfo.RedirectStandardError = true;

			using (Process program = Process.Start(startInfo))
			{
				byte[] errorBytes = null;
				Thread errorReader = new Thread(delegate() { errorBytes = ReadToEnd(program.StandardError.BaseStream); });
				errorReader.IsBackground = true;
				errorReader.Start();

				output = ReadToEnd(program.StandardOutput.BaseStream);
				if (!errorReader.Join(ExitTimeoutMilliseconds))
				{
					program.Kill(true);
					Assert.Fail(String.Format("{0} did not finish writing within {1} ms", ProgramFileName, ExitTimeoutMilliseconds));
				}
				error = errorBytes;

				// Both streams are at their end by here, so the process has closed them; the wait only collects its code.
				program.WaitForExit();
				return program.ExitCode;
			}
		}

		private static byte[] ReadToEnd(Stream stream)
		{
			using (MemoryStream result = new MemoryStream())
			{
				stream.CopyTo(result);
				return result.ToArray();
			}
		}

		/// <summary>Where <paramref name="what"/> first occurs in <paramref name="within"/>, or -1.</summary>
		private static int Find(byte[] within, byte[] what)
		{
			for (int start = 0; start <= (within.Length - what.Length); start++)
			{
				int index = 0;
				while ((index < what.Length) && (within[start + index] == what[index]))
					index++;
				if (index == what.Length)
					return start;
			}
			return -1;
		}

		/// <summary>What to put in a failing assertion: both streams, read as UTF-8 and as their bytes.</summary>
		private static string Diagnosis(byte[] output, byte[] error)
		{
			return
				String.Format
				(
					"standard output:\r\n{0}\r\nstandard error:\r\n{1}\r\nstandard error bytes: {2}",
					Encoding.UTF8.GetString(output),
					Encoding.UTF8.GetString(error),
					BitConverter.ToString(error)
				);
		}
	}
}
