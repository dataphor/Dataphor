/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System.Reflection;

using NUnit.Framework;

using Alphora.Dataphor.Frontend.Client;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The client-neutral Frontend assembly's resources, which it looks up at run time by a hard-coded base name rather
	/// than through the build, so that a renamed resource is a silent failure and not a compile error. Same subject and
	/// same reason as <see cref="ControlResourceTest"/>, one assembly over.
	/// </summary>
	/// <remarks>
	/// There is nothing here about <c>Strings.resources</c> beyond its name: that resource set is empty - no data
	/// entries in Strings.resx, no generated members in Strings.Designer.cs, and no use of the class anywhere in the
	/// assembly - so the only text to read back is the exception messages.
	/// </remarks>
	[TestFixture]
	public class FrontendClientResourceTest
	{
		private static Assembly FrontendClientAssembly => typeof(INode).Assembly;

		/// <summary>
		/// The two names the legacy project produced. Both are the plain root-namespace-plus-file-name form; neither
		/// resource carried DependentUpon metadata, which is what would make one take a class's name instead.
		/// </summary>
		private static readonly string[] _expectedManifestResourceNames =
		{
			"Alphora.Dataphor.Frontend.Client.ClientException.resources",
			"Alphora.Dataphor.Frontend.Client.Strings.resources"
		};

		[Test]
		public void TheManifestResourceNamesAreTheLegacyOnes()
		{
			Assert.That(FrontendClientAssembly.GetManifestResourceNames(), Is.EquivalentTo(_expectedManifestResourceNames));
		}

		/// <summary>
		/// ClientException looks its text up by the hard-coded base name Alphora.Dataphor.Frontend.Client.ClientException,
		/// so a renamed resource would leave every error the Frontend client raises carrying the missing-resource
		/// fallback rather than its message.
		/// </summary>
		[Test]
		public void AClientExceptionCarriesItsMessage()
		{
			Assert.That
			(
				new ClientException(ClientException.Codes.SourceNotEnabled).Message,
				Is.EqualTo("Source must be enabled to perform this operation.")
			);
		}
	}
}
