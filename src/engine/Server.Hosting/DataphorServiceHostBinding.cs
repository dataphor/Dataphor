/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

namespace Alphora.Dataphor.DAE.Service
{
	using Alphora.Dataphor.DAE.Contracts;

	/// <summary>
	/// The host's half of the one binding the protocol is specified by. The client's half, which is the original, is
	/// DataphorServiceUtility.DefaultBuildBinding; the two stacks have unrelated Binding types, so the settings are
	/// necessarily written twice and this copy has to be changed with that one. Every number here is read from
	/// DataphorServiceUtility, and CoreWcfProtocolTest.TestHostBindingMatchesTheClientBinding compares the rest.
	/// This is the default of DataphorServiceHostHooks.BuildBindingCall, which is what the hosts actually read; a
	/// deployment with a binding of its own replaces that hook and leaves this declaration alone.
	/// </summary>
	public static class DataphorServiceHostBinding
	{
		/// <summary>Builds the binding; each host builds one and uses it for all of its endpoints.</summary>
		public static CoreWCF.Channels.Binding Build()
		{
			CoreWCF.Channels.BinaryMessageEncodingBindingElement messageEncodingElement = new CoreWCF.Channels.BinaryMessageEncodingBindingElement();
			messageEncodingElement.ReaderQuotas.MaxArrayLength = DataphorServiceUtility.MaxMessageLength;
			messageEncodingElement.ReaderQuotas.MaxStringContentLength = DataphorServiceUtility.MaxMessageLength;

			CoreWCF.Channels.TcpTransportBindingElement transportElement = new CoreWCF.Channels.TcpTransportBindingElement();
			transportElement.MaxBufferSize = DataphorServiceUtility.MaxMessageLength;
			transportElement.MaxReceivedMessageSize = DataphorServiceUtility.MaxMessageLength;

			CoreWCF.Channels.CustomBinding binding = new CoreWCF.Channels.CustomBinding(messageEncodingElement, transportElement);
			// NOTE: accepted tradeoff - the send and receive time-outs are infinite, and stay so. A D4 script may
			// legitimately run for hours, so a time-out short enough to cut off a call that has wedged would also cut off
			// correct work, which is the worse defect of the two; and the host must not be the side that gives up on a
			// call a client is still waiting for. What made an infinite time-out dangerous was a client call that by
			// construction could never be answered: the development environment held one (.System.Debug.WaitForPause())
			// open for the whole of a debugging session, and bug-attaching-a-session-can-wedge-the-development-environment
			// replaced it with a bounded poll. Revisit if another call of that kind appears - not because a call is merely
			// slow. The client half carries the same note, at DataphorServiceUtility.DefaultBuildBinding.
			binding.SendTimeout = TimeSpan.MaxValue;
			binding.ReceiveTimeout = TimeSpan.MaxValue;
			return binding;
		}
	}
}
