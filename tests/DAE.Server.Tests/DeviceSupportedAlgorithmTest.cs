/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What the two plan diagnostics operators - Diagnostics.GetRestrictionAlgorithm and Diagnostics.GetJoinAlgorithm -
	/// answer about an expression a SQL device answered for itself: the reserved name DeviceSupported, there being no
	/// engine-side algorithm to name because the device planned the access and the engine did not.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Both operators used to read the algorithm the node chose without checking that it had chosen one, and a node a
	/// device claimed never does - DetermineAccessPath picks an algorithm only on the branch it takes when the device did
	/// not claim the node - so the ordinary case of a plain query against a stored table came back as "A nil was
	/// encountered where a value was expected" naming nothing.
	/// </para>
	/// <para>
	/// The other two ways these operators have no algorithm to report - an expression that does not compile, and one with
	/// no restriction or join in it - need no device and are in the NodeOptimization coverage script, along with the
	/// device-answered <i>restriction</i>, which the catalog device claims. Only the device-answered <b>join</b> needs a
	/// fixture: no device a coverage script can reach claims a join (the catalog device does not, and the in-memory
	/// device claims neither restriction nor join), so a SQL device is the only way to reach it. The device-answered
	/// restriction is asserted here beside it all the same, that pairing being the shape an application actually has.
	/// </para>
	/// <para>
	/// <b>No database server is needed and none is contacted.</b> The device's connection class is the recording
	/// connection of the TestFramework.SQLRecorder library, as in DeviceTranslationGoldenTests, and its server name is
	/// deliberately unreachable; both operators compile the expression they are handed and execute nothing.
	/// </para>
	/// </remarks>
	// Not [Parallelizable]: this fixture starts a server, and two engines in one process share the engine's static state
	// (see the note on TestServerInstance).
	[TestFixture]
	public class DeviceSupportedAlgorithmTest : InProcessTestFixture
	{
		private const string DeviceLibraryName = "MSSQLDevice";

		private const string RecorderLibraryName = "TestFramework.SQLRecorder";

		private const string DeviceName = "AlgorithmDevice";

		/// <summary>A server name no machine resolves, so that a device that connected for real would fail rather than reach something.</summary>
		private const string UnreachableServerName = "no.such.server.invalid";

		/// <summary>
		/// AccessPathAlgorithm.DeviceSupportedName, spelled out rather than referenced: it is the answer a D4 script
		/// compares against, so it is part of what these operators promise rather than an engine-internal name.
		/// </summary>
		private const string DeviceSupported = "DeviceSupported";

		/// <summary>The two tables created in the device, which the restriction and the join below are taken over.</summary>
		private const string FirstTableName = "AlgorithmLeft";
		private const string SecondTableName = "AlgorithmRight";

		protected override string[] Libraries => ["Connection", "SQLDevice", DeviceLibraryName, RecorderLibraryName];

		protected override string[] LibrariesToRegister => [DeviceLibraryName, RecorderLibraryName];

		/// <summary>
		/// The fixture's own session, because SetLibrary is session state: the device, its tables and every expression
		/// below have to be compiled with the device's library current, where the base fixture's per-test session has none.
		/// </summary>
		private IServerSession _deviceSession;
		private IServerProcess _deviceProcess;

		[OneTimeSetUp]
		public void CreateTheDevice()
		{
			_deviceSession = Instance.Connect();
			_deviceProcess = _deviceSession.StartProcess(new ProcessInfo(_deviceSession.SessionInfo));

			Execute(String.Format("SetLibrary('{0}');", DeviceLibraryName));
			Execute(CreateDeviceStatement);
			Execute(String.Format("create table {0} in {1} {{ A : Integer, B : Integer, key {{ A }} }};", FirstTableName, DeviceName));
			Execute(String.Format("create table {0} in {1} {{ A : Integer, C : Integer, key {{ A }} }};", SecondTableName, DeviceName));
		}

		[OneTimeTearDown]
		public void ReleaseTheDeviceSession()
		{
			try
			{
				if (_deviceProcess != null)
				{
					_deviceSession.StopProcess(_deviceProcess);
					_deviceProcess = null;
				}
			}
			finally
			{
				if (_deviceSession != null)
				{
					Server.Disconnect(_deviceSession);
					_deviceSession = null;
				}
			}
		}

		/// <summary>A restriction of a stored table, which is the ordinary shape of a query an application writes.</summary>
		[Test]
		public void ARestrictionTheDeviceAnsweredNamesNoEngineAlgorithm()
		{
			Assert.That
			(
				EvaluateString(String.Format("GetRestrictionAlgorithm('{0} where A = 1')", FirstTableName)),
				Is.EqualTo(DeviceSupported),
				"A restriction of a table in a SQL device is pushed into the device, so the engine chooses no restriction algorithm for it; an algorithm name here means the device stopped claiming the restriction and this case no longer asks what it was written to ask."
			);
		}

		/// <summary>The one case no coverage script can reach: a join a device claimed.</summary>
		[Test]
		public void AJoinTheDeviceAnsweredNamesNoEngineAlgorithm()
		{
			Assert.That
			(
				EvaluateString(String.Format("GetJoinAlgorithm('{0} join {1}')", FirstTableName, SecondTableName)),
				Is.EqualTo(DeviceSupported),
				"A join of two tables in one SQL device is pushed into the device, so the engine chooses no join algorithm for it; an algorithm name here means the device stopped claiming the join and this case no longer asks what it was written to ask."
			);
		}

		/// <summary>Runs D4 on the fixture's own process, the one the device's library is current on.</summary>
		private void Execute(string script)
		{
			_deviceProcess.ExecuteScript(script);
		}

		/// <summary>Evaluates a D4 expression returning a String on the fixture's own process.</summary>
		private string EvaluateString(string expression)
		{
			return (string)_deviceProcess.Evaluate(expression, null).AsNative;
		}

		/// <summary>
		/// The device definition: DeviceTranslationGoldenTests' own, recording connection class and all three
		/// connect-on-start settings off, so that a change making the device connect fails against a server name no
		/// machine resolves rather than reaching something real.
		/// </summary>
		private static string CreateDeviceStatement =>
			@"create device " + DeviceName + @"
	reconciliation { mode = { command }, master = device }
	class ""MSSQLDevice.MSSQLDevice""
	attributes
	{
		""ServerName"" = """ + UnreachableServerName + @""",
		""DatabaseName"" = ""DataphorPlanAlgorithms"",
		""ConnectionClass"" = ""SQLRecorder.RecordingConnection"",
		""ShouldDetermineVersion"" = ""False"",
		""ShouldEnsureDatabase"" = ""False"",
		""ShouldEnsureOperators"" = ""False"",
		""UseIntegratedSecurity"" = ""True""
	};";
	}
}
