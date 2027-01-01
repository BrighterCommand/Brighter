#region Licence
/* The MIT License (MIT)
Copyright © 2026 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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
using Paramore.Brighter.CircuitBreaker;

namespace Paramore.Brighter.Core.Tests.CircuitBreaker;

public class TripTimeToLiveTests
{
    [Test]
    public async Task When_a_trip_time_to_live_is_checked_the_minimum_should_be_seven_days()
    {
        // Arrange & Act
        var minimum = TripTimeToLive.Minimum;

        // Assert
        await Assert.That(minimum).IsEqualTo(TimeSpan.FromDays(7));
    }

    [Test]
    public async Task When_a_trip_time_to_live_is_under_seven_days_should_throw_naming_the_store_kind()
    {
        // Arrange
        var timeToLive = TimeSpan.FromDays(7) - TimeSpan.FromSeconds(1);

        // Act
        var thrown = TestExceptionRecorder.Capture(() => TripTimeToLive.AssertAtLeastTheMinimum(timeToLive, "table"));

        // Assert
        var exception = await Assert.That(thrown).IsTypeOf<ConfigurationException>();
        await Assert.That(exception.Message).Contains("table");
    }

    [Test]
    public async Task When_a_trip_time_to_live_is_zero_should_throw()
    {
        // Arrange & Act
        var thrown = TestExceptionRecorder.Capture(() => TripTimeToLive.AssertAtLeastTheMinimum(TimeSpan.Zero, "table"));

        // Assert
        await Assert.That(thrown).IsTypeOf<ConfigurationException>();
    }

    [Test]
    [Arguments(7 * 24 * 60 * 60)]
    [Arguments(30 * 24 * 60 * 60)]
    public async Task When_a_trip_time_to_live_is_at_least_seven_days_should_accept_it(int seconds)
    {
        // Arrange & Act
        var thrown = TestExceptionRecorder.Capture(() => TripTimeToLive.AssertAtLeastTheMinimum(TimeSpan.FromSeconds(seconds), "table"));

        // Assert
        await Assert.That(thrown).IsNull();
    }

    [Test]
    public async Task When_a_trip_time_to_live_is_none_should_accept_it()
    {
        // Arrange & Act
        var thrown = TestExceptionRecorder.Capture(() => TripTimeToLive.AssertAtLeastTheMinimum(null, "table"));

        // Assert
        await Assert.That(thrown).IsNull();
    }
}
