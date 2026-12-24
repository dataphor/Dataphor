/*
	Alphora Dataphor
	© Copyright 2000-2009 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Text;
using Alphora.Dataphor.DAE.Language;

namespace Alphora.Dataphor.DAE.Debug
{
	public static class SourceUtility
	{
		/// <summary>
		/// Copies a delimited section out of a given script.
		/// </summary>
		// NOTE: this walks the script by character with no bounds check, so line information that disagrees with the script
		// throws rather than returning a short section. Every caller passes line information the parser read off that same
		// script, so the two agree; since fix-a-nested-compile-hides-the-script-being-compiled one of those scripts comes
		// from the catalog store rather than from a client, and a throw there fails the load of a catalog object. If a stored
		// script is ever rewritten by anything but the emitter that parsed it, clamp the two walks to the script's length.
		public static string CopySection(string script, LineInfo lineInfo)
		{
			int pos = 0;
			for (int index = 1; index < lineInfo.Line; index++)
				while (script[pos++] != '\n');
				
			// EndLinePos is a column of EndLine: when the section ends on the line it starts on, count it from the start of that line, not from the start column
			int lineStart = pos;
			for (int index = 1; index < lineInfo.LinePos; index++)
				pos++;
				
			int endPos = lineStart;
			for (int index = lineInfo.Line; index < lineInfo.EndLine; index++)
				while (script[endPos++] != '\n');
				
			for (int index = 1; index < lineInfo.EndLinePos; index++)
				endPos++;
				
			return script.Substring(pos, endPos - pos);
		}

		/// <summary>The number of lines either side of the failing one that a context window carries.</summary>
		public const int ContextLines = 2;

		/// <summary>The longest a single line of a context window is shown; a longer one is cut here and ends in an ellipsis.</summary>
		public const int MaxContextLineLength = 500;

		/// <summary>The longest a whole context window is shown; it is cut on a line boundary.</summary>
		/// <remarks>
		/// NOTE: the window is cut from its end, so the failing line - the last of the three a window ever keeps once the lines
		/// are at their longest - survives only because three maximal entries fit here: ContextLines + 1 lines of
		/// MaxContextLineLength, each with its ellipsis, its line number and two separators, must stay under this cap. Raising
		/// either of the other two constants without raising this one would start dropping the line the error is about.
		/// </remarks>
		public const int MaxContextLength = 2000;

		/// <summary>
		/// The lines of <paramref name="script"/> around <paramref name="line"/>, numbered, as the source to show with an error
		/// raised there. Returns null where there is nothing useful to show, and never throws.
		/// </summary>
		/// <remarks>
		/// A window rather than the whole script because a whole script on every error is unbounded and a machine-built
		/// statement can be one 50 KB line. No caret under the column: both clients show details in a proportional font, so a
		/// caret would line up with nothing.
		/// </remarks>
		public static string CopyContext(string script, int line)
		{
			// This runs while an error is being reported, so a throw here would replace the error it was asked to describe - the
			// shape of bug-a-runtime-error-inside-a-row-or-table-comparison-loses-its-message. Null on any failure instead, as
			// PlanNode.SafeEmitStatementAsString does.
			try
			{
				return InternalCopyContext(script, line);
			}
			catch
			{
				return null;
			}
		}

		/// <summary>
		/// The whole of <paramref name="script"/> as the source to show with an error raised somewhere in it, capped at
		/// <see cref="MaxContextLength"/> characters. Returns null where there is nothing useful to show, and never throws.
		/// </summary>
		/// <remarks>
		/// The total form of <see cref="CopyContext"/>, for source the error's position is not in - an error raised in another
		/// text while this one was running, or one with no position: it shows the text from its start rather than a window round
		/// a line, and numbers no line, because the error names none of them. Text longer than the cap is cut at it and ends in
		/// an ellipsis, so that what an error carries stays bounded whatever it was handed.
		/// </remarks>
		public static string CopySource(string script)
		{
			// The same rule as CopyContext: this runs while an error is being described, so anything that goes wrong in it
			// answers null rather than replacing the error it was asked to describe.
			try
			{
				if (String.IsNullOrWhiteSpace(script))
					return null;

				if (script.Length > MaxContextLength)
					return script.Substring(0, MaxContextLength) + "...";

				return script;
			}
			catch
			{
				return null;
			}
		}

		/// <summary>
		/// The lines of a declaration around <paramref name="line"/>, under the declaration's own first line, as the source to
		/// show with an error raised there. Returns null where the line is not one of the declaration's, and never throws.
		/// </summary>
		/// <param name="line">The failing line, counted from 1 at the start of <paramref name="declaration"/>.</param>
		/// <param name="firstLine">The number the declaration's first line has in the document it is part of, which is what the lines are numbered from.</param>
		/// <remarks>
		/// The first line is kept because it is what names the operator: the position an error reports names only the document the
		/// operator was declared in. A line of "..." stands for the lines left out between the two. The first line is not counted
		/// against <see cref="MaxContextLength"/>, which is sized so that the failing line always fits in the window itself.
		/// </remarks>
		public static string CopyDeclarationContext(string declaration, int line, int firstLine)
		{
			// The same rule as CopyContext: null rather than an error that replaces the one being described.
			try
			{
				if (String.IsNullOrEmpty(declaration))
					return null;

				List<string> lines = SplitLines(declaration);
				if ((line < 1) || (line > lines.Count))
					return null;

				int first = Math.Max(0, line - 1 - ContextLines);
				string window = CopyLines(lines, first, Math.Min(lines.Count - 1, line - 1 + ContextLines), firstLine);
				if (first == 0)
					return window;

				return CopyLines(lines, 0, 0, firstLine) + (first > 1 ? "\r\n...\r\n" : "\r\n") + window;
			}
			catch
			{
				return null;
			}
		}

		private static string InternalCopyContext(string script, int line)
		{
			if (String.IsNullOrEmpty(script))
				return null;

			List<string> lines = SplitLines(script);
			if (lines.Count == 0)
				return null;

			// A position that does not agree with the text is the failure mode this has to survive rather than refuse: a line
			// past the end of the script clamps to the last line, and no position at all - which is what a Line of -1 means -
			// shows the first window's worth. The window is clamped to the script rather than slid along it, so a failing line
			// near either end carries fewer than the full five lines.
			int first;
			int last;
			if (line < 1)
			{
				first = 0;
				last = Math.Min(lines.Count - 1, ContextLines * 2);
			}
			else
			{
				int target = Math.Min(line, lines.Count) - 1;
				first = Math.Max(0, target - ContextLines);
				last = Math.Min(lines.Count - 1, target + ContextLines);
			}

			bool anyText = false;
			for (int index = first; index <= last; index++)
				if (lines[index].Trim().Length > 0)
				{
					anyText = true;
					break;
				}

			if (!anyText)
				return null;

			return CopyLines(lines, first, last, 1);
		}

		/// <summary>The given lines, each numbered - the first line of the whole list being <paramref name="firstLine"/> - and cut to the two limits above.</summary>
		private static string CopyLines(List<string> lines, int first, int last, int firstLine)
		{
			StringBuilder result = new StringBuilder();
			for (int index = first; index <= last; index++)
			{
				string text = lines[index];
				if (text.Length > MaxContextLineLength)
					text = text.Substring(0, MaxContextLineLength) + "...";

				string entry = String.Format("{0}: {1}", index + firstLine, text);
				if ((result.Length > 0) && ((result.Length + 2 + entry.Length) > MaxContextLength))
					break;

				if (result.Length > 0)
					result.Append("\r\n");
				result.Append(entry);
			}

			return result.ToString();
		}

		/// <summary>The lines of a script, taking \r\n, \n and a lone \r as a line break and keeping none of them.</summary>
		/// <remarks>
		/// NOTE: this splits the whole script to take five lines of it, so an error in a large script allocates every line of
		/// that script - once per message in CompilerMessages.SetContext, and once per enclosing compile frame where the window
		/// comes back empty. Only the error path pays it. If a script large enough to notice ever shows up, scan forward for the
		/// line breaks bounding the window instead of materializing the list.
		/// </remarks>
		private static List<string> SplitLines(string script)
		{
			List<string> result = new List<string>();
			int start = 0;
			for (int index = 0; index < script.Length; index++)
			{
				char current = script[index];
				if ((current == '\r') || (current == '\n'))
				{
					result.Add(script.Substring(start, index - start));
					if ((current == '\r') && ((index + 1) < script.Length) && (script[index + 1] == '\n'))
						index++;
					start = index + 1;
				}
			}

			if (start < script.Length)
				result.Add(script.Substring(start));

			return result;
		}
	}
}
