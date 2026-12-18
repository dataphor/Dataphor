/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
using System;
using System.IO;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

using Alphora.Dataphor.DAE.Schema;

namespace Alphora.Dataphor.DAE.Server
{
	/// <summary>
	/// Seals a recoverable secret under a key kept in a protected file beside the instance's catalog, so that a copy of the
	/// catalog is of no use without a copy of that file taken from the same machine.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <c>SecretKey.dat</c> holds 32 random bytes protected with the Windows data protection API at <b>LocalMachine</b> scope,
	/// with an access rule granting the account the server runs as and the machine's administrators and nothing else. It sits in
	/// the instance's own <c>Catalog</c> folder, beside the catalog it protects, so that it travels with the instance directory
	/// and so that <c>DATAPHOR_INSTANCE_DIRECTORY</c> and <c>--instance-directory</c> redirect it with no code of its own: the
	/// folder is whatever <see cref="Server.GetCatalogDirectory"/> answers.
	/// </para>
	/// <para>
	/// LocalMachine scope and not CurrentUser, deliberately. The service account and an interactive administrator running
	/// <c>dataphor catalog export</c> both have to read the key, and CurrentUser scope would make a catalog unreadable by any
	/// other account on the machine - a worse failure than the one being fixed. State what this buys and no more: the key is no
	/// longer in the binaries and no longer in the catalog, and reading it needs an account that can read that folder on that
	/// machine. It is <em>not</em> protection against a local administrator.
	/// </para>
	/// <para>
	/// The file is created on the first secret that is actually sealed, never at start-up: a test run, an in-process engine and
	/// every fixture that seals nothing must cost no call into the machine's key store at all. Recovering a secret, by contrast,
	/// never creates one - a catalog holding sealed values whose key file has gone has to say so, and would otherwise be handed
	/// a fresh key under which every one of those values reads as the work of another instance.
	/// </para>
	/// </remarks>
	[SupportedOSPlatform("windows")]
	internal sealed class InstanceSecretProtector : ISecretProtector
	{
		/// <summary>The name of the key file, in the instance's catalog folder.</summary>
		public const string KeyFileName = "SecretKey.dat";

		/// <summary>Takes the catalog folder as a callback, not as a path: Server.GetCatalogDirectory creates the folder, and it must not be created by a server that never seals anything.</summary>
		public InstanceSecretProtector(Func<string> getCatalogDirectory)
		{
			_getCatalogDirectory = getCatalogDirectory ?? throw new ArgumentNullException(nameof(getCatalogDirectory));
		}

		private readonly Func<string> _getCatalogDirectory;
		private readonly object _keyLock = new object();
		private byte[] _key;

		// NOTE: accepted tradeoff - the key is asked for before SealSecret refuses an over-long secret, so a refused *write* on an
		// instance that has never sealed anything leaves a key file behind where a refused *stored value* (CheckStoredSecret)
		// leaves none. Making the two alike would mean exposing the length rule from SecurityUtility as well as enforcing it
		// there, and that type is reached by custom extensions, so a public member of it is a surface this buys nothing for: a key
		// file with nothing sealed under it is inert and the next secret would create it anyway. Kept.
		public string Seal(string secret)
		{
			if (String.IsNullOrEmpty(secret))
				return String.Empty;

			return SecurityUtility.SealSecret(secret, EnsureKey());
		}

		public string Unseal(string storedValue)
		{
			if (String.IsNullOrEmpty(storedValue))
				return String.Empty;

			// The form is settled before the key is looked for, so that a value this instance never produced - the one the
			// built-in key used to produce, or one somebody wrote into the store by hand - reports what it is rather than
			// reporting a missing key file.
			if (!SecurityUtility.IsSealedSecretForm(storedValue))
				throw new ServerException(ServerException.Codes.InvalidStoredSecret);

			return SecurityUtility.UnsealSecret(storedValue, RequireKey());
		}

		public void CheckStoredSecret(string storedValue)
		{
			if (String.IsNullOrEmpty(storedValue))
				return;

			if (!SecurityUtility.IsSealedSecretForm(storedValue))
				throw new ServerException(ServerException.Codes.InvalidStoredSecret);

			// Not Unseal, because the two differ on the one case where no key file exists. Here the value came from the caller -
			// a script replayed on this machine - so a value this instance cannot verify is another instance's, whether the tag
			// check refuses it or there is no key here to check it against at all: an instance that has sealed nothing yet has no
			// key file, and that is exactly the state a cross-machine rebuild starts from. Reporting a missing key file there
			// would send an operator looking for the backup of a file that never existed, where the remedy is the one the
			// mismatch error names - produce the value on this instance, or set the password again.
			byte[] key = TryGetKey();
			if (key == null)
				throw new ServerException(ServerException.Codes.SecretSealedByAnotherInstance);

			SecurityUtility.UnsealSecret(storedValue, key);
		}

		/// <summary>The key, creating one if this instance has never sealed anything.</summary>
		private byte[] EnsureKey()
		{
			lock (_keyLock)
			{
				if (_key == null)
					_key = ReadKeyFile() ?? CreateKeyFile();
				return _key;
			}
		}

		/// <summary>The key, or null if this instance has never sealed anything. A file that is there and cannot be read is an error rather than a missing key.</summary>
		private byte[] TryGetKey()
		{
			lock (_keyLock)
			{
				if (_key == null)
					_key = ReadKeyFile();
				return _key;
			}
		}

		/// <summary>The key this instance's stored values were sealed under, which has to already exist.</summary>
		private byte[] RequireKey()
		{
			byte[] key = TryGetKey();
			if (key == null)
				throw new ServerException(ServerException.Codes.InstanceKeyFileNotFound, KeyFilePath());
			return key;
		}

		/// <summary>The path of the key file. Asking for it creates the catalog folder, which is why neither Seal nor Unseal asks before it has a secret to act on.</summary>
		private string KeyFilePath()
		{
			return Path.Combine(_getCatalogDirectory(), KeyFileName);
		}

		/// <summary>The key in the file, or null if there is no file; a file that cannot be unprotected is an error rather than a missing key.</summary>
		private byte[] ReadKeyFile()
		{
			string path = KeyFilePath();
			if (!File.Exists(path))
				return null;

			byte[] key;
			try
			{
				key = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.LocalMachine);
			}
			catch (Exception exception)
			{
				throw new ServerException(ServerException.Codes.InstanceKeyFileUnreadable, exception, path);
			}

			if (key.Length != SecurityUtility.SecretKeyLength)
				throw new ServerException(ServerException.Codes.InstanceKeyFileUnreadable, path);

			return key;
		}

		/// <summary>
		/// A new key, written so that a second writer cannot lose one that values have already been sealed under: the file is
		/// built under a name of its own and published with a move, which is atomic and which fails rather than overwriting.
		/// A writer that loses the race throws its own key away and takes the published one.
		/// </summary>
		private byte[] CreateKeyFile()
		{
			string directory = _getCatalogDirectory();
			string path = Path.Combine(directory, KeyFileName);
			string temporaryPath = Path.Combine(directory, String.Format("{0}.{1}.tmp", KeyFileName, Guid.NewGuid().ToString("N")));
			try
			{
				byte[] key = RandomNumberGenerator.GetBytes(SecurityUtility.SecretKeyLength);
				File.WriteAllBytes(temporaryPath, ProtectedData.Protect(key, null, DataProtectionScope.LocalMachine));

				// Before the move, not after: an access rule travels with the file, so the published file is never readable by
				// more accounts than it is meant to be, not even for an instant.
				RestrictToServerAccountAndAdministrators(temporaryPath);

				try
				{
					File.Move(temporaryPath, path);
				}
				catch (IOException)
				{
					byte[] published = ReadKeyFile();
					if (published == null)
						throw;
					return published;
				}

				return key;
			}
			finally
			{
				TryDeleteTemporaryFile(temporaryPath);
			}
		}

		/// <summary>Grants the account this process runs as and the machine's administrators, and nothing else.</summary>
		/// <remarks>
		/// Inheritance is turned off and no inherited rule is copied down, so a permissive catalog folder does not widen the file.
		/// </remarks>
		// NOTE: the rule names the account that *created* the key, so an instance whose service account is changed afterwards
		// cannot read its own key until an administrator grants the new account - which an administrator can do, being granted
		// here. Nothing reports it in advance; the first back-end connection after the change fails naming the file. If changing
		// a service account turns out to be a thing deployments do, the answer is for the service-registration path to re-grant
		// the file rather than for this method to grant more widely.
		private static void RestrictToServerAccountAndAdministrators(string path)
		{
			FileSecurity security = new FileSecurity();
			security.SetAccessRuleProtection(true, false);
			using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
				security.AddAccessRule(new FileSystemAccessRule(identity.User, FileSystemRights.FullControl, AccessControlType.Allow));
			security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
			new FileInfo(path).SetAccessControl(security);
		}

		/// <summary>Removes the file the key was built in. It is gone already where the move succeeded; what is left otherwise is an unreferenced blob, and failing to remove it must not replace the error that left it there.</summary>
		private static void TryDeleteTemporaryFile(string path)
		{
			try
			{
				File.Delete(path);
			}
			catch (IOException)
			{
			}
			catch (UnauthorizedAccessException)
			{
			}
		}
	}
}
