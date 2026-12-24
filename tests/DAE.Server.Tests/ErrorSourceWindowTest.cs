/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Debug;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// The source text an error carries: <see cref="SourceUtility.CopyContext"/>, which cuts the window out of the script,
	/// over the boundaries of the script and of the position it is given; <see cref="SourceUtility.CopyDeclarationContext"/>,
	/// which cuts it out of an operator's declaration and keeps the line that names the operator; and
	/// <see cref="LocatedExceptionExtensions.AppendContext"/>, which is the one wording both exception types show it in.
	/// </summary>
	/// <remarks>
	/// <para>
	/// No server: this is a pure function over a string, and its branches are where an error gets lost. It runs while an
	/// error is being reported, so a throw or a blank answer in one of these cases would replace or empty the error it was
	/// asked to describe - the shape of bug-a-runtime-error-inside-a-row-or-table-comparison-loses-its-message. The
	/// position it is handed need not agree with the text at all: an error with no position of its own carries a line of
	/// -1, and a stored script can be re-emitted since the line that indexes it was recorded.
	/// </para>
	/// <para>
	/// Each case names the text it expects in full rather than a property of it, because the format is what a person reads
	/// out of an error dialog: every line prefixed with its 1-based number, and the lines joined with a carriage return and
	/// line feed whatever the script's own line breaks were.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class ErrorSourceWindowTest
	{
		/// <summary>Seven numbered lines, so that a window of five has room to sit away from both ends.</summary>
		private const string SevenLines = "one\r\ntwo\r\nthree\r\nfour\r\nfive\r\nsix\r\nseven";

		[TestCaseSource(nameof(Windows))]
		public void TheWindowAroundAPosition(Window window)
		{
			Assert.That(SourceUtility.CopyContext(window.Script, window.Line), Is.EqualTo(window.Expected));
		}

		/// <summary>One boundary: the script, the position asked for, and the whole text that must come back.</summary>
		public readonly record struct Window(string Script, int Line, string Expected);

		private static IEnumerable<TestCaseData> Windows()
		{
			yield return Case("a line in the middle carries two either side", SevenLines, 4, "2: two\r\n3: three\r\n4: four\r\n5: five\r\n6: six");
			yield return Case("the first line clamps to the start", SevenLines, 1, "1: one\r\n2: two\r\n3: three");
			yield return Case("the last line clamps to the end", SevenLines, 7, "5: five\r\n6: six\r\n7: seven");
			yield return Case("a line past the end clamps to the last line rather than refusing", SevenLines, 99, "5: five\r\n6: six\r\n7: seven");
			yield return Case("no position at all shows the first window's worth", SevenLines, -1, "1: one\r\n2: two\r\n3: three\r\n4: four\r\n5: five");
			yield return Case("a position of zero is no position either", SevenLines, 0, "1: one\r\n2: two\r\n3: three\r\n4: four\r\n5: five");

			yield return Case("a one-line script is the whole window", "only", 1, "1: only");
			yield return Case("a trailing line break adds no empty line", "one\r\ntwo\r\n", 2, "1: one\r\n2: two");
			yield return Case("a script with no trailing line break still reaches its last line", "one\r\ntwo", 2, "1: one\r\n2: two");

			// Every line break the engine can meet: a script reaches the compiler from a client, a document, a catalog row or
			// an emitter, so all three spellings occur - and none of them may leave a stray carriage return on an output line.
			yield return Case("line feeds alone are line breaks", "a\nb\nc", 2, "1: a\r\n2: b\r\n3: c");
			yield return Case("a lone carriage return is a line break", "a\rb\rc", 2, "1: a\r\n2: b\r\n3: c");
			yield return Case("the three spellings mix", "a\r\nb\nc\rd", 2, "1: a\r\n2: b\r\n3: c\r\n4: d");

			yield return Case("an empty script has nothing to show", "", 1, null);
			yield return Case("no script has nothing to show", null, 1, null);
			yield return Case("a script of nothing but line breaks has nothing to show", "\r\n\r\n\r\n", 2, null);

			// A generated statement can be one very long line, and the whole of it in an error dialog is not source a person reads.
			yield return
				Case
				(
					"an overlong line is cut and ends in an ellipsis",
					new String('x', SourceUtility.MaxContextLineLength + 100),
					1,
					"1: " + new String('x', SourceUtility.MaxContextLineLength) + "..."
				);
		}

		/// <summary>
		/// The cap on the whole window, which is what bounds what a plan's message list can hold: five lines each just
		/// inside the per-line cap exceed it together, and the window is then cut on a line boundary rather than part-way
		/// through a line.
		/// </summary>
		[Test]
		public void TheWholeWindowIsCutOnALineBoundary()
		{
			string line = new String('y', 400);
			string script = String.Join("\r\n", line, line, line, line, line);

			string result = SourceUtility.CopyContext(script, 3);

			Assert.That(result, Is.Not.Null);
			Assert.That(result.Length, Is.LessThanOrEqualTo(SourceUtility.MaxContextLength));
			string[] lines = result.Split(new string[] { "\r\n" }, StringSplitOptions.None);
			Assert.That(lines.Length, Is.EqualTo(4), "five lines of 400 characters do not fit the cap, so the fifth is dropped whole");
			for (int index = 0; index < lines.Length; index++)
				Assert.That(lines[index], Is.EqualTo(String.Format("{0}: {1}", index + 1, line)), "a line was cut part-way through");
		}

		/// <summary>
		/// The window for an error inside an operator, numbered from the line the declaration has in its document, which is 41
		/// here. A line the declaration does not have is refused rather than clamped as a script's is: the caller then shows the
		/// whole declaration, the position being one in some other text.
		/// </summary>
		[TestCase(1, "41: one\r\n42: two\r\n43: three", TestName = "TheWindowInADeclaration(the first line is not shown twice)")]
		[TestCase(4, "41: one\r\n42: two\r\n43: three\r\n44: four\r\n45: five\r\n46: six", TestName = "TheWindowInADeclaration(a window that starts right below the first line leaves nothing out)")]
		[TestCase(6, "41: one\r\n...\r\n44: four\r\n45: five\r\n46: six\r\n47: seven", TestName = "TheWindowInADeclaration(the lines left out are marked)")]
		[TestCase(0, null, TestName = "TheWindowInADeclaration(a line before it is not in it)")]
		[TestCase(8, null, TestName = "TheWindowInADeclaration(a line past its end is not in it)")]
		public void TheWindowInADeclaration(int line, string expected)
		{
			Assert.That(SourceUtility.CopyDeclarationContext(SevenLines, line, 41), Is.EqualTo(expected));
		}

		private static TestCaseData Case(string name, string script, int line, string expected)
		{
			return new TestCaseData(new Window(script, line, expected)).SetArgDisplayNames(name);
		}

		/// <summary>
		/// How the source reaches the details, which is the format a person reads out of an error dialog and the one thing
		/// both exception types had to be made to agree on. The run-time one used to *replace* its details with
		/// "Exception occurred while executing the following code: ...", dropping whatever the base class had put there.
		/// </summary>
		[Test]
		public void TheSourceIsAppendedToWhateverDetailsTheErrorAlreadyHad()
		{
			Assert.That(LocatedExceptionExtensions.AppendContext("the details", "1: begin"), Is.EqualTo("the details\r\n\r\nSource:\r\n1: begin"));
			Assert.That(LocatedExceptionExtensions.AppendContext("", "1: begin"), Is.EqualTo("Source:\r\n1: begin"), "an error with no details of its own gets no leading blank line");
			Assert.That(LocatedExceptionExtensions.AppendContext("the details", null), Is.EqualTo("the details"), "an error with no source must read exactly as it did before");
			Assert.That(LocatedExceptionExtensions.AppendContext("the details", ""), Is.EqualTo("the details"));
		}
	}
}
