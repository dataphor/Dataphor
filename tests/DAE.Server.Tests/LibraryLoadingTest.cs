/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// Each arm here registers one library out of the runtime layout and asserts what its own title claims: the library's
	/// files are where the layout puts them, and whatever that arm says the library does not need - a driver manager, a
	/// database server, another library - is not there. The layout copy holds the folders of all five libraries named below,
	/// one fixture serving every arm, so an arm resting on a library's absence rests on its being absent from that list.
	/// </summary>
	/// <remarks>
	/// The two LibraryLoadingProbe arms exercise <c>LibraryAssemblyResolver</c>: a library's private managed package and
	/// private native dll both live flat in the library's folder, and the resolver finds them when its assembly asks for
	/// them. See port-library-loading. LibraryLoadingProbe's folder in the layout holds Newtonsoft.Json.Bson.dll (a
	/// managed package not present in the host's bin) and Microsoft.Data.SqlClient.SNI.dll (a native dll flattened for the
	/// Windows runtime). The probe's two operators trip the two resolver hooks: ProbeManagedResolver references a Bson type
	/// (whose assembly must be found by the managed hook on the library folder), and ProbeNativeResolver loads the SNI dll
	/// through its own assembly's load context, which goes through the unmanaged hook.
	///
	/// The Connection arm is a regression guard: that library's own private managed packages - two of them today - have been
	/// copied flat into its folder since <c>build-runtime-layout</c>, and registering it must still work once the resolver is
	/// installed. How many there are follows the .NET release the build ships (DataphorDotnetVersion in
	/// Directory.Build.targets): a package whose assembly the runtime supersedes is not placed at all.
	///
	/// The ODBCConnection arm is the same guard for the library device-connection-cleanup brought back into the build: its
	/// folder holds one private managed package, System.Data.Odbc, and registering the library must not need an ODBC driver
	/// manager on the machine - the connection class is constructed only when a device names it as its ConnectionClass.
	///
	/// The PGSQLConnection arm is that guard again for the library device-pgsql-connection-port brought back: its folder
	/// holds one private managed package, the Npgsql driver, and its .d4l lists Npgsql.dll, so registering the library must
	/// need no PostgreSQL server, the driver connecting only when a device or a catalog store asks it to.
	///
	/// Only the two LibraryLoadingProbe arms still show *where* a private package was loaded from. The three private-package arms do
	/// not, because this project now has each of those assemblies in its own folder: the PostgreSQL catalog store brought the
	/// Npgsql library in (store-pgsql-port; the note in that case says what it cost), and the reference this project makes to
	/// the ODBC library for ODBCParameterTest (bug-odbc-money-parameter-precision) brings System.Data.Odbc.dll with it and,
	/// through that library's own reference, the Connection library and its OLE DB package. What each arm still establishes
	/// is its own title: the library registers out of the layout, with its files where the layout puts them and no driver
	/// manager or database server in reach.
	///
	/// The System.Internet arm is the reproduction of bug-system-internet-registration-needs-frontend: that library's
	/// registration script used to end by calling the Frontend library's ExecuteScript operator, which its descriptor does
	/// not declare, so whether it registered depended on what else the server happened to have registered first. Frontend
	/// is deliberately absent from the list below, so this fixture's server cannot resolve that operator at all.
	/// </remarks>
	[TestFixture]
	public class LibraryLoadingTest : InProcessTestFixture
	{
		protected override string[] Libraries => new[] { "LibraryLoadingProbe", "Connection", "ODBCConnection", "PGSQLConnection", "System.Internet" };

		protected override string[] LibrariesToRegister => new[] { "LibraryLoadingProbe" };

		[Test]
		public void ManagedPrivatePackageResolvesFromLibraryFolder()
		{
			object result = Instance.Evaluate("ProbeManagedResolver()");
			Assert.That(result, Is.EqualTo("Newtonsoft.Json.Bson"));
		}

		[Test]
		public void NativePrivateDependencyResolvesFromLibraryFolder()
		{
			object result = Instance.Evaluate("ProbeNativeResolver()");
			Assert.That(result, Is.EqualTo("Microsoft.Data.SqlClient.SNI"));
		}

		[Test]
		public void ConnectionLibraryStillRegistersWithFlatPrivatePackages()
		{
			Assert.DoesNotThrow(() => Instance.ExecuteScript("EnsureLibraryRegistered('Connection');"));
		}

		[Test]
		public void ODBCConnectionLibraryRegistersWithoutADriverManager()
		{
			Assert.DoesNotThrow(() => Instance.ExecuteScript("EnsureLibraryRegistered('ODBCConnection');"));
		}

		[Test]
		public void InternetLibraryRegistersWithoutTheFrontendLibrary()
		{
			Assert.DoesNotThrow(() => Instance.ExecuteScript("EnsureLibraryRegistered('System.Internet');"));
		}

		[Test]
		public void PGSQLConnectionLibraryRegistersWithoutAPostgreSQLServer()
		{
			Assert.DoesNotThrow(() => Instance.ExecuteScript("EnsureLibraryRegistered('PGSQLConnection');"));

			// NOTE: this arm used to go on to assert that an Npgsql assembly was in the process's loaded set, on the ground
			// that nothing else in this process referenced the driver, so the only thing that could have loaded it was the
			// .d4l entry for Npgsql.dll. That ground is gone since store-pgsql-port: this project references the PostgreSQL
			// catalog store, whose connection classes are this library's, so Npgsql.dll is in this assembly's own folder and
			// another fixture may already have loaded it from there - which would have made the assertion pass without
			// registering anything. It was removed rather than weakened, because an assertion that cannot fail is worse than
			// its absence. What this arm still establishes is its own title: the library registers, with the driver's files
			// where the layout puts them and no PostgreSQL server in reach. The resolver finding a library's private package
			// in the library folder is what the LibraryLoadingProbe arms above prove, and they prove it properly: the probe's
			// Newtonsoft.Json.Bson.dll and Microsoft.Data.SqlClient.SNI.dll are in no other folder this process can load from.
		}
	}
}
