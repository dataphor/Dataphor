/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;

using NUnit.Framework;

using Schema = Alphora.Dataphor.DAE.Schema;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What is left on a process after a library's registration script raises part way through, and whether that process
	/// can still be stopped. Registration runs inside one transaction; a row inserted into a table that is the referencing
	/// side of a reference leaves a deferred check behind, held in a session check table, and the rollback that undoes the
	/// registration does not clear those checks: the process clears them when it is disposed. A check table's columns carry
	/// the table's own types, so when those are types of the library being registered they are gone by then.
	/// </summary>
	/// <remarks>
	/// The defect this pins: disposing the process raised SchemaException "Object "&lt;library&gt;" not found" from the
	/// check-table cleanup, because the stale-plan recompilation (K49) recompiled the check table's own plan against a
	/// catalog the rollback had already taken the library out of. <c>dataphor library register</c> stops its process in
	/// a finally, so that exception replaced the error the registration script raised and the operator saw only the
	/// misleading one. See bug-a-failed-registration-reports-its-own-library-as-not-found.
	/// Each case has a TestServerInstance of its own because it writes a library folder before the server starts.
	/// </remarks>
	[TestFixture]
	public class FailedRegistrationCleanupTest
	{
		private const string LibraryName = "Probe.FailedRegistration";

		/// <summary>The message the registration script raises, which is the error the caller is owed.</summary>
		private const string RaisedMessage = "registration failed on purpose";

		/// <summary>
		/// A type of the library's own, a referencing table using it, a row on each side of the reference, then a failure.
		/// Each of the first three is needed: with <c>Integer</c> columns, or with no reference, or with no child row, the
		/// process stops cleanly even before the fix.
		/// </summary>
		private static readonly string RegistrationScript =
			"create type ProbeID like String;\r\n" +
			"create table ProbeParent { ID : ProbeID, key { ID } };\r\n" +
			"create table ProbeChild { ID : ProbeID, ParentID : ProbeID, key { ID }, reference ProbeChild_ProbeParent { ParentID } references ProbeParent { ID } };\r\n" +
			"insert row { ProbeID('P') ID } into ProbeParent;\r\n" +
			"insert row { ProbeID('C') ID, ProbeID('P') ParentID } into ProbeChild;\r\n" +
			"raise Error('" + RaisedMessage + "');\r\n";

		[Test]
		public void AProcessWhoseRegistrationFailedStopsWithoutRaising()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AProcessWhoseRegistrationFailedStopsWithoutRaising)))
			{
				WriteLibrary(instance, LibraryName, RegistrationScript);
				instance.Server.Start();

				IServerSession session = instance.Connect();
				try
				{
					IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
					Exception registration = null;
					try
					{
						process.ExecuteScript(String.Format("RegisterLibrary('{0}');", LibraryName));
					}
					catch (Exception exception)
					{
						registration = exception;
					}

					Assert.That(registration, Is.Not.Null, "The registration script raises, so registering the library should have failed.");
					Assert.That(registration.ToString(), Does.Contain(RaisedMessage), "The registration failed with something other than the error its script raised.");

					Assert.DoesNotThrow(() => session.StopProcess(process), "Stopping the process that ran the failed registration raised.");
				}
				finally
				{
					instance.Server.Disconnect(session);
				}

				Assert.That((bool)instance.Evaluate(String.Format("exists (LoadedLibraries where Name = '{0}')", LibraryName)), Is.False, "The failed registration left the library registered.");
			}
		}

		/// <summary>A library folder requiring nothing, whose registration script is <paramref name="registrationScript"/>.</summary>
		private static void WriteLibrary(TestServerInstance instance, string name, string registrationScript)
		{
			string folder = Path.Combine(instance.Directory, TestServerInstance.LibrariesFolderName, name);
			string documents = Path.Combine(folder, "Documents");
			Directory.CreateDirectory(documents);
			Schema.LibraryUtility.SaveToFile(new Schema.Library(name), Path.Combine(folder, name + ".d4l"));
			File.WriteAllText(Path.Combine(documents, "Register.d4"), registrationScript);
		}
	}
}
