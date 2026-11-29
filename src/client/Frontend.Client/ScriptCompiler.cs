/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.VisualBasic;

namespace Alphora.Dataphor.Frontend.Client
{
	/// <summary> Compiles a script action's generated source into an assembly, and caches the result. </summary>
	/// <remarks>
	/// <para>
	/// Split out of <see cref="ScriptAction"/> so that the compile does not need a form: everything above it - reading
	/// the script, the <c>#unit</c> and <c>#class</c> preprocessor, the class template, the field declaration per named
	/// node and the reference paths - stays there, and only the step that turns source into an assembly is here.
	/// </para>
	/// <para>
	/// Until .NET 10 this was <c>System.CodeDom</c> (<c>CSharpCodeProvider</c>, <c>VBCodeProvider</c>), which compiles
	/// and then throws <c>PlatformNotSupportedException</c> at run time. Nothing about the script contract changes with
	/// the compiler: the template, the preprocessor tokens, the <see cref="ScriptBase"/> properties, the script
	/// properties and the shape of the error text are what applications are written against.
	/// </para>
	/// </remarks>
	public static class ScriptCompiler
	{
		/// <summary> The assembly for this source, compiled or from the cache. </summary>
		/// <remarks>
		/// Raises <see cref="ClientException.Codes.ScriptCompilerError"/> with the diagnostics on failure, and raises it
		/// again on every later request for the same compilation: a failure is cached like a success, so that a script
		/// that cannot compile does not compile once per execution.
		/// </remarks>
		public static Assembly Compile(ScriptLanguages language, string source, IList<string> referencePaths, bool withDebug)
		{
			var key = new CompilationKey(language, source, referencePaths, withDebug);
			var result = Find(key);
			if (result == null)
			{
				// Compiled outside the lock, as the CodeDom compile was, so that one slow compile does not hold up every
				// other form's script actions. Two threads can therefore compile the same script at once; the one that
				// gets to the cache first wins, and the other uses its result rather than the assembly it just loaded, so
				// that the generated types have one identity however the race went.
				result = Build(language, source, referencePaths, withDebug);
				lock (_cacheLock)
				{
					CompilationResult existing;
					if (_cache.TryGetValue(key, out existing))
						result = existing;
					else
						_cache.Add(key, result);
				}
			}

			if (result.Errors != null)
				throw new ClientException(ClientException.Codes.ScriptCompilerError, result.Errors);

			return result.Assembly;
		}

		/// <summary>
		/// Guards both dictionaries below. It is never held across a compile - only across a dictionary access and, the
		/// first time a reference path is seen, the read of that file's metadata.
		/// </summary>
		private static readonly object _cacheLock = new Object();

		/// <remarks>
		/// NOTE: keying on the reference list as well as the source means the same script compiles again whenever its
		/// reference list differs, and a session's list grows as libraries are registered into its node-type table - so
		/// a form opened before and after a library is registered is two entries and two loaded assemblies where 3.1 had
		/// one. Bounded by the distinct (script, reference list) pairs a session reaches, which for an application with a
		/// settled library set is one per script; if a long-lived session ever shows the client's memory climbing with
		/// every library it loads, this is the place to look, and an assembly load context per compilation is the only
		/// way to give the memory back.
		/// </remarks>
		private static readonly Dictionary<CompilationKey, CompilationResult> _cache = new Dictionary<CompilationKey, CompilationResult>();

		/// <summary> Metadata read from a reference path, kept for the life of the process. </summary>
		/// <remarks>
		/// The platform assembly list alone is a couple of hundred files and every distinct script is compiled against
		/// all of them, so reading each once rather than once per script is what keeps a form with many script actions
		/// from paying for the framework over and over. Keying on the path is safe because an assembly file does not
		/// change under a process that has loaded it.
		/// </remarks>
		private static readonly Dictionary<string, MetadataReference> _metadataReferences = new Dictionary<string, MetadataReference>(StringComparer.OrdinalIgnoreCase);

		private static CompilationResult Find(CompilationKey key)
		{
			lock (_cacheLock)
			{
				CompilationResult result;
				if (_cache.TryGetValue(key, out result))
					return result;
				return null;
			}
		}

		private static CompilationResult Build(ScriptLanguages language, string source, IList<string> referencePaths, bool withDebug)
		{
			var references = BuildMetadataReferences(referencePaths);

			// A fresh name per compilation, as the CodeDom compile's temporary file name was. Two assemblies loaded from
			// byte arrays are distinct whatever they are called, so a shared name would only make two identities of the
			// same generated type harder to tell apart in a stack trace.
			var assemblyName = "DataphorScript_" + Guid.NewGuid().ToString("N");

			Compilation compilation;
			switch (language)
			{
				// The language version is the compiler's own default, the newest it treats as released. It is not pinned
				// to what the .NET Framework in-box compiler accepted, because a script is written against whichever
				// client runs it and pinning would reject one written against a newer client. Later versions are additive
				// almost everywhere, so in practice a script that compiled before still compiles; "almost" because a few
				// C# versions changed overload resolution rather than only adding syntax, which no script in the sample
				// set is near.
				case ScriptLanguages.CSharp :
					compilation =
						CSharpCompilation.Create
						(
							assemblyName,
							new[] { CSharpSyntaxTree.ParseText(source, ParseOptionsForCSharp(withDebug)) },
							references,
							new CSharpCompilationOptions
							(
								OutputKind.DynamicallyLinkedLibrary,
								// CodeDom's csc command line carried "/optimize-" with "/debug+" and "/optimize+" without it,
								// which is exactly this; the program database itself is emitted below.
								optimizationLevel: withDebug ? OptimizationLevel.Debug : OptimizationLevel.Release
							)
						);
				break;

				case ScriptLanguages.VisualBasic :
					compilation =
						VisualBasicCompilation.Create
						(
							assemblyName,
							new[] { VisualBasicSyntaxTree.ParseText(source, ParseOptionsForVisualBasic(withDebug)) },
							references,
							VisualBasicOptions(withDebug)
						);
				break;

				default : throw new ClientException(ClientException.Codes.UnsupportedScriptLanguage, language);
			}

			// With debug information, a portable program database handed to Assembly.Load alongside the assembly is what
			// gives a stack trace out of a script its line numbers - what IncludeDebugInformation bought before. Both
			// streams are disposed either way; using on a null is a no-op.
			using (var code = new MemoryStream())
			using (var symbols = withDebug ? new MemoryStream() : null)
			{
				var emitResult =
					compilation.Emit
					(
						code,
						symbols,
						options: withDebug ? new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb) : null
					);

				if (!emitResult.Success)
					return new CompilationResult(FormatDiagnostics(source, emitResult.Diagnostics));

				// The default load context, which is where an in-memory CodeDom compile also put the assembly: the
				// generated types keep identity with the node assemblies the script was compiled against, and nothing
				// that was unloadable before becomes unloadable now.
				return
					new CompilationResult
					(
						withDebug
							? Assembly.Load(code.ToArray(), symbols.ToArray())
							: Assembly.Load(code.ToArray())
					);
			}
		}

		/// <summary> The conditional compilation symbols a script is compiled with. </summary>
		/// <remarks>
		/// A compatibility surface, and the one part of the command line CodeDom built that is not expressible as a
		/// compilation option: it passed csc <c>/D:DEBUG</c> and vbc <c>/D:DEBUG=1</c> when <c>IncludeDebugInformation</c>
		/// was set and neither otherwise, so a script's <c>#if DEBUG</c> followed <c>CompileWithDebug</c>. Roslyn defines
		/// nothing it is not told to, so a script with that directive would silently take the other branch without this.
		/// </remarks>
		private static CSharpParseOptions ParseOptionsForCSharp(bool withDebug)
		{
			return new CSharpParseOptions(preprocessorSymbols: withDebug ? new[] { "DEBUG" } : null);
		}

		/// <remarks> See <see cref="ParseOptionsForCSharp"/>; vbc's form of the symbol carries the value 1. </remarks>
		private static VisualBasicParseOptions ParseOptionsForVisualBasic(bool withDebug)
		{
			return
				new VisualBasicParseOptions
				(
					preprocessorSymbols: withDebug ? new[] { new KeyValuePair<string, object>("DEBUG", 1) } : null
				);
		}

		/// <summary> The Visual Basic command-line compiler's options, which is what <c>VBCodeProvider</c> compiled a script with. </summary>
		/// <remarks>
		/// <para>
		/// These are a compatibility surface: an existing script may rely on any of them, and <c>Option Strict Off</c>
		/// above all - a script that assigns across types or calls a member on <c>Object</c> compiles only with it off.
		/// Every one is set outright rather than left to the compilation's own default, so that tightening one is a
		/// visible edit to this method; <c>ScriptCompilerTest</c> pins <c>Option Strict Off</c> for the same reason.
		/// </para>
		/// <para>
		/// NOTE: accepted tradeoff - the optimization level is the exception. CodeDom passed vbc no <c>/optimize</c> at
		/// all, so a Visual Basic script was compiled unoptimized whether or not it asked for debug information, where
		/// the C# command line carried <c>/optimize+</c> without debug and <c>/optimize-</c> with it. Both languages are
		/// treated as C# was here, so a Visual Basic script is now optimized in a non-debug compile: an optimization
		/// level is not part of the script contract - it changes how fast the code runs and which frames an exception's
		/// stack trace keeps, nothing a script can read - and matching the two languages was weighed over reproducing a
		/// gap in the old command line. Revisit if a script is ever reported behaving differently with and without
		/// <c>CompileWithDebug</c>.
		/// </para>
		/// </remarks>
		private static VisualBasicCompilationOptions VisualBasicOptions(bool withDebug)
		{
			return
				new VisualBasicCompilationOptions
				(
					OutputKind.DynamicallyLinkedLibrary,
					// The template declares Public Class Script at the top level and the generated assembly is searched for
					// the type named "Script", so the compilation must add no root namespace of its own.
					rootNamespace: String.Empty,
					optionStrict: OptionStrict.Off,
					optionExplicit: true,
					optionInfer: true,
					optionCompareText: false,
					optimizationLevel: withDebug ? OptimizationLevel.Debug : OptimizationLevel.Release
				);
		}

		/// <summary> The references a script is compiled against: what the caller computed, plus the platform. </summary>
		/// <remarks>
		/// <para>
		/// CodeDom handed the compiler a command line and the framework came along for free; Roslyn is given nothing and
		/// must be told everything, down to <c>System.Runtime</c> and <c>System.Private.CoreLib</c>. The platform list is
		/// the one the host process was started with, which is also the set the compiled script will run against. The
		/// union is de-duplicated by simple assembly name with the caller's own paths winning, so that a script compiles
		/// against the same assembly it will run against and cannot be shown two identities of one type.
		/// </para>
		/// <para>
		/// NOTE: the platform list is every assembly the host was started with, not just the framework, so a script now
		/// sees the API of everything deployed beside the client - its data provider, Roslyn itself - where CodeDom
		/// showed it only the caller's list. That is additive, so no script that compiled before stops compiling for it;
		/// the one way it could bite is two of those assemblies declaring the same full type name, which would make a
		/// script that names that type ambiguous (CS0433 / BC30560) where it used to compile. Nothing in the shipped
		/// layout does, and narrowing the addition to the shared framework folder is the fix if something ever does.
		/// </para>
		/// </remarks>
		private static List<MetadataReference> BuildMetadataReferences(IList<string> referencePaths)
		{
			var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

			foreach (var path in referencePaths)
				AddReferencePath(byName, path);

			var platformAssemblies = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as String;
			if (!String.IsNullOrEmpty(platformAssemblies))
				foreach (var path in platformAssemblies.Split(Path.PathSeparator))
					AddReferencePath(byName, path);

			var references = new List<MetadataReference>(byName.Count);
			foreach (var path in byName.Values)
				references.Add(GetMetadataReference(path));
			return references;
		}

		private static void AddReferencePath(Dictionary<string, string> byName, string path)
		{
			// An assembly loaded from a byte array reports no Location, and a previously compiled script assembly is one
			// - script assemblies reach this list through the node-type table's closure - while
			// MetadataReference.CreateFromFile throws on a path that is not a file. Such an entry is dropped rather than
			// failing the compile, which leaves the compile to fail, if it fails at all, on the type the script could not
			// find rather than on a path the error text does not name.
			if (String.IsNullOrEmpty(path) || !File.Exists(path))
				return;

			var name = Path.GetFileNameWithoutExtension(path);
			if (!byName.ContainsKey(name))
				byName.Add(name, path);
		}

		private static MetadataReference GetMetadataReference(string path)
		{
			lock (_cacheLock)
			{
				MetadataReference reference;
				if (!_metadataReferences.TryGetValue(path, out reference))
				{
					reference = MetadataReference.CreateFromFile(path);
					_metadataReferences.Add(path, reference);
				}
				return reference;
			}
		}

		/// <summary> The error text a failed compile raises: one line per diagnostic, then the annotated source. </summary>
		/// <remarks>
		/// Warnings are reported alongside errors, and only when the compile failed, as CodeDom's error collection did.
		/// </remarks>
		private static string FormatDiagnostics(string source, IEnumerable<Diagnostic> diagnostics)
		{
			var reported = new List<ReportedDiagnostic>();
			foreach (var diagnostic in diagnostics)
				if (diagnostic.Severity >= DiagnosticSeverity.Warning)
					reported.Add(new ReportedDiagnostic(diagnostic));

			var errors = new StringBuilder();
			foreach (var diagnostic in reported)
				errors.AppendFormat
				(
					"{0} {1} at line ({2}) column ({3}): {4}\r\n",
					(diagnostic.IsWarning ? "Warning" : "Error"),
					diagnostic.Id,
					diagnostic.Line,
					diagnostic.Column,
					diagnostic.Message
				);
			errors.AppendFormat("Script:\r\n{0}\r\n----------End Script----------\r\n", EmbedErrorAnnotatedSourceScript(source, reported));
			return errors.ToString();
		}

		/// <summary> Emits the given source code with the given set of error messages annotated within. </summary>
		private static string EmbedErrorAnnotatedSourceScript(string sourceCode, List<ReportedDiagnostic> diagnostics)
		{
			var result = new StringBuilder(sourceCode.Length);
			var pos = 0;
			var line = 1;
			while (true)
			{
				var match = sourceCode.IndexOf("\n", pos);
				if (match >= 0)
				{
					var sourceLine = sourceCode.Substring(pos, match - pos + 1);
					result.Append(sourceLine);
					foreach (var diagnostic in diagnostics)
						if (diagnostic.Line == line)
						{
							result.Append(GenerateSpaces(sourceLine, diagnostic.Column - 1));
							result.AppendFormat("^{0}\r\n", diagnostic.Id);
						}
					pos = match + 1;
					line++;
				}
				else
					break;
			}
			return result.ToString();
		}

		/// <summary> Generate a given number of leading whitespace characters, using a given string as preference for those characters. </summary>
		/// <remarks> This ensures that the resulting string has tabs where the source line had them. </remarks>
		private static string GenerateSpaces(string source, int count)
		{
			var spaces = new StringBuilder(count);
			for (int i = 0; i < count; i++)
				if (source.Length > i && source[i] == '\t')
					spaces.Append('\t');
				else
					spaces.Append(' ');
			return spaces.ToString();
		}

		/// <summary> One diagnostic in the shape the error text reports it. </summary>
		private sealed class ReportedDiagnostic
		{
			public ReportedDiagnostic(Diagnostic diagnostic)
			{
				IsWarning = diagnostic.Severity == DiagnosticSeverity.Warning;
				Id = diagnostic.Id;
				Message = diagnostic.GetMessage();

				// Roslyn counts lines and characters from zero and CodeDom counted both from one, so a position that is
				// not moved by one here moves every reported line and column by one from what a script author used to
				// see. A diagnostic with no position in the script - a reference the compiler could not read, say - keeps
				// CodeDom's line and column 0 rather than becoming line 1 column 1.
				if (diagnostic.Location.IsInSource)
				{
					var position = diagnostic.Location.GetLineSpan().StartLinePosition;
					Line = position.Line + 1;
					Column = position.Character + 1;
				}
			}

			public readonly bool IsWarning;
			public readonly string Id;
			public readonly string Message;
			public readonly int Line;
			public readonly int Column;
		}

		/// <summary> A compiled assembly, or the error text a failed compile raises. </summary>
		private sealed class CompilationResult
		{
			public CompilationResult(Assembly assembly)
			{
				Assembly = assembly;
			}

			public CompilationResult(string errors)
			{
				Errors = errors;
			}

			public readonly Assembly Assembly;

			/// <summary> Null when the compilation succeeded. </summary>
			public readonly string Errors;
		}

		/// <summary> What makes two compilations the same one, and so what the cache is keyed on. </summary>
		/// <remarks>
		/// All four parts matter and only the source was used before (3.1 keyed the cache on the generated source text
		/// alone). The generated source carries neither the reference list, the language nor the debug flag, so two
		/// script actions with the same script text and different <c>References</c> shared one compiled assembly - and,
		/// a failed compile being cached and re-raised, an action whose <c>References</c> could not satisfy its script
		/// handed its failure to the next action with the same text and the right references, which then never compiled
		/// and reported an error naming an assembly it did list.
		/// </remarks>
		private sealed class CompilationKey : IEquatable<CompilationKey>
		{
			public CompilationKey(ScriptLanguages language, string source, IList<string> referencePaths, bool withDebug)
			{
				_language = language;
				_source = source;
				_withDebug = withDebug;
				_referencePaths = new string[referencePaths.Count];
				referencePaths.CopyTo(_referencePaths, 0);

				var hashCode = new HashCode();
				hashCode.Add((int)_language);
				hashCode.Add(_source, StringComparer.Ordinal);
				hashCode.Add(_withDebug);
				foreach (var path in _referencePaths)
					hashCode.Add(path, StringComparer.Ordinal);
				_hashCode = hashCode.ToHashCode();
			}

			private readonly ScriptLanguages _language;
			private readonly string _source;
			private readonly bool _withDebug;

			/// <remarks> Compared in order: two lists of the same paths in a different order are two compilations. </remarks>
			private readonly string[] _referencePaths;

			private readonly int _hashCode;

			public bool Equals(CompilationKey other)
			{
				if (other == null)
					return false;
				if ((_language != other._language) || (_withDebug != other._withDebug) || !String.Equals(_source, other._source, StringComparison.Ordinal))
					return false;
				if (_referencePaths.Length != other._referencePaths.Length)
					return false;
				for (int index = 0; index < _referencePaths.Length; index++)
					if (!String.Equals(_referencePaths[index], other._referencePaths[index], StringComparison.Ordinal))
						return false;
				return true;
			}

			public override bool Equals(object other)
			{
				return Equals(other as CompilationKey);
			}

			public override int GetHashCode()
			{
				return _hashCode;
			}
		}
	}
}
