/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.Loader;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// The engine, server and D4 library assemblies carry their error message tables, the D4 scripts an engine runs at
	/// startup and the SQL that creates a catalog store as embedded resources, and the code that reads them spells the
	/// resource name out. This is the record of what those names are.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A manifest resource name is a compatibility surface here, and nothing in a build checks one: a
	/// <c>GetManifestResourceStream</c> whose name does not match answers null rather than failing, and
	/// <c>ResourceManager</c> answers a placeholder. So a renamed message table leaves every error raised by that
	/// assembly carrying the placeholder instead of its text, the first time that error is raised; a renamed
	/// <c>Alphora.Dataphor.DAE.Schema.SystemCatalog.d4</c>, <c>...Schema.DataTypes.d4</c> or <c>...Debug.Debug.d4</c>
	/// breaks starting an engine, and a renamed <c>Alphora.Dataphor.DAE.SystemStoreCatalog.sql</c> breaks creating a
	/// SQLite catalog store. The build keeps the legacy names with
	/// <c>EmbeddedResourceUseDependentUponConvention=false</c> in <c>Directory.Build.props</c>, whose comment there says
	/// why - the SDK's own convention renames resources that this code looks up by name. These two cases are what makes
	/// a change to that setting, or to a project's <c>EmbeddedResource</c> items, a failure here instead of a silent one.
	/// </para>
	/// <para>
	/// Ported by <c>test-engine-resource-names</c> out of <c>tools/net-spike/EngineCheck</c>, the throwaway harness that
	/// carried this check while the projects were being converted and which <c>hygiene-remove-net-spike</c> deletes. The
	/// rest of what that harness did is covered elsewhere and was deliberately not ported: starting an engine and
	/// evaluating D4 is what this project's in-process fixtures do throughout, and its check that a parser error resolves
	/// its message rather than a placeholder is covered more thoroughly by the <c>Exceptions</c> coverage script, whose
	/// <c>TestExceptions</c> operator walks every code of every exception class.
	/// </para>
	/// <para>
	/// NOTE: eight assemblies this repository builds carry embedded resources and are covered by neither this fixture nor
	/// the four in <c>tests/UI.Tests</c> that record the Windows assemblies (<c>ControlResourceTest</c>,
	/// <c>DataphoriaResourceTest</c>, <c>FrontendClientResourceTest</c>, <c>WindowsClientResourceTest</c>): the data
	/// access client and its ADO.NET provider, the host library, the MSSQL and PGSQL catalog stores - which embed
	/// <c>SystemStoreCatalog.sql</c> under the same name the SQLite store does, and read it the same way - the PGSQL
	/// device, the WPF control library and the service configuration utility. Measured 2026-12-01 by reading the manifest
	/// resource names off every assembly in the runtime layout and subtracting these five fixtures' assemblies. A
	/// resource renamed in one of those eight fails nothing. They are out of scope here because there is no legacy record
	/// of their expected names to assert against, and a table taken from today's build would be a snapshot of the current
	/// build dressed up as a compatibility claim; <c>debt-uncovered-assembly-resource-names</c> carries that decision.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class EngineResourceTest
	{
		/// <summary>
		/// Computed from the legacy naming rules - root namespace + folder + file name, where a <c>.resx</c> with
		/// <c>DependentUpon</c> metadata takes the name of the first class in the <c>.cs</c> file it names - and verified
		/// against the legacy build while the projects were being converted. Eight of the seventeen are expected to carry
		/// no embedded resource at all, which is as much a claim as a list and is asserted the same way.
		/// </summary>
		private static readonly Dictionary<string, string[]> _expectedManifestResourceNames =
			new Dictionary<string, string[]>(StringComparer.Ordinal)
			{
				{
					"Alphora.Dataphor",
					new[]
					{
						"Alphora.Dataphor.Disposable.resources",
						"Alphora.Dataphor.BaseException.resources",
						"Alphora.Dataphor.BOP.BOPException.resources"
					}
				},
				{ "Alphora.Dataphor.Windows", new string[0] },
				{
					"Alphora.Dataphor.DAE",
					new[]
					{
						"Compiling.CompilerException", "Connection.ConnectionException",
						"Device.ApplicationTransaction.ApplicationTransactionException", "Device.Catalog.CatalogException",
						"Device.Memory.MemoryDeviceException", "Device.DeviceException", "Language.LanguageException",
						"Language.LexerException", "Language.ParserException", "Language.SyntaxException",
						"Runtime.Data.IndexException", "Runtime.Data.ScanException", "Runtime.RuntimeException",
						"Schema.SchemaException", "Server.ServerException", "Store.StoreException", "Streams.ConveyorException",
						"Streams.StreamsException", "Strings"
					}
						.Select(name => "Alphora.Dataphor.DAE." + name + ".resources")
						.Concat(new[]
						{
							// Read by name when an engine starts.
							"Alphora.Dataphor.DAE.Schema.DataTypes.d4",
							"Alphora.Dataphor.DAE.Schema.SystemCatalog.d4",
							"Alphora.Dataphor.DAE.Debug.Debug.d4"
						})
						.ToArray()
				},
				{ "AlphoraDataphorCommon", new string[0] },
				{ "Alphora.Dataphor.DAE.NativeCLI", new string[0] },
				{ "AlphoraDataphorClient", new string[0] },
				{ "AlphoraDataphorServer", new string[0] },
				// Read by name when a SQLite catalog store is created.
				{ "Alphora.Dataphor.DAE.SQLite", new[] { "Alphora.Dataphor.DAE.SystemStoreCatalog.sql" } },
				{ "Alphora.Dataphor.DAE.Connection", new string[0] },
				// Empty root namespace: MSSQLDevice.cs loads both scripts by these bare names. The modernization plan calls
				// this out as one of the two cases the conversion tooling got wrong, so it is the entry most likely to be
				// re-broken.
				{ "AlphoraMSSQLDevice", new[] { "SystemCatalog.d4", "SystemCatalog.sql" } },
				{ "Alphora.Dataphor.DAE.Device.Simple", new[] { "Alphora.Dataphor.DAE.Device.Simple.SimpleDeviceException.resources" } },
				{
					"Alphora.Dataphor.Frontend.Server",
					new[]
					{
						"Alphora.Dataphor.Frontend.Server.Device.FrontendDeviceException.resources",
						"Alphora.Dataphor.Frontend.Server.ServerException.resources",
						"Alphora.Dataphor.Frontend.Server.Strings.resources"
					}
				},
				{ "Alphora.Dataphor.DAE.Device.SQL", new[] { "Alphora.Dataphor.DAE.Device.SQL.SQLException.resources" } },
				{ "System.Platform", new[] { "Alphora.Dataphor.Libraries.System.Platform.Strings.resources" } },
				{ "System.Internet", new string[0] },
				{ "System.Integration", new[] { "Alphora.Dataphor.Libraries.System.Integration.Strings.resources" } },
				{ "Alphora.Dataphor.DAE.Diagnostics", new string[0] }
			};

		/// <summary>
		/// The eight of the seventeen that this test process already runs on, whose names are read off the loaded image
		/// through the same reflection the product uses. Worked out from
		/// <c>tests/DAE.Server.Tests/DAE.Server.Tests.csproj</c>: the engine, the server, the two protocol assemblies and
		/// the SQLite store are referenced outright; <c>Alphora.Dataphor</c> arrives with the engine and
		/// <c>Alphora.Dataphor.Windows</c> with the server, the data access client and the protocol client.
		/// </summary>
		/// <remarks>
		/// The other nine are the D4 library assemblies, which no test project references and which are reachable only as
		/// files in the runtime layout - see <see cref="LibraryAssemblyPath"/>. The split is recorded here rather than
		/// probed so that a later edit cannot quietly move an assembly from one route to the other, which would matter:
		/// the same assembly reached both ways is two loaded images.
		/// </remarks>
		private static readonly string[] _inThisTestProcess =
		{
			"Alphora.Dataphor",
			"Alphora.Dataphor.Windows",
			"Alphora.Dataphor.DAE",
			"AlphoraDataphorCommon",
			"Alphora.Dataphor.DAE.NativeCLI",
			"AlphoraDataphorClient",
			"AlphoraDataphorServer",
			"Alphora.Dataphor.DAE.SQLite"
		};

		/// <summary>
		/// Where the nine library assemblies are loaded, so that nothing else in this test process sees them.
		/// </summary>
		/// <remarks>
		/// A library assembly is loaded by a running server out of the library folder that server copied for itself
		/// (<c>LibraryUtility.RegisterLibraryAssemblies</c> calls <c>Assembly.LoadFrom</c> on it), and fixtures here
		/// register <c>System.Platform</c>, <c>Frontend</c>, <c>SimpleDevice</c> and <c>TestFramework.Coverage.Base</c>
		/// that way. Loading the layout's copy into the default context would shadow those copies for whichever fixtures
		/// ran after this one, because <c>LoadFrom</c> answers with the image already loaded under that identity. A
		/// context of its own keeps this fixture out of that path; returning null from <see cref="Load"/> sends every
		/// dependency to the default context, where the engine assemblies this process runs on already are.
		/// </remarks>
		private sealed class LayoutLibraryContext : AssemblyLoadContext
		{
			public LayoutLibraryContext()
				: base("DataphorLayoutLibraries")
			{
			}

			protected override Assembly Load(AssemblyName assemblyName)
			{
				return null;
			}
		}

		private static readonly LayoutLibraryContext _layoutLibraries = new LayoutLibraryContext();

		/// <summary>The library assembly <paramref name="assemblyName"/> in the runtime layout, loaded out of the way of the rest of the process.</summary>
		private static Assembly LayoutLibrary(string assemblyName)
		{
			// LoadFromAssemblyPath answers with the image this context has already loaded from the same file.
			return _layoutLibraries.LoadFromAssemblyPath(LibraryAssemblyPath(assemblyName));
		}

		/// <summary>The file holding library assembly <paramref name="assemblyName"/> in the runtime layout's Libraries folder.</summary>
		/// <remarks>
		/// Searched rather than spelled, because a library folder is named after the D4 library and two of the nine do not
		/// match their assembly: MSSQLDevice carries AlphoraMSSQLDevice.dll, and TestFramework.Coverage.Base carries
		/// Alphora.Dataphor.DAE.Diagnostics.dll. One table is better than two that can disagree.
		/// </remarks>
		private static string LibraryAssemblyPath(string assemblyName)
		{
			string librariesDirectory = TestEnvironment.LibrariesDirectory;
			string[] found = Directory.GetFiles(librariesDirectory, assemblyName + ".dll", SearchOption.AllDirectories);
			if (found.Length != 1)
				throw new InvalidOperationException(String.Format("The runtime layout holds {0} files named \"{1}.dll\" under \"{2}\"; this fixture reads the library assemblies by path and expects exactly one.", found.Length, assemblyName, librariesDirectory));
			return found[0];
		}

		/// <summary>Which of the two routes <paramref name="assemblyName"/> is read by, and where - for a failure message.</summary>
		private static string Route(string assemblyName)
		{
			return
				Array.IndexOf(_inThisTestProcess, assemblyName) >= 0
					? "Assembly.Load, from this test process's own folder"
					: "by path, from the runtime layout under " + TestEnvironment.LibrariesDirectory;
		}

		private static string[] ManifestResourceNames(string assemblyName)
		{
			return
				(Array.IndexOf(_inThisTestProcess, assemblyName) >= 0
					? Assembly.Load(assemblyName)
					: LayoutLibrary(assemblyName))
					.GetManifestResourceNames();
		}

		[Test]
		public void TheManifestResourceNamesAreTheLegacyOnes()
		{
			// Touched once, before the loop, so that a run whose runtime layout was not built fails with the reason
			// TestFixtureEnvironment gives rather than with nine reports of a missing file.
			Assert.That(TestEnvironment.LibrariesDirectory, Is.Not.Null);

			List<string> differences = new List<string>();
			foreach (KeyValuePair<string, string[]> entry in _expectedManifestResourceNames)
			{
				string[] actual;
				try
				{
					actual = ManifestResourceNames(entry.Key);
				}
				catch (Exception exception)
				{
					// Reported rather than thrown, so that one run says this about every assembly rather than only the first.
					differences.Add(String.Format("{0} ({1}): {2}: {3}", entry.Key, Route(entry.Key), exception.GetType().Name, exception.Message));
					continue;
				}

				string[] missing = entry.Value.Except(actual, StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal).ToArray();
				string[] unexpected = actual.Except(entry.Value, StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal).ToArray();
				if (missing.Length > 0 || unexpected.Length > 0)
					differences.Add(String.Format("{0} ({1}): missing [{2}], unexpected [{3}]", entry.Key, Route(entry.Key), String.Join(", ", missing), String.Join(", ", unexpected)));
			}

			Assert.That(differences, Is.Empty, "assemblies whose embedded resource names are not the recorded legacy ones");
		}

		/// <summary>
		/// A matching resource name does not show that the lookup resolves through it, and System.Platform's string table
		/// is the case where it might not: the type that reads it is
		/// Alphora.Dataphor.Libraries.System.Integration.Strings, whose namespace is not its assembly's, and the base name
		/// it reads is Alphora.Dataphor.Libraries.System.Platform.Strings, which is. The crossing is deliberate - the
		/// System.Integration library has a Strings type of the same full name - and a project file that "corrected"
		/// either half would leave every message from this library empty.
		/// </summary>
		[Test]
		public void ThePlatformStringTableReadsThroughItsIntegrationNamespacedType()
		{
			Type strings = LayoutLibrary("System.Platform").GetType("Alphora.Dataphor.Libraries.System.Integration.Strings", true);
			MethodInfo get = strings.GetMethod("Get", new[] { typeof(string) });
			Assert.That(get, Is.Not.Null, "Alphora.Dataphor.Libraries.System.Integration.Strings, in System.Platform, has no Get(string)");

			string result;
			try
			{
				result = (string)get.Invoke(null, new object[] { "Results" });
			}
			catch (TargetInvocationException exception)
			{
				// A renamed resource set throws MissingManifestResourceException inside Get; rethrown as itself so that the
				// failure names the base name that was looked for rather than the reflection call that wrapped it.
				ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
				throw;
			}

			Assert.That(result, Is.EqualTo("{0} Rows Copied, {1} Rows Failed"));
		}
	}
}
