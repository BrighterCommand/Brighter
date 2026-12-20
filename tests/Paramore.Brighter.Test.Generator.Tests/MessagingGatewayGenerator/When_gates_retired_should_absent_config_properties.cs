using System.Reflection;
using Paramore.Brighter.Test.Generator.Configuration;
using Xunit;

namespace Paramore.Brighter.Test.Generator.Tests.MessagingGatewayGenerator;

/// <summary>
/// Gate test for the ADR 0066 "Step C" cleanup: <see cref="MessagingGatewayConfiguration"/> no longer
/// has the three retired capability-gate properties, and the retained flag properties are still
/// present, so the type was not emptied or renamed.
/// </summary>
public class WhenGatesRetiredShouldAbsentConfigProperties
{
    [Fact]
    public void When_gates_retired_should_absent_config_properties()
    {
        // Arrange
        var type = typeof(MessagingGatewayConfiguration);

        // Act + Assert
        Assert.True(
            type.GetProperty("HasSupportToDelayedMessages", BindingFlags.Public | BindingFlags.Instance) == null,
            "HasSupportToDelayedMessages must be absent — its gate was retired (ADR 0066 Step C, FR-10(4))");

        Assert.True(
            type.GetProperty("HasSupportToDeadLetterQueue", BindingFlags.Public | BindingFlags.Instance) == null,
            "HasSupportToDeadLetterQueue must be absent — its gate was retired (ADR 0066 Step C, FR-10(4))");

        Assert.True(
            type.GetProperty("HasSupportToRequeue", BindingFlags.Public | BindingFlags.Instance) == null,
            "HasSupportToRequeue must be absent — its gate was retired (ADR 0066 Step C, FR-10(4))");

        Assert.True(
            type.GetProperty("HasSupportToPublishConfirmation", BindingFlags.Public | BindingFlags.Instance) != null,
            "HasSupportToPublishConfirmation must remain — it gates a retained template (confirming_posting)");

        Assert.True(
            type.GetProperty("HasSupportToValidateBrokerExistence", BindingFlags.Public | BindingFlags.Instance) != null,
            "HasSupportToValidateBrokerExistence must remain — it gates a retained template (no_broker_created)");

        Assert.True(
            type.GetProperty("HasSupportToValidateInfrastructure", BindingFlags.Public | BindingFlags.Instance) != null,
            "HasSupportToValidateInfrastructure must remain — it gates retained templates (assume_channel, validate_channel)");
    }
}
