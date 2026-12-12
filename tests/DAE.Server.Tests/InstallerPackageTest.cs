/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;

using NUnit.Framework;

using WixToolset.Dtf.WindowsInstaller;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// The built MSI, read as a database and extracted as a tree: the half of layer L8 (docs/modernization-plan.md, WS3)
	/// that needs no elevation and changes nothing on the machine.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The other half - the service starting, a client connecting over the network, an upgrade keeping a customer's
	/// instance data, an uninstall leaving it behind - can only be shown by installing, which means an elevated session
	/// and a machine one is willing to change. That is <c>tools/installer-test/Test-Installer.ps1</c>, run by hand in a
	/// Windows Sandbox or on a throwaway virtual machine, and its README records the runs. Everything here runs in the
	/// ordinary suite, on every build that has a package to look at.
	/// </para>
	/// <para>
	/// What it catches is the class of mistake that is actually likely: a file that stopped being harvested, an upgrade
	/// range widened until it matches a working 3.1 installation, a service row that drifted away from
	/// <see cref="Alphora.Dataphor.DAE.Service.ServiceUtility"/>, the package losing its 64-bit or per-machine setting,
	/// something from the 3.5 installer coming back. <c>InstallerServiceRegistrationTest</c> holds the <em>source</em>
	/// (<c>installer\msi\Service.wxs</c>) to the same registration; this one reads the built package, which is one step
	/// closer to what ships.
	/// </para>
	/// <para>
	/// Finding the package: <c>DATAPHOR_TEST_MSI</c> if it is set, otherwise <c>Dataphor.msi</c> in the folder this
	/// configuration's installer build writes to. With neither, every case reports Inconclusive and names the command
	/// that builds one - the same arrangement the live-database fixtures use, and what keeps
	/// <c>dotnet test Dataphor.slnx</c> green for everyone who has not built an installer. The CI installer job sets the
	/// variable, so a wrong default path there shows up as a failure rather than as a silent skip.
	/// </para>
	/// </remarks>
	// Windows-only: the DTF package is a managed wrapper over msi.dll, and the extraction runs msiexec.
	[SupportedOSPlatform("windows")]
	[TestFixture]
	public class InstallerPackageTest
	{
		/// <summary>Names a package to read instead of the one this configuration's installer build produces.</summary>
		public const string MsiVariable = "DATAPHOR_TEST_MSI";

		/// <summary>The package the installer project builds; its OutputName.</summary>
		private const string MsiFileName = "Dataphor.msi";

		/// <summary>
		/// 3.1's upgrade code, which this package keeps so that a 4.0 package recognises a 4.0 one - and which 3.1's own
		/// MSI carries at version 3.1.5779, which is why the version range below matters.
		/// </summary>
		private const string UpgradeCode = "{B08DF609-D4F8-48CF-9620-A7F65D080EAB}";

		/// <summary>
		/// The lowest version this package may replace. A range reaching below it would match a customer's working 3.1
		/// server and silently uninstall it, and that is one attribute edit away at all times.
		/// </summary>
		private const string FirstReplaceableVersion = "4.0.0.0";

		/// <summary>msidbUpgradeAttributesOnlyDetect: the row finds a product and removes nothing.</summary>
		private const int UpgradeOnlyDetect = 0x002;

		/// <summary>msidbUpgradeAttributesVersionMinInclusive.</summary>
		private const int UpgradeVersionMinInclusive = 0x100;

		/// <summary>msidbServiceInstallErrorControlVital: a failed registration fails the install.</summary>
		private const int ServiceErrorControlVital = 0x8000;

		/// <summary>msidbFeatureAttributesUIDisallowAbsent: the feature tree offers a user no way to leave the feature out.</summary>
		private const int FeatureUIDisallowAbsent = 0x010;

		/// <summary>
		/// The root feature, from <c>installer\msi\Package.wxs</c>: the one every other feature hangs off and the one a
		/// user cannot deselect, which is why the licence notices belong to it.
		/// </summary>
		private const string RootFeature = "Server";

		/// <summary>The feature carrying the service registration and the service program, from <c>installer\msi\Service.wxs</c>.</summary>
		private const string ServiceFeature = "ServerService";

		/// <summary>
		/// What makes that feature stand down, from <c>installer\msi\Service.wxs</c>: a service already holds the name,
		/// and this is neither an upgrade of a 4.x product nor a repair or a modify of one.
		/// </summary>
		private const string ServiceFeatureStandDownCondition = "DATAPHORSERVICEFOUND AND NOT DATAPHOR4FOUND AND NOT Installed";

		/// <summary>The files the 3.5 installer packaged that nothing should carry forward (plan K16).</summary>
		/// <remarks>
		/// They are leftovers of the .NET Framework installer classes: the log and state files the old service
		/// registration wrote beside the program. Nothing in the modern host produces them, so a package carrying them
		/// again would have been built from a stale tree rather than from the install image.
		/// </remarks>
		private static readonly string[] DeadFileNames =
			new string[] { "DAEService.InstallLog", "DAEService.InstallState", "InstallUtil.InstallLog" };

		/// <summary>
		/// The third-party licence notices the install image carries at its root, which the package installs beside
		/// the product's own <c>LICENSE</c>: the product's own notice, copied from the repository, and the two the
		/// .NET runtime packs carry, which the image renames on the way in because both are called
		/// <c>THIRD-PARTY-NOTICES.TXT</c> in their own pack.
		/// </summary>
		private static readonly string[] NoticeFileNames =
			new string[] { "THIRD-PARTY-NOTICES.txt", "THIRD-PARTY-NOTICES-dotnet-runtime.txt", "THIRD-PARTY-NOTICES-aspnetcore-runtime.txt" };

		/// <summary>
		/// The standard directory for <c>%ProgramData%</c>. The package's promise is that it never writes or removes
		/// instance data, and the way that promise is kept is by having no directory there at all rather than by a careful
		/// uninstall sequence - so its absence from the Directory table is the thing to check.
		/// </summary>
		private const string InstanceDataStandardDirectory = "CommonAppDataFolder";

		#region Finding the package

		private static string _msiPath;
		private static bool _msiPathResolved;

		/// <summary>The package to read, or null when there is none to read.</summary>
		/// <remarks>
		/// A <c>DATAPHOR_TEST_MSI</c> naming a file that does not exist fails rather than reporting Inconclusive: the
		/// variable is how CI points this fixture at the package it has just built, and a typo there must not turn the
		/// whole fixture into a silent skip. The Inconclusive path is for the machine that simply has no package.
		/// </remarks>
		private static string MsiPath()
		{
			if (!_msiPathResolved)
			{
				string configured = Environment.GetEnvironmentVariable(MsiVariable);
				if (!String.IsNullOrEmpty(configured))
				{
					Assert.That
					(
						File.Exists(configured),
						Is.True,
						String.Format("{0} names \"{1}\", which does not exist. Point it at a built package, or unset it to read the one this configuration's installer build produces.", MsiVariable, configured)
					);
					// Normalized, which here means the separators: msiexec cannot open a package named with forward
					// slashes and fails with 1619 (ERROR_INSTALL_PACKAGE_OPEN_FAILED), while the managed wrapper over
					// msi.dll opens it quite happily - so a variable set from a shell or a CI expression that writes
					// paths with forward slashes would pass every table case and fail only the extraction.
					_msiPath = Path.GetFullPath(configured);
				}
				else
				{
					string path = Path.Combine(TestEnvironment.InstallerDirectory, MsiFileName);
					_msiPath = File.Exists(path) ? Path.GetFullPath(path) : null;
				}
				_msiPathResolved = true;
			}
			return _msiPath;
		}

		/// <summary>The package to read; reports Inconclusive when there is none.</summary>
		private static string TheMsi()
		{
			string result = MsiPath();
			if (result == null)
				Assert.Inconclusive
				(
					String.Format
					(
						"No installer package to read: \"{0}\" does not exist. Build one with \"dotnet build installer/msi/Dataphor.Installer.wixproj -c {1}\", or set {2} to a package built elsewhere.",
						Path.Combine(TestEnvironment.InstallerDirectory, MsiFileName),
						ConfigurationName(),
						MsiVariable
					)
				);
			return result;
		}

		/// <summary>
		/// The configuration this test assembly was built in, as the build output folders spell it, for the command the
		/// Inconclusive message suggests.
		/// </summary>
		/// <remarks>
		/// Taken from the recorded installer folder's own name rather than from a compiler constant, because that folder
		/// is what the suggested command has to produce: a Debug test run must not suggest building a Release package and
		/// then read it against the Debug image.
		/// </remarks>
		private static string ConfigurationName()
		{
			string folder = Path.GetFileName(Path.TrimEndingDirectorySeparator(TestEnvironment.InstallerDirectory));
			return folder.Length == 0 ? "Debug" : Char.ToUpperInvariant(folder[0]) + folder.Substring(1);
		}

		/// <summary>Opens the package for reading, or fails naming the file when it is not a package at all.</summary>
		private static Database OpenPackage()
		{
			string path = TheMsi();
			try
			{
				return new Database(path, DatabaseOpenMode.ReadOnly);
			}
			catch (InstallerException exception)
			{
				Assert.Fail(String.Format("\"{0}\" is not a Windows Installer package that could be opened: {1}", path, exception.Message));
				throw;
			}
		}

		#endregion

		#region Reading tables

		/// <summary>Every row the query returns, each row as its fields in order, a null field as a null string.</summary>
		private static List<string[]> Rows(Database database, string sql)
		{
			List<string[]> result = new List<string[]>();
			using (View view = database.OpenView(sql))
			{
				view.Execute();
				for (Record record = view.Fetch(); record != null; record = view.Fetch())
					using (record)
					{
						string[] fields = new string[record.FieldCount];
						for (int index = 0; index < fields.Length; index++)
							fields[index] = record.IsNull(index + 1) ? null : record.GetString(index + 1);
						result.Add(fields);
					}
			}
			return result;
		}

		/// <summary>The one row the query must return.</summary>
		private static string[] TheOneRow(Database database, string sql, string what)
		{
			List<string[]> rows = Rows(database, sql);
			Assert.That(rows, Has.Count.EqualTo(1), String.Format("The package does not hold exactly one {0}", what));
			return rows[0];
		}

		private static int Integer(string field)
		{
			return Int32.Parse(field, CultureInfo.InvariantCulture);
		}

		/// <summary>
		/// The long half of an MSI file or directory name, which is written <c>short|long</c> where a short name was
		/// generated and plainly where none was needed.
		/// </summary>
		/// <remarks>
		/// Worth a helper rather than a substring at each site: a generated short name is eight arbitrary characters, so a
		/// check reading the whole column would be matching text like "pdbt6bu9.dll|System.Formats.Cbor.dll" against
		/// ".pdb" and finding hits that are not there. Measured in this package 2026-12-01: three such names contain
		/// "pdb".
		/// </remarks>
		private static string LongName(string name)
		{
			if (name == null)
				return null;
			int bar = name.IndexOf('|');
			return bar < 0 ? name : name.Substring(bar + 1);
		}

		#endregion

		[Test]
		public void ThePackageInstallsTheInstallImage()
		{
			string msi = TheMsi();
			string imageDirectory = TestEnvironment.ImageDirectory;
			if (!Directory.Exists(imageDirectory))
				Assert.Inconclusive
				(
					String.Format
					(
						"The install image \"{0}\" a package is made of is not there, so there is nothing to compare this one with. Build it with \"dotnet build installer/image/InstallImage.csproj -c {1}\".",
						imageDirectory,
						ConfigurationName()
					)
				);

			string directory = TestEnvironment.NewDirectory("InstallerPackage");
			try
			{
				string target = Path.Combine(directory, "package");
				Directory.CreateDirectory(target);
				AdministrativeInstall(msi, target, Path.Combine(directory, "administrative-install.log"));

				// The administrative install writes a copy of the package itself beside the extracted tree (measured
				// 2026-12-01), and the tree sits under the standard directory the package installs into - today
				// PFiles64\Alphora\Dataphor 4. So the files at the root are skipped and the rest have their common leading
				// folders stripped, which derives that prefix instead of spelling it. A package that wrote into two roots -
				// under %ProgramData%, say - would have no such prefix and fail here, which is the right answer.
				Dictionary<string, long> extracted = FilesUnder(target);
				List<string> installed = extracted.Keys.Where(path => path.Contains('/')).ToList();
				Assert.That(installed, Is.Not.Empty, "The administrative install extracted no tree at all");
				string prefix = CommonFolderPrefix(installed);
				Assert.That(prefix, Is.Not.Empty, String.Format("The package does not install into one folder: its files are under {0}", String.Join(", ", installed.Select(path => path.Split('/')[0]).Distinct())));

				Dictionary<string, long> package = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
				foreach (string path in installed)
					package.Add(path.Substring(prefix.Length + 1), extracted[path]);

				CompareTrees(FilesUnder(imageDirectory), package, imageDirectory, prefix);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void TheUpgradeRangeStartsAtTheFirstFourPointZeroRelease()
		{
			using (Database database = OpenPackage())
			{
				List<string[]> rows = Rows(database, "SELECT `UpgradeCode`,`VersionMin`,`VersionMax`,`Attributes`,`ActionProperty` FROM `Upgrade`");

				// A detect-only row finds a product and removes nothing; the row that removes is the one that could take a
				// 3.1 installation with it, so it is the one this case is about. Selecting it by that attribute rather than
				// by its property name means a renamed property does not quietly leave this case checking a detect row.
				List<string[]> replacing = rows.Where(row => (Integer(row[3]) & UpgradeOnlyDetect) == 0).ToList();
				Assert.That(replacing, Has.Count.EqualTo(1), String.Format("The package does not hold exactly one Upgrade row that removes a product; {0} of its {1} rows do", replacing.Count, rows.Count));

				string[] row = replacing[0];
				Assert.Multiple
				(
					delegate
					{
						Assert.That(row[0], Is.EqualTo(UpgradeCode).IgnoreCase, "upgrade code");
						Assert.That(row[1], Is.EqualTo(FirstReplaceableVersion), "the lowest version this package replaces: a lower bound would match a 3.x installation and silently uninstall it");
						Assert.That(Integer(row[3]) & UpgradeVersionMinInclusive, Is.Not.Zero, "the lowest version is in the range, so that reinstalling one build over another behaves as an upgrade rather than leaving two products installed");
						Assert.That(row[2], Is.Not.Null.And.Not.Empty, "the range has an upper bound: an open-ended one would match a newer product and downgrade it");
					}
				);
			}
		}

		[Test]
		public void ThePackageIsPerMachineAndSixtyFourBit()
		{
			using (Database database = OpenPackage())
			{
				// Per-machine because the service, the firewall exception and the event-log source are machine state, and
				// 64-bit because the install image is a win-x64 publish: a package that lost either would install somewhere
				// no part of this product expects - the 32-bit Program Files, or one user's profile.
				string[] allUsers = TheOneRow(database, "SELECT `Value` FROM `Property` WHERE `Property`='ALLUSERS'", "ALLUSERS property, which is what makes it a per-machine package");
				string template = database.SummaryInfo.Template;

				Assert.Multiple
				(
					delegate
					{
						Assert.That(allUsers[0], Is.EqualTo("1"), "ALLUSERS");

						// The Template summary property is "<platform>;<language ids>".
						Assert.That(template, Does.Contain(";"), "the Template summary property is not platform;language");
						Assert.That(template.Substring(0, template.IndexOf(';')), Is.EqualTo("x64"), "the package's platform");
					}
				);
			}
		}

		[Test]
		public void AnUpgradeRemovesTheOldProductBeforeTheNewFilesArrive()
		{
			using (Database database = OpenPackage())
			{
				// Scheduling RemoveExistingProducts early makes an upgrade a clean remove-then-install, which gets past two
				// things at once: Windows Installer does not replace a file of equal version during a late-scheduled upgrade
				// (and every build of one VersionPrefix has equal file versions - Directory.Build.props records why), and a
				// previous installation's service has to be stopped and unregistered before the new files land.
				int remove = SequenceOf(database, "RemoveExistingProducts");
				int installFiles = SequenceOf(database, "InstallFiles");
				Assert.That(remove, Is.LessThan(installFiles), String.Format("RemoveExistingProducts is sequenced at {0} and InstallFiles at {1}: an upgrade would install the new files before removing the old product, and files of equal version would not be replaced", remove, installFiles));
			}
		}

		private static int SequenceOf(Database database, string action)
		{
			string[] row =
				TheOneRow
				(
					database,
					String.Format("SELECT `Sequence` FROM `InstallExecuteSequence` WHERE `Action`='{0}'", action),
					String.Format("{0} action in the install execute sequence", action)
				);
			return Integer(row[0]);
		}

		[Test]
		public void NothingTheLegacyInstallerCarriedIsInThePackage()
		{
			using (Database database = OpenPackage())
			{
				List<string> fileNames = Rows(database, "SELECT `FileName` FROM `File`").Select(row => LongName(row[0])).ToList();

				Assert.Multiple
				(
					delegate
					{
						foreach (string dead in DeadFileNames)
							Assert.That(fileNames, Has.None.EqualTo(dead).IgnoreCase, String.Format("{0} is a .NET Framework installer-class leftover and nothing in the modern host writes one", dead));

						Assert.That
						(
							fileNames.Where(name => name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)),
							Is.Empty,
							"the install image is published without symbols, so a .pdb in the package means it was built from something else"
						);
					}
				);
			}
		}

		/// <summary>
		/// The third-party licence notices are in the package, in a feature no install can leave out. Most of the
		/// licences the product's components come under require their notice to accompany the binaries, so this is an
		/// obligation rather than a convenience - and an obligation two separate edits can silently drop:
		/// <c>installer\msi\Files.wxs</c> harvests the three files by pattern, and refers the group it harvests them
		/// into to one feature in <c>installer\msi\Package.wxs</c>.
		/// </summary>
		/// <remarks>
		/// <see cref="ThePackageInstallsTheInstallImage"/> would catch a file missing from the package too, as a path
		/// missing from the extracted tree - but it says nothing about which feature installs it, and a notice an
		/// install can leave out is not a notice. So the feature is the half this case is really for; it also needs no
		/// administrative install and no image on the machine, where that one reports Inconclusive without one.
		/// </remarks>
		[Test]
		public void TheThirdPartyNoticesAreInThePackageAndCannotBeDeselected()
		{
			using (Database database = OpenPackage())
			{
				Dictionary<string, List<string>> componentsOfFile = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
				foreach (string[] row in Rows(database, "SELECT `FileName`,`Component_` FROM `File`"))
				{
					List<string> components;
					if (!componentsOfFile.TryGetValue(LongName(row[0]), out components))
						componentsOfFile.Add(LongName(row[0]), components = new List<string>());
					components.Add(row[1]);
				}

				// Many-to-many: one component may be installed by several features, so the question is whether the root
				// feature is among a notice's, not which single feature owns it.
				Dictionary<string, List<string>> featuresOfComponent = new Dictionary<string, List<string>>(StringComparer.Ordinal);
				foreach (string[] row in Rows(database, "SELECT `Feature_`,`Component_` FROM `FeatureComponents`"))
				{
					List<string> features;
					if (!featuresOfComponent.TryGetValue(row[1], out features))
						featuresOfComponent.Add(row[1], features = new List<string>());
					features.Add(row[0]);
				}

				string[] rootFeature =
					TheOneRow
					(
						database,
						String.Format("SELECT `Attributes` FROM `Feature` WHERE `Feature`='{0}'", RootFeature),
						String.Format("feature \"{0}\", which is where the licence notices are installed from", RootFeature)
					);

				Assert.Multiple
				(
					delegate
					{
						// Without this bit the feature tree lets a user clear the feature, and the notices go with it.
						Assert.That
						(
							Integer(rootFeature[0]) & FeatureUIDisallowAbsent,
							Is.Not.Zero,
							String.Format("the {0} feature must not be deselectable: the third-party licence notices are installed from it, and a notice an install can leave out is not a notice (AllowAbsent=\"no\" in installer\\msi\\Package.wxs)", RootFeature)
						);

						foreach (string notice in NoticeFileNames)
						{
							List<string> components;
							if (!componentsOfFile.TryGetValue(notice, out components) || components.Count != 1)
							{
								Assert.Fail(String.Format("{0} is not in the package exactly once ({1} rows in the File table). The product installs code this project did not write, and most of its licences require this notice to be installed with it: see the NoticeFiles component group in installer\\msi\\Files.wxs", notice, components == null ? 0 : components.Count));
								continue;
							}

							List<string> features;
							featuresOfComponent.TryGetValue(components[0], out features);
							Assert.That
							(
								features,
								Contains.Item(RootFeature),
								String.Format("{0} is in the package but is not installed by the {1} feature, so an install could leave it out: see the feature the NoticeFiles component group is referenced from in installer\\msi\\Package.wxs", notice, RootFeature)
							);
						}
					}
				);
			}
		}

		[Test]
		public void ThePackageWritesNothingWhereInstanceDataLives()
		{
			using (Database database = OpenPackage())
			{
				// The package's most important promise, and a case of its own because of that: a reader looking for
				// "instance data is never removed on upgrade or uninstall" should find it under its own name rather than
				// as one assertion inside a case about what the 3.5 installer carried.
				List<string> directoryIds = Rows(database, "SELECT `Directory` FROM `Directory`").Select(row => row[0]).ToList();
				Assert.That
				(
					directoryIds,
					Has.None.EqualTo(InstanceDataStandardDirectory),
					String.Format("{0} is %ProgramData%: the package installs nothing there, which is what makes \"instance data is never removed on upgrade or uninstall\" true by construction rather than by a careful uninstall sequence", InstanceDataStandardDirectory)
				);
			}
		}

		[Test]
		public void TheServiceRegistrationMatchesServiceUtility()
		{
			using (Database database = OpenPackage())
			{
				string[] install =
					TheOneRow
					(
						database,
						"SELECT `Name`,`DisplayName`,`Description`,`ServiceType`,`StartType`,`ErrorControl`,`StartName`,`Arguments`,`Component_` FROM `ServiceInstall`",
						"service registration"
					);
				string[] control = TheOneRow(database, "SELECT `Name` FROM `ServiceControl`", "service control row, which is what starts the service on install and removes it on uninstall");

				// Windows Installer builds the service's command line from the key path of the component the registration
				// belongs to, then the Arguments column; there is no image-path column. So the program half is checked where
				// it actually lives - that component's key path file - and the arguments half in the column.
				string[] component =
					TheOneRow
					(
						database,
						String.Format("SELECT `KeyPath` FROM `Component` WHERE `Component`='{0}'", install[8]),
						String.Format("component \"{0}\" for its service registration to belong to", install[8])
					);
				string[] keyPathFile =
					TheOneRow
					(
						database,
						String.Format("SELECT `FileName` FROM `File` WHERE `File`='{0}'", component[0]),
						String.Format("file \"{0}\" as the key path of the service's component", component[0])
					);

				int errorControl = Integer(install[5]);

				Assert.Multiple
				(
					delegate
					{
						Assert.That(install[0], Is.EqualTo(ServiceRegistrationFacts.ServiceName), "service name");
						Assert.That(install[1], Is.EqualTo(ServiceRegistrationFacts.ServiceName), "display name");
						Assert.That(install[2], Is.EqualTo(ServiceRegistrationFacts.Description), "description");
						Assert.That((uint)Integer(install[3]), Is.EqualTo(ServiceRegistrationFacts.ServiceTypeOwnProcess), "service type");
						Assert.That((uint)Integer(install[4]), Is.EqualTo(ServiceRegistrationFacts.StartTypeAuto), "start type");

						// ErrorControl carries the vital bit as well as the error-control value, and that bit is the half no
						// source-level check can see: built without Vital the row reads as not vital, and an install that could
						// not register the service would then report success and leave no service behind.
						Assert.That((uint)(errorControl & ~ServiceErrorControlVital), Is.EqualTo(ServiceRegistrationFacts.ErrorControlNormal), "error control");
						Assert.That(errorControl & ServiceErrorControlVital, Is.Not.Zero, "the registration is vital: a failure to register must fail the install rather than leave no service behind");

						// A null StartName is the null ServiceUtility passes to CreateService, which the service control
						// manager reads as LocalSystem. Any spelling of an account here would be a different registration.
						Assert.That(install[6], Is.Null, "account: StartName must be unset, as ServiceUtility passes null for LocalSystem");

						Assert.That(install[7], Is.EqualTo(ServiceRegistrationFacts.DefaultImageArguments), "arguments");
						Assert.That(LongName(keyPathFile[0]), Is.EqualTo(ServiceRegistrationFacts.DefaultImageExecutableName), "the key path of the service's component, which is the program the service control manager will run");

						Assert.That(control[0], Is.EqualTo(ServiceRegistrationFacts.ServiceName), "the service the package starts and removes");
					}
				);
			}
		}

		[Test]
		public void TheServiceFeatureStandsDownOnlyWhereAnotherProductsServiceHoldsTheName()
		{
			using (Database database = OpenPackage())
			{
				// installer\msi\Service.wxs's rule: where a service already holds the name - a 3.x installation
				// registers this very name - the service feature drops to level 0 instead of reconfiguring a
				// registration this package did not make. The two negated terms are what keep that rule from being a
				// disaster, and that file says so in as many words: without them the search "turns every upgrade into a
				// silent service removal", because on an upgrade the service it finds is our own. This one row carries
				// the whole rule, and losing a term from it is one edit - so it is read here the way the upgrade range
				// is, and for the same reason.
				string[] row =
					TheOneRow
					(
						database,
						String.Format("SELECT `Level`,`Condition` FROM `Condition` WHERE `Feature_`='{0}'", ServiceFeature),
						String.Format("condition on the {0} feature, which is what makes it stand down where another product's service holds the name", ServiceFeature)
					);

				Assert.Multiple
				(
					delegate
					{
						Assert.That(Integer(row[0]), Is.Zero, "the level the condition drops the feature to, 0 being absent");
						Assert.That(row[1], Is.EqualTo(ServiceFeatureStandDownCondition), "the condition. DATAPHOR4FOUND excludes our own service on an upgrade and Installed excludes a repair or a modify; without either term the install unregisters the service the operator is upgrading. Reordering the terms is fine to follow here, dropping one is not");
					}
				);
			}
		}

		#region Extracting the package

		/// <summary>
		/// Extracts the package into <paramref name="target"/> with an administrative install, which copies the installed
		/// tree out without installing anything.
		/// </summary>
		/// <remarks>
		/// <para>
		/// It needs no elevation - measured 2026-12-01, exit code 0 from an ordinary session in 9 seconds - and changes
		/// nothing but the folder it is given. It is also the only way to see what the cabinet actually holds rather than
		/// what the File table says it should.
		/// </para>
		/// <para>
		/// NOTE: the target path's length is part of whether this works. An administrative install writes
		/// &lt;target&gt;\PFiles64\Alphora\Dataphor 4\ plus the image's own longest relative path, 95 characters, so a
		/// target much deeper than about 130 characters fails - with exit code 1603 and nothing useful on standard output,
		/// the detail being in the log. The test's own run folder under %TEMP% is around 80 characters, which leaves room;
		/// a machine whose TEMP is far deeper would see this case fail, which is why the message says so. Measured
		/// 2026-12-01: a 155-character target failed with 1603 and a 38-character one succeeded.
		/// </para>
		/// <para>
		/// NOTE: accepted tradeoff - installer-test's review weighed measuring the target's length and reporting
		/// Inconclusive instead, and kept the failure. An Inconclusive would also swallow a genuine extraction failure
		/// that happened to be on a deep machine, and the message below already names the cause; revisit if this case
		/// ever actually fails on a developer's machine for its path length rather than for the package.
		/// </para>
		/// <para>
		/// The arguments are a command line rather than an argument list, because msiexec reads property assignments off
		/// the raw command line and wants the value quoted where it contains a space - which .NET's argument-list quoting
		/// would escape rather than pass through. The paths here are the test's own and contain no quotes.
		/// </para>
		/// </remarks>
		private static void AdministrativeInstall(string msi, string target, string logPath)
		{
			string arguments =
				String.Format
				(
					"/a \"{0}\" /qn /l*v \"{1}\" TARGETDIR=\"{2}\"",
					msi,
					logPath,
					Path.TrimEndingDirectorySeparator(target)
				);

			ProcessStartInfo start = new ProcessStartInfo("msiexec", arguments);
			start.UseShellExecute = false;
			start.CreateNoWindow = true;

			using (Process process = Process.Start(start))
			{
				process.WaitForExit();
				Assert.That
				(
					process.ExitCode,
					Is.Zero,
					String.Format("msiexec {0} returned {1}. The log is at \"{2}\"; 1603 with a long target path is Windows Installer's own path-length limit rather than anything about the package.", arguments, process.ExitCode, logPath)
				);
			}
		}

		/// <summary>Every file under <paramref name="root"/>, by its path relative to it with forward slashes, with its length.</summary>
		/// <remarks>
		/// Symbol files are left out of both sides of the comparison deliberately. The install image is published without
		/// them, so this excludes nothing today; it is here so that an image that did carry them fails the case that is
		/// about symbols in the package rather than this one, which is about the package and the image agreeing.
		/// </remarks>
		private static Dictionary<string, long> FilesUnder(string root)
		{
			Dictionary<string, long> result = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
			foreach (string path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
			{
				if (path.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase))
					continue;
				result.Add(Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/'), new FileInfo(path).Length);
			}
			return result;
		}

		/// <summary>The folders every one of the given relative paths begins with, as one <c>a/b/c</c> string.</summary>
		private static string CommonFolderPrefix(List<string> paths)
		{
			string[] candidate = paths[0].Split('/');
			int length = candidate.Length - 1;	// the file name is not a folder
			foreach (string path in paths)
			{
				string[] parts = path.Split('/');
				length = Math.Min(length, parts.Length - 1);
				for (int index = 0; index < length; index++)
					if (!String.Equals(parts[index], candidate[index], StringComparison.OrdinalIgnoreCase))
					{
						length = index;
						break;
					}
			}
			return String.Join("/", candidate.Take(length));
		}

		/// <summary>Reports every path and every size on which the two trees differ.</summary>
		private static void CompareTrees(Dictionary<string, long> image, Dictionary<string, long> package, string imageDirectory, string installedUnder)
		{
			StringBuilder differences = new StringBuilder();
			int reported = 0;
			foreach (string path in image.Keys.Union(package.Keys).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
			{
				long imageLength;
				long packageLength;
				bool inImage = image.TryGetValue(path, out imageLength);
				bool inPackage = package.TryGetValue(path, out packageLength);
				if (inImage && inPackage && imageLength == packageLength)
					continue;

				// A harvest that stopped harvesting puts hundreds of paths in here; the first twenty say which folder it was.
				if (++reported > 20)
				{
					differences.AppendLine("    ... and more");
					break;
				}

				if (!inPackage)
					differences.AppendLine(String.Format("    missing from the package: {0}", path));
				else if (!inImage)
					differences.AppendLine(String.Format("    in the package and not in the image: {0}", path));
				else
					differences.AppendLine(String.Format("    {0}: {1} bytes in the image, {2} in the package", path, imageLength, packageLength));
			}

			Assert.That
			(
				differences.Length,
				Is.Zero,
				String.Format
				(
					"The package does not install the install image. It installs {0} files under {1} and the image at \"{2}\" holds {3}:{4}{5}",
					package.Count,
					installedUnder,
					imageDirectory,
					image.Count,
					Environment.NewLine,
					differences
				)
			);
		}

		#endregion
	}
}
