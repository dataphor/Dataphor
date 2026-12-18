/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
using System;

using Alphora.Dataphor.DAE.Server;

namespace Alphora.Dataphor.DAE.Schema
{
	/// <summary>
	/// Seals a secret the server has to be able to send on again - a device user's password, a server link user's - under a key
	/// belonging to one instance, and recovers one sealed under that key.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The seam between the engine, which knows the stored form (<see cref="SecurityUtility.SealedSecretPrefix"/> and the two
	/// methods beside it), and the server, which knows where the key is and how the machine protects it. The engine therefore
	/// needs no knowledge of the instance directory, of the operating system's data protection or of the key itself, and a host
	/// with no instance of its own - a bare <see cref="Engine"/>, which is what the client's catalog cache runs on - is served by
	/// <see cref="UnavailableSecretProtector"/> below rather than by a branch at every call site.
	/// </para>
	/// <para>
	/// An implementation creates nothing until it is asked to seal something: a test run, an in-process engine and every fixture
	/// that seals no secret must cost no call into the machine's key store at all.
	/// </para>
	/// </remarks>
	public interface ISecretProtector
	{
		/// <summary>The stored form of <paramref name="secret"/>. The empty secret stores as the empty string and needs no key.</summary>
		string Seal(string secret);

		/// <summary>The secret a stored value was made from. Refuses a value that is not a stored secret, and one this instance's key did not seal.</summary>
		string Unseal(string storedValue);

		/// <summary>Throws unless <paramref name="storedValue"/> is a stored secret this instance can recover.</summary>
		/// <remarks>
		/// What the catalog-write seam calls on the value it is handed. Sealing happens in the writer that holds the plain secret
		/// and the seam only checks, so that the operators taking an already-sealed value and the ones taking a plain password
		/// reach the store by the same path: a seam that sometimes seals and sometimes does not is the shape the double-encrypted
		/// device password came out of.
		/// <para>Not simply Unseal with the result dropped: the value here came from the caller rather than out of this instance's
		/// own catalog, so an implementation that finds no key of its own reports the value as another instance's rather than
		/// reporting a key file that has gone missing.</para>
		/// </remarks>
		void CheckStoredSecret(string storedValue);
	}

	/// <summary>The protector of a host that has no instance key: it passes the empty secret through and refuses every other value.</summary>
	/// <remarks>
	/// Two hosts have no key. A bare <see cref="Engine"/> has no instance directory to keep one in, and a process not running on
	/// Windows has no data protection API to protect one with; each gets its own error code, so that the message names the reason
	/// rather than reporting a missing file. The empty secret still passes, which is what keeps a server link's default link user
	/// (<c>Admin</c> with a blank password) and a device user created with no password working on both.
	/// </remarks>
	public sealed class UnavailableSecretProtector : ISecretProtector
	{
		public UnavailableSecretProtector(ServerException.Codes reason)
		{
			_reason = reason;
		}

		private readonly ServerException.Codes _reason;

		public string Seal(string secret)
		{
			if (String.IsNullOrEmpty(secret))
				return String.Empty;
			throw new ServerException(_reason);
		}

		public string Unseal(string storedValue)
		{
			if (String.IsNullOrEmpty(storedValue))
				return String.Empty;
			throw new ServerException(_reason);
		}

		public void CheckStoredSecret(string storedValue)
		{
			Unseal(storedValue);
		}
	}
}
