/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using NUnit.Framework;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The address of the vendor that used to sell this product appears in the source only where it is an XML namespace
	/// name that every existing document carries, and never as an address anything opens.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The company is gone and nothing answers at its address: measured 2026-12-08, the apex and <c>www</c> redirect to
	/// their secure form, which fails the handshake with no certificate at all, and <c>docs.</c> and <c>news.</c> accept
	/// no connection on any port tried. So a link pointing there takes a reader to a browser error, which is what
	/// <c>bug-help-menu-links-point-at-a-dead-domain</c> removed from the development environment's Help menu and About
	/// box. This pass is that fix's reproduction, written as a source scan because the behaviour it prevents - a browser
	/// opening an error page - cannot be reproduced without the network. Same shape and same reason as
	/// <see cref="HardCodedResourceNameTest"/>: the sources as checked in, with the exceptions recorded and asserted
	/// both ways, so that one appearing <em>or disappearing</em> is a diff here.
	/// </para>
	/// <para>
	/// The recorded list matters more than the links do. The three remaining occurrences are XML namespace
	/// <em>identities</em> rather than addresses: every <c>.dfd</c>, <c>.dfdx</c> and <c>.d4l</c> document in every
	/// deployment carries them, the project's compatibility rules forbid changing those formats, and so a well-meant
	/// sweep of the retired address - exactly the sweep that fix performed - would break every form document in
	/// existence. Recording them here is how the next such sweep meets the warning instead of the strings.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class RetiredDomainTest
	{
		/// <summary>
		/// The product's own source. The samples' documents and the prose under <c>docs/</c> also name the address and
		/// are deliberately outside this scan: each is content a reader judges rather than something the product opens,
		/// and what should replace it is a question of its own.
		/// </summary>
		private const string SourceRoot = "src";

		/// <summary>
		/// The retired address with whatever unquoted, unspaced text surrounds it, so that what is reported is the whole
		/// address or namespace name rather than the bare domain.
		/// </summary>
		/// <remarks>
		/// The word boundary after <c>com</c> is load-bearing: without it this matches <c>Alphora.Common</c>, the
		/// namespace of the WCF helpers under <c>src/protocol/Common</c>, in nine files that hold no address at all.
		/// Requiring a scheme instead would be the wrong fix - it misses a displayed address written with none, as the
		/// About box's first link was, and it misses two of the three namespace names below, which is the half of the
		/// recorded list that carries the warning.
		/// </remarks>
		private static readonly Regex _retiredDomain =
			new Regex(@"[^\s""']*alphora\.com\b[^\s""']*", RegexOptions.IgnoreCase | RegexOptions.Compiled);

		/// <summary>
		/// Where the address is allowed to stay, as <c>path: what was found</c>. All three are XML namespace names - the
		/// identity of the BOP serializer's two namespaces and of a DILX document's - which existing documents carry and
		/// which therefore may never change; the remarks above say what changing one would cost.
		/// </summary>
		private static readonly string[] _namespaceIdentities =
		{
			"src/engine/Base/BOP/Dilx.cs: http://www.alphora.com/schemas/dilx",
			"src/engine/Base/BOP/Inheritance.cs: www.alphora.com/schemas/ibop",
			"src/engine/Base/BOP/Persistence.cs: www.alphora.com/schemas/bop"
		};

		[Test]
		public void TheRetiredDomainAppearsOnlyAsAnXmlNamespaceName()
		{
			List<string> found = new List<string>();

			foreach (string path in Sources())
				foreach (string line in File.ReadAllLines(path))
					foreach (Match match in _retiredDomain.Matches(line))
						found.Add(RepositoryRelative(path) + ": " + match.Value);

			Assert.That(found, Is.EquivalentTo(_namespaceIdentities), "occurrences of the retired vendor address under " + SourceRoot);
		}

		/// <summary> Sources as checked in: a build output under obj or bin is a copy and would be counted twice. </summary>
		private static IEnumerable<string> Sources()
		{
			char separator = Path.DirectorySeparatorChar;
			return
				Directory.EnumerateFiles(TestRepository.Resolve(SourceRoot), "*.cs", SearchOption.AllDirectories)
					.Where(path => !path.Contains(separator + "obj" + separator) && !path.Contains(separator + "bin" + separator))
					.OrderBy(path => path, StringComparer.Ordinal);
		}

		private static string RepositoryRelative(string path)
		{
			return Path.GetRelativePath(TestRepository.Directory, path).Replace(Path.DirectorySeparatorChar, '/');
		}
	}
}
