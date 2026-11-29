/*
	Alphora Dataphor
	© Copyright 2000-2015 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

namespace Alphora.Dataphor.DAE.Service
{
	/// <summary>A full server with network endpoints, hosted in this process: what a non-embedded in-process alias starts.</summary>
	/// <remarks>
	/// <para>
	/// Declared here rather than in the hosting assembly so that the client libraries can hold a host without
	/// referencing it. Hosting needs CoreWCF.NetTcp, and a project that receives that package only through a project
	/// reference reports the package-audit warning NU1902 (Server.Hosting.csproj records the measurement), which is
	/// cleared only by a direct package reference plus the ASP.NET Core framework reference. Carrying that pair into
	/// DAE.Client, the ADO.NET provider, the script runner, Frontend.Client and both Windows applications - for a
	/// feature two of them use - is what this interface replaces.
	/// </para>
	/// <para>
	/// <c>Alphora.Dataphor.DAE.Service.DataphorServiceHost</c>, in Alphora.Dataphor.DAE.Server.Hosting, is the
	/// implementation the product ships; the members here are the four an in-process alias uses.
	/// </para>
	/// </remarks>
	public interface IDataphorServiceHost
	{
		/// <summary>The instance in this machine's instance list that <see cref="Start"/> hosts.</summary>
		string InstanceName { get; set; }

		/// <summary>In-process access to the hosted server; null before <see cref="Start"/> and after <see cref="Stop"/>.</summary>
		IServer Server { get; }

		/// <summary>Starts the server and serves it on the network.</summary>
		void Start();

		/// <summary>Stops everything <see cref="Start"/> built; tolerates a half-built state.</summary>
		void Stop();
	}

	/// <summary>Builds the host a non-embedded in-process alias starts. Install before connecting through such an alias.</summary>
	/// <remarks>
	/// <para>
	/// One line from a host application's own start-up code, which is all this seam costs the two Windows
	/// applications that use the feature:
	/// </para>
	/// <code>DataphorServiceHostFactory.BuildCall = () =&gt; new DataphorServiceHost();</code>
	/// <para>
	/// A process-wide static read when a connection is opened, like <c>DataphorServiceHostHooks</c> in the
	/// hosting assembly: install it at start-up, and a test that replaces it must put it back in a teardown or it is in force for
	/// every fixture that runs afterwards. With nothing installed, connecting through such an alias raises
	/// <c>ClientException</c> 121137, whose message names both remedies.
	/// </para>
	/// </remarks>
	public static class DataphorServiceHostFactory
	{
		/// <summary>Builds a host for a non-embedded in-process alias; null until a host application installs one.</summary>
		public static Func<IDataphorServiceHost> BuildCall;
	}
}
