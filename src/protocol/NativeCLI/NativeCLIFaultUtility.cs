/*
	Alphora Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

namespace Alphora.Dataphor.DAE.NativeCLI
{
	public static class NativeCLIFaultUtility
	{
		public static NativeCLIFault ExceptionToFault(NativeCLIException exception)
		{
			NativeCLIFault fault = new NativeCLIFault();
			
			fault.Code = exception.Code;
			fault.Severity = exception.Severity;
			fault.Message = exception.Message;
			fault.Details = exception.Details;
			fault.ServerContext = exception.ServerContext;
			// NOTE: the cast is safe by construction - every NativeCLIException reaching here was built by
			// NativeCLIUtility.WrapException or by FaultToException below, both of which only ever put another
			// NativeCLIException in the inner position. If a new call site ever constructs one over a foreign
			// inner exception, this cast throws inside a service's catch block; wrap the inner there instead.
			if (exception.InnerException != null)
				fault.InnerFault = ExceptionToFault((NativeCLIException)exception.InnerException);
				
			return fault;
		}
		
		public static NativeCLIException FaultToException(NativeCLIFault fault)
		{
			return new NativeCLIException(fault.Message, fault.Code, fault.Severity, fault.Details, fault.ServerContext, fault.InnerFault == null ? null : FaultToException(fault.InnerFault));
		}
	}
}
