/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;
using System.Reflection;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Service;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What a Dataphor Windows service registration is, read out of <see cref="ServiceUtility"/> - the one definition
	/// of it, and what the installer's two declarative copies are held to.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <c>InstallerServiceRegistrationTest</c> reads <c>installer\msi\Service.wxs</c> and <c>InstallerPackageTest</c>
	/// reads the <c>ServiceInstall</c> row of a built MSI; both compare what they find with the values here. They live
	/// in one place because two copies of the same reflection would be two things to keep right, and because the
	/// reflection needs the explanation below rather than having it twice.
	/// </para>
	/// <para>
	/// Reflection reaches private members of <see cref="ServiceUtility"/> deliberately: they are the subject of the
	/// agreement, and widening them to make these fixtures possible would be worse
	/// (<c>tests\Dataphor.Benchmarks</c> reaches a private member the same way and for the same reason). Each accessor
	/// asserts the member still exists, so a rename fails with "no longer declares" rather than with a null reference.
	/// </para>
	/// </remarks>
	internal static class ServiceRegistrationFacts
	{
		/// <summary>The service name and display name of the default instance's registration.</summary>
		public static string ServiceName
		{
			get { return ServiceUtility.GetServiceName(Engine.DefaultServerName); }
		}

		/// <summary>The description the service control manager shows, as 3.1 registered it.</summary>
		public static string Description
		{
			get { return (string)PrivateConstant("ServiceDescriptionText"); }
		}

		/// <summary>SERVICE_WIN32_OWN_PROCESS, the service type <see cref="ServiceUtility"/> passes to CreateService.</summary>
		public static uint ServiceTypeOwnProcess
		{
			get { return (uint)PrivateConstant("ServiceWin32OwnProcess"); }
		}

		/// <summary>SERVICE_AUTO_START.</summary>
		public static uint StartTypeAuto
		{
			get { return (uint)PrivateConstant("ServiceAutoStart"); }
		}

		/// <summary>SERVICE_ERROR_NORMAL.</summary>
		public static uint ErrorControlNormal
		{
			get { return (uint)PrivateConstant("ServiceErrorNormal"); }
		}

		/// <summary>The file name of the program the default registration names, without its folder.</summary>
		/// <remarks>
		/// Only the name is comparable: <c>GetDefaultImagePath</c> builds the folder from
		/// <see cref="AppContext.BaseDirectory"/>, which in a test process is the test assembly's own folder, and in an
		/// installation is the install folder's <c>bin</c>.
		/// </remarks>
		public static string DefaultImageExecutableName
		{
			get { return Path.GetFileName(QuotedPath); }
		}

		/// <summary>The arguments the default registration carries after the quoted program path.</summary>
		public static string DefaultImageArguments
		{
			get { return DefaultImagePath.Substring(ClosingQuote + 1).Trim(); }
		}

		/// <summary>The whole command line <see cref="ServiceUtility"/> would register for the default instance: a quoted path, then the arguments.</summary>
		private static string DefaultImagePath
		{
			get
			{
				MethodInfo method = typeof(ServiceUtility).GetMethod("GetDefaultImagePath", BindingFlags.NonPublic | BindingFlags.Static);
				Assert.That(method, Is.Not.Null, "ServiceUtility no longer declares GetDefaultImagePath: the fixtures that compare the installer's registration with it no longer check what they were written to check");
				return (string)method.Invoke(null, new object[] { Engine.DefaultServerName });
			}
		}

		/// <summary>The index of the quote that closes the program path, asserted to be there: the shape of the command line is itself part of the agreement.</summary>
		private static int ClosingQuote
		{
			get
			{
				string imagePath = DefaultImagePath;
				Assert.That(imagePath, Does.StartWith("\""), "ServiceUtility no longer quotes the image path it registers");
				int result = imagePath.IndexOf('"', 1);
				Assert.That(result, Is.GreaterThan(1), "ServiceUtility's default image path is no longer a quoted path followed by arguments");
				return result;
			}
		}

		private static string QuotedPath
		{
			get { return DefaultImagePath.Substring(1, ClosingQuote - 1); }
		}

		private static object PrivateConstant(string name)
		{
			FieldInfo field = typeof(ServiceUtility).GetField(name, BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(field, Is.Not.Null, String.Format("ServiceUtility no longer declares {0}: the fixtures that compare the installer's registration with it no longer check what they were written to check", name));
			return field.GetValue(null);
		}
	}
}
