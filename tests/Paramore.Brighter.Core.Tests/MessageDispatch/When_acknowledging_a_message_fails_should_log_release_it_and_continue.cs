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
using Xunit;

namespace Paramore.Brighter.Core.Tests.MessageDispatch;

public class MessagePumpSettlementFailureTests
{
    private readonly InvalidOperationException _settlementFailure = new("Lock lost");
    private readonly InvalidOperationException _nackFailure = new("Broker unavailable during negative acknowledgment");

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void When_acknowledging_a_message_fails_should_log_release_it_and_continue(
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
        var exception = Record.Exception(scenario.Run);

        //Assert
        Assert.Null(exception);
        AssertReleasedAndContinued(scenario);
        AssertLogged(scenario, _settlementFailure);
        if (nackFails)
            AssertLogged(scenario, _nackFailure);
    }

    [Theory]
    [InlineData(false, false, RejectionCause.RejectAction)]
    [InlineData(false, true, RejectionCause.RejectAction)]
    [InlineData(false, false, RejectionCause.InvalidAction)]
    [InlineData(false, true, RejectionCause.InvalidAction)]
    [InlineData(false, false, RejectionCause.MappingFailure)]
    [InlineData(false, false, RejectionCause.UnparseableMessage)]
    [InlineData(false, false, RejectionCause.RequeueLimitReached)]
    [InlineData(false, true, RejectionCause.RequeueLimitReached)]
    [InlineData(true, false, RejectionCause.RejectAction)]
    [InlineData(true, true, RejectionCause.RejectAction)]
    [InlineData(true, false, RejectionCause.InvalidAction)]
    [InlineData(true, true, RejectionCause.InvalidAction)]
    [InlineData(true, false, RejectionCause.MappingFailure)]
    [InlineData(true, false, RejectionCause.UnparseableMessage)]
    [InlineData(true, false, RejectionCause.RequeueLimitReached)]
    [InlineData(true, true, RejectionCause.RequeueLimitReached)]
    public void When_rejecting_a_message_fails_should_log_release_it_and_continue(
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
        var exception = Record.Exception(scenario.Run);

        //Assert
        Assert.Null(exception);
        AssertReleasedAndContinued(scenario);
        AssertLogged(scenario, _settlementFailure);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void When_not_acknowledging_a_message_fails_should_log_and_continue(bool useProactor, bool isEvent)
    {
        //Arrange
        using var logs = TestCorrelator.CreateContext();
        var scenario = new SettlementFailureScenario(useProactor, isEvent) { HandlerFailure = new DontAckAction() };
        scenario.Consumer.NackFailure = _nackFailure;

        //Act
        var exception = Record.Exception(scenario.Run);

        //Assert
        Assert.Null(exception);
        AssertReleasedAndContinued(scenario);
        AssertLogged(scenario, _nackFailure);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void When_rejecting_fails_after_a_configuration_error_should_log_and_still_stop_the_pump(bool useProactor, bool isEvent)
    {
        //Arrange
        using var logs = TestCorrelator.CreateContext();
        var scenario = new SettlementFailureScenario(useProactor, isEvent)
        {
            HandlerFailure = new ConfigurationException("Handler is misconfigured")
        };
        scenario.Consumer.RejectFailure = _settlementFailure;

        //Act
        var exception = Record.Exception(scenario.Run);

        //Assert
        Assert.Null(exception);
        Assert.Equal(MessagePumpStatus.MP_ERROR, scenario.Status);
        Assert.True(scenario.Consumer.IsDisposed);
        Assert.Equal(scenario.FailingId, Assert.Single(scenario.Handled));
        Assert.Empty(scenario.Consumer.Acknowledged);
        AssertLogged(scenario, _settlementFailure);
    }

    private static void AssertReleasedAndContinued(SettlementFailureScenario scenario)
    {
        Assert.Equal(MessagePumpStatus.MP_STOPPED, scenario.Status);
        Assert.Equal(scenario.SubsequentId, scenario.Handled[^1]);
        Assert.Equal(scenario.FailingId, Assert.Single(scenario.Consumer.NegativelyAcknowledged));
        Assert.Equal(scenario.SubsequentId, Assert.Single(scenario.Consumer.Acknowledged));
    }

    private static void AssertLogged(SettlementFailureScenario scenario, Exception failure) =>
        Assert.Contains(TestCorrelator.GetLogEventsFromCurrentContext(), entry =>
            entry.Level == LogEventLevel.Error
            && ReferenceEquals(entry.Exception, failure)
            && entry.RenderMessage().Contains(scenario.FailingId.Value)
            && entry.RenderMessage().Contains(scenario.Topic.Value));
}
