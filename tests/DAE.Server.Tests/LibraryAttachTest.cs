/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;

using NUnit.Framework;

using Runtime = Alphora.Dataphor.DAE.Runtime;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// Bringing a library into a running server from a folder on disk: <c>AttachLibrary</c>, <c>AttachLibraries</c> and what
	/// <c>DetachLibrary</c> does to a library that arrived that way. This is the deployment step - an installer or an
	/// administrator puts an application's folder somewhere and tells the server about it - and none of it had ever run.
	/// See debt-library-attach-from-a-directory.
	/// </summary>
	/// <remarks>
	/// Why this is C# and not a D4 coverage script: both attach operators take a server-side directory path, and a script has
	/// no way to learn one. For a library in the server's default library directory the Directory column of the Libraries
	/// catalog table reports the empty string - GetAvailableLibraries fills Directory in only for the second and later entries
	/// of a multi-directory LibraryDirectories setting - and nothing else a script can see exposes a path. A test that knows
	/// its own instance's directory can call these operators; a script cannot.
	///
	/// Every case builds the folder it attaches the same way, through <see cref="DeployLibraryFolder"/>: the server writes the
	/// descriptor, DetachLibrary takes the library out of the catalog and leaves the folder, and the folder is then moved out
	/// of the server's library directory. What is attached is therefore a real descriptor the server itself wrote, sitting
	/// where the server does not scan - which is what a deployment presents. Writing a .d4l by hand would pin this fixture's
	/// idea of the format rather than the server's.
	///
	/// No library here has files. An attached library with a file marked as an assembly loads it on registration and a loaded
	/// assembly is never unloaded from this process; LibraryLoadingTest owns that ground. Each case gets a TestServerInstance
	/// of its own rather than sharing InProcessTestFixture's server, because they stop and start the server and rearrange its
	/// directory.
	/// </remarks>
	[TestFixture]
	public class LibraryAttachTest
	{
		/// <summary>A library attached from an explicit directory is in the catalog with that directory, and registers out of it.</summary>
		[Test]
		public void AttachedLibraryRegistersFromItsOwnFolder()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AttachedLibraryRegistersFromItsOwnFolder)))
			{
				instance.Server.Start();
				string folder = DeployLibraryFolder(instance, "AttachOne");

				instance.ExecuteScript(String.Format("AttachLibrary({0}, {1});", Literal("AttachOne"), Literal(folder)));

				Assert.That(IsAttached(instance, "AttachOne"), Is.True);
				Assert.That(AttachedDirectory(instance, "AttachOne"), Is.EqualTo(folder));

				// Attached, not copied: the server's own library directory still has no folder for it.
				Assert.That(Directory.Exists(DefaultLibraryFolder(instance, "AttachOne")), Is.False);

				// Attaching is pointless if the library cannot then be registered where it lies.
				instance.ExecuteScript(String.Format("RegisterLibrary({0});", Literal("AttachOne")));
				Assert.That(IsRegistered(instance, "AttachOne"), Is.True);
			}
		}

		/// <summary>
		/// The whole point of attaching rather than copying: AttachLibrary records the path through SetLibraryDirectory, and the
		/// next start attaches the library from it again (ServerCatalogDeviceSession.AttachLibraries). A library outside the
		/// server's library directory is in no other way reachable after a restart - the startup scan of that directory does not
		/// see it - so this is the only assertion here that reaches the stored directory at all.
		/// </summary>
		[Test]
		public void AttachedDirectorySurvivesARestart()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AttachedDirectorySurvivesARestart)))
			{
				instance.Server.Start();
				string folder = DeployLibraryFolder(instance, "AttachRestart");
				instance.ExecuteScript(String.Format("AttachLibrary({0}, {1}); RegisterLibrary({0});", Literal("AttachRestart"), Literal(folder)));

				instance.Server.Stop();
				instance.Server.Start(); // the second start reopens the catalog the first created; see CatalogStoreTest

				Assert.That(IsAttached(instance, "AttachRestart"), Is.True);
				Assert.That(AttachedDirectory(instance, "AttachRestart"), Is.EqualTo(folder));
				Assert.That(IsRegistered(instance, "AttachRestart"), Is.True);
			}
		}

		/// <summary>
		/// The constraint the raising cases below had to be fixed around: the start-up re-attach
		/// (ServerCatalogDeviceSession.AttachLibraries) runs inside Server.InternalInitializeCatalog, so an error raised there
		/// would stop the server from starting at all. A deployment folder that has been deleted or moved behind the server's
		/// back must therefore leave the server startable - the library is simply not in the catalog - however loudly the
		/// AttachLibrary operator now complains about the same missing descriptor. The recorded directory survives the
		/// start that could not use it, so putting the folder back brings the library back.
		///
		/// The start does write one warning per library it could not re-attach, which this case deliberately does not assert:
		/// the test server runs with logging off (TestServerInstance takes LoggingEnabled from TestEnvironment.LoggingEnabled)
		/// and turning it on would have the fixture write the machine's event log.
		/// </summary>
		[Test]
		public void AServerStartsWhenARecordedLibraryDirectoryHasGone()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AServerStartsWhenARecordedLibraryDirectoryHasGone)))
			{
				instance.Server.Start();
				string folder = DeployLibraryFolder(instance, "AttachVanished");
				instance.ExecuteScript(String.Format("AttachLibrary({0}, {1});", Literal("AttachVanished"), Literal(folder)));
				instance.Server.Stop();

				// The descriptor goes rather than the folder, so that the same folder can be made whole again below.
				string descriptor = Path.Combine(folder, "AttachVanished.d4l");
				string setAside = Path.Combine(DeploymentDirectory(instance), "AttachVanished.d4l.setaside");
				File.Move(descriptor, setAside);

				Assert.DoesNotThrow(() => instance.Server.Start(), "A recorded library directory that no longer holds a descriptor stopped the server from starting.");
				Assert.That(IsAttached(instance, "AttachVanished"), Is.False);

				instance.Server.Stop();
				File.Move(setAside, descriptor);
				instance.Server.Start();

				Assert.That(AttachedDirectory(instance, "AttachVanished"), Is.EqualTo(folder), "The start that could not find the descriptor forgot the recorded directory.");
			}
		}

		/// <summary>
		/// AttachLibraries scans a directory and attaches every library folder in it the catalog does not already have. The skip
		/// is the branch an administrator hits on every re-run of a deployment script, so one of the two is attached - and
		/// registered - before the scan.
		/// </summary>
		[Test]
		public void AttachLibrariesAttachesWhatIsNewAndSkipsWhatIsAlreadyThere()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AttachLibrariesAttachesWhatIsNewAndSkipsWhatIsAlreadyThere)))
			{
				instance.Server.Start();
				string first = DeployLibraryFolder(instance, "AttachScanOne");
				string second = DeployLibraryFolder(instance, "AttachScanTwo");

				instance.ExecuteScript(String.Format("AttachLibrary({0}, {1}); RegisterLibrary({0});", Literal("AttachScanOne"), Literal(first)));

				Assert.DoesNotThrow(() => instance.ExecuteScript(String.Format("AttachLibraries({0});", Literal(DeploymentDirectory(instance)))));

				Assert.That(AttachedDirectory(instance, "AttachScanOne"), Is.EqualTo(first));
				Assert.That(AttachedDirectory(instance, "AttachScanTwo"), Is.EqualTo(second));
				Assert.That(IsRegistered(instance, "AttachScanOne"), Is.True, "The scan disturbed the library that was already attached.");
			}
		}

		/// <summary>
		/// A deployment pointed at a folder that holds no descriptor for the name it is attaching is told so, rather than being
		/// told nothing: error 113252, naming the file the engine looked for. The silence this replaces let an installer go on to
		/// its next step with the application not installed.
		/// </summary>
		[Test]
		public void AttachingFromADirectoryWithNoDescriptorRaisesAndNamesTheDescriptor()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AttachingFromADirectoryWithNoDescriptorRaisesAndNamesTheDescriptor)))
			{
				instance.Server.Start();
				string empty = Path.Combine(DeploymentDirectory(instance), "AttachNothing");
				Directory.CreateDirectory(empty);

				Exception exception = Assert.Catch(() => instance.ExecuteScript(String.Format("AttachLibrary({0}, {1});", Literal("AttachNothing"), Literal(empty))));

				DataphorException error = FindError(exception, (int)Schema.SchemaException.Codes.LibraryDescriptorNotFound);
				Assert.That(error, Is.Not.Null, exception.ToString());
				Assert.That(error.Message, Does.Contain(Path.Combine(empty, "AttachNothing.d4l")));
				Assert.That(IsAttached(instance, "AttachNothing"), Is.False);
			}
		}

		/// <summary>
		/// The same error, reached by the mistake a deployment actually makes: GetAvailableLibrary builds the file name from the
		/// library name it is asked for and not from what the folder holds, so AttachLibrary('A', '...\B') looks for B\A.d4l.
		/// The message must name that file - the one built from the name asked for - because seeing a descriptor the folder does
		/// not hold beside the descriptor it does is what tells an administrator the two names differ.
		/// </summary>
		[Test]
		public void AttachingALibraryUnderTheWrongNameNamesTheDescriptorItLookedFor()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AttachingALibraryUnderTheWrongNameNamesTheDescriptorItLookedFor)))
			{
				instance.Server.Start();
				string folder = DeployLibraryFolder(instance, "AttachNamed");

				Exception exception = Assert.Catch(() => instance.ExecuteScript(String.Format("AttachLibrary({0}, {1});", Literal("AttachMisnamed"), Literal(folder))));

				DataphorException error = FindError(exception, (int)Schema.SchemaException.Codes.LibraryDescriptorNotFound);
				Assert.That(error, Is.Not.Null, exception.ToString());
				Assert.That(error.Message, Does.Contain(Path.Combine(folder, "AttachMisnamed.d4l")));
				Assert.That(IsAttached(instance, "AttachMisnamed"), Is.False);
				Assert.That(IsAttached(instance, "AttachNamed"), Is.False);
			}
		}

		/// <summary>
		/// The error has to say where the engine looked even when the caller gave it nowhere. An empty directory is what the Attach
		/// Library form of the development environment sends when the field is left blank, and the attach then looks for the
		/// descriptor beside the server process rather than in the server's library directory - so the message names that file in
		/// full, where naming what it was handed would report a bare "AttachBlank.d4l" and tell an administrator nothing.
		/// </summary>
		[Test]
		public void AttachingWithNoDirectoryAtAllStillNamesTheDescriptorInFull()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AttachingWithNoDirectoryAtAllStillNamesTheDescriptorInFull)))
			{
				instance.Server.Start();

				Exception exception = Assert.Catch(() => instance.ExecuteScript(String.Format("AttachLibrary({0}, {1});", Literal("AttachBlank"), Literal(String.Empty))));

				DataphorException error = FindError(exception, (int)Schema.SchemaException.Codes.LibraryDescriptorNotFound);
				Assert.That(error, Is.Not.Null, exception.ToString());
				Assert.That(error.Message, Does.Contain(Path.GetFullPath("AttachBlank.d4l")));
				Assert.That(IsAttached(instance, "AttachBlank"), Is.False);
			}
		}

		/// <summary>
		/// Pinned rather than fixed, and the one silence this fixture still holds: attaching a name the catalog already has does
		/// nothing and raises nothing, even when the directory given is a different folder that does hold a descriptor for it -
		/// so a deployment that re-points a library at a new folder is told it succeeded while the catalog keeps the old folder.
		/// Kept silent because the plural AttachLibraries operator relies on the same skip and because a deployment script may
		/// attach optimistically before registering; see the NOTE at the ContainsName branch in LibraryUtility.TryAttachLibrary.
		/// </summary>
		[Test]
		public void AttachingAnAlreadyAttachedLibraryFromAnotherFolderIsSilentAndKeepsTheFirstFolder()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AttachingAnAlreadyAttachedLibraryFromAnotherFolderIsSilentAndKeepsTheFirstFolder)))
			{
				instance.Server.Start();
				string first = DeployLibraryFolder(instance, "AttachRepoint");
				instance.ExecuteScript(String.Format("AttachLibrary({0}, {1});", Literal("AttachRepoint"), Literal(first)));

				// A second, equally valid deployment of the same library: the same descriptor under the same name, elsewhere.
				string second = Path.Combine(DeploymentDirectory(instance), "AttachRepoint-v2");
				Directory.CreateDirectory(second);
				File.Copy(Path.Combine(first, "AttachRepoint.d4l"), Path.Combine(second, "AttachRepoint.d4l"));

				Assert.DoesNotThrow(() => instance.ExecuteScript(String.Format("AttachLibrary({0}, {1});", Literal("AttachRepoint"), Literal(second))));
				Assert.That(AttachedDirectory(instance, "AttachRepoint"), Is.EqualTo(first), "The attach of an already-attached library moved the recorded directory.");
			}
		}

		/// <summary>
		/// Detaching a library that was attached from an explicit directory removes the recorded directory as well as the
		/// catalog row (DeleteLibraryDirectory), so the next start does not bring it back. The folder itself stays on disk -
		/// that is what makes a re-attach possible, and what distinguishes a detach from a drop.
		/// </summary>
		[Test]
		public void DetachingAnAttachedLibraryLeavesItsFolderAndForgetsItsDirectory()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(DetachingAnAttachedLibraryLeavesItsFolderAndForgetsItsDirectory)))
			{
				instance.Server.Start();
				string folder = DeployLibraryFolder(instance, "AttachForget");
				instance.ExecuteScript(String.Format("AttachLibrary({0}, {1}); DetachLibrary({0});", Literal("AttachForget"), Literal(folder)));

				Assert.That(IsAttached(instance, "AttachForget"), Is.False);
				Assert.That(File.Exists(Path.Combine(folder, "AttachForget.d4l")), Is.True);

				instance.Server.Stop();
				instance.Server.Start();

				Assert.That(IsAttached(instance, "AttachForget"), Is.False);

				// The folder is still a deployment the administrator can attach again.
				instance.ExecuteScript(String.Format("AttachLibrary({0}, {1});", Literal("AttachForget"), Literal(folder)));
				Assert.That(AttachedDirectory(instance, "AttachForget"), Is.EqualTo(folder));
			}
		}

		/// <summary>
		/// RefreshLibraries rescans the server's own library directory and removes from the catalog every library it no longer
		/// finds there - but it only considers a library whose Directory is empty, which is to say one that lives in that
		/// directory. A library attached from a folder of its own is never reconsidered, so when its deployment folder is
		/// removed by hand the catalog keeps pointing at the folder that has gone, and only DetachLibrary clears the entry.
		/// The script in debt-library-administration-coverage covers the re-attaching half and left this half here, because
		/// deleting a folder behind the server's back needs a path and a script has none.
		/// </summary>
		[Test]
		public void RefreshLibrariesForgetsAMissingDefaultLibraryAndKeepsAnAttachedOne()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(RefreshLibrariesForgetsAMissingDefaultLibraryAndKeepsAnAttachedOne)))
			{
				instance.Server.Start();
				string attached = DeployLibraryFolder(instance, "RefreshAttached");
				instance.ExecuteScript(String.Format("AttachLibrary({0}, {1});", Literal("RefreshAttached"), Literal(attached)));
				string inLibraryDirectory = CreateLibraryFolder(instance, "RefreshDefault");
				Assert.That(IsAttached(instance, "RefreshDefault"), Is.True, "The premise of the removal below: the library is in the catalog to start with.");

				// Both folders go behind the server's back; neither library is registered, so nothing holds them open.
				Directory.Delete(inLibraryDirectory, true);
				Directory.Delete(attached, true);

				instance.ExecuteScript("RefreshLibraries();");

				Assert.That(IsAttached(instance, "RefreshDefault"), Is.False, "RefreshLibraries kept a library whose folder in the library directory had gone.");
				Assert.That(AttachedDirectory(instance, "RefreshAttached"), Is.EqualTo(attached), "RefreshLibraries removed a library that was attached from a folder of its own.");
			}
		}

		/// <summary>
		/// AttachLibraries on a directory that does not exist surfaces an I/O exception rather than a Dataphor error, because
		/// GetAvailableLibraries hands what it is given straight to Directory.GetDirectories. What the caller sees is the plan's
		/// wrapper, RuntimeError (104229), over a DirectoryNotFoundException whose message names the path - so an administrator
		/// who mistypes a path is told which path, which is the thing worth holding here.
		/// </summary>
		[Test]
		public void AttachLibrariesOnADirectoryThatDoesNotExistReportsThePath()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AttachLibrariesOnADirectoryThatDoesNotExistReportsThePath)))
			{
				instance.Server.Start();
				string missing = Path.Combine(DeploymentDirectory(instance), "NoSuchDeployment");

				Exception exception = Assert.Catch(() => instance.ExecuteScript(String.Format("AttachLibraries({0});", Literal(missing))));

				DataphorException error = FindError(exception, (int)Runtime.RuntimeException.Codes.RuntimeError);
				Assert.That(error, Is.Not.Null, exception.ToString());
				Assert.That(error.Message, Does.Contain(missing));
				Assert.That(error.InnerException, Is.InstanceOf<DirectoryNotFoundException>(), exception.ToString());
			}
		}

		/// <summary>The directory the cases move their library folders into: a sibling of the server's own Libraries folder, which the server does not scan.</summary>
		private static string DeploymentDirectory(TestServerInstance instance)
		{
			return Path.Combine(instance.Directory, "Deployment");
		}

		/// <summary>Where the server puts a library of this name when it is given no directory of its own.</summary>
		private static string DefaultLibraryFolder(TestServerInstance instance, string name)
		{
			return Path.Combine(instance.Directory, TestServerInstance.LibrariesFolderName, name);
		}

		/// <summary>
		/// Has the server create an empty library in its own library directory and returns the folder it wrote the descriptor
		/// into. Empty by design: a library with a file marked as an assembly would load it on registration.
		/// </summary>
		private static string CreateLibraryFolder(TestServerInstance instance, string name)
		{
			instance.ExecuteScript
			(
				String.Format
				(
					"CreateLibrary(LibraryDescriptor({0}, VersionNumber(1, 0, 0), \"\", list(FileReference){{}}, list(LibraryReference){{}}));",
					Literal(name)
				)
			);
			return DefaultLibraryFolder(instance, name);
		}

		/// <summary>
		/// Produces the folder a deployment would present: the server creates the library in its own library directory, the
		/// library is detached (which leaves the folder), and the folder is moved into <see cref="DeploymentDirectory"/>.
		/// Returns the folder's absolute path, which is what the attach operators are given.
		/// </summary>
		private static string DeployLibraryFolder(TestServerInstance instance, string name)
		{
			string created = CreateLibraryFolder(instance, name);

			// The reason this fixture is C# rather than a coverage script: a library in the server's default library directory
			// has no path in the catalog at all, so a script has nothing to pass to the attach operators.
			Assert.That(AttachedDirectory(instance, name), Is.Empty, "A library created in the default library directory should have no recorded directory.");

			instance.ExecuteScript(String.Format("DetachLibrary({0});", Literal(name)));

			string target = Path.Combine(DeploymentDirectory(instance), name);
			Directory.CreateDirectory(DeploymentDirectory(instance));
			Directory.Move(created, target);
			return target;
		}

		private static bool IsAttached(TestServerInstance instance, string name)
		{
			return (bool)instance.Evaluate(String.Format("exists (Libraries where Name = {0})", Literal(name)));
		}

		/// <summary>The Directory column of the library's Libraries row; call it only for a library that is attached.</summary>
		private static string AttachedDirectory(TestServerInstance instance, string name)
		{
			Assert.That(IsAttached(instance, name), Is.True, String.Format("Library {0} is not in the catalog.", name));
			return (string)instance.Evaluate(String.Format("Directory from row from (Libraries where Name = {0})", Literal(name)));
		}

		private static bool IsRegistered(TestServerInstance instance, string name)
		{
			return (bool)instance.Evaluate(String.Format("exists (LoadedLibraries where Name = {0})", Literal(name)));
		}

		/// <summary>A D4 string literal. The lexer has no escape character - a quote is written twice - so a Windows path goes in as it is.</summary>
		private static string Literal(string value)
		{
			return "'" + value.Replace("'", "''") + "'";
		}

		private static DataphorException FindError(Exception exception, int code)
		{
			for (; exception != null; exception = exception.InnerException)
				if (exception is DataphorException dataphorException && dataphorException.Code == code)
					return dataphorException;
			return null;
		}
	}
}
