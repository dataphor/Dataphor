/*
	Dataphor
	© Copyright 2000-2012 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.ServiceModel;
using System.ServiceModel.Channels;

namespace Alphora.Common.WCF
{
	/// <summary>
	/// Provides a base service client implementation that offers the caching of configured endpoints for use with programmatic bindings.
	/// </summary>
	/// <typeparam name="T">The type of the service interface.</typeparam>
	/// <remarks>
	/// <para>
	/// The default client base class provided with WCF (ClientBase[T]) provides a caching implementation
	/// of the ChannelFactory that offers significant improvement in terms of performance and stability
	/// over recreating a ChannelFactory for use with each client instance. However, this caching functionality
	/// only works if the configuration files are used to build up endpoints. If programmatic binding is used
	/// to create the ChannelFactory, the implementation does not use this caching mechanism.
	/// </para>
	/// <para>
	/// This service client implementation provides caching of the ChannelFactory for programmatic binding 
	/// configuration scenarios. In addition, this implementation automatically detects and attempts to 
	/// recover from channel faults.
	/// </para>
	/// <para>
	/// NOTE: Due to the difficulty of determining whether two binding instances describe the same binding,
	/// the caching used here is based on reference comparison of bindings. This means that in order for the
	/// caching to actually work, the same binding instance must be used per logical endpoint.
	/// </para>
	/// </remarks>
	public abstract class ServiceClient<T> : IDisposable where T : class
	{
		private static ChannelFactoryCache<T> _channelFactoryCache = new ChannelFactoryCache<T>();

		/// <summary>
		/// Initializes a new instance of the ServiceClient class.
		/// </summary>
		/// <param name="binding">The binding to use for the connection.</param>
		/// <param name="endpointAddress">The endpoint address to connect to.</param>
		public ServiceClient(Binding binding, EndpointAddress endpointAddress)
		{
			ChannelFactoryWrapper<T> channelFactoryWrapper = _channelFactoryCache.GetChannelFactory(binding, endpointAddress);
			_channelFactoryWrapper = channelFactoryWrapper;
			// The holder creates channels on the local rather than on the field, which Dispose nulls: a Dispose racing a
			// call cannot leave the holder reading a field that has been cleared. Disposing the holder first stops it
			// creating any further channel on a wrapper that is about to be released.
			_channelHolder = new ChannelHolder<T>(() => channelFactoryWrapper.ChannelFactory.CreateChannel());
		}

		/// <summary>
		/// Not supported: always throws <see cref="NotSupportedException"/>.
		/// </summary>
		/// <param name="endpointConfigurationName">The name of a WCF endpoint configuration in an application configuration file.</param>
		/// <remarks>
		/// The .NET WCF client has no ChannelFactory constructor that reads an endpoint from an application
		/// configuration file. Kept so that callers still compile; connect with a binding and endpoint address instead.
		/// </remarks>
		public ServiceClient(string endpointConfigurationName)
		{
			throw new NotSupportedException
			(
				String.Format
				(
					"Endpoint configuration names (WCF endpoints read from an application configuration file) are not supported on this version of Dataphor (endpoint configuration name \"{0}\"). Connect with a binding and endpoint address instead.",
					endpointConfigurationName
				)
			);
		}

		/// <summary>
		/// Defines an internal disposal method that will be called when the Dispose method is called.
		/// </summary>
		protected virtual void InternalDispose() { }
		
		/// <summary>
		/// Closes the service client and releases the underlying connection resources.
		/// </summary>
		public void Dispose()
		{
			try
			{
				InternalDispose();
			}
			finally
			{
				try
				{
					// Not nulled: the holder's Dispose is idempotent, and leaving the field in place is what makes a call on
					// a disposed client raise ObjectDisposedException from the holder rather than NullReferenceException.
					_channelHolder.Dispose();
				}
				catch (Exception e)
				{
					// TODO: Log exception
				}

				try
				{			
					if (_channelFactoryWrapper != null)
					{
						_channelFactoryWrapper.Dispose();
						_channelFactoryWrapper = null;
					}
				}
				catch (Exception e)
				{
					// TODO: Log exception
				}
			}
		}

		private ChannelFactoryWrapper<T> _channelFactoryWrapper;
		private readonly ChannelHolder<T> _channelHolder;

		/// <summary>What to add to a failure to connect this client's channel, or null to let such a failure arrive as it came.</summary>
		/// <remarks>
		/// <para>
		/// A non-null hint also makes <see cref="GetInterface"/> connect the channel itself, which is the only way a
		/// failure to connect can be described here at all: WCF otherwise connects inside the first operation called on
		/// the channel, and the failure then arrives out of that operation, in the derived client.
		/// </para>
		/// <para>
		/// Supplied for a connection that asked to be protected - see DataphorServiceClient&lt;T&gt; - because that is
		/// the failure nothing in the message explains: a client that asks for a protected channel cannot reach a server
		/// that is not serving one, and the other way about, and in both directions the failure is a bare communication
		/// failure with nothing in it to say that the protection was the problem. Null otherwise, so that an unprotected
		/// connection is made exactly as it was before there was a hint to add.
		/// </para>
		/// </remarks>
		protected virtual string ConnectionFailureHint
		{
			get { return null; }
		}

		/// <summary>Guards the explicit connect below; see <see cref="Connected"/>.</summary>
		private readonly object _connectSyncHandle = new object();

		/// <summary>
		/// Returns the channel to be used to invoke service methods.
		/// </summary>
		/// <returns>The channel to be used to invoke service methods.</returns>
		/// <remarks>
		/// One guarded decision, in ChannelHolder: the channel is reused from the moment it is created, a channel being
		/// replaced is aborted rather than dropped, and the result is never null.
		/// </remarks>
		protected internal T GetInterface()
		{
			T channel = _channelHolder.GetChannel();
			// The state first, so that a client with a hint composes it once per channel rather than once per operation: only
			// a channel still reporting Created has a connect left to describe, and every later call takes this line and no more.
			if (((ICommunicationObject)channel).State != CommunicationState.Created)
				return channel;
			string hint = ConnectionFailureHint;
			return hint == null ? channel : Connected(channel, hint);
		}

		/// <summary>Connects a channel that has not been used yet, describing a failure to connect with <paramref name="hint"/>.</summary>
		/// <remarks>
		/// <para>
		/// Called immediately before the operation that would otherwise have connected the channel, so this moves the
		/// connect no earlier than WCF would have made it and costs the same round trip the first call always paid. Only
		/// a channel still reporting Created has not been connected; one in any other state has been connected by an
		/// earlier call, or is finished and will be replaced by the holder on the next call.
		/// </para>
		/// <para>
		/// Under a lock of this client's own, because two threads can hold one of these objects - the shipped client's
		/// keep-alive calls alongside the application's own - and the second to arrive must wait for the connect rather
		/// than attempt a second one, which the communication object refuses outright. The state is tested inside the lock
		/// and not before it, so the second caller waits and is then handed a channel that is connected rather than one
		/// still connecting. That is the wait WCF's own implicit connect makes a concurrent caller do.
		/// </para>
		/// <para>
		/// The failure is re-raised as a CommunicationException carrying the original: the type every caller of this
		/// client already handles is the one it arrived as, and the original message is kept in front of the hint so
		/// that nothing is hidden by explaining it. A TimeoutException is deliberately left alone - what it says is
		/// already that the server did not answer in time, which the hint would not improve.
		/// </para>
		/// </remarks>
		private T Connected(T channel, string hint)
		{
			ICommunicationObject communicationObject = (ICommunicationObject)channel;
			lock (_connectSyncHandle)
			{
				if (communicationObject.State == CommunicationState.Created)
				{
					try
					{
						communicationObject.Open();
					}
					catch (CommunicationException exception)
					{
						throw new CommunicationException(exception.Message + " " + hint, exception);
					}
				}
			}

			return channel;
		}
	}
}