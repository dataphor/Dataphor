/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
using System;
using System.Reflection;
using System.ComponentModel;
using System.Globalization;
using System.Collections.Generic;

namespace Alphora.Dataphor
{
	/// <summary>
	/// Defines a Token used by the ResolveReference method to provide the root instance of a given reference.
	/// </summary>
	public class Token
	{
		public Token(string name, object value)
		{
			Name = name;
			Value = value;
		}
		
		public string Name;
		public object Value;
	}
	
	public class ReflectionUtility 
	{
		/// <summary> Gets the Type of the property or field member. </summary>
		public static Type GetMemberType(MemberInfo member)
		{
			if (member is PropertyInfo)
				return ((PropertyInfo)member).PropertyType;
			else
				return ((FieldInfo)member).FieldType;
		}

		/// <summary> Sets a property or field member of the specified instance to the specified value. </summary>
		public static void SetMemberValue(MemberInfo member, object instance, object value)
		{
			try
			{
				if (member is PropertyInfo)
					((PropertyInfo)member).SetValue(instance, value, new Object[] {});
				else
					((FieldInfo)member).SetValue(instance, value);
			}
			catch (Exception E)
			{
				throw new BaseException(BaseException.Codes.UnableToSetProperty, E, member.Name);
			}
		}

		/// <summary> Sets the member of the given instance to the given string value, which is not persisted text. </summary>
		/// <remarks>
		/// Converted in the machine's own regional settings, and deliberately not through <see cref="StringToValue"/>, whose
		/// one fixed form is the contract for text in a file. The text here is a value the engine rendered: the one caller,
		/// Frontend.Client's SetPropertyAction, hands over a data field's AsString, and the engine writes a date-and-time as
		/// ToString("G"), a date as ToString("d") and a decimal as ToString() with no culture at all (the accessor nodes in
		/// DAE Runtime.Instructions), so none of that text is ever in the persisted form. Reading it as persisted text
		/// reported error 100134 for every date on every machine and for a fractional number on every comma-decimal one.
		/// </remarks>
		public static void SetInstanceMember(object instance, string memberName, string value)
		{
			MemberInfo member = FindSimpleMember(instance.GetType(), memberName);
			SetMemberValue
			(
				member,
				instance,
				TypeDescriptor.GetConverter(GetMemberType(member)).ConvertFromString(value)
			);
		}

		/// <summary> Finds an appropriate field, property, or method member with no parameters. </summary>
		/// <remarks> Throws if a qualifying member is not found. </remarks>
		public static MemberInfo FindSimpleMember(Type type, string name)
		{
			// Find an appropriate member matching the attribute
			MemberInfo[] members = type.GetMember
			(
				name, 
				MemberTypes.Property | MemberTypes.Field | MemberTypes.Method, 
				BindingFlags.IgnoreCase	| BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
			);
			MemberInfo result = null;
			foreach (MemberInfo member in members)
				if 
				(
					(member is FieldInfo) || 
					(
						(
							(member is PropertyInfo) && 
							(((PropertyInfo)member).GetIndexParameters().Length == 0)
						) ||
						(
							(member is MethodInfo) &&
							(((MethodInfo)member).GetParameters().Length == 0)
						)
					)
				)
					result = member;
			if (result == null)
				throw new BaseException(BaseException.Codes.MemberNotFound, name, type.FullName);
			return result;
		}
		
		/// <summary> Gets a single attribute for a type based on the attribute class type. </summary>
		/// <remarks> Returns null if not found.  Throws if more than one instance of the specified attribute appears. </remarks>
		public static object GetAttribute(ICustomAttributeProvider provider, Type attributeType)
		{
			if (provider == null)
				return null;
			object[] attributes = provider.GetCustomAttributes(attributeType, true);
			if (attributes.Length > 1)
				throw new BaseException(BaseException.Codes.ExpectingSingleAttribute, attributeType.Name);
			else if (attributes.Length == 1)
				return attributes[0];
			else 
			{
				if (provider is MemberInfo)
					return GetAttribute(((MemberInfo)provider).DeclaringType, attributeType);
				else
					return null;
			}
		}

		/// <summary> Finds a constructor for a type based on the provided signature. </summary>
		/// <remarks> Throws if not found. </remarks>
		public static ConstructorInfo FindConstructor(string signature, Type type)
		{
			// Determine the constructor signature
			string[] signatureNames = signature.Split(new char[] {';'});
			Type[] localSignature = new Type[signatureNames.Length];
			for (int i = localSignature.Length - 1; i >= 0; i--)
				localSignature[i] = GetType(signatureNames[i], type.Assembly);

			// Find the matching constructor
			ConstructorInfo constructor = type.GetConstructor(localSignature);
			if (constructor == null)
				throw new BaseException(BaseException.Codes.DefaultConstructorNotFound, signature);

			return constructor;
		}

		/// <summary> The form a persisted date-and-time is written in; one whose time of day is midnight goes in <see cref="DateFormat"/>. </summary>
		/// <remarks>
		/// ISO 8601 rather than the invariant culture's own <c>MM/dd/yyyy HH:mm:ss</c>, for three reasons: it is the form the
		/// form documents already hold, so no document's text changes; it is read back as the same instant by every culture
		/// including the ones on a non-Gregorian calendar, where a space in place of the <c>T</c> is not; and it carries
		/// seconds and fractions of a second, which the short date-and-time pattern this used to write discards.
		/// </remarks>
		private const string DateTimeFormat = "yyyy-MM-ddTHH:mm:ss.FFFFFFF";

		/// <summary> The form a persisted date with no time of day is written in. </summary>
		private const string DateFormat = "yyyy-MM-dd";

		/// <summary> Every form a persisted date or date-and-time is accepted in; only the two named above are ever written. </summary>
		/// <remarks> The middle one, a space where the <c>T</c> goes, is accepted for a hand-edited file and never written. </remarks>
		private static readonly string[] _dateTimeFormats =
		{
			DateTimeFormat,
			"yyyy-MM-dd HH:mm:ss.FFFFFFF",
			DateFormat
		};

		/// <summary> The error text in any other form raises, naming the regional setting the reader is running under. </summary>
		/// <remarks> The setting is in the message because it is the first thing a reader of the error will suspect. </remarks>
		private static BaseException NotInPersistedForm(string value, Type type, Exception innerException)
		{
			return new BaseException(BaseException.Codes.ValueNotInPersistedForm, innerException, value, type.Name, CultureInfo.CurrentCulture.Name);
		}

		/// <summary> Converts a string value type to the .NET value based on the provided type. </summary>
		/// <remarks>
		/// The text is read in one fixed form that does not depend on the machine's regional settings, and text in any other
		/// form is reported rather than guessed at. Guessing is what the fallback to <see cref="CultureInfo.CurrentCulture"/>
		/// this replaced did, and it is how 01.12.2026 written on a machine set to Germany became the 12th of January on one
		/// set to the United States.
		/// </remarks>
		public static object StringToValue(string value, Type type)
		{
			// NOTE: accepted tradeoff - there is no fallback to CultureInfo.CurrentCulture for text in any other form, which
			// would have let a file an older build wrote on this machine go on reading. Declined by the owner on 2026-12-17
			// on the grounds that upgrading an existing server or catalog is not a requirement, so that is not owed; reporting
			// beats guessing wherever it is affordable. Revisit if reading a 3.1-era file in place becomes a requirement.

			Type underlyingType = Nullable.GetUnderlyingType(type) ?? type;

			// A date is matched against the accepted patterns exactly: the invariant culture's own converter would otherwise
			// read 01.12.2026 as the 12th of January, which is the silent misreading this whole rule exists to stop. An empty
			// string is how a DateTime.MinValue is written, and is left to the converter, which answers MinValue for it.
			if ((underlyingType == typeof(DateTime)) && !String.IsNullOrEmpty(value))
			{
				DateTime parsedDateTime;
				if (!DateTime.TryParseExact(value, _dateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsedDateTime))
					throw NotInPersistedForm(value, underlyingType, null);
				return parsedDateTime;
			}

			try
			{
				return TypeDescriptor.GetConverter(type).ConvertFromInvariantString(value);
			}
			// A parse failure arrives as one of these two, measured over every converter BOP reaches: a number's converter
			// wraps the FormatException in an ArgumentException, the others raise FormatException. A NotSupportedException
			// means the type has no string conversion at all, which is not a regional-settings problem, so it is left alone.
			catch (Exception exception) when ((exception is FormatException) || (exception is ArgumentException))
			{
				throw NotInPersistedForm(value, underlyingType, exception);
			}
		}

		/// <summary> Converts a .NET value to a string based on the provided type. </summary>
		/// <remarks> The text does not depend on the machine's regional settings; see <see cref="StringToValue"/>. </remarks>
		public static string ValueToString(object value, Type type)
		{
			// DateTime.MinValue is excluded because its converter writes it as the empty string and reads the empty string
			// back as MinValue; writing 0001-01-01 instead would change what an absent date looks like in every saved file.
			if ((value is DateTime) && !DateTime.MinValue.Equals(value))
			{
				DateTime dateTime = (DateTime)value;
				return
					dateTime.TimeOfDay == TimeSpan.Zero
						? dateTime.ToString(DateFormat, CultureInfo.InvariantCulture)
						: dateTime.ToString(DateTimeFormat, CultureInfo.InvariantCulture);
			}
			return TypeDescriptor.GetConverter(type).ConvertToInvariantString(value);
		}

		/// <summary> Gets a field, property, or simple method's value for a particular instance. </summary>
		public static object GetMemberValue(MemberInfo member, object instance)
		{
			if (member is PropertyInfo) 
			{
				if (((PropertyInfo)member).GetIndexParameters().Length != 0)
					return null;
				return ((PropertyInfo)member).GetValue(instance, new Object[] {});
			}
			else if (member is FieldInfo)
				return ((FieldInfo)member).GetValue(instance);
			else
				return ((MethodInfo)member).Invoke(instance, new object[] {});
		}

		public static object ResolveToken(string token, params Token[] tokens)
		{
			for (int index = 0; index < tokens.Length; index++)
				if (tokens[index].Name == token)
					return tokens[index].Value;
					
			throw new ArgumentException(String.Format("Could not resolve token {0}.", token));
		}
		
		public static object ResolveReference(string reference, params Token[] tokens)
		{
			string[] references = reference.Split('.');
			object objectValue = null;
			for (int index = 0; index < references.Length; index++)
			{
				if (index == 0)
					objectValue = ResolveToken(references[index], tokens);
				else
				{
					int bracketIndex = references[index].IndexOf('[');
					if (bracketIndex > 0)
					{
						if (references[index].IndexOf(']') != references[index].Length - 1)
							throw new ArgumentException(String.Format("Indexer reference does not have a closing bracket: {0}", references[index]));
						string memberName = references[index].Substring(0, bracketIndex);
						objectValue = GetMemberValue(FindSimpleMember(objectValue.GetType(), memberName), objectValue);
						
						string referenceIndex = references[index].Substring(bracketIndex + 1, references[index].Length - 1 - (bracketIndex + 1));
						string[] memberIndexes = referenceIndex.Split(',');

						if (objectValue.GetType().IsArray)
						{
							Array array = (Array)objectValue;
							int[] memberIndexValues = new int[memberIndexes.Length];
							for (int memberIndex = 0; memberIndex < memberIndexes.Length; memberIndex++)
								memberIndexValues[memberIndex] = Int32.Parse(memberIndexes[memberIndex]);
								
							objectValue = array.GetValue(memberIndexValues);
						}
						else
						{
							DefaultMemberAttribute defaultMember = GetAttribute(objectValue.GetType(), typeof(DefaultMemberAttribute)) as DefaultMemberAttribute;
							if (defaultMember == null)
								throw new ArgumentException(String.Format("Member {0} does not have a default property.", memberName));

							Type[] memberIndexTypes = new Type[memberIndexes.Length];
							object[] memberIndexValues = new object[memberIndexes.Length];
							for (int memberIndex = 0; memberIndex < memberIndexes.Length; memberIndex++)
							{
								int memberIndexInt;
								if (Int32.TryParse(memberIndexes[memberIndex], out memberIndexInt))
								{
									memberIndexTypes[memberIndex] = typeof(Int32);
									memberIndexValues[memberIndex] = memberIndexInt;
								}
								else
								{
									memberIndexTypes[memberIndex] = typeof(String);
									memberIndexValues[memberIndex] = memberIndexes[memberIndex];
								}
							}

							PropertyInfo info = objectValue.GetType().GetProperty(defaultMember.MemberName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy, null, null, memberIndexTypes, null);
							if (info == null)
								throw new ArgumentException(String.Format("Could not resolve an indexer for member {0} with the reference list {1}.", memberName, referenceIndex));
								
							objectValue = info.GetValue(objectValue, memberIndexValues);
						}
					}
					else
					{
						objectValue = GetMemberValue(FindSimpleMember(objectValue.GetType(), references[index]), objectValue);
					}
				}
			}
		
			return objectValue;
		}
		
		/// <summary> Internal dictionary of assembly references by weak (short) name. </summary>
		private static Dictionary<string, Assembly> _assemblyByName;

		/// <summary> Ensures that the internal dictionary is populated with the set of initially loaded assemblies. </summary>
		public static void EnsureAssemblyByName()
		{
			if (_assemblyByName == null)
			{
				if 
				(
					System.Threading.Interlocked.CompareExchange<Dictionary<string, Assembly>>
					(
						ref _assemblyByName, 
						new Dictionary<string, Assembly>(),
						null
					) == null
				)
					lock (_assemblyByName)
					{
						foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
							if (!_assemblyByName.ContainsKey(AssemblyNameUtility.GetName(assembly.FullName)))
								RegisterAssembly(assembly);
					}
			}
		}
		
		/// <summary> Attempts to locate an assembly by weak (short) name. </summary>
		public static bool TryGetAssemblyByName(string name, out Assembly assembly)
		{
			EnsureAssemblyByName();
			lock (_assemblyByName)
				return _assemblyByName.TryGetValue(name, out assembly);
		}
		
		/// <summary> Registers an assembly for resolution by weak (short) name. </summary>
		public static void RegisterAssembly(Assembly assembly)
		{
			EnsureAssemblyByName();
			lock (_assemblyByName)
				_assemblyByName[AssemblyNameUtility.GetName(assembly.FullName)] = assembly;
		}
		
		public static Assembly[] GetRegisteredAssemblies()
		{
			return AppDomain.CurrentDomain.GetAssemblies();
		}

		public static Type SearchAllAssembliesForClass(string qualifiedClassName)
		{
			var assemblies = GetRegisteredAssemblies();
			foreach (Assembly assembly in assemblies)
			{
				var result = assembly.GetType(qualifiedClassName, false);
				if (result != null)
					return result;
			}
			throw new BaseException(BaseException.Codes.ClassNotFound, qualifiedClassName);
		}

		/// <summary> Creates a new instance using the given name components. </summary>
		/// <remarks> If the given assembly name is weak (short), an attempt will be made 
		/// to find a strong name in the registered assemblies for it. </remarks>
		public static object CreateInstance(string namespaceValue, string className, string assemblyName)
		{
			return Activator.CreateInstance(GetType(namespaceValue, className, assemblyName));
		}
		
		/// <summary> Locates a type, using the given assembly if no assembly name is provided. </summary>
		/// <remarks> If an assembly name is given and it is short, an attempt will be made 
		/// to find a full name in the registered assemblies for it. </remarks>
		public static Type GetType(string assemblyQualifiedClassName, Assembly defaultAssembly)
		{
			string assemblyName;
			string qualifiedClassName;
			var index = assemblyQualifiedClassName.IndexOf(",");
			if (index >= 0)
			{
				assemblyName = assemblyQualifiedClassName.Substring(index + 1).Trim();
				qualifiedClassName = assemblyQualifiedClassName.Substring(0, index).Trim();
			}
			else
			{
				assemblyName = defaultAssembly.FullName;
				qualifiedClassName = assemblyQualifiedClassName.Trim();
				
				Type result = defaultAssembly.GetType(qualifiedClassName, false);
				if (result != null)
					return result;
			}
			
			return GetType(qualifiedClassName, assemblyName);	
		}

		/// <summary> Locates a type, using the calling assembly if no assembly name is provided. </summary>
		/// <remarks> If an assembly name is given and it is short, an attempt will be made 
		/// to find a full name in the registered assemblies for it. </remarks>
		public static Type GetType(string assemblyQualifiedClassName)
		{
			return GetType(assemblyQualifiedClassName, Assembly.GetCallingAssembly());	
		}

		/// <summary> Locates a type using the given name components. </summary>
		/// <remarks> If the given assembly name is short, an attempt will be made 
		/// to find a full name in the registered assemblies for it. </remarks>
		public static Type GetType(string namespaceValue, string className, string assemblyName)
		{
			return 
				GetType
				(
					(String.IsNullOrEmpty(namespaceValue) ? "" : (namespaceValue + "."))
						+ className,
					assemblyName
				);
		}

		/// <summary> Locates a type using the given name components. </summary>
		/// <remarks> If the given assembly name is short, an attempt will be made 
		/// to find a full name in the registered assemblies for it. </remarks>
		public static Type GetType(string qualifiedClassName, string assemblyName)
		{
			// Lookup a full assembly name for the given assembly name if there is one
			Assembly assembly;
			if (TryGetAssemblyByName(assemblyName, out assembly))
				assemblyName = assembly.FullName;

			var result =
				Type.GetType
				(
					qualifiedClassName + (String.IsNullOrEmpty(assemblyName) ? "" : ("," + assemblyName)), 
					false, 
					true
				);
			return 
				result != null 
					? result 
					: SearchAllAssembliesForClass(qualifiedClassName);
		}
	}
}