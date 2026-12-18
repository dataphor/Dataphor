/*
	Alphora Dataphor
	© Copyright 2000-2009 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

#define LOADFROMLIBRARIES

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Text;
using System.Threading;

using Microsoft.Data.SqlClient;

namespace Alphora.Dataphor.DAE.Server
{
	using Alphora.Dataphor.DAE.Device.ApplicationTransaction;
	using Alphora.Dataphor.DAE.Device.Catalog;
	using Alphora.Dataphor.DAE.Device.Memory;
	using Alphora.Dataphor.DAE.Language;
	using Alphora.Dataphor.DAE.Language.D4;
	using Alphora.Dataphor.DAE.Runtime;
	using Alphora.Dataphor.DAE.Runtime.Data;
	using Alphora.Dataphor.DAE.Runtime.Instructions;
	using Alphora.Dataphor.DAE.Streams;
	using Schema = Alphora.Dataphor.DAE.Schema;
	using Alphora.Dataphor.Windows;
	using Alphora.Dataphor.BOP;

	public class Server : Engine
	{
		// Do not localize
		public const string DefaultLibraryDirectory = @"Libraries";
		public const string DefaultLibraryDataDirectory = @"LibraryData";
		public const string DefaultInstanceDirectory = @"Instances";
		public const string DefaultCatalogDirectory = @"Catalog";
		public const string DefaultCatalogDatabaseName = @"DAECatalog";
		/// <summary>The assembly qualified class name of the catalog store used when CatalogStoreClassName is not set.</summary>
		public const string DefaultCatalogStoreClassName = "Alphora.Dataphor.DAE.Store.SQLite.SQLiteStore,Alphora.Dataphor.DAE.SQLite";
		public const string DefaultBackupDirectory = @"Backup";
		public const string DefaultSaveDirectory = @"Save";
		public const string DefaultLogDirectory = @"Log";

		public Server() : base()
		{
			Alphora.Dataphor.Windows.AssemblyUtility.Initialize();
		}
		
		/// <remarks>
		/// Clearing the SQL Server client's connection pools on the way down is what 3.1 did, and it belongs here rather than
		/// on Engine: this assembly owns the SQL Server client (Connection\MSSQL*.cs), so a bare Engine cannot have opened a
		/// SQL Server connection and the engine assembly need not reference a SQL client at all (device-mssql-port). After the
		/// base call, so that the ordering is the one 3.1 had - the sessions and the catalog go first, and the pools the
		/// connections they held came from go last - and in a finally, because the call it moved out of was in one: a Stop
		/// that throws on the way down still cleared the pools before the failure propagated, and still must.
		/// </remarks>
		protected override void Dispose(bool disposing)
		{
			try
			{
				base.Dispose(disposing);
			}
			finally
			{
				SqlConnection.ClearAllPools();
			}
		}

		internal new ServerSessions Sessions { get { return base.Sessions; } }
		
		internal new IServerSession ConnectAs(SessionInfo sessionInfo)
		{
			return base.ConnectAs(sessionInfo);
		}

		protected override void InternalStart()
		{
			if (LibraryDirectory == String.Empty)
				LibraryDirectory = GetDefaultLibraryDirectory();
			base.InternalStart();
			EnsureGeneralLibraryLoaded();
		}

		public override void ClearCatalog()
		{
			// Detach the class loader events
			Catalog.ClassLoader.OnMiss -= new ClassLoaderMissedEvent(ClassLoaderMiss);
			
			base.ClearCatalog();
			EnsureGeneralLibraryLoaded();
		}

		// Indicates that this server is a full Dataphor server
		public override bool IsEngine
		{
			get { return false; }
		}

		private void EnsureGeneralLibraryLoaded()
		{
			if (!IsEngine)
			{
				// Ensure the general library is loaded
				if (!Catalog.LoadedLibraries.Contains(GeneralLibraryName))
				{
					Program program = new Program(_systemProcess);
					program.Start(null);
					try
					{
						Schema.LibraryUtility.EnsureLibraryRegistered(program, GeneralLibraryName, true);
						_systemSession.CurrentLibrary = SystemLibrary; // reset current library of the system session because it will be set by registering General
					}
					finally
					{
						program.Stop(null);
					}
				}
			}
		}

		public static string GetDefaultLibraryDirectory()
		{
			return Path.Combine(PathUtility.GetBinDirectory(), DefaultLibraryDirectory);
		}

		protected override void InternalLoadAvailableLibraries()
		{
			Schema.LibraryUtility.GetAvailableLibraries(InstanceDirectory, _libraryDirectory, Catalog.Libraries);
		}

		protected override bool DetermineFirstRun()
		{
			return ((ServerCatalogDeviceSession)_systemProcess.CatalogDeviceSession).IsEmpty();
		}

		protected override void SnapshotBaseCatalogObjects()
		{
			((ServerCatalogDeviceSession)_systemProcess.CatalogDeviceSession).SnapshotBase();
		}

		private string _catalogStoreClassName;
		/// <summary>
		/// Gets or sets the assembly qualified class name of the store used to persist the system catalog.
		/// </summary>
		/// <remarks>
		/// This property cannot be changed once the server has been started. If this property
		/// is not set, the default store class (SQLiteStore in the DAE.SQLite assembly) will be used.
		/// </remarks>
		public string CatalogStoreClassName
		{
			get { return _catalogStoreClassName; }
			set
			{
				CheckState(ServerState.Stopped);
				_catalogStoreClassName = value;
			}
		}

		/// <summary>
		/// Gets the class name of the store used to persist the system catalog.
		/// </summary>
		/// <returns>The value of the CatalogStoreClassName property if it is set, otherwise, DefaultCatalogStoreClassName (the SQLite store).</returns>
		public string GetCatalogStoreClassName()
		{
			return
				String.IsNullOrEmpty(_catalogStoreClassName)
					? DefaultCatalogStoreClassName
					: _catalogStoreClassName;
		}

		private string _catalogStoreConnectionString;
		/// <summary>
		/// Gets or sets the connection string for the store used to persist the system catalog.
		/// </summary>
		/// <remarks>
		/// <para>
		/// This property cannot be changed once the server has been started. If this property is not
		/// set, a default SQLite connection string will be built that specifies the catalog will be
		/// stored in the Catalog subfolder of the instance directory, and named DAECatalog.sqlite.
		/// </para>
		/// <para>
		/// If the CatalogStoreConnectionString is specified, the token %CatalogPath% will be replaced
		/// by the catalog directory of the instance.
		/// </para>
		/// </remarks>
		public string CatalogStoreConnectionString
		{
			get { return _catalogStoreConnectionString; }
			set
			{
				CheckState(ServerState.Stopped);
				_catalogStoreConnectionString = value;
			}
		}

		/// <summary>
		/// Gets the connection string for the store used to persist the system catalog.
		/// </summary>
		/// <returns>The value of the CatalogStoreCnnectionString property if it set, otherwise, a default SQLite connection string naming GetCatalogStoreDatabaseFileName().</returns>
		public string GetCatalogStoreConnectionString()
		{
			return
				String.IsNullOrEmpty(_catalogStoreConnectionString)
					? String.Format("Data Source={0}", GetCatalogStoreDatabaseFileName())
					: _catalogStoreConnectionString.Replace("%CatalogPath%", GetCatalogDirectory());
		}

		/// <summary>
		/// Returns the catalog directory for this instance. This is always a directory named Catalog within the instance directory.
		/// </summary>
		public string GetCatalogDirectory()
		{
			string directory = Path.Combine(InstanceDirectory, DefaultCatalogDirectory);
			if (!Directory.Exists(directory))
				Directory.CreateDirectory(directory);
			return directory;
		}

		/// <summary>The file of the default catalog store: DAECatalog.sqlite in the catalog directory of this instance.</summary>
		public string GetCatalogStoreDatabaseFileName()
		{
			return Path.Combine(GetCatalogDirectory(), Path.ChangeExtension(DefaultCatalogDatabaseName, ".sqlite"));
		}

		private readonly object _secretProtectorLock = new object();
		private Schema.ISecretProtector _secretProtector;
		/// <summary>
		/// Seals a device user's or a server link user's password under this instance's own key - the protected file beside its
		/// catalog - and recovers one sealed under it.
		/// </summary>
		/// <remarks>
		/// Built on first use rather than at start-up, and the implementation creates no file until something is actually
		/// sealed: a server that holds no recoverable secret must cost no call into the machine's key store.
		/// </remarks>
		public override Schema.ISecretProtector SecretProtector
		{
			get
			{
				lock (_secretProtectorLock)
				{
					if (_secretProtector == null)
						_secretProtector = CreateSecretProtector();
					return _secretProtector;
				}
			}
		}

		private Schema.ISecretProtector CreateSecretProtector()
		{
			// Behind the analyzer's platform guard rather than annotated, the pattern src/hosts/Cli/CommandLine.cs uses: the
			// implementation is [SupportedOSPlatform("windows")] because the key file is protected with the Windows data
			// protection API, and this project targets plain net10.0. CA1416 is never suppressed. The product is Windows-only,
			// so the branch is always taken in a deployment; off Windows a non-empty secret is refused with a message saying so,
			// which is honest where there is no equivalent to protect a key with.
			if (OperatingSystem.IsWindows())
				return new InstanceSecretProtector(GetCatalogDirectory);

			return new Schema.UnavailableSecretProtector(ServerException.Codes.SecretProtectionNeedsWindows);
		}

		private string _libraryDirectory = String.Empty;
		/// <summary> The directory the DAE uses to find available libraries. </summary>
		public string LibraryDirectory
		{
			get { return _libraryDirectory; }
			set
			{
				if (State != ServerState.Starting && State != ServerState.Stopped)
					throw new ServerException(ServerException.Codes.InvalidServerState, "Starting or Stopped");
				if ((value == null) || (value == String.Empty))
					_libraryDirectory = GetDefaultLibraryDirectory();
				else
					_libraryDirectory = value;

				string[] directories = _libraryDirectory.Split(';');

				StringBuilder libraryDirectory = new StringBuilder();
				for (int index = 0; index < directories.Length; index++)
				{
					if (!Path.IsPathRooted(directories[index]))
						directories[index] = Path.Combine(PathUtility.GetBinDirectory(), directories[index]);

					if (!Directory.Exists(directories[index]) && !IsEngine)
						Directory.CreateDirectory(directories[index]);

					if (index > 0)
						libraryDirectory.Append(";");

					libraryDirectory.Append(directories[index]);
				}

				_libraryDirectory = libraryDirectory.ToString();
			}
		}

		protected override CatalogDevice CreateCatalogDevice()
		{
			return new ServerCatalogDevice(ObjectIDGenerator.Allocate(), CatalogDeviceName);
		}
		
		protected override void LoadSystemAssemblies()
		{
			base.LoadSystemAssemblies();

			Assembly dAEAssembly = typeof(Server).Assembly;
			_systemLibrary.Assemblies.Add(dAEAssembly);
			Catalog.ClassLoader.RegisterAssembly(_systemLibrary, dAEAssembly);
		}

		public override void LoadAvailableLibraries()
		{
			base.LoadAvailableLibraries();
			lock (Catalog.Libraries)
			{
				// Ensure the general library exists
				if (!Catalog.Libraries.Contains(GeneralLibraryName))
				{
					Schema.Library generalLibrary = new Schema.Library(GeneralLibraryName);
					generalLibrary.Libraries.Add(new Schema.LibraryReference(SystemLibraryName, new VersionNumber(-1, -1, -1, -1)));
					Catalog.Libraries.Add(generalLibrary);
					string libraryDirectory = Path.Combine(Schema.LibraryUtility.GetDefaultLibraryDirectory(LibraryDirectory), generalLibrary.Name);
					if (!Directory.Exists(libraryDirectory))
						Directory.CreateDirectory(libraryDirectory);
					Schema.LibraryUtility.SaveToFile(generalLibrary, Path.Combine(libraryDirectory, Schema.LibraryUtility.GetFileName(generalLibrary.Name)));
				}
			}
		}

		private string SaveServerSettings()
		{
			StringBuilder updateStatement = new StringBuilder();

			if (MaxConcurrentProcesses != DefaultMaxConcurrentProcesses)
			{
				if (updateStatement.Length > 0)
					updateStatement.Append(", ");
				updateStatement.AppendFormat("MaxConcurrentProcesses := {0}", MaxConcurrentProcesses.ToString());
			}

			if (ProcessWaitTimeout != TimeSpan.FromSeconds(DefaultProcessWaitTimeout))
			{
				if (updateStatement.Length > 0)
					updateStatement.Append(", ");
				updateStatement.AppendFormat("ProcessWaitTimeout := TimeSpan.Ticks({0})", ProcessWaitTimeout.Ticks.ToString());
			}

			if (ProcessTerminationTimeout != TimeSpan.FromSeconds(DefaultProcessTerminationTimeout))
			{
				if (updateStatement.Length > 0)
					updateStatement.Append(", ");
				updateStatement.AppendFormat("ProcessTerminateTimeout := TimeSpan.Ticks({0})", ProcessTerminationTimeout.Ticks.ToString());
			}

			if (PlanCacheSize != DefaultPlanCacheSize)
			{
				if (updateStatement.Length > 0)
					updateStatement.Append(", ");
				updateStatement.AppendFormat("PlanCacheSize := {0}", PlanCacheSize.ToString());
			}

			if (updateStatement.Length > 0)
			{
				updateStatement.Insert(0, "update ServerSettings set { ");
				updateStatement.Append(" };\r\n");
			}

			return updateStatement.ToString();
		}

		private Statement SaveSystemDeviceSettings(Schema.Device device)
		{
			AlterDeviceStatement statement = new AlterDeviceStatement();
			statement.DeviceName = device.Name;
			statement.AlterClassDefinition = new AlterClassDefinition();
			statement.AlterClassDefinition.AlterAttributes.AddRange(device.ClassDefinition.Attributes);
			return statement;
		}

		private string SaveSystemDeviceSettings()
		{
			D4TextEmitter emitter = new D4TextEmitter();
			Block block = new Block();
			if (_tempDevice.ClassDefinition.Attributes.Count > 0)
				block.Statements.Add(SaveSystemDeviceSettings(_tempDevice));
			if (_aTDevice.ClassDefinition.Attributes.Count > 0)
				block.Statements.Add(SaveSystemDeviceSettings(_aTDevice));
			if (_catalogDevice.ClassDefinition.Attributes.Count > 0)
				block.Statements.Add(SaveSystemDeviceSettings(_catalogDevice));
			return new D4TextEmitter().Emit(block) + "\r\n";
		}

		private string SaveDeviceSettings(ServerProcess process)
		{
			D4TextEmitter emitter = new D4TextEmitter();
			Block block = new Block();

			IServerProcess localProcess = (IServerProcess)process;
			IServerCursor cursor = localProcess.OpenCursor("select Devices { ID }", null);
			try
			{
				using (IRow row = cursor.Plan.RequestRow())
				{
					while (cursor.Next())
					{
						cursor.Select(row);
						Schema.Device device = process.CatalogDeviceSession.ResolveCatalogObject((int)row[0/*"ID"*/]) as Schema.Device;
						if ((device != null) && (device.ClassDefinition.Attributes.Count > 0))
							block.Statements.Add(SaveSystemDeviceSettings(device));
					}
				}
			}
			finally
			{
				localProcess.CloseCursor(cursor);
			}

			return new D4TextEmitter().Emit(block) + "\r\n";
		}

		private string SaveSecurity(ServerProcess process, bool includeSecrets)
		{
			StringBuilder result = new StringBuilder();
			IServerProcess localProcess = (IServerProcess)process;
			IServerCursor cursor;

			// Users
			// Every statement this method writes is built as a syntax tree and emitted - by OperatorCallStatement below, or by
			// RightAssignmentStatement - rather than formatted into the script text, so that each value is quoted as the
			// language requires. OperatorCallStatement's remark says what a value formatted in between apostrophes cost.
			result.Append("// Users\r\n");

			cursor = localProcess.OpenCursor("select Users { ID }", null);
			try
			{
				using (IRow row = cursor.Plan.RequestRow())
				{
					while (cursor.Next())
					{
						cursor.Select(row);
						switch ((string)row[0/*"ID"*/])
						{
							case Engine.SystemUserID: break;
							case Engine.AdminUserID:
								if (_adminUser.Password != String.Empty)
									result.Append(OperatorCallStatement("SetEncryptedPassword", _adminUser.ID, _adminUser.Password));
								break;

							default:
								Schema.User user = process.CatalogDeviceSession.ResolveUser((string)row[0/*"ID"*/]);
								result.Append(OperatorCallStatement("CreateUserWithEncryptedPassword", user.ID, user.Name, user.Password));
								break;
						}
					}
				}
			}
			finally
			{
				localProcess.CloseCursor(cursor);
			}

			result.Append("\r\n");
			result.Append("// Device Users\r\n");

			// DeviceUsers
			cursor = localProcess.OpenCursor("select DeviceUsers join (Devices { ID Device_ID, Name Device_Name }) { User_ID, Device_ID }", null);
			try
			{
				using (IRow row = cursor.Plan.RequestRow())
				{
					while (cursor.Next())
					{
						cursor.Select(row);
						Schema.User user = process.CatalogDeviceSession.ResolveUser((string)row[0/*"User_ID"*/]);
						Schema.Device device = (Schema.Device)process.CatalogDeviceSession.ResolveCatalogObject((int)row[1/*"Device_ID"*/]);
						Schema.DeviceUser deviceUser = process.CatalogDeviceSession.ResolveDeviceUser(device, user);
						result.Append(DeviceUserStatement(deviceUser, includeSecrets));
					}
				}
			}
			finally
			{
				localProcess.CloseCursor(cursor);
			}

			result.Append("\r\n");
			result.Append("// User Roles\r\n");

			// UserRoles
			cursor = localProcess.OpenCursor("select UserRoles where Role_Name <> 'System.User'", null);
			try
			{
				using (IRow row = cursor.Plan.RequestRow())
				{
					while (cursor.Next())
					{
						cursor.Select(row);

						result.Append(OperatorCallStatement("AddUserToRole", (string)row[0/*"User_ID"*/], (string)row[1/*"Role_Name"*/]));
					}
				}
			}
			finally
			{
				localProcess.CloseCursor(cursor);
			}

			result.Append("\r\n");
			result.Append("// User Right Assignments\r\n");

			// UserRightAssignments
			SaveRightAssignments(process, result, UserRightAssignmentsExpression, GranteeType.User);

			result.Append("\r\n");
			result.Append("// Role Right Assignments\r\n");

			// RoleRightAssignments
			// NOTE: every row is emitted, and deliberately without the Role_Name <> 'System.User' filter the User Roles cursor
			// above carries: a membership of System.User is automatic, but a right granted to or revoked from System.User is
			// exactly the administrator decision this block exists to carry, and that role is where most such decisions live.
			// The cost is size: a first-run catalog already holds about 1,185 role right assignments, all of them registration's
			// own, so this block is about 109 KB where the rest of the script is under 1 KB (re-measured 2026-12-07, after the
			// object-anchored form below; it was 85 KB in the form that named each right). Filtering registration's grants out
			// by guessing from the role and the right was rejected - the table holds only the role, the right and the flag, so
			// nothing distinguishes an administrator's assignment from registration's, and any such filter silently loses the
			// class of decision this block exists to carry. Shrinking the script soundly means recording provenance: a column on
			// DAERoleRightAssignments across the three stores.
			// Both blocks read their assignments joined to Rights, because the object a right was named for is what the
			// statement has to name rather than the right itself - RightAssignmentStatement below says why - and the join is a
			// left one because an assignment whose right has no Rights row at all is junk the script must not carry forward.
			SaveRightAssignments(process, result, RoleRightAssignmentsExpression, GranteeType.Role);

			result.Append("\r\n");
			return result.ToString();
		}

		/// <summary>The statement that recreates one device login, with its password in the stored form or in the clear.</summary>
		/// <remarks>
		/// The two forms call different operators because they have to. security-instance-key narrowed
		/// CreateDeviceUserWithEncryptedPassword to a value sealed under the reading instance's own key, so a password in the clear
		/// handed to it is refused at the catalog-write seam; CreateDeviceUser is the operator that takes a password and seals it,
		/// which is what the instance replaying the script has to do with a recovered one. The empty password recovers as the empty
		/// string and is emitted as an empty literal, which CreateDeviceUser stores as the empty secret again rather than sealing a
		/// value of its own.
		/// </remarks>
		private string DeviceUserStatement(Schema.DeviceUser deviceUser, bool includeSecrets)
		{
			if (includeSecrets)
				return OperatorCallStatement("CreateDeviceUser", deviceUser.User.ID, deviceUser.Device.Name, deviceUser.DeviceUserID, SecretProtector.Unseal(deviceUser.DevicePassword), deviceUser.ConnectionParameters);

			return OperatorCallStatement("CreateDeviceUserWithEncryptedPassword", deviceUser.User.ID, deviceUser.Device.Name, deviceUser.DeviceUserID, deviceUser.DevicePassword, deviceUser.ConnectionParameters);
		}

		/// <summary>One operator call as a statement of the script, written by the emitter rather than formatted into text.</summary>
		/// <remarks>
		/// The emitter doubles an apostrophe in a string literal as the language requires, which formatting the value into the
		/// statement text does not: a catalog holding an account whose display name is O'Brien exported a script that could not
		/// be replayed at all, and because a client parses a whole script before running any of it, nothing in the script was
		/// applied. Every value these statements carry is a string, and none of them is ever null - Schema.User and
		/// Schema.DeviceUser coerce a null to String.Empty - so there is no nil to emit here; a ValueExpression over a null
		/// would emit nothing at all rather than an empty literal.
		/// </remarks>
		private static string OperatorCallStatement(string operatorName, params string[] arguments)
		{
			CallExpression call = new CallExpression();
			call.Identifier = operatorName;
			foreach (string argument in arguments)
				call.Expressions.Add(new ValueExpression(argument));
			// A lone statement emits without its terminator; D4Emitter adds one only inside a Block.
			return new D4TextEmitter().Emit(new ExpressionStatement(call)) + ";\r\n";
		}

		/// <summary>The right assignments of an account, with the catalog object of each assignment's right where it has one.</summary>
		/// <remarks>
		/// A left join: an assignment whose right has no Rights row at all gets a nil Catalog_Object_ID rather than vanishing,
		/// and such rows - which this server wrote itself, before the object-anchored form below - are exactly what the script
		/// must notice. The grantee column is renamed so that one helper reads both tables by column name.
		/// </remarks>
		private const string UserRightAssignmentsExpression =
			"select UserRightAssignments left join (Rights rename { Name Right_Name }) { User_ID Grantee, Right_Name, IsGranted, Catalog_Object_ID }";

		/// <summary>The right assignments of a role, shaped as UserRightAssignmentsExpression shapes an account's.</summary>
		private const string RoleRightAssignmentsExpression =
			"select RoleRightAssignments left join (Rights rename { Name Right_Name }) { Role_Name Grantee, Right_Name, IsGranted, Catalog_Object_ID }";

		/// <summary>Appends one statement per row of a right-assignment table: see RightAssignmentStatement for the forms they take.</summary>
		/// <remarks>
		/// An assignment reverted with RevertRightForUser or RevertRightForRole is deleted rather than flagged, so the cursor
		/// never sees it and there is no revert arm here.
		/// </remarks>
		private static void SaveRightAssignments(ServerProcess process, StringBuilder result, string expression, GranteeType granteeType)
		{
			IServerProcess localProcess = (IServerProcess)process;
			IServerCursor cursor = localProcess.OpenCursor(expression, null);
			try
			{
				using (IRow row = cursor.Plan.RequestRow())
				{
					while (cursor.Next())
					{
						cursor.Select(row);

						result.Append
						(
							RightAssignmentStatement
							(
								process,
								granteeType,
								(string)row["Grantee"],
								(string)row["Right_Name"],
								(bool)row["IsGranted"],
								row.HasValue("Catalog_Object_ID") ? (int?)row["Catalog_Object_ID"] : null
							)
						);
					}
				}
			}
			finally
			{
				localProcess.CloseCursor(cursor);
			}
		}

		/// <summary>The statement that carries one right assignment into another catalog, in one of three forms.</summary>
		/// <remarks>
		/// A right the server named after a catalog object - a table's Select right, an operator's Execute right - is emitted as
		/// a grant or revoke anchored on the object (<c>revoke { Execute } on .General.Probe(const System.Integer) from role
		/// .General.Reporters</c>), so that the compiler forms the right name from the object it resolves in whatever catalog the
		/// statement is replayed into. Naming the right itself does not survive a rebuild: an operator's catalog name embeds the
		/// object ID the server handed it (General.Probe0000002236), a catalog with a different history hands out a different one,
		/// and all four of GrantRightToUser, RevokeRightFromUser, GrantRightToRole and RevokeRightFromRole accept a right that
		/// does not exist - so such a statement writes a row nothing will consult and the administrator's decision is not applied.
		/// The direction that matters is the revoke: a library's own registration script re-grants under the new numbering what
		/// the revoke failed to take away, so the rebuilt catalog holds a right that was deliberately taken away. The
		/// object-anchored form also fails its statement loudly where the object is not there, which a rebuild that replays the
		/// state script before registering the libraries now sees (docs/migration-notes/catalog-and-libraries.md).
		///
		/// A standalone right - one with no catalog object, which is every System.* server right and every right an application
		/// made with create right - keeps the operator-call form, because its name is author-given and so already stable.
		///
		/// The third form is a comment and nothing executable, for an assignment that authorizes nothing where it stands: one
		/// whose right has no Rights row at all, or whose right is not among the rights of the object it is named for. Those are
		/// rows the defect above already wrote into deployed catalogs, each export adding its predecessor's; carrying them
		/// forward would only hand the junk to the next generation. Dropping an object deletes its rights and their assignments
		/// (CatalogStore.DeletePersistentObject), so a live assignment cannot reach this form.
		///
		/// A Rights row naming a catalog object the catalog has not got is not a fourth form: only a damaged catalog holds one,
		/// and ResolveCatalogObject raises for it rather than answering nil, so the export fails and says which object it could
		/// not load. That is the right answer and not an oversight - an assignment that may well be live is not demoted to a
		/// comment on a guess, silently dropping a decision being the defect this method exists to fix.
		/// </remarks>
		private static string RightAssignmentStatement(ServerProcess process, GranteeType granteeType, string grantee, string rightName, bool isGranted, int? catalogObjectID)
		{
			// What a Rights row that is about no catalog object carries, and Schema.Right's default.
			const int NoCatalogObjectID = -1;

			if (!catalogObjectID.HasValue)
				return DroppedAssignmentComment(granteeType, grantee, rightName, isGranted, "the catalog has no right of that name");

			if (catalogObjectID.Value == NoCatalogObjectID)
				return
					OperatorCallStatement
					(
						(isGranted ? "GrantRightTo" : "RevokeRightFrom") + (granteeType == GranteeType.Role ? "Role" : "User"),
						rightName,
						grantee
					);

			// NOTE: this resolves - and so loads, where the session has not loaded it yet - the catalog object of every object
			// right assignment. Measured 2026-12-07 in Debug, as the difference between evaluating ScriptServerState() and a
			// constant on a freshly started in-process engine: about 1.0 s over a bare catalog's 1,176 object right assignments
			// and about 1.8 s over the 1,351 of the five-library sample set. If the export of a large application catalog ever
			// shows up as slow, this is the loop; the Operators table cannot stand in for the resolution, its Signature column
			// carrying no operand modifiers, which GetObjectSpecifier below has to emit.
			Schema.CatalogObject objectValue = process.CatalogDeviceSession.ResolveCatalogObject(catalogObjectID.Value);

			// GetRights is where the server composed the name, as the object's own name plus one of Schema.RightNames' suffixes,
			// so it both says whether this right is really the object's and gives the suffix the right list needs.
			if (Array.IndexOf(objectValue.GetRights(), rightName) < 0)
				return DroppedAssignmentComment(granteeType, grantee, rightName, isGranted, String.Format("it is not one of the rights of {0}, the catalog object it is named for", objectValue.Name));

			RightStatementBase statement = isGranted ? (RightStatementBase)new GrantStatement() : new RevokeStatement();
			statement.RightType = RightSpecifierType.List;
			statement.Rights.Add(new RightSpecifier(rightName.Substring(objectValue.Name.Length)));
			statement.Target = GetObjectSpecifier(objectValue);
			statement.GranteeType = granteeType;
			// A role grantee is emitted as an identifier and an account's as a string literal, so only the role needs rooting.
			statement.Grantee = granteeType == GranteeType.Role ? Schema.Object.EnsureRooted(grantee) : grantee;
			// A lone statement emits without its terminator; D4Emitter adds one only inside a Block.
			return new D4TextEmitter().Emit(statement) + ";\r\n";
		}

		/// <summary>The comment the script carries in place of a right assignment that authorizes nothing where it stands.</summary>
		/// <remarks>
		/// The values are flattened to one line, which is the comment's equivalent of the quoting a statement's literals get: a
		/// line comment ends at the first line break, so an account name holding one would leave the rest of the sentence
		/// standing as a statement and cost the whole script exactly as an unquoted apostrophe does (verified 2026-12-13). The
		/// text is prose for whoever reads the script and nothing reads it back, so flattening loses nothing.
		/// </remarks>
		private static string DroppedAssignmentComment(GranteeType granteeType, string grantee, string rightName, bool isGranted, string reason)
		{
			return
				String.Format
				(
					"// Not carried forward: the {0} of right {1} {2} {3} - {4}.\r\n",
					isGranted ? "grant" : "revoke",
					SingleLine(rightName),
					isGranted ? "to" : "from",
					granteeType == GranteeType.Role ? "role " + SingleLine(grantee) : String.Format("user '{0}'", SingleLine(grantee)),
					reason
				);
		}

		/// <summary>One value with each of its line breaks replaced by a space, so that it cannot end the comment it sits in.</summary>
		private static string SingleLine(string value)
		{
			return value.Replace("\r\n", " ").Replace("\r", " ").Replace("\n", " ");
		}

		/// <summary>Names a catalog object in a security statement: an operator by name and signature, anything else by name.</summary>
		/// <remarks>
		/// Rooted, so that the statement resolves against the catalog rather than against wherever the replaying session's name
		/// resolution path happens to point. The operand modifiers are not decoration: Schema.SignatureElement.Equals
		/// distinguishes var from the other modifiers, and shipped libraries declare operators with var operands
		/// (Frontend.Applications_DefaultDescription(var ARow : ...)), so a specifier that left them out would not resolve. This
		/// is the shape Schema.Operator.EmitDropStatement emits, for the same reason.
		/// </remarks>
		private static CatalogObjectSpecifier GetObjectSpecifier(Schema.CatalogObject objectValue)
		{
			CatalogObjectSpecifier specifier = new CatalogObjectSpecifier();
			Schema.Operator operatorValue = objectValue as Schema.Operator;
			if (operatorValue == null)
				specifier.ObjectName = Schema.Object.EnsureRooted(objectValue.Name);
			else
			{
				specifier.ObjectName = Schema.Object.EnsureRooted(operatorValue.OperatorName);
				specifier.IsOperator = true;
				foreach (Schema.Operand operand in operatorValue.Operands)
					specifier.FormalParameterSpecifiers.Add(new FormalParameterSpecifier(operand.Modifier, operand.DataType.EmitSpecifier(EmitMode.ForCopy)));
			}
			return specifier;
		}

		/// <summary>Returns a script to recreate the server state, each secret in the form the catalog holds.</summary>
		/// <remarks>
		/// Nothing in this repository calls this overload any more - the operator node calls the two-argument one - and it is kept
		/// because <see cref="Server"/> is a public type a custom extension reaches: removing it would break such a caller's
		/// compilation for nothing. Not a default argument instead, which would be the same break at the binary level.
		/// </remarks>
		public string ScriptServerState(ServerProcess process)
		{
			return ScriptServerState(process, false);
		}

		/// <summary>Returns a script to recreate the server state, optionally with the recoverable secrets in the clear.</summary>
		/// <remarks>
		/// <para>
		/// With <paramref name="includeSecrets"/> false - what <c>ScriptServerState()</c> evaluates, and what a rebuild of an
		/// instance in place replays - every credential is emitted in the form the catalog holds: an account's password as the
		/// one-way hash it is, a device login's as the value this instance's key sealed. Such a script rebuilds this instance's
		/// catalog and no other, the sealed half being refused anywhere else as the work of another instance.
		/// </para>
		/// <para>
		/// With it true - <c>ScriptServerState(true)</c>, which <c>dataphor catalog export --server-state --include-secrets</c>
		/// evaluates - a device login's password is recovered and emitted in the clear, which is what a rebuild on another machine
		/// needs. Two of the other secrets are the same either way, and the documentation says so rather than letting the switch
		/// imply otherwise: an account's password is a hash, which cannot be put in the clear and does not need to be, having no
		/// instance-specific input and so replaying anywhere; a device's own password is a class-definition attribute, which
		/// SaveDeviceSettings emits verbatim in both forms of the script. A server link user's is in neither form - a link's users
		/// are emitted into the link's own create statement, which goes out with the library the link belongs to
		/// (ScriptLibrary, not ScriptCatalog: a link created by an ordinary script belongs to General, and ScriptCatalog emits the
		/// library loads and the objects of no library - measured 2026-12-17), and moving them here is filed as
		/// debt-a-catalog-script-carries-a-server-links-credentials.
		/// </para>
		/// <para>
		/// A secret this instance cannot recover - a catalog restored without the key file that was beside it - fails the call,
		/// naming the key and the remedy, rather than letting a value that is not the password into the script. Failing here is
		/// the point: such a script would otherwise be found out on the machine being rebuilt onto, where this error's remedy -
		/// set each password again - is no longer available, the passwords being what was lost.
		/// </para>
		/// </remarks>
		public string ScriptServerState(ServerProcess process, bool includeSecrets)
		{
			StringBuilder builder = new StringBuilder();
			builder.Append("// Server Settings\r\n");
			builder.Append(SaveServerSettings());

			builder.Append("\r\n");
			builder.Append("// Device Settings\r\n");
			builder.Append(SaveDeviceSettings(process));
			builder.Append("\r\n");

			builder.Append(SaveSecurity(process, includeSecrets));
			return builder.ToString();
		}

		protected override void LoadServerState()
		{
			ServerCatalogDeviceSession catalogDeviceSession = (ServerCatalogDeviceSession)_systemProcess.CatalogDeviceSession;
			
			// Load server configuration settings
			catalogDeviceSession.LoadServerSettings(this);

			// Raise the object ID generator above every identifier the catalog store holds. It is raised and never
			// set, because the built-in objects created before the store was read are already numbered above the
			// maximum of an empty or first-run store.
			ObjectIDGenerator.EnsureAllocatedThrough(catalogDeviceSession.GetMaxObjectID());

			// Insert a row into TableDee...
			RunScript(_systemProcess, "insert table { row { } } into TableDee;");

			// Ensure all loaded libraries are loaded
			_systemProcess.CatalogDeviceSession.ResolveLoadedLibraries();
		}
		
		#region Logging

		private string GetLogFileName()
		{
			string logFileName = GetLogFileName(MaxLogs);
			if (File.Exists(logFileName))
				File.Delete(logFileName);
			for (int index = MaxLogs - 1; index >= 0; index--)
			{
				logFileName = GetLogFileName(index);
				if (File.Exists(logFileName))
					File.Move(logFileName, GetLogFileName(index + 1));
			}
			return GetLogFileName(0);
		}

		private string GetLogName(int logIndex)
		{
			return String.Format("{0}{1}", ServerLogName, logIndex == 0 ? " (current)" : logIndex.ToString());
		}

		// NOTE: this creates the folder whatever LoggingEnabled says, and ListLogs and ShowLog reach it, so a server
		// started with logging off still acquires an empty Log folder once a client asks for its log list (the D4
		// operator Diagnostics.ListLogs, which Dataphoria's log view derives over). Harmless as it stands - the folder is
		// empty and the start itself writes nothing into it - but a check that a logging-off instance left no Log folder
		// behind must make no such call, and a second caller that creates it on a logging-off server would be a fault;
		// create it in StartLog alone if that happens.
		private string GetLogDirectory()
		{
			string result = Path.Combine(InstanceDirectory, DefaultLogDirectory);
			Directory.CreateDirectory(result);
			return result;
		}

		private string GetLogFileName(int logIndex)
		{
			return Path.Combine(GetLogDirectory(), String.Format("{0}{1}.log", ServerLogName, logIndex == 0 ? String.Empty : logIndex.ToString()));
		}

		public override List<string> ListLogs()
		{
			List<string> logList = new List<string>();
			for (int index = 0; index <= MaxLogs; index++)
			{
				string logName = GetLogName(index);
				string logFileName = GetLogFileName(index);
				if (File.Exists(logFileName))
					logList.Add(logName);
			}

			return logList;
		}

		private FileStream _logFile;
		private StreamWriter _log;

		public EventLogEntryType LogEntryTypeToEventLogEntryType(LogEntryType entryType)
		{
			switch (entryType)
			{
				case LogEntryType.Error : return EventLogEntryType.Error;
				case LogEntryType.Warning : return EventLogEntryType.Warning;
				default : return EventLogEntryType.Information;
			}
		}
		
		public override void LogMessage(LogEntryType entryType, string description)
		{
			if (LoggingEnabled)
			{
				if (IsAdministrator() && (System.Environment.OSVersion.Platform == PlatformID.Win32NT))
					try
					{
						EventLog.WriteEntry(ServerSourceName, String.Format("Server: {0}\r\n{1}", Name, description), LogEntryTypeToEventLogEntryType(entryType));
					}
					catch
					{
						// ignore an error writing to the event log (it's probably complaining that it's full)
					}

				if (_log != null)
				{
					lock (_log)
					{
						_log.Write
						(
							String.Format
							(
								"{0} {1}{2}\r\n",
								DateTime.Now.ToString("yyyy/MM/dd HH:mm:ss.ffff"),
								(entryType == LogEntryType.Information) ?
									String.Empty :
									String.Format("{0}: ", entryType.ToString()),
								description
							)
						);
					}
				}
			}
		}

		protected override void StartLog()
		{
			if (LoggingEnabled)
			{
				if (!IsEngine && IsAdministrator())
				{
					if (!EventLog.SourceExists(ServerSourceName))
						EventLog.CreateEventSource(ServerSourceName, ServerLogName);
				}
				try
				{
					OpenLogFile(GetLogFileName());
				}
				catch
				{
					StopLog();
					if (!IsEngine)
						throw; // Eat the error if this is a repository
				}

				LogEvent(DAE.Server.LogEvent.LogStarted);
			}
		}

		private bool IsAdministrator()
		{
			if (System.Environment.OSVersion.Platform == PlatformID.Win32NT)
			{
				WindowsIdentity wID = WindowsIdentity.GetCurrent();
				WindowsPrincipal wP = new WindowsPrincipal(wID);
				return wP.IsInRole(WindowsBuiltInRole.Administrator);
			}
			else
				return (false); // Might not be Windows
		}

		protected override void StopLog()
		{
			if (LoggingEnabled && (_log != null))
			{
				LogEvent(DAE.Server.LogEvent.LogStopped);
				try
				{
					CloseLogFile();
				}
				finally
				{
					_log = null;
					_logFile = null;
				}
			}
		}

		private void OpenLogFile(string logFileName)
		{
			_logFile = new FileStream(logFileName, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
			_logFile.Position = _logFile.Length;
			_log = new StreamWriter(_logFile);
			_log.AutoFlush = true;
		}

		private void CloseLogFile()
		{
			_log.Flush();
			_log.Close();
			_logFile.Close();
		}

		public string ShowLog()
		{
			if (LoggingEnabled && (_log != null))
			{
				string logFileName = _logFile.Name;
				CloseLogFile();
				try
				{
					using (StreamReader reader = new StreamReader(logFileName))
					{
						return reader.ReadToEnd();
					}
				}
				finally
				{
					OpenLogFile(logFileName);
				}
			}

			return String.Empty;
		}

		public string ShowLog(int logIndex)
		{
			if (logIndex == 0)
				return ShowLog();
			else
			{
				using (StreamReader reader = new StreamReader(GetLogFileName(logIndex)))
				{
					return reader.ReadToEnd();
				}
			}
		}

		#endregion

		private string _instanceDirectory;
		/// <summary>
		/// The primary data directory for the instance. All write activity for the server should occur in this directory (logging, catalog, device data, etc.,.)
		/// </summary>
		public string InstanceDirectory
		{
			get
			{
				if (State != ServerState.Stopped)
				{
					if (String.IsNullOrEmpty(_instanceDirectory))
						_instanceDirectory = Name;

					// Relative to the machine's instance folder, so that a redirected folder (InstanceManager.InstanceDirectory,
					// DATAPHOR_INSTANCE_DIRECTORY) carries the instance's own data with it and the path is computed in one place.
					if (!Path.IsPathRooted(_instanceDirectory))
						_instanceDirectory = Path.Combine(InstanceManager.GetInstanceDirectory(), _instanceDirectory);

					if (!Directory.Exists(_instanceDirectory))
						Directory.CreateDirectory(_instanceDirectory);
				}

				return _instanceDirectory;
			}
			set
			{
				CheckState(ServerState.Stopped);
				_instanceDirectory = value;
			}
		}

		private string _administratorPassword;
		/// <summary>
		/// Supplies the password to put on the built-in <c>Admin</c> account if this server's next start is the one that
		/// creates its catalog; a null or empty <paramref name="password"/> supplies nothing.
		/// </summary>
		/// <remarks>
		/// <para>
		/// One shot, and write-only: the value is held until the start that creates a catalog applies it and is cleared
		/// there, and it is never readable back off a running server, which is why this is a method rather than a property.
		/// Called twice before a start, the last call wins. Called with null or the empty string it is as though it had never
		/// been called, so a caller passing on whatever an operator typed needs no branch of its own - and because the empty
		/// string is already the stored form of no password, an explicit "no password" and silence are the same thing here.
		/// </para>
		/// <para>
		/// A password supplied to a start that does <em>not</em> create a catalog changes nothing: an instance that already
		/// exists keeps the administrator password it has, and that start says so through
		/// <see cref="AdministratorPasswordNotAppliedWarning"/>. Applying it on a first run only is the whole point - an
		/// operator who means to change an existing instance's password uses the command that says so.
		/// </para>
		/// <para>
		/// On <see cref="Server"/> and not on <see cref="Engine"/> deliberately: a bare engine is in-process, has no catalog
		/// store and creates no <c>Admin</c> row anybody can log in as, so the capability would mean nothing on it.
		/// </para>
		/// </remarks>
		// NOTE: deliberately not a ServerConfiguration setting, and that is the first thing a later reader will want to
		// "fix". A ServerConfiguration is serialized to the machine's instance list
		// (%ProgramData%\Alphora\Dataphor\<major>\ServerConfigurations.config), which is a world-readable file and a
		// compatibility surface, so a password attribute there would trade one weak default for a worse one. It is a
		// host-and-server value for the same reason DataphorServiceHost.ConnectionIdleTimeInSeconds is one: something a host
		// application hands in from wherever it got it, never something an instance carries.
		public void SupplyAdministratorPassword(string password)
		{
			CheckState(ServerState.Stopped);
			// Normalized here rather than at every use, so "nothing supplied" has one representation.
			_administratorPassword = String.IsNullOrEmpty(password) ? null : password;
		}

		private string _administratorPasswordNotAppliedWarning;
		/// <summary>The warning the last start wrote because an administrator password it was given could not be applied, or null when it wrote none.</summary>
		/// <remarks>
		/// Beside <c>DataphorServiceHost.UnsetAdministratorPasswordWarning</c> and for the same reason: the warning goes to
		/// this server's own log, and a test has no log to read, this suite running its servers with logging off because a
		/// logging server in an elevated process also writes the Windows event log.
		/// </remarks>
		// NOTE: unlike DataphorServiceHost.UnsetAdministratorPasswordWarning, which Stop nulls, this survives a stop - and so
		// does a password a start that failed before the report above never let go of. Engine's stop path has no virtual hook
		// to clear either on, and widening the base class for this alone is not worth it while no shipped path reuses a Server
		// object across hosts: DataphorServiceHost builds one per Start and drops it in Stop. Revisit if one is ever restarted
		// in place.
		public string AdministratorPasswordNotAppliedWarning { get { return _administratorPasswordNotAppliedWarning; } }

		protected override void InternalRegisterCoreSystemObjects()
		{
			base.InternalRegisterCoreSystemObjects();

			var catalogSession = (ServerCatalogDeviceSession)_systemProcess.CatalogDeviceSession;

			// The administrator password a host supplied for this instance, applied as the account is created and let go of
			// here. Through SetUserPassword rather than by assigning _adminUser.Password, so that the cached account object and
			// the store row move together and this takes the same path the SetPassword operator takes - which is what keeps a
			// later change to how a password is stored a change in one place. It runs inside the transaction
			// RegisterCoreSystemObjects opened, so a first run that fails takes the password back with the catalog it was going
			// into; the plaintext is let go of as soon as it is used, rather than sitting on this object for the life of the
			// process.
			if (_administratorPassword != null)
			{
				catalogSession.SetUserPassword(AdminUserID, Schema.SecurityUtility.HashPassword(_administratorPassword));
				_administratorPassword = null;
			}
			
			// Grant usage rights on the Temp and A/T devices to the User role
			catalogSession.GrantRightToRole(_tempDevice.GetRight(Schema.RightNames.CreateStore), _userRole.ID);
			catalogSession.GrantRightToRole(_tempDevice.GetRight(Schema.RightNames.AlterStore), _userRole.ID);
			catalogSession.GrantRightToRole(_tempDevice.GetRight(Schema.RightNames.DropStore), _userRole.ID);
			catalogSession.GrantRightToRole(_tempDevice.GetRight(Schema.RightNames.Read), _userRole.ID);
			catalogSession.GrantRightToRole(_tempDevice.GetRight(Schema.RightNames.Write), _userRole.ID);

			catalogSession.GrantRightToRole(_aTDevice.GetRight(Schema.RightNames.CreateStore), _userRole.ID);
			catalogSession.GrantRightToRole(_aTDevice.GetRight(Schema.RightNames.AlterStore), _userRole.ID);
			catalogSession.GrantRightToRole(_aTDevice.GetRight(Schema.RightNames.DropStore), _userRole.ID);
			catalogSession.GrantRightToRole(_aTDevice.GetRight(Schema.RightNames.Read), _userRole.ID);
			catalogSession.GrantRightToRole(_aTDevice.GetRight(Schema.RightNames.Write), _userRole.ID);

			// Create and register the system rights
			// NOTE: this method runs only on a first-time start for a given catalog store - InternalInitializeCatalog calls
			// ResolveCoreSystemObjects instead on every later start, and that resolves users, roles and devices and touches
			// rights not at all. So a right added here reaches catalogs this build creates and no catalog that already exists,
			// whose administrator has to create it by hand (docs/users-guide/security.md says how). Keep the list in step with
			// Schema.RightNames: SystemRightRegistrationTest holds the two against each other, because a right the compiler
			// checks and the catalog does not contain is answered *granted* by CatalogStore.UserHasRight rather than refused.
			catalogSession.InsertRight(Schema.RightNames.CreateType, _systemUser.ID);
			catalogSession.InsertRight(Schema.RightNames.CreateTable, _systemUser.ID);
			catalogSession.InsertRight(Schema.RightNames.CreateView, _systemUser.ID);
			catalogSession.InsertRight(Schema.RightNames.CreateOperator, _systemUser.ID);
			catalogSession.InsertRight(Schema.RightNames.CreateDevice, _systemUser.ID);
			catalogSession.InsertRight(Schema.RightNames.CreateServer, _systemUser.ID);
			catalogSession.InsertRight(Schema.RightNames.CreateConstraint, _systemUser.ID);
			catalogSession.InsertRight(Schema.RightNames.CreateReference, _systemUser.ID);
			catalogSession.InsertRight(Schema.RightNames.CreateUser, _systemUser.ID);
			catalogSession.InsertRight(Schema.RightNames.CreateRole, _systemUser.ID);
			catalogSession.InsertRight(Schema.RightNames.CreateRight, _systemUser.ID);
			catalogSession.InsertRight(Schema.RightNames.AlterUser, _systemUser.ID);
			catalogSession.InsertRight(Schema.RightNames.DropUser, _systemUser.ID);
			catalogSession.InsertRight(Schema.RightNames.MaintainSystemDeviceUsers, _systemUser.ID);
			catalogSession.InsertRight(Schema.RightNames.MaintainUserSessions, _systemUser.ID);
			catalogSession.InsertRight(Schema.RightNames.HostImplementation, _systemUser.ID);

			// Grant create rights to the User role
			catalogSession.GrantRightToRole(Schema.RightNames.CreateType, _userRole.ID);
			catalogSession.GrantRightToRole(Schema.RightNames.CreateTable, _userRole.ID);
			catalogSession.GrantRightToRole(Schema.RightNames.CreateView, _userRole.ID);
			catalogSession.GrantRightToRole(Schema.RightNames.CreateOperator, _userRole.ID);
			catalogSession.GrantRightToRole(Schema.RightNames.CreateDevice, _userRole.ID);
			catalogSession.GrantRightToRole(Schema.RightNames.CreateServer, _userRole.ID);
			catalogSession.GrantRightToRole(Schema.RightNames.CreateConstraint, _userRole.ID);
			catalogSession.GrantRightToRole(Schema.RightNames.CreateReference, _userRole.ID);
			// CreateServer above and CreateRight here are granted rather than withheld because until this build neither right
			// existed, and a missing right is implicitly granted: withholding them would close two statements that work today.
			// A site that wants them closed revokes them - which is what creating them makes possible at all.
			catalogSession.GrantRightToRole(Schema.RightNames.CreateRight, _userRole.ID);
		}

		protected override void InternalStarted()
		{
			base.InternalStarted();
			ReportAdministratorPasswordNotApplied();
		}

		/// <summary>Reports an administrator password this start was given and did not apply, and lets go of it.</summary>
		/// <remarks>
		/// A password is still held by the time a start finishes only when that start created no catalog:
		/// <see cref="InternalRegisterCoreSystemObjects"/> is the one place that applies it, and it runs on a first run only.
		/// So the instance already existed and its administrator password is whatever it was - which the operator has to be
		/// told, because dropping the value silently would leave them believing the instance had been given a password. The
		/// instance list and the catalog are allowed to disagree about what is new on purpose: only the engine decides what a
		/// first run is, from an empty catalog store, and a caller's guess at an instance's newness never overrides it.
		/// </remarks>
		private void ReportAdministratorPasswordNotApplied()
		{
			_administratorPasswordNotAppliedWarning = null;

			if (_administratorPassword == null)
				return;

			// Let go of the plaintext first, and never put it in the message.
			_administratorPassword = null;

			_administratorPasswordNotAppliedWarning =
				"An administrator password was supplied to this start, but this instance already has a catalog, so the password was not applied: the Admin account still has whatever password it had. A supplied password is applied only on the start that creates an instance's catalog. To change the password of an instance that already exists, run dataphor server set-admin-password, or execute SetPassword('Admin', '<the password>') against the instance.";

			LogMessage(LogEntryType.Warning, _administratorPasswordNotAppliedWarning);
		}

		internal Schema.Objects GetBaseCatalogObjects()
		{
			CheckState(ServerState.Started);
			return ((ServerCatalogDeviceSession)_systemProcess.CatalogDeviceSession).GetBaseCatalogObjects();
		}

		protected override Schema.User ValidateLogin(int sessionID, SessionInfo sessionInfo)
		{
			if (sessionInfo == null)
				throw new ServerException(ServerException.Codes.SessionInformationRequired);

			if (String.Equals(sessionInfo.UserID, SystemUserID, StringComparison.OrdinalIgnoreCase))
			{
				if (!IsEngine && (sessionID != SystemSessionID))
					throw new ServerException(ServerException.Codes.CannotLoginAsSystemUser);

				return _systemUser;
			}
			else
			{
				Schema.User user = ((ServerCatalogDeviceSession)_systemProcess.CatalogDeviceSession).ResolveUser(sessionInfo.UserID);

				// The stored password is one-way, so there is nothing to recover and compare: VerifyPassword derives the key
				// again from what was offered. It matches the empty stored value against the empty password and nothing else,
				// compares a hashed value in fixed time and case-sensitively, and matches a stored value that is neither -
				// reachable only by editing the catalog store by hand, the operators that write one refusing everything else -
				// against nothing at all, so such an account is refused here rather than failing inside the verifier.
				if (!Schema.SecurityUtility.VerifyPassword(sessionInfo.Password, user.Password))
					throw new ServerException(ServerException.Codes.InvalidPassword);

				return user;
			}
		}

		protected override void InternalInitializeCatalog()
		{
			// Wire up the class loader events
			Catalog.ClassLoader.OnMiss += new ClassLoaderMissedEvent(ClassLoaderMiss);
			
			if (_firstRun)
				base.InternalInitializeCatalog();
			else
			{
				// Attaches any libraries that were attached from an explicit library directory
				((ServerCatalogDeviceSession)_systemProcess.CatalogDeviceSession).AttachLibraries();

			    // resolve the core system objects
			    ResolveCoreSystemObjects();
				
			    // resolve the system data types
			    ResolveSystemDataTypes();
			}
		}

		private void ClassLoaderMiss(ClassLoader classLoader, CatalogDeviceSession session, ClassDefinition classDefinition)
		{
			// Ensure that the library containing the class is loaded.
			((ServerCatalogDeviceSession)session).LoadLibraryForClass(classDefinition);
		}
		
		private void ResolveCoreSystemObjects()
		{
			// Use the persistent catalog store to resolve references to the core catalog objects
			_systemProcess.CatalogDeviceSession.ResolveUser(SystemUserID);
			_systemProcess.CatalogDeviceSession.CacheCatalogObject(_catalogDevice);
			_adminUser = _systemProcess.CatalogDeviceSession.ResolveUser(AdminUserID);
			_userRole = (Schema.Role)_systemProcess.CatalogDeviceSession.ResolveName(UserRoleName, _systemLibrary.GetNameResolutionPath(_systemLibrary), new List<string>());
			_tempDevice = (MemoryDevice)_systemProcess.CatalogDeviceSession.ResolveName(TempDeviceName, _systemLibrary.GetNameResolutionPath(_systemLibrary), new List<string>());
			_aTDevice = (ApplicationTransactionDevice)_systemProcess.CatalogDeviceSession.ResolveName(ATDeviceName, _systemLibrary.GetNameResolutionPath(_systemLibrary), new List<string>());
		}

		private void ResolveSystemDataTypes()
		{
			// Note that these (and the native type references set in BindNativeTypes) are also set in the CatalogDevice (FixupSystemTypeReferences)
			// The functionality is duplicated to ensure that the references will be set on a delayed load of a system type, as well as to ensure that a repository functions correctly without delayed resolution
			Catalog.DataTypes.SystemScalar = (Schema.ScalarType)_systemProcess.CatalogDeviceSession.ResolveName(Schema.DataTypes.SystemScalarName, _systemLibrary.GetNameResolutionPath(_systemLibrary), new List<string>());
			Catalog.DataTypes.SystemBoolean = (Schema.ScalarType)_systemProcess.CatalogDeviceSession.ResolveName(Schema.DataTypes.SystemBooleanName, _systemLibrary.GetNameResolutionPath(_systemLibrary), new List<string>());
			Catalog.DataTypes.SystemDecimal = (Schema.ScalarType)_systemProcess.CatalogDeviceSession.ResolveName(Schema.DataTypes.SystemDecimalName, _systemLibrary.GetNameResolutionPath(_systemLibrary), new List<string>());
			Catalog.DataTypes.SystemLong = (Schema.ScalarType)_systemProcess.CatalogDeviceSession.ResolveName(Schema.DataTypes.SystemLongName, _systemLibrary.GetNameResolutionPath(_systemLibrary), new List<string>());
			Catalog.DataTypes.SystemInteger = (Schema.ScalarType)_systemProcess.CatalogDeviceSession.ResolveName(Schema.DataTypes.SystemIntegerName, _systemLibrary.GetNameResolutionPath(_systemLibrary), new List<string>());
			Catalog.DataTypes.SystemShort = (Schema.ScalarType)_systemProcess.CatalogDeviceSession.ResolveName(Schema.DataTypes.SystemShortName, _systemLibrary.GetNameResolutionPath(_systemLibrary), new List<string>());
			Catalog.DataTypes.SystemByte = (Schema.ScalarType)_systemProcess.CatalogDeviceSession.ResolveName(Schema.DataTypes.SystemByteName, _systemLibrary.GetNameResolutionPath(_systemLibrary), new List<string>());
			Catalog.DataTypes.SystemString = (Schema.ScalarType)_systemProcess.CatalogDeviceSession.ResolveName(Schema.DataTypes.SystemStringName, _systemLibrary.GetNameResolutionPath(_systemLibrary), new List<string>());
			Catalog.DataTypes.SystemTimeSpan = (Schema.ScalarType)_systemProcess.CatalogDeviceSession.ResolveName(Schema.DataTypes.SystemTimeSpanName, _systemLibrary.GetNameResolutionPath(_systemLibrary), new List<string>());
			Catalog.DataTypes.SystemDateTime = (Schema.ScalarType)_systemProcess.CatalogDeviceSession.ResolveName(Schema.DataTypes.SystemDateTimeName, _systemLibrary.GetNameResolutionPath(_systemLibrary), new List<string>());
			Catalog.DataTypes.SystemDate = (Schema.ScalarType)_systemProcess.CatalogDeviceSession.ResolveName(Schema.DataTypes.SystemDateName, _systemLibrary.GetNameResolutionPath(_systemLibrary), new List<string>());
			Catalog.DataTypes.SystemTime = (Schema.ScalarType)_systemProcess.CatalogDeviceSession.ResolveName(Schema.DataTypes.SystemTimeName, _systemLibrary.GetNameResolutionPath(_systemLibrary), new List<string>());
			Catalog.DataTypes.SystemMoney = (Schema.ScalarType)_systemProcess.CatalogDeviceSession.ResolveName(Schema.DataTypes.SystemMoneyName, _systemLibrary.GetNameResolutionPath(_systemLibrary), new List<string>());
			Catalog.DataTypes.SystemGuid = (Schema.ScalarType)_systemProcess.CatalogDeviceSession.ResolveName(Schema.DataTypes.SystemGuidName, _systemLibrary.GetNameResolutionPath(_systemLibrary), new List<string>());
			Catalog.DataTypes.SystemBinary = (Schema.ScalarType)_systemProcess.CatalogDeviceSession.ResolveName(Schema.DataTypes.SystemBinaryName, _systemLibrary.GetNameResolutionPath(_systemLibrary), new List<string>());
			Catalog.DataTypes.SystemGraphic = (Schema.ScalarType)_systemProcess.CatalogDeviceSession.ResolveName(Schema.DataTypes.SystemGraphicName, _systemLibrary.GetNameResolutionPath(_systemLibrary), new List<string>());
			Catalog.DataTypes.SystemError = (Schema.ScalarType)_systemProcess.CatalogDeviceSession.ResolveName(Schema.DataTypes.SystemErrorName, _systemLibrary.GetNameResolutionPath(_systemLibrary), new List<string>());
			Catalog.DataTypes.SystemName = (Schema.ScalarType)_systemProcess.CatalogDeviceSession.ResolveName(Schema.DataTypes.SystemNameName, _systemLibrary.GetNameResolutionPath(_systemLibrary), new List<string>());
		}

		/// <summary>The files, of <paramref name="library"/> and of every library it requires, that are marked for the given environment.</summary>
		/// <remarks>
		/// A file is reported once, under the first library the walk below finds it in, because ServerFileInfos de-duplicates by
		/// file name alone and the client's cache is flat - LocalServer.GetLocalFileName puts every assembly in one folder per
		/// server - so two libraries declaring a file of the same name could not both reach it anyway.
		/// </remarks>
		internal ServerFileInfos GetFileNames(Schema.Library library, string environment)
		{
			Schema.Libraries order = new Schema.Libraries();
			CollectRequiredLibraries(library, order);
			
			ServerFileInfos fileInfos = new ServerFileInfos();
			// Walked backwards, because CollectRequiredLibraries emits each library after everything it requires: this visits the
			// root first and every library ahead of its requisites, which is the order RemoteServerProcess.GetFileNames reverses so
			// that a client loads a dependency before whatever needs it. The de-duplication below keeps a file's first position, so
			// the direction of this walk is what decides the order the client ends up with.
			for (int index = order.Count - 1; index >= 0; index--)
			{
				Schema.Library localLibrary = order[index];
				
				foreach (Schema.FileReference reference in localLibrary.Files)
				{
					if (reference.Environments.Contains(environment) && !fileInfos.Contains(reference.FileName))
					{
						string fullFileName = GetFullFileName(localLibrary, reference.FileName);
						fileInfos.Add
						(
							new ServerFileInfo 
							{ 
								LibraryName = localLibrary.Name, 
								FileName = reference.FileName, 
								FileDate = File.GetLastWriteTimeUtc(fullFileName), 
								IsDotNetAssembly = FileUtility.IsAssembly(fullFileName), 
								ShouldRegister = reference.IsAssembly 
							}
						);
					} 
				}
			}
			
			return fileInfos;
		}
		
		/// <summary>Appends to <paramref name="order"/> every library <paramref name="library"/> requires, directly or indirectly, and then the library itself.</summary>
		/// <remarks>
		/// A post-order walk, so that a library is emitted before everything that requires it however many requisite paths reach
		/// it. A work list whose "already seen" test is what is still pending cannot promise that: a library reachable both from
		/// the root and through one of its siblings would be taken off the list at the shallower position, ahead of the sibling
		/// that needs it. Recursing without a depth guard is safe here because the graph is acyclic and tens of entries: this is
		/// only reached for the library of a class the catalog has registered, and registering a library refuses a requisite that
		/// would close a cycle (LibraryUtility.CheckCircularLibraryReference).
		/// </remarks>
		private void CollectRequiredLibraries(Schema.Library library, Schema.Libraries order)
		{
			if (order.Contains(library.Name))
				return;
				
			foreach (Schema.LibraryReference reference in library.Libraries)
				CollectRequiredLibraries(Catalog.Libraries[reference.Name], order);
				
			order.Add(library);
		}

		public string GetFullFileName(Schema.Library library, string fileName)
		{
			#if LOADFROMLIBRARIES
			return 
				Path.IsPathRooted(fileName) 
					? fileName 
					: 
						library.Name == Engine.SystemLibraryName
							? PathUtility.GetFullFileName(fileName)
							: Path.Combine(Schema.LibraryUtility.GetLibraryDirectory(library, LibraryDirectory), fileName);
			#else
			return PathUtility.GetFullFileName(AFileName);
			#endif
		}
	}
}
