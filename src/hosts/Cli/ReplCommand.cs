/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.CommandLine;
using System.CommandLine.Parsing;
using System.IO;
using System.Text;

using Alphora.Dataphor.DAE;
using Alphora.Dataphor.DAE.Client;
using Alphora.Dataphor.DAE.Language;

// The lexer's token type, spelled through an alias because the simple name is also System.CommandLine.Parsing.TokenType
// and this file uses both namespaces.
using D4TokenType = Alphora.Dataphor.DAE.Language.TokenType;

namespace Alphora.Dataphor.Cli
{
	/// <summary>
	/// <c>dataphor d4 repl</c>: read a D4 script from the keyboard, run it, print the result, repeat.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The session and the process are opened once for the whole prompt and reused, which is what makes a sequence of
	/// statements useful: a table created at one prompt is there at the next, and a transaction begun at one is still
	/// open at the next. Every submission goes through the writer <c>d4 run</c> writes with, so a table looks the same
	/// at the prompt as it does from a script.
	/// </para>
	/// <para>
	/// A D4 error prints and the prompt comes back: that is the difference between a prompt and a script runner, and
	/// the whole reason this does not reuse <c>d4 run</c>'s path, which exits.
	/// </para>
	/// </remarks>
	// NOTE: a running statement cannot be interrupted from here, and Ctrl+C during one ends the program. Neither
	// IServerProcess nor IServerSession nor IServer carries a stop (src/engine/DAE/CLI.cs), so the mechanism the
	// coverage harness settled on - Engine.TerminateProcessThread - is not reachable from the client side at all, and
	// the stop LibraryCommands uses (StopProcess(<id>) on a second process of the same session) needs a second process
	// and a thread to run it on, which is more machinery than a prompt is worth. What does happen is clean:
	// ConnectedSession hooks Console.CancelKeyPress and tears the session and any in-process engine down, so an open
	// transaction is rolled back. If a prompt ever has to interrupt a statement, the piece to add is the second
	// process, as library test has it.
	internal static class ReplCommand
	{
		public static Command NewCommand()
		{
			Option<string> output = D4Commands.NewOutputOption();
			ConnectionOptions connection = new ConnectionOptions();

			Command result = new Command("repl", "Type D4 at a prompt and see each submission's result.");
			result.Options.Add(output);
			connection.AddTo(result);
			result.SetAction(delegate(ParseResult parseResult) { return Run(parseResult, connection, output); });
			return result;
		}

		private static int Run(ParseResult parseResult, ConnectionOptions connection, Option<string> output)
		{
			TextWriter outputWriter = parseResult.InvocationConfiguration.Output;
			TextWriter error = parseResult.InvocationConfiguration.Error;
			try
			{
				using (ConnectedSession session = connection.Connect(parseResult))
				{
					IServerProcess process = session.Session.StartProcess(new ProcessInfo(session.Session.SessionInfo));
					try
					{
						Repl repl =
							new Repl
							(
								LineSource.New(outputWriter),
								process,
								outputWriter,
								error,
								parseResult.GetValue(output),
								Where(parseResult, connection)
							);
						return repl.Run();
					}
					finally
					{
						// Said before the process goes: stopping it rolls the transaction back, and an operator who
						// left one open has to know that the work in it is gone.
						if (process.InTransaction)
							error.WriteLine("A transaction is still open; leaving rolls it back.");
						session.Session.StopProcess(process);
					}
				}
			}
			catch (Exception exception)
			{
				return Failure.Report(error, exception);
			}
		}

		/// <summary>What the prompt says it is connected to.</summary>
		/// <remarks>
		/// The first mistake at a prompt like this is typing into the wrong server, so the prompt carries the instance
		/// and where it is rather than leaving the operator to remember which window is which.
		/// </remarks>
		private static string Where(ParseResult parseResult, ConnectionOptions connection)
		{
			string alias = parseResult.GetValue(connection.Alias);
			if (!String.IsNullOrEmpty(alias))
				return "alias " + alias;

			string instance = connection.InstanceNameOf(parseResult);
			if (parseResult.GetValue(connection.InProcess))
				return instance + "@this process";

			string host = parseResult.GetValue(connection.Host);
			return instance + "@" + (String.IsNullOrEmpty(host) ? ConnectionAlias.DefaultHostName : host);
		}
	}

	/// <summary>The prompt's loop: build a submission from the lines read, run it, print it, repeat.</summary>
	internal sealed class Repl
	{
		public Repl(ILineSource lines, IServerProcess process, TextWriter output, TextWriter error, string format, string where)
		{
			_lines = lines;
			_process = process;
			_output = output;
			_error = error;
			_format = format;
			_where = where;
		}

		private readonly ILineSource _lines;
		private readonly IServerProcess _process;
		private readonly TextWriter _output;
		private readonly TextWriter _error;
		private readonly string _where;

		/// <summary>The output format, which <c>\o</c> changes for the rest of the session.</summary>
		private string _format;

		/// <summary>What the operator has typed since the last submission.</summary>
		private readonly StringBuilder _buffer = new StringBuilder();

		/// <summary>Which submission the next one is, counting from one, which is what the prompt shows.</summary>
		private int _number = 1;

		/// <summary>The character a prompt command begins with, chosen because D4 has no use for it at the start of a line.</summary>
		private const char CommandMark = '\\';

		/// <summary>
		/// Reads and runs submissions until the operator leaves.
		/// </summary>
		/// <returns>
		/// Success for a prompt that ended normally, whether or not a submission failed along the way: a failed
		/// submission is reported where it happens and does not end the session, so there is no one outcome for the
		/// prompt as a whole to carry.
		/// </returns>
		public int Run()
		{
			if (_lines.IsInteractive)
			{
				_output.WriteLine("Dataphor D4 prompt on {0}. Type {1}h for the list of prompt commands.", _where, CommandMark);
				_output.WriteLine("A submission ends at a semicolon outside a string or a comment; an empty line submits what is there.");
			}

			while (true)
			{
				Line line = _lines.ReadLine(Prompt());
				switch (line.Kind)
				{
					case LineKind.EndOfInput:
						EndOfInput();
						return ExitCode.Success;

					case LineKind.Abandoned:
						_buffer.Length = 0;
						continue;

					case LineKind.Recalled:
						// Loaded as the buffer being built rather than run: the operator submits it from the
						// continuation prompt with an empty line, or discards it.
						_buffer.Length = 0;
						_buffer.Append(line.Text.TrimEnd('\r', '\n'));
						_buffer.Append(Environment.NewLine);
						continue;
				}

				string text = line.Text;
				if (IsCommand(text))
				{
					if (!Obey(text.Trim()))
					{
						NoteDiscardedBuffer();
						return ExitCode.Success;
					}
					continue;
				}

				if (text.Trim().Length == 0)
				{
					// The escape hatch for a buffer the completeness rule gets wrong: an empty line submits what is
					// there as it stands. An empty line at an empty prompt is nothing at all.
					if (_buffer.Length == 0)
						continue;
				}
				else
				{
					_buffer.Append(text);
					_buffer.Append(Environment.NewLine);
					if (!D4Submission.IsComplete(_buffer.ToString()))
						continue;
				}

				Submit();
			}
		}

		/// <summary>What becomes of the buffer the end of the input arrives on top of.</summary>
		/// <remarks>
		/// A script's last statement needs no terminator - <c>d4 run</c> runs one without it - so a session reading
		/// a pipe runs what is left rather than dropping it in silence. A person gets the opposite: Ctrl+Z on a
		/// half-typed statement is leaving rather than a request to run it.
		/// </remarks>
		private void EndOfInput()
		{
			if (_lines.IsInteractive)
				NoteDiscardedBuffer();
			else
				Submit();
		}

		/// <summary>Says that the lines typed since the last submission are going unrun, where there are any.</summary>
		/// <remarks>Said rather than left silent: the lines are gone with the prompt, and a submission dropped without a word reads as one that ran.</remarks>
		private void NoteDiscardedBuffer()
		{
			if (!D4Submission.HasNothingToRun(_buffer.ToString()))
				_error.WriteLine("The lines typed since the last submission were not submitted, and are discarded.");
			_buffer.Length = 0;
		}

		/// <summary>The prompt to read the next line with: the full one for a new submission, an aligned one under it.</summary>
		private string Prompt()
		{
			string prompt = String.Format("dataphor ({0}) {1}> ", _where, _number);
			if (_buffer.Length == 0)
				return prompt;

			const string Continuation = "...> ";
			return new String(' ', Math.Max(0, prompt.Length - Continuation.Length)) + Continuation;
		}

		/// <summary>
		/// Whether <paramref name="text"/> is a prompt command rather than D4. Recognized wherever a line begins with
		/// the mark, buffer or no buffer, because <c>\c</c> exists to discard a buffer that is being built.
		/// </summary>
		private static bool IsCommand(string text)
		{
			string trimmed = text.TrimStart();
			return (trimmed.Length > 0) && (trimmed[0] == CommandMark);
		}

		/// <returns>False where the command was "leave".</returns>
		private bool Obey(string command)
		{
			string name = command;
			string argument = String.Empty;
			int space = command.IndexOf(' ');
			if (space >= 0)
			{
				name = command.Substring(0, space);
				argument = command.Substring(space + 1).Trim();
			}

			switch (name)
			{
				case "\\q":
					return false;

				case "\\h":
					WriteHelp();
					return true;

				case "\\c":
					_buffer.Length = 0;
					return true;

				case "\\o":
					if ((argument == ScriptResultWriter.TextFormatName) || (argument == ScriptResultWriter.JsonFormatName))
						_format = argument;
					else
						_error.WriteLine("{0}o takes {1} or {2}.", CommandMark, ScriptResultWriter.TextFormatName, ScriptResultWriter.JsonFormatName);
					return true;

				default:
					_error.WriteLine("There is no prompt command {0}. Type {1}h for the list.", name, CommandMark);
					return true;
			}
		}

		private void WriteHelp()
		{
			_output.WriteLine("{0}q            Leave. Ctrl+Z and Enter does the same.", CommandMark);
			_output.WriteLine("{0}h            This list.", CommandMark);
			_output.WriteLine("{0}c            Discard the lines typed since the last submission.", CommandMark);
			_output.WriteLine("{0}o text|json  Change the output format for the rest of the session.", CommandMark);
			_output.WriteLine();
			_output.WriteLine("A submission ends at a semicolon outside a string or a comment; an empty line submits");
			_output.WriteLine("what is there as it stands. Editing keys: Backspace, Delete, Left, Right, Home, End,");
			_output.WriteLine("Escape to clear the line, Ctrl+C to abandon it and the buffer under it, and Up and Down");
			_output.WriteLine("to recall what was submitted earlier in this session.");
			_output.WriteLine();
			_output.WriteLine("Nothing you type is written to disk: the history lives in this process alone, because a");
			_output.WriteLine("file holding what is typed at a D4 prompt would hold passwords with it.");
			_output.WriteLine();
			_output.WriteLine("A running statement cannot be interrupted. Ctrl+C during one ends the program, which");
			_output.WriteLine("rolls back an open transaction and stops an engine started with --in-process.");
		}

		/// <summary>Runs what is in the buffer, prints what it produced, and empties the buffer.</summary>
		private void Submit()
		{
			string script = _buffer.ToString();
			_buffer.Length = 0;

			// A buffer that is only whitespace or only a comment runs nothing and prints nothing: the engine would make
			// no batch of it, and a "success" line for a submission that did nothing reads as a fault in the prompt.
			if (D4Submission.HasNothingToRun(script))
				return;

			_lines.Remember(script);
			_number++;

			// Status included, as d4 run has it: at a prompt a statement that printed nothing at all would leave the
			// operator wondering whether it ran.
			IScriptResultWriter writer = ScriptResultWriter.New(_format, _output, _error, ScriptExecuteOption.ShowSuccessStatus);
			writer.Write(_process, script, null);
		}
	}

	/// <summary>Whether the text typed at the prompt so far is a whole script.</summary>
	/// <remarks>
	/// Public because it is the branching logic this command adds and is tested directly, and the repository has no
	/// InternalsVisibleTo convention to use instead.
	/// </remarks>
	public static class D4Submission
	{
		/// <summary>
		/// Whether <paramref name="text"/> is a complete submission, which is "it ends with a semicolon" measured by
		/// the engine's own lexer rather than by looking at the last character.
		/// </summary>
		/// <remarks>
		/// <para>
		/// A semicolon inside a string constant or a block comment is not a terminator, and a developer pasting a
		/// script hits both, so the rule tokenizes instead: the text is complete when the lexer reaches the end of it
		/// and the last token was the symbol <c>;</c>, or when there was no token at all (whitespace, or a comment).
		/// </para>
		/// <para>
		/// Three lexer error codes mean the text is mid-token and more of it is coming; any other lexer error is a real
		/// syntax error, and the text is then called complete so that the compiler reports it with its line and
		/// position, which is a better message than anything this rule could invent.
		/// </para>
		/// </remarks>
		// NOTE: measured 2026-11-30, and not what it looks like from LexerException.Codes alone. An unterminated
		// *string* raises UnterminatedString, as expected. An unterminated *block comment* raises UnexpectedEOF and
		// never UnterminatedComment: Tokenizer.SkipComments calls SkipLineComments first inside its block-comment loop
		// and that reads Tokenizer.Peek, which raises UnexpectedEOF at the end of the input - so the
		// "if (PeekEOF) throw UnterminatedComment" line under it cannot be reached. UnexpectedEOF therefore has to be
		// in this set, and it belongs there on its own merits: every path that raises it is the lexer asking for a
		// character the input has not got (a trailing "?", for instance). UnterminatedComment is kept in the set for
		// the day that line becomes reachable; the lexer is not changed to reach it, because an error code is a
		// compatibility surface. The empty-line rule is the escape hatch if a case ever lands here wrongly.
		public static bool IsComplete(string text)
		{
			try
			{
				Tokenizer tokenizer = new Tokenizer(text ?? String.Empty);
				D4TokenType last = D4TokenType.Unknown;
				string lastToken = String.Empty;
				while (true)
				{
					D4TokenType type = tokenizer.NextToken();
					if (type == D4TokenType.EOF)
						break;
					last = type;
					lastToken = tokenizer.Token;
				}
				return
					(last == D4TokenType.Unknown)
						|| ((last == D4TokenType.Symbol) && (lastToken == Terminator));
			}
			catch (LexerException exception)
			{
				return !IsMidToken(exception);
			}
			catch (Exception)
			{
				// Nothing else is expected out of the tokenizer; a submission is the safe answer either way, the
				// engine being the thing that reports what is wrong with a script.
				return true;
			}
		}

		/// <summary>Whether <paramref name="text"/> holds no token at all, so that running it would run nothing.</summary>
		/// <remarks>
		/// Whitespace, a line comment, a block comment: the engine makes no batch of any of them. Text that cannot be
		/// tokenized is something to run, so that the compiler reports what is wrong with it.
		/// </remarks>
		public static bool HasNothingToRun(string text)
		{
			try
			{
				return new Tokenizer(text ?? String.Empty).NextToken() == D4TokenType.EOF;
			}
			catch (Exception)
			{
				return false;
			}
		}

		/// <summary>Whether <paramref name="exception"/> says the text ended in the middle of something.</summary>
		private static bool IsMidToken(LexerException exception)
		{
			return
				(exception.Code == (int)LexerException.Codes.UnterminatedString)
					|| (exception.Code == (int)LexerException.Codes.UnterminatedComment)
					|| (exception.Code == (int)LexerException.Codes.UnexpectedEOF);
		}

		/// <summary>The D4 statement terminator.</summary>
		private const string Terminator = ";";
	}
}
