/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Alphora.Dataphor.Cli
{
	/// <summary>What one read at the prompt produced.</summary>
	public enum LineKind
	{
		/// <summary>A line the operator finished with Enter. The text may be empty.</summary>
		Line,

		/// <summary>
		/// A whole submitted buffer recalled from the history. It replaces the buffer being built rather than being
		/// offered as a line to edit, because a buffer of several lines cannot be edited as one console line.
		/// </summary>
		Recalled,

		/// <summary>Ctrl+C: the operator gave up on the line, and with it on the buffer under it.</summary>
		Abandoned,

		/// <summary>There is no more input: Ctrl+Z at the prompt, or the end of a piped script.</summary>
		EndOfInput
	}

	/// <summary>One read at the prompt: what kind of thing it was, and its text.</summary>
	public struct Line
	{
		public Line(LineKind kind, string text)
		{
			_kind = kind;
			_text = text ?? String.Empty;
		}

		private readonly LineKind _kind;
		public LineKind Kind { get { return _kind; } }

		private readonly string _text;
		/// <summary>The text read, which is empty for every kind but <see cref="LineKind.Line"/> and <see cref="LineKind.Recalled"/>.</summary>
		public string Text { get { return _text; } }
	}

	/// <summary>Where the prompt reads its lines from.</summary>
	/// <remarks>
	/// Public, with <see cref="LineReader"/> and <see cref="IKeySource"/> under it, because the editing reader is
	/// tested directly over an injected sequence of key presses and the repository has no InternalsVisibleTo
	/// convention to use instead.
	/// </remarks>
	public interface ILineSource
	{
		/// <summary>Writes <paramref name="prompt"/> where there is anybody to read it, and reads one line.</summary>
		Line ReadLine(string prompt);

		/// <summary>
		/// Whether there is a person at the other end. False for a piped script, which gets no prompt, no banner and
		/// no editing: what it reads is a script and what it writes is read by another program.
		/// </summary>
		bool IsInteractive { get; }

		/// <summary>Remembers a submitted buffer, so that Up recalls it.</summary>
		void Remember(string submission);
	}

	/// <summary>Where <see cref="LineReader"/> gets its key presses.</summary>
	public interface IKeySource
	{
		ConsoleKeyInfo ReadKey();
	}

	/// <summary>The real console's keyboard.</summary>
	internal sealed class ConsoleKeySource : IKeySource
	{
		// NOTE: Ctrl+C is input only while TreatControlCAsInput is set, and it is set for the one read rather than for
		// the whole prompt so that a Ctrl+C pressed while a statement is running still reaches
		// Console.CancelKeyPress - which is what ConnectedSession stops the engine from. The cost is a window of a few
		// instructions between reads in which a Ctrl+C ends the program instead of clearing the line; a running
		// statement cannot be interrupted at all (see the remark on ReplCommand), so that is the lesser surprise.
		public ConsoleKeyInfo ReadKey()
		{
			bool saved = Console.TreatControlCAsInput;
			Console.TreatControlCAsInput = true;
			try
			{
				return Console.ReadKey(true);
			}
			finally
			{
				Console.TreatControlCAsInput = saved;
			}
		}
	}

	/// <summary>A line of input a person types, with editing and with the session's history of submitted buffers.</summary>
	/// <remarks>
	/// <para>
	/// Hand-written rather than taken from a package: this repository justifies every package it takes in
	/// Directory.Packages.props, and a reader of this size costs less than that justification plus a dependency.
	/// </para>
	/// <para>
	/// The history is in memory for the session and is written nowhere. A prompt that saved it would be writing a file
	/// holding whatever was typed at it, and on this product that includes "create user ... with password ...". The
	/// help text says so, so that nobody goes looking for the file.
	/// </para>
	/// </remarks>
	// NOTE: the reader draws with carriage return, backspace and spaces alone - it calls nothing on Console - so that
	// it can be driven with no console at all. The cost is the case the ticket accepted: a line longer than the window
	// is wide wraps onto another row, and a carriage return reaches only the start of the row the cursor is on, so a
	// redraw of such a line leaves the earlier rows as they were. If that ever has to be fixed, the fix is
	// Console.SetCursorPosition and a second seam for it, not a change to this drawing.
	public sealed class LineReader : ILineSource
	{
		public LineReader(IKeySource keys, TextWriter output)
		{
			_keys = keys;
			_output = output;
		}

		private readonly IKeySource _keys;
		private readonly TextWriter _output;

		/// <summary>The buffers submitted so far, oldest first.</summary>
		private readonly List<string> _history = new List<string>();

		private readonly StringBuilder _line = new StringBuilder();

		/// <summary>Where the next character goes, from 0 to the length of the line.</summary>
		private int _position;

		/// <summary>How many characters were drawn after the prompt last time, so that a shorter line erases the rest.</summary>
		private int _drawn;

		/// <summary>Where Up and Down are in the history: the count itself means the line being typed.</summary>
		private int _historyIndex;

		/// <summary>The line being typed, kept while Up and Down walk the history so that Down can come back to it.</summary>
		private string _typing = String.Empty;

		public bool IsInteractive { get { return true; } }

		/// <remarks>
		/// The line break the prompt puts after the last line of a submission is dropped, so that a submission of a
		/// single line is remembered as a single line: it is a line break in the entry that decides whether Up offers
		/// it as a line to edit or hands it back as the buffer, and every submission reaches here with a trailing one.
		/// </remarks>
		public void Remember(string submission)
		{
			if (String.IsNullOrEmpty(submission))
				return;
			submission = submission.TrimEnd('\r', '\n');
			if (submission.Length == 0)
				return;
			// A submission identical to the last one is not remembered twice: Up walking back over a repeated statement
			// several times says nothing.
			if ((_history.Count > 0) && (_history[_history.Count - 1] == submission))
				return;
			_history.Add(submission);
		}

		public Line ReadLine(string prompt)
		{
			_line.Length = 0;
			_position = 0;
			_drawn = 0;
			_historyIndex = _history.Count;
			_typing = String.Empty;
			Draw(prompt);

			while (true)
			{
				ConsoleKeyInfo key = _keys.ReadKey();
				switch (key.Key)
				{
					case ConsoleKey.Enter:
						_output.WriteLine();
						return new Line(LineKind.Line, _line.ToString());

					case ConsoleKey.Backspace:
						if (_position > 0)
						{
							_line.Remove(_position - 1, 1);
							_position--;
						}
						break;

					case ConsoleKey.Delete:
						if (_position < _line.Length)
							_line.Remove(_position, 1);
						break;

					case ConsoleKey.LeftArrow:
						if (_position > 0)
							_position--;
						break;

					case ConsoleKey.RightArrow:
						if (_position < _line.Length)
							_position++;
						break;

					case ConsoleKey.Home:
						_position = 0;
						break;

					case ConsoleKey.End:
						_position = _line.Length;
						break;

					case ConsoleKey.Escape:
						_line.Length = 0;
						_position = 0;
						break;

					case ConsoleKey.UpArrow:
					case ConsoleKey.DownArrow:
						Line recalled = Walk(key.Key == ConsoleKey.UpArrow ? -1 : 1);
						if (recalled.Kind == LineKind.Recalled)
							return recalled;
						break;

					default:
						if (IsEndOfInput(key))
						{
							_output.WriteLine();
							return new Line(LineKind.EndOfInput, String.Empty);
						}
						if (IsAbandon(key))
						{
							_output.WriteLine();
							return new Line(LineKind.Abandoned, String.Empty);
						}
						if ((key.KeyChar != '\0') && !Char.IsControl(key.KeyChar))
						{
							_line.Insert(_position, key.KeyChar);
							_position++;
						}
						break;
				}
				Draw(prompt);
			}
		}

		/// <summary>Ctrl+Z, which is end of input at a Windows console prompt.</summary>
		/// <remarks>Ctrl+D as well, which is what the same key is on every other system and costs nothing to accept.</remarks>
		private static bool IsEndOfInput(ConsoleKeyInfo key)
		{
			return
				((key.Modifiers & ConsoleModifiers.Control) != 0)
					&& ((key.Key == ConsoleKey.Z) || (key.Key == ConsoleKey.D));
		}

		private static bool IsAbandon(ConsoleKeyInfo key)
		{
			return ((key.Modifiers & ConsoleModifiers.Control) != 0) && (key.Key == ConsoleKey.C);
		}

		/// <summary>Moves <paramref name="direction"/> through the history and loads what it lands on.</summary>
		/// <returns>
		/// A recalled line where the entry holds more than one line, which the caller hands back as the buffer being
		/// built; otherwise a <see cref="LineKind.Line"/> that means nothing more than "the walk is done".
		/// </returns>
		private Line Walk(int direction)
		{
			if (_historyIndex == _history.Count)
				_typing = _line.ToString();

			int index = _historyIndex + direction;
			if ((index < 0) || (index > _history.Count))
				return new Line(LineKind.Line, String.Empty);
			_historyIndex = index;

			string text = (index == _history.Count) ? _typing : _history[index];
			if (text.IndexOf('\n') >= 0)
			{
				// Shown and handed back whole: a buffer of several lines is not editable as one console line, so the
				// operator sees it above the prompt and submits or discards it from the continuation prompt.
				_output.WriteLine();
				_output.WriteLine(text);
				return new Line(LineKind.Recalled, text);
			}

			_line.Length = 0;
			_line.Append(text);
			_position = _line.Length;
			return new Line(LineKind.Line, String.Empty);
		}

		/// <summary>Rewrites the prompt and the line from the start of the row and leaves the cursor at the insertion point.</summary>
		private void Draw(string prompt)
		{
			string text = _line.ToString();
			StringBuilder drawing = new StringBuilder();
			drawing.Append('\r');
			drawing.Append(prompt);
			drawing.Append(text);
			int erase = _drawn - text.Length;
			if (erase > 0)
				drawing.Append(' ', erase);
			int back = ((erase > 0) ? erase : 0) + (text.Length - _position);
			if (back > 0)
				drawing.Append('\b', back);
			_output.Write(drawing.ToString());
			_drawn = text.Length;
		}
	}

	/// <summary>Lines read from a reader, with no editing and no history: a piped script, or a session with no console.</summary>
	/// <remarks>
	/// Console.ReadKey raises InvalidOperationException where standard input is redirected, so this is the whole of
	/// what such a session can do - and it is what makes "echo select 1; | dataphor d4 repl" work. No prompt is
	/// written: there is nobody to read one, and a prompt interleaved with the results would spoil the one thing a
	/// piped session is for, which is another program reading what this one writes.
	/// </remarks>
	internal sealed class PlainLineSource : ILineSource
	{
		public PlainLineSource(TextReader input)
		{
			_input = input;
		}

		private readonly TextReader _input;

		public bool IsInteractive { get { return false; } }

		public void Remember(string submission)
		{
			// Nothing recalls it.
		}

		public Line ReadLine(string prompt)
		{
			string line = _input.ReadLine();
			return
				(line == null)
					? new Line(LineKind.EndOfInput, String.Empty)
					: new Line(LineKind.Line, line);
		}
	}

	/// <summary>Which kind of line source this process has.</summary>
	internal static class LineSource
	{
		/// <summary>The editing reader where there is a console, and the plain reader where standard input is redirected.</summary>
		/// <remarks>
		/// Console.In rather than a stream of this program's own, so that a test can put a script in front of the
		/// prompt the way CliD4CommandTest puts one in front of "d4 run -".
		/// </remarks>
		public static ILineSource New(TextWriter output)
		{
			return
				Console.IsInputRedirected
					? (ILineSource)new PlainLineSource(Console.In)
					: new LineReader(new ConsoleKeySource(), output);
		}
	}
}
