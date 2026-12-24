#region Licence

/* The MIT License (MIT)
Copyright © 2014 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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

#nullable enable

using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Paramore.Brighter.Test.Generator.Configuration;
using GatewayGenerator = Paramore.Brighter.Test.Generator.Generators.MessagingGatewayGenerator;

namespace Paramore.Brighter.Test.Generator.Tests.ConformanceAudit;

internal static class AuditConfigurations
{
    // The generator reports malformed configurations. Audits inspect the ones that can be read.
    internal static IEnumerable<(string ProjectDir, TestConfiguration Configuration)> EnumerateConfigurations(string repoRoot)
    {
        var testsRoot = Path.Combine(repoRoot, "tests");
        if (!Directory.Exists(testsRoot))
            yield break;

        foreach (var projectDir in Directory.EnumerateDirectories(testsRoot, "Paramore.Brighter.*.Tests"))
        {
            var configPath = Path.Combine(projectDir, "test-configuration.json");
            if (!File.Exists(configPath))
                continue;

            TestConfiguration? configuration;
            try
            {
                configuration = JsonSerializer.Deserialize<TestConfiguration>(File.ReadAllText(configPath));
            }
            catch (JsonException)
            {
                continue;
            }

            if (configuration != null)
                yield return (projectDir, configuration);
        }
    }

    internal static IEnumerable<(string ProjectDir, string Prefix, MessagingGatewayConfiguration Gateway)>
        EnumerateGateways(string repoRoot)
    {
        foreach (var (projectDir, configuration) in EnumerateConfigurations(repoRoot))
        {
            if (configuration.MessagingGateway is { } single)
                yield return (projectDir, GatewayGenerator.GetFolderName(single), single);

            if (configuration.MessagingGateways == null)
                continue;

            foreach (var (key, gateway) in configuration.MessagingGateways)
                yield return (projectDir, GatewayGenerator.GetFolderName(gateway, key), gateway);
        }
    }
}
