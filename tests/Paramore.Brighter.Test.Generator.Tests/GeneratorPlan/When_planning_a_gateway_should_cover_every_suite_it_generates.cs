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

using System.IO;
using System.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using Paramore.Brighter.Test.Generator.Configuration;

namespace Paramore.Brighter.Test.Generator.Tests.GeneratorPlan;

/// <summary>
/// The generator renders three suites for a gateway - Reactor, Proactor and Shared - and the
/// generated-tree audit trusts <c>Plan</c> to name the files of all three.
/// </summary>
/// <remarks>
/// A suite dropped from <c>Plan</c> fails far from its cause: the audit goes green on a smaller claim,
/// or reports the suite's files as orphans. The Shared suite is the one at risk, since it lands
/// directly in the gateway's <c>Generated</c> folder; that folder is a prefix of the other two, so
/// only a template the Shared suite alone renders proves the suite was planned.
/// </remarks>
public class GenerationPlanCoverageTests
{
    private static TestConfiguration OneGateway() => new()
    {
        Namespace = "Sample.Tests",
        DestinationFolder = Path.GetFullPath("/sample"),
        MessagingGateways = new() { ["Sample"] = new MessagingGatewayConfiguration() },
    };

    private static string[] PlannedFolders(TestConfiguration configuration) =>
        new Generators.MessagingGatewayGenerator(
                NullLogger<Generators.MessagingGatewayGenerator>.Instance)
            .Plan(configuration)
            .Select(file => Path.GetDirectoryName(file.DestinationPath)!)
            .Distinct()
            .ToArray();

    [Test]
    public async Task When_planning_a_gateway_should_cover_every_suite_it_generates()
    {
        // Arrange
        var configuration = OneGateway();
        var gatewayRoot = Path.Combine(Path.GetFullPath("/sample"), "MessagingGateway", "Sample", "Generated");

        // Act
        var folders = PlannedFolders(configuration);

        // Assert
        await Assert.That(folders).Contains(Path.Combine(gatewayRoot, "Reactor"));
        await Assert.That(folders).Contains(Path.Combine(gatewayRoot, "Proactor"));
        await Assert.That(folders).Contains(gatewayRoot);
    }

    [Test]
    public async Task When_planning_a_gateway_should_plan_the_shared_suites_own_templates()
    {
        // Arrange
        var configuration = OneGateway();
        var sharedFolder = Path.Combine(Path.GetFullPath("/sample"), "MessagingGateway", "Sample", "Generated");

        // Act
        var planned = new Generators.MessagingGatewayGenerator(
                NullLogger<Generators.MessagingGatewayGenerator>.Instance)
            .Plan(configuration)
            .Where(file => Path.GetDirectoryName(file.DestinationPath) == sharedFolder)
            .Select(file => Path.GetFileName(file.DestinationPath))
            .ToArray();

        // Assert
        await Assert.That(planned).IsNotEmpty();
        await Assert.That(planned).Contains("RejectionMetadataKeys.cs");
    }
}
