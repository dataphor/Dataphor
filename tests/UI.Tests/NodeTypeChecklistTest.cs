/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using NUnit.Framework;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// Holds the node-type checklist page to the shipped node-type table. The checklist is the record of which parts of
	/// the user interface have been seen working on .NET 10, and it is kept by hand because what a person saw on screen
	/// is what it is worth; a page kept by hand rots as soon as the thing it describes changes. This case is what stops
	/// that: a node type that arrives in or leaves <c>libraries/Frontend/Documents/Windows.NodeTypes.dnt</c> fails the
	/// run until the page gains or loses its row.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The same mechanism as <c>EverySystemTableHasAGeneratedPage</c> uses for the generated system-table pages, and the
	/// companion to <see cref="NodeTypeRegistrationTest"/>, which holds the same table to the classes behind it.
	/// </para>
	/// <para>
	/// Asserted as an ordered sequence rather than as a set, because the page says its rows are in the table's own
	/// order; a row inserted in the wrong place is a page that is harder to read against the file it describes.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class NodeTypeChecklistTest
	{
		private const string ChecklistPath = "docs/contributing/node-type-checklist.md";

		/// <summary>
		/// A table row whose first cell is a single backquoted lower-case identifier - which is how the two node-type
		/// tables name their rows, and nothing else on the page does: every other table's first cell is a sentence, a
		/// file path or a pass name, none of which match.
		/// </summary>
		private static readonly Regex _nodeTypeRow =
			new Regex(@"^\|\s*`(?<name>[a-z][a-z0-9]*)`\s*\|(?<rest>.*)\|\s*$", RegexOptions.Compiled);

		[Test]
		public void TheChecklistNamesExactlyTheShippedNodeTypes()
		{
			List<string> inTheTable =
				System.Xml.Linq.XDocument.Parse(NodeTypes.ReadWrappedDocument()).Root
					.Descendants()
					.Where(element => element.Name.LocalName == "nodetype")
					.Select(element => (string)element.Attribute("name"))
					.ToList();

			List<string> onThePage = new List<string>();
			List<string> withoutAStatus = new List<string>();
			foreach (string line in File.ReadLines(TestRepository.Resolve(ChecklistPath)))
			{
				Match match = _nodeTypeRow.Match(line);
				if (!match.Success)
					continue;

				onThePage.Add(match.Groups["name"].Value);

				// The row's remaining cells are "Seen in | Status | Observed"; the status is the one that must not be
				// blank, because a blank status is a row nobody has filled in rather than a row that says "no document".
				string[] cells = match.Groups["rest"].Value.Split('|');
				if ((cells.Length < 3) || String.IsNullOrWhiteSpace(cells[1]))
					withoutAStatus.Add(match.Groups["name"].Value);
			}

			Assert.That(onThePage, Is.EqualTo(inTheTable), ChecklistPath);
			Assert.That(withoutAStatus, Is.Empty, "rows with no status");
		}
	}
}
