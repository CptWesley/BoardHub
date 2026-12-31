#pragma warning disable IDE0005

global using BoardHub.Core.Internal;
global using System;
global using System.Collections.Generic;
global using System.IO;
global using System.Linq;
global using System.Net.Http;
global using System.Threading;
global using System.Threading.Tasks;
global using Xunit;

#if !NET9_0_OR_GREATER
global using Lock = object; // Older frameworks have no System.Threading.Lock.
#endif
