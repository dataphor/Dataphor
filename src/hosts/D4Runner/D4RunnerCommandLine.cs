/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using Alphora.Dataphor.DAE.Client;
using Alphora.Dataphor.DAE.Server;

namespace D4Runner
{
	/// <summary>Every value D4Runner.exe takes from its command line, each holding the default the program uses where the switch is absent.</summary>
	/// <remarks>
	/// A type of its own so that a command line can be parsed without running a script, which is what lets the
	/// characterization test in tests/DAE.Server.Tests cover the grammar case by case. The value each field starts with
	/// is the default the usage text publishes for that switch, because the parser writes only what the command line
	/// actually gave it.
	/// </remarks>
	public sealed class D4RunnerSettings
	{
		public string AliasName = String.Empty;

		public string Host = "localhost";

		public string Instance = Engine.DefaultServerName;

		public int Port = 0;

		/// <summary>The D4 to run, which is given with no switch name in front of it.</summary>
		public string Script = null;

		/// <summary>A file to read the script from, whose contents the program reads over the top of <see cref="Script"/>.</summary>
		public string File = null;

		public string User = "Admin";

		public string Password = String.Empty;

		public bool PasswordEncrypted = true;

		public bool Quiet = false;

		public ScriptExecuteOption Options = ScriptExecuteOption.ShowSuccessStatus;

		public bool Prompt = false;
	}

	/// <summary>D4Runner.exe's command line: the switches it has always taken, and the usage text it has always printed.</summary>
	/// <remarks>
	/// NOTE: this program deliberately keeps a parser of its own rather than forwarding to "dataphor d4 run".
	/// D4Runner's console output *is* its compatibility surface - scripts grep it and operators read it - while the new
	/// tool's output is not frozen, and later WS10 items will add to it. Forwarding would tie a frozen surface to one we
	/// expect to keep changing, so the first change to the new tool's output would be a silent break of this one. What
	/// that leaves duplicated is about twenty-five lines of connection-alias construction, in two programs whose options
	/// differ anyway (the new tool has an in-process mode and output formats this one does not).
	/// </remarks>
	public static class D4RunnerCommandLine
	{
		/// <summary>Fills <paramref name="settings"/> from <paramref name="args"/>, reporting anything it cannot parse to <paramref name="errors"/>.</summary>
		/// <returns>
		/// False where the command line was not understood, and also where it asked for the usage text with /? or
		/// /help - in which case nothing is written to <paramref name="errors"/>. Either way the caller prints
		/// <see cref="Usage"/> and exits 1, which is what this program has always done.
		/// </returns>
		public static bool TryParse(string[] args, D4RunnerSettings settings, TextWriter errors)
		{
			// The usage request is answered before anything else is parsed, and silently, so that a command line
			// carrying both /? and a mistake prints the usage text and nothing else.
			bool? help = HelpRequest(args, 0);
			if (help.HasValue && help.Value)
				return false;
			return !Parse(args, settings, errors, new HashSet<string>(StringComparer.Ordinal), 0);
		}

		/// <summary>What a switch's value may be, which decides how its text is read and what counts as valid.</summary>
		private enum OptionKind { Text, Integer, Flag, ExecuteOptions }

		/// <summary>One switch: the names it answers to, the kind of value it takes, and where that value goes.</summary>
		private sealed class Option
		{
			public Option(string name, string shortName, OptionKind kind, Action<D4RunnerSettings, object> assign)
			{
				Name = name;
				ShortName = shortName;
				Kind = kind;
				Assign = assign;
			}

			/// <summary>The long name, which is also the name every report of a problem with this switch uses.</summary>
			public readonly string Name;

			/// <summary>The one-letter name, or null for a switch that was not granted one.</summary>
			public readonly string ShortName;

			public readonly OptionKind Kind;

			public readonly Action<D4RunnerSettings, object> Assign;
		}

		/// <summary>Every switch D4Runner.exe accepts, in the order its usage text lists them.</summary>
		/// <remarks>
		/// A switch also answers to a one-letter short name, which is its first letter where no switch had already
		/// claimed that letter: Port claimed P, so Password, PasswordEncrypted and Prompt have no short name at all,
		/// and the script, being the argument with no name, never had one. The table is written out rather than derived
		/// from the field names because it is a compatibility surface - the letters are what they are by an accident of
		/// declaration order that must not be allowed to drift. D4RunnerCommandLineTest measures it switch by switch.
		/// </remarks>
		private static readonly Option[] _options =
			new Option[]
			{
				new Option("AliasName", "A", OptionKind.Text, (settings, value) => settings.AliasName = (string)value),
				new Option("Host", "H", OptionKind.Text, (settings, value) => settings.Host = (string)value),
				new Option("Instance", "I", OptionKind.Text, (settings, value) => settings.Instance = (string)value),
				new Option("Port", "P", OptionKind.Integer, (settings, value) => settings.Port = (int)value),
				new Option("File", "F", OptionKind.Text, (settings, value) => settings.File = (string)value),
				new Option("User", "U", OptionKind.Text, (settings, value) => settings.User = (string)value),
				new Option("Password", null, OptionKind.Text, (settings, value) => settings.Password = (string)value),
				new Option("PasswordEncrypted", null, OptionKind.Flag, (settings, value) => settings.PasswordEncrypted = (bool)value),
				new Option("Quiet", "Q", OptionKind.Flag, (settings, value) => settings.Quiet = (bool)value),
				new Option("Options", "O", OptionKind.ExecuteOptions, (settings, value) => settings.Options = (ScriptExecuteOption)value),
				new Option("Prompt", null, OptionKind.Flag, (settings, value) => settings.Prompt = (bool)value)
			};

		/// <summary>The script itself, which is given with no switch name in front of it and is named in reports all the same.</summary>
		private static readonly Option _script = new Option("Script", null, OptionKind.Text, (settings, value) => settings.Script = (string)value);

		/// <summary>What ends a switch's name, looked for from its second character on.</summary>
		private static readonly char[] _nameTerminators = new char[] { ':', '+', '-' };

		/// <summary>How deep a response file may name another before the nesting is called a mistake.</summary>
		private const int MaximumResponseFileDepth = 16;

		/// <summary>Parses one argument list, which a response file named in it extends in place.</summary>
		/// <param name="given">The long names already taken, so that a switch given twice is reported wherever it appears.</param>
		/// <returns>True where something was reported. Every problem is reported, not only the first.</returns>
		private static bool Parse(string[] args, D4RunnerSettings settings, TextWriter errors, HashSet<string> given, int depth)
		{
			bool hadError = false;
			if (args != null)
				foreach (string argument in args)
				{
					// An argument of no length is neither the script nor a mistake.
					if (argument.Length == 0)
						continue;
					switch (argument[0])
					{
						case '-':
						case '/':
							hadError |= !SetOption(argument, settings, errors, given);
							break;
						case '@':
							string[] nested;
							hadError |= ReadResponseFile(argument.Substring(1), errors, depth, out nested);
							hadError |= Parse(nested, settings, errors, given, depth + 1);
							break;
						default:
							hadError |= !Set(_script, argument, settings, errors, given);
							break;
					}
				}
			return hadError;
		}

		/// <summary>Splits a switch into its name and its value.</summary>
		/// <remarks>
		/// The name runs to the first colon, plus or minus from the second character on - so a value may itself start
		/// with a minus (/Instance:-x), while a minus inside a name ends the name there and leaves the rest as the
		/// value (/Qu-iet is the unknown switch Qu with the value -iet).
		/// </remarks>
		private static void Split(string argument, out string name, out string value)
		{
			int end = argument.IndexOfAny(_nameTerminators, 1);
			name = argument.Substring(1, end == -1 ? argument.Length - 1 : end - 1);
			if (name.Length + 1 == argument.Length)
				value = null;									// the name on its own, which only a flag accepts
			else if (argument[name.Length + 1] == ':')
				value = argument.Substring(name.Length + 2);	// name:value
			else
				value = argument.Substring(name.Length + 1);	// name+ or name-, with whatever follows it
		}

		/// <summary>Reads one switch and hands its value on.</summary>
		private static bool SetOption(string argument, D4RunnerSettings settings, TextWriter errors, HashSet<string> given)
		{
			string name;
			string value;
			Split(argument, out name, out value);
			Option option = Find(name);
			if (option == null)
			{
				errors.WriteLine(String.Format("Unrecognized command line argument '{0}'", argument));
				return false;
			}
			return Set(option, value, settings, errors, given);
		}

		/// <summary>The switch of that name, or null. Matched exactly: there is no prefix matching and no ignoring of case.</summary>
		private static Option Find(string name)
		{
			foreach (Option option in _options)
				if
				(
					String.Equals(option.Name, name, StringComparison.Ordinal)
						|| String.Equals(option.ShortName, name, StringComparison.Ordinal)
				)
					return option;
			return null;
		}

		/// <summary>Takes one value, refusing a switch that was already given and a value its kind cannot take.</summary>
		private static bool Set(Option option, string value, D4RunnerSettings settings, TextWriter errors, HashSet<string> given)
		{
			if (!given.Add(option.Name))
			{
				// Reported before the value is looked at, which is why a second bad value is never reported as well.
				errors.WriteLine(String.Format("Duplicate '{0}' argument", option.Name));
				return false;
			}
			object parsed;
			if (!TryReadValue(option, value, errors, out parsed))
				return false;
			option.Assign(settings, parsed);
			return true;
		}

		/// <summary>Reads one switch's value as its kind, reporting a value that kind cannot take.</summary>
		private static bool TryReadValue(Option option, string value, TextWriter errors, out object parsed)
		{
			// No value at all is valid only for a flag, where it means true; an empty value never is.
			if ((value != null || option.Kind == OptionKind.Flag) && (value == null || value.Length > 0))
			{
				try
				{
					switch (option.Kind)
					{
						case OptionKind.Text:
							parsed = value;
							return true;

						case OptionKind.Flag:
							if (value == null || value == "+")
							{
								parsed = true;
								return true;
							}
							if (value == "-")
							{
								parsed = false;
								return true;
							}
							break;

						case OptionKind.Integer:
							parsed = Int32.Parse(value);
							return true;

						case OptionKind.ExecuteOptions:
							// By name, case insensitively, and a comma-separated list combines the flags.
							parsed = Enum.Parse(typeof(ScriptExecuteOption), value, true);
							return true;
					}
				}
				catch (Exception)
				{
					// A value of the right shape that the kind still cannot take is reported below, as it always was.
				}
			}

			errors.WriteLine(String.Format("'{0}' is not a valid value for the '{1}' command line option", value, option.Name));
			parsed = null;
			return false;
		}

		/// <summary>
		/// Reads a response file and lexes its text into further arguments: whitespace separates them, a double quote
		/// holds whitespace inside one, a backslash before a double quote escapes it, and a hash starts a comment that
		/// runs to the end of the line.
		/// </summary>
		/// <returns>True where something was reported that makes the command line unusable.</returns>
		private static bool ReadResponseFile(string fileName, TextWriter errors, int depth, out string[] arguments)
		{
			arguments = null;
			if (depth >= MaximumResponseFileDepth)
			{
				// Not what this program used to do: it recursed with no limit at all, so a response file naming itself
				// took the process down with a stack overflow, which no catch block can answer.
				errors.WriteLine(String.Format("Error: Command line argument files from '{0}' are nested more than {1} deep; a file that names itself would never finish", fileName, MaximumResponseFileDepth));
				return true;
			}

			string text;
			try
			{
				text = System.IO.File.ReadAllText(fileName);
			}
			catch (Exception exception)
			{
				// NOTE: this reports the problem and then answers "no error", which is what this program has always
				// done - the vendored parser's own catch block did exactly this. So a command line naming a response
				// file that is not there prints the message and then runs with whatever the rest of it said. Odd, and
				// kept deliberately: refusing the command line instead would change this program's exit code for that
				// input, which is a compatibility surface. Changing it needs a ticket that says so.
				errors.WriteLine(String.Format("Error: Can't open command line argument file '{0}' : '{1}'", fileName, exception.Message));
				return false;
			}

			return LexArguments(text, fileName, errors, out arguments);
		}

		/// <summary>Lexes a response file's text into arguments, by the rules <see cref="ReadResponseFile"/> describes.</summary>
		private static bool LexArguments(string text, string fileName, TextWriter errors, out string[] arguments)
		{
			List<string> lexed = new List<string>();
			StringBuilder current = new StringBuilder();
			bool inQuotes = false;
			bool hadError = false;
			int index = 0;
			while (true)
			{
				while (index < text.Length && Char.IsWhiteSpace(text[index]))
					index++;
				if (index == text.Length)
					break;
				if (text[index] == '#')
				{
					while (index < text.Length && text[index] != '\n')
						index++;
					continue;
				}

				bool endOfFile = false;
				do
				{
					if (text[index] == '\\')
					{
						index++;
						// The escaped double quote is left where it is for the next turn of this loop, which then
						// takes it as the start or end of a quoted run as well. That is what the vendored lexer did,
						// and a response file in the field may be written to it.
						// One deliberate difference, and the only one a differential run over the two lexers found
						// (tool-d4runner-shim's review): a backslash as the very last character of the file is kept
						// here and was dropped there, because the vendored lexer reached the end of the file by
						// throwing IndexOutOfRangeException out of the loop that counted backslashes - before the
						// character it had just read was appended. Dropping a character the file does carry is not
						// worth reproducing; docs/migration-notes.md records it.
						if (index == text.Length || text[index] != '"')
							current.Append('\\');
						else
							current.Append('"');
					}
					else if (text[index] == '"')
					{
						inQuotes = !inQuotes;
						index++;
					}
					else
					{
						current.Append(text[index]);
						index++;
					}
					if (index == text.Length)
					{
						endOfFile = true;
						break;
					}
				}
				while (!Char.IsWhiteSpace(text[index]) || inQuotes);

				if (!endOfFile)
				{
					// Whitespace outside quotes ended this argument, empty or not: a bare pair of quotes is an
					// argument of no length, which the parse above then skips.
					lexed.Add(current.ToString());
					current.Length = 0;
					continue;
				}

				// The end of the file ends the argument it was in the middle of, unless a quote was left open.
				if (inQuotes)
				{
					errors.WriteLine(String.Format("Error: Unbalanced '\"' in command line argument file '{0}'", fileName));
					hadError = true;
				}
				else if (current.Length > 0)
					lexed.Add(current.ToString());
				break;
			}

			arguments = lexed.ToArray();
			return hadError;
		}

		/// <summary>Whether the arguments ask for the usage text, response files included.</summary>
		/// <returns>
		/// Null where neither /? nor /help appears at all, and otherwise what the first of the two said: a value of
		/// its own makes it a denial (/help-) or a mistake (/help:x) rather than a request, and the switch is then one
		/// this program does not have, so the parse reports it as unrecognized.
		/// </returns>
		private static bool? HelpRequest(string[] args, int depth)
		{
			if (args != null)
				foreach (string argument in args)
				{
					if (argument.Length == 0)
						continue;
					if (argument[0] == '-' || argument[0] == '/')
					{
						string name;
						string value;
						Split(argument, out name, out value);
						if
						(
							String.Equals(name, "?", StringComparison.Ordinal)
								|| String.Equals(name, "help", StringComparison.Ordinal)
						)
							return value == null || value == "+";
					}
					else if (argument[0] == '@')
					{
						string[] nested;
						// Silently: this pass reported nothing, and a file that cannot be read is reported by the
						// parse that follows it.
						ReadResponseFile(argument.Substring(1), TextWriter.Null, depth, out nested);
						bool? nestedRequest = HelpRequest(nested, depth + 1);
						if (nestedRequest.HasValue)
							return nestedRequest;
					}
				}
			return null;
		}

		/// <summary>The usage text D4Runner.exe prints for /?, and for a command line it could not parse.</summary>
		/// <remarks>
		/// Captured from the program as it was built before the parser was replaced (D4Runner.exe /? with its output
		/// redirected, which is what made the generator fall back to 80 columns) rather than generated: the vendored
		/// parser built this from its own attributes and wrapped it to the running console's width, and reproducing that
		/// generator would have cost more lines than the text it produces. The entries, their order, their help text and
		/// the "(short form /X)" notes are therefore the program's own. The one difference is the width, which is now
		/// always 80 rather than the console's (docs/migration-notes.md).
		/// </remarks>
		public static string Usage { get; } = UsageText.Replace("\r\n", "\n") + "\n";

		// Held as a raw string literal so that it reads as the help text it is. Line endings are normalized above
		// because this source file is CRLF and the generated text was LF, line for line, on every platform.
		private const string UsageText =
			"""
			/AliasName:<string>
			     The name of the alias to use to connect. If specified, this is used before
			     the Host, Instance, and/or Port options. Default value:'' (short form /A)
			/Host:<string>
			     Host address (name or IP) of Dataphor Server. Default value:'localhost'
			     (short form /H)
			/Instance:<string>
			     The name of the instance to use to connect. Default value:'Dataphor'
			     (short form /I)
			/Port:<int>
			     Port of Dataphor Server (override to bypass the listener). Default
			     value:'0' (short form /P)
			/File:<string>
			     File to be run instead of script on command line. (short form /F)
			/User:<string>
			     User to login with. Default value:'Admin' (short form /U)
			/Password:<string>
			     Password to login with. Default value:''
			/PasswordEncrypted[+|-]
			     When set to true the Password argument has been encrypted. Default
			     value:'+'
			/Quiet[+|-]
			     When set to true do not print extras or prompt. Default value:'-' (short
			     form /Q)
			/Options:{None|ShowPrepareTime|ShowExecutionTime|ShowSuccessStatus|All}
			     Output options for statement-level execution. Default
			     value:'ShowSuccessStatus' (short form /O)
			/Prompt[+|-]
			     Wait for keystroke at end of execution. Warning: if Quiet is on, no prompt
			     will be displayed that a key is required. Default value:'-'
			@<file>
			     Read response file for more options
			<Script>
			     D4 Script to be executed.
			""";
	}
}
