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
	/// box. The C# pass below is that fix's reproduction, written as a source scan because the behaviour it prevents -
	/// a browser opening an error page - cannot be reproduced without the network. Same shape and same reason as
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
		/// <c>libraries/Frontend/Source</c> and is where derived forms are generated. The form documents are scanned by
		/// <see cref="TheRetiredDomainAppearsInAFormDocumentOnlyAsAnXmlNamespaceName"/> instead, which is the shape
		/// their scale needs. The prose under <c>docs/</c> is outside both: prose that merely names the address is
		/// allowed there - the migration notes tell an application's owner to search for it - while a prose
		/// <em>link</em> to it is an error raised by <c>tools/docs-link-check/check_links.py</c>, whose
		/// <c>RETIRED_HOSTS</c> rule covers the link destinations under the roots that checker is given.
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

		/// <summary>
		/// The three XML namespace names the retired address is the identity of, as a form document spells them: the
		/// BOP serializer's two and a DILX customization's.
		/// </summary>
		/// <remarks>
		/// These three strings may never change. Every <c>.dfd</c> and <c>.dfdx</c> document in every deployment
		/// carries one of them as the value of an <c>xmlns</c> attribute, the project's compatibility rules forbid
		/// changing the document formats, and the deserializer matches the namespace by name - so a well-meant sweep
		/// of the retired vendor address through the documents would break every form document in existence. That
		/// warning, rather than the three strings, is what this fixture exists to deliver.
		/// </remarks>
		private static readonly string[] _documentNamespaceIdentities =
		{
			"www.alphora.com/schemas/bop",
			"www.alphora.com/schemas/ibop",
			"http://www.alphora.com/schemas/dilx"
		};

		/// <summary>
		/// An <c>xmlns</c> attribute and the value it is given, so that an occurrence of the address can be asked
		/// whether it <em>is</em> a namespace declaration's value rather than merely sitting on the same line as one.
		/// </summary>
		private static readonly Regex _namespaceDeclaration =
			new Regex(@"xmlns(?::[A-Za-z0-9_.\-]+)?\s*=\s*""(?<value>[^""]*)""", RegexOptions.Compiled);

		/// <summary>
		/// In a form document or a customization, every occurrence of the retired vendor address is one of the three
		/// namespace names above, written as the whole value of an <c>xmlns</c> attribute - and never an address a
		/// node opens.
		/// </summary>
		/// <remarks>
		/// <para>
		/// A shape rule rather than a recorded list, which is what the scale forces: measured 2026-12-13 the documents
		/// hold 125 occurrences of the address across 76 files and every one is a namespace declaration, so listing
		/// them file by file would be a list nobody could maintain and a diff on every new document. Stated this way,
		/// a new <c>url="http://www.alphora.com"</c> anywhere in any document fails, and adding a document does not.
		/// </para>
		/// <para>
		/// This is the reproduction of <c>bug-a-sample-opens-a-web-page-that-is-gone</c>, which was <c>Sample05</c>
		/// seeding its <c>showlinkaction</c> and its <c>htmlbox</c> with the vendor's address, so both opened a
		/// browser error page. Written as a source scan for the same reason the C# pass above is: a browser drawing an
		/// error page cannot be reproduced without the network.
		/// </para>
		/// <para>
		/// The <c>.d4l</c> library descriptors are deliberately left out. They carry the same namespace attribute and
		/// nothing an address could hide in, so bringing them in would mean a second enumerator for no catch.
		/// </para>
		/// </remarks>
		[Test]
		public void TheRetiredDomainAppearsInAFormDocumentOnlyAsAnXmlNamespaceName()
		{
			List<string> found = new List<string>();

			foreach (string relativePath in FormDocumentCorpus.Enumerate())
			{
				string path = TestRepository.Resolve(relativePath);
				int number = 0;
				foreach (string line in File.ReadAllLines(path))
				{
					number++;
					foreach (Match match in _retiredDomain.Matches(line))
						if (!IsNamespaceDeclarationValue(line, match))
							found.Add(relativePath + "(" + number + "): " + match.Value);
				}
			}

			Assert.That(found, Is.Empty, "occurrences of the retired vendor address in a form document that are not one of the namespace names " + String.Join(", ", _documentNamespaceIdentities) + " given as the value of an xmlns attribute");
		}

		/// <summary> Whether the occurrence is the entire value of an <c>xmlns</c> attribute on the line, and that
		/// value is one of the three names the format's identity is. </summary>
		private static bool IsNamespaceDeclarationValue(string line, Match occurrence)
		{
			foreach (Match declaration in _namespaceDeclaration.Matches(line))
			{
				Group value = declaration.Groups["value"];
				// The whole value, not a substring of it: a longer address that merely starts with a namespace name is
				// an address, not an identity.
				if ((value.Index == occurrence.Index) && (value.Length == occurrence.Length))
					return Array.IndexOf(_documentNamespaceIdentities, value.Value) >= 0;
			}
			return false;
		}
	}
}
