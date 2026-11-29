/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

using NUnit.Framework;

using Alphora.Dataphor.Frontend.Client;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// Every form document in the repository is turned into a node tree, through the shipped node-type table and the
	/// client's own deserializer. <c>FormDocumentCorpusTest</c> in <c>DAE.Server.Tests</c> asks whether each document
	/// parses as XML; this asks the harder question - whether every element it names still has a class behind it and
	/// every attribute still has a property - which is the question a port of the client has to answer.
	/// </summary>
	/// <remarks>
	/// <para>
	/// No server and no session. Deserializing sets properties only: a node's setters guard on <c>Active</c>, which is
	/// false until something activates the tree, so no control is created and nothing reaches a host. If a future node's
	/// setter does reach for one, this is where it shows up, and the answer is to exclude that property with a reason -
	/// not to give this fixture a fake host.
	/// </para>
	/// <para>
	/// The root element of a form document is <c>&lt;interface&gt;</c> and no node-type table has an <c>interface</c>
	/// entry, so the root object has to be supplied, exactly as <c>Session.LoadForm</c> supplies it. With <c>null</c>
	/// instead, every document fails with <c>Class (interface) not found</c>. docs/architecture/frontend.md explains it.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class FormDocumentNodeTreeTest
	{
		/// <summary>The class the table has for a form document's root, which the deserializer is handed rather than finding.</summary>
		private const string RootClassName = "FormInterface";

		private const string FormExtension = ".dfd";
		private const string CustomizationExtension = ".dfdx";

		/// <summary>The counts the corpus has today, asserted so that a document which stops being discovered fails the run rather than shrinking it.</summary>
		private const int ExpectedFormCount = 54;

		private const int ExpectedCustomizationCount = 26;

		/// <summary>The three attributes the two excluded documents name on an element that has no property for any of them.</summary>
		private static readonly string[] _searchMemberErrors =
		{
			"Member (title) not found for class (Alphora.Dataphor.Frontend.Client.Windows.Search)",
			"Member (document) not found for class (Alphora.Dataphor.Frontend.Client.Windows.Search)",
			"Member (lookupcolumnname) not found for class (Alphora.Dataphor.Frontend.Client.Windows.Search)"
		};

		private const string SearchMemberReason =
			"its search element names title, document and lookupcolumnname, which Search has no property for; debt-security-stale-form-documents";

		/// <summary>
		/// The documents that do not deserialize cleanly, each with the text its errors must carry and the ticket that
		/// owns the cause. Asserted both ways: a document that starts deserializing cleanly fails its case, so an entry
		/// cannot outlive its defect.
		/// </summary>
		/// <remarks>
		/// Both are content defects in a shipped library rather than port defects - each has a <c>&lt;search&gt;</c>
		/// element carrying three attributes the search element has no property for, so the client drops them and opens
		/// the form with an uncaptioned search box. It behaves the same way on .NET Framework.
		/// </remarks>
		private static readonly Dictionary<string, (string Reason, string[] Errors)> _exclusions =
			new Dictionary<string, (string Reason, string[] Errors)>(StringComparer.OrdinalIgnoreCase)
			{
				{ "libraries/Security/Documents/GroupRightBrowse.dfd", (SearchMemberReason, _searchMemberErrors) },
				{ "libraries/Security/Documents/RoleRightBrowse.dfd", (SearchMemberReason, _searchMemberErrors) }
			};

		private NodeTypeTable _nodeTypes;

		[OneTimeSetUp]
		public void LoadTheNodeTypeTable()
		{
			_nodeTypes = NodeTypes.Load();
		}

		public static IEnumerable<TestCaseData> FormDocuments()
		{
			foreach (string path in EnumerateFormDocuments().Where(path => !IsCustomization(path)))
				yield return new TestCaseData(path).SetName(path);
		}

		/// <summary>
		/// One form document becomes a node tree, with the errors the deserializer collected being none unless the
		/// document is excluded above.
		/// </summary>
		[TestCaseSource(nameof(FormDocuments))]
		public void Deserializes(string relativePath)
		{
			Deserializer deserializer = new Deserializer(_nodeTypes);

			// Read the bytes as text and deserialize from there, never an XML reader over the path: all but two documents
			// in the tree declare encoding="utf-16" while holding UTF-8 bytes, so a reader that honours the declaration
			// refuses the file. The product reads them the same way, through a StreamReader; see
			// FormDocumentCorpusTest.Reads in DAE.Server.Tests, whose comment this one follows.
			string text = File.ReadAllText(TestRepository.Resolve(relativePath));

			// A node is a Disposable and the tree is fifty trees over the run, so each one is released here rather than
			// left to the collector, as NodeTypeRegistrationTest releases the single nodes it builds. Disposing an
			// unactivated tree is also worth asserting in itself: it is what a client does when a form fails to load.
			object root = null;
			try
			{
				Assert.DoesNotThrow(() => { root = deserializer.Deserialize(text, _nodeTypes.CreateInstance(RootClassName)); }, relativePath);
				Assert.That(root, Is.InstanceOf<IFormInterface>(), relativePath);

				// More than the root: a document whose children all failed to build would otherwise pass this case.
				Assert.That(CountNodes((INode)root), Is.GreaterThan(1), relativePath);

				List<string> errors = deserializer.Errors.Select(error => error.Message).ToList();
				if (_exclusions.TryGetValue(relativePath, out (string Reason, string[] Errors) exclusion))
				{
					Assert.That(errors, Is.Not.Empty, String.Format("\"{0}\" is excluded from this pass ({1}) but now deserializes cleanly. Remove its entry so that the case asserts the clean load.", relativePath, exclusion.Reason));
					foreach (string expected in exclusion.Errors)
						Assert.That
						(
							errors.Any(error => error.Contains(expected, StringComparison.Ordinal)),
							Is.True,
							String.Format("\"{0}\" still fails, but no longer for the recorded reason ({1}): {2}", relativePath, exclusion.Reason, String.Join(" / ", errors))
						);
				}
				else
					Assert.That(errors, Is.Empty, relativePath);
			}
			finally
			{
				((IDisposable)root)?.Dispose();
			}
		}

		/// <summary>
		/// The walk and the exclusions are themselves asserted: a renamed root or Documents folder, a lost extension or
		/// an exclusion naming a document that is no longer there would otherwise shrink this pass silently.
		/// </summary>
		[Test]
		public void TheCorpusIsTheSizeItWas()
		{
			List<string> documents = EnumerateFormDocuments();
			Assert.That(documents.Count(path => !IsCustomization(path)), Is.EqualTo(ExpectedFormCount), FormExtension);
			// The customizations are deliberately out of scope: merging a .dfdx needs the document pipe to resolve its
			// ancestor expressions, which are D4 and need a server. FormCustomizationTest in DAE.Server.Tests merges all
			// of them against a real one, and FormDocumentCorpusTest proves they parse. Counted here so a new one is noticed.
			Assert.That(documents.Count(IsCustomization), Is.EqualTo(ExpectedCustomizationCount), CustomizationExtension);
			Assert.That(_exclusions.Keys, Is.SubsetOf(documents));
		}

		private static bool IsCustomization(string path)
		{
			return path.EndsWith(CustomizationExtension, StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>
		/// The form documents of every library folder directly under <c>libraries</c>, <c>samples</c> and
		/// <c>tests/libraries</c>, as repository-relative paths with forward slashes.
		/// </summary>
		/// <remarks>
		/// The same walk as <c>FormDocumentCorpusTest.EnumerateFormDocuments</c> in <c>DAE.Server.Tests</c>, duplicated
		/// rather than shared because a test assembly must not reference another one. <c>tests/TestFixtures</c>
		/// (<c>Dataphor.TestFixtures</c>) now exists and is where the walk goes if a third consumer wants it; it holds
		/// the server fixtures the two test projects share and nothing that reads the repository, so moving the walk
		/// there would be the first of its kind rather than a tidy-up.
		/// </remarks>
		private static List<string> EnumerateFormDocuments()
		{
			string repository = TestRepository.Directory;
			List<string> result = new List<string>();
			foreach (string root in new[] { "libraries", "samples", Path.Combine("tests", "libraries") })
			{
				string rootDirectory = Path.Combine(repository, root);
				if (!Directory.Exists(rootDirectory))
					continue;
				foreach (string libraryDirectory in Directory.EnumerateDirectories(rootDirectory))
				{
					string documentsDirectory = Path.Combine(libraryDirectory, "Documents");
					if (!Directory.Exists(documentsDirectory))
						continue;
					foreach (string file in Directory.EnumerateFiles(documentsDirectory, "*", SearchOption.AllDirectories))
					{
						string extension = Path.GetExtension(file);
						if (String.Equals(extension, FormExtension, StringComparison.OrdinalIgnoreCase) || String.Equals(extension, CustomizationExtension, StringComparison.OrdinalIgnoreCase))
							result.Add(Path.GetRelativePath(repository, file).Replace('\\', '/'));
					}
				}
			}
			result.Sort(StringComparer.OrdinalIgnoreCase);
			return result;
		}

		private static int CountNodes(INode node)
		{
			int total = 1;
			foreach (INode child in node.Children)
				total += CountNodes(child);
			return total;
		}
	}
}
