/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace Alphora.Dataphor.BOP
{
	/// <summary> A child element a deserialization could not read, with the position it had among its siblings. </summary>
	public class UnreadElement
	{
		public UnreadElement(int index, XElement element)
		{
			Index = index;
			Element = element;
		}

		/// <summary> The element's position among its parent element's children in the document that was read. </summary>
		public int Index;

		public XElement Element;
	}

	/// <summary>
	/// The attributes and child elements of a BOP document that a deserialization could not read, each held against the
	/// object instance whose element carried it, so that a serialization of those same instances can write them back.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <see cref="Deserializer"/> is lenient on purpose: an element whose class this installation does not have, an
	/// attribute no member matches, and an attribute naming an object the document does not contain are each put in
	/// <see cref="Persistence.Errors"/> rather than thrown, so that a document still loads. The tree it builds is then
	/// all a serialization has to write from, so a save writes a *smaller* document than the one that was read - which
	/// in the form designer deletes an application's own elements out of its own form, silently. This store is what lets
	/// a save write back everything the load read, whether or not the load understood it.
	/// </para>
	/// <para>
	/// Keyed by instance and by reference identity, never by a position in the document. Correlating positions between
	/// the document that was read and the one being written needs a <c>bop:name</c>, which not every element has, and it
	/// would resurrect content the user deliberately deleted between the two. With instance keying a deleted instance is
	/// simply never visited by the serializer, so its unread content is never written - which is exactly right.
	/// </para>
	/// </remarks>
	public class UnreadContent
	{
		private class Entry
		{
			public readonly List<XAttribute> Attributes = new List<XAttribute>();
			public readonly List<UnreadElement> Elements = new List<UnreadElement>();
		}

		private static readonly XAttribute[] _noAttributes = new XAttribute[0];
		private static readonly UnreadElement[] _noElements = new UnreadElement[0];

		/// <remarks>
		/// A <see cref="ConditionalWeakTable{TKey, TValue}"/> rather than a <see cref="Dictionary{TKey, TValue}"/>: it
		/// keys on reference identity without consulting the instance's own <c>Equals</c>, and it does not keep an
		/// instance alive once whoever owns it has let it go - a node the designer has deleted and disposed should not be
		/// held for the life of the designer window.
		/// </remarks>
		private readonly ConditionalWeakTable<object, Entry> _entries = new ConditionalWeakTable<object, Entry>();

		/// <summary> Keeps an attribute that could not be read, against the instance whose element carries it. </summary>
		public void Add(object instance, XAttribute attribute)
		{
			// A copy, because the document being read is transient and because ConstructInstance works on a clone of the
			// element whose attributes it removes as it consumes them.
			_entries.GetValue(instance, key => new Entry()).Attributes.Add(new XAttribute(attribute));
		}

		/// <summary> Keeps a child element that could not be read, against the instance whose element carries it. </summary>
		/// <param name="index"> The element's position among its parent element's children in the document being read. </param>
		public void Add(object instance, XElement element, int index)
		{
			_entries.GetValue(instance, key => new Entry()).Elements.Add(new UnreadElement(index, new XElement(element)));
		}

		/// <summary>
		/// Adds everything another store holds to this one, for a caller that adds newly read instances to a tree it
		/// already has a store for.
		/// </summary>
		/// <remarks>
		/// For stores of different instances, which two deserializations that each created their own instances always
		/// are. An instance held by both is an <see cref="ArgumentException"/>: there is no telling how its elements'
		/// positions in one document relate to those in the other.
		/// </remarks>
		public void Merge(UnreadContent other)
		{
			foreach (KeyValuePair<object, Entry> entry in other._entries)
				_entries.Add(entry.Key, entry.Value);
		}

		/// <summary> The attributes of this instance's element that could not be read, in the order the document had them. </summary>
		public IEnumerable<XAttribute> AttributesFor(object instance)
		{
			Entry entry;
			return _entries.TryGetValue(instance, out entry) ? (IEnumerable<XAttribute>)entry.Attributes : _noAttributes;
		}

		/// <summary> The children of this instance's element that could not be read, in ascending position order. </summary>
		public IEnumerable<UnreadElement> ElementsFor(object instance)
		{
			Entry entry;
			return _entries.TryGetValue(instance, out entry) ? (IEnumerable<UnreadElement>)entry.Elements : _noElements;
		}
	}
}
