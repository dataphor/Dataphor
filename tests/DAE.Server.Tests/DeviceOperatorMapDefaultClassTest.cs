/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	using D4 = Alphora.Dataphor.DAE.Language.D4;

	/// <summary>
	/// What building an operator map leaves behind in the statement that asked for it. A storage device maps a D4 operator onto
	/// something its back-end database understands, and the mapping may name the .NET class that does the work or leave it out and
	/// let the device supply its default - which is how the SQL devices' own maps are written. The compiler used to fill that
	/// default into the statement's own map definition, so the next compilation of the same statement read it as the caller's own.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The consequence was a right check: a map whose class the device defaulted deliberately skips the check for
	/// System.HostImplementation, and once the default sat in the statement the next compilation demanded it. So an alter device
	/// creating such a map succeeded the first time and could be refused the next, for a user who may alter the device but may not
	/// host an implementation. Reaching that refusal needs a second user with the device's Alter right and without
	/// System.HostImplementation, which is a great deal of setup for a fact the assertion below settles: what is asserted here is
	/// the defect itself, that the executed statement still has no class definition in it.
	/// </para>
	/// <para>
	/// <b>No database server is needed and none is contacted.</b> Only a SQL device answers
	/// GetDefaultOperatorClassDefinition with anything, and only for a map carrying a Storage.TranslationString tag, so the device
	/// here is a SQL Server device - with the recording connection class and all three connect-on-start settings off, as
	/// DeviceTranslationGoldenTests and DeviceColumnTypeMappingTests create theirs, and a server name no machine resolves so that a
	/// device that connected for real would fail rather than reach something.
	/// </para>
	/// <para>
	/// DeviceClassAttributeRerunTest is the same question for the class attributes of an object whose statement does name a class,
	/// and CreateStatementTagRerunTest for the tags a create statement is written with.
	/// </para>
	/// </remarks>
	// Not [Parallelizable]: this fixture starts a server, and two engines in one process share the engine's static state
	// (see the note on TestServerInstance).
	[TestFixture]
	public class DeviceOperatorMapDefaultClassTest : InProcessTestFixture
	{
		private const string DeviceLibraryName = "MSSQLDevice";

		/// <summary>The test library whose connection class records instead of connecting.</summary>
		private const string RecorderLibraryName = "TestFramework.SQLRecorder";

		private const string DeviceName = "DefaultOperatorClassDevice";

		/// <summary>A server name no machine resolves, so that a device that connected for real would fail rather than reach something.</summary>
		private const string UnreachableServerName = "no.such.server.invalid";

		/// <summary>The D4 operator the map below maps; one of this fixture's own, because the device library's own maps are already registered.</summary>
		private const string OperatorName = "TranslatedOperator";

		protected override string[] Libraries => ["Connection", "SQLDevice", DeviceLibraryName, RecorderLibraryName];

		protected override string[] LibrariesToRegister => [DeviceLibraryName, RecorderLibraryName];

		/// <summary>
		/// The session and process the device, the operator and the map are made on: a device's name is qualified with the current
		/// library, and the D4 class the definition names does not exist until that library is registered.
		/// </summary>
		private IServerSession _deviceSession;
		private IServerProcess _deviceProcess;

		[OneTimeSetUp]
		public void CreateTheDeviceAndTheOperator()
		{
			_deviceSession = Server.Connect(new SessionInfo("Admin", String.Empty, DeviceLibraryName));
			_deviceProcess = _deviceSession.StartProcess(new ProcessInfo(_deviceSession.SessionInfo));
			_deviceProcess.ExecuteScript(CreateDeviceStatement);
			_deviceProcess.ExecuteScript
			(
				"create operator " + OperatorName + "(AValue : Integer) : Integer begin result := AValue; end;"
			);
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

		/// <summary>The translation goldens' own definition: the recording connection class and every connect-on-start setting off.</summary>
		private static string CreateDeviceStatement =>
			@"create device " + DeviceName + @"
	reconciliation { mode = { command }, master = device }
	class ""MSSQLDevice.MSSQLDevice""
	attributes
	{
		""ServerName"" = """ + UnreachableServerName + @""",
		""DatabaseName"" = ""DataphorDefaultOperatorClass"",
		""ConnectionClass"" = ""SQLRecorder.RecordingConnection"",
		""ShouldDetermineVersion"" = ""False"",
		""ShouldEnsureDatabase"" = ""False"",
		""ShouldEnsureOperators"" = ""False"",
		""UseIntegratedSecurity"" = ""True""
	};";

		/// <summary>
		/// A prepared alter device whose operator map has no class clause, executed once: the map in the statement the plan holds
		/// still has no class definition, and the map the device got has the device's default.
		/// </summary>
		[Test]
		public void TestAnExecutedOperatorMapLeavesNoClassDefinitionInItsStatement()
		{
			IServerStatementPlan plan =
				_deviceProcess.PrepareStatement
				(
					"alter device " + DeviceName + " { create operator " + OperatorName
						+ @"(System.Integer) static tags { Storage.TranslationString = ""Convert(Integer, {0})"" } };",
					null
				);
			try
			{
				plan.Execute(null);

				D4.AlterDeviceStatement statement = (D4.AlterDeviceStatement)((ServerStatementPlan)plan).SourceStatement;
				Assert.That
				(
					statement.CreateDeviceOperatorMaps[0].ClassDefinition,
					Is.Null,
					"executing the statement wrote the device's default class into the statement's own operator map"
				);
			}
			finally
			{
				_deviceProcess.UnprepareStatement(plan);
			}

			// The map the device actually got, so that the assertion above cannot pass by the default never having been applied at all.
			Assert.That(TheOperatorMap().ClassDefinition.ClassName, Is.EqualTo("SQLDevice.SQLUserOperator"));
		}

		/// <summary>The map the device holds for this fixture's operator, as the running server's catalog holds it.</summary>
		/// <remarks>
		/// Found by the operator it maps rather than by name: a map's own name is generated from the device name, the operator name
		/// and the new object's ID, so nothing outside the engine can spell it.
		/// </remarks>
		private Schema.DeviceOperator TheOperatorMap()
		{
			foreach (Schema.Object objectValue in Instance.Server.Catalog)
				if
				(
					(objectValue is Schema.DeviceOperator deviceOperator)
						&& (Schema.Object.Unqualify(deviceOperator.Operator.OperatorName) == OperatorName)
				)
					return deviceOperator;
			Assert.Fail("the operator map is not in the catalog.");
			return null;
		}
	}
}
