/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Threading;
using System.Windows.Automation;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client;
using Alphora.Dataphor.DAE.Runtime.Data;
using Alphora.Dataphor.DAE.Service;
using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The alarm: the shipped Windows client starts against a real server, puts a derived browse form on screen, and an
	/// edit form opened from it saves a row that another session can read back.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Layer L6 of the test plan, and the only pass in the suite that sees a user interface the way a user does - every
	/// other layer tests the product with its interface absent. Deliberately small: two cases that fail loudly and for
	/// an obvious reason are worth more than a suite of brittle ones, because the value is the alarm rather than the
	/// coverage. The breadth is covered by the by-hand checklist (docs/contributing/node-type-checklist.md), and nothing
	/// here pins the layout or the appearance of a form, which is what a user-interface suite rots into.
	/// </para>
	/// <para>
	/// The subject is a derived browse form over a table this fixture creates, rather than a sample library's: a sample
	/// with data in it needs its device, its generators and its registration order (see
	/// docs/contributing/running-the-samples.md), which is a page of setup for a case whose question is "does a derived
	/// form still open and save". What the case does need is the <c>Frontend</c> library, because <c>Applications</c>,
	/// <c>Derive</c> and the document pipe are all its.
	/// </para>
	/// <para>
	/// The third case the plan asks for - Dataphoria starts and executes a script - is not here and cannot be:
	/// <c>src/windows/Dataphoria</c> is still a legacy project, is not in <c>Dataphor.slnx</c> and does not compile on
	/// .NET 10. <c>debt-test-ui-smoke-dataphoria</c> holds it, after <c>ui-dataphoria-port</c>.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	// Not [Parallelizable]: the server runs in this process and the client is a child process of it, and the cases share
	// both. AttachedDataViewTest records the engine-statics half of the same reason at greater length.
	// NOTE: these cases need a session that can show a window, and on one that cannot they fail rather than skip - the
	// client's form never appears and the wait times out. The plan says this layer runs on continuous integration's
	// interactive session, and whether the windows-latest runner's test host can create a window has not been
	// established: the first continuous-integration run of this fixture is what answers it. If it cannot, report a skip
	// with the reason from the fixture's own setup; do not weaken the assertions, and do not skip the fixture silently,
	// because a smoke test nobody runs is worse than none. AttachedDataViewTest carries the same question for its one
	// case, which also needs a visible window.
	public class WindowsClientSmokeTest
	{
		private const string InstanceName = "UISmoke";

		/// <summary>The alias the private alias list names, and so the one the client is started with.</summary>
		private const string AliasName = "UISmoke";

		/// <summary>The application the client is started on, whose start document is a derived browse form.</summary>
		private const string ApplicationID = "UISmoke";

		/// <summary>The table the derived forms are over. Qualified, because the client's session resolves names in its own current library.</summary>
		/// <remarks>
		/// <c>General</c> is the library a session is in when <c>SessionInfo.DefaultLibraryName</c> is blank, which is
		/// what both this fixture's session and the client's have, so the table this fixture creates is General's.
		/// </remarks>
		private const string TableName = "General.UISmokeCustomer";

		/// <summary>The libraries the server carries. Frontend brings SimpleDevice, which its own descriptor requires.</summary>
		private static readonly string[] Libraries = new string[] { "Frontend", "SimpleDevice" };

		/// <summary>One server for the fixture: a start is a server start plus a catalog store creation plus a registration.</summary>
		private HostedInstance _instance;

		/// <summary>The session the fixture sets the catalog up through, and reads a saved row back over.</summary>
		/// <remarks>
		/// A second session, not the client's: what the case is about is that the row the client saved is in the
		/// database, which is what the plan's wording ("saves a row") means and is not something reading the screen can
		/// say.
		/// </remarks>
		private DataSession _session;

		private WindowsClientProcess _client;

		[OneTimeSetUp]
		public void SetUpFixture()
		{
			// What keeps an exception thrown inside this process a failure rather than a dialog nothing will close is
			// WindowsFormsSetUp, which runs before every fixture of this assembly; it cannot be done here, see there.

			// The product's own native-CLI idle threshold: nothing here waits for a reclamation, so there is no reason to
			// shorten it, and the five-argument constructor is the only one that takes the library list.
			_instance = new HostedInstance(InstanceName, false, 0, NativeSessionManager.IdleTimeInSeconds, Libraries);
			try
			{
				_session = new DataSession();
				_session.Alias = NewAlias();
				_session.Open();

				SetUpTheApplication();

				_client = new WindowsClientProcess(_instance.RootDirectory, AliasName, ApplicationID);
				_client.WriteAliasList(_instance);
			}
			catch
			{
				// NUnit does not run the one-time teardown of a fixture whose one-time setup threw, and the server is
				// already up by here: without this it would be left holding a port and a temporary folder.
				TearDownFixture();
				throw;
			}
		}

		[OneTimeTearDown]
		public void TearDownFixture()
		{
			try
			{
				if (_client != null)
				{
					_client.Dispose();
					_client = null;
				}
			}
			finally
			{
				try
				{
					if (_session != null)
					{
						_session.Dispose();
						_session = null;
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
		}

		/// <summary>Kills the client after each case, so that the next one starts a client of its own and no case leaves a window up.</summary>
		[TearDown]
		public void KillTheClient()
		{
			if (_client != null)
				_client.Kill();
		}

		/// <summary>An alias object carrying the instance's host name, instance name and port - never an alias name.</summary>
		/// <remarks>
		/// This fixture's own session, not the client's: a name would resolve through this machine's and this user's
		/// Aliases.config, and resolving those two paths creates both folders. The client is the one thing here that
		/// does start from a named alias, and it reads a private file instead - see
		/// <see cref="WindowsClientProcess.WriteAliasList"/>.
		/// </remarks>
		private ConnectionAlias NewAlias()
		{
			ConnectionAlias alias = new ConnectionAlias();
			alias.Name = "UISmokeCase";
			alias.InstanceName = _instance.InstanceName;
			alias.HostName = HostedInstance.LoopbackAddress;
			alias.OverridePortNumber = _instance.PortNumber;
			return alias;
		}

		/// <summary>
		/// Registers the Frontend library, creates the table the forms are derived from, and adds the application whose
		/// start document is that table's derived browse form.
		/// </summary>
		/// <remarks>
		/// <c>EnsureLibraryRegistered</c> rather than <c>RegisterLibrary</c> so that Frontend's own requisite
		/// (SimpleDevice) is pulled in, which is what FrontendFixture in tests/DAE.Server.Tests does for the same reason.
		/// The <c>Frontend.Width</c> tag is there so that the derived browse form has a column wide enough to be worth
		/// looking at in a failure screenshot; nothing asserts on it.
		/// </remarks>
		private void SetUpTheApplication()
		{
			_session.Execute("EnsureLibraryRegistered('Frontend');");
			_session.Execute
			(
				"create table " + TableName + @"
					{
						ID : Integer,
						Name : String tags { Frontend.Width = ""30"" },
						key { ID }
					};"
			);
			_session.Execute("insert row { 1 ID, 'Joe' Name } into " + TableName + ";");

			// A derived browse form as the application's own start document, which is the whole of what the client is
			// asked to put on screen: no form document on disk, so nothing here depends on a library's Documents folder.
			// The start document is a D4 string holding D4 string literals, so it is written in double quotes exactly as
			// tests/libraries/TestFramework.Controls/Documents/SetupSampleApplications.d4 writes the same call.
			//
			// Bound to the Frontend library, not to General, which is where the table is. An application's libraries are
			// where the client reads the node-type table from - Frontend.GetApplicationNodeTypes walks the requisite
			// closure of ApplicationLibraries looking for a Windows.NodeTypes document - and the only one in the tree is
			// Frontend's. Measured: bound to General the client gets an empty table and ends at
			// ClientException 201140, "the node types table does not contain required entries".
			_session.Execute
			(
				String.Format
				(
					"Frontend.AddApplication('{0}', 'The user-interface smoke test of tests/UI.Tests', \".Frontend.Derive('{1}', 'Browse')\", 'Frontend');",
					ApplicationID,
					TableName
				)
			);
		}

		/// <summary>
		/// The derived browse form's window title: what derivation titles a Browse page, which is the page type the
		/// application's start document asks for, followed by the table variable's unqualified name.
		/// </summary>
		private const string BrowseFormTitle = "Browse UISmokeCustomer";

		/// <summary>The derived edit form's window title, the same rule for the Edit page the browse form's Edit trigger opens.</summary>
		private const string EditFormTitle = "Edit UISmokeCustomer";

		/// <summary>The derived browse form's Edit trigger, as the derivation titles it and the accessibility bridge reports it.</summary>
		private const string EditActionName = "Edit...";

		/// <summary>
		/// The four triggers derivation puts on a browse page, by the names the accessibility bridge reports - the
		/// button titles with the mnemonic ampersand removed.
		/// </summary>
		private static readonly string[] DerivedBrowseActions = new string[] { "Add...", EditActionName, "Delete...", "View..." };

		/// <summary>
		/// The client starts on an application whose start document is a derived browse form, and that form is on screen
		/// with the four triggers derivation puts on a browse page.
		/// </summary>
		/// <remarks>
		/// The plan's first case. It crosses, in one gesture: the alias list, the protocol, the catalog, the derivation
		/// engine, the document pipe, the Frontend node tree and the Windows renderer. When this fails the client has
		/// stopped starting, which is the thing nothing else in the suite notices.
		/// </remarks>
		[Test, Order(1)]
		public void TheClientStartsAndShowsAnApplicationsDerivedBrowseForm()
		{
			_client.Start();
			AutomationElement form = _client.WaitForWindow(BrowseFormTitle);

			// The four triggers derivation puts on a browse page, each found by the name the accessibility bridge reports
			// (the mnemonic ampersand of the title is not part of it). A window with a title and nothing in it would be a
			// form that opened and then failed to build, which is the failure this case must not pass - and these four
			// are the evidence that the derived document, the node tree and the renderer all ran, rather than just the
			// window appearing.
			foreach (string action in DerivedBrowseActions)
				Assert.That
				(
					WindowsClientProcess.FindElement(form, ControlType.Button, action),
					Is.Not.Null,
					() => _client.Diagnostic(String.Format("The derived browse form has no button named \"{0}\".", action), form)
				);
		}

		/// <summary>
		/// The browse form's Edit action opens the derived edit form on the current row, and accepting it saves the
		/// change - read back over a session of this fixture's own, not off the screen.
		/// </summary>
		/// <remarks>
		/// The plan's second case and the one that matters: a browse, an edit and a save is what an application does all
		/// day, and reading the row back over another session is what says the value reached the database rather than
		/// only the control.
		/// </remarks>
		// Order(2), and the only case here that writes: it asserts the row still reads "Joe", which is true because the
		// fixture inserted it and the case above only reads. A third case that writes would have to say what it expects
		// to find rather than inherit this one's.
		[Test, Order(2)]
		public void AnEditFormOpenedFromTheBrowseFormSavesARow()
		{
			const string NewName = "Josephine";

			_client.Start();
			AutomationElement browseForm = _client.WaitForWindow(BrowseFormTitle);

			// Invoked rather than clicked, for the reason WindowsClientProcess.Invoke gives.
			_client.Invoke(_client.WaitForElement(browseForm, ControlType.Button, EditActionName));

			AutomationElement editForm = _client.WaitForWindow(EditFormTitle);

			// The row the fixture inserted, in the edit form's own text box. This is also the only assertion in the
			// fixture that the grid had the right row current: the grid paints its own cells and exposes none of them to
			// automation, so what the browse form is showing can only be read through a form opened on its current row.
			AutomationElement nameBox = _client.WaitForElement(editForm, ControlType.Edit, NameColumnTitle);
			Assert.That
			(
				WindowsClientProcess.ValueOf(nameBox),
				Is.EqualTo("Joe"),
				() => _client.Diagnostic("The edit form did not open on the row the fixture inserted.", editForm)
			);

			_client.SetValue(nameBox, NewName);
			_client.Invoke(_client.WaitForElement(editForm, ControlType.Button, AcceptButtonName));
			_client.WaitForWindowToClose(EditFormTitle);

			Assert.That
			(
				ReadTheNameOfRowOne(),
				Is.EqualTo(NewName),
				"the edit form was accepted but the row in the database is unchanged, so nothing the client did reached the server"
			);
		}

		/// <summary>The Accept button of a form that is being edited; Frontend.Client.Windows' own AcceptButtonText.</summary>
		private const string AcceptButtonName = "Accept";

		/// <summary>The title derivation gives the Name column, which is what names the edit form's text box.</summary>
		private const string NameColumnTitle = "Name";

		/// <summary>What the database holds for the row the cases edit, read over this fixture's own session.</summary>
		private string ReadTheNameOfRowOne()
		{
			using (Scalar value = _session.Evaluate("(" + TableName + " where ID = 1)[].Name"))
				return value.AsString;
		}
	}
}
