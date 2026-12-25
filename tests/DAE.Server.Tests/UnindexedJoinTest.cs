/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Text.RegularExpressions;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What a SQL device is asked for by a left or right join the engine evaluates, where several of the device's rows share
	/// the joined text: one query for each outer row, and, where nothing declared in D4 says the device has an index to
	/// answer them from, no more than a hundred of those and then one read of the whole table.
	/// </summary>
	/// <remarks>
	/// The device's connection class is the recording connection of TestFramework.SQLRecorder, as in
	/// <see cref="DeviceSupportedAlgorithmTest"/>, and every read of a table is answered as empty. So this counts statements,
	/// and <see cref="DeviceSequenceProbe"/> asks real servers whether the rows are right.
	/// </remarks>
	// Not [Parallelizable]: this fixture starts a server, and two engines in one process share the engine's static state
	// (see the note on TestServerInstance).
	[TestFixture]
	public class UnindexedJoinTest : InProcessTestFixture
	{
		private const string DeviceLibraryName = "MSSQLDevice";

		private const string RecorderLibraryName = "TestFramework.SQLRecorder";

		protected override string[] Libraries => ["Connection", "SQLDevice", DeviceLibraryName, RecorderLibraryName];

		protected override string[] LibrariesToRegister => [DeviceLibraryName, RecorderLibraryName];

		[OneTimeSetUp]
		public void CreateTheDevice()
		{
			Instance.ExecuteScript
			(
				String.Format
				(
					@"SetLibrary('{0}');
create device JoinDevice
	reconciliation {{ mode = {{ command }}, master = device }}
	class ""MSSQLDevice.MSSQLDevice""
	attributes
	{{
		""ServerName"" = ""no.such.server.invalid"",
		""DatabaseName"" = ""DataphorUnindexedJoin"",
		""ConnectionClass"" = ""SQLRecorder.RecordingConnection"",
		""ShouldDetermineVersion"" = ""False"",
		""ShouldEnsureDatabase"" = ""False"",
		""ShouldEnsureOperators"" = ""False"",
		""UseIntegratedSecurity"" = ""True""
	}};
create table Outer100 in System.Temp {{ S : String, key {{ S }} }};
create table Outer101 in System.Temp {{ S : String, key {{ S }} }};
create table Outer250 in System.Temp {{ S : String, key {{ S }} }};
for var LIndex : Integer := 1 to 250 do
begin
	if LIndex <= 100 then
		insert row {{ 'S' + LIndex.ToString() S }} into Outer100;
	if LIndex <= 101 then
		insert row {{ 'S' + LIndex.ToString() S }} into Outer101;
	insert row {{ 'S' + LIndex.ToString() S }} into Outer250;
end;
create table Unindexed in JoinDevice {{ S : String, ID : Integer, key {{ ID }} }};
create table IndexedByKey in JoinDevice {{ S : String, ID : Integer, key {{ S, ID }} }};
create table IndexedByOrder in JoinDevice {{ S : String, ID : Integer, key {{ ID }}, order {{ S desc }} }};
create table WithImposedKey in JoinDevice {{ S : String, ID : Integer, key {{ S, ID }} tags {{ Storage.IsImposedKey = 'true' }} }};
create table WithUnreconciledOrder in JoinDevice {{ S : String, ID : Integer, key {{ ID }}, order {{ S }} tags {{ Storage.ShouldReconcile = 'false' }} }};",
					DeviceLibraryName
				)
			);
		}

		[TestCase("Outer100 left join Unindexed", 100, 100, 0)]
		[TestCase("Outer101 left join Unindexed", 101, 100, 1)]
		[TestCase("Outer250 left join Unindexed", 250, 100, 1)]
		[TestCase("Unindexed right join Outer250", 250, 100, 1)]
		[TestCase("Outer250 left join IndexedByKey", 250, 250, 0)]
		[TestCase("Outer250 left join IndexedByOrder", 250, 250, 0)]
		[TestCase("Outer250 left join WithImposedKey", 250, 100, 1)]
		[TestCase("Outer250 left join WithUnreconciledOrder", 250, 100, 1)]
		public void AJoinAsksForEachKeyUntilReadingTheWholeTableIsCheaper(string join, int rows, int searches, int wholeReads)
		{
			ExecuteScript(String.Format("SetLibrary('{0}'); SQLRecorderClear(); SQLRecorderArmEmptyCursor('from', 'S');", DeviceLibraryName));

			Assert.That(Process.Evaluate(String.Format("Count({0})", join), null).AsNative, Is.EqualTo(rows), "The outer rows come back whether or not anything matches them.");

			string recorded = (string)Process.Evaluate("SQLRecorderStatements()", null).AsNative;
			int reads = Regex.Matches(recorded, "^OPEN ", RegexOptions.Multiline).Count;
			int restrictedReads = Regex.Matches(recorded, @"^\s*where \(""T1""\.""S"" = @P1\)", RegexOptions.Multiline).Count;
			Assert.That((restrictedReads, reads - restrictedReads), Is.EqualTo((searches, wholeReads)), "The queries for one key and the reads of the whole table. The last statement was: " + recorded.Substring(recorded.LastIndexOf("OPEN ", StringComparison.Ordinal)));
		}
	}
}
