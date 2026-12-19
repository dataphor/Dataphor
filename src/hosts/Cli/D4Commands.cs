/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.CommandLine;
using System.CommandLine.Parsing;
using System.IO;

using Alphora.Dataphor.DAE.Client;
using Alphora.Dataphor.DAE.Debug;

namespace Alphora.Dataphor.Cli
{
	/// <summary>
	/// <c>dataphor d4 run</c> and <c>dataphor d4 eval</c>: run a D4 script, and evaluate a D4 expression, against a
	/// server that is already running or against an engine started inside this process.
	/// </summary>
	internal static class D4Commands
	{
		/// <summary>The file name that means "read the script from standard input".</summary>
		public const string StandardInputName = "-";

		/// <summary>The D4 keyword that makes a batch an expression rather than a statement.</summary>
		private const string SelectKeyword = "select";

		public static Command NewCommand()
		{
			Command result = new Command("d4", "Run D4 against an instance.");
			result.Subcommands.Add(NewRunCommand());
			result.Subcommands.Add(NewEvalCommand());
			result.Subcommands.Add(ReplCommand.NewCommand());
			return result;
		}

		private static Command NewRunCommand()
		{
			Argument<string> file =
				new Argument<string>("file")
				{
					Arity = ArgumentArity.ZeroOrOne,
					Description =
						"The script file to run, or " + StandardInputName + " to read the script from standard input."
							+ " Leave it out and give --script instead to pass the script text itself."
				};
			RejectSwitchShapedValues(file, "a file name", "Check the spelling, or pass the script text with --script.");

			Option<string> script =
				new Option<string>("--script")
				{
					Description = "The D4 script to run, instead of naming a file."
				};
			Option<string> output = NewOutputOption();
			ConnectionOptions connection = new ConnectionOptions();

			Command result = new Command("run", "Run a D4 script.");
			result.Arguments.Add(file);
			result.Options.Add(script);
			result.Options.Add(output);
			connection.AddTo(result);
			result.Validators.Add(delegate(CommandResult commandResult) { ValidateScriptSources(commandResult, file, script); });
			result.SetAction(delegate(ParseResult parseResult) { return Run(parseResult, connection, file, script, output); });
			return result;
		}

		private static Command NewEvalCommand()
		{
			Argument<string> expression =
				new Argument<string>("expression")
				{
					Arity = ArgumentArity.ExactlyOne,
					Description = "The D4 expression to evaluate, with or without a leading select."
				};
			RejectSwitchShapedValues(expression, "a D4 expression", "Check the spelling.");

			Option<string> output = NewOutputOption();
			ConnectionOptions connection = new ConnectionOptions();

			Command result = new Command("eval", "Evaluate a D4 expression and print its value.");
			result.Arguments.Add(expression);
			result.Options.Add(output);
			connection.AddTo(result);
			result.SetAction(delegate(ParseResult parseResult) { return Evaluate(parseResult, connection, expression, output); });
			return result;
		}

		/// <summary>The <c>--output</c> option, which every command of this group takes.</summary>
		internal static Option<string> NewOutputOption()
		{
			Option<string> result =
				new Option<string>("--output")
				{
					Description =
						"How to write the result: " + ScriptResultWriter.TextFormatName + " (the default) for a person"
							+ " to read, or " + ScriptResultWriter.JsonFormatName + " for one JSON object on standard"
							+ " output and nothing else on standard output."
				};
			result.AcceptOnlyFromAmong(ScriptResultWriter.TextFormatName, ScriptResultWriter.JsonFormatName);
			return result;
		}

		/// <summary>Refuses a positional value that looks like a switch rather than what the positional is for.</summary>
		/// <remarks>
		/// <para>
		/// Measured 2026-11-30: with a free positional on a command, System.CommandLine binds an unrecognized option to
		/// it and runs the command, so without this "dataphor d4 run --quiett" would be compiled as D4 and exit 0 - a
		/// typo executed in silence. A legacy switch spelling is caught for the same reason: an operator used to
		/// D4Runner would otherwise have "/File:script.d4" run as a script.
		/// </para>
		/// </remarks>
		// NOTE: "--" does not get a value past this validator, and cannot: the DoubleDash token is visible only on
		// ParseResult.Tokens, not from an argument's own result (measured 2026-11-30), so a value after "--" reaches the
		// validator looking exactly like one before it. A script file whose name really begins with "-" or "/" therefore
		// cannot be named positionally; if that ever comes up, the escape to add is a --file option. On a platform whose
		// absolute paths begin with "/" the same holds of every absolute path, which is one more reason the server's
		// non-Windows hosting is a non-goal of the plan rather than something this refusal has to make room for.
		private static void RejectSwitchShapedValues(Argument<string> argument, string whatItIs, string theRemedy)
		{
			argument.Validators.Add
			(
				delegate(ArgumentResult result)
				{
					if (result.Tokens.Count == 0)
						return;
					string value = result.Tokens[0].Value;
					if (String.IsNullOrEmpty(value) || (value == StandardInputName))
						return;
					if (IsSwitchShaped(value))
						result.AddError(String.Format("\"{0}\" looks like an option rather than {1}. {2}", value, whatItIs, theRemedy));
				}
			);
		}

		/// <summary>Whether <paramref name="value"/> reads as an option rather than as a positional value.</summary>
		/// <remarks>
		/// An option's name begins with a letter - "--output", and D4Runner's "/AliasName:" - so a leading "-" or "/"
		/// followed by anything else is not one. That distinction is what lets a D4 expression begin with a minus sign:
		/// "dataphor d4 eval -1" is an expression and not a misspelled switch.
		/// Internal because the rule belongs to the program rather than to this group: <see cref="LibraryCommands"/>
		/// holds its library and document names to the same one.
		/// </remarks>
		internal static bool IsSwitchShaped(string value)
		{
			if (value.StartsWith("--", StringComparison.Ordinal))
				return true;
			return (value.Length > 1) && ((value[0] == '-') || (value[0] == '/')) && Char.IsLetter(value[1]);
		}

		/// <summary>Exactly one of the three ways of giving the script, so that none of them is silently ignored.</summary>
		private static void ValidateScriptSources(CommandResult result, Argument<string> file, Option<string> script)
		{
			bool fileGiven = !String.IsNullOrEmpty(result.GetValue(file));
			bool scriptGiven = result.GetResult(script) != null;
			if (fileGiven == scriptGiven)
				result.AddError
				(
					String.Format
					(
						"Give the script exactly one way: name a file, pass the text with --script, or pass {0} as the file name to read it from standard input.",
						StandardInputName
					)
				);
		}

		private static int Run(ParseResult parseResult, ConnectionOptions connection, Argument<string> file, Option<string> script, Option<string> output)
		{
			TextWriter error = parseResult.InvocationConfiguration.Error;
			try
			{
				string fileName = parseResult.GetValue(file);
				DebugLocator locator = null;
				string text;
				if (String.IsNullOrEmpty(fileName))
				{
					text = parseResult.GetValue(script);
				}
				else if (fileName == StandardInputName)
				{
					// Standard input that is closed or empty reaches end of file at once, which is an empty script: no
					// batches, and a success.
					text = Console.In.ReadToEnd();
				}
				else
				{
					// A plain StreamReader, as D4Runner reads one: it detects a byte-order mark and UTF-16, so a file
					// that worked with D4Runner works here.
					using (StreamReader reader = new StreamReader(fileName))
						text = reader.ReadToEnd();
					locator = new DebugLocator("file:" + Path.GetFullPath(fileName), 1, 1);
				}

				return Execute(parseResult, connection, output, text, locator, ScriptExecuteOption.ShowSuccessStatus);
			}
			catch (Exception exception)
			{
				return Failure.Report(error, exception);
			}
		}

		private static int Evaluate(ParseResult parseResult, ConnectionOptions connection, Argument<string> expression, Option<string> output)
		{
			TextWriter error = parseResult.InvocationConfiguration.Error;
			try
			{
				// No status option: what eval prints is the value and nothing around it.
				return Execute(parseResult, connection, output, AsExpressionBatch(parseResult.GetValue(expression)), null, ScriptExecuteOption.None);
			}
			catch (Exception exception)
			{
				return Failure.Report(error, exception);
			}
		}

		/// <summary>The D4 that evaluates <paramref name="expression"/> and yields its value.</summary>
		/// <remarks>
		/// A batch is an expression to the engine only when it is a select statement (ServerBatch.IsExpression is
		/// `_batch is SelectStatement`), so a bare `1 + 1` is a statement whose value is discarded, and running one
		/// prints nothing and warns "Possibly incorrect use of expression as a statement". So eval supplies the select.
		/// A leading select the caller wrote themselves is left alone rather than doubled, which would be a syntax
		/// error: an expression pasted out of Dataphoria's script editor usually has one.
		/// </remarks>
		private static string AsExpressionBatch(string expression)
		{
			string trimmed = (expression ?? String.Empty).TrimStart();
			if
			(
				trimmed.StartsWith(SelectKeyword, StringComparison.OrdinalIgnoreCase)
					&& ((trimmed.Length == SelectKeyword.Length) || !IsIdentifierCharacter(trimmed[SelectKeyword.Length]))
			)
				return expression;
			return SelectKeyword + " " + expression;
		}

		/// <summary>Whether <paramref name="character"/> continues a D4 identifier.</summary>
		/// <remarks>
		/// What D4's lexer takes as an identifier character (src/engine/DAE/Language/Lexer.cs): a letter, a digit or an
		/// underscore. The underscore matters here: without it the name Select_Items reads as the keyword select
		/// followed by punctuation, and the expression that names it loses the select that makes it one.
		/// </remarks>
		private static bool IsIdentifierCharacter(char character)
		{
			return Char.IsLetterOrDigit(character) || (character == '_');
		}

		/// <summary>Opens the connection the command line asked for, runs the script over it and writes the result.</summary>
		/// <remarks>
		/// The connection is closed on every path out of here, which is what stops an engine started by --in-process:
		/// a D4 error, a failure writing the result, and an exception from the engine itself all pass through
		/// <see cref="ConnectionOptions.OnASession{T}"/>.
		/// </remarks>
		private static int Execute(ParseResult parseResult, ConnectionOptions connection, Option<string> output, string script, DebugLocator locator, ScriptExecuteOption options)
		{
			IScriptResultWriter writer =
				ScriptResultWriter.New
				(
					parseResult.GetValue(output),
					parseResult.InvocationConfiguration.Output,
					parseResult.InvocationConfiguration.Error,
					options
				);

			return connection.OnASession(parseResult, session => writer.Write(session, script ?? String.Empty, locator) ? ExitCode.Success : ExitCode.Failure);
		}
	}
}
