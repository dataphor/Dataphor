/*
	Alphora Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Reflection;
using System.Text;
using System.Linq;

namespace Alphora.Dataphor.Frontend.Client
{
	/// <summary> Executes a client side script. </summary>
	public class ScriptAction : Action, IScriptAction
	{
		public const string SharpTemplate = 
			@"
				using System;
				using {0};
				{1}
				public class Script : {2}
				{{
					public Script(IAction AAction) : base(AAction) {{}}
					{3}
					{4}
					public override void Execute(INode ANode, EventParams AParams)
					{{
						{5}
					}}
				}}
			";

		public const string VBTemplate =
			@"
				Imports System
				Imports {0}
				{1}
				Public Class Script
						Inherits {2}
					Public Sub New(AAction As IAction)
						MyBase.New(AAction)
					End Sub
					{3}
					{4}
					Public Overrides Sub Execute(ANode as INode, AParams As EventParams)
						{5}
					End Sub
				End Class
			";

		public const string CompileUnitToken = "#unit";
		public const string EndCompileUnitToken = "#endunit";
		public const string ClassToken = "#class";
		public const string EndClassToken = "#endclass";
		
		protected override void Dispose(bool disposing)
		{
			base.Dispose(disposing);
		}

		// Language
		private ScriptLanguages _language = ScriptLanguages.CSharp;
		[DefaultValue(ScriptLanguages.CSharp)]
		[Description("Specified the language for the script.")]
		public ScriptLanguages Language
		{
			get { return _language; }
			set
			{
				if (_language != value)
				{
					_language = value;
					InvalidateResults();
				}
			}
		}

		// Script
		private string _script = String.Empty;
		[Editor("Alphora.Dataphor.DAE.Client.Controls.Design.MultiLineEditor,Alphora.Dataphor.DAE.Client.Controls", "System.Drawing.Design.UITypeEditor,System.Drawing")]
		[Description(@"The script to execute.")]
		public string Script
		{
			get { return _script; }
			set
			{
				if (_script != value)
				{
					_script = (value == null ? String.Empty : value);
					InvalidateResults();
				}
			}
		}

		// ScriptDocument
		private string _scriptDocument = String.Empty;
		// TODO: Detect changes to the document and invalidate results
		[Description("A Document expression returning a form interface to be shown. Note that the ScriptAction does not detect changes made to the document once it has been successfully compiled. If you change the document, you must invalidate the cached compiled assembly by changing the value of the document expression.")]
		[DefaultValue("")]
		[Editor("Alphora.Dataphor.Dataphoria.DocumentExpressionUIEditor,Dataphoria", "System.Drawing.Design.UITypeEditor,System.Drawing")]
		[DocumentExpressionOperator("Load")]
		public string ScriptDocument
		{
			get { return _scriptDocument; }
			set
			{
				if (_scriptDocument != value)
				{
					_scriptDocument = (value == null ? String.Empty : value);
					InvalidateResults();
				}
			}
		}

		// CompileWithDebug
		private bool _compileWithDebug = false;
		[Description("When true, the script will be compiled with debug information.")]
		[DefaultValue(false)]
		public bool CompileWithDebug
		{
			get { return _compileWithDebug; }
			set { _compileWithDebug = value; }
		}

		private string _references = "";
		[Description("Set of assembly references to use when compiling the dynamic script.  One fully qualified assembly name per line.")]
		[DefaultValue("")]
		[Editor("Alphora.Dataphor.DAE.Client.Controls.Design.MultiLineEditor,Alphora.Dataphor.DAE.Client.Controls", "System.Drawing.Design.UITypeEditor,System.Drawing")]
		public string References
		{
			get { return _references; }
			set
			{
				if (_references != value)
				{
					_references = (value == null ? String.Empty : value);
					InvalidateResults();
				}
			}
		}

		private static void PreprocessScript(string script, out string unit, out string classValue, out string execute)
		{
			// TODO: Put in lexor in for pre-processor (for comment/string support)

			int pos = script.IndexOf(CompileUnitToken);
			int endPos;
			if (pos >= 0)
			{
				endPos = script.IndexOf(EndCompileUnitToken);
				unit = script.Substring(pos + 5, endPos - (pos + 5));
				script = script.Substring(0, pos) + script.Substring(endPos + 8);
			}
			else
				unit = String.Empty;

			pos = script.IndexOf(ClassToken);
			if (pos >= 0)
			{
				endPos = script.IndexOf(EndClassToken);
				classValue = script.Substring(pos + 6, endPos - (pos + 6));
				script = script.Substring(0, pos) + script.Substring(endPos + 9);
			}
			else
				classValue = String.Empty;
			
			execute = script;
		}

		/// <summary> Composes the source a script compiles to: the template for the language, filled in. </summary>
		/// <remarks>
		/// <para>
		/// The <c>#unit</c> and <c>#class</c> sections are lifted out of the script and placed where the template puts
		/// them, and what is left becomes the body of <c>Execute</c>. <paramref name="nodeNamespace"/> is the namespace
		/// the template imports - for a form's own compile, the action class's own namespace - and
		/// <paramref name="nodeFieldDeclarations"/> the field declaration per named node in the form, which
		/// <see cref="SetNodeReferences(ScriptBase)"/> fills in after the generated class is instantiated.
		/// </para>
		/// <para>
		/// Public so that a compile can be exercised without a running form, composing the source being what produces
		/// the text <see cref="ScriptCompiler"/> is given; the repository has no InternalsVisibleTo convention to use
		/// instead.
		/// </para>
		/// </remarks>
		public static string ComposeSource(ScriptLanguages language, string nodeNamespace, string script, string nodeFieldDeclarations)
		{
			string unit;
			string classValue;
			string execute;
			PreprocessScript(script, out unit, out classValue, out execute);

			string template;
			switch (language)
			{
				case ScriptLanguages.CSharp : template = SharpTemplate; break;
				case ScriptLanguages.VisualBasic : template = VBTemplate; break;
				default : throw new ClientException(ClientException.Codes.UnsupportedScriptLanguage, language);
			}

			return String.Format
			(
				template,
				nodeNamespace,
				unit,
				typeof(ScriptBase).FullName,
				nodeFieldDeclarations,
				classValue,
				execute
			);
		}

		private string[] GetReferencedAssemblyNames(Assembly assembly)
		{
			return assembly.GetReferencedAssemblies().Select(a => Assembly.Load(a).Location)
				.Concat(References.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries).Select(a => Assembly.Load(a).Location))
				.Concat(new[] { assembly.Location })
				.ToArray();
		}
		
		private void AddReferencedAssemblies(List<string> assemblies, Assembly assembly)
		{
			// Add all assemblies referenced by the ScriptAction itself
			string[] localAssemblies = GetReferencedAssemblyNames(assembly);
			for (int index = 0; index < localAssemblies.Length; index++)
				if (!assemblies.Contains(localAssemblies[index]))
					assemblies.Add(localAssemblies[index]);

			// Add all assemblies in the node types table
			string assemblyName;
			foreach (NodeTypeEntry entry in HostNode.Session.NodeTypeTable.Entries)
			{
				assemblyName = Assembly.Load(entry.Assembly).Location;
				if (!assemblies.Contains(assemblyName))
					assemblies.Add(assemblyName);
			}
		}
		
		private string _sourceCode;
		private List<string> _referencedAssemblies;
		private Assembly _assembly;

		private void InvalidateResults()
		{
			_assembly = null;
			_referencedAssemblies = null;
			_sourceCode = null;
		}

		private bool HasScript()
		{
			return _script != String.Empty || _scriptDocument != String.Empty;
		}

		private string GetScript()
		{
			if (_scriptDocument != String.Empty)
			{
				return HostNode.Pipe.RequestDocument(_scriptDocument).AsString;
			}
			
			return _script;
		}
		
		private void BuildSourceCode()
		{
			_referencedAssemblies = new List<string>();
			AddReferencedAssemblies(_referencedAssemblies, typeof(ScriptAction).Assembly);
			// The node walk adds each node type's assembly to the reference list as it goes, so it must run before the
			// list is handed to the compiler.
			string nodeFieldDeclarations = BuildNodeReferences(_referencedAssemblies);
			_sourceCode = ComposeSource(_language, GetType().Namespace, GetScript(), nodeFieldDeclarations);
		}

		private Assembly GetCompiledAssembly()
		{
			if (_assembly == null)
			{
				if (_sourceCode == null)
					BuildSourceCode();
				_assembly = ScriptCompiler.Compile(_language, _sourceCode, _referencedAssemblies, _compileWithDebug);
			}

			return _assembly;
		}

		private ScriptBase CreateScript(Assembly assembly)
		{
			return (ScriptBase)Activator.CreateInstance(assembly.GetType("Script", true, false), new object[]{this});
		}
		
		private static string GetValidName(string name)
		{
			return name.Replace(".", "_");
		}
		
		private static bool IsValidName(string name)
		{
			if ((name == null) || (name == String.Empty) || (name == "Action") || (name == "Host") || (name == "Interface") || (name == "Form"))
				return false;

			for (int index = 0; index < name.Length; index++)
				if 
					(
						(
							(index == 0) && 
							!(Char.IsLetter(name[index]) || (name[index] == '_'))
						) || 
						(
							(index != 0) && 
							!(Char.IsLetterOrDigit(name[index]) || (name[index] == '_') || (name[index] == '.'))
						)
					)
					return false;
					
			return true;
		}
		
		private void SetNodeReferences(ScriptBase script)
		{
			SetNodeReferences(script, HostNode);
		}
		
		private void SetNodeReferences(ScriptBase script, INode node)
		{
			foreach (INode localNode in node.Children)
			{
				if (IsValidName(localNode.Name))
					SetNodeReference(script, localNode);
				SetNodeReferences(script, localNode);
			}
		}
		
		private void SetNodeReference(ScriptBase script, INode node)
		{
			FieldInfo field = script.GetType().GetField(GetValidName(node.Name), BindingFlags.Instance | BindingFlags.Public);
			if (field != null)
				field.SetValue(script, node);
		}
		
		private string BuildNodeReferences(List<string> assemblies)
		{
			List<Assembly> nodeAssemblies = new List<Assembly>();
			string declarations = ComposeNodeFieldDeclarations(_language, HostNode, nodeAssemblies);
			// One call per declared node, in walk order and with the repeats the walk produced: AddReferencedAssemblies
			// appends to a list the compiler de-duplicates by simple assembly name with the earlier entry winning, so
			// the reference list is only what it was if the sequence of calls is.
			foreach (Assembly nodeAssembly in nodeAssemblies)
				AddReferencedAssemblies(assemblies, nodeAssembly);
			return declarations;
		}

		/// <summary>
		/// The field declaration per named node under <paramref name="root"/> - what lets a script name the form's
		/// elements - with each declared node's assembly added to <paramref name="nodeAssemblies"/> as the walk reaches
		/// it, in walk order and including repeats.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The declarations are what the generated class carries as public fields, which
		/// <see cref="SetNodeReferences(ScriptBase)"/> fills in after the class is instantiated; the field type is the
		/// node's own class where a script's assembly can name it (see <see cref="ScriptVisibleType"/>), so a script
		/// reaches a member the interface does not carry. A node whose name a script could not spell -
		/// <c>IsValidName</c> decides, and rejects the four names the template already declares - gets no field.
		/// </para>
		/// <para>
		/// The walk starts at the node given rather than at the host, so that it can run with no session: a form's own
		/// compile passes its host node, and <c>FormDocumentScriptTest</c> passes the deserialized form root, which for
		/// the documents this repository ships declares the same fields because a host's only child is the form root
		/// and no shipped document names its root element.
		/// </para>
		/// <para>
		/// Public for the same reason <see cref="ComposeSource"/> is: a compile is exercised without a running form,
		/// and a test composing the declarations itself would be a second spelling of this walk.
		/// </para>
		/// </remarks>
		public static string ComposeNodeFieldDeclarations(ScriptLanguages language, INode root, IList<Assembly> nodeAssemblies)
		{
			StringBuilder script = new StringBuilder();
			BuildNodeReferences(language, nodeAssemblies, script, root);
			return script.ToString();
		}
		
		private static void BuildNodeReferences(ScriptLanguages language, IList<Assembly> nodeAssemblies, StringBuilder script, INode node)
		{
			foreach (INode localNode in node.Children)
			{
				if (IsValidName(localNode.Name))
					BuildNodeReference(language, nodeAssemblies, script, localNode);
				BuildNodeReferences(language, nodeAssemblies, script, localNode);
			}
		}
		
		/// <summary>
		/// The type a generated script may declare a field of for a node of <paramref name="nodeType"/>: the node's own
		/// class where the script's assembly can name it, and otherwise the nearest base class that it can.
		/// </summary>
		/// <remarks>
		/// A script is compiled into an assembly of its own, so it can only name a type that is visible outside the
		/// assembly the node class lives in. The shipped node-type table allows a node class that is not - the
		/// <c>texteditor</c> entry resolves to an internal class, which <c>NodeTypeRegistrationTest</c> records as a
		/// recognized exception - and naming such a class in a field declaration failed the whole compile with CS0122,
		/// so one <c>texteditor</c> on a form broke every script action on that form. Declaring the nearest visible
		/// base keeps the field, and with it as much of the node's surface as a script could name. Every node class in
		/// this repository derives from the public <c>Node</c>, so the walk stops there at the latest; the one that
		/// implemented <see cref="INode"/> without deriving from it would walk to <c>Object</c>, and
		/// <see cref="INode"/> is the more useful field type in that case.
		/// </remarks>
		public static Type ScriptVisibleType(Type nodeType)
		{
			Type type = nodeType;
			while (!type.IsVisible)
				type = type.BaseType;
			return type == typeof(object) ? typeof(INode) : type;
		}

		private static void BuildNodeReference(ScriptLanguages language, IList<Assembly> nodeAssemblies, StringBuilder script, INode node)
		{
			nodeAssemblies.Add(node.GetType().Assembly);
			string typeName = ScriptVisibleType(node.GetType()).FullName;
			switch (language)
			{
				case ScriptLanguages.CSharp : script.AppendFormat("public {0} {1};\r\n", typeName, GetValidName(node.Name)); break;
				case ScriptLanguages.VisualBasic : script.AppendFormat("Public {0} As {1}\r\n", GetValidName(node.Name), typeName); break;
				default : throw new ClientException(ClientException.Codes.UnsupportedScriptLanguage, language);
			}
		}
		
		protected override void InternalExecute(INode sender, EventParams paramsValue)
		{
			if (HasScript())
			{
				Assembly assembly = GetCompiledAssembly();
				ScriptBase script = CreateScript(assembly);
				
				try
				{
					SetNodeReferences(script);
					script.Execute(sender, paramsValue);
				}
				catch (AbortException)
				{
					throw;
				}
				catch (Exception exception)
				{
					throw new ClientException(ClientException.Codes.ScriptExecutionError, exception, Name);
				}
			}
		}
	}

	[Description("Executes an action if the script condition evaluates to true.")]
	public class ConditionalAction : BaseConditionalAction
	{
		public const string MultiStatementExpressionTemplate = "{0}.Evaluate += () => {{ {1} }};";
		public const string SingleExpressionTemplate = "{0}.Evaluate += () => {{ return {1}; }};";

		private ScriptAction _scriptAction;
		private ScriptAction ScriptAction
		{
			get 
			{ 
				if (_scriptAction == null) 			
					_scriptAction = new ScriptAction();	 					
			
				return _scriptAction; 
			}
		}
						 		
		[Editor("Alphora.Dataphor.DAE.Client.Controls.Design.MultiLineEditor,Alphora.Dataphor.DAE.Client.Controls", "System.Drawing.Design.UITypeEditor,System.Drawing")]
		[Description("The boolean expression to evaluate.  The expression can either be a single expression or a compound statement ending in an expression. The latter must include the keyword for returning the result.")]
		[DAE.Client.Design.EditorDocumentType("cs")]
		public override string Condition
		{
			get { return base.Condition; }
			set { base.Condition = value; }
		}

		// Language
		[DefaultValue(ScriptLanguages.CSharp)]
		[Description("Specified the language for the script.")]
		public ScriptLanguages Language
		{
			get { return ScriptAction.Language; }
			set { ScriptAction.Language = value; }
		}
		
		// CompileWithDebug
		[Description("When true, the script will be compiled with debug information.")]
		[DefaultValue(false)]
		public bool CompileWithDebug
		{
			get { return ScriptAction.CompileWithDebug; }
			set { ScriptAction.CompileWithDebug = value; }
		}

		/// <remarks> Only one IAction is allowed as a child action (other than the internal ScriptAction). </remarks>
		public override bool IsValidChild(Type childType)
		{
			if (_settingOwner)
				return true;
			return typeof(IAction).IsAssignableFrom(childType) && Children.Count < 1;	 			
		}	

		/// <summary> The script a condition is compiled as: the condition wrapped in one of this class's two templates. </summary>
		/// <remarks>
		/// <para>
		/// Either template assigns a handler to this node's own <see cref="Evaluate"/> event, so the script names the
		/// conditional action by <paramref name="name"/> - which is the field the node-field walk declared for it.
		/// Which template is used is decided by the condition carrying <c>return </c>: with it the condition is a
		/// compound statement that returns the result itself, and without it a single expression.
		/// </para>
		/// <para>
		/// Public for the same reason <see cref="ScriptAction.ComposeSource"/> is: a compile is exercised without a
		/// running form, and a test choosing the template itself would be a second spelling of that one branch.
		/// </para>
		/// </remarks>
		public static string ComposeConditionScript(string name, string condition)
		{
			string template = condition.IndexOf("return ") > -1 ? MultiStatementExpressionTemplate : SingleExpressionTemplate;
			return String.Format(template, name, condition);
		}

		private bool _settingOwner;
		protected override bool EvaluateCondition()
		{
			if (String.IsNullOrEmpty(Condition))
				return false;
			
			// temporarily set Owner to provide Execute dependencies, but immediately remove to prevent ScriptAction from appearing as a dependent.
			ScriptAction.Script = ComposeConditionScript(Name, Condition);
			
			_settingOwner = true;
			ScriptAction.Owner = this;
			_settingOwner = false; 	
			try
			{			
				ScriptAction.Execute();				
			}
			finally
			{
				ScriptAction.Owner = null;
			}
			return Evaluate();	
		}
		  
		public delegate bool OnEvaluate();
		public event OnEvaluate Evaluate;
	}

	// The ScriptBase class could potentially be defined by each client allowing a set of "common" 
	// functions such as "ShowMessage" to work appropriately in each client
	/// <summary> Internal class from which executed scripts descend. </summary>
	public abstract class ScriptBase
	{
		public ScriptBase(IAction action)
		{
			_action = action;
			_host = action.HostNode;
			_form = _action.FindParent(typeof(IFormInterface)) as IFormInterface;
			_interface = _action.FindParent(typeof(IInterface)) as IInterface;
		}

		private IAction _action;
		public IAction Action { get { return _action; } }
		
		private IHost _host;
		public IHost Host { get { return _host; } }
		
		private IFormInterface _form;
		public IFormInterface Form { get { return _form; } }
		
		private IInterface _interface;
		public IInterface Interface { get { return _interface; } }

		public abstract void Execute(INode sender, EventParams paramsValue);
	}
}
