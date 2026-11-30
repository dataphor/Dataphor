/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

using NUnit.Framework;

using Alphora.Dataphor.Dataphoria.Designers;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The nine designer class names the shipped <c>Frontend</c> library puts in the catalog, resolved the way the
	/// development environment resolves them. This is a catalog-data-to-code contract: the names are stored as
	/// <c>"&lt;type&gt;,Dataphoria"</c> strings in the <c>Designers</c> table and
	/// <c>Dataphoria.OpenDesigner</c> hands each to <c>Type.GetType(name, true)</c>, so renaming the assembly or moving
	/// one of these five classes to another namespace breaks every existing catalog - and the failure in a shipped
	/// environment is a type-load exception when a user opens a document.
	/// </summary>
	/// <remarks>
	/// Read from the repository's own <c>Register.d4</c> rather than from a running server, because the registration
	/// script is the source of these strings; a catalog built from it carries whatever it said. The table has nine rows
	/// and five distinct class names - the plain text editor serves four document types.
	/// </remarks>
	[TestFixture]
	public class DesignerRegistrationTest
	{
		private const string RegisterScriptPath = "libraries/Frontend/Documents/Register.d4";

		private const int ExpectedRowCount = 9;

		/// <summary>
		/// The ClassName of each row of the Designers table's seed insert, in script order. Taken from the statement
		/// that fills the table rather than from the whole file, so that a second table's rows cannot be read as these.
		/// </summary>
		private static IEnumerable<string> DesignerClassNames()
		{
			string path = Path.Combine(TestRepository.Directory, RegisterScriptPath.Replace('/', Path.DirectorySeparatorChar));
			if (!File.Exists(path))
				throw new InvalidOperationException(String.Format("The Frontend library's registration script \"{0}\" is not in the repository.", path));
			string script = File.ReadAllText(path);

			const string statementStart = "if not exists (Designers) then";
			const string statementEnd = "into Designers;";
			int start = script.IndexOf(statementStart, StringComparison.Ordinal);
			if (start < 0)
				throw new InvalidOperationException("The registration script no longer seeds the Designers table with \"" + statementStart + "\".");
			int end = script.IndexOf(statementEnd, start, StringComparison.Ordinal);
			if (end < 0)
				throw new InvalidOperationException("The registration script's Designers insert no longer ends with \"" + statementEnd + "\".");

			List<string> names = new List<string>();
			foreach (Match match in Regex.Matches(script.Substring(start, end - start), "\"(?<name>[^\"]*)\"\\s+ClassName"))
				names.Add(match.Groups["name"].Value);
			return names;
		}

		[Test]
		public void TheDesignersTableSeedsNineRows()
		{
			Assert.That(DesignerClassNames(), Has.Exactly(ExpectedRowCount).Items);
		}

		[TestCaseSource(nameof(DesignerClassNames))]
		public void EachDesignerClassNameResolvesToADesigner(string className)
		{
			Type type = null;
			Assert.DoesNotThrow(() => { type = Type.GetType(className, true); }, className);
			Assert.That(type, Is.Not.Null);
			Assert.That(type.IsPublic, Is.True, "a designer the environment creates from outside its assembly must be public");
			Assert.That(type.IsAbstract, Is.False);
			Assert.That(typeof(IDesigner).IsAssignableFrom(type), Is.True, "must implement IDesigner");
		}
	}
}
