

namespace Paramore.Brighter.Test.Generator.Tests.ConformanceAudit;

/// <summary>
/// Audit tests enforcing that a Deferred cell's sign-off names a real maintainer (ADR 0067,
/// <em>Key Components</em>).
/// </summary>
/// <remarks>
/// A placeholder handle has the shape of a sign-off while naming nobody, so the deferral would have
/// no accountable owner.
/// </remarks>
public class LedgerSignOffHandleTests
{
    [Test]
    public async System.Threading.Tasks.Task When_a_sign_off_is_a_placeholder_handle_should_fail_audit()
    {
        // Arrange
        const string cell = "Deferred -> #4240 (sign-off: @maintainer)";

        // Act
        var isValid = LedgerSkipCrossCheckAudit.IsValidDeferredCell(cell);

        // Assert
        await Assert.That(isValid).IsFalse().Because($"Expected '{cell}' to fail validation: '@maintainer' is a placeholder, not a maintainer.");
    }

    [Test]
    public async System.Threading.Tasks.Task When_a_sign_off_is_an_abbreviated_handle_should_fail_audit()
    {
        // Arrange
        const string cell = "Deferred -> #4240 (sign-off: @m)";

        // Act
        var isValid = LedgerSkipCrossCheckAudit.IsValidDeferredCell(cell);

        // Assert
        await Assert.That(isValid).IsFalse().Because($"Expected '{cell}' to fail validation: '@m' is too short to identify a maintainer.");
    }

    [Test]
    public async System.Threading.Tasks.Task When_a_sign_off_is_a_real_handle_should_pass_audit()
    {
        // Arrange
        const string cell = "Deferred -> #4240 (sign-off: @iancooper)";

        // Act
        var isValid = LedgerSkipCrossCheckAudit.IsValidDeferredCell(cell);

        // Assert
        await Assert.That(isValid).IsTrue().Because($"Expected '{cell}' to pass validation: '@iancooper' is a real handle.");
    }
}
