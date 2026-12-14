/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Xml.Linq;

using NUnit.Framework;

using Alphora.Dataphor.Frontend.Client;
using Alphora.Dataphor.Frontend.Client.Windows;
using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// A form that is opened and saved with no edits is the form that was read - with the form actually
	/// <em>started</em> in between, which is what the form designer does when it opens one. One case per node type the
	/// shipped node-type table carries.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <see cref="FormDocumentRoundTripTest"/> asserts the same rule over all 52 form documents in the repository, but
	/// deliberately never starts a form - that is what lets it need no server and no window. Starting one builds the
	/// elements, connects their data, creates their controls and shows them in a pane, and <em>Save</em> then serializes
	/// those same started elements, so any value an element gives itself once it is running is written into the file as
	/// though the author had chosen it. That whole class of difference is invisible to the corpus pass. Four instances
	/// of it were found by hand, one at a time, by people noticing something odd in a saved file;
	/// <see cref="FormSaveRuntimeStateTest"/> holds those four by name, and nothing stopped the fifth.
	/// </para>
	/// <para>
	/// The comparison is between <strong>two saves of the same document</strong> - one from a tree that was only read,
	/// one from a tree that was started - rather than between a save and the document on disk. That is what makes the
	/// signal clean without a list of exceptions: every other reason a save differs from its document cancels out,
	/// because both sides do it. The unmatchable <c>[DefaultValue]</c> noise debt-node-defaults-are-unchecked owns
	/// (<c>usenaturalmaxwidth="False"</c> on every grid, <c>stretchstyle="StretchRatio"</c> on every image) appears on
	/// both sides and reports nothing here, and so does the machine-culture date formatting
	/// bug-saved-values-depend-on-machine-locale owns. The two sides come from two separate deserializations of the
	/// same text, so that the dormant side is a tree nothing but the serializer has touched.
	/// </para>
	/// <para>
	/// Each case does what <c>FormDesigner.HostFromDocumentData</c> and <c>FormDesigner.RequestSave</c> do:
	/// deserialize, serialize, keep that as A; deserialize again, give the tree a host and call <c>host.Open()</c> -
	/// that is the whole of starting a form, the designer only showing the resulting controls in a pane afterwards -
	/// serialize as B, and compare. <see cref="FormDocumentComparison"/> is the comparison, shared with the corpus pass.
	/// <see cref="FormActivationProbes"/> holds the probe documents and the data behind them.
	/// </para>
	/// <para>
	/// <strong>Why the error list is asserted.</strong> An element that throws while the form is activating does not
	/// fail <c>host.Open()</c>: <c>Node.AfterActivate</c> collects each child's exception and the Windows session hands
	/// the list to the form, which embeds it. So a case whose element never activated at all would compare two
	/// identical documents and pass, proving nothing. Asserting that the element reports itself active and that
	/// <c>FormInterface.ErrorList</c> is empty is what makes every passing case mean something. Three narrower
	/// assertions guard the states the error list does <em>not</em> report, where an element is active and still showing
	/// nothing: the element is of the class the node-type table maps its case's name to, every source that names an
	/// expression has an open view, and a frame has the document it names loaded inside it. The last two guard states
	/// the product really does reach: measured on 2026-12-13, a source written <c>enabled="False"</c> opens no view and
	/// reports nothing, and a frame with no document expression builds no interface and reports nothing, so with either
	/// of those in a probe and neither of these assertions, the cases that carry it pass over an empty form. The first
	/// is the state bug-form-designer-save-writes-the-forms-runtime-state used to leave in a saved document.
	/// </para>
	/// <para>
	/// <strong>Which of the four it generalizes.</strong> Two of the four members
	/// <see cref="FormSaveRuntimeStateTest"/> holds by name are reachable by a probe written like these:
	/// <c>Notebook.ActivePage</c>, through the <c>notebook</c> and <c>notebookpage</c> probes, and
	/// <c>Source.Enabled</c>, through the <c>source</c> probe, which is deliberately a source with no expression -
	/// the shape activation used to latch off. The other two are out of reach by construction: a form's error list
	/// reaches a document only from a form that reported errors, which is the very thing every case here asserts the
	/// absence of, and a source's run-time parameters only from a calling form that supplied them, which a probe
	/// opened on its own has not got. Those two stay named in that fixture, and so does a fifth of their kind.
	/// </para>
	/// <para>
	/// <strong>What a frame's case covers.</strong> The <c>frame</c> and <c>notebookframepage</c> cases start a form
	/// inside a form, and the inner one keeps an error list of its own. What those two cases assert is what the frame
	/// element wrote into the document it is <em>in</em>; the inner document's own round trip belongs to the cases for
	/// the node types it is made of, which is why the document the frames load is the smallest form there is.
	/// </para>
	/// <para>
	/// <strong>What this check does not see.</strong> <c>host.Open()</c> activates synchronously, and there is no
	/// message pump in these cases, so a control that finishes its work on a later message is outside this check -
	/// <c>HtmlBox.Activate</c> constructs a <c>WebBrowser</c> and calls <c>Navigate</c>, which does not complete before
	/// <c>Open()</c> returns. What a member some later message changes is not covered here.
	/// </para>
	/// <para>
	/// The host's root must be a <c>FormInterface</c>: the Windows session's <c>ReportErrors</c> falls through to a
	/// modal <c>ErrorListForm</c> under <c>#if DEBUG</c> when it cannot find one, and nothing in a test run closes that
	/// dialog. <see cref="FormSaveRuntimeStateTest"/> records that too, along with why the data session is opened on a
	/// port-and-instance alias rather than on an alias name.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class FormActivationRoundTripTest
	{
		/// <summary>The class the node-type table has for a form document's root, which the deserializer is handed rather than finding.</summary>
		private const string RootClassName = "FormInterface";

		#region The classification of the shipped table

		/// <summary>
		/// Every entry of the shipped node-type table this fixture does not probe, each with the reason - never a bare
		/// skip. Asserted against the table both ways by
		/// <see cref="EveryEntryOfTheShippedTableIsProbedOrExcludedWithAReason"/>, so that an entry arriving in or
		/// leaving the table fails the run, and so that an entry whose reason is answered has to lose its record.
		/// </summary>
		/// <remarks>
		/// Two entries, and neither is a gap: one is not a node and the other is not an element of a form. Everything
		/// the table carries that can be started on a form is probed.
		/// </remarks>
		private static readonly Dictionary<string, string> _exclusions =
			new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
			{
				{ "session", "not a node at all - it resolves to the Windows client's Session class, which implements no INode and has no constructor the deserializer could call; NodeTypeRegistrationTest records that at length" },
				{ "module", "the root of a module document rather than an element of a form - it gets a host of its own, which is a different gesture and a different save" }
			};

		#endregion

		#region The recorded differences

		/// <summary>
		/// The node types whose element writes something into the document when the form it is on is started, each with
		/// the verdict and the exact difference lines its failure must carry. Asserted both ways and to the line, as
		/// <see cref="FormDocumentRoundTripTest"/>'s own recorded table is: a node type that starts round-tripping
		/// cleanly fails its case, and so does one that grows a difference the entry does not name, so an entry cannot
		/// outlive its cause and a recorded element does not become a blind spot.
		/// </summary>
		/// <remarks>
		/// Empty, and that is the finding: no element of the shipped table writes run-time state into a saved document.
		/// The two notebook members are the ones that used to - bug-form-designer-save-writes-the-forms-runtime-state
		/// separated <c>Notebook.ActivePage</c> from <c>Notebook.SelectedPage</c> so that activation writes neither -
		/// and the <c>notebook</c> and <c>notebookpage</c> cases are the generalized form of two of
		/// <see cref="FormSaveRuntimeStateTest"/>'s cases, so they must stay clean. A difference appearing in either is
		/// a regression to find, not an entry to add here.
		/// </remarks>
		private static readonly Dictionary<string, (string Verdict, string[] Differences)> _differences =
			new Dictionary<string, (string Verdict, string[] Differences)>(StringComparer.OrdinalIgnoreCase);

		#endregion

		/// <summary>
		/// The libraries the fixture's instance carries. Frontend brings SimpleDevice, which its own descriptor requires.
		/// </summary>
		/// <remarks>
		/// Carried, and registered in the set-up below, so that a document expression resolves: the <c>frame</c> and
		/// <c>notebookframepage</c> cases load a form document while they activate, and the Frontend device is what
		/// holds one. It costs the fixture one library registration at start-up, once, which is cheaper than excluding
		/// two of the elements an application is most often built out of.
		/// </remarks>
		private static readonly string[] Libraries = new string[] { "Frontend", "SimpleDevice" };

		private NodeTypeTable _nodeTypes;

		/// <summary>One server, one data session and one frontend session for the whole fixture.</summary>
		/// <remarks>
		/// Every case here starts a form, so none of them can run without a server and there is nothing to defer - which
		/// is why this is the one-time setup rather than the lazy start
		/// <see cref="FormSaveRuntimeStateTest"/> uses, three of whose cases need no server at all.
		/// </remarks>
		private HostedInstance _instance;

		private DAE.Client.DataSession _dataSession;

		private Alphora.Dataphor.Frontend.Client.Windows.Session _frontendSession;

		[OneTimeSetUp]
		public void SetUpFixture()
		{
			_nodeTypes = NodeTypes.Load();
			try
			{
				// No listener: the alias below is handed the port outright, and a listener would take the machine-wide
				// listener port, which belongs to this machine's real instances. The product's own native-CLI idle
				// threshold, nothing here waiting for a reclamation, and the five-argument constructor is the only one
				// that takes the library list.
				_instance =
					new HostedInstance
					(
						"UIFormActivationRoundTrip",
						false,
						0,
						DAE.Service.NativeSessionManager.IdleTimeInSeconds,
						Libraries
					);
				_dataSession = new DAE.Client.DataSession();
				_dataSession.Alias = NewAlias();
				_dataSession.Open();

				// True: the frontend session takes the data session with it when it is disposed.
				_frontendSession = new Alphora.Dataphor.Frontend.Client.Windows.Session(_dataSession, true);
				// The shipped table, loaded into the session as a client loads it: ScriptAction reads
				// HostNode.Session.NodeTypeTable to build its reference list, and one probe here is a script action.
				_frontendSession.NodeTypeTable.LoadFromString(NodeTypes.ReadWrappedDocument());

				CreateTheProbeData();
			}
			catch
			{
				// NUnit does not run the one-time teardown of a fixture whose one-time setup threw, and the server may
				// already be up by here: without this it would be left holding a port and a temporary folder.
				TearDownFixture();
				throw;
			}
		}

		[OneTimeTearDown]
		public void TearDownFixture()
		{
			try
			{
				if (_frontendSession != null)
				{
					// Owns the data session, so this disposes that too.
					_frontendSession.Dispose();
					_frontendSession = null;
					_dataSession = null;
				}
				else if (_dataSession != null)
				{
					_dataSession.Dispose();
					_dataSession = null;
				}
			}
			finally
			{
				if (_instance != null)
				{
					_instance.Dispose();
					_instance = null;
				}
			}
		}

		/// <summary>
		/// The shared state this fixture has: the session tables the probes read and the one form document the frames
		/// load. <see cref="FormActivationProbes"/> holds the script and the reasons for its shape.
		/// </summary>
		/// <remarks>
		/// <c>EnsureLibraryRegistered</c> rather than <c>RegisterLibrary</c> so that Frontend's own requisite
		/// (SimpleDevice) is pulled in, which is what <see cref="WindowsClientSmokeTest"/> and FrontendFixture in
		/// tests/DAE.Server.Tests both do for the same reason. It is a statement of its own rather than the first line
		/// of the script because the script goes on to call an operator that exists only once it has run.
		/// </remarks>
		private void CreateTheProbeData()
		{
			_dataSession.Execute("EnsureLibraryRegistered('Frontend');");
			_dataSession.ExecuteScript(FormActivationProbes.SetUpScript);
		}

		/// <summary>An alias carrying the instance's host name, instance name and port - never an alias name.</summary>
		/// <remarks>
		/// A name would resolve through this machine's and this user's Aliases.config and create both folders;
		/// <see cref="AttachedDataViewTest"/>'s NewAlias records that at length (known defect K18).
		/// </remarks>
		private DAE.Client.ConnectionAlias NewAlias()
		{
			DAE.Client.ConnectionAlias alias = new DAE.Client.ConnectionAlias();
			alias.Name = "FormActivationRoundTripCase";
			alias.InstanceName = _instance.InstanceName;
			alias.HostName = HostedInstance.LoopbackAddress;
			alias.OverridePortNumber = _instance.PortNumber;
			return alias;
		}

		/// <remarks>
		/// The node type's name rather than the probe itself, so that the probe documents can live in an internal class
		/// of their own: a public test method may not take an internal parameter type.
		/// </remarks>
		public static IEnumerable<TestCaseData> Probes()
		{
			foreach (string nodeType in FormActivationProbes.ProbedNodeTypes)
				yield return new TestCaseData(nodeType).SetName(nodeType);
		}

		/// <summary>
		/// One node type's element, on a form that is started and then saved, writes nothing into the document that was
		/// not there before it started.
		/// </summary>
		[TestCaseSource(nameof(Probes))]
		public void StartingAFormAddsNothingToItsDocument(string nodeType)
		{
			FormActivationProbes.Probe probe = FormActivationProbes.ForNodeType(nodeType);
			List<string> differences = new List<string>();

			XElement dormant = SaveOfADormantTree(probe, differences);
			XElement started = SaveOfAStartedTree(probe, differences);

			FormDocumentComparison.CompareElements(dormant, started, dormant.Name.LocalName, differences);
			AssertTheDifferencesAreRecorded(probe, differences, dormant, started);
		}

		/// <summary>A save of the probe's document as a tree nothing but the serializer has touched.</summary>
		private XElement SaveOfADormantTree(FormActivationProbes.Probe probe, List<string> differences)
		{
			Deserializer deserializer = new Deserializer(_nodeTypes);
			object root = null;
			try
			{
				root = deserializer.Deserialize(probe.Document, _nodeTypes.CreateInstance(RootClassName));
				AssertTheLoadReportedNothing(probe, deserializer);
				return Save(root, deserializer, "dormant", differences);
			}
			finally
			{
				((IDisposable)root)?.Dispose();
			}
		}

		/// <summary>
		/// A save of the probe's document as a tree that was started: a second deserialization of the same text, given
		/// a host and opened, which is what the form designer does when it opens a document.
		/// </summary>
		/// <remarks>
		/// One host per case, disposed on every path including the ones an assertion fails on. A started form that is
		/// not closed is a live window nobody closes, which is a hung job rather than a failed case.
		/// </remarks>
		private XElement SaveOfAStartedTree(FormActivationProbes.Probe probe, List<string> differences)
		{
			IHost host = _frontendSession.CreateHost();
			try
			{
				Deserializer deserializer = new Deserializer(_nodeTypes);
				INode root = (INode)deserializer.Deserialize(probe.Document, _nodeTypes.CreateInstance(RootClassName));
				try
				{
					AssertTheLoadReportedNothing(probe, deserializer);
					root.Owner = host;
				}
				catch
				{
					root.Dispose();
					throw;
				}
				host.Open();

				AssertTheElementStarted(probe, root);
				return Save(root, deserializer, "started", differences);
			}
			finally
			{
				host.Dispose();
			}
		}

		/// <summary>
		/// The element under test is the node type the case claims to cover, is there and reports itself active, the
		/// form carries no errors, every source that has something to open opened it, and a frame has its document
		/// loaded. Without this a case whose element never activated would compare two identical documents and pass,
		/// proving nothing.
		/// </summary>
		private void AssertTheElementStarted(FormActivationProbes.Probe probe, INode root)
		{
			INode element = root.GetNode(probe.ElementName);
			Assert.That
			(
				element, Is.Not.Null,
				String.Format("the probe document for <{0}> holds no element named \"{1}\"", probe.NodeType, probe.ElementName)
			);
			// The probe's node type is a label on a hand-written document, and the deserializer builds whatever the
			// document's element names say: nothing else ties the two together, so a mistyped or copy-pasted probe
			// would cover one node type twice and leave another untested while the classification still read as
			// complete. The exact type rather than an instance-of, because the table maps each name to one class and
			// that is what the deserializer builds - there is no derived class a probe could legitimately hold.
			Assert.That
			(
				element.GetType(), Is.EqualTo(_nodeTypes.GetClassType(probe.NodeType)),
				String.Format("the probe document for <{0}> holds something else as \"{1}\"", probe.NodeType, probe.ElementName)
			);
			Assert.That
			(
				element.Active, Is.True,
				String.Format("the <{0}> element did not activate, so this case would compare two identical documents", probe.NodeType)
			);
			// A node that threw while the form was activating does not fail host.Open(): Node.AfterActivate collects
			// each child's exception and the Windows session embeds the list in the form.
			ErrorList errors = ((FormInterface)root).ErrorList;
			Assert.That
			(
				errors ?? new ErrorList(), Is.Empty,
				String.Format
				(
					"starting the form holding <{0}> reported: {1}",
					probe.NodeType,
					errors == null ? String.Empty : String.Join(" / ", errors.Select(error => error.ToString()))
				)
			);
			AssertEverySourceOpenedItsView(probe, root);
			AssertAFrameLoadedItsDocument(probe, element);
		}

		/// <summary>
		/// Every source in the started tree that names an expression has an open view. A source whose open failed leaves
		/// each element bound to it activated against nothing, and a case that compares two documents neither of which
		/// ever showed a value proves nothing - the data-bound form of the hazard the error-list assertion catches,
		/// asserted separately because this one names the source rather than quoting the compiler.
		/// </summary>
		/// <remarks>
		/// Read off the tree rather than listed per probe, which is also the rule <c>Source.InternalUpdateView</c>
		/// applies: a source written with no expression at all - the <c>source</c> probe's, deliberately, that being the
		/// shape which used to latch itself off - has nothing to open and is exempt by the same test.
		/// </remarks>
		private static void AssertEverySourceOpenedItsView(FormActivationProbes.Probe probe, INode root)
		{
			foreach (ISource source in Descendants(root).OfType<ISource>().Where(source => source.Expression != String.Empty))
			{
				Assert.That
				(
					source.DataView, Is.Not.Null,
					String.Format("the source \"{0}\" of the <{1}> probe has no view, so anything bound to it started against nothing", source.Name, probe.NodeType)
				);
				Assert.That
				(
					source.DataView.Active, Is.True,
					String.Format("the view of the source \"{0}\" of the <{1}> probe is not open", source.Name, probe.NodeType)
				);
			}
		}

		/// <summary>
		/// A frame has the document it names started inside it. <c>Frame.ResetFrameInterfaceNode</c> builds nothing from
		/// an empty document expression and a notebook frame page builds nothing until its page is selected, so an
		/// element of either kind that reports itself active is not yet one that started a form inside itself - which is
		/// the whole of what those two cases are about.
		/// </summary>
		private static void AssertAFrameLoadedItsDocument(FormActivationProbes.Probe probe, INode element)
		{
			IFrame frame = element as IFrame;
			if (frame == null)
				return;
			Assert.That
			(
				frame.FrameInterfaceNode, Is.Not.Null,
				String.Format("the <{0}> element did not load the document it names, so this case covers an empty frame", probe.NodeType)
			);
			Assert.That
			(
				frame.FrameInterfaceNode.Active, Is.True,
				String.Format("the document the <{0}> element loaded did not start", probe.NodeType)
			);
		}

		/// <summary>Every node under one, depth first.</summary>
		private static IEnumerable<INode> Descendants(INode node)
		{
			foreach (INode child in node.Children)
			{
				yield return child;
				foreach (INode descendant in Descendants(child))
					yield return descendant;
			}
		}

		/// <summary>
		/// The load of a probe document reports nothing. An attribute naming an element the document does not contain,
		/// or a column no source has, is reported and leaves the member null - a quiet half-activation that would make
		/// the case prove nothing. <see cref="FormDocumentRoundTripTest.ASaveGivesBackWhatTheLoadCouldNotRead"/> is the
		/// case that asserts the other way round, over a probe written to load lossily.
		/// </summary>
		private static void AssertTheLoadReportedNothing(FormActivationProbes.Probe probe, Deserializer deserializer)
		{
			Assert.That
			(
				deserializer.Errors.Select(error => error.Message), Is.Empty,
				String.Format("the probe document for <{0}> does not load cleanly:{1}{2}", probe.NodeType, Environment.NewLine, probe.Document)
			);
		}

		/// <summary>
		/// The three things <c>FormDesigner.RequestSave</c> does that can lose or add content: a serializer, the content
		/// the load could not read handed to it, and a serialization of the tree.
		/// <see cref="FormDocumentRoundTripTest"/> records the reasoning at greater length.
		/// </summary>
		/// <remarks>
		/// The serializer's errors join the difference list tagged with the side they came from. Serializing a dormant
		/// tree reads every published getter, and one that reached for a control would leave its attribute out of the
		/// dormant save and write it into the started one - a difference that is an artefact of the comparison rather
		/// than a finding, and diagnosable only if the error says which side it is from. No getter in the corpus does
		/// this today, the corpus pass reporting no serializer error over 52 documents, so a first one is news.
		/// </remarks>
		private static XElement Save(object root, Deserializer deserializer, string side, List<string> differences)
		{
			XDocument saved = new XDocument();
			Serializer serializer = new Serializer();
			serializer.UnreadContent = deserializer.UnreadContent;
			serializer.Serialize(saved, root);
			foreach (Exception error in serializer.Errors)
				differences.Add(String.Format("the {0} save reported \"{1}\"", side, error.Message));
			return saved.Root;
		}

		private static void AssertTheDifferencesAreRecorded(FormActivationProbes.Probe probe, List<string> differences, XElement dormant, XElement started)
		{
			// The recorded lines are matched against the differences alone, and the two documents go only into the
			// message: a recorded fragment short enough to occur in the saved XML as well would otherwise be found
			// there and report a match the comparison never made.
			string found = String.Join(Environment.NewLine, differences);
			string report =
				String.Format
				(
					"{0}{1}read and saved:{1}{2}{1}started and saved:{1}{3}",
					found,
					Environment.NewLine,
					dormant,
					started
				);
			if (_differences.TryGetValue(probe.NodeType, out (string Verdict, string[] Differences) recorded))
			{
				Assert.That
				(
					differences, Is.Not.Empty,
					String.Format("<{0}> is recorded as writing run-time state into a saved document ({1}) but no longer does. Remove its entry so that the case asserts the clean round trip.", probe.NodeType, recorded.Verdict)
				);
				foreach (string expected in recorded.Differences)
					Assert.That
					(
						found, Does.Contain(expected),
						String.Format("<{0}> still differs, but no longer for the recorded reason ({1}):{2}{3}", probe.NodeType, recorded.Verdict, Environment.NewLine, report)
					);
				Assert.That
				(
					differences.Count, Is.EqualTo(recorded.Differences.Length),
					String.Format("<{0}> differs in more ways than are recorded ({1}):{2}{3}", probe.NodeType, recorded.Verdict, Environment.NewLine, report)
				);
			}
			else
				Assert.That
				(
					differences, Is.Empty,
					String.Format("starting a form put something into the document that the <{0}> element's author never wrote:{1}{2}", probe.NodeType, Environment.NewLine, report)
				);
		}

		/// <summary>
		/// Every entry of the shipped node-type table is either probed here or excluded with a reason, and nothing is
		/// both. Asserted against the table both ways, so that an entry arriving in or leaving it fails the run rather
		/// than quietly going uncovered.
		/// </summary>
		/// <remarks>
		/// <c>forminterface</c> counts as probed by the bare-form probe, but every case covers it in any case: it is the
		/// root of every probe document here. Four passes now read <see cref="NodeTypes"/>'s table - this one,
		/// <see cref="NodeTypeRegistrationTest"/>, <see cref="NodeTypeChecklistTest"/> and
		/// <see cref="FormDocumentRoundTripTest"/> - and the reading stays there so that there is one spelling of it.
		/// </remarks>
		[Test]
		public void EveryEntryOfTheShippedTableIsProbedOrExcludedWithAReason()
		{
			List<string> table = _nodeTypes.Keys.Cast<string>().ToList();
			List<string> probed = FormActivationProbes.ProbedNodeTypes.ToList();

			Assert.That(probed, Is.Unique);
			Assert.That(probed.Intersect(_exclusions.Keys, StringComparer.OrdinalIgnoreCase), Is.Empty, "a node type that is both probed and excluded");
			Assert.That
			(
				probed.Concat(_exclusions.Keys), Is.EquivalentTo(table),
				"the classification and the shipped node-type table have drifted apart"
			);
			foreach (KeyValuePair<string, string> exclusion in _exclusions)
				Assert.That(exclusion.Value, Is.Not.Null.And.Not.Empty, exclusion.Key);
		}

		/// <summary>
		/// The recorded differences name node types that are still probed, so that an entry cannot outlive the case it
		/// was written for.
		/// </summary>
		[Test]
		public void TheRecordedDifferencesNameNodeTypesThatAreStillProbed()
		{
			Assert.That(_differences.Keys, Is.SubsetOf(FormActivationProbes.ProbedNodeTypes.ToList()));
		}
	}
}
