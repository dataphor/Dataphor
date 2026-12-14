/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

using NUnit.Framework;

using Alphora.Dataphor.BOP;
using Alphora.Dataphor.Frontend.Client;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>One setting one kind of form-document element accepts.</summary>
	public sealed class FormDocumentSettingRow
	{
		public FormDocumentSettingRow(string nodeType, string setting, string written, string memberType)
		{
			NodeType = nodeType;
			Setting = setting;
			Written = written;
			MemberType = memberType;
		}

		/// <summary>The element name the shipped node-type table carries, for example <c>textbox</c>.</summary>
		public string NodeType { get; }

		/// <summary>The setting as a document spells it: <c>columnname</c>, <c>bop:name</c>, <c>sourcelink.source</c>.</summary>
		public string Setting { get; }

		/// <summary>How the serializer writes it; see the three constants on <see cref="FormDocumentSettingsInventoryTest"/>.</summary>
		public string Written { get; }

		/// <summary>The declared type of the member behind it, with no assembly qualification.</summary>
		public string MemberType { get; }

		/// <summary>The row as the inventory file carries it.</summary>
		public string Text => String.Join("\t", NodeType, Setting, Written, MemberType);

		/// <summary>What makes two rows the same setting of the same element, whatever else they disagree about.</summary>
		public string Key => NodeType + "\t" + Setting;
	}

	/// <summary>What one sweep of the shipped node-type table found.</summary>
	public sealed class FormDocumentSettingsInventory
	{
		public readonly List<FormDocumentSettingRow> Rows = new List<FormDocumentSettingRow>();

		/// <summary>
		/// What went wrong while sweeping: a table entry that resolved to no class, a member the publish rule threw
		/// over, a member shadowed with <c>new</c>, an inline member whose type has no concrete class to expand or too
		/// many of them.
		/// </summary>
		public readonly List<string> Problems = new List<string>();

		/// <summary>Every entry of the shipped table, ordinal, whether or not it resolved.</summary>
		public readonly List<string> NodeTypes = new List<string>();

		/// <summary>Entries this sweep resolved to a class and read the members of.</summary>
		public int NodeTypesSwept;

		public long Milliseconds;
	}

	/// <summary>
	/// The record of which settings a form document may carry on each kind of element: the file
	/// <c>tests/goldens/form-document-settings.txt</c>, one row per (element, setting), and the one case that keeps it
	/// true.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A form document is a list of elements and their settings - <c>&lt;grid source="Main" /&gt;</c>,
	/// <c>&lt;textbox columnname="Name" nilifblank="True" /&gt;</c>. Which settings each kind of element accepts is
	/// decided by reflection at run time: a save writes out every public member of the element's class that BOP's
	/// publish rule accepts, and a load accepts every attribute it can find a member for. That set <em>is</em> the form
	/// document format, which this project has declared a compatibility surface - an application's form documents are
	/// its source - and before this file nothing in the repository wrote it down. <see cref="NodeTypeRegistrationTest"/>
	/// pins the element <em>names</em> both ways; this is the other half of the same surface.
	/// </para>
	/// <para>
	/// The rule is asked of the product rather than restated here: <c>BOP.Serializer.GetPublishMethod</c> and
	/// <c>BOP.Serializer.BuildConstructorParamSources</c> are public and static so that this sweep can call the same
	/// code a save calls. Two spellings of that rule would drift apart invisibly - the file would claim a setting no
	/// save writes, or miss one it does, and nothing else in the suite compares the two.
	/// </para>
	/// <para>
	/// <strong>What this check cannot tell.</strong> It cannot tell a setting an author should write from state an
	/// element only has while it is running. <see cref="FormSaveRuntimeStateTest"/> holds four members that reached
	/// saved documents that way, and this pass would have reported none of them as defects: each was a published member
	/// like any other. What it does is put a change to the format in front of a reviewer - a member added to a node
	/// class silently becomes a new attribute of the format, and one removed or renamed silently stops being one, with
	/// every document that used it quietly losing that attribute on load. A diff here is the moment somebody asks
	/// "should a document be able to hold that?". That is its whole value, and it is the same value
	/// <c>tests/goldens/registered-classes.txt</c> has.
	/// </para>
	/// <para>
	/// <see cref="FormActivationRoundTripTest"/> is the pass that catches run-time state reaching a document - the
	/// harness from <c>debt-a-form-activation-round-trip-harness</c>, with the probe document per node type that
	/// <c>debt-a-saved-form-is-not-checked-against-the-form-it-read</c> added. This one is cheap and total; that one is
	/// expensive and sharp. Neither replaces the other.
	/// </para>
	/// <para>
	/// <strong>Two tickets have a claim on this file.</strong> <c>debt-node-defaults-are-unchecked</c> asks a second
	/// question of this same walk - whether a member's declared <c>[DefaultValue]</c> agrees with the value a freshly
	/// constructed element really has - and the natural home for its answer is a fifth column here rather than a second
	/// file; the row shape is left open at the end for it, and a consumer reads the columns it knows by index.
	/// <c>feat-frontend-node-reference</c> wants a generated reference page per node type, which is this same set with
	/// prose attached; it should read this file rather than generate the set a second time.
	/// </para>
	/// <para>
	/// Measured 2026-12-13: 70 entries in the shipped table and 1,054 rows - 979 attributes, 72 members written as
	/// child elements and the 3 inline ones - over 215 distinct setting names. The file was checked once, by hand and
	/// not by any case here, against the repository's own 52 form documents: all 351 (element, attribute) pairs they
	/// contain are in it, which is the evidence that the first generation of this file was not short - the comparison
	/// below cannot say that, a short sweep and the file it wrote agreeing with each other. The fixture constructs
	/// nothing and creates no control, so unlike almost every other fixture in this project it needs neither a
	/// single-threaded apartment nor a server, and the whole case takes well under a second.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class FormDocumentSettingsInventoryTest
	{
		/// <summary>Set to 1 to write the inventory instead of comparing it; see AGENTS.md "Build and test".</summary>
		public const string UpdateVariable = "DATAPHOR_UPDATE_FORM_DOCUMENT_SETTINGS";

		/// <summary>The inventory's repository-relative path.</summary>
		public const string InventoryPath = "tests/goldens/form-document-settings.txt";

		/// <summary>A member written as an XML attribute of the element (<c>PublishMethod.Value</c>).</summary>
		private const string WrittenAsAttribute = "attribute";

		/// <summary>A member whose items are written as child elements (<c>PublishMethod.List</c>).</summary>
		private const string WrittenAsElement = "element";

		/// <summary>A member whose own settings are written onto this element, prefixed (<c>PublishMethod.Inline</c>).</summary>
		private const string WrittenInline = "inline";

		/// <summary>How a document spells the member a class declares as its name - asked of BOP rather than spelled.</summary>
		private static readonly string _nameSetting = Persistence.BOPNamespacePrefix + ":" + Persistence.BOPName;

		/// <summary>How many of a set a failure message names before it stops.</summary>
		private const int ReportLimit = 20;

		/// <summary>
		/// How many concrete classes an inline member's declared type may have before the sweep reports it rather than
		/// expanding it. A general type here - <c>object</c>, or a widely implemented interface - would put thousands of
		/// rows in the file under one element's name, which is a change to what this file means rather than a longer
		/// file, so it wants a decision and not a rewrite. Three inline members exist today and each has two.
		/// </summary>
		private const int InlineTypeLimit = 8;

		private const string Header =
			"# Every setting a form document can carry, by element: the members BOP's serializer publishes for the class\n" +
			"# each entry of the shipped node-type table (libraries/Frontend/Documents/Windows.NodeTypes.dnt) resolves to.\n" +
			"# Tab separated - the element name the table carries, the setting as a document spells it, how the serializer\n" +
			"# writes it, and the declared type of the member behind it. A line starting with # is a comment; blank lines\n" +
			"# are ignored. Sorted by element and then by setting, both ordinal. Later columns may be appended, so read a\n" +
			"# column by its index and ignore the ones past the last you know.\n" +
			"#\n" +
			"# The third column is one of:\n" +
			"#   attribute  an XML attribute of the element: text=\"Name\", nilifblank=\"True\".\n" +
			"#   element    child elements rather than an attribute. The setting names the member; a document spells the\n" +
			"#              children themselves, one element each, qualified with this name - except for the member the\n" +
			"#              class declares as its default list, which `children` always is, so a node's children are\n" +
			"#              written as plain <textbox>, <grid> elements.\n" +
			"#   inline     not an attribute itself: the member's own settings are written onto this element, each\n" +
			"#              prefixed with this name. The \"<name>.<setting>\" rows that follow such a row are those\n" +
			"#              settings, over every concrete class the member's declared type has.\n" +
			"#\n" +
			"# A setting appears under every element whose class inherits the member, which is most of this file: the node\n" +
			"# classes share deep base classes, so an element's row count is mostly what Node, Element and Control give it.\n" +
			"# The element name here is the node-type table's, which is not always the tag a document carries - a\n" +
			"# forminterface is written <interface>, its class carrying [PublishAs(\"Interface\")].\n" +
			"#\n" +
			"# What this file does NOT say is whether a setting is one an author should ever write: it is what a save\n" +
			"# publishes, which includes members a running form gives itself. See FormDocumentSettingsInventoryTest.\n" +
			"# Generated. Do not edit by hand - see that fixture and AGENTS.md \"Build and test\".\n";

		private static bool Updating
		{
			get { return Environment.GetEnvironmentVariable(UpdateVariable) == "1"; }
		}

		#region Generation

		// One sweep for the whole fixture, cached as RegisteredClassInventoryTest caches its own: Lazy<T> caches a
		// failure as well, so a run whose Frontend assemblies would not load fails with the one reason.
		private static readonly Lazy<FormDocumentSettingsInventory> _inventory = new Lazy<FormDocumentSettingsInventory>(Sweep);

		private static FormDocumentSettingsInventory Inventory => _inventory.Value;

		/// <summary>
		/// Every entry of the shipped node-type table, the class it resolves to, and every setting a save would write
		/// for that class.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The table is read through <see cref="NodeTypes"/>, which is the one place this assembly reads it - four
		/// passes do now (this one, <see cref="NodeTypeRegistrationTest"/>, <see cref="NodeTypeChecklistTest"/> and
		/// <see cref="FormActivationRoundTripTest"/>) and a second spelling of the read would be a second thing to keep
		/// right.
		/// </para>
		/// <para>
		/// <c>session</c> is swept like every other entry although it resolves to a class that is no node at all and so
		/// could never have appeared in a document; <see cref="NodeTypeRegistrationTest"/> records that fact and
		/// asserts it both ways, and that is the one place it lives. Leaving it out here would be a second rule about
		/// it, and the table is a compatibility surface whichever way that entry is read.
		/// </para>
		/// </remarks>
		private static FormDocumentSettingsInventory Sweep()
		{
			System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
			FormDocumentSettingsInventory result = new FormDocumentSettingsInventory();
			NodeTypeTable table = NodeTypes.Load();

			result.NodeTypes.AddRange(table.Keys.Cast<string>().OrderBy(name => name, StringComparer.Ordinal));

			Dictionary<string, Type> resolved = new Dictionary<string, Type>(StringComparer.Ordinal);
			foreach (string nodeType in result.NodeTypes)
			{
				Type type = table.GetClassType(nodeType);
				if (type == null)
					// Reported rather than thrown, so that one run says this about every entry rather than only the
					// first - and never swallowed, because a short inventory is a format change nobody is shown.
					result.Problems.Add(String.Format("the table entry \"{0}\" resolves to no class, so its settings are not in this file. NodeTypeRegistrationTest says which class each entry names.", nodeType));
				else
					resolved.Add(nodeType, type);
			}

			// The assemblies a polymorphic inline member's concrete classes are looked for in: the ones the table's own
			// entries live in, asked of the resolved classes rather than named, so that a third Frontend assembly
			// appearing in the table is swept without a change here.
			Assembly[] assemblies =
				resolved.Values
					.Select(type => type.Assembly)
					.Distinct()
					.OrderBy(assembly => assembly.GetName().Name, StringComparer.Ordinal)
					.ToArray();

			foreach (KeyValuePair<string, Type> entry in resolved)
			{
				CollectSettings(result, entry.Key, entry.Value, String.Empty, assemblies, new List<Type>());
				result.NodeTypesSwept++;
			}

			result.Milliseconds = watch.ElapsedMilliseconds;
			TestContext.Progress.WriteLine
			(
				"Form document settings inventory: {0} row(s) for {1} of {2} node type(s), {3} problem(s), {4} ms.",
				result.Rows.Select(row => row.Text).Distinct(StringComparer.Ordinal).Count(), result.NodeTypesSwept, result.NodeTypes.Count, result.Problems.Count, result.Milliseconds
			);
			return result;
		}

		/// <summary>Adds a row per published member of <paramref name="type"/>, under <paramref name="qualifier"/>.</summary>
		/// <remarks>
		/// This mirrors the shape of <c>Serializer.WriteMembers</c> with no instance to write: what each member's
		/// publish method is comes from the serializer itself, and what that method does with a member - an attribute,
		/// child elements, the member's own settings prefixed onto this element - is read off the switch there.
		/// </remarks>
		private static void CollectSettings(FormDocumentSettingsInventory inventory, string nodeType, Type type, string qualifier, Assembly[] assemblies, List<Type> chain)
		{
			List<string> constructorSources;
			try
			{
				constructorSources = BOP.Serializer.BuildConstructorParamSources(type);
			}
			catch (Exception exception)
			{
				inventory.Problems.Add(String.Format("{0}: the constructor sources of {1} cannot be read, so the publish rule cannot be asked about its members: {2}", nodeType, TypeName(type), Describe(exception)));
				return;
			}

			// What the class declares as its name member, read the way Persistence.GetNameMemberName reads it - that
			// method is protected, so the attribute is read here directly rather than through it.
			PublishNameAttribute nameAttribute = (PublishNameAttribute)ReflectionUtility.GetAttribute(type, typeof(PublishNameAttribute));
			string nameMemberName = nameAttribute == null ? String.Empty : nameAttribute.MemberName;

			// Two published members of one class under one name: a member shadowed with `new` whose kind or declared type
			// differs from the one it hides, which reflection returns both of - measured 2026-12-14, it returns a shadow of
			// the same kind and type once. A save writes that attribute twice, and the duplicate throws into the
			// serializer's error list rather than reaching the document. The conflict check in the case below catches only
			// the pair that disagrees about its type; a field shadowing a property of the same type renders one row twice
			// and the render deduplicates it, which is why the count is kept here instead.
			HashSet<string> settingsOfThisType = new HashSet<string>(StringComparer.Ordinal);

			foreach (MemberInfo member in PublishedMembers(type))
			{
				PublishMethod method;
				try
				{
					method = BOP.Serializer.GetPublishMethod(member, constructorSources);
				}
				catch (Exception exception)
				{
					inventory.Problems.Add(String.Format("{0}: the publish rule threw over {1}.{2}, so a save of that element would report an error rather than write it: {3}", nodeType, TypeName(type), member.Name, Describe(exception)));
					continue;
				}
				if (method == PublishMethod.None)
					continue;

				Type memberType;
				try
				{
					memberType = ReflectionUtility.GetMemberType(member);
				}
				catch (Exception exception)
				{
					inventory.Problems.Add(String.Format("{0}: the type of {1}.{2} cannot be read: {3}", nodeType, TypeName(type), member.Name, Describe(exception)));
					continue;
				}

				string qualified = AppendQualifier(member.Name.ToLower(), qualifier);
				if (!settingsOfThisType.Add(qualified))
					inventory.Problems.Add(String.Format("{0}: {1} publishes more than one member named \"{2}\" - a member shadowed with `new` - so a save of that element would write the attribute twice and the serializer would report a duplicate rather than write it.", nodeType, TypeName(type), member.Name));

				switch (method)
				{
					case PublishMethod.Value:
						// bop:name only on the element the instance owns: inside an inline expansion the serializer
						// writes the name member as an ordinary qualified attribute, which is what the qualifier tests.
						bool isTheNameMember =
							(qualifier.Length == 0)
								&& String.Equals(nameMemberName, member.Name, StringComparison.OrdinalIgnoreCase);
						inventory.Rows.Add(new FormDocumentSettingRow(nodeType, isTheNameMember ? _nameSetting : qualified, WrittenAsAttribute, TypeName(memberType)));
						break;

					case PublishMethod.List:
						inventory.Rows.Add(new FormDocumentSettingRow(nodeType, qualified, WrittenAsElement, TypeName(memberType)));
						break;

					case PublishMethod.Inline:
						inventory.Rows.Add(new FormDocumentSettingRow(nodeType, qualified, WrittenInline, TypeName(memberType)));
						ExpandInline(inventory, nodeType, qualified, memberType, assemblies, chain);
						break;

					default:
						inventory.Problems.Add(String.Format("{0}: the publish rule answers {1} for {2}.{3}, which this sweep has no rule for - read the switch in Serializer.WriteMembers and give it one.", nodeType, method, TypeName(type), member.Name));
						break;
				}
			}
		}

		/// <summary>
		/// Adds the settings an inline member contributes: its own published members, prefixed with its name.
		/// </summary>
		/// <remarks>
		/// The serializer expands the member's <em>value</em> (<c>WriteMembers</c> takes <c>tempValue.GetType()</c>), so
		/// the declared type is only the static half of the answer. Where that type is abstract the concrete classes are
		/// what a document actually carries: a frame's <c>sourcelink</c> is declared <c>SourceLink</c>, which is
		/// abstract, and three of the four <c>sourcelink.</c> attributes the repository's own documents contain -
		/// <c>masterkeynames</c>, <c>detailkeynames</c> and <c>attachmaster</c> - are declared by
		/// <c>DetailSourceLink</c> alone. Expanding only the declared type would leave the file silent about exactly the
		/// part of the format most often written by hand. Rows are a set, so a member two concrete classes share is one
		/// row.
		/// </remarks>
		private static void ExpandInline(FormDocumentSettingsInventory inventory, string nodeType, string setting, Type declared, Assembly[] assemblies, List<Type> chain)
		{
			List<Type> concrete = new List<Type>();
			if (!declared.IsAbstract && !declared.IsInterface)
				concrete.Add(declared);
			foreach (Assembly assembly in assemblies)
			{
				Type[] candidates;
				try
				{
					candidates = assembly.GetTypes();
				}
				catch (Exception exception)
				{
					inventory.Problems.Add(String.Format("{0}: the classes of {1} cannot be read, so the inline member {2} may be expanded short: {3}", nodeType, assembly.GetName().Name, setting, Describe(exception)));
					continue;
				}
				foreach (Type candidate in candidates)
					if (candidate.IsClass && !candidate.IsAbstract && (candidate != declared) && declared.IsAssignableFrom(candidate))
						concrete.Add(candidate);
			}

			concrete = concrete.Distinct().OrderBy(type => type.FullName, StringComparer.Ordinal).ToList();
			if (concrete.Count == 0)
			{
				inventory.Problems.Add(String.Format("{0}: the inline member {1} is declared {2}, which has no concrete class in the table's assemblies - so a save would write nothing for it and this file can say nothing about it.", nodeType, setting, TypeName(declared)));
				return;
			}
			if (concrete.Count > InlineTypeLimit)
			{
				inventory.Problems.Add(String.Format("{0}: the inline member {1} is declared {2}, which has {3} concrete classes in the table's assemblies - too general to expand into one element's settings. Decide what this file should say about it.", nodeType, setting, TypeName(declared), concrete.Count));
				return;
			}

			foreach (Type inlineType in concrete)
			{
				if (chain.Contains(inlineType))
				{
					inventory.Problems.Add(String.Format("{0}: the inline member {1} expands {2}, which is already being expanded on the way to it ({3}) - a save of such an element would not end.", nodeType, setting, TypeName(inlineType), String.Join(" -> ", chain.Select(TypeName))));
					continue;
				}
				chain.Add(inlineType);
				try
				{
					CollectSettings(inventory, nodeType, inlineType, setting, assemblies, chain);
				}
				finally
				{
					chain.RemoveAt(chain.Count - 1);
				}
			}
		}

		// NOTE: the member set is the one half of the publish rule this sweep still spells for itself.
		// Serializer.GetMembers is private and caches per serializer instance, so there is nothing to promote without
		// changing how a serializer caches; this is the same FindMembers call. If that enumeration ever changes - a
		// non-public member, a different member kind - this file keeps the old answer and nothing says so.
		private static IEnumerable<MemberInfo> PublishedMembers(Type type)
		{
			return type.FindMembers(MemberTypes.Property | MemberTypes.Field, BindingFlags.Instance | BindingFlags.Public, null, null);
		}

		/// <summary>Appends a name qualifier to another name, as <c>Serializer.AppendQualifier</c> does.</summary>
		private static string AppendQualifier(string original, string qualifier)
		{
			return qualifier.Length == 0 ? original : qualifier + "." + original;
		}

		/// <summary>
		/// A type as this file names it: no assembly qualification anywhere, so that a row does not change when a
		/// framework assembly's version does.
		/// </summary>
		/// <remarks>
		/// <c>Type.FullName</c> of a constructed generic carries the assembly name and version of every argument, which
		/// would make <c>List&lt;Exception&gt;</c> a different row on the next runtime update. Nested types keep the
		/// <c>+</c> the runtime spells them with.
		/// </remarks>
		private static string TypeName(Type type)
		{
			if (type.IsArray)
				return TypeName(type.GetElementType()) + "[" + new String(',', type.GetArrayRank() - 1) + "]";
			if (type.IsGenericType)
			{
				string name = type.GetGenericTypeDefinition().FullName ?? type.GetGenericTypeDefinition().Name;
				int tick = name.IndexOf('`');
				if (tick >= 0)
					name = name.Substring(0, tick);
				return name + "<" + String.Join(",", type.GetGenericArguments().Select(TypeName)) + ">";
			}
			return type.FullName ?? type.Name;
		}

		/// <summary>An exception and its chain in one line.</summary>
		private static string Describe(Exception exception)
		{
			StringBuilder builder = new StringBuilder();
			for (Exception current = exception; current != null; current = current.InnerException)
			{
				if (builder.Length > 0)
					builder.Append(" -> ");
				builder.AppendFormat("{0}: {1}", current.GetType().Name, current.Message);

				// GetTypes() on an assembly whose dependencies cannot be found says nothing in its own message: the
				// reason is one per type in LoaderExceptions, and they repeat.
				ReflectionTypeLoadException typeLoad = current as ReflectionTypeLoadException;
				if (typeLoad != null)
					foreach (string reason in typeLoad.LoaderExceptions.Where(inner => inner != null).Select(inner => inner.GetType().Name + ": " + inner.Message).Distinct(StringComparer.Ordinal).Take(3))
						builder.AppendFormat(" [{0}]", reason);
			}
			return builder.ToString();
		}

		#endregion

		#region The file

		/// <summary>The inventory as the file carries it: the header, then one row per setting.</summary>
		/// <remarks>
		/// Ordinal sorting and an explicit newline, rather than a culture-aware comparison and the platform's line
		/// ending: either would make the file churn when it is generated on a different machine. LF and no byte-order
		/// mark is the convention of the golden tree (<c>.gitattributes</c> checks <c>tests/goldens/**</c> out with LF).
		/// </remarks>
		private static string Render(FormDocumentSettingsInventory inventory)
		{
			StringBuilder builder = new StringBuilder(Header);
			foreach (string row in RenderedRows(inventory))
				builder.Append(row).Append('\n');
			return builder.ToString();
		}

		/// <remarks>
		/// Distinct, because expanding an inline member over each of its concrete classes produces the members they
		/// share once per class. Two rows that share an element and a setting and disagree about anything else are a
		/// different matter and the case below reports them.
		/// </remarks>
		private static List<string> RenderedRows(FormDocumentSettingsInventory inventory)
		{
			return
				inventory.Rows
					.OrderBy(row => row.NodeType, StringComparer.Ordinal)
					.ThenBy(row => row.Setting, StringComparer.Ordinal)
					.Select(row => row.Text)
					.Distinct(StringComparer.Ordinal)
					.ToList();
		}

		/// <summary>The rows of a rendered inventory, header and blank lines dropped: the shape a consumer reads.</summary>
		private static List<string> RowLines(string text)
		{
			return
				text
					.Split('\n')
					.Where(line => line.Length > 0 && !line.StartsWith("#", StringComparison.Ordinal))
					.ToList();
		}

		/// <summary>
		/// The inventory file is every setting a form document can carry, character for character.
		/// </summary>
		/// <remarks>
		/// One case rather than one per node type: the sweep answers the whole question in one walk, and the soundness
		/// checks are about the sweep as a whole. They come first, because a sweep that went short would otherwise be
		/// reported as a file that needs rewriting.
		/// </remarks>
		[Test]
		public void TheInventoryIsEverySettingAFormDocumentCanCarry()
		{
			FormDocumentSettingsInventory inventory = Inventory;
			List<string> problems = new List<string>(inventory.Problems);

			// A sweep that found no node type, or one that resolved no member for one, would compare an empty generated
			// set with a stale file and report a pass. Asserted rather than assumed for that reason, as
			// RegisteredClassInventoryTest asserts its own.
			if (inventory.NodeTypes.Count == 0)
				problems.Add("the shipped node-type table has no entry at all.");
			if (inventory.NodeTypesSwept != inventory.NodeTypes.Count)
				problems.Add(String.Format("the sweep read the members of {0} of the table's {1} entries.", inventory.NodeTypesSwept, inventory.NodeTypes.Count));

			HashSet<string> withRows = new HashSet<string>(inventory.Rows.Select(row => row.NodeType), StringComparer.Ordinal);
			foreach (string nodeType in inventory.NodeTypes.Where(name => !withRows.Contains(name)).Take(ReportLimit))
				problems.Add(String.Format("the sweep found no setting at all for \"{0}\", so a change to what that element accepts would be no diff here.", nodeType));

			// NOTE: the guards above are the whole of what stands between a sweep that went short and a file that agrees
			// with it, because the file is written by this same walk. The outside evidence the first generation had was a
			// hand check of the 351 (element, attribute) pairs in the repository's own form documents, and nothing re-runs
			// it. If this file ever has to be regenerated from scratch rather than diffed, cross-check it against the
			// corpus again: FormDocumentCorpus.EnumerateForms() is the walk and [PublishAs] the only name mapping needed.

			// One setting of one element described two ways: two concrete classes of one inline member declaring the same
			// setting differently, or a member shadowed with `new` at a different type. A file that said both would claim
			// two types for one attribute, so this is worth a failure rather than a row of each. The shadow whose rows
			// agree is invisible here and is counted in CollectSettings instead.
			foreach (IGrouping<string, FormDocumentSettingRow> conflict in inventory.Rows.GroupBy(row => row.Key, StringComparer.Ordinal).Where(group => group.Select(row => row.Text).Distinct(StringComparer.Ordinal).Count() > 1).Take(ReportLimit))
				problems.Add
				(
					String.Format
					(
						"the setting \"{0}\" is described more than one way: {1}.",
						conflict.Key.Replace("\t", " | "),
						String.Join(" and ", conflict.Select(row => row.Text).Distinct(StringComparer.Ordinal).Select(text => text.Replace("\t", " | ")))
					)
				);

			string generated = Render(inventory);
			string path = TestRepository.Resolve(InventoryPath);
			if (Updating)
			{
				Directory.CreateDirectory(Path.GetDirectoryName(path));
				File.WriteAllText(path, generated, new UTF8Encoding(false));
				Assert.Fail(String.Format("{0}=1: wrote {1} with {2} row(s). An update run always fails, so that it cannot be mistaken for a passing one. The diff is the review: read what arrived and what left, and ask of each whether a form document should be able to hold it - rewriting this file is not the point of it.{3}", UpdateVariable, InventoryPath, RenderedRows(inventory).Count, Report(problems)));
			}

			if (!File.Exists(path))
				problems.Add(String.Format("there is no \"{0}\". Create it by running with {1}=1.", InventoryPath, UpdateVariable));
			else
			{
				string existing = File.ReadAllText(path);
				if (!String.Equals(existing, generated, StringComparison.Ordinal))
					problems.AddRange(Differences(RowLines(existing), RowLines(generated)));
			}

			Assert.That(problems, Is.Empty, String.Format("{0} is not what a form document can carry. Run with {1}=1 to rewrite it, then read the diff - a setting that arrived or left is a change to the form document format, which is a compatibility surface.{2}", InventoryPath, UpdateVariable, Report(problems)));
		}

		/// <summary>How the file's rows and the generated rows differ, as lines for a failure message.</summary>
		/// <remarks>
		/// Reported as rows gained and rows lost rather than as the first differing character: the file is a sorted
		/// list, so one setting added at the top would otherwise be reported as every line after it differing.
		/// </remarks>
		private static IEnumerable<string> Differences(List<string> existing, List<string> generated)
		{
			List<string> result = new List<string>();
			string[] onlyInTheFile = existing.Except(generated, StringComparer.Ordinal).ToArray();
			string[] onlyGenerated = generated.Except(existing, StringComparer.Ordinal).ToArray();

			foreach (string row in onlyInTheFile.Take(ReportLimit))
				result.Add(String.Format("the file has a setting the product no longer publishes: {0}", row.Replace("\t", " | ")));
			if (onlyInTheFile.Length > ReportLimit)
				result.Add(String.Format("...and {0} more setting(s) the product no longer publishes.", onlyInTheFile.Length - ReportLimit));

			foreach (string row in onlyGenerated.Take(ReportLimit))
				result.Add(String.Format("the product publishes a setting the file does not have: {0}", row.Replace("\t", " | ")));
			if (onlyGenerated.Length > ReportLimit)
				result.Add(String.Format("...and {0} more setting(s) the file does not have.", onlyGenerated.Length - ReportLimit));

			// Equal sets, different text: the order or the header changed, which is still a file that is not what this
			// fixture writes.
			if (result.Count == 0)
				result.Add("the file holds the same rows in a different order, or its header differs.");
			return result;
		}

		#endregion

		/// <summary>The problems a failure message names, one per line, up to <see cref="ReportLimit"/> of them.</summary>
		private static string Report(IEnumerable<string> problems)
		{
			List<string> listed = problems.Take(ReportLimit).ToList();
			int total = problems.Count();
			StringBuilder builder = new StringBuilder();
			foreach (string problem in listed)
				builder.Append(Environment.NewLine).Append("  ").Append(problem);
			if (total > listed.Count)
				builder.Append(Environment.NewLine).AppendFormat("  ...and {0} more.", total - listed.Count);
			return builder.ToString();
		}
	}
}
