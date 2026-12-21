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



namespace Paramore.Brighter.Test.Generator.Tests.GeneratedFileAudit;

/// <summary>
/// <see cref="GatewayConformanceAudit"/> over synthetic inputs, because the real tree holds no
/// failure cases to assert.
/// </summary>
public class SyntheticGatewayConformanceAuditTests
{
    [Test]
    public async System.Threading.Tasks.Task When_auditing_synthetic_gateway_conformance_configuration_should_report_unconfigured_and_doubly_configured_gateways()
    {
        // Arrange
        var gatewayNamespaces = new[] { "A", "B", "C" };
        var configuredSubjects = new[]
        {
            new GatewayConfigurationEntry("A.Foo"),
            new GatewayConfigurationEntry("C.Foo"),
            new GatewayConfigurationEntry("C.Bar")
        };

        // Act
        var audit = GatewayConformanceAudit.Of(gatewayNamespaces, configuredSubjects);

        // Assert
        await Assert.That(audit.Unconfigured).IsEquivalentTo(new[] { "B" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(audit.ConfiguredMoreThanOnce).IsEquivalentTo(new[] { "C" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async System.Threading.Tasks.Task When_two_gateway_namespaces_share_a_prefix_should_not_conflate_them()
    {
        // Arrange
        var gatewayNamespaces = new[] { "X", "X.V2" };
        var configuredSubjects = new[]
        {
            new GatewayConfigurationEntry("X.Foo"),
            new GatewayConfigurationEntry("X.V2.Bar")
        };

        // Act
        var audit = GatewayConformanceAudit.Of(gatewayNamespaces, configuredSubjects);

        // Assert
        await Assert.That(audit.Unconfigured).IsEmpty();
        await Assert.That(audit.ConfiguredMoreThanOnce).IsEmpty();
    }

    [Test]
    public async System.Threading.Tasks.Task When_an_additional_expected_subject_lands_in_an_already_configured_gateways_namespace_should_not_count_as_naming_it()
    {
        // Arrange
        var gatewayNamespaces = new[] { "A" };
        var configuredSubjects = new[]
        {
            new GatewayConfigurationEntry("A.Foo", new[] { "A.AnotherDeclaringType" })
        };

        // Act
        var audit = GatewayConformanceAudit.Of(gatewayNamespaces, configuredSubjects);

        // Assert
        await Assert.That(audit.Unconfigured).IsEmpty();
        await Assert.That(audit.ConfiguredMoreThanOnce).IsEmpty();
    }
}
