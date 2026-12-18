/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// Where <see cref="AliasManager"/> looks for the alias list a client reaches a server through: that a process can
	/// point it at a folder of its own, by a property or by an environment variable, and that an overridden folder holds
	/// one file rather than the machine-and-user pair the default behaviour keeps.
	/// </summary>
	/// <remarks>
	/// The redirection is what lets an automated test start the shipped client at all. Without it the client resolves
	/// %ProgramData%\Alphora\Dataphor\&lt;major&gt;\Aliases.config and the user's own copy of it, and merely resolving
	/// those two paths creates both folders - machine state a test must not write, which is why the old client test
	/// project was deleted rather than fixed (known defect K18). InstanceManagerTest is the same fixture for the
	/// instance list, whose redirection this one mirrors.
	/// </remarks>
	[TestFixture]
	// Not [Parallelizable]: AliasManager is static, so each case here changes process-wide state - the override, the
	// environment variable and the loaded list - that another fixture would otherwise see mid-run.
	public class AliasManagerTest
	{
		private const string AliasName = "AliasManagerTest";

		/// <summary>Whatever the machine or the build agent had in the environment variable, so that teardown restores it exactly.</summary>
		private string _savedVariable;

		[SetUp]
		public void SaveTheRedirection()
		{
			_savedVariable = Environment.GetEnvironmentVariable(AliasManager.AliasDirectoryVariableName);
		}

		[TearDown]
		public void RestoreTheRedirection()
		{
			// The property is cleared rather than put back: its getter resolves the whole order rather than reporting what
			// was set, so there is no prior value to save, and nothing else in this assembly sets it.
			AliasManager.AliasDirectory = null;
			Environment.SetEnvironmentVariable(AliasManager.AliasDirectoryVariableName, _savedVariable);
		}

		[Test]
		public void AnExplicitAliasDirectoryBeatsTheEnvironmentVariableAndBothBeatTheDefault()
		{
			string fromVariable = TestEnvironment.NewDirectory("AliasDirectoryFromVariable");
			string fromProperty = TestEnvironment.NewDirectory("AliasDirectoryFromProperty");
			try
			{
				// The case states its own preconditions: a developer's machine or a build agent may carry the variable.
				AliasManager.AliasDirectory = null;
				Environment.SetEnvironmentVariable(AliasManager.AliasDirectoryVariableName, null);
				Assert.That(AliasManager.AliasDirectory, Is.Null, "with no override in force there is no single alias folder to name, and the machine-and-user pair must stay the default");

				Environment.SetEnvironmentVariable(AliasManager.AliasDirectoryVariableName, fromVariable);
				Assert.That(AliasManager.AliasDirectory, Is.EqualTo(fromVariable), "the environment variable did not redirect the alias directory");

				AliasManager.AliasDirectory = fromProperty;
				Assert.That(AliasManager.AliasDirectory, Is.EqualTo(fromProperty), "a value set in the process must win over whatever the environment happens to carry");

				AliasManager.AliasDirectory = null;
				Assert.That(AliasManager.AliasDirectory, Is.EqualTo(fromVariable), "clearing the property must return to resolving the variable, which is how a test restores what it changed");
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(fromVariable);
				TestEnvironment.TryDeleteDirectory(fromProperty);
			}
		}

		[Test]
		public void ASavedAliasListIsReadBackFromTheOverriddenDirectoryAsOneFile()
		{
			string directory = TestEnvironment.NewDirectory(nameof(ASavedAliasListIsReadBackFromTheOverriddenDirectoryAsOneFile));
			try
			{
				Environment.SetEnvironmentVariable(AliasManager.AliasDirectoryVariableName, null);
				AliasManager.AliasDirectory = directory;

				AliasManager.Load();
				Assert.That(AliasManager.Aliases.HasAlias(AliasName), Is.False, "the override points at a folder with no alias list, so nothing should have loaded");

				ConnectionAlias alias = new ConnectionAlias();
				alias.Name = AliasName;
				alias.InstanceName = "AliasManagerTestInstance";
				alias.HostName = "127.0.0.1";
				alias.OverridePortNumber = 65000;

				AliasConfiguration configuration = new AliasConfiguration();
				configuration.Aliases.Add(alias);
				configuration.DefaultAliasName = AliasName;
				AliasManager.SaveConfiguration(configuration);

				// The single-file rule: a private configuration has no machine level to write beside the user one, and the
				// machine-level save path deliberately swallows UnauthorizedAccessException, which has nothing to do here.
				Assert.That
				(
					Directory.GetFiles(directory),
					Is.EqualTo(new string[] { Path.Combine(directory, AliasManager.AliasConfigurationFileName) }),
					"an overridden alias directory must hold exactly one alias file"
				);

				// Loaded again rather than read from the list still in memory: what is being shown is that the redirection
				// reaches the file, which is what starting the shipped client against a private configuration depends on.
				AliasManager.Load();
				Assert.That(AliasManager.Aliases.HasAlias(AliasName), Is.True, "the alias saved into the overridden folder was not read back from it");
				Assert.That(AliasManager.DefaultAliasName, Is.EqualTo(AliasName), "the default alias name was not read back from the overridden folder");

				ConnectionAlias loaded = AliasManager.Aliases.GetAlias(AliasName) as ConnectionAlias;
				Assert.That(loaded, Is.Not.Null, "the alias came back as something other than a connection alias");
				Assert.That(loaded.HostName, Is.EqualTo(alias.HostName));
				Assert.That(loaded.InstanceName, Is.EqualTo(alias.InstanceName));
				Assert.That(loaded.OverridePortNumber, Is.EqualTo(alias.OverridePortNumber));
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		/// <summary>
		/// A setting left at its default is not written into the alias file, and one that is set is: which is what keeps
		/// an alias file written by this release readable by an earlier one unless the new setting is actually used, and
		/// keeps an existing alias file from changing shape when a client merely saves it.
		/// </summary>
		/// <remarks>
		/// <c>ServerCertificateName</c> is the subject because it is the newest of these settings and the first whose
		/// absence from an older release's file has to mean something (an empty name, so no server-name check of its own).
		/// Nothing a type or the compiler enforces decides this - it is BOP reading the <c>[DefaultValue]</c> attribute -
		/// and the file is a compatibility surface, so it is asserted against the file's own text.
		/// </remarks>
		[Test]
		public void ACertificateNameIsWrittenToTheAliasFileOnlyWhenItIsSet()
		{
			string directory = TestEnvironment.NewDirectory(nameof(ACertificateNameIsWrittenToTheAliasFileOnlyWhenItIsSet));
			try
			{
				Environment.SetEnvironmentVariable(AliasManager.AliasDirectoryVariableName, null);
				AliasManager.AliasDirectory = directory;
				// Saving needs a list loaded first, which an empty folder supplies as an empty one.
				AliasManager.Load();

				ConnectionAlias alias = new ConnectionAlias();
				alias.Name = AliasName;
				alias.InstanceName = "AliasManagerTestInstance";
				alias.HostName = "127.0.0.1";
				alias.OverridePortNumber = 65000;

				AliasConfiguration configuration = new AliasConfiguration();
				configuration.Aliases.Add(alias);
				configuration.DefaultAliasName = AliasName;

				AliasManager.SaveConfiguration(configuration);
				string file = Path.Combine(directory, AliasManager.AliasConfigurationFileName);
				Assert.That(File.ReadAllText(file), Does.Not.Contain("servercertificatename"), "An alias with no certificate name wrote the setting anyway, so every existing alias file changes shape on its next save.");

				alias.ServerCertificateName = "certificate.example.com";
				AliasManager.SaveConfiguration(configuration);
				Assert.That(File.ReadAllText(file), Does.Contain("certificate.example.com"), "An alias with a certificate name did not write it, so the setting would not survive a save.");

				AliasManager.Load();
				Assert.That(((ConnectionAlias)AliasManager.Aliases.GetAlias(AliasName)).ServerCertificateName, Is.EqualTo("certificate.example.com"), "The certificate name did not come back out of the file.");
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}
	}
}
