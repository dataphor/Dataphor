/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// Which files the server names when a client asks what it needs in order to create an object of a class it has not got.
	/// A desktop client holds a small engine of its own; when that engine meets an unknown class it asks the server for the
	/// files of the class's library, downloads them into a cache folder beside the client and loads them. The answer has to
	/// carry the files of every library that library requires as well, and in an order that puts a library's requisites ahead
	/// of it once the caller has reversed the list.
	/// </summary>
	/// <remarks>
	/// Server.GetFileNames used to read the files of the library it was called with rather than the one its walk had reached,
	/// so a required library's files were collected over and over as the root's and then discarded by the de-duplication; the
	/// client was never told to fetch them. See bug-client-assembly-download-skips-required-libraries.
	///
	/// No library here needs a registered class: GetFileNames is handed a library and never looks at a class - resolving the
	/// class to its library is RemoteServerProcess.GetFileNames' half of the work - so a library with a requisite and a file
	/// marked for the client environment is the whole scenario. LibraryLoadingProbe is such a library already; the rest are
	/// made from D4, which is also how an application would make them.
	///
	/// The subject is which files the server names, not the assembly resolver that loads them once they arrive, which is
	/// LibraryLoadingTest's.
	/// </remarks>
	[TestFixture]
	public class ClientFileNamesTest : InProcessTestFixture
	{
		protected override string[] Libraries => new[] { "LibraryLoadingProbe" };

		/// <summary>What the shipped Windows client sends as its environment; see Frontend.ClientTypes in the Frontend library's Register document.</summary>
		private const string ClientEnvironment = "WindowsClient";

		/// <summary>
		/// The files of a library the root requires are named for the client. LibraryLoadingProbe's assembly is marked for both
		/// the server and the client environment, and the root library declares no file of its own, so the probe's assembly is
		/// the whole answer - and was missing from it altogether before the fix.
		/// </summary>
		[Test]
		public void TestARequiredLibrarysFilesAreNamed()
		{
			// One statement builds the scenario: an insert into LibraryRequisites creates the library it names when the catalog
			// has not got it, and leaves it unregistered, which is all this question needs.
			Instance.ExecuteScript("insert table { row { 'FileDownloadRoot' Library_Name, 'LibraryLoadingProbe' Required_Library_Name } } into System.LibraryRequisites;");

			ServerFileInfos fileInfos = GetFileNames("FileDownloadRoot");

			Assert.That(fileInfos.Count, Is.EqualTo(1));
			Assert.That(fileInfos[0].LibraryName, Is.EqualTo("LibraryLoadingProbe"));
			Assert.That(fileInfos[0].FileName, Is.EqualTo("Alphora.Dataphor.Diagnostics.LibraryLoadingProbe.dll"));
			Assert.That(fileInfos[0].IsDotNetAssembly, Is.True);
			Assert.That(fileInfos[0].ShouldRegister, Is.True);
		}

		/// <summary>
		/// A library reachable both directly from the root and through a sibling that requires it is loaded before that sibling.
		/// DownloadRoot requires DownloadLow and then DownloadMid, and DownloadMid requires DownloadLow as well, so a walk that
		/// took DownloadLow at the shallower of its two positions would have the client load mid.txt before low.txt.
		/// </summary>
		[Test]
		public void TestASharedRequisiteIsNamedAfterEverythingThatRequiresIt()
		{
			Instance.ExecuteScript(@"
				CreateLibrary(LibraryDescriptor('DownloadLow'));
				insert table { row { 'DownloadLow' Library_Name, 'low.txt' FileName, false IsAssembly } } into System.LibraryFiles;
				insert table { row { 'DownloadLow' Library_Name, 'low.txt' LibraryFile_FileName, 'WindowsClient' Environment } } into System.LibraryFileEnvironments;

				CreateLibrary(LibraryDescriptor('DownloadMid'));
				insert table { row { 'DownloadMid' Library_Name, 'mid.txt' FileName, false IsAssembly } } into System.LibraryFiles;
				insert table { row { 'DownloadMid' Library_Name, 'mid.txt' LibraryFile_FileName, 'WindowsClient' Environment } } into System.LibraryFileEnvironments;
				insert table { row { 'DownloadMid' Library_Name, 'DownloadLow' Required_Library_Name } } into System.LibraryRequisites;

				CreateLibrary(LibraryDescriptor('DownloadRoot'));
				insert table { row { 'DownloadRoot' Library_Name, 'DownloadLow' Required_Library_Name } } into System.LibraryRequisites;
				insert table { row { 'DownloadRoot' Library_Name, 'DownloadMid' Required_Library_Name } } into System.LibraryRequisites;
			");

			WriteLibraryFile("DownloadLow", "low.txt");
			WriteLibraryFile("DownloadMid", "mid.txt");

			ServerFileInfos fileInfos = GetFileNames("DownloadRoot");

			// RemoteServerProcess.GetFileNames reverses this before the client sees it, so the server's answer has to be the
			// load order backwards: mid.txt first here is low.txt first at the client.
			Assert.That(fileInfos.Select(fileInfo => fileInfo.FileName).ToArray(), Is.EqualTo(new[] { "mid.txt", "low.txt" }));
			Assert.That(fileInfos.Select(fileInfo => fileInfo.LibraryName).ToArray(), Is.EqualTo(new[] { "DownloadMid", "DownloadLow" }));
		}

		/// <summary>
		/// A required library that declares a file which is not on disk fails the request rather than being passed over. The
		/// server reads every file it names - for its write time, and for whether it is an assembly - so a client cannot be
		/// sent a file the server has not got. This is the half of the fix a deployment can notice: before it, a required
		/// library's files were never read at all, so a missing one went unmentioned and the client got a short answer. See
		/// the entry in docs/migration-notes/catalog-and-libraries.md.
		/// </summary>
		[Test]
		public void TestARequiredLibrarysMissingFileFailsTheRequest()
		{
			Instance.ExecuteScript(@"
				CreateLibrary(LibraryDescriptor('MissingFileLow'));
				insert table { row { 'MissingFileLow' Library_Name, 'absent.txt' FileName, false IsAssembly } } into System.LibraryFiles;
				insert table { row { 'MissingFileLow' Library_Name, 'absent.txt' LibraryFile_FileName, 'WindowsClient' Environment } } into System.LibraryFileEnvironments;

				CreateLibrary(LibraryDescriptor('MissingFileRoot'));
				insert table { row { 'MissingFileRoot' Library_Name, 'MissingFileLow' Required_Library_Name } } into System.LibraryRequisites;
			");

			// absent.txt is deliberately not written: the library folder exists, the descriptor names the file, the file does not.
			Assert.Throws<FileNotFoundException>(() => GetFileNames("MissingFileRoot"));
		}

		/// <summary>Server.GetFileNames for the named library and the client environment.</summary>
		/// <remarks>
		/// Reached by reflection because the method is internal to the server assembly and the repository has no
		/// InternalsVisibleTo convention to use instead - the precedent CompiledScalarExpressionTest and ReplCommand both cite
		/// for the members they reach this way. Widening it would put a client-download question on the server's public surface.
		/// The exception the method raises is rethrown as itself rather than inside the TargetInvocationException reflection
		/// wraps it in, so that a case asserting a failure names the failure the server actually produces.
		/// </remarks>
		private ServerFileInfos GetFileNames(string libraryName)
		{
			MethodInfo method = typeof(Server).GetMethod("GetFileNames", BindingFlags.Instance | BindingFlags.NonPublic);
			Assert.That(method, Is.Not.Null, "Server.GetFileNames has moved; this fixture can no longer ask what files a client is told to fetch");
			Schema.Library library = Instance.Server.Catalog.Libraries[libraryName];
			try
			{
				return (ServerFileInfos)method.Invoke(Instance.Server, new object[] { library, ClientEnvironment });
			}
			catch (TargetInvocationException exception)
			{
				ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
				throw;
			}
		}

		/// <summary>Writes a line of text into the named library's folder as the named file.</summary>
		/// <remarks>
		/// A declared file has to be on disk: GetFileNames reads every file it names, for its write time and for whether it is
		/// an assembly, and AssemblyName.GetAssemblyName on a path that is not there throws. Text is enough - FileUtility.IsAssembly
		/// reports it as not an assembly, which is what it is - and nothing loads these two, their descriptors saying so.
		/// </remarks>
		private void WriteLibraryFile(string libraryName, string fileName)
		{
			File.WriteAllText(Path.Combine(Instance.Directory, TestServerInstance.LibrariesFolderName, libraryName, fileName), "Not an assembly." + Environment.NewLine);
		}
	}
}
