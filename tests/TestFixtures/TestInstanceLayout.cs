/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using Alphora.Dataphor.DAE.Server;

namespace Alphora.Dataphor.TestFixtures
{
	/// <summary>What a test server instance's temporary root is laid out as, and the catalog store every one of them uses.</summary>
	/// <remarks>
	/// One place for them, because four classes build a configuration over the same shape: the in-process server of
	/// tests/DAE.Server.Tests' TestServerInstance, <see cref="HostedInstance"/>, <see cref="OutOfProcessInstance"/> and
	/// <see cref="ShippedHostInstance"/>. TestServerInstance's four constants of the same names are kept as forwarders,
	/// so that a fixture naming them through that class still compiles.
	/// </remarks>
	public static class TestInstanceLayout
	{
		public const string LibrariesFolderName = "Libraries";
		public const string InstanceFolderName = "Instance";
		public const string CatalogStoreClassName = Server.DefaultCatalogStoreClassName;

		/// <summary>The catalog store's file, in the Catalog folder of the instance's own directory.</summary>
		/// <remarks>
		/// No extension, which is what a test instance's catalog file has had since the suite began - a configuration
		/// naming no connection string at all gets DAECatalog.sqlite instead (Server.GetCatalogStoreDatabaseFileName).
		/// Named here, and composed into the connection string below rather than spelled twice, because a case that
		/// reads the folder to find out how the store was closed needs the file's name.
		/// </remarks>
		public const string CatalogStoreFileName = Server.DefaultCatalogDatabaseName;

		// No connection options: the SQLite store applies write-ahead logging and its busy timeout itself, so the suite runs on
		// the options a fresh instance gets.
		public const string CatalogStoreConnectionString = @"Data Source=%CatalogPath%\" + CatalogStoreFileName;
	}
}
