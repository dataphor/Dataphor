/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What the names in a stored object's text mean when the engine compiles that text again: what they meant in the object's own
	/// library, whatever library the caller is working in and whatever session objects the caller has.
	/// </summary>
	/// <remarks>
	/// Two libraries each have an operator PName that answers the library's name, and PHigh requires PLow. An operator of one that
	/// calls PName, compiled again for a caller working in the other, used to call the caller's PName, or to be refused because PLow
	/// does not require PHigh. The restarts have servers of their own.
	/// </remarks>
	[TestFixture]
	public class StoredObjectNamesTest : InProcessTestFixture
	{
		private const string CreateLibraries =
			"CreateLibrary(LibraryDescriptor('PLow', VersionNumber(1, 0, 0), \"\", list(FileReference){}, list(LibraryReference){})); RegisterLibrary('PLow');\r\n" +
			"CreateLibrary(LibraryDescriptor('PHigh', VersionNumber(1, 0, 0), \"\", list(FileReference){}, { LibraryReference('PLow', VersionNumber(1, 0, 0)) })); RegisterLibrary('PHigh');\r\n" +
			"SetLibrary('PLow'); create operator PName() : String begin result := 'PLow'; end;\r\n" +
			"SetLibrary('PHigh'); create operator PName() : String begin result := 'PHigh'; end;\r\n";

		private const string OneRow = "(V from table { row { 1 V } })";

		[OneTimeSetUp]
		public void CreateTheLibraries()
		{
			Instance.ExecuteScript(CreateLibraries);
		}

		[TestCase("PHigh", "PLow")]
		[TestCase("PLow", "PHigh")]
		public void ARightsChangeLeavesAnOperatorCallingItsOwnLibrary(string library, string callerLibrary)
		{
			ExecuteScript
			(
				$"SetLibrary('{library}');\r\n" +
				$"create operator CallsFrom{library}() : String begin result := PName(); end;\r\n" +
				$"create aggregate operator AggregateFrom{library}(AValue : Integer) : String\r\n" +
				"initialization begin result := ''; end aggregation begin result := PName(); end finalization begin end;\r\n"
			);

			ExecuteScript($"GrantRightToUser('System.CreateTable', 'Admin'); SetLibrary('{callerLibrary}');");

			// The comment makes these new expressions, so that they are compiled now instead of being answered by a cached plan.
			Assert.That(Evaluate($"/* from {callerLibrary} */ .{library}.CallsFrom{library}()"), Is.EqualTo(library));
			Assert.That(Evaluate($"/* from {callerLibrary} */ .{library}.AggregateFrom{library}{OneRow}"), Is.EqualTo(library));
		}

		[Test]
		public void AnAlterFromAnotherLibraryBindsTheBodyInTheOperatorsOwn()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AnAlterFromAnotherLibraryBindsTheBodyInTheOperatorsOwn)))
			{
				instance.Server.Start();
				instance.ExecuteScript(CreateLibraries);
				instance.ExecuteScript
				(
					"SetLibrary('PLow'); create operator AlteredInPLow() : String begin result := ''; end;\r\n" +
					"SetLibrary('PHigh'); create operator AlteredInPHigh() : String begin result := ''; end;\r\n" +
					"alter operator .PLow.AlteredInPLow() begin result := PName(); end;\r\n" +
					"SetLibrary('PLow'); alter operator .PHigh.AlteredInPHigh() begin result := PName(); end;\r\n"
				);
				Assert.That(instance.Evaluate(".PLow.AlteredInPLow()"), Is.EqualTo("PLow"));
				Assert.That(instance.Evaluate(".PHigh.AlteredInPHigh()"), Is.EqualTo("PHigh"));

				instance.Server.Stop();
				instance.Server.Start();

				Assert.That(instance.Evaluate(".PLow.AlteredInPLow()"), Is.EqualTo("PLow"), "after a restart");
				Assert.That(instance.Evaluate(".PHigh.AlteredInPHigh()"), Is.EqualTo("PHigh"), "after a restart");
			}
		}

		[Test]
		public void AStoredOperatorIsCompiledAgainWithTheStoredTable()
		{
			ExecuteScript
			(
				"create table Hidden { ID : Integer, key { ID } };\r\n" +
				"insert table { row { 1 ID } } into Hidden;\r\n" +
				"create operator CountsHidden() : Integer begin result := Count(Hidden); end;\r\n" +
				"create session table Hidden { ID : Integer, key { ID } };\r\n" +
				"GrantRightToUser('System.CreateTable', 'Admin');\r\n"
			);
			Assert.That(Evaluate("CountsHidden()"), Is.EqualTo(1), "after a rights change");

			ExecuteScript("alter operator CountsHidden() begin result := Count(Hidden) + 10; end;");
			Assert.That(Evaluate("CountsHidden()"), Is.EqualTo(11), "after an alter");
		}

		/// <summary>The other half of the rule: a session operator belongs to the session, so it goes on using what the session has.</summary>
		[Test]
		public void ASessionOperatorIsCompiledAgainWithTheSessionsTable()
		{
			ExecuteScript
			(
				"create session table OnlyInSession { ID : Integer, key { ID } };\r\n" +
				"insert table { row { 1 ID } } into OnlyInSession;\r\n" +
				"create session operator CountsSession() : Integer begin result := Count(OnlyInSession); end;\r\n" +
				"GrantRightToUser('System.CreateTable', 'Admin');\r\n"
			);
			Assert.That(Evaluate("CountsSession()"), Is.EqualTo(1), "after a rights change");

			ExecuteScript("alter operator CountsSession() begin result := Count(OnlyInSession) + 10; end;");
			Assert.That(Evaluate("CountsSession()"), Is.EqualTo(11), "after an alter");
		}

		[Test]
		public void AStoredOperatorIsLoadedWithTheStoredTable()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AStoredOperatorIsLoadedWithTheStoredTable)))
			{
				instance.Server.Start();
				instance.ExecuteScript
				(
					"create table Hidden { ID : Integer, key { ID } };\r\n" +
					"create operator CountsHidden() : Integer begin result := Count(Hidden); end;\r\n"
				);

				instance.Server.Stop();
				instance.Server.Start();

				// The stored table is in memory and so is empty again.
				instance.ExecuteScript
				(
					"create session table Hidden { ID : Integer, key { ID } };\r\n" +
					"insert table { row { 1 ID }, row { 2 ID } } into Hidden;\r\n" +
					"if CountsHidden() <> 0 then raise Error('The operator counted ' + CountsHidden().ToString() + ' rows.');\r\n"
				);
			}
		}

		/// <summary>
		/// The stored table has rows, because an application transaction copies them in through statements of its own, and so does
		/// the commit. The update is there because its commit also looks for the row it changes, in a select of its own.
		/// </summary>
		[Test]
		public void AnApplicationTransactionChangesTheStoredTable()
		{
			ExecuteScript
			(
				"create table Changed { ID : Integer, key { ID } };\r\n" +
				"insert table { row { 10 ID }, row { 11 ID }, row { 12 ID } } into Changed;\r\n" +
				"create operator AddsToChanged() : Integer begin insert row { 5 ID } into Changed; update Changed set { ID := 13 } where ID = 12; result := Count(Changed); end;\r\n" +
				"create session table Changed { ID : Integer, key { ID } };\r\n" +
				"insert table { row { 1 ID }, row { 2 ID } } into Changed;\r\n"
			);

			InApplicationTransaction("begin var LCount := AddsToChanged(); if LCount <> 4 then raise Error('The operator counted ' + LCount.ToString() + ' rows.'); end;");

			Assert.That(Evaluate("Count(Changed)"), Is.EqualTo(2), "the session table");
			Assert.That(Instance.Evaluate("Count(Changed)"), Is.EqualTo(4), "the stored table");
			Assert.That(Instance.Evaluate("Max(ID from Changed)"), Is.EqualTo(13), "the row the operator updated");
		}

		/// <summary>The application transaction works on a copy of the table, which has the table's own default and event handler.</summary>
		[Test]
		public void AnApplicationTransactionCopyOfATableUsesStoredOperators()
		{
			ExecuteScript
			(
				"create table Log { Who : String, key { Who } };\r\n" +
				"create table Source { Who : String, key { } };\r\n" +
				"insert row { 'stored default' Who } into Source;\r\n" +
				"create operator DefaultWho() : String begin result := Source[].Who; end;\r\n" +
				"create table Copied { ID : Integer, Who : String { default DefaultWho() }, key { ID } };\r\n" +
				"create operator CopiedInsert(var ARow : typeof(Copied[]), var AValid : Boolean) begin insert row { 'stored handler' Who } into Log; end;\r\n" +
				"attach operator CopiedInsert to Copied on { before insert };\r\n" +
				"create session operator DefaultWho() : String begin result := 'session default'; end;\r\n" +
				"create session operator CopiedInsert(var ARow : typeof(Copied[]), var AValid : Boolean) begin insert row { 'session handler' Who } into Log; end;\r\n"
			);

			InApplicationTransaction("insert table { row { 1 ID } } into Copied;");

			Assert.That(Evaluate("Copied[1].Who"), Is.EqualTo("stored default"));
			Assert.That(Evaluate("Log[].Who"), Is.EqualTo("stored handler"));
		}

		[Test]
		public void ASessionOperatorCanChangeDataInAnApplicationTransaction()
		{
			ExecuteScript
			(
				"create table ChangedBySession { ID : Integer, key { ID } };\r\n" +
				"create session operator AddsForSession() begin insert row { 5 ID } into ChangedBySession; end;\r\n"
			);

			InApplicationTransaction("AddsForSession();");

			Assert.That(Evaluate("Count(ChangedBySession)"), Is.EqualTo(1));
		}

		private void InApplicationTransaction(string script)
		{
			Guid id = Process.BeginApplicationTransaction(true, false);
			ExecuteScript(script);
			Process.LeaveApplicationTransaction();
			Process.CommitApplicationTransaction(id);
		}

		private object Evaluate(string expression)
		{
			return ((ServerProcess)Process).Evaluate(expression, null).AsNative;
		}
	}
}
