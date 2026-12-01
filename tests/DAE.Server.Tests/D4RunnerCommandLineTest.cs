/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client;

using D4Runner;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// D4Runner.exe's command-line grammar, case by case: what each switch spelling means, which spellings are errors,
	/// and what each error says. No server and no engine - every case here is a parse.
	/// </summary>
	/// <remarks>
	/// A characterization test. Every expected value below was measured from the general-purpose parser this program
	/// carried for years, and the fixture was kept green across its replacement by a parser for D4Runner's own switches
	/// (tool-d4runner-shim), so an assertion that has to change is a changed compatibility surface: scheduled tasks and
	/// scripts call this program, and its error text, its usage text and its exit code are what they see.
	/// Two expectations here are deliberately *not* characterizations, and say so at the site: the response-file depth
	/// limit, which the old parser did not have - it recursed until the stack ran out - and the usage text's fixed
	/// 80-column width, which used to be the console's width.
	/// </remarks>
	[TestFixture]
	public class D4RunnerCommandLineTest
	{
		/// <summary>Parses one command line, answering what it filled in and everything it reported.</summary>
		private static bool TryParse(string[] args, out D4RunnerSettings settings, out string errors)
		{
			settings = new D4RunnerSettings();
			using (StringWriter writer = new StringWriter())
			{
				bool result = D4RunnerCommandLine.TryParse(args, settings, writer);
				errors = writer.ToString();
				return result;
			}
		}

		/// <summary>Parses a command line that must be accepted with nothing reported, answering what it filled in.</summary>
		private static D4RunnerSettings Accepted(params string[] args)
		{
			D4RunnerSettings settings;
			string errors;
			Assert.That(TryParse(args, out settings, out errors), Is.True, "the command line was refused, reporting: " + errors);
			Assert.That(errors, Is.Empty, "the command line was accepted and still reported something");
			return settings;
		}

		/// <summary>Parses a command line that must be refused, answering what it reported.</summary>
		private static string Refused(params string[] args)
		{
			D4RunnerSettings settings;
			string errors;
			Assert.That(TryParse(args, out settings, out errors), Is.False, "the command line was accepted");
			return errors;
		}

		[Test]
		public void TheDefaultsAreTheOnesTheProgramHasAlwaysUsed()
		{
			// A switch left off the command line takes the default the usage text publishes for it, which is not in
			// every case the C# field's own initial value - so these are measured from a parse, not read off the type.
			D4RunnerSettings settings = Accepted("select 1");
			Assert.That(settings.Script, Is.EqualTo("select 1"));
			Assert.That(settings.AliasName, Is.EqualTo(String.Empty));
			Assert.That(settings.Host, Is.EqualTo("localhost"));
			Assert.That(settings.Instance, Is.EqualTo("Dataphor"));
			Assert.That(settings.Port, Is.EqualTo(0));
			Assert.That(settings.File, Is.Null);
			Assert.That(settings.User, Is.EqualTo("Admin"));
			Assert.That(settings.Password, Is.EqualTo(String.Empty));
			Assert.That(settings.PasswordEncrypted, Is.True);
			Assert.That(settings.Quiet, Is.False);
			Assert.That(settings.Options, Is.EqualTo(ScriptExecuteOption.ShowSuccessStatus));
			Assert.That(settings.Prompt, Is.False);
		}

		[Test]
		public void EverySwitchTakesItsValue()
		{
			D4RunnerSettings settings =
				Accepted
				(
					"/AliasName:Local", "/Host:elsewhere", "/Instance:Other", "/Port:8061", "/File:script.d4",
					"/User:Someone", "/Password:secret", "/PasswordEncrypted-", "/Quiet+", "/Options:All", "/Prompt+",
					"select 1"
				);
			Assert.That(settings.AliasName, Is.EqualTo("Local"));
			Assert.That(settings.Host, Is.EqualTo("elsewhere"));
			Assert.That(settings.Instance, Is.EqualTo("Other"));
			Assert.That(settings.Port, Is.EqualTo(8061));
			Assert.That(settings.File, Is.EqualTo("script.d4"));
			Assert.That(settings.User, Is.EqualTo("Someone"));
			Assert.That(settings.Password, Is.EqualTo("secret"));
			Assert.That(settings.PasswordEncrypted, Is.False);
			Assert.That(settings.Quiet, Is.True);
			Assert.That(settings.Options, Is.EqualTo(ScriptExecuteOption.All));
			Assert.That(settings.Prompt, Is.True);
			Assert.That(settings.Script, Is.EqualTo("select 1"));
		}

		[Test]
		public void ASwitchIsIntroducedByEitherSlashOrDash()
		{
			Assert.That(Accepted("-Instance:Other").Instance, Is.EqualTo("Other"));
			Assert.That(Accepted("/Instance:Other").Instance, Is.EqualTo("Other"));
		}

		/// <summary>
		/// The one-letter short name each switch was granted. The old parser claimed every long name first and then
		/// each switch's own first letter, in declaration order, dropping - rather than reassigning - a letter already
		/// taken: so Port took P, and Password, PasswordEncrypted and Prompt were left with no short name at all. The
		/// script, being the unnamed default argument, never had one, so S is free and unrecognized.
		/// </summary>
		private static readonly Dictionary<char, string> _shortNames =
			new Dictionary<char, string>
			{
				{ 'A', "AliasName" },
				{ 'H', "Host" },
				{ 'I', "Instance" },
				{ 'P', "Port" },
				{ 'F', "File" },
				{ 'U', "User" },
				{ 'Q', "Quiet" },
				{ 'O', "Options" }
			};

		[Test]
		public void TheShortNamesAreTheFirstLettersThatDidNotCollide()
		{
			// Measured rather than read off the declarations: the old parser granted these in the order
			// Type.GetFields happened to return, which the runtime does not guarantee, and this fixture is the record
			// of what it actually granted. An empty value is never valid for any switch, so a name the parser knows
			// answers with the long name it belongs to and a name it does not know answers that it is unrecognized -
			// which is the whole table, the letters no switch has included.
			Dictionary<char, string> granted = new Dictionary<char, string>();
			for (char letter = 'A'; letter <= 'z'; letter++)
			{
				if (!Char.IsLetter(letter))
					continue;
				string argument = "/" + letter + ":";
				string errors = Refused(argument);
				string longName = LongNameOfABadValue(errors);
				if (longName == null)
					Assert.That(errors, Does.Contain("Unrecognized command line argument '" + argument + "'"), "what " + argument + " reported is neither a known switch nor an unknown one");
				else
					granted.Add(letter, longName);
			}
			Assert.That(Describe(granted), Is.EqualTo(Describe(_shortNames)));
		}

		/// <summary>The long name a bad-value report names, or null where the report is of something else.</summary>
		private static string LongNameOfABadValue(string errors)
		{
			const string prefix = "' is not a valid value for the '";
			int start = errors.IndexOf(prefix, StringComparison.Ordinal);
			if (start < 0)
				return null;
			start += prefix.Length;
			return errors.Substring(start, errors.IndexOf('\'', start) - start);
		}

		/// <summary>One line per pair, sorted, so that a short-name table that differs says how in the failure.</summary>
		private static string Describe(Dictionary<char, string> shortNames)
		{
			List<string> lines = new List<string>();
			foreach (KeyValuePair<char, string> pair in shortNames)
				lines.Add(pair.Key + " = " + pair.Value);
			lines.Sort(StringComparer.Ordinal);
			return String.Join(Environment.NewLine, lines);
		}

		[Test]
		public void NamesAreMatchedCaseSensitively()
		{
			// This surprises people and is nonetheless the behaviour to keep: a script that has been calling /File:
			// for twenty years is not helped by /file: starting to work, and an operator who types /file: today is
			// told so rather than left wondering why the switch was ignored.
			Assert.That(Accepted("/File:script.d4").File, Is.EqualTo("script.d4"));
			Assert.That(Refused("/file:script.d4"), Does.Contain("Unrecognized command line argument '/file:script.d4'"));
			Assert.That(Refused("/q+"), Does.Contain("Unrecognized command line argument '/q+'"));
		}

		[Test]
		public void ANameOnItsOwnIsTrueForABooleanAndAnErrorForAnythingElse()
		{
			Assert.That(Accepted("/Quiet").Quiet, Is.True);
			Assert.That(Accepted("/Prompt").Prompt, Is.True);
			// A missing value reads as the empty one in the report, which is what the old parser printed.
			Assert.That(Refused("/File"), Does.Contain("'' is not a valid value for the 'File' command line option"));
			Assert.That(Refused("/Port"), Does.Contain("'' is not a valid value for the 'Port' command line option"));
		}

		[Test]
		public void APlusMeansTrueAndAMinusMeansFalseForABooleanOnly()
		{
			Assert.That(Accepted("/Quiet+").Quiet, Is.True);
			Assert.That(Accepted("/Quiet-").Quiet, Is.False);
			Assert.That(Accepted("/PasswordEncrypted-").PasswordEncrypted, Is.False);
			// For anything else the plus or minus is simply where the name ended, and what follows it is the value -
			// so this is a host called "+" rather than an error, and a port of "-" is an error only because that is
			// not a number. Measured; it surprised the ticket that specified this fixture.
			Assert.That(Accepted("/Host+").Host, Is.EqualTo("+"));
			Assert.That(Refused("/Port-"), Does.Contain("'-' is not a valid value for the 'Port' command line option"));
		}

		[Test]
		public void AnEmptyValueIsNeverValid()
		{
			Assert.That(Refused("/File:"), Does.Contain("'' is not a valid value for the 'File' command line option"));
			Assert.That(Refused("/Quiet:"), Does.Contain("'' is not a valid value for the 'Quiet' command line option"));
		}

		[Test]
		public void TheNameEndsAtTheFirstColonPlusOrMinusAfterTheFirstCharacter()
		{
			// So a value may start with a minus: the colon is found first and everything after it is the value.
			Assert.That(Accepted("/Instance:-x").Instance, Is.EqualTo("-x"));
			// And a minus inside a name ends the name there, which leaves the rest of it as the value and the name
			// itself one the parser has never heard of.
			Assert.That(Refused("/Qu-iet"), Does.Contain("Unrecognized command line argument '/Qu-iet'"));
		}

		[Test]
		public void ThereIsNoPrefixMatching()
		{
			// Only the exact long names and the one-letter short names above: /Pa matches nothing, although it is a
			// prefix of two switch names and an abbreviation an operator might expect to work.
			Assert.That(Refused("/Pa:x"), Does.Contain("Unrecognized command line argument '/Pa:x'"));
			Assert.That(Refused("/Prom+"), Does.Contain("Unrecognized command line argument '/Prom+'"));
		}

		[Test]
		public void ASwitchPrefixWithNoNameIsUnrecognized()
		{
			Assert.That(Refused("/"), Does.Contain("Unrecognized command line argument '/'"));
			Assert.That(Refused("-"), Does.Contain("Unrecognized command line argument '-'"));
		}

		[Test]
		public void AnArgumentOfZeroLengthIsSkipped()
		{
			// An empty string on the command line is not the script, and not an error either.
			Assert.That(Accepted("", "select 1", "").Script, Is.EqualTo("select 1"));
		}

		[Test]
		public void ASwitchGivenTwiceIsADuplicate()
		{
			Assert.That(Refused("/Quiet+", "/Quiet-"), Does.Contain("Duplicate 'Quiet' argument"));
			Assert.That(Refused("/Host:a", "/Host:b"), Does.Contain("Duplicate 'Host' argument"));
			// The duplicate is reported before the second value is looked at, so a bad value there is not reported.
			Assert.That
			(
				Refused("/Quiet:x", "/Quiet:y"),
				Does.Contain("'x' is not a valid value for the 'Quiet' command line option")
					.And.Contain("Duplicate 'Quiet' argument")
					.And.Not.Contain("'y' is not a valid value")
			);
		}

		[Test]
		public void ASecondScriptIsADuplicate()
		{
			Assert.That(Refused("select 1", "select 2"), Does.Contain("Duplicate 'Script' argument"));
		}

		[Test]
		public void AScriptAndAFileTogetherAreBothAccepted()
		{
			// Not an error: the program reads the file over the top of the script, so the file wins. That is Run's
			// business rather than the parser's, and both values reach it.
			D4RunnerSettings settings = Accepted("select 1", "/File:script.d4");
			Assert.That(settings.Script, Is.EqualTo("select 1"));
			Assert.That(settings.File, Is.EqualTo("script.d4"));
		}

		[Test]
		public void ThePortIsAnInteger()
		{
			Assert.That(Accepted("/Port:8061").Port, Is.EqualTo(8061));
			Assert.That(Refused("/Port:eight"), Does.Contain("'eight' is not a valid value for the 'Port' command line option"));
		}

		[Test]
		public void TheOptionsAreNamedCaseInsensitivelyAndMayBeCombined()
		{
			Assert.That(Accepted("/Options:None").Options, Is.EqualTo(ScriptExecuteOption.None));
			Assert.That(Accepted("/Options:showsuccessstatus").Options, Is.EqualTo(ScriptExecuteOption.ShowSuccessStatus));
			Assert.That
			(
				Accepted("/Options:ShowPrepareTime, ShowExecutionTime").Options,
				Is.EqualTo(ScriptExecuteOption.ShowPrepareTime | ScriptExecuteOption.ShowExecutionTime)
			);
			Assert.That(Refused("/Options:Loud"), Does.Contain("'Loud' is not a valid value for the 'Options' command line option"));
		}

		[Test]
		public void AskingForTheUsageTextIsRefusedWithNothingReported()
		{
			// /? and /help are answered before any other switch is looked at, and the caller tells them from a bad
			// command line by there being nothing to report: it prints the usage text either way and exits 1.
			Assert.That(Refused("/?"), Is.Empty);
			Assert.That(Refused("-?"), Is.Empty);
			Assert.That(Refused("/help"), Is.Empty);
			Assert.That(Refused("/help+"), Is.Empty);
			// Which is also why a bad switch beside /? is never reported.
			Assert.That(Refused("/?", "/Nonsense"), Is.Empty);
		}

		[Test]
		public void ASpelledOutDenialIsNotAskingForTheUsageText()
		{
			// /help- and /help:x say "not help", and then there is no such switch on this program - so each is a
			// command line that was not understood rather than a request for the usage text.
			Assert.That(Refused("/help-"), Does.Contain("Unrecognized command line argument '/help-'"));
			Assert.That(Refused("/help:x"), Does.Contain("Unrecognized command line argument '/help:x'"));
			// And /h is not an abbreviation for it either: there is no such switch, the short names being case
			// sensitive like the long ones, and the capital H belongs to Host.
			Assert.That(Refused("/h"), Does.Contain("Unrecognized command line argument '/h'"));
			Assert.That(Refused("/H:"), Does.Contain("'' is not a valid value for the 'Host' command line option"));
		}

		[Test]
		public void TheUsageTextNamesEverySwitchWithTheShortFormItHas()
		{
			// Searched with every run of whitespace collapsed, because the text is wrapped and a phrase may straddle a
			// line break: Quiet's short form really is printed as "(short" at the end of one line and "form /Q)" at the
			// start of the next. This is the check that keeps the captured constant and the parser's own name table
			// from drifting apart - a switch that stopped being published, or a short form claimed for the wrong
			// switch, fails here.
			string usage = Unwrapped(D4RunnerCommandLine.Usage);
			foreach (KeyValuePair<char, string> pair in _shortNames)
			{
				string form = "(short form /" + pair.Key + ")";
				Assert.That(usage, Does.Contain(form), "the usage text does not publish " + pair.Value + "'s short form");
				Assert.That(usage.IndexOf(form, StringComparison.Ordinal), Is.EqualTo(usage.LastIndexOf(form, StringComparison.Ordinal)), "the usage text publishes " + form + " for more than one switch");
			}
			foreach (string name in new string[] { "AliasName", "Host", "Instance", "Port", "File", "User", "Password", "PasswordEncrypted", "Quiet", "Options", "Prompt" })
				Assert.That(usage, Does.Contain("/" + name), "the usage text does not name the " + name + " switch");
			Assert.That(usage, Does.Contain("@<file>"), "the usage text does not mention response files");
			Assert.That(usage, Does.Contain("<Script>"), "the usage text does not mention the script itself");
			// And no letter the parser does not answer to is published as a short form: Password, PasswordEncrypted
			// and Prompt lost P to Port and have none, the script never had one, and every remaining letter belongs
			// to nothing at all.
			for (char letter = 'A'; letter <= 'z'; letter++)
				if (Char.IsLetter(letter) && !_shortNames.ContainsKey(letter))
					Assert.That(usage, Does.Not.Contain("(short form /" + letter + ")"), "the usage text publishes /" + letter + " as a short form, which the parser does not accept");
		}

		/// <summary>The text with every run of whitespace collapsed to one space, so that a wrapped phrase can be found.</summary>
		private static string Unwrapped(string text)
		{
			StringBuilder result = new StringBuilder(text.Length);
			bool afterWhitespace = false;
			foreach (char character in text)
				if (Char.IsWhiteSpace(character))
					afterWhitespace = true;
				else
				{
					if (afterWhitespace && result.Length > 0)
						result.Append(' ');
					afterWhitespace = false;
					result.Append(character);
				}
			return result.ToString();
		}

		[Test]
		public void TheUsageTextIsWrappedAtEightyColumns()
		{
			// NOT a characterization: the old parser wrapped this to the *running console's* width, and a captured
			// constant is wrapped once. 80 is what it produced with its output redirected, which is the width every
			// scheduled task and every piped run has always seen. docs/migration-notes.md records the change.
			string usage = D4RunnerCommandLine.Usage;
			Assert.That(usage, Does.EndWith("\n"), "the usage text does not end with a line break");
			Assert.That(usage, Does.Not.Contain("\r"), "the usage text carries carriage returns; it was written with line feeds alone");
			foreach (string line in usage.Split('\n'))
				Assert.That(line.Length, Is.LessThanOrEqualTo(80), "a usage line is wider than 80 columns: " + line);
		}

		[Test]
		public void AResponseFileIsLexedIntoFurtherArguments()
		{
			string directory = TestEnvironment.NewDirectory("D4RunnerCommandLine");
			try
			{
				// A quoted argument keeps the spaces inside it, which is the only way a script reaches this program
				// from a response file.
				string path = WriteResponseFile(directory, "options.rsp", "/Quiet+ /Port:8061\r\n\"select 1\"\r\n");
				D4RunnerSettings settings = Accepted("@" + path);
				Assert.That(settings.Quiet, Is.True);
				Assert.That(settings.Port, Is.EqualTo(8061));
				Assert.That(settings.Script, Is.EqualTo("select 1"));
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void AResponseFileMayNameAnotherOne()
		{
			string directory = TestEnvironment.NewDirectory("D4RunnerCommandLine");
			try
			{
				string inner = WriteResponseFile(directory, "inner.rsp", "/Port:8061");
				string outer = WriteResponseFile(directory, "outer.rsp", "/Quiet+ @" + inner);
				D4RunnerSettings settings = Accepted("@" + outer);
				Assert.That(settings.Quiet, Is.True);
				Assert.That(settings.Port, Is.EqualTo(8061));
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void AResponseFileThatNamesItselfIsAnError()
		{
			// NOT a characterization, and the one defect fixed along the way: the old parser recursed with no depth
			// limit, so a file naming itself took the process down with a stack overflow, which no catch block can
			// answer. It is now a command line that was not understood.
			string directory = TestEnvironment.NewDirectory("D4RunnerCommandLine");
			try
			{
				string path = Path.Combine(directory, "loop.rsp");
				WriteResponseFile(directory, "loop.rsp", "/Quiet+ @" + path);
				Assert.That(Refused("@" + path), Does.Contain("nested"));
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void AnEmptyResponseFileSaysNothingAndIsNotAnError()
		{
			string directory = TestEnvironment.NewDirectory("D4RunnerCommandLine");
			try
			{
				string path = WriteResponseFile(directory, "empty.rsp", String.Empty);
				Assert.That(Accepted("@" + path, "select 1").Script, Is.EqualTo("select 1"));
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void AResponseFileThatCannotBeOpenedIsReportedAndDoesNotFailTheParse()
		{
			// NOTE: reporting a problem and then answering "the command line was understood" is odd, and it is what
			// this program has always done - the old parser's own catch block returned "no error" after writing the
			// message. Preserved deliberately: a script naming a response file that is not there today gets the
			// message and then runs with whatever the rest of the command line said, and refusing the command line
			// instead would change this program's exit code for that input. Changing it needs a ticket of its own.
			string directory = TestEnvironment.NewDirectory("D4RunnerCommandLine");
			try
			{
				string path = Path.Combine(directory, "absent.rsp");
				D4RunnerSettings settings;
				string errors;
				Assert.That(TryParse(new string[] { "@" + path, "/Quiet+" }, out settings, out errors), Is.True);
				Assert.That(errors, Does.Contain("Error: Can't open command line argument file '" + path + "'"));
				Assert.That(settings.Quiet, Is.True, "the rest of the command line was not parsed");
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void ABackslashInAResponseFileEscapesADoubleQuoteAndIsOtherwiseLiteral()
		{
			string directory = TestEnvironment.NewDirectory("D4RunnerCommandLine");
			try
			{
				// A backslash before anything but a double quote is itself, so a Windows path needs no doubling -
				// which is the whole reason this rule matters to anyone writing a response file.
				string plain = WriteResponseFile(directory, "plain.rsp", @"/File:C:\scripts\run.d4");
				Assert.That(Accepted("@" + plain).File, Is.EqualTo(@"C:\scripts\run.d4"));

				// Before a double quote it escapes it - and then leaves the quote to be read again as a quoting
				// delimiter, so the same character both lands in the value and opens the quoted run that follows.
				// That is the vendored lexer's own behaviour, reproduced deliberately (see LexArguments), and it is
				// why the value below ends up as one argument with a quote and a space in it.
				string escaped = WriteResponseFile(directory, "escaped.rsp", "/Instance:a\\\"b c\"");
				Assert.That(Accepted("@" + escaped).Instance, Is.EqualTo("a\"b c"));

				// NOT a characterization, and the one behaviour a differential run over the two lexers found to
				// differ: the vendored lexer dropped a backslash that was the file's very last character, because it
				// reached the end of the file by throwing out of the loop that counted backslashes before appending
				// the one it had read. A character the file carries is kept instead. docs/migration-notes.md records it.
				string trailing = WriteResponseFile(directory, "trailing.rsp", @"/Instance:ab\");
				Assert.That(Accepted("@" + trailing).Instance, Is.EqualTo(@"ab\"));
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void AnUnbalancedQuoteInAResponseFileIsAnError()
		{
			string directory = TestEnvironment.NewDirectory("D4RunnerCommandLine");
			try
			{
				string path = WriteResponseFile(directory, "unbalanced.rsp", "\"select 1");
				Assert.That(Refused("@" + path), Does.Contain("Error: Unbalanced "));
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void AResponseFileMayAskForTheUsageText()
		{
			// The usage request is looked for in the expanded argument list, response files included, which is what
			// the old parser did: it ran a pass of its own over the whole list before parsing anything.
			string directory = TestEnvironment.NewDirectory("D4RunnerCommandLine");
			try
			{
				string path = WriteResponseFile(directory, "help.rsp", "/?");
				Assert.That(Refused("@" + path), Is.Empty);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		/// <summary>Writes a response file exactly as given - no trailing line break is added.</summary>
		private static string WriteResponseFile(string directory, string name, string content)
		{
			string path = Path.Combine(directory, name);
			System.IO.File.WriteAllText(path, content, new UTF8Encoding(false));
			return path;
		}
	}
}
