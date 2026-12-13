/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// Reads an assembly out of the runtime layout without letting it into the rest of this test process.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A library assembly is loaded by a running server out of the library folder that server copied for itself
	/// (<c>LibraryUtility.RegisterLibraryAssemblies</c> calls <c>Assembly.LoadFrom</c> on it), and fixtures here register
	/// <c>System.Platform</c>, <c>Frontend</c>, <c>SimpleDevice</c> and <c>TestFramework.Coverage.Base</c> that way.
	/// Loading the layout's copy into the default context would shadow those copies for whichever fixtures ran after,
	/// because <c>LoadFrom</c> answers with the image already loaded under that identity. A context of its own keeps a
	/// fixture that reads the layout out of that path.
	/// </para>
	/// <para>
	/// One context per folder, each probing its own folder and then the layout's other library folders before falling
	/// back to the default context. That order is the product's own: <c>LibraryAssemblyResolver</c> in
	/// <c>src/engine/Base.Windows</c> probes the owning library's folder, then the folders of the libraries it requires,
	/// then the host's <c>bin</c> folder. The difference is that this reads no <c>.d4l</c> requisites, so it probes every
	/// library folder rather than the required ones. What that cannot reach wrongly is a library's private third-party
	/// package: the layout puts one in the folder of every library that uses it - which is what
	/// <c>LibraryLoadingProbe</c> and <c>LibraryLoadingTest</c> exist to prove - so the own-folder probe answers it and
	/// the sweep across the others is left serving the case it is for, an Alphora assembly in the folder of a library
	/// this one requires (<c>AlphoraMSSQLDevice</c> needs <c>Alphora.Dataphor.DAE.Device.SQL</c>, which is
	/// <c>Libraries/SQLDevice</c>'s). That the distinction matters is measurable: <c>Newtonsoft.Json</c> is the one file
	/// name in two library folders, at 13.0.1 under <c>LibraryLoadingProbe</c> (which <c>Newtonsoft.Json.Bson</c> brings)
	/// and 13.0.4 under <c>System.Internet</c> (measured 2026-12-13 from <c>artifacts/layout/debug-shipped-packages.txt</c>),
	/// and no other library asks for it. The fall-back to the default context is what makes a layout assembly
	/// readable here at all: the engine assemblies this process already runs on - and with them the <c>SettingsList</c> a
	/// <c>GetClasses()</c> answers with - come from there, and no library folder holds an engine assembly, so the probe
	/// above cannot shadow one.
	/// </para>
	/// <para>
	/// Shared by <see cref="EngineResourceTest"/>, which reads the library assemblies' manifest resource names, and
	/// <see cref="RegisteredClassInventoryTest"/>, which invokes their <c>GetClasses()</c>. <c>tests/UI.Tests</c> carries
	/// a third copy of the shape (<c>ThirdPartyResourceTest.ShippedAssemblyContext</c>) that this cannot serve: it is a
	/// different test project, and its context stops at the subject's own folder instead of sweeping the other library
	/// folders, because most of its subjects are in <c>bin/</c> and are nobody's private copy.
	/// </para>
	/// </remarks>
	// NOTE: a loaded assembly's file stays mapped until the test process exits, so a run holds the layout's own copies
	// open. A build running at the same time as a test run could then fail to mirror the layout; nothing in CI or the
	// ticket runner does both at once. ThirdPartyResourceTest carries the same note for the same reason.
	internal static class LayoutAssemblies
	{
		private static readonly object _lock = new object();
		private static readonly Dictionary<string, AssemblyLoadContext> _contexts = new Dictionary<string, AssemblyLoadContext>(StringComparer.OrdinalIgnoreCase);

		/// <summary>The assembly in the file <paramref name="path"/> of the runtime layout, loaded out of the way of the rest of the process.</summary>
		public static Assembly Load(string path)
		{
			string directory = Path.GetDirectoryName(Path.GetFullPath(path));
			AssemblyLoadContext context;
			lock (_lock)
			{
				if (!_contexts.TryGetValue(directory, out context))
				{
					context = new LayoutFolderContext(directory);
					_contexts.Add(directory, context);
				}
			}
			// LoadFromAssemblyPath answers with the image this context has already loaded from the same file.
			return context.LoadFromAssemblyPath(path);
		}

		// Ordinal by path, so that the probe order below is the same on every machine. Lazy<T> caches a failure as well,
		// so a run whose runtime layout was not built fails with the reason TestFixtureEnvironment gives.
		private static readonly Lazy<string[]> _libraryFolders =
			new Lazy<string[]>
			(
				() =>
					Directory.GetDirectories(TestEnvironment.LibrariesDirectory)
						.OrderBy(folder => folder, StringComparer.Ordinal)
						.ToArray()
			);

		private sealed class LayoutFolderContext : AssemblyLoadContext
		{
			public LayoutFolderContext(string directory)
				: base("DataphorLayout:" + directory)
			{
				_directory = directory;
			}

			private readonly string _directory;

			protected override Assembly Load(AssemblyName assemblyName)
			{
				string fileName = assemblyName.Name + ".dll";
				string candidate = Path.Combine(_directory, fileName);
				if (File.Exists(candidate))
					return LoadFromAssemblyPath(candidate);
				foreach (string folder in _libraryFolders.Value)
				{
					candidate = Path.Combine(folder, fileName);
					if (File.Exists(candidate))
						return LoadFromAssemblyPath(candidate);
				}
				return null;
			}
		}
	}
}
