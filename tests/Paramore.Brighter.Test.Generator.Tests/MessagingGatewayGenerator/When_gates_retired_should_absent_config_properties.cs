using System.Reflection;
using Paramore.Brighter.Test.Generator.Configuration;


namespace Paramore.Brighter.Test.Generator.Tests.MessagingGatewayGenerator;

/// <summary>
/// Gate test for the ADR 0066 "Step C" cleanup: <see cref="MessagingGatewayConfiguration"/> no longer
/// has the three retired capability-gate properties, and the retained flag properties are still
/// present, so the type was not emptied or renamed.
/// </summary>
public class WhenGatesRetiredShouldAbsentConfigProperties
{
    [Test]
    public async System.Threading.Tasks.Task When_gates_retired_should_absent_config_properties()
    {
        // Arrange
        var type = typeof(MessagingGatewayConfiguration);

        // Act + Assert
        await Assert.That(type.GetProperty("HasSupportToDelayedMessages", BindingFlags.Public | BindingFlags.Instance) == null).IsTrue().Because("HasSupportToDelayedMessages must be absent — its gate was retired (ADR 0066 Step C, FR-10(4))");

        await Assert.That(type.GetProperty("HasSupportToDeadLetterQueue", BindingFlags.Public | BindingFlags.Instance) == null).IsTrue().Because("HasSupportToDeadLetterQueue must be absent — its gate was retired (ADR 0066 Step C, FR-10(4))");

        await Assert.That(type.GetProperty("HasSupportToRequeue", BindingFlags.Public | BindingFlags.Instance) == null).IsTrue().Because("HasSupportToRequeue must be absent — its gate was retired (ADR 0066 Step C, FR-10(4))");

        await Assert.That(type.GetProperty("HasSupportToPublishConfirmation", BindingFlags.Public | BindingFlags.Instance) != null).IsTrue().Because("HasSupportToPublishConfirmation must remain — it gates a retained template (confirming_posting)");

        await Assert.That(type.GetProperty("HasSupportToValidateBrokerExistence", BindingFlags.Public | BindingFlags.Instance) != null).IsTrue().Because("HasSupportToValidateBrokerExistence must remain — it gates a retained template (no_broker_created)");

        await Assert.That(type.GetProperty("HasSupportToValidateInfrastructure", BindingFlags.Public | BindingFlags.Instance) != null).IsTrue().Because("HasSupportToValidateInfrastructure must remain — it gates retained templates (assume_channel, validate_channel)");
    }
}
