/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;
using System.Text;

namespace Alphora.Dataphor.Cli
{
	/// <summary>The real console's keyboard, read without turning Ctrl+C into an ordinary key.</summary>
	/// <remarks>
	/// Deliberately not <see cref="ConsoleKeySource"/>, which sets <see cref="Console.TreatControlCAsInput"/> for the
	/// length of one read because the D4 prompt needs Ctrl+C to clear the line being edited. A password prompt has no
	/// line to clear, and Ctrl+C at one must do what it does everywhere else in this program - end it - which it only
	/// does while the signal is still a signal.
	/// </remarks>
	internal sealed class PlainConsoleKeySource : IKeySource
	{
		public ConsoleKeyInfo ReadKey()
		{
			return Console.ReadKey(true);
		}
	}

	/// <summary>One secret a person types at a prompt, read with nothing at all drawn as it is typed.</summary>
	/// <remarks>
	/// <para>
	/// "Masked" means that the typing is not shown, and not that it is shown as asterisks: nothing is echoed at all, not
	/// even one character per key. A count of characters is something anybody behind the operator can read, and it buys
	/// the operator nothing.
	/// </para>
	/// <para>
	/// Not <see cref="LineReader"/>, which draws the line it holds every time that line changes - the one thing a
	/// password prompt must not do. Enter submits and Backspace deletes the last character; every other control key is
	/// ignored, because with nothing drawn there is no cursor to move and no line to recall.
	/// </para>
	/// <para>
	/// Public, over the same <see cref="IKeySource"/> seam <see cref="LineReader"/> takes its keys through, so that a
	/// test can drive it with a scripted sequence of key presses and assert that the writer it was given carries none
	/// of what was typed.
	/// </para>
	/// </remarks>
	public sealed class MaskedReader
	{
		public MaskedReader(IKeySource keys, TextWriter output)
		{
			_keys = keys;
			_output = output;
		}

		private readonly IKeySource _keys;
		private readonly TextWriter _output;

		/// <summary>Writes <paramref name="prompt"/>, reads until Enter, and answers exactly what was typed.</summary>
		/// <remarks>
		/// Nothing is trimmed and nothing is normalized: a password is the characters it is made of, a trailing space
		/// included, and a reader that tidied one would set a password its owner cannot type again.
		/// </remarks>
		public string ReadSecret(string prompt)
		{
			_output.Write(prompt);
			StringBuilder result = new StringBuilder();
			while (true)
			{
				ConsoleKeyInfo key = _keys.ReadKey();
				if (key.Key == ConsoleKey.Enter)
				{
					// The line break the operator's Enter did not echo, so that what is written next starts on a row of
					// its own.
					_output.WriteLine();
					return result.ToString();
				}

				if (key.Key == ConsoleKey.Backspace)
				{
					if (result.Length > 0)
						result.Length = result.Length - 1;
				}
				else if ((key.KeyChar != '\0') && !Char.IsControl(key.KeyChar))
					result.Append(key.KeyChar);
			}
		}
	}
}
