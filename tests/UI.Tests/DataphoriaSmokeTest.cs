/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Threading;
using System.Windows.Automation;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client;
using Alphora.Dataphor.DAE.Service;
using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The alarm for the development environment: the shipped Dataphoria starts, connects to a real server through its
	/// connect form, and executes a script whose result comes back from that server.
	/// </summary>
	/// <remarks>
	/// The other half of layer L6 of the test plan; <see cref="WindowsClientSmokeTest"/> is the first half and says why
	/// the layer is small. One case, and nothing here pins where a pane is docked or how anything looks.
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	// Not [Parallelizable], for the reason WindowsClientSmokeTest gives: the server runs in this process.
	// NOTE: there is deliberately no case for the administrator password Dataphoria asks for on a machine with no
	// instance. Answering it and cancelling the connect form both work, but asking again means invoking File > Connect,
	// which opens a modal dialog inside the invoke call: that call, and every other automation call to the program, then
	// blocked for over 40 s until the run was killed (measured 2026-12-24). What is left is synthetic mouse messages,
	// which DesktopProgramProcess avoids. The review notes of security-admin-default record the run by hand; revisit if
	// the question can ever be asked again without a modal dialog under an invoke.
	public class DataphoriaSmokeTest
	{
		private const string InstanceName = "UISmokeDataphoria";

		/// <summary>The alias the private alias list names, and so the one the connect form opens on.</summary>
		private const string AliasName = "UISmokeDataphoria";

		/// <summary>The table the script reads. Qualified, because the program's session resolves names in its own current library.</summary>
		private const string TableName = "General.UISmokeScriptSubject";

		/// <summary>The value only the server holds: the script does not contain it, so finding it on screen means the row was read.</summary>
		private const string NameInTheRow = "Josephine";

		private const string Script = "select " + TableName + " where ID = 1;";

		/// <summary>The libraries the server carries. Frontend brings SimpleDevice, which its own descriptor requires.</summary>
		private static readonly string[] Libraries = new string[] { "Frontend", "SimpleDevice" };

		private HostedInstance _instance;

		/// <summary>The session the fixture creates the table through, and asks about a script the program could not run.</summary>
		private DataSession _session;

		private DataphoriaProcess _dataphoria;

		[OneTimeSetUp]
		public void SetUpFixture()
		{
			// Before anything is started, and Inconclusive rather than a failure: nothing is wrong with the program, but on
			// this machine it cannot be run without executing and rewriting the user's own scratch pad.
			string obstacle = DataphoriaProcess.WhyItCannotBeIsolated();
			if (obstacle != null)
				Assert.Inconclusive(obstacle);

			_instance = new HostedInstance(InstanceName, false, 0, NativeSessionManager.IdleTimeInSeconds, Libraries);
			try
			{
				_session = new DataSession();
				_session.Alias = _instance.NewAlias("UISmokeDataphoriaCase");
				_session.Open();

				// Frontend is carried but not registered: Dataphoria registers it for itself on connecting, which is part of
				// what the case is about.
				_session.Execute("create table " + TableName + " { ID : Integer, Name : String, key { ID } };");
				_session.Execute("insert row { 1 ID, '" + NameInTheRow + "' Name } into " + TableName + ";");

				_dataphoria = new DataphoriaProcess(_instance.RootDirectory, AliasName, Script);
				_dataphoria.WriteAliasList(_instance);
				_dataphoria.WriteInstanceList(_instance);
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
				if (_dataphoria != null)
				{
					_dataphoria.Dispose();
					_dataphoria = null;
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

		[TearDown]
		public void KillDataphoria()
		{
			if (_dataphoria != null)
				_dataphoria.Kill();
		}

		private const string ConnectFormTitle = "Connect to Server";
		private const string AcceptButtonName = "Accept";

		/// <summary>The shell's title once it is connected.</summary>
		/// <remarks>All of it, and not just "Dataphoria": the docked explorer's own window is titled "Dataphor Explorer - Dataphoria".</remarks>
		private const string ConnectedTitle = "Dataphoria - " + AliasName;

		/// <summary>The script editor's menu and its run button, which the shell has only once it has merged that editor's strips into its own.</summary>
		private const string ScriptMenuName = "Script";
		private const string ExecuteButtonName = "Execute";

		/// <summary>The two things the status bar can say when a script has finished: Dataphoria's own ScriptSuccessful and ScriptFailed.</summary>
		private const string ScriptSucceededText = "Script Executed Successfully";
		private const string ScriptFailedText = "Script Failed";

		/// <summary>
		/// Dataphoria connects through its connect form, opens the scratch pad, and its Execute button runs the script in
		/// it: the row the script reads, which only the server holds, is in the result pane.
		/// </summary>
		/// <remarks>
		/// The plan's third case. It crosses the instance and alias lists, the connect form, the protocol, the registration
		/// of the Frontend library, the docking library, the script editor, the merging of an editor's strips into the
		/// shell, and the execution of a script on a thread of its own.
		/// </remarks>
		[Test]
		public void DataphoriaConnectsAndExecutesAScript()
		{
			_dataphoria.Start();

			AutomationElement connectForm = _dataphoria.WaitForWindow(ConnectFormTitle);
			_dataphoria.Invoke(_dataphoria.WaitForElement(connectForm, ControlType.Button, AcceptButtonName));
			AutomationElement shell = _dataphoria.WaitForWindow(ConnectedTitle);

			// The guard as well as the wait for the editor: nothing may be executed until the text in it is known to be this
			// fixture's own and not a file of the user's. DataphoriaProcess has the whole reason.
			_dataphoria.WaitForElement
			(
				shell,
				new AndCondition
				(
					new PropertyCondition(AutomationElement.AutomationIdProperty, DataphoriaProcess.ScriptEditorID),
					new PropertyCondition(AutomationElement.NameProperty, Script)
				),
				"the script editor to hold this fixture's own script"
			);

			// Both come from the one merge, and both are asked for: the menu because it is what a person looks for, and the
			// button because it can be invoked without opening a drop-down, which closes when the focus moves.
			_dataphoria.WaitForElement(shell, ControlType.MenuItem, ScriptMenuName);
			_dataphoria.Invoke(_dataphoria.WaitForElement(shell, ControlType.Button, ExecuteButtonName));

			AutomationElement outcome =
				_dataphoria.WaitForElement
				(
					shell,
					new AndCondition
					(
						new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
						new OrCondition
						(
							new PropertyCondition(AutomationElement.NameProperty, ScriptSucceededText),
							new PropertyCondition(AutomationElement.NameProperty, ScriptFailedText)
						)
					),
					"the status bar to say that the script has finished"
				);
			Assert.That
			(
				DataphoriaProcess.NameOf(outcome),
				Is.EqualTo(ScriptSucceededText),
				() => _dataphoria.Diagnostic("Dataphoria could not run the script. " + WhatTheServerSaysOfTheScript(), shell)
			);

			Assert.That
			(
				DataphoriaProcess.NameOf(_dataphoria.WaitForElementByID(shell, DataphoriaProcess.ResultPaneID)),
				Does.Contain(NameInTheRow),
				() => _dataphoria.Diagnostic("The script succeeded, but the row it reads is not in the result pane.", shell)
			);
		}

		/// <summary>Runs the script over this fixture's own session, for the error the program would not give up.</summary>
		/// <remarks>
		/// Dataphoria shows a script's error in its Errors/Warnings pane only, which is hidden at the edge of the window
		/// until it is pointed at, and is neither in the automation tree nor in a screenshot while it is.
		/// </remarks>
		private string WhatTheServerSaysOfTheScript()
		{
			ErrorList errors;
			TimeSpan elapsed;
			ScriptExecutionUtility.ExecuteScript(_session.ServerSession, Script, ScriptExecuteOption.All, out errors, out elapsed, null, null);
			if (!ScriptExecutionUtility.ContainsError(errors))
				return "The same script succeeds over this fixture's own session, so what failed is in the program.";
			return "The same script fails over this fixture's own session too, with: " + errors.ToString();
		}
	}
}
