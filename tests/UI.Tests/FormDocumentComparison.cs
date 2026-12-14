/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

// Only the two namespace constants a form document uses and the name comparison are wanted from BOP here; the client's
// own Serializer and Deserializer, which share BOP's names, belong to the fixtures that save and load.
using Persistence = Alphora.Dataphor.BOP.Persistence;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// Two form documents compared as trees, reporting every difference rather than the first.
	/// <see cref="FormDocumentRoundTripTest"/> compares a document with what a designer save gives back for it, and
	/// <see cref="FormActivationRoundTripTest"/> compares a save of a dormant node tree with a save of the same tree
	/// started - the same comparison, over different pairs, so it lives here rather than in either fixture.
	/// </summary>
	/// <remarks>
	/// The strings reported are part of the contract: <see cref="FormDocumentRoundTripTest"/>'s recorded-difference
	/// table asserts on exact difference lines, so rewording one of these turns every recorded entry into a failure.
	/// </remarks>
	internal static class FormDocumentComparison
	{
		/// <summary>
		/// Two elements are compared for the same name, the same set of attributes with the same values, the same text,
		/// and the same children in the same order, recursively. Deliberately not compared: attribute order, the
		/// whitespace between elements, empty-element spelling and the XML declaration, all of which belong to the
		/// writer and say nothing about the form. Every difference found is appended rather than thrown, so that one run
		/// reports everything a document loses rather than its first loss.
		/// </summary>
		public static void CompareElements(XElement original, XElement saved, string path, List<string> differences)
		{
			if (!Persistence.XNamesEqual(original.Name, saved.Name))
			{
				// Nothing below a renamed element is comparable: a search written back as a grid would otherwise report
				// every attribute of both as lost and added.
				differences.Add(String.Format("{0}: written back as <{1}>", path, Describe(saved.Name)));
				return;
			}

			CompareAttributes(original, saved, path, differences);
			CompareText(original, saved, path, differences);

			List<XElement> originalChildren = original.Elements().ToList();
			List<XElement> savedChildren = saved.Elements().ToList();
			int shared = Math.Min(originalChildren.Count, savedChildren.Count);
			for (int index = 0; index < shared; index++)
				CompareElements(originalChildren[index], savedChildren[index], DescribeChild(path, originalChildren[index], index), differences);
			for (int index = shared; index < originalChildren.Count; index++)
				differences.Add(String.Format("{0}: the child {1} is not written back", path, DescribeChild(String.Empty, originalChildren[index], index)));
			for (int index = shared; index < savedChildren.Count; index++)
				differences.Add(String.Format("{0}: a child {1} is added", path, DescribeChild(String.Empty, savedChildren[index], index)));
		}

		private static void CompareAttributes(XElement original, XElement saved, string path, List<string> differences)
		{
			foreach (XAttribute attribute in original.Attributes())
			{
				XAttribute written = saved.Attribute(attribute.Name);
				if (written == null)
					differences.Add(String.Format("{0}: the attribute {1}=\"{2}\" is lost", path, Describe(attribute.Name), attribute.Value));
				else if (!String.Equals(attribute.Value, written.Value, StringComparison.Ordinal))
					differences.Add(String.Format("{0}: the attribute {1} is written back as \"{2}\" rather than \"{3}\"", path, Describe(attribute.Name), written.Value, attribute.Value));
			}
			foreach (XAttribute attribute in saved.Attributes())
				if (original.Attribute(attribute.Name) == null)
					differences.Add(String.Format("{0}: the attribute {1}=\"{2}\" is added", path, Describe(attribute.Name), attribute.Value));
		}

		/// <summary>
		/// The text an element carries, which a save cannot preserve: BOP reads attributes and child elements only
		/// (<c>Deserializer.ReadObject</c> looks at nothing else), so an element's text is dropped the moment the
		/// document is loaded and there is nothing left to write. No document in the corpus carries any - measured over
		/// all 52 - and this is what notices the first one that does, rather than passing it silently.
		/// </summary>
		private static void CompareText(XElement original, XElement saved, string path, List<string> differences)
		{
			string originalText = OwnText(original);
			string savedText = OwnText(saved);
			if (!String.Equals(originalText, savedText, StringComparison.Ordinal))
				differences.Add(String.Format("{0}: the text \"{1}\" is written back as \"{2}\"", path, originalText, savedText));
		}

		/// <summary>
		/// An element's own text, which is every text node directly under it joined, trimmed: the whitespace an indenting
		/// writer puts between child elements is text to XML and is not text to a form.
		/// </summary>
		private static string OwnText(XElement element)
		{
			return String.Concat(element.Nodes().OfType<XText>().Select(text => text.Value)).Trim();
		}

		/// <summary>
		/// A name as a form document spells it, the two namespaces a form document uses being written with their usual
		/// prefixes so that a failure reads like the document it is about.
		/// </summary>
		private static string Describe(XName name)
		{
			if (name.NamespaceName == Persistence.BOPNamespaceURI)
				return Persistence.BOPNamespacePrefix + ":" + name.LocalName;
			if (name.NamespaceName == XNamespace.Xmlns.NamespaceName)
				return "xmlns:" + name.LocalName;
			return name.LocalName;
		}

		/// <summary>
		/// Where an element is, as a path of element names from the root, each qualified by the <c>bop:name</c> the
		/// document gives it and by its position among its siblings when it has none. A one-line "the trees differ" is
		/// useless on a two-hundred element form; this is what makes a failure point at a place in the file.
		/// </summary>
		private static string DescribeChild(string parentPath, XElement element, int index)
		{
			XAttribute name = element.Attribute(Persistence.XmlBOPName);
			return
				String.Format
				(
					"{0}/{1}{2}",
					parentPath,
					element.Name.LocalName,
					name != null ? String.Format("({0})", name.Value) : String.Format("[{0}]", index)
				);
		}
	}
}
