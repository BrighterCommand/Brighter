#region Licence
/* The MIT License (MIT)
Copyright © 2026 Avtandil Ushikishvili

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

using System;
using Paramore.Brighter.Actions;
using Paramore.Brighter.Core.Tests.MessageDispatch.TestDoubles;
using Paramore.Brighter.ServiceActivator;
using Serilog.Events;
using Serilog.Sinks.TestCorrelator;

namespace Paramore.Brighter.Core.Tests.MessageDispatch;

public class MessagePumpSettlementFailureTests
{
    private readonly InvalidOperationException _settlementFailure = new("Lock lost");
    private readonly InvalidOperationException _nackFailure = new("Broker unavailable during negative acknowledgment");

    [Test]
    [Arguments(false, false, false)]
    [Arguments(false, false, true)]
    [Arguments(false, true, false)]
    [Arguments(false, true, true)]
    [Arguments(true, false, false)]
    [Arguments(true, false, true)]
    [Arguments(true, true, false)]
    [Arguments(true, true, true)]
    public async Task When_acknowledging_a_message_fails_should_log_release_it_and_continue(
        bool useProactor, bool handlerFails, bool nackFails)
    {
        //Arrange
        using var logs = TestCorrelator.CreateContext();
        var scenario = new SettlementFailureScenario(useProactor, isEvent: false)
        {
            HandlerFailure = handlerFails ? new InvalidOperationException("Handler failed") : null
        };
        scenario.Consumer.AcknowledgeFailure = _settlementFailure;
        scenario.Consumer.NackFailure = nackFails ? _nackFailure : null;

        //Act
        var exception = TestExceptionRecorder.Capture(scenario.Run);

        //Assert
        await Assert.That(exception).IsNull();
        await AssertReleasedAndContinued(scenario);
        await AssertLogged(scenario, _settlementFailure);
        if (nackFails)
            await AssertLogged(scenario, _nackFailure);
    }

    [Test]
    [Arguments(false, false, RejectionCause.RejectAction)]
    [Arguments(false, true, RejectionCause.RejectAction)]
    [Arguments(false, false, RejectionCause.InvalidAction)]
    [Arguments(false, true, RejectionCause.InvalidAction)]
    [Arguments(false, false, RejectionCause.MappingFailure)]
    [Arguments(false, false, RejectionCause.UnparseableMessage)]
    [Arguments(false, false, RejectionCause.RequeueLimitReached)]
    [Arguments(false, true, RejectionCause.RequeueLimitReached)]
    [Arguments(true, false, RejectionCause.RejectAction)]
    [Arguments(true, true, RejectionCause.RejectAction)]
    [Arguments(true, false, RejectionCause.InvalidAction)]
    [Arguments(true, true, RejectionCause.InvalidAction)]
    [Arguments(true, false, RejectionCause.MappingFailure)]
    [Arguments(true, false, RejectionCause.UnparseableMessage)]
    [Arguments(true, false, RejectionCause.RequeueLimitReached)]
    [Arguments(true, true, RejectionCause.RequeueLimitReached)]
    public async Task When_rejecting_a_message_fails_should_log_release_it_and_continue(
        bool useProactor, bool isEvent, RejectionCause cause)
    {
        //Arrange
        using var logs = TestCorrelator.CreateContext();
        var scenario = new SettlementFailureScenario(useProactor, isEvent,
            unparseable: cause == RejectionCause.UnparseableMessage, requeueCount: 1)
        {
            HandlerFailure = cause switch
            {
                RejectionCause.RejectAction => new RejectMessageAction("Rejected"),
                RejectionCause.InvalidAction => new InvalidMessageAction("Invalid"),
                RejectionCause.RequeueLimitReached => new DeferMessageAction(),
                _ => null
            },
            MappingFails = cause == RejectionCause.MappingFailure
        };
        scenario.Consumer.RejectFailure = _settlementFailure;

        //Act
        var exception = TestExceptionRecorder.Capture(scenario.Run);

        //Assert
        await Assert.That(exception).IsNull();
        await AssertReleasedAndContinued(scenario);
        await AssertLogged(scenario, _settlementFailure);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task When_not_acknowledging_a_message_fails_should_log_and_continue(bool useProactor, bool isEvent)
    {
        //Arrange
        using var logs = TestCorrelator.CreateContext();
        var scenario = new SettlementFailureScenario(useProactor, isEvent) { HandlerFailure = new DontAckAction() };
        scenario.Consumer.NackFailure = _nackFailure;

        //Act
        var exception = TestExceptionRecorder.Capture(scenario.Run);

        //Assert
        await Assert.That(exception).IsNull();
        await AssertReleasedAndContinued(scenario);
        await AssertLogged(scenario, _nackFailure);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task When_rejecting_fails_after_a_configuration_error_should_log_and_still_stop_the_pump(bool useProactor, bool isEvent)
    {
        //Arrange
        using var logs = TestCorrelator.CreateContext();
        var scenario = new SettlementFailureScenario(useProactor, isEvent)
        {
            HandlerFailure = new ConfigurationException("Handler is misconfigured")
        };
        scenario.Consumer.RejectFailure = _settlementFailure;

        //Act
        var exception = TestExceptionRecorder.Capture(scenario.Run);

        //Assert
        await Assert.That(exception).IsNull();
        await Assert.That(scenario.Status).IsEqualTo(MessagePumpStatus.MP_ERROR);
        await Assert.That(scenario.Consumer.IsDisposed).IsTrue();
        await Assert.That(await Assert.That(scenario.Handled).HasSingleItem()).IsEqualTo(scenario.FailingId);
        await Assert.That(scenario.Consumer.Acknowledged).IsEmpty();
        await AssertLogged(scenario, _settlementFailure);
    }

    private static async Task AssertReleasedAndContinued(SettlementFailureScenario scenario)
    {
        await Assert.That(scenario.Status).IsEqualTo(MessagePumpStatus.MP_STOPPED);
        await Assert.That(scenario.Handled[^1]).IsEqualTo(scenario.SubsequentId);
        await Assert.That(await Assert.That(scenario.Consumer.NegativelyAcknowledged).HasSingleItem()).IsEqualTo(scenario.FailingId);
        await Assert.That(await Assert.That(scenario.Consumer.Acknowledged).HasSingleItem()).IsEqualTo(scenario.SubsequentId);
    }

    private static async Task AssertLogged(SettlementFailureScenario scenario, Exception failure) =>
        await Assert.That(TestCorrelator.GetLogEventsFromCurrentContext()).Contains(entry =>
            entry.Level == LogEventLevel.Error
            && ReferenceEquals(entry.Exception, failure)
            && entry.RenderMessage().Contains(scenario.FailingId.Value)
            && entry.RenderMessage().Contains(scenario.Topic.Value));
}
