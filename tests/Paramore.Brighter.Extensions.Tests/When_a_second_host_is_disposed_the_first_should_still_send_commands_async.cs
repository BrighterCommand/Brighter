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

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Extensions.DependencyInjection;
using Paramore.Brighter.Extensions.Tests.TestDoubles;
using Paramore.Brighter.Logging;
using Xunit;

namespace Paramore.Brighter.Extensions.Tests;

[Collection(LoggerCaptureCollection.NAME)]
public class CommandProcessorHostDisposalTests : IDisposable
{
    private readonly ILoggerFactory _originalFactory = ApplicationLogging.LoggerFactory;

    [Fact]
    public async Task When_a_second_host_is_disposed_the_first_should_still_send_commands_async()
    {
        // Arrange
        var firstBuilder = Host.CreateApplicationBuilder();
        firstBuilder.Services.AddBrighter();
        using var first = firstBuilder.Build();
        var processor = first.Services.GetRequiredService<IAmACommandProcessor>();
        var command = new ConsumerGlobalInboxAsyncCommand();
        await processor.SendAsync(command);

        // Act
        var secondBuilder = Host.CreateApplicationBuilder();
        secondBuilder.Services.AddBrighter();
        using (var second = secondBuilder.Build())
        {
            second.Services.GetRequiredService<IAmACommandProcessor>();
        }

        await processor.SendAsync(command);

        // Assert
        Assert.Equal(2, command.HandleCount);
    }

    public void Dispose() => ApplicationLogging.LoggerFactory = _originalFactory;
}
