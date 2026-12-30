#region Licence

/* The MIT License (MIT)
Copyright © 2026 Yash Chhikara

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

using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Paramore.Brighter.Logging;

namespace Paramore.Brighter.Extensions.DependencyInjection;

/// <summary>
/// Installs the host's logging factory for Brighter's loggers when the host starts.
/// </summary>
/// <remarks>
/// Brighter types log through <see cref="ApplicationLogging"/>, whose factory is the host's
/// <see cref="Microsoft.Extensions.Logging.ILoggerFactory"/> only once an
/// <see cref="ApplicationLogging.FactoryRegistration"/> has been created. That used to happen as a
/// side effect of resolving the command processor or the Dispatcher, so a hosted service that logs
/// at startup - the outbox sweeper in a producer-only application, for example - logged through the
/// empty default factory until then, and those lines were lost. Taking the registration as a
/// constructor dependency creates it when the host builds its hosted services, before any of them
/// starts.
/// </remarks>
public class BrighterLoggingHostedService : IHostedService
{
    private readonly ApplicationLogging.FactoryRegistration _factoryRegistration;

    /// <summary>
    /// Initializes a new instance of the <see cref="BrighterLoggingHostedService"/> class.
    /// </summary>
    /// <param name="factoryRegistration">The registration that selects the host's logging factory
    /// for Brighter's loggers. Resolving it is the point of this service; the container owns its
    /// lifetime.</param>
    public BrighterLoggingHostedService(ApplicationLogging.FactoryRegistration factoryRegistration)
    {
        _factoryRegistration = factoryRegistration;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
