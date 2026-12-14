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
	/// </para>
	/// <para>
	/// <strong>Why the error list is asserted.</strong> An element that throws while the form is activating does not
	/// fail <c>host.Open()</c>: <c>Node.AfterActivate</c> collects each child's exception and the Windows session hands
	/// the list to the form, which embeds it. So a case whose element never activated at all would compare two
	/// identical documents and pass, proving nothing. Asserting that the element reports itself active and that
	/// <c>FormInterface.ErrorList</c> is empty is what makes every passing case mean something.
	/// </para>
	/// <para>
	/// <strong>Which of the four it generalizes.</strong> Two of them a clean probe reaches: the notebook that opened
	/// on whichever tab was showing (the <c>notebook</c> and <c>notebookpage</c> probes), and the source that was
	/// latched off before it was ever used (the <c>source</c> probe, which is deliberately a source with no
	/// expression). Two of them it does not, and no probe written like these ever will: a source whose view could not
	/// be opened needs a source that fails, and a form's error list written out as screen content needs a form that
	/// reported errors - and both of those are what every case here asserts the <em>absence</em> of, so they cannot be
	/// a probe and a precondition at once. <see cref="FormSaveRuntimeStateTest"/> holds those two by name, and that is
	/// where a third of their kind belongs.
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

		/// <summary>The name every probe document gives the element under test.</summary>
		private const string ElementUnderTest = "Target";

		/// <summary>The table the probes that name a source read, created once in the fixture setup.</summary>
		private const string ProbeTableName = "ProbeActivationData";

		#region The probe documents

		/// <summary>The root element every probe document that does not test a container element carries.</summary>
		/// <remarks>
		/// A form interface holds at most one element node - it refuses a second with "Interfaces can only contain a
		/// single element node" - so a probe whose element under test is not an element puts this beside it, and a probe
		/// whose element under test is a container puts the static text inside it.
		/// </remarks>
		private const string StaticRoot = "  <statictext bop:name=\"ProbeRoot\" text=\"Probe\" />\r\n";

		/// <summary>A source over the fixture's probe table, for the probes whose element names one.</summary>
		private const string ProbeSource = "  <source bop:name=\"ProbeSource\" expression=\"" + ProbeTableName + "\" />\r\n";

		/// <summary>An action for the probes whose element has to point at one.</summary>
		/// <remarks>
		/// <c>trigger</c>, <c>exposed</c>, <c>menu</c> and <c>callaction</c> each name an action, and an attribute
		/// naming an element the document does not contain loads with a reported error and leaves the member null -
		/// a quiet half-activation, which is why every case asserts the load reported nothing.
		/// </remarks>
		private const string ProbeAction = "  <blockaction bop:name=\"ProbeAction\" />\r\n";

		/// <summary>A document expression the probes that carry one hold without ever resolving it.</summary>
		/// <remarks>
		/// None of the node types probed here resolves its document expression while it activates - they are resolved
		/// when the action is executed - so this instance needs no library registered. The elements that do load
		/// another document while they activate (<c>frame</c>, <c>notebookframepage</c>, the lookups) are the second
		/// tranche's, which gives the instance the Frontend library for exactly that reason.
		/// </remarks>
		private const string ProbeDocumentExpression = "Form('Sample.Components', 'Sample01')";

		/// <summary>One node type's probe: the minimal form document holding it, and nothing else.</summary>
		public sealed class Probe
		{
			public Probe(string nodeType, string body)
			{
				NodeType = nodeType;
				Document =
					"<interface xmlns:bop=\"www.alphora.com/schemas/bop\" bop:name=\"Probe\" text=\"Probe form\">\r\n"
						+ body
						+ "</interface>";
			}

			/// <summary>The entry of the shipped node-type table this probe covers.</summary>
			public string NodeType { get; }

			public string Document { get; }

			/// <summary>
			/// The <c>bop:name</c> of the element under test. Every probe but the <c>forminterface</c> one names it
			/// <see cref="ElementUnderTest"/>; that one's element under test is the form itself.
			/// </summary>
			public string ElementName
			{
				get { return NodeType == "forminterface" ? "Probe" : ElementUnderTest; }
			}

			public override string ToString()
			{
				return NodeType;
			}
		}

		/// <summary>
		/// One minimal probe document per covered node type, each a form holding that element with whatever a valid
		/// parent and a valid child require, modelled on
		/// <c>tests/libraries/TestFramework.Controls/Documents/ProbeControls.dfd</c> for how a probe document is shaped.
		/// </summary>
		/// <remarks>
		/// <c>forminterface</c> needs no probe of its own beyond the bare form: it is the root of every document here,
		/// so every case covers it. The entry below exists so that the classification is complete and so that the form
		/// itself is the element asserted active in at least one case.
		/// </remarks>
		// NOTE: these 41 documents are the bulk of this file, and the deferred tranche roughly doubles them
		// (debt-a-saved-form-is-not-checked-against-the-form-it-read). If that lands here as written, give the probe
		// documents a file of their own rather than letting the fixture past a thousand lines - the comparison, the
		// classification and the assertions are what a reader comes here for.
		private static readonly Probe[] _probes =
		{
			// The client-neutral half of the table.
			// A source with no expression, deliberately: that is the shape activation used to latch off, writing
			// enabled="False" into the document for good (bug-form-designer-save-writes-the-forms-runtime-state), and it
			// is the one of the four known instances a clean probe can reach. A source that does carry an expression is
			// covered too, nine other probes here holding ProbeSource, which both saves write.
			new Probe("source", "  <source bop:name=\"" + ElementUnderTest + "\" />\r\n" + StaticRoot),
			new Probe("sourceaction", ProbeSource + "  <sourceaction bop:name=\"" + ElementUnderTest + "\" source=\"ProbeSource\" action=\"Refresh\" />\r\n" + StaticRoot),
			new Probe("datascriptaction", "  <datascriptaction bop:name=\"" + ElementUnderTest + "\" script=\"select " + ProbeTableName + ";\" />\r\n" + StaticRoot),
			new Probe
			(
				"dataargument",
				ProbeSource
					+ "  <datascriptaction bop:name=\"ProbeScript\" script=\"select " + ProbeTableName + ";\">\r\n"
					+ "    <dataargument bop:name=\"" + ElementUnderTest + "\" source=\"ProbeSource\" columns=\"AID=ID\" />\r\n"
					+ "  </datascriptaction>\r\n"
					+ StaticRoot
			),
			new Probe
			(
				"userstateargument",
				"  <datascriptaction bop:name=\"ProbeScript\" script=\"select " + ProbeTableName + ";\">\r\n"
					+ "    <userstateargument bop:name=\"" + ElementUnderTest + "\" paramname=\"AProbeState\" keyname=\"Probe.Mode\" defaultvalue=\"'unset'\" />\r\n"
					+ "  </datascriptaction>\r\n"
					+ StaticRoot
			),
			new Probe("setpropertyaction", "  <setpropertyaction bop:name=\"" + ElementUnderTest + "\" node=\"ProbeRoot\" membername=\"Text\" value=\"set\" />\r\n" + StaticRoot),
			new Probe
			(
				"blockaction",
				"  <blockaction bop:name=\"" + ElementUnderTest + "\">\r\n"
					+ "    <callaction bop:name=\"ProbeCall\" action=\"ProbeAction\" />\r\n"
					+ "  </blockaction>\r\n"
					+ ProbeAction
					+ StaticRoot
			),
			new Probe("dataconditionalaction", "  <dataconditionalaction bop:name=\"" + ElementUnderTest + "\" condition=\"1 = 1\" />\r\n" + StaticRoot),
			new Probe("conditionalaction", "  <conditionalaction bop:name=\"" + ElementUnderTest + "\" condition=\"true\" />\r\n" + StaticRoot),
			new Probe("formaction", "  <formaction bop:name=\"" + ElementUnderTest + "\" text=\"Close\" />\r\n" + StaticRoot),
			new Probe("findaction", ProbeSource + "  <findaction bop:name=\"" + ElementUnderTest + "\" source=\"ProbeSource\" columnname=\"Name\" />\r\n" + StaticRoot),
			new Probe("setnextrequestaction", "  <setnextrequestaction bop:name=\"" + ElementUnderTest + "\" document=\"" + ProbeDocumentExpression + "\" />\r\n" + StaticRoot),
			new Probe("clearnextrequestaction", "  <clearnextrequestaction bop:name=\"" + ElementUnderTest + "\" />\r\n" + StaticRoot),
			new Probe("callaction", ProbeAction + "  <callaction bop:name=\"" + ElementUnderTest + "\" action=\"ProbeAction\" />\r\n" + StaticRoot),
			new Probe("helpaction", "  <helpaction bop:name=\"" + ElementUnderTest + "\" helpstring=\"Probe help.\" />\r\n" + StaticRoot),
			new Probe("executemoduleaction", "  <executemoduleaction bop:name=\"" + ElementUnderTest + "\" moduleexpression=\"Load('TestFramework.Controls', 'ProbeModule')\" actionname=\"ModuleAction\" />\r\n" + StaticRoot),
			new Probe("showformaction", "  <showformaction bop:name=\"" + ElementUnderTest + "\" document=\"" + ProbeDocumentExpression + "\" />\r\n" + StaticRoot),
			new Probe("scriptaction", "  <scriptaction bop:name=\"" + ElementUnderTest + "\" script=\"ProbeRoot.Text = &quot;ran&quot;;\" />\r\n" + StaticRoot),
			new Probe("timer", ProbeAction + "  <timer bop:name=\"" + ElementUnderTest + "\" interval=\"1000\" onelapsed=\"ProbeAction\" />\r\n" + StaticRoot),
			new Probe
			(
				"datasourcedefault",
				ProbeSource
					+ "  <showformaction bop:name=\"ProbeShow\" document=\"" + ProbeDocumentExpression + "\">\r\n"
					+ "    <datasourcedefault bop:name=\"" + ElementUnderTest + "\" source=\"ProbeSource\" sourcecolumns=\"Name\" targetcolumns=\"Name\" />\r\n"
					+ "  </showformaction>\r\n"
					+ StaticRoot
			),
			new Probe
			(
				"datavaluedefault",
				"  <showformaction bop:name=\"ProbeShow\" document=\"" + ProbeDocumentExpression + "\">\r\n"
					+ "    <datavaluedefault bop:name=\"" + ElementUnderTest + "\" sourcevalues=\"'defaulted'\" targetcolumns=\"Name\" />\r\n"
					+ "  </showformaction>\r\n"
					+ StaticRoot
			),
			new Probe
			(
				"dataparamdefault",
				"  <showformaction bop:name=\"ProbeShow\" document=\"" + ProbeDocumentExpression + "\">\r\n"
					+ "    <dataparamdefault bop:name=\"" + ElementUnderTest + "\" sourceparams=\"AProbe\" targetcolumns=\"Name\" />\r\n"
					+ "  </showformaction>\r\n"
					+ StaticRoot
			),
			new Probe
			(
				"setargumentsfromparamsaction",
				ProbeSource
					+ "  <setargumentsfromparamsaction bop:name=\"" + ElementUnderTest + "\">\r\n"
					+ "    <dataargument bop:name=\"ProbeArgument\" source=\"ProbeSource\" columns=\"AID=ID\" />\r\n"
					+ "  </setargumentsfromparamsaction>\r\n"
					+ StaticRoot
			),
			new Probe
			(
				"setargumentsfromformmainsourceaction",
				ProbeSource
					+ "  <setargumentsfromformmainsourceaction bop:name=\"" + ElementUnderTest + "\">\r\n"
					+ "    <dataargument bop:name=\"ProbeArgument\" source=\"ProbeSource\" columns=\"AID=ID\" />\r\n"
					+ "  </setargumentsfromformmainsourceaction>\r\n"
					+ StaticRoot
			),

			// The Windows client's half.
			new Probe("forminterface", StaticRoot),
			new Probe("showlinkaction", "  <showlinkaction bop:name=\"" + ElementUnderTest + "\" url=\"file:///c:/\" />\r\n" + StaticRoot),
			new Probe("exposed", ProbeAction + "  <exposed bop:name=\"" + ElementUnderTest + "\" action=\"ProbeAction\" text=\"E&amp;xposed\" />\r\n" + StaticRoot),
			new Probe("menu", ProbeAction + "  <menu bop:name=\"" + ElementUnderTest + "\" action=\"ProbeAction\" text=\"&amp;Menu\" />\r\n" + StaticRoot),
			new Probe
			(
				"trigger",
				ProbeAction
					+ "  <column bop:name=\"ProbeRoot\">\r\n"
					+ "    <trigger bop:name=\"" + ElementUnderTest + "\" action=\"ProbeAction\" text=\"&amp;Go\" />\r\n"
					+ "  </column>\r\n"
			),
			new Probe("group", "  <group bop:name=\"" + ElementUnderTest + "\" title=\"Probe group\">\r\n" + "  " + StaticRoot + "  </group>\r\n"),
			new Probe("column", "  <column bop:name=\"" + ElementUnderTest + "\">\r\n" + "  " + StaticRoot + "  </column>\r\n"),
			new Probe("row", "  <row bop:name=\"" + ElementUnderTest + "\">\r\n" + "  " + StaticRoot + "  </row>\r\n"),
			new Probe
			(
				"statictext",
				"  <column bop:name=\"ProbeRoot\">\r\n"
					+ "    <statictext bop:name=\"" + ElementUnderTest + "\" text=\"Probe\" width=\"20\" />\r\n"
					+ "  </column>\r\n"
			),
			new Probe
			(
				"staticimage",
				// No image expression: loading one is a document request, which is the second tranche's territory, and
				// an element with none still builds its control and lays itself out.
				"  <column bop:name=\"ProbeRoot\">\r\n"
					+ "    <staticimage bop:name=\"" + ElementUnderTest + "\" imagewidth=\"32\" imageheight=\"32\" />\r\n"
					+ "  </column>\r\n"
			),
			// NOTE: the one probe here whose activation constructs a control over the Internet Explorer shim - a
			// WinForms WebBrowser, which Activate creates and points at about:blank. It activated in 266 ms with no
			// message pump on 2026-12-13; if a machine or a runner image ever stops carrying that shim, this is the
			// case that fails or hangs first, and the answer is to exclude it with what was seen rather than fight it.
			new Probe
			(
				"htmlbox",
				"  <column bop:name=\"ProbeRoot\">\r\n"
					+ "    <htmlbox bop:name=\"" + ElementUnderTest + "\" pixelwidth=\"200\" pixelheight=\"80\" />\r\n"
					+ "  </column>\r\n"
			),
			new Probe("editfilteraction", ProbeSource + "  <editfilteraction bop:name=\"" + ElementUnderTest + "\" source=\"ProbeSource\" />\r\n" + StaticRoot),
			new Probe
			(
				"notebook",
				"  <notebook bop:name=\"" + ElementUnderTest + "\">\r\n"
					+ "    <notebookpage bop:name=\"ProbePage\" title=\"Probe\">\r\n"
					+ "    " + "  " + StaticRoot
					+ "    </notebookpage>\r\n"
					+ "  </notebook>\r\n"
			),
			new Probe
			(
				"notebookpage",
				"  <notebook bop:name=\"ProbeNotebook\">\r\n"
					+ "    <notebookpage bop:name=\"" + ElementUnderTest + "\" title=\"Probe\">\r\n"
					+ "    " + "  " + StaticRoot
					+ "    </notebookpage>\r\n"
					+ "  </notebook>\r\n"
			),
			new Probe
			(
				"copyaction",
				ProbeSource
					+ "  <copyaction bop:name=\"" + ElementUnderTest + "\">\r\n"
					+ "    <dataargument bop:name=\"ProbeArgument\" source=\"ProbeSource\" columns=\"Name\" />\r\n"
					+ "  </copyaction>\r\n"
					+ StaticRoot
			),
			new Probe
			(
				"pasteaction",
				ProbeSource
					+ "  <pasteaction bop:name=\"" + ElementUnderTest + "\">\r\n"
					+ "    <dataargument bop:name=\"ProbeArgument\" source=\"ProbeSource\" columns=\"Name\" modifier=\"Out\" />\r\n"
					+ "  </pasteaction>\r\n"
					+ StaticRoot
			),
			new Probe("notifyaction", "  <notifyaction bop:name=\"" + ElementUnderTest + "\" tiptitle=\"Probe\" tiptext=\"The probe ran.\" tipicon=\"Info\" />\r\n" + StaticRoot)
		};

		#endregion

		#region The classification of the shipped table

		/// <summary>
		/// Every entry of the shipped node-type table this tranche does not probe, each with the reason - never a bare
		/// skip. Asserted against the table both ways by
		/// <see cref="EveryEntryOfTheShippedTableIsProbedOrExcludedWithAReason"/>, so that an entry arriving in or
		/// leaving the table fails the run, and so that an entry whose reason is answered has to lose its record.
		/// </summary>
		private static readonly Dictionary<string, string> _exclusions =
			new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
			{
				{ "session", "not a node at all - it resolves to the Windows client's Session class, which implements no INode and has no constructor the deserializer could call; NodeTypeRegistrationTest records that at length" },
				{ "module", "the root of a module document rather than an element of a form - it gets a host of its own, which is a different gesture and a different save" },

				// Needs a source with data: a column of a view bound to a control. debt-a-saved-form-is-not-checked-against-
				// the-form-it-read covers these, and draining this list is how that ticket finishes the work item. The
				// probes here name a source where their element does, but none of them binds a column to a control.
				{ "text", NeedsASourceWithData },
				{ "image", NeedsASourceWithData },
				{ "textbox", NeedsASourceWithData },
				{ "checkbox", NeedsASourceWithData },
				{ "choice", NeedsASourceWithData },
				{ "datetimebox", NeedsASourceWithData },
				{ "numerictextbox", NeedsASourceWithData },
				{ "texteditor", NeedsASourceWithData },
				{ "file", NeedsASourceWithData },
				{ "grid", NeedsASourceWithData },
				{ "textcolumn", NeedsASourceWithData },
				{ "triggercolumn", ParentNeedsASourceWithData },
				{ "imagecolumn", NeedsASourceWithData },
				{ "checkboxcolumn", NeedsASourceWithData },
				{ "sequencecolumn", ParentNeedsASourceWithData },
				{ "search", NeedsASourceWithData },
				{ "searchcolumn", ParentNeedsASourceWithData },
				{ "tree", NeedsASourceWithData },
				{ "scheduleweekgrouped", NeedsASourceWithData },
				{ "scheduledaygrouped", NeedsASourceWithData },
				{ "scheduleappointmentverb", ParentNeedsASourceWithData },
				{ "scheduletimeblockverb", ParentNeedsASourceWithData },

				// Needs another document to exist, which needs a library registered on the instance.
				{ "quicklookup", NeedsAnotherDocument },
				{ "fulllookup", NeedsAnotherDocument },
				{ "lookupaction", NeedsAnotherDocument },
				{ "frame", NeedsAnotherDocument },
				{ "notebookframepage", NeedsAnotherDocument }
			};

		private const string NeedsASourceWithData =
			"needs a source with data behind it - the element binds a column of a view to a control; debt-a-saved-form-is-not-checked-against-the-form-it-read";

		private const string ParentNeedsASourceWithData =
			"needs a parent that needs a source with data - the element itself binds no column, but the grid, search or schedule it has to live inside does; debt-a-saved-form-is-not-checked-against-the-form-it-read";

		private const string NeedsAnotherDocument =
			"needs another form document to load while it activates, and so a library registered on the fixture's instance; debt-a-saved-form-is-not-checked-against-the-form-it-read";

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
		/// Empty, and that is the finding: no element covered by this tranche writes run-time state into a saved
		/// document. The two notebook members are the ones that used to - bug-form-designer-save-writes-the-forms-runtime-state
		/// separated <c>Notebook.ActivePage</c> from <c>Notebook.SelectedPage</c> so that activation writes neither -
		/// and the <c>notebook</c> and <c>notebookpage</c> cases are the generalized form of two of
		/// <see cref="FormSaveRuntimeStateTest"/>'s cases, so they must stay clean. A difference appearing in either is
		/// a regression to find, not an entry to add here.
		/// </remarks>
		private static readonly Dictionary<string, (string Verdict, string[] Differences)> _differences =
			new Dictionary<string, (string Verdict, string[] Differences)>(StringComparer.OrdinalIgnoreCase);

		#endregion

		private NodeTypeTable _nodeTypes;

		/// <summary>One server, one data session and one frontend session for the whole fixture.</summary>
		/// <remarks>
		/// Every case here starts a form, so none of them can run without a server and there is nothing to defer - which
		/// is why this is the one-time setup rather than the lazy start
		/// <see cref="FormSaveRuntimeStateTest"/> uses, three of whose cases need no server at all. The construction is
		/// kept in one place so that giving the instance a library, which the second tranche needs, is one line rather
		/// than a reshaping.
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
				// No library: nothing probed here resolves a document expression while it activates. No listener: the
				// alias below is handed the port outright, and a listener would take the machine-wide listener port,
				// which belongs to this machine's real instances.
				_instance = new HostedInstance("UIFormActivationRoundTrip", false, 0);
				_dataSession = new DAE.Client.DataSession();
				_dataSession.Alias = NewAlias();
				_dataSession.Open();

				// True: the frontend session takes the data session with it when it is disposed.
				_frontendSession = new Alphora.Dataphor.Frontend.Client.Windows.Session(_dataSession, true);
				// The shipped table, loaded into the session as a client loads it: ScriptAction reads
				// HostNode.Session.NodeTypeTable to build its reference list, and one probe here is a script action.
				_frontendSession.NodeTypeTable.LoadFromString(NodeTypes.ReadWrappedDocument());

				CreateTheProbeTable();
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
		/// The one piece of shared mutable state this fixture has: a session table with two rows in it, for the probes
		/// whose element names a source.
		/// </summary>
		/// <remarks>
		/// Created here rather than by a per-document <c>beginscript</c>, which is how <c>ProbeControls.dfd</c> does it:
		/// a <c>beginscript</c> would run once per case against this one shared session and the second case would fail
		/// on a table that already exists. It is a session table rather than a catalog table because the view each
		/// source opens runs on this very data session, so the session's own scope is the narrowest one both can see.
		/// Nothing else is shared and no probe writes to it - NUnit's order is not the source order, so a case that
		/// changed what later cases read would make the run order part of the result.
		/// </remarks>
		private void CreateTheProbeTable()
		{
			_dataSession.ExecuteScript
			(
				"create session table " + ProbeTableName + "\r\n"
					+ "{\r\n"
					+ "\tID : Integer,\r\n"
					+ "\tName : String,\r\n"
					+ "\tkey { ID }\r\n"
					+ "};\r\n"
					+ "insert\r\n"
					+ "\ttable\r\n"
					+ "\t{\r\n"
					+ "\t\trow { 1 ID, 'probe-one' Name },\r\n"
					+ "\t\trow { 2 ID, 'probe-two' Name }\r\n"
					+ "\t}\r\n"
					+ "\tinto " + ProbeTableName + ";"
			);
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

		public static IEnumerable<TestCaseData> Probes()
		{
			foreach (Probe probe in _probes)
				yield return new TestCaseData(probe).SetName(probe.NodeType);
		}

		/// <summary>
		/// One node type's element, on a form that is started and then saved, writes nothing into the document that was
		/// not there before it started.
		/// </summary>
		[TestCaseSource(nameof(Probes))]
		public void StartingAFormAddsNothingToItsDocument(Probe probe)
		{
			List<string> differences = new List<string>();

			XElement dormant = SaveOfADormantTree(probe, differences);
			XElement started = SaveOfAStartedTree(probe, differences);

			FormDocumentComparison.CompareElements(dormant, started, dormant.Name.LocalName, differences);
			AssertTheDifferencesAreRecorded(probe, differences, dormant, started);
		}

		/// <summary>A save of the probe's document as a tree nothing but the serializer has touched.</summary>
		private XElement SaveOfADormantTree(Probe probe, List<string> differences)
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
		private XElement SaveOfAStartedTree(Probe probe, List<string> differences)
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
		/// The element under test is the node type the case claims to cover, is there and reports itself active, and the
		/// form carries no errors. Without this a case whose element never activated would compare two identical
		/// documents and pass, proving nothing.
		/// </summary>
		private void AssertTheElementStarted(Probe probe, INode root)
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
		}

		/// <summary>
		/// The load of a probe document reports nothing. An attribute naming an element the document does not contain,
		/// or a column no source has, is reported and leaves the member null - a quiet half-activation that would make
		/// the case prove nothing. <see cref="FormDocumentRoundTripTest.ASaveGivesBackWhatTheLoadCouldNotRead"/> is the
		/// case that asserts the other way round, over a probe written to load lossily.
		/// </summary>
		private static void AssertTheLoadReportedNothing(Probe probe, Deserializer deserializer)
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

		private static void AssertTheDifferencesAreRecorded(Probe probe, List<string> differences, XElement dormant, XElement started)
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
			List<string> probed = _probes.Select(probe => probe.NodeType).ToList();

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
			Assert.That(_differences.Keys, Is.SubsetOf(_probes.Select(probe => probe.NodeType).ToList()));
		}
	}
}
