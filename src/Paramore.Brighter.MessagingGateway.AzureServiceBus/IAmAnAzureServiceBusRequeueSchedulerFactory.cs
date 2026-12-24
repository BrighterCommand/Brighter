#region Licence
/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion

namespace Paramore.Brighter.MessagingGateway.AzureServiceBus;

/// <summary>Creates a queue retry sender for one Azure Service Bus publication on the scheduler's broker.</summary>
public interface IAmAnAzureServiceBusRequeueSchedulerFactory
{
    /// <summary>Creates a scheduler using the supplied publication's wire mapper for its retries.</summary>
    /// <param name="publication">The publication configured for the consumer.</param>
    /// <returns>A new queue retry scheduler bound to this publication.</returns>
    /// <remarks>
    /// The caller owns the returned scheduler and disposes it when it is disposable. Return a new
    /// instance from each call, because a consumer disposes the scheduler created for it.
    /// </remarks>
    IAmAMessageScheduler CreateRequeueScheduler(AzureServiceBusPublication publication);
}
