/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Linq;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// One minimal form document per entry of the shipped node-type table that can be started at all, and the data the
	/// ones that read any need: the subjects <see cref="FormActivationRoundTripTest"/> starts and saves twice.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A file of its own because the 68 documents are bulk and the fixture's comparison, classification and assertions
	/// are what a reader goes there for. Each document is the smallest form that holds the element under test with
	/// whatever a valid parent and a valid child require, modelled on
	/// <c>tests/libraries/TestFramework.Controls/Documents/ProbeControls.dfd</c> for how a probe document is shaped.
	/// </para>
	/// <para>
	/// Every element that binds a column reads <see cref="DataTableName"/>, one session table carrying one column of
	/// each type those elements need, rather than a table per probe: the fixture holds one data session, and a table
	/// nothing writes to is one open view per case with no case able to change what another reads. Three shapes cannot
	/// be that table - a hierarchy to walk, appointments, and the groups appointments fall into - and are tables of
	/// their own, read-only and created in the same script for the same reason.
	/// </para>
	/// <para>
	/// The two elements that load another form document while they activate - <c>frame</c> and
	/// <c>notebookframepage</c> - read <see cref="FrameDocumentName"/>, which the same script creates in the
	/// <c>Frontend</c> library. That library is a copy inside the instance's own temporary directory
	/// (<c>HostedInstance</c> copies what it is given and reads it nowhere else), so creating a document in it writes
	/// nothing the repository or this machine's real instances can see.
	/// </para>
	/// </remarks>
	internal static class FormActivationProbes
	{
		/// <summary>The name every probe document gives the element under test.</summary>
		private const string ElementUnderTest = "Target";

		/// <summary>The table the probes that name a source read.</summary>
		private const string DataTableName = "ProbeActivationData";

		/// <summary>The hierarchy the <c>tree</c> probe walks.</summary>
		private const string TreeTableName = "ProbeActivationTree";

		/// <summary>The appointments the schedule probes show.</summary>
		private const string AppointmentTableName = "ProbeActivationAppointments";

		/// <summary>The groups the schedule probes lay their appointments out in.</summary>
		private const string GroupTableName = "ProbeActivationGroups";

		/// <summary>The library the probe document the frames load is created in; see this class's remarks.</summary>
		private const string FrameDocumentLibrary = "Frontend";

		/// <summary>The document the <c>frame</c> and <c>notebookframepage</c> probes load inside themselves.</summary>
		private const string FrameDocumentName = "ProbeActivationFrame";

		#region The data

		/// <summary>
		/// The tables the probes read and the one document the frames load, created once for the whole fixture.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Session tables rather than catalog tables: the view each source opens runs on the fixture's own data session,
		/// so the session's scope is the narrowest one both can see. Created here rather than by a per-document
		/// <c>beginscript</c>, which is how <c>ProbeControls.dfd</c> does it - a <c>beginscript</c> would run once per
		/// case against this one shared session and the second case would fail on a table that already exists.
		/// </para>
		/// <para>
		/// One row per table would do for every probe but <c>sequencecolumn</c>, which exists to move a row relative to
		/// another; two rows cost nothing and make every grid and search probe show a list rather than a singleton.
		/// <c>Content</c> and <c>Picture</c> carry no value, as <c>ProbeControls.dfd</c>'s do: what the <c>file</c> and
		/// <c>image</c> elements need is a column of the right type to bind to, and a form that opens on a row with no
		/// picture in it is the ordinary case rather than a special one.
		/// </para>
		/// </remarks>
		public static string SetUpScript
		{
			get
			{
				return
					"create session table " + DataTableName + "\r\n"
						+ "{\r\n"
						+ "\tID : Integer,\r\n"
						+ "\tName : String,\r\n"
						+ "\tExtension : String,\r\n"
						+ "\tNotes : String,\r\n"
						+ "\tFlag : Boolean,\r\n"
						+ "\tMoment : DateTime,\r\n"
						+ "\tAmount : Decimal,\r\n"
						+ "\tContent : Binary { nil },\r\n"
						+ "\tPicture : Graphic { nil },\r\n"
						+ "\tkey { ID }\r\n"
						+ "};\r\n"
						+ "insert\r\n"
						+ "\ttable\r\n"
						+ "\t{\r\n"
						+ "\t\trow { 1 ID, 'probe-one' Name, 'txt' Extension, 'The first probe row.' Notes, true Flag, DateTime(2026, 12, 1) Moment, 1.5 Amount },\r\n"
						+ "\t\trow { 2, 'probe-two', 'txt', 'The second probe row.', false, DateTime(2026, 12, 2), 2.5 }\r\n"
						+ "\t}\r\n"
						+ "\tinto " + DataTableName + ";\r\n"

						+ "create session table " + TreeTableName + "\r\n"
						+ "{\r\n"
						+ "\tID : Integer,\r\n"
						+ "\tDescription : String,\r\n"
						+ "\tParent_ID : Integer { nil },\r\n"
						+ "\tkey { ID }\r\n"
						+ "};\r\n"
						+ "insert\r\n"
						+ "\ttable\r\n"
						+ "\t{\r\n"
						+ "\t\trow { 1 ID, 'probe-root' Description, Integer(nil) Parent_ID },\r\n"
						+ "\t\trow { 2, 'probe-child', 1 }\r\n"
						+ "\t}\r\n"
						+ "\tinto " + TreeTableName + ";\r\n"

						+ "create session table " + GroupTableName + "\r\n"
						+ "{\r\n"
						+ "\tGroup : String,\r\n"
						+ "\tDescription : String,\r\n"
						+ "\tkey { Group }\r\n"
						+ "};\r\n"
						+ "insert\r\n"
						+ "\ttable\r\n"
						+ "\t{\r\n"
						+ "\t\trow { 'A' Group, 'Probe group A' Description },\r\n"
						+ "\t\trow { 'B', 'Probe group B' }\r\n"
						+ "\t}\r\n"
						+ "\tinto " + GroupTableName + ";\r\n"

						+ "create session table " + AppointmentTableName + "\r\n"
						+ "{\r\n"
						+ "\tID : Integer,\r\n"
						+ "\tDate : Date,\r\n"
						+ "\tStartTime : Time,\r\n"
						+ "\tEndTime : Time,\r\n"
						+ "\tDescription : String,\r\n"
						+ "\tGroup : String,\r\n"
						+ "\tkey { ID }\r\n"
						+ "};\r\n"
						+ "insert\r\n"
						+ "\ttable\r\n"
						+ "\t{\r\n"
						+ "\t\trow { 1 ID, Date(2026, 12, 1) Date, Time(9, 0, 0) StartTime, Time(10, 0, 0) EndTime, 'Probe appointment' Description, 'A' Group },\r\n"
						+ "\t\trow { 2, Date(2026, 12, 2), Time(13, 0, 0), Time(14, 0, 0), 'Second probe appointment', 'B' }\r\n"
						+ "\t}\r\n"
						+ "\tinto " + AppointmentTableName + ";\r\n"

						+ "Frontend.CreateAndSave('" + FrameDocumentLibrary + "', '" + FrameDocumentName + "', 'dfd', " + FrameDocumentLiteral + ");";
			}
		}

		/// <summary>
		/// The document the frames load, as a D4 string literal. Deliberately the smallest form there is: what a frame
		/// probe is about is what the frame element wrote into the document it is in, and the inner document's own save
		/// is covered by the <c>forminterface</c> and <c>statictext</c> probes rather than through here.
		/// </summary>
		private static string FrameDocumentLiteral
		{
			get
			{
				return
					"'"
						+ "<interface xmlns:bop=\"www.alphora.com/schemas/bop\" bop:name=\"ProbeFramed\" text=\"Probe frame target\">"
						+ "<statictext bop:name=\"ProbeFramedText\" text=\"Inside the frame.\" />"
						+ "</interface>"
						+ "'";
			}
		}

		#endregion

		#region The document fragments the probes share

		/// <summary>The root element every probe document that does not test a container element carries.</summary>
		/// <remarks>
		/// A form interface holds at most one element node - it refuses a second with "Interfaces can only contain a
		/// single element node" - so a probe whose element under test is not an element puts this beside it, and a probe
		/// whose element under test is a container puts the static text inside it.
		/// </remarks>
		private const string StaticRoot = "  <statictext bop:name=\"ProbeRoot\" text=\"Probe\" />\r\n";

		/// <summary>A source over the fixture's probe table, for the probes whose element names one.</summary>
		private const string ProbeSource = "  <source bop:name=\"ProbeSource\" expression=\"" + DataTableName + "\" />\r\n";

		/// <summary>An action for the probes whose element has to point at one.</summary>
		/// <remarks>
		/// <c>trigger</c>, <c>exposed</c>, <c>menu</c>, <c>callaction</c>, <c>triggercolumn</c> and the two schedule
		/// verbs each name an action, and an attribute naming an element the document does not contain loads with a
		/// reported error and leaves the member null - a quiet half-activation, which is why every case asserts the load
		/// reported nothing.
		/// </remarks>
		private const string ProbeAction = "  <blockaction bop:name=\"ProbeAction\" />\r\n";

		/// <summary>A document expression the probes that carry one hold without ever resolving it.</summary>
		/// <remarks>
		/// The actions and the lookups resolve their document when they are executed, not while they activate, so this
		/// one names a document this instance does not have on purpose: a probe that resolved it would be testing the
		/// document pipe. The two elements that do resolve one while activating are the frames, and they name
		/// <see cref="FrameDocumentName"/>, which the set-up script creates.
		/// </remarks>
		private const string ProbeDocumentExpression = "Form('Sample.Components', 'Sample01')";

		/// <summary>The document expression the frames resolve while they activate.</summary>
		private const string FrameDocumentExpression =
			"Form('" + FrameDocumentLibrary + "', '" + FrameDocumentName + "')";

		/// <summary>A container for the probes whose element has to live inside one.</summary>
		/// <remarks>
		/// Every element that draws a control wants an <c>IWindowsContainerElement</c> parent - a column is the cheapest
		/// one - and a form interface is one itself, so this is not what makes those probes activate; it is what keeps
		/// them shaped like the documents an application is made of, where a bound control is never the root.
		/// </remarks>
		private static string InAColumn(string body)
		{
			return "  <column bop:name=\"ProbeRoot\">\r\n" + body + "  </column>\r\n";
		}

		/// <summary>One of the probe table's columns bound to a control, inside a column and beside its source.</summary>
		private static string BoundElement(string nodeType, string attributes)
		{
			return
				ProbeSource
					+ InAColumn
					(
						"    <" + nodeType + " bop:name=\"" + ElementUnderTest + "\" source=\"ProbeSource\" " + attributes + " />\r\n"
					);
		}

		#endregion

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
		}

		/// <remarks>
		/// <c>forminterface</c> needs no probe of its own beyond the bare form: it is the root of every document here,
		/// so every case covers it. The entry below exists so that the classification is complete and so that the form
		/// itself is the element asserted active in at least one case.
		/// </remarks>
		private static readonly Probe[] _all =
		{
			// The client-neutral half of the table.
			// A source with no expression, deliberately: that is the shape activation used to latch off, writing
			// enabled="False" into the document for good (bug-form-designer-save-writes-the-forms-runtime-state), and it
			// is one of the two of those four known instances a clean probe can reach - the notebook pair is the other,
			// and the fixture's remarks say why the remaining two cannot be. A source that does carry an expression is
			// covered too, most of the probes here holding ProbeSource, which both saves write.
			new Probe("source", "  <source bop:name=\"" + ElementUnderTest + "\" />\r\n" + StaticRoot),
			new Probe("sourceaction", ProbeSource + "  <sourceaction bop:name=\"" + ElementUnderTest + "\" source=\"ProbeSource\" action=\"Refresh\" />\r\n" + StaticRoot),
			new Probe("datascriptaction", "  <datascriptaction bop:name=\"" + ElementUnderTest + "\" script=\"select " + DataTableName + ";\" />\r\n" + StaticRoot),
			new Probe
			(
				"dataargument",
				ProbeSource
					+ "  <datascriptaction bop:name=\"ProbeScript\" script=\"select " + DataTableName + ";\">\r\n"
					+ "    <dataargument bop:name=\"" + ElementUnderTest + "\" source=\"ProbeSource\" columns=\"AID=ID\" />\r\n"
					+ "  </datascriptaction>\r\n"
					+ StaticRoot
			),
			new Probe
			(
				"userstateargument",
				"  <datascriptaction bop:name=\"ProbeScript\" script=\"select " + DataTableName + ";\">\r\n"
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
			// A lookup action resolves its document when it is executed, like the other actions here, so it needs only a
			// source - it is in this half of the table for the same reason.
			new Probe
			(
				"lookupaction",
				ProbeSource
					+ "  <lookupaction bop:name=\"" + ElementUnderTest + "\" source=\"ProbeSource\" columnnames=\"Name\" lookupcolumnnames=\"Name\" document=\"" + ProbeDocumentExpression + "\" />\r\n"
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
				// No image expression: loading one is a document request, and an element with none still builds its
				// control and lays itself out, which is what this probe is about.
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
			new Probe("notifyaction", "  <notifyaction bop:name=\"" + ElementUnderTest + "\" tiptitle=\"Probe\" tiptext=\"The probe ran.\" tipicon=\"Info\" />\r\n" + StaticRoot),

			// A column of the probe table bound to a control: what an application is mostly made of, and the group whose
			// activation reads a row rather than only building a control. The column each names is the one of its own
			// type - a check box over a Boolean, a numeric box over a Decimal - because binding a control to a column it
			// cannot read is a different test (FormSaveRuntimeStateTest holds what a form does with an error).
			new Probe("text", BoundElement("text", "columnname=\"Name\"")),
			new Probe("textbox", BoundElement("textbox", "columnname=\"Name\" width=\"20\"")),
			new Probe("texteditor", BoundElement("texteditor", "columnname=\"Notes\" height=\"6\"")),
			new Probe("checkbox", BoundElement("checkbox", "columnname=\"Flag\"")),
			// Items maps what the control shows to what the column holds, and an item with no "=" in it is rejected
			// outright (ClientException.Codes.InvalidChoiceItems), so this names the column's own two values.
			new Probe("choice", BoundElement("choice", "columnname=\"Name\" items=\"One=probe-one,Two=probe-two\"")),
			new Probe("datetimebox", BoundElement("datetimebox", "columnname=\"Moment\"")),
			new Probe("numerictextbox", BoundElement("numerictextbox", "columnname=\"Amount\" minimumvalue=\"0\"")),
			new Probe("image", BoundElement("image", "columnname=\"Picture\" imagewidth=\"40\" imageheight=\"30\"")),
			// Three columns, as ProbeControls.dfd's file element names three: the value, the extension that decides
			// which program opens it, and the name it is saved under.
			new Probe("file", BoundElement("file", "columnname=\"Content\" extensioncolumnname=\"Extension\" namecolumnname=\"Name\"")),

			// A grid and one probe per kind of column it can hold, so that a difference names the column type rather
			// than "the grid". Each grid carries exactly the column under test; a grid column refuses any other parent
			// (GridColumn.IsValidOwner), so there is no shape here that is not a grid with a column in it.
			new Probe
			(
				"grid",
				ProbeSource
					+ InAColumn
					(
						"    <grid bop:name=\"" + ElementUnderTest + "\" source=\"ProbeSource\" rowcount=\"4\">\r\n"
							+ "      <textcolumn bop:name=\"ProbeColumn\" columnname=\"Name\" />\r\n"
							+ "    </grid>\r\n"
					)
			),
			new Probe("textcolumn", InAGrid("    <textcolumn bop:name=\"" + ElementUnderTest + "\" columnname=\"Name\" width=\"20\" />\r\n")),
			new Probe("imagecolumn", InAGrid("    <imagecolumn bop:name=\"" + ElementUnderTest + "\" columnname=\"Picture\" />\r\n")),
			new Probe("checkboxcolumn", InAGrid("    <checkboxcolumn bop:name=\"" + ElementUnderTest + "\" columnname=\"Flag\" />\r\n")),
			// The two grid columns that bind no column of their own: a button in every row, and the handle that drags a
			// row to a new position. The sequence column's script runs on a drop, not on activation, and is here because
			// it is an authored attribute that has to survive the round trip.
			new Probe
			(
				"triggercolumn",
				ProbeAction
					+ InAGrid("    <triggercolumn bop:name=\"" + ElementUnderTest + "\" action=\"ProbeAction\" text=\"&amp;Go\" />\r\n")
			),
			new Probe
			(
				"sequencecolumn",
				InAGrid("    <sequencecolumn bop:name=\"" + ElementUnderTest + "\" script=\"select " + DataTableName + ";\" />\r\n")
			),

			// A search and its one column. The search control builds one incremental control per column of the view's
			// order and consults a declared search column only for the title and width of the one it matches, so these
			// two cases say that the element activated and registered its column, not that it bound one. Measured
			// 2026-12-13: a searchcolumn naming a column no view has activates silently and reports nothing, which is
			// why the probe names the key's column rather than Name - against anything else it would be a probe over a
			// column that was never looked at.
			new Probe
			(
				"search",
				ProbeSource
					+ InAColumn
					(
						"    <search bop:name=\"" + ElementUnderTest + "\" source=\"ProbeSource\">\r\n"
							+ "      <searchcolumn bop:name=\"ProbeSearchColumn\" columnname=\"ID\" width=\"10\" />\r\n"
							+ "    </search>\r\n"
					)
			),
			new Probe("searchcolumn", InASearch("      <searchcolumn bop:name=\"" + ElementUnderTest + "\" columnname=\"ID\" width=\"10\" />\r\n")),

			// The two lookups. Neither resolves its document while it activates - LookupBase.DoLookup is what reaches
			// for the form, and that is a keystroke - so what they need is the source and the column they write back
			// into, plus the one child element a lookup displays.
			new Probe
			(
				"quicklookup",
				ProbeSource
					+ InAColumn
					(
						"    <quicklookup bop:name=\"" + ElementUnderTest + "\" source=\"ProbeSource\" columnname=\"Name\" lookupcolumnname=\"Name\" document=\"" + ProbeDocumentExpression + "\" title=\"Probe\">\r\n"
							+ "      <textbox bop:name=\"ProbeLookupBox\" source=\"ProbeSource\" columnname=\"Name\" titlealignment=\"None\" />\r\n"
							+ "    </quicklookup>\r\n"
					)
			),
			new Probe
			(
				"fulllookup",
				ProbeSource
					+ InAColumn
					(
						"    <fulllookup bop:name=\"" + ElementUnderTest + "\" source=\"ProbeSource\" columnnames=\"Name\" lookupcolumnnames=\"Name\" document=\"" + ProbeDocumentExpression + "\" title=\"Probe\">\r\n"
							+ "      <textbox bop:name=\"ProbeLookupBox\" source=\"ProbeSource\" columnname=\"Name\" titlealignment=\"None\" />\r\n"
							+ "    </fulllookup>\r\n"
					)
			),

			// The two elements that do load another document while they activate: an activated form inside an activated
			// form. The case is about what the frame element wrote into the document it is in; the inner document's own
			// round trip is the forminterface and statictext probes', which is why the document loaded here is the
			// smallest form there is.
			new Probe
			(
				"frame",
				InAColumn("    <frame bop:name=\"" + ElementUnderTest + "\" document=\"" + FrameDocumentExpression + "\" />\r\n")
			),
			// No loadasselected: a notebook frame page builds its interface when it is the notebook's selected page, and
			// the only page of a notebook is selected by the time it activates - measured both ways on 2026-12-13, the
			// case passing with the attribute and without it, so the probe stays the shape an application contains.
			// What makes that safe to rest on is the fixture's frame assertion, which fails rather than passing
			// vacuously if the page ever stops loading its document while it activates.
			new Probe
			(
				"notebookframepage",
				"  <notebook bop:name=\"ProbeNotebook\">\r\n"
					+ "    <notebookframepage bop:name=\"" + ElementUnderTest + "\" title=\"Probe\" document=\"" + FrameDocumentExpression + "\" />\r\n"
					+ "  </notebook>\r\n"
			),

			// The schedules, the only elements in the table whose control is WPF inside a Windows Forms host. Their
			// sources are the appointment shape rather than the probe table: a date, a start and an end, a description
			// and the group the appointment falls into. They activate with no message pump: measured 2026-12-13, the
			// first of these four cases takes about 0.6 s and the other three about 0.15 s each, the first paying for
			// the WPF application and its resource dictionary.
			// NOTE: these four cases are what first creates a System.Windows.Application in this test process -
			// ScheduleDayGrouped.Activate constructs one when Application.Current is null, and nothing tears it down.
			// Harmless today, tests/UI.Tests holding no other WPF consumer (ScheduleElementSizeTest reads the element's
			// size members without activating it). If a fixture here ever wants a WPF application of its own, it will
			// find one already made and must take Application.Current rather than construct a second, which throws.
			new Probe("scheduledaygrouped", Schedule("scheduledaygrouped", ElementUnderTest, String.Empty)),
			new Probe("scheduleweekgrouped", Schedule("scheduleweekgrouped", ElementUnderTest, String.Empty)),
			new Probe
			(
				"scheduleappointmentverb",
				ProbeAction
					+ Schedule
					(
						"scheduledaygrouped",
						"ProbeSchedule",
						"      <scheduleappointmentverb bop:name=\"" + ElementUnderTest + "\" action=\"ProbeAction\" text=\"&amp;Echo\" />\r\n"
					)
			),
			new Probe
			(
				"scheduletimeblockverb",
				ProbeAction
					+ Schedule
					(
						"scheduledaygrouped",
						"ProbeSchedule",
						"      <scheduletimeblockverb bop:name=\"" + ElementUnderTest + "\" action=\"ProbeAction\" text=\"&amp;New\" />\r\n"
					)
			),

			// A tree, which needs three expressions over a table shaped to be walked as well as a source: the roots, a
			// row's children and a row's parent. Modelled on samples/Sample.Components/Documents/Sample11STH.dfd, the
			// single-table hierarchy sample, which is the shape these three expressions were written for.
			new Probe
			(
				"tree",
				"  <source bop:name=\"ProbeTreeSource\" expression=\"" + TreeTableName + "\" />\r\n"
					+ InAColumn
					(
						"    <tree bop:name=\"" + ElementUnderTest + "\" source=\"ProbeTreeSource\" columnname=\"Description\""
							+ " rootexpression=\"" + TreeTableName + " where IsNil(Parent_ID)\""
							+ " childexpression=\"" + TreeTableName + " where Parent_ID = ACurrentID\""
							+ " parentexpression=\"" + TreeTableName + " where ID = " + TreeTableName + "[ACurrentID].Parent_ID\""
							+ " width=\"21\" height=\"8\" />\r\n"
					)
			)
		};

		/// <summary>A grid over the probe source holding one column: the probe shape of every grid-column entry.</summary>
		private static string InAGrid(string column)
		{
			return
				ProbeSource
					+ InAColumn
					(
						"    <grid bop:name=\"ProbeGrid\" source=\"ProbeSource\" rowcount=\"4\">\r\n"
							+ "  " + column
							+ "    </grid>\r\n"
					);
		}

		/// <summary>A search over the probe source holding one column.</summary>
		private static string InASearch(string column)
		{
			return
				ProbeSource
					+ InAColumn
					(
						"    <search bop:name=\"ProbeSearch\" source=\"ProbeSource\">\r\n"
							+ column
							+ "    </search>\r\n"
					);
		}

		/// <summary>
		/// A schedule of either kind over the appointment and group sources, carrying whatever verbs are given.
		/// </summary>
		/// <remarks>
		/// No shift source: a shift is the band of working hours a schedule paints behind its appointments, it is
		/// optional, and nothing about activating the element differs with one. <c>groupconditioncolumn</c> is left off
		/// too, for the same reason and because the group table carries no such column.
		/// </remarks>
		private static string Schedule(string nodeType, string name, string verbs)
		{
			return
				"  <source bop:name=\"ProbeAppointmentSource\" expression=\"" + AppointmentTableName + "\" />\r\n"
					+ "  <source bop:name=\"ProbeGroupSource\" expression=\"" + GroupTableName + "\" />\r\n"
					+ InAColumn
					(
						"    <" + nodeType + " bop:name=\"" + name + "\" startdate=\"2026-12-01\""
							+ " appointmentsource=\"ProbeAppointmentSource\" appointmentdatecolumn=\"Date\""
							+ " appointmentstarttimecolumn=\"StartTime\" appointmentendtimecolumn=\"EndTime\""
							+ " appointmentdescriptioncolumn=\"Description\" appointmentgroupcolumn=\"Group\""
							+ " groupsource=\"ProbeGroupSource\" groupcolumn=\"Group\" groupdescriptioncolumn=\"Description\">\r\n"
							+ verbs
							+ "    </" + nodeType + ">\r\n"
					);
		}

		/// <summary>The node types probed here, in the order the documents are written.</summary>
		public static IEnumerable<string> ProbedNodeTypes
		{
			get { return _all.Select(probe => probe.NodeType); }
		}

		/// <summary>
		/// The probe for one node type. Thrown rather than asserted: a case named by
		/// <see cref="ProbedNodeTypes"/> that no probe covers is a mistake in this file rather than a failed
		/// expectation of the product, and the two cannot drift apart while both come from <c>_all</c>.
		/// </summary>
		public static Probe ForNodeType(string nodeType)
		{
			return
				_all.FirstOrDefault(probe => String.Equals(probe.NodeType, nodeType, StringComparison.OrdinalIgnoreCase))
					?? throw new InvalidOperationException("No probe document covers the node type \"" + nodeType + "\".");
		}
	}
}
