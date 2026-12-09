/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml.Linq;

using NUnit.Framework;

using Alphora.Dataphor.Frontend.Client;

// BOP's Serializer and Deserializer share their names with the client's overrides of them, which are what this fixture
// uses; only the shared constants and the name comparison are wanted from BOP itself.
using Persistence = Alphora.Dataphor.BOP.Persistence;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// Every form document in the repository is put through the code path the form designer's <em>Save</em> uses, and
	/// what comes out is compared with what went in. A form document is one of this project's declared compatibility
	/// surfaces and the designer is the only thing in the product that writes one, so a save that reshaped a form would
	/// damage every application the first time someone opened and saved a form in the designer.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <c>FormDesigner.RequestSave</c> does five things: it asks the session for a
	/// <see cref="Alphora.Dataphor.Frontend.Client.Serializer"/> (BOP's serializer with one override - it writes no
	/// element namespace, node element names being resolved through the node-type table instead), hands it what the
	/// load of this document could not read, serializes the interface it has been editing into a fresh
	/// <see cref="XDocument"/>, shows the serializer's errors as warnings, and writes the document out through an
	/// indenting UTF-8 <c>XmlWriter</c>. The last step is formatting and encoding; the first three are where a document
	/// can lose something, and they are what this fixture reproduces.
	/// </para>
	/// <para>
	/// The comparison is over the tree, not the text: the writer orders attributes its own way, so two documents that
	/// differ as text can be the same form. <see cref="FrontendClientSerializationTest"/> records that reasoning at its
	/// own round trip. No document in the corpus carries element text - measured over all 54 - but the comparer still
	/// looks for it, because BOP reads none and a document that grew some would lose it with nothing reported.
	/// </para>
	/// <para>
	/// No server, no session and no designer window, for the same reason <see cref="FormDocumentNodeTreeTest"/> needs
	/// none: deserializing only sets properties, and a node's setters guard on <c>Active</c>. Serializing, however,
	/// reads every published getter, which nothing had exercised without a host before. A getter that reaches for a
	/// control lands in <c>Serializer.Errors</c> rather than throwing, and shows up here as a recorded difference - the
	/// answer to one is to record it with its reason, never to give this fixture a fake host.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class FormDocumentRoundTripTest
	{
		/// <summary>The class the table has for a form document's root, which the deserializer is handed rather than finding.</summary>
		private const string RootClassName = "FormInterface";

		/// <summary>The element name a saved form must have, and the one every reader of a form document looks for.</summary>
		private const string RootElementName = "interface";


		/// <summary>
		/// An attribute the document did not have, written back at the node's own default value. BOP leaves a property
		/// out only when the property's <c>[DefaultValue]</c> matches the value it is about to write, and in these two
		/// cases it cannot match. <c>Grid</c>'s <c>[DefaultValue(false)]</c> sits on the private field
		/// <c>_useNaturalMaxWidth</c> rather than on the <c>UseNaturalMaxWidth</c> property BOP serializes
		/// (<c>Grid.cs:1008</c>), and attributes are read from the member being written. <c>Image</c>'s names the
		/// <c>StretchRatio</c> of <c>DAE.Client.Controls.StretchStyles</c> while the property's type is
		/// <c>Frontend.Client.StretchStyles</c> (<c>DataElement.cs:468</c>), and two boxed enums of different types
		/// never compare equal. Both write the value a fresh node already has, so the saved form is the same form -
		/// this is noise in the file, not a changed form.
		/// </summary>
		private const string AddedUnmatchedDefaultVerdict =
			"normalization - an attribute added at the node's own default value, the node's [DefaultValue] being one BOP cannot match; debt-node-defaults-are-unchecked";

		/// <summary>
		/// An attribute the document had and the save leaves out, because it states the node's own default:
		/// <c>nilifblank="True"</c> on a text box, <c>height="6"</c> on a text editor and <c>language="CSharp"</c> on a
		/// script action. Each of those three properties carries a <c>[DefaultValue]</c> that agrees with its field's
		/// initial value, so reading the saved document back gives the same value the document named.
		/// </summary>
		private const string DroppedRedundantDefaultVerdict =
			"deliberate normalization - the document states the node's actual default, so the save leaves the attribute out and the saved form is the same form";

		/// <summary>
		/// An attribute the document had, dropped by the save, where dropping it changes the form. <c>NotifyAction</c>
		/// declares <c>[DefaultValue(NotifyIcon.Info)]</c> but its field has no initializer, so a fresh node's
		/// <c>TipIcon</c> is <c>NotifyIcon.None</c> (<c>NotifyAction.cs:34</c>). The save therefore reads <c>Info</c>,
		/// believes it to be the default, writes nothing - and the form reloads with no icon.
		/// </summary>
		private const string DroppedWrongDefaultVerdict =
			"defect - the node's [DefaultValue] disagrees with the value a fresh node has, so the save drops the attribute and the saved form loses the setting; debt-node-defaults-are-unchecked";

		/// <summary>
		/// A namespace declaration the serializer does not carry over. The serializer declares the one namespace a node
		/// document uses - <c>bop</c> - and nothing else, so an unused declaration a document happens to carry is not
		/// written back. Nothing in the document uses the <c>ibop</c> prefix: it is a historic artifact.
		/// </summary>
		private const string UnusedNamespaceVerdict =
			"deliberate normalization - an unused namespace declaration the serializer does not carry over; no element or attribute in the document uses the prefix";

		/// <summary>
		/// A value written in a different form from the one the document had, because BOP converts through
		/// <c>TypeDescriptor.GetConverter(type).ConvertToString(value)</c> (<c>ReflectionUtility.cs:146</c>), which
		/// formats in the machine's current culture. The two schedule documents hold <c>startdate="2026-12-01"</c> and
		/// a save on this machine writes <c>12/1/2026</c> - the same date, in text another machine's culture can read
		/// as a different date or not at all. Every culture-sensitive value type is affected, not only dates.
		/// </summary>
		private const string CultureDateVerdict =
			"defect - a date is written in the machine's current culture rather than the form the document had, so a form saved on one machine is not portable to another; bug-saved-values-depend-on-machine-locale";

		/// <summary>
		/// The documents a designer save does not give back unchanged, each with the verdict and the exact difference
		/// lines its failure must carry. Asserted both ways and to the line: a document that starts round-tripping
		/// cleanly fails its case, and so does one that grows a difference the entry does not name, so an entry cannot
		/// outlive its cause and a recorded document does not become a blind spot.
		/// </summary>
		private static readonly Dictionary<string, (string Verdict, string[] Differences)> _differences =
			new Dictionary<string, (string Verdict, string[] Differences)>(StringComparer.OrdinalIgnoreCase)
			{
				{
					"libraries/Frontend/Documents/DropDependents.dfd",
					(
						AddedUnmatchedDefaultVerdict,
						new[] { "interface/row(RootRow)/group(Group)/column(RootBrowseColumn)/row(GridRow)/grid(Grid): the attribute usenaturalmaxwidth=\"False\" is added" }
					)
				},
				{
					"libraries/Frontend/Documents/UnloadLibrary.dfd",
					(
						AddedUnmatchedDefaultVerdict,
						new[] { "interface/row(RootDeleteRow)/column(Column)/group(DeleteGroup)/column(Element1)/grid(Grid): the attribute usenaturalmaxwidth=\"False\" is added" }
					)
				},
				{
					"libraries/Frontend/Documents/UnregisterLibrary.dfd",
					(
						AddedUnmatchedDefaultVerdict,
						new[] { "interface/row(RootDeleteRow)/column(Column)/group(DeleteGroup)/column(Element1)/grid(Grid): the attribute usenaturalmaxwidth=\"False\" is added" }
					)
				},
				{
					"libraries/Frontend/Documents/UpgradeBrowse.dfd",
					(
						AddedUnmatchedDefaultVerdict,
						new[] { "interface/column(RootColumn)/row(Row)/grid(Grid): the attribute usenaturalmaxwidth=\"False\" is added" }
					)
				},
				{
					// The three attributes of their search element that Search has no property for were lost here until
					// a save began writing back what the load could not read; see ASaveGivesBackWhatTheLoadCouldNotRead.
					// FormDocumentNodeTreeTest still records the three load errors, which are unchanged: the load cannot
					// read them any better than before, it just no longer deletes them.
					"libraries/Security/Documents/GroupRightBrowse.dfd",
					(
						AddedUnmatchedDefaultVerdict,
						new[] { "interface/column(RootBrowseColumn)/row(GridRow)/grid(Grid): the attribute usenaturalmaxwidth=\"False\" is added" }
					)
				},
				{
					"libraries/Security/Documents/RoleRightBrowse.dfd",
					(
						AddedUnmatchedDefaultVerdict,
						new[] { "interface/column(RootBrowseColumn)/row(GridRow)/grid(Grid): the attribute usenaturalmaxwidth=\"False\" is added" }
					)
				},
				{
					"samples/Sample.Components/Documents/Sample01.dfd",
					(
						DroppedRedundantDefaultVerdict + "; " + AddedUnmatchedDefaultVerdict,
						new[]
						{
							"interface/row(RootRow)/group(Sample01Group)/column(SampleColumn)/group(FindGroup)/row(Row2)/textbox(EntryTextBox): the attribute nilifblank=\"True\" is lost",
							"interface/row(RootRow)/group(Sample01Group)/column(SampleColumn)/grid(Grid1): the attribute usenaturalmaxwidth=\"False\" is added"
						}
					)
				},
				{
					"samples/Sample.Components/Documents/Sample03.dfd",
					(
						AddedUnmatchedDefaultVerdict,
						new[] { "interface/row(MainRow)/group(SampleGroup)/column(SampleColumn)/grid(VehiclesGrid): the attribute usenaturalmaxwidth=\"False\" is added" }
					)
				},
				{
					"samples/Sample.Components/Documents/Sample07.dfd",
					(
						AddedUnmatchedDefaultVerdict + "; " + DroppedRedundantDefaultVerdict,
						new[]
						{
							"interface/row(MainRow)/column(Column1)/group(Sample07Group)/column(Column2)/grid(CountriesGrid): the attribute usenaturalmaxwidth=\"False\" is added",
							"interface/row(MainRow)/column(Column1)/group(Sample07Group)/column(Column2)/group(FilterGroup)/column(Column3)/row(Row1)/textbox(NameTextBox): the attribute nilifblank=\"True\" is lost",
							"interface/row(MainRow)/column(Column1)/group(Sample07Group)/column(Column2)/group(FilterGroup)/column(Column3)/row(Row1)/textbox(ContinentTextBox): the attribute nilifblank=\"True\" is lost",
							"interface/row(MainRow)/column(Column1)/group(Sample07Group)/column(Column2)/group(FilterGroup)/column(Column3)/row(Row1)/numerictextbox(NumericTextBox1): the attribute nilifblank=\"True\" is lost",
							"interface/row(MainRow)/column(Column1)/group(Sample07Group)/column(Column2)/group(FilterGroup)/column(Column3)/row(Row1)/numerictextbox(NumericTextBox2): the attribute nilifblank=\"True\" is lost"
						}
					)
				},
				{
					"samples/Sample.Components/Documents/Sample08.dfd",
					(
						AddedUnmatchedDefaultVerdict,
						new[] { "interface/row(MainRow)/column(Column1)/group(Sample08Group)/column(Column2)/grid(CountriesGrid): the attribute usenaturalmaxwidth=\"False\" is added" }
					)
				},
				{
					"samples/Sample.Components/Documents/Sample10.dfd",
					(
						AddedUnmatchedDefaultVerdict,
						new[] { "interface/row(MainRow)/column(Column1)/group(Sample10Group)/column(Column2)/group(Group1)/column(Column4)/grid(Grid1): the attribute usenaturalmaxwidth=\"False\" is added" }
					)
				},
				{
					"samples/Sample.Components/Documents/Sample11MTH.dfd",
					(
						AddedUnmatchedDefaultVerdict,
						new[] { "interface/row(RootRow)/group(Group1)/column(Column1)/row(Row)/grid(Grid): the attribute usenaturalmaxwidth=\"False\" is added" }
					)
				},
				{
					"samples/Sample.Components/Documents/Sample11STH.dfd",
					(
						AddedUnmatchedDefaultVerdict,
						new[] { "interface/row(RootRow)/group(Group1)/column(Column1)/row(Row1)/grid(Grid): the attribute usenaturalmaxwidth=\"False\" is added" }
					)
				},
				{
					"samples/Sample.Components/Documents/Samples.dfd",
					(
						AddedUnmatchedDefaultVerdict,
						new[] { "interface/row(Row1)/group(ComponentsGroup)/column(Column1)/grid(ComponentsGrid): the attribute usenaturalmaxwidth=\"False\" is added" }
					)
				},
				{
					"samples/Sample.Forms/Documents/CustomerRow.dfd",
					(
						UnusedNamespaceVerdict + "; " + DroppedRedundantDefaultVerdict,
						new[]
						{
							"interface: the attribute xmlns:ibop=\"www.alphora.com/schemas/ibop\" is lost",
							"interface/column(RootEditColumn)/column(Element1)/numerictextbox(MainColumnMain.ID): the attribute nilifblank=\"True\" is lost"
						}
					)
				},
				{
					"tests/libraries/TestFramework.Controls/Documents/ProbeControls.dfd",
					(
						DroppedWrongDefaultVerdict + "; " + DroppedRedundantDefaultVerdict + "; " + AddedUnmatchedDefaultVerdict,
						new[]
						{
							"interface/notifyaction(Notify): the attribute tipicon=\"Info\" is lost",
							"interface/column(Root)/row(TopRow)/texteditor(NotesEditor): the attribute height=\"6\" is lost",
							"interface/column(Root)/row(TopRow)/image(Picture): the attribute stretchstyle=\"StretchRatio\" is added",
							"interface/column(Root)/grid(RowGrid): the attribute usenaturalmaxwidth=\"False\" is added"
						}
					)
				},
				// NOTE: recorded without the written date: it is whatever this machine's culture makes of 2026-12-01, so the
				// text is not the same on every machine - which is the defect. A machine whose culture writes a date as
				// the document does would make the difference vanish and fail this entry, and that too is the finding.
				{
					"tests/libraries/TestFramework.Controls/Documents/ProbeSchedule.dfd",
					(
						CultureDateVerdict,
						new[] { "interface/column(Root)/scheduledaygrouped(DaySchedule): the attribute startdate is written back as" }
					)
				},
				{
					"tests/libraries/TestFramework.Controls/Documents/ProbeScheduleWeek.dfd",
					(
						CultureDateVerdict,
						new[] { "interface/scheduleweekgrouped(WeekSchedule): the attribute startdate is written back as" }
					)
				},
				{
					"tests/libraries/TestFramework.Coverage/Documents/Main.dfd",
					(
						DroppedRedundantDefaultVerdict,
						new[] { "interface/scriptaction(PreRunCoverageAction): the attribute language=\"CSharp\" is lost" }
					)
				}
			};

		private NodeTypeTable _nodeTypes;

		[OneTimeSetUp]
		public void LoadTheNodeTypeTable()
		{
			_nodeTypes = NodeTypes.Load();
		}

		public static IEnumerable<TestCaseData> FormDocuments()
		{
			foreach (string path in FormDocumentCorpus.EnumerateForms())
				yield return new TestCaseData(path).SetName(path);
		}

		/// <summary>
		/// One form document, deserialized into a node tree and serialized back through the serializer the designer
		/// saves with, is the document it was.
		/// </summary>
		[TestCaseSource(nameof(FormDocuments))]
		public void SurvivesADesignerSave(string relativePath)
		{
			// Read the bytes as text and parse from the string, never an XML reader over the path: all but two documents
			// in the tree declare encoding="utf-16" while holding UTF-8 bytes, so a reader that honours the declaration
			// refuses the file. The product reads them the same way, through a StreamReader.
			string text = File.ReadAllText(TestRepository.Resolve(relativePath));
			XElement original = XDocument.Parse(text).Root;

			Deserializer deserializer = new Deserializer(_nodeTypes);
			object root = null;
			try
			{
				root = deserializer.Deserialize(text, _nodeTypes.CreateInstance(RootClassName));
				Assert.That(root, Is.InstanceOf<IFormInterface>(), relativePath);

				XDocument saved = new XDocument();
				Serializer serializer = new Serializer();
				// The designer's save hands the serializer what the load could not read, so that a document is not
				// narrowed by a session that does not understand all of it; without this line the two Security documents
				// below lose the three attributes their search element names.
				serializer.UnreadContent = deserializer.UnreadContent;
				serializer.Serialize(saved, root);

				List<string> differences = new List<string>();
				// A serializer error is a difference by another route - a getter that threw leaves its attribute out -
				// so it joins the list rather than being asserted on its own, and the table below covers both kinds.
				foreach (Exception error in serializer.Errors)
					differences.Add(String.Format("the save reported \"{0}\"", error.Message));
				CompareElements(original, saved.Root, original.Name.LocalName, differences);

				AssertTheDifferencesAreRecorded(relativePath, differences);
			}
			finally
			{
				// A node is a Disposable and this is 54 trees over the run, so each one is released rather than left to
				// the collector, as the sibling fixture releases its own.
				((IDisposable)root)?.Dispose();
			}
		}

		/// <summary>
		/// The document a session gets when it is missing what the document names: an element whose class is not in the
		/// node-type table, both at the top level and nested inside an element that does load; an attribute no node has a
		/// member for; and an attribute naming an object the document does not contain. The load reports each of them and
		/// builds a tree without them, and that tree is all the save has to write from - so until the save began writing
		/// back what the load could not read, opening such a form in the designer and saving it deleted every one of them
		/// out of the file. The case that costs a customer is a form belonging to a library whose own assembly is not
		/// loaded in this session: its custom elements are exactly this.
		/// </summary>
		/// <remarks>
		/// Synthetic rather than a document of the corpus, because the corpus has nothing like it: the only two documents
		/// that load lossily - the two <c>libraries/Security</c> browse forms above - each lose three attributes of one
		/// element and no elements at all. The three losses are covered in one document rather than three
		/// because position is half the assertion: the comparison this fixture does walks children in order, so an
		/// unknown element that came back on the end rather than between the two siblings it sat between fails here.
		/// </remarks>
		[Test]
		public void ASaveGivesBackWhatTheLoadCouldNotRead()
		{
			// One element node under <interface>: a form interface refuses a second with "Interfaces can only contain a
			// single element node", so the unknown top-level element sits inside the root column rather than beside it.
			const string Probe =
				"<interface xmlns:bop=\"www.alphora.com/schemas/bop\" bop:name=\"Probe\" text=\"Probe form\">\r\n" +
				"  <column bop:name=\"Root\">\r\n" +
				"    <notarealnode bop:name=\"MissingClass\" caption=\"keep me\" />\r\n" +
				"    <statictext bop:name=\"StrangeAttribute\" text=\"Probe\" notarealattribute=\"surprise\" />\r\n" +
				// Two unknown elements under one parent, one of them between two the load does understand: a save that
				// put each back at its recorded position without allowing for the one before it would misplace this.
				"    <notarealnode bop:name=\"AlsoMissing\" />\r\n" +
				"    <grid bop:name=\"Grid\" source=\"NoSuchSource\" />\r\n" +
				"    <row bop:name=\"Row\"><notarealnode bop:name=\"Nested\" /></row>\r\n" +
				"  </column>\r\n" +
				"</interface>";

			Deserializer deserializer = new Deserializer(_nodeTypes);
			object root = null;
			try
			{
				root = deserializer.Deserialize(Probe, _nodeTypes.CreateInstance(RootClassName));

				// The load is lossy, and says so. Asserted because the rest of this case would pass vacuously if it ever
				// stopped being: a node-type table that grew a notarealnode entry, or a StaticText that grew a
				// notarealattribute property, would make the save's fidelity prove nothing.
				List<string> loadErrors = deserializer.Errors.Select(error => error.Message).ToList();
				foreach (string expected in new[]
					{
						"Class (notarealnode) not found",
						"Member (notarealattribute) not found",
						"A referenced object (NoSuchSource) is not found"
					})
					Assert.That
					(
						loadErrors.Any(error => error.Contains(expected, StringComparison.Ordinal)), Is.True,
						String.Format("the load no longer reports \"{0}\": {1}", expected, String.Join(" / ", loadErrors))
					);

				XDocument saved = new XDocument();
				Serializer serializer = new Serializer();
				serializer.UnreadContent = deserializer.UnreadContent;
				serializer.Serialize(saved, root);

				List<string> differences = new List<string>();
				foreach (Exception error in serializer.Errors)
					differences.Add(String.Format("the save reported \"{0}\"", error.Message));
				XElement original = XDocument.Parse(Probe).Root;
				CompareElements(original, saved.Root, original.Name.LocalName, differences);

				// The one difference left is the grid's unmatchable default, which every grid in the corpus has too.
				Assert.That
				(
					differences,
					Is.EqualTo(new[] { "interface/column(Root)/grid(Grid): the attribute usenaturalmaxwidth=\"False\" is added" }),
					String.Format("{0}{1}{2}{3}", AddedUnmatchedDefaultVerdict, Environment.NewLine, String.Join(Environment.NewLine, differences), saved)
				);
			}
			finally
			{
				((IDisposable)root)?.Dispose();
			}
		}

		/// <summary>
		/// A saved form's root element is <c>&lt;interface&gt;</c>, in no namespace. Asserted on its own rather than
		/// left implicit in the 54 cases above: it rests on one attribute - <c>[PublishAs("Interface")]</c> on
		/// <c>FormInterface</c>, which <c>Persistence.GetElementName</c> lower-cases - and were that attribute ever
		/// lost, every form saved afterwards would be a document no reader could open.
		/// </summary>
		[Test]
		public void ASavedFormsRootElementIsTheInterfaceElement()
		{
			object root = _nodeTypes.CreateInstance(RootClassName);
			try
			{
				XDocument saved = new XDocument();
				new Serializer().Serialize(saved, root);
				Assert.That(saved.Root.Name.LocalName, Is.EqualTo(RootElementName));
				// No element namespace: that is the one thing the client's Serializer overrides BOP's for, node element
				// names being resolved through the node-type table instead.
				Assert.That(saved.Root.Name.NamespaceName, Is.Empty);
			}
			finally
			{
				((IDisposable)root).Dispose();
			}
		}

		/// <summary>
		/// The recorded differences name documents that are still in the corpus, so that an entry cannot outlive the
		/// document it was written for.
		/// </summary>
		[Test]
		public void TheRecordedDifferencesNameDocumentsThatAreStillThere()
		{
			Assert.That(_differences.Keys, Is.SubsetOf(FormDocumentCorpus.EnumerateForms()));
		}

		private static void AssertTheDifferencesAreRecorded(string relativePath, List<string> differences)
		{
			string report = String.Join(Environment.NewLine, differences);
			if (_differences.TryGetValue(relativePath, out (string Verdict, string[] Differences) recorded))
			{
				Assert.That
				(
					differences, Is.Not.Empty,
					String.Format("\"{0}\" is recorded as not surviving a designer save ({1}) but now round-trips unchanged. Remove its entry so that the case asserts the clean round trip.", relativePath, recorded.Verdict)
				);
				foreach (string expected in recorded.Differences)
					Assert.That
					(
						report, Does.Contain(expected),
						String.Format("\"{0}\" still differs, but no longer for the recorded reason ({1}):{2}{3}", relativePath, recorded.Verdict, Environment.NewLine, report)
					);
				Assert.That
				(
					differences.Count, Is.EqualTo(recorded.Differences.Length),
					String.Format("\"{0}\" differs in more ways than are recorded ({1}):{2}{3}", relativePath, recorded.Verdict, Environment.NewLine, report)
				);
			}
			else
				Assert.That
				(
					differences, Is.Empty,
					String.Format("A designer save does not give \"{0}\" back as it was:{1}{2}", relativePath, Environment.NewLine, report)
				);
		}

		/// <summary>
		/// Two elements are compared for the same name, the same set of attributes with the same values, the same text,
		/// and the same children in the same order, recursively. Deliberately not compared: attribute order, the
		/// whitespace between elements, empty-element spelling and the XML declaration, all of which belong to the
		/// writer and say nothing about the form. Every difference found is appended rather than thrown, so that one run
		/// reports everything a document loses rather than its first loss.
		/// </summary>
		private static void CompareElements(XElement original, XElement saved, string path, List<string> differences)
		{
			if (!Persistence.XNamesEqual(original.Name, saved.Name))
			{
				// Nothing below a renamed element is comparable: a search written back as a grid would otherwise report
				// every attribute of both as lost and added.
				differences.Add(String.Format("{0}: written back as <{1}>", path, Describe(saved.Name)));
				return;
			}

			CompareAttributes(original, saved, path, differences);
			CompareText(original, saved, path, differences);

			List<XElement> originalChildren = original.Elements().ToList();
			List<XElement> savedChildren = saved.Elements().ToList();
			int shared = Math.Min(originalChildren.Count, savedChildren.Count);
			for (int index = 0; index < shared; index++)
				CompareElements(originalChildren[index], savedChildren[index], DescribeChild(path, originalChildren[index], index), differences);
			for (int index = shared; index < originalChildren.Count; index++)
				differences.Add(String.Format("{0}: the child {1} is not written back", path, DescribeChild(String.Empty, originalChildren[index], index)));
			for (int index = shared; index < savedChildren.Count; index++)
				differences.Add(String.Format("{0}: a child {1} is added", path, DescribeChild(String.Empty, savedChildren[index], index)));
		}

		private static void CompareAttributes(XElement original, XElement saved, string path, List<string> differences)
		{
			foreach (XAttribute attribute in original.Attributes())
			{
				XAttribute written = saved.Attribute(attribute.Name);
				if (written == null)
					differences.Add(String.Format("{0}: the attribute {1}=\"{2}\" is lost", path, Describe(attribute.Name), attribute.Value));
				else if (!String.Equals(attribute.Value, written.Value, StringComparison.Ordinal))
					differences.Add(String.Format("{0}: the attribute {1} is written back as \"{2}\" rather than \"{3}\"", path, Describe(attribute.Name), written.Value, attribute.Value));
			}
			foreach (XAttribute attribute in saved.Attributes())
				if (original.Attribute(attribute.Name) == null)
					differences.Add(String.Format("{0}: the attribute {1}=\"{2}\" is added", path, Describe(attribute.Name), attribute.Value));
		}

		/// <summary>
		/// The text an element carries, which a save cannot preserve: BOP reads attributes and child elements only
		/// (<c>Deserializer.ReadObject</c> looks at nothing else), so an element's text is dropped the moment the
		/// document is loaded and there is nothing left to write. No document in the corpus carries any - measured over
		/// all 54 - and this is what notices the first one that does, rather than passing it silently.
		/// </summary>
		private static void CompareText(XElement original, XElement saved, string path, List<string> differences)
		{
			string originalText = OwnText(original);
			string savedText = OwnText(saved);
			if (!String.Equals(originalText, savedText, StringComparison.Ordinal))
				differences.Add(String.Format("{0}: the text \"{1}\" is written back as \"{2}\"", path, originalText, savedText));
		}

		/// <summary>
		/// An element's own text, which is every text node directly under it joined, trimmed: the whitespace an indenting
		/// writer puts between child elements is text to XML and is not text to a form.
		/// </summary>
		private static string OwnText(XElement element)
		{
			return String.Concat(element.Nodes().OfType<XText>().Select(text => text.Value)).Trim();
		}

		/// <summary>
		/// A name as a form document spells it, the two namespaces a form document uses being written with their usual
		/// prefixes so that a failure reads like the document it is about.
		/// </summary>
		private static string Describe(XName name)
		{
			if (name.NamespaceName == Persistence.BOPNamespaceURI)
				return Persistence.BOPNamespacePrefix + ":" + name.LocalName;
			if (name.NamespaceName == XNamespace.Xmlns.NamespaceName)
				return "xmlns:" + name.LocalName;
			return name.LocalName;
		}

		/// <summary>
		/// Where an element is, as a path of element names from the root, each qualified by the <c>bop:name</c> the
		/// document gives it and by its position among its siblings when it has none. A one-line "the trees differ" is
		/// useless on a two-hundred element form; this is what makes a failure point at a place in the file.
		/// </summary>
		private static string DescribeChild(string parentPath, XElement element, int index)
		{
			XAttribute name = element.Attribute(Persistence.XmlBOPName);
			return
				String.Format
				(
					"{0}/{1}{2}",
					parentPath,
					element.Name.LocalName,
					name != null ? String.Format("({0})", name.Value) : String.Format("[{0}]", index)
				);
		}
	}
}
