/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using Alphora.Dataphor.DAE.Server;

namespace Alphora.Dataphor.TestFixtures
{
	/// <summary>What a test server instance's temporary root is laid out as, and the catalog store every one of them uses.</summary>
	/// <remarks>
	/// One place for the four, because three classes build a configuration over the same shape: the in-process server of
	/// tests/DAE.Server.Tests' TestServerInstance, <see cref="HostedInstance"/> and <see cref="OutOfProcessInstance"/>.
	/// TestServerInstance's four constants of the same names are kept as forwarders, so that a fixture naming them
	/// through that class still compiles.
	/// </remarks>
	public static class TestInstanceLayout
	{
		public const string LibrariesFolderName = "Libraries";
		public const string InstanceFolderName = "Instance";
		public const string CatalogStoreClassName = Server.DefaultCatalogStoreClassName;
		// No connection options: the SQLite store applies write-ahead logging and its busy timeout itself, so the suite runs on
		// the options a fresh instance gets.
		public const string CatalogStoreConnectionString = @"Data Source=%CatalogPath%\DAECatalog";
	}
}
