/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Collections;
using System.ComponentModel;
using System.Security.Permissions;
using System.Security.Cryptography;

using Alphora.Dataphor;
using Alphora.Dataphor.DAE;
using Alphora.Dataphor.DAE.Server;
using Alphora.Dataphor.DAE.Streams;
using Alphora.Dataphor.DAE.Language;
using Alphora.Dataphor.DAE.Language.D4;
using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Runtime.Data;
using Alphora.Dataphor.DAE.Runtime.Instructions;
using D4 = Alphora.Dataphor.DAE.Language.D4;
using System.Collections.Generic;

namespace Alphora.Dataphor.DAE.Schema
{
	public static class SecurityUtility : System.Object
	{
		// NOTE: This key and initialisation vector are duplicated byte for byte in NativeCLI.SecurityUtility
		// (src/protocol/NativeCLI/SecurityUtility.cs). The two copies are one protocol - a client encrypts the
		// login password with them and the server decrypts it - so they must move together or every login over
		// the native call-level interface stops working. The pair is now the session protocol and nothing else:
		// since security-instance-key it produces no stored form at all, and EncryptPassword and DecryptPassword
		// below are reached from exactly two places, SessionInfo.UnstructuredData and
		// NativeSessionInfo.UnstructuredData, which are the two ends of that exchange. The stored secrets it used
		// to be the form of have each left it - an account's own login password for the one-way hash below, a
		// device user's and a server link user's for the per-instance seal in the region beneath that, and a
		// device's own for the clear, it being a class-definition attribute that is already in the clear
		// everywhere it is kept. The exchange half stays as it is: it is symmetric by construction (the client
		// has to produce what the server consumes), so neither a hash nor a per-instance key can serve it, and
		// both ends are [DataMember]s on serialized contracts, so changing the format breaks client/server
		// version mixing in both directions. What the pair provides is obfuscation and not confidentiality, the
		// key shipping in every copy of the product; for the exchange the answer to that is transport security -
		// plan decision D17 and the ticket security-transport-design - and not a different key here. The two
		// statics keep their names because NativeCLI.SecurityUtility is public and renaming them would be a break
		// for no gain once this comment says what they are for.
		private static byte[] _key = new byte[]
		{
			0x34, 0x4B, 0x3B, 0x52, 0xFB, 0x96, 0xF4, 0x1F,
			0x87, 0xA4, 0xB8, 0xA8, 0x22, 0x29, 0x97, 0x52, 
			0xF0, 0x32, 0xB4, 0xCC, 0xC5, 0xEA, 0xE6, 0xC6,
			0x1E, 0x3B, 0x29, 0x00, 0x13, 0x7F, 0xE0, 0x52 
		};

		private static byte[] _iV = new byte[]
		{
			0x8F, 0xDA, 0x11, 0xFB, 0x90, 0xF3, 0xBF, 0x27, 
			0xF3, 0xFC, 0xFF, 0x48, 0xEC, 0x9A, 0xE0, 0x41
		};
		
		private static string Encrypt(string stringValue, byte[] key, byte[] iV)
		{
			if (stringValue == String.Empty)
				return stringValue;
			else
			{
				byte[] encryptedData;
				using (MemoryStream stream = new MemoryStream())
				{
					AesManaged provider = new AesManaged();
					using (CryptoStream encryptionStream = new CryptoStream(stream, provider.CreateEncryptor(key, iV), CryptoStreamMode.Write))
					{
						using (StreamWriter writer = new StreamWriter(encryptionStream))
						{
							writer.Write(stringValue);
							writer.Flush();
							encryptionStream.FlushFinalBlock();
							stream.Position = 0;
							encryptedData = new byte[stream.Length + 1];
							stream.Read(encryptedData, 1, (int)stream.Length);
							if (stream.Length > Byte.MaxValue)
								throw new SchemaException(SchemaException.Codes.EncryptedDataTooLong);
							encryptedData[0] = (byte)stream.Length;
							return Convert.ToBase64String(encryptedData);
						}
					}
				}
			}
		}
		
		private static string Decrypt(string stringValue, byte[] key, byte[] iV)
		{
			if (stringValue == String.Empty)
				return stringValue;
			else
			{
				byte[] message = Convert.FromBase64String(stringValue);
				byte[] encryptedData = new byte[message[0]];
				for (int index = 0; index < encryptedData.Length; index++)
					encryptedData[index] = message[index + 1];

				using (Stream stream = new MemoryStream(encryptedData))
				{
					AesManaged provider = new AesManaged();
					using (CryptoStream decryptionStream = new CryptoStream(stream, provider.CreateDecryptor(key, iV), CryptoStreamMode.Read))
					{
						using (StreamReader reader = new StreamReader(decryptionStream))
						{
							return reader.ReadToEnd();
						}
					}
				}
			}
		}

		public static string EncryptPassword(string password)
		{
			return Encrypt(password, _key, _iV);
		}
		
		public static string DecryptPassword(string password)
		{
			return Decrypt(password, _key, _iV);
		}

		#region Account password hashing

		/// <summary>The marker that opens the one-way stored form of an account login password.</summary>
		/// <remarks>
		/// The form is <c>$D4P1$&lt;iterations&gt;$&lt;base64 salt&gt;$&lt;base64 derived key&gt;</c>, 82 characters at the iteration
		/// count below, which fits the 200-character Data column of DAEUsers in all three catalog stores with room to spare.
		/// <para>The leading <c>$</c> is the discriminator against the form EncryptPassword produces, which is pure base64
		/// (A-Za-z0-9+/=) and so can never begin with one. <see cref="SealedSecretPrefix"/> reuses the convention with
		/// <c>$D4S1$</c> for the secrets that have to stay recoverable, which is why TryParsePasswordHash below is the only place
		/// a stored account password is taken apart, and TryParseSealedSecret the only place a stored secret is - extend one of
		/// those rather than writing a third parser.</para>
		/// </remarks>
		public const string PasswordHashPrefix = "$D4P1$";

		// NOTE: every login with a non-empty password now costs one derivation - 164 ms at the count below, as its remarks
		// record - where it cost one AES decryption before. Nothing in the product opens a session per request, and the
		// coverage run, which logs in 82 times, grew by about 10 seconds. If a deployment that opens short-lived sessions
		// in bulk ever reports login latency, this count is the dial, and lowering it leaves every value already written
		// verifying at the count that value carries.
		/// <summary>The PBKDF2 iteration count a value written now carries.</summary>
		/// <remarks>
		/// Measured on .NET 10, Release, an Intel Xeon E3-1505M v6 at 3.00 GHz, 2026-12-02, as the cost of one login: 100,000
		/// iterations 87 ms, 210,000 164 ms, 600,000 474 ms, 1,000,000 776 ms. The owner weighed 600,000 against 210,000 and took
		/// the cheaper one.
		/// <para>Every value carries the count it was written with, so a later build can raise this and every value written by this
		/// one keeps verifying - there is no migration to perform, which is why this number is a choice and not a commitment.</para>
		/// </remarks>
		private const int PasswordHashIterations = 210000;

		/// <summary>The length in bytes of the random salt a new value is written with.</summary>
		private const int PasswordSaltLength = 16;

		/// <summary>The length in bytes of the key every <c>$D4P1$</c> value carries.</summary>
		/// <remarks>
		/// Fixed for this version of the form, as the salt length is, rather than taken from the value the way the iteration
		/// count is: TryParsePasswordHash below accepts only these two lengths, so a value whose key or salt were a different
		/// length is a different format, and the convention the prefix above sets is that a different format gets a prefix of
		/// its own. Raising either length therefore means <c>$D4P2$</c> and a second arm in that parser, where raising the
		/// iteration count means editing one number and leaves every value already written verifying - which is the asymmetry
		/// to know about before reaching for either.
		/// </remarks>
		private const int PasswordKeyLength = 32;

		/// <summary>
		/// The stored form of <paramref name="password"/>: a fresh salt, and the key PBKDF2 derives from the password exactly as
		/// it was typed - so the comparison a login makes is case-sensitive, where every comparison before this change was not.
		/// </summary>
		/// <remarks>
		/// The empty password stores as the empty string, which is the one password this does not hash, and that is load-bearing
		/// rather than tidy: Server.SaveSecurity decides whether to script the administrator's password, and DataphorServiceHost
		/// decides whether to warn that the administrator has none, by testing the stored value against String.Empty. Hashing no
		/// password into a $D4P1$ value would silently switch that warning off.
		/// </remarks>
		public static string HashPassword(string password)
		{
			if (String.IsNullOrEmpty(password))
				return String.Empty;

			byte[] salt = RandomNumberGenerator.GetBytes(PasswordSaltLength);
			return
				String.Concat
				(
					PasswordHashPrefix,
					PasswordHashIterations.ToString(CultureInfo.InvariantCulture),
					"$",
					Convert.ToBase64String(salt),
					"$",
					Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(password, salt, PasswordHashIterations, HashAlgorithmName.SHA256, PasswordKeyLength))
				);
		}

		/// <summary>
		/// Whether <paramref name="password"/> is the password <paramref name="storedPassword"/> was made from. The empty stored
		/// value matches the empty password and nothing else; a stored value this cannot parse matches nothing at all, so a store
		/// edited by hand refuses the login rather than raising a format or cryptographic error out of here.
		/// </summary>
		public static bool VerifyPassword(string password, string storedPassword)
		{
			if (String.IsNullOrEmpty(storedPassword))
				return String.IsNullOrEmpty(password);

			int iterations;
			byte[] salt;
			byte[] derivedKey;
			if (!TryParsePasswordHash(storedPassword, out iterations, out salt, out derivedKey))
				return false;

			// FixedTimeEquals rather than a byte-by-byte comparison: one that stops at the first difference tells a caller guessing
			// a byte at a time how far it got.
			return
				CryptographicOperations.FixedTimeEquals
				(
					Rfc2898DeriveBytes.Pbkdf2(password ?? String.Empty, salt, iterations, HashAlgorithmName.SHA256, derivedKey.Length),
					derivedKey
				);
		}

		/// <summary>
		/// Whether <paramref name="storedPassword"/> is something a login could ever accept: the empty string, or a value
		/// HashPassword produced. What the operators that take a stored password check, so that a script carrying the form
		/// EncryptPassword produces fails where it stands rather than creating an account nobody can log in as.
		/// </summary>
		public static bool IsStoredPasswordForm(string storedPassword)
		{
			int iterations;
			byte[] salt;
			byte[] derivedKey;
			return String.IsNullOrEmpty(storedPassword) || TryParsePasswordHash(storedPassword, out iterations, out salt, out derivedKey);
		}

		/// <summary>
		/// The three fields of a stored hash, or false for everything that is not one - the empty string and the form
		/// EncryptPassword produces included. The only place a stored password is taken apart.
		/// </summary>
		private static bool TryParsePasswordHash(string storedPassword, out int iterations, out byte[] salt, out byte[] derivedKey)
		{
			iterations = 0;
			salt = null;
			derivedKey = null;

			if ((storedPassword == null) || !storedPassword.StartsWith(PasswordHashPrefix, StringComparison.Ordinal))
				return false;

			// NOTE: the iteration count is accepted at whatever the value carries, with no ceiling, so a stored value that
			// names a very large count makes every login attempt for that account cost that much work - about 0.8 s per
			// million iterations on the machine PasswordHashIterations was measured on. Nothing can plant such a value today
			// without already owning the instance: HashPassword writes the count above, the two operators that take a stored
			// password are granted to no role (so only Admin and System reach them), and the only other way in is writing the
			// catalog store directly. If either of those operators is ever granted more widely, or a lesser principal can
			// write the store, bound the count here - an upper limit refuses the value and the login rather than spending the
			// work, and a ceiling of a few million leaves ample room above the count this build writes.
			string[] fields = storedPassword.Substring(PasswordHashPrefix.Length).Split('$');
			return
				(fields.Length == 3)
					&& Int32.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out iterations)
					&& (iterations > 0)
					&& TryDecodeBase64(fields[1], PasswordSaltLength, out salt)
					&& TryDecodeBase64(fields[2], PasswordKeyLength, out derivedKey);
		}

		/// <summary>The bytes <paramref name="encoded"/> is the base64 of, when there are exactly <paramref name="length"/> of them.</summary>
		private static bool TryDecodeBase64(string encoded, int length, out byte[] bytes)
		{
			byte[] decoded = new byte[length];
			int written;
			if (Convert.TryFromBase64String(encoded, decoded, out written) && (written == length))
			{
				bytes = decoded;
				return true;
			}

			bytes = null;
			return false;
		}

		#endregion

		#region Recoverable secret sealing

		/// <summary>The marker that opens the stored form of a secret this server has to be able to send on.</summary>
		/// <remarks>
		/// The form is <c>$D4S1$&lt;base64 of a 12-byte nonce, the AES-GCM ciphertext and the 16-byte tag&gt;</c>. It carries no
		/// parameters, unlike the account-password form above: a changed cipher, nonce length or tag length is a changed format,
		/// and the convention the two prefixes set is that a different format gets a prefix of its own.
		/// <para>A sealed value belongs to the instance whose key sealed it, and a value from another instance fails the tag check
		/// rather than decrypting to nonsense, which is what lets a cross-machine copy be reported as such.</para>
		/// </remarks>
		public const string SealedSecretPrefix = "$D4S1$";

		/// <summary>The length in bytes of the key a sealed secret is sealed under, and of the nonce and the tag that go with it.</summary>
		public const int SecretKeyLength = 32;
		private const int SecretNonceLength = 12;
		private const int SecretTagLength = 16;

		/// <summary>The longest secret, in bytes of UTF-8, that the stored form fits in the catalog's 200-character Data column.</summary>
		/// <remarks>
		/// Derived rather than chosen, and stated here because nothing else in the product states it. DAEUsers.Data and
		/// DAEDeviceUsers.Data are nvarchar(200) in all three catalog stores and there is no mechanism for changing a catalog
		/// store's table shape, so 200 characters is the whole budget: the prefix takes 6 of them, which leaves 194 for the
		/// base64, and base64 lengths are multiples of 4, so 192 characters - 144 bytes - is what fits. The nonce and the tag
		/// take 28 of those, leaving 116 for the secret itself.
		/// <para>A longer secret is refused rather than written: the MSSQL and PostgreSQL stores would reject the row and SQLite
		/// would silently keep an over-long one, so a refusal is the only behaviour that is the same on all three.</para>
		/// </remarks>
		public const int MaximumSecretLength = 116;

		/// <summary>Whether <paramref name="storedValue"/> claims to be a sealed secret, without asking whether it unseals.</summary>
		/// <remarks>
		/// The question a caller holding no key can answer, which is why it is separate from UnsealSecret: a value that is not
		/// this form at all - the form EncryptPassword produces, or a hand-written one - has to be reported as what it is rather
		/// than as a missing or mismatched key.
		/// </remarks>
		public static bool IsSealedSecretForm(string storedValue)
		{
			return (storedValue != null) && storedValue.StartsWith(SealedSecretPrefix, StringComparison.Ordinal);
		}

		/// <summary>The stored form of <paramref name="secret"/> under <paramref name="key"/>: a fresh nonce, the ciphertext and the tag.</summary>
		/// <remarks>
		/// The empty secret stores as the empty string, as it did under the built-in key, and that is load-bearing rather than
		/// tidy: ServerLink.GetUser's default link user has a blank password, every device user created with none has one, and
		/// Server.SaveSecurity and the operators that take a stored value all test a stored secret against String.Empty.
		/// </remarks>
		public static string SealSecret(string secret, byte[] key)
		{
			if (String.IsNullOrEmpty(secret))
				return String.Empty;

			byte[] plainText = Encoding.UTF8.GetBytes(secret);
			if (plainText.Length > MaximumSecretLength)
				throw new ServerException(ServerException.Codes.SecretTooLong, MaximumSecretLength, plainText.Length);

			byte[] nonce = RandomNumberGenerator.GetBytes(SecretNonceLength);
			byte[] cipherText = new byte[plainText.Length];
			byte[] tag = new byte[SecretTagLength];
			using (AesGcm aes = new AesGcm(key, SecretTagLength))
				aes.Encrypt(nonce, plainText, cipherText, tag);

			byte[] stored = new byte[nonce.Length + cipherText.Length + tag.Length];
			Buffer.BlockCopy(nonce, 0, stored, 0, nonce.Length);
			Buffer.BlockCopy(cipherText, 0, stored, nonce.Length, cipherText.Length);
			Buffer.BlockCopy(tag, 0, stored, nonce.Length + cipherText.Length, tag.Length);
			return String.Concat(SealedSecretPrefix, Convert.ToBase64String(stored));
		}

		/// <summary>The secret <paramref name="storedValue"/> was made from, when <paramref name="key"/> is the key it was sealed under.</summary>
		/// <remarks>
		/// The empty stored value is the empty secret. Anything that is not a <c>$D4S1$</c> value is refused naming the operator
		/// that produces one; a <c>$D4S1$</c> value that does not unseal is refused as the work of another instance, which is the
		/// error an operator rebuilding a catalog on a second machine will actually hit, and so the one that must not arrive as a
		/// bare cryptographic failure.
		/// </remarks>
		public static string UnsealSecret(string storedValue, byte[] key)
		{
			if (String.IsNullOrEmpty(storedValue))
				return String.Empty;

			byte[] nonce;
			byte[] cipherText;
			byte[] tag;
			if (!TryParseSealedSecret(storedValue, out nonce, out cipherText, out tag))
				throw new ServerException(ServerException.Codes.InvalidStoredSecret);

			byte[] plainText = new byte[cipherText.Length];
			try
			{
				using (AesGcm aes = new AesGcm(key, SecretTagLength))
					aes.Decrypt(nonce, cipherText, tag, plainText);
			}
			catch (CryptographicException exception)
			{
				// The tag check is what catches a value this instance's key did not seal, and it is the only failure Decrypt
				// reports for a well-formed value, so there is nothing to distinguish here.
				throw new ServerException(ServerException.Codes.SecretSealedByAnotherInstance, exception);
			}

			return Encoding.UTF8.GetString(plainText);
		}

		/// <summary>The three parts of a sealed secret, or false for everything that is not one. The only place a sealed secret is taken apart.</summary>
		private static bool TryParseSealedSecret(string storedValue, out byte[] nonce, out byte[] cipherText, out byte[] tag)
		{
			nonce = null;
			cipherText = null;
			tag = null;

			if (!IsSealedSecretForm(storedValue))
				return false;

			string encoded = storedValue.Substring(SealedSecretPrefix.Length);
			// Sized from the encoding rather than from the limit above: a value sealed by a build with a different limit still
			// has to be taken apart, and the tag check is what decides whether it is ours.
			byte[] stored = new byte[(encoded.Length / 4) * 3 + 3];
			int written;
			if (!Convert.TryFromBase64String(encoded, stored, out written) || (written < SecretNonceLength + SecretTagLength))
				return false;

			nonce = new byte[SecretNonceLength];
			cipherText = new byte[written - SecretNonceLength - SecretTagLength];
			tag = new byte[SecretTagLength];
			Buffer.BlockCopy(stored, 0, nonce, 0, nonce.Length);
			Buffer.BlockCopy(stored, nonce.Length, cipherText, 0, cipherText.Length);
			Buffer.BlockCopy(stored, nonce.Length + cipherText.Length, tag, 0, tag.Length);
			return true;
		}

		#endregion

		// NOTE: accepted tradeoff - this second key pair, which backs the D4 operators EncryptString and
		// DecryptString, keeps its built-in key. Three remedies were weighed and declined. A per-instance
		// key silently makes unreadable every value an application has already stored through the pair, and
		// those values sit in application tables as ordinary strings the engine cannot tell apart from any
		// other, so no migration could find them and a catalog rebuild restores the catalog, not the data.
		// Revoking the grant that SystemCatalog.d4 makes of DecryptString(String) - and of
		// EncryptString(String) - to the role User would close the hole, but the grant is replayed by catalog
		// rebuild and library upgrade, so it would come back, and it reaches every account, so what revoking
		// it would break cannot be known; this is the reasoning security-operator-rights-review already
		// accepted for System.Internet's default grants. Removing or refusing the operators breaks the same
		// unknown set.
		// The consequence, stated on docs/users-guide/security-posture.md: the pair hides a value from a
		// reader of the store underneath and from nobody who can log in. Revisit when a release is allowed
		// to break an application's already-stored values, or when there is a way to find them.
		//
		// Neither key pair moves into the system catalog to be unique per instance, which an earlier TODO here
		// asked for: the pair above keeps its built-in key for the login exchange, its storage uses being
		// retired rather than re-keyed, and the instance key that security-instance-key introduces for the
		// recoverable secrets lives in a protected file beside the catalog rather than in it.
		
		private static byte[] _stringKey = new byte[]
		{ 
			0x18, 0x39, 0x6D, 0x08, 0x18, 0x8B, 0x68, 0x91, 0xC4, 0x39, 0x69, 0xA1, 0x7B, 0x9A, 0x7A, 0x41, 
			0xB0, 0x43, 0x79, 0x7A, 0x80, 0x76, 0xE2, 0x28, 0x24, 0x6A, 0x44, 0x89, 0xFC, 0x0B, 0x1D, 0x9C
		};
		
		private static byte[] _stringIV = new byte[]
		{
			0x5C, 0x88, 0x79, 0xC6, 0xD5, 0x29, 0x21, 0x0F, 0xE0, 0x49, 0x32, 0x8A, 0x55, 0x38, 0x79, 0x37
		};
		
		public static string EncryptString(string tempValue)
		{
			using (MemoryStream stream = new MemoryStream())
			{
				AesManaged provider = new AesManaged();
				using (CryptoStream encryptionStream = new CryptoStream(stream, provider.CreateEncryptor(_stringKey, _stringIV), CryptoStreamMode.Write))
				{
					using (BinaryWriter writer = new BinaryWriter(encryptionStream))
					{
						// Write SALT
						byte[] salt = new byte[6];
						RandomNumberGenerator.Fill(salt);
						writer.Write(salt);
						
						// Write string
						writer.Write(tempValue);
						
						// Flush buffers
						writer.Flush();
						encryptionStream.FlushFinalBlock();
						
						// Convert to string
						return Convert.ToBase64String(stream.GetBuffer(), 0, (int)stream.Length);
					}
				}
			}
		}
			
		public static string DecryptString(string tempValue)
		{
			using (Stream stream = new MemoryStream(Convert.FromBase64String(tempValue)))
			{
				AesManaged provider = new AesManaged();
				using (CryptoStream decryptionStream = new CryptoStream(stream, provider.CreateDecryptor(_stringKey, _stringIV), CryptoStreamMode.Read))
				{
					using (BinaryReader reader = new BinaryReader(decryptionStream))
					{
						// Read SALT
						reader.ReadBytes(6);
						
						// Read string
						return reader.ReadString();
					}
				}
			}
		}
	}
	
	public static class RightNames
	{
		// Server Right Names
		public const string CreateType = "System.CreateType";
		public const string CreateTable = "System.CreateTable";
		public const string CreateView = "System.CreateView";
		public const string CreateOperator = "System.CreateOperator";
		public const string CreateDevice = "System.CreateDevice";
		public const string CreateServer = "System.CreateServer";
		public const string CreateConstraint = "System.CreateConstraint";
		public const string CreateReference = "System.CreateReference";
		public const string CreateRole = "System.CreateRole";
		public const string CreateRight = "System.CreateRight";
		public const string CreateUser = "System.CreateUser";
		public const string AlterUser = "System.AlterUser";
		public const string DropUser = "System.DropUser";
		public const string MaintainSystemDeviceUsers = "System.MaintainSystemDeviceUsers";
		public const string MaintainUserSessions = "System.MaintainUserSessions";
		public const string HostImplementation = "System.HostImplementation"; // Determines whether a given user can create host-implemented constructs (operators, type maps, etc.)

		// Object-Specific Right Name Suffixes
		public const string Alter = "Alter";
		public const string Drop = "Drop";
		public const string Read = "Read";
		public const string Write = "Write";
		public const string CreateStore = "CreateStore";
		public const string AlterStore = "AlterStore";
		public const string DropStore = "DropStore";
		public const string Reconcile = "Reconcile";
		public const string MaintainUsers = "MaintainUsers";
		public const string Select = "Select";
		public const string Insert = "Insert";
		public const string Update = "Update";
		public const string Delete = "Delete";
		public const string Execute = "Execute";
	}
	
	public class Right : System.Object
	{
		public Right(string name, string ownerID, int catalogObjectID) : base() 
		{
			_name = name;
			_ownerID = ownerID;
			_catalogObjectID = catalogObjectID;
		}
		
		private string _name;
		public string Name { get { return _name; } }
		
		private string _ownerID;
		public string OwnerID
		{ 
			get { return _ownerID; } 
			set { _ownerID = value; }
		}
		
		private int _catalogObjectID = -1;
		public int CatalogObjectID
		{
			get { return _catalogObjectID; }
			set { _catalogObjectID = value; }
		}
		
		/// <summary>Returns true if AUser is the owner of this right, or is a member of a parent Group of the owner of this right, recursively.</summary>
		public bool IsOwner(string userID)
		{
			if ((userID == Server.Engine.SystemUserID) || (userID == Server.Engine.AdminUserID) || (userID == _ownerID)) 
				return true;
			
			return false;
		}
		
		public bool IsGenerated
		{
			get { return _catalogObjectID >= 0; }
		}
	}
	
	public class Rights : Dictionary<string, Right>
	{		
		public Rights() : base(){}
		
		public new Right this[string name]
		{
			get
			{
				Right result;
				if (!base.TryGetValue(name, out result))
					throw new SchemaException(SchemaException.Codes.RightNotFound, name);
				return result;
			}
		}
		
		public void Add(Right right)
		{
			Add(right.Name, right);
		}
	}
	
	public class RightAssignment : System.Object
	{
		public RightAssignment(string rightName, bool granted)
		{
			_rightName = rightName;
			_granted = granted;
		}
		
		private string _rightName;
		public string RightName { get { return _rightName; } }
		
		private bool _granted;
		public bool Granted
		{
			get { return _granted; }
			set { _granted = value; }
		}
	}
	
	public class RightAssignments : Dictionary<string, RightAssignment>
	{
		public RightAssignments() : base(){}
		
		public void Add(RightAssignment rightAssignment)
		{
			Add(rightAssignment.RightName, rightAssignment);
		}
	}
	
	public class User : System.Object
	{
		public User() : base(){}
		public User(string iD, string name, string password) : base()
		{
			ID = iD;
			Name = name;
			Password = password;
		}
		
		private string _iD = String.Empty;
		public string ID { get { return _iD; } set { _iD = value == null ? String.Empty : value; } }
		
		private string _name = String.Empty;
		public string Name { get { return _name; } set { _name = value == null ? String.Empty : value; } }
		
		private string _password = String.Empty;
		public string Password { get { return _password; } set { _password = value == null ? String.Empty : value; } }
		
		private RightAssignments _rightsCache;
		
		public void CacheRightAssignment(RightAssignment rightAssignment)
		{
			if (_rightsCache == null)
				_rightsCache = new RightAssignments();
			
			_rightsCache.Add(rightAssignment);
		}
		
		public RightAssignment FindCachedRightAssignment(string rightName)
		{
			RightAssignment result;
			if (_rightsCache != null && _rightsCache.TryGetValue(rightName, out result))
				return result;
			else
				return null;
		}
		
		public void ClearCachedRightAssignment(string rightName)
		{
			if (_rightsCache != null)
				_rightsCache.Remove(rightName);
		}

		public void ClearCachedRightAssignments(string[] rightNames)
		{
			if (_rightsCache != null)
			{
				for (int i = 0; i < rightNames.Length; i++)
				{
					_rightsCache.Remove(rightNames[i]);
				}
			}
		}
		
		public void ClearCachedRightAssignments()
		{
			_rightsCache = null;
		}
		
		public bool IsSystemUser()
		{
			return String.Equals(ID, Server.Engine.SystemUserID, StringComparison.OrdinalIgnoreCase);
		}
		
		public bool IsAdminUser()
		{
			return 
				String.Equals(ID, Server.Engine.SystemUserID, StringComparison.OrdinalIgnoreCase) 
					|| String.Equals(ID, Server.Engine.AdminUserID, StringComparison.OrdinalIgnoreCase);
		}
	}
	
	public class Users : Dictionary<string, User>
	{		
		public Users() : base(StringComparer.OrdinalIgnoreCase){}
		
		public void Add(User user)
		{
			Add(user.ID, user);
		}
	}

	public class Role : CatalogObject
	{
		public Role(string name) : base(name) {}
		public Role(int iD, string name) : base(iD, name) {}

		public override string Description { get { return String.Format(Strings.Get("SchemaObjectDescription.Role"), DisplayName); } }

		public override string[] GetRights()
		{
			return new string[] { Name + Schema.RightNames.Alter, Name + Schema.RightNames.Drop };
		}

		public override Statement EmitStatement(EmitMode mode)
		{
			if (mode == EmitMode.ForStorage)
				SaveObjectID();
			else
				RemoveObjectID();
			try
			{
				CreateRoleStatement statement = new CreateRoleStatement();
				statement.RoleName = Schema.Object.EnsureRooted(Name);
				statement.MetaData = MetaData == null ? null : MetaData.Copy();
				return statement;
			}
			finally
			{
				if (mode == EmitMode.ForStorage)
					RemoveObjectID();
			}
		}
		
		public override Statement EmitDropStatement(EmitMode mode)
		{
			DropRoleStatement statement = new DropRoleStatement();
			statement.RoleName = Schema.Object.EnsureRooted(Name);
			return statement;
		}
	}
}

