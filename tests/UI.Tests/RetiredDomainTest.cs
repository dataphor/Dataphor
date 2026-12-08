/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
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
	/// The recorded list matters more than the links do. Every remaining occurrence is an XML namespace
	/// <em>identity</em> rather than an address: every <c>.dfd</c>, <c>.dfdx</c> and <c>.d4l</c> document in every
	/// deployment carries one, the project's compatibility rules forbid changing those formats, and so a well-meant
	/// sweep of the retired address - exactly the sweep that fix performed - would break every form document in
	/// existence. Recording them here is how the next such sweep meets the warning instead of the strings. The two in
	/// the derived-form builder are the sharpest of them: that is the product <em>writing</em> the namespace into a
	/// document it generates, so a sweep there would be invisible until a derived form failed to load.
	/// </para>
	/// <para>
	/// A fourth such identity is outside any scan of C#: <c>http://www.alphora.com/schemas/nodetypes</c>, the element
	/// a <c>.dnt</c> node-type document is served inside, is built as a string by <c>Frontend.GetNodeTypes</c> in the
	/// Frontend library's own D4 (<c>libraries/Frontend/Documents/Register.d4</c> and its upgrade script). It is named
	/// here because the warning is what the next sweep needs, and nothing mechanical will give it.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class RetiredDomainTest
	{
		/// <summary>
		/// The product's own C#, which is not all under <c>src</c>: the Frontend library's server half is compiled from
		/// <c>libraries/Frontend/Source</c> and is where derived forms are generated. The samples' documents and the
		/// prose under <c>docs/</c> also name the address and are deliberately outside this scan: each is content a
		/// reader judges rather than something the product opens, and what should replace it is a question of its own.
		/// </summary>
		/// <remarks>
		/// NOTE: C# only, because that is where an address something opens can hide. A URL written into a
		/// <c>.resx</c>, an <c>app.config</c> or a <c>.d4l</c> under these roots would not be seen; if one ever is,
		/// widen the pattern of <see cref="Sources"/> rather than adding a second fixture.
		/// </remarks>
		private static readonly string[] _sourceRoots = { "src", "libraries" };

		/// <summary>
		/// The retired address with whatever unquoted, unspaced text surrounds it, so that what is reported is the whole
		/// address or namespace name rather than the bare domain.
		/// </summary>
		/// <remarks>
		/// The word boundary after <c>com</c> is load-bearing: without it this matches <c>Alphora.Common</c>, the
		/// namespace of the WCF helpers under <c>src/protocol/Common</c>, in nine files that hold no address at all.
		/// Requiring a scheme instead would be the wrong fix - it misses a displayed address written with none, as the
		/// About box's first link was, and it misses four of the five namespace names below, which is the part of the
		/// recorded list that carries the warning.
		/// </remarks>
		private static readonly Regex _retiredDomain =
			new Regex(@"[^\s""']*alphora\.com\b[^\s""']*", RegexOptions.IgnoreCase | RegexOptions.Compiled);

		/// <summary>
		/// Where the address is allowed to stay, as <c>path: what was found</c>. All five are XML namespace names - the
		/// identity of the BOP serializer's two namespaces and of a DILX document's, and the BOP one twice more in the
		/// derived-form builder, which writes it into every document it generates - which existing documents carry and
		/// which therefore may never change; the remarks above say what changing one would cost.
		/// </summary>
		/// <remarks>
		/// The builder appears twice because the namespace is in a comment quoting the document shape it produces and
		/// again in the <c>SetAttribute</c> call that writes it. Both are recorded rather than collapsed: the point of
		/// asserting this both ways is that one of them disappearing is a diff here.
		/// </remarks>
		private static readonly string[] _namespaceIdentities =
		{
			"libraries/Frontend/Source/Production/DocumentBuilder.cs: www.alphora.com/schemas/bop",
			"libraries/Frontend/Source/Production/DocumentBuilder.cs: www.alphora.com/schemas/bop",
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
						found.Add(TestRepository.RelativePath(path) + ": " + match.Value);

			Assert.That(found, Is.EquivalentTo(_namespaceIdentities), "occurrences of the retired vendor address in the C# under " + String.Join(" and ", _sourceRoots));
		}

		private static IEnumerable<string> Sources()
		{
			return TestRepository.CheckedInSources(_sourceRoots);
		}
	}
}
