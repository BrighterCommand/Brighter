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

using System.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using Paramore.Brighter.Test.Generator.Configuration;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Test.Generator.Tests.GeneratorPlan;

/// <summary>
/// <c>Plan</c> leaves the configuration as it found it, so planning twice agrees with planning once.
/// </summary>
/// <remarks>
/// The prefix the templates read is not always the one the configuration declares; reconciling it
/// by editing the configuration would give a plan-inspect-generate caller a different answer.
/// </remarks>
public class GenerationPlanPurityTests
{
    // The multiple forms, whose model prefix is dot-qualified while their destination folder name is not.
    private static TestConfiguration MultipleGatewaysAndOutboxesAndInboxes() => new()
    {
        Namespace = "Sample.Tests",
        DestinationFolder = "/sample",
        MessagingGateways = new() { ["Sample"] = new MessagingGatewayConfiguration() },
        Outboxes = new() { ["Sample"] = new OutboxConfiguration() },
        Inboxes = new() { ["Sample"] = new InboxConfiguration { InboxProvider = "TestInbox" } },
    };

    [Test]
    public async Task When_planning_twice_should_not_change_the_configuration()
    {
        // Arrange
        var configuration = MultipleGatewaysAndOutboxesAndInboxes();

        // Act
        new Generators.MessagingGatewayGenerator(
            NullLogger<Generators.MessagingGatewayGenerator>.Instance).Plan(configuration);
        new Generators.OutboxGenerator(
            NullLogger<Generators.OutboxGenerator>.Instance).Plan(configuration);
        new Generators.InboxGenerator(
            NullLogger<Generators.InboxGenerator>.Instance).Plan(configuration);

        // Assert
        await Assert.That(configuration.MessagingGateways!["Sample"].Prefix).IsEqualTo(string.Empty);
        await Assert.That(configuration.Outboxes!["Sample"].Prefix).IsEqualTo(string.Empty);
        await Assert.That(configuration.Inboxes!["Sample"].Prefix).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task When_planning_twice_should_produce_the_same_files_both_times()
    {
        // Arrange
        var configuration = MultipleGatewaysAndOutboxesAndInboxes();
        var gatewayGenerator = new Generators.MessagingGatewayGenerator(
            NullLogger<Generators.MessagingGatewayGenerator>.Instance);

        // Act
        var first = gatewayGenerator.Plan(configuration).Select(file => file.DestinationPath).ToArray();
        var second = gatewayGenerator.Plan(configuration).Select(file => file.DestinationPath).ToArray();

        // Assert
        await Assert.That(first).IsNotEmpty();
        await Assert.That(second).IsEquivalentTo(first, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task When_planning_an_inbox_twice_should_produce_the_same_files_both_times()
    {
        // Arrange
        var configuration = MultipleGatewaysAndOutboxesAndInboxes();
        var inboxGenerator = new Generators.InboxGenerator(
            NullLogger<Generators.InboxGenerator>.Instance);

        // Act
        var first = inboxGenerator.Plan(configuration).Select(file => file.DestinationPath).ToArray();
        var second = inboxGenerator.Plan(configuration).Select(file => file.DestinationPath).ToArray();

        // Assert — and non-vacuously: a plan of nothing would satisfy equality trivially
        await Assert.That(first).IsNotEmpty();
        await Assert.That(second).IsEquivalentTo(first, CollectionOrdering.Matching);
    }
}
