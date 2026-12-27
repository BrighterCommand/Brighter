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

using System.Collections.Generic;
using System.Text.Json;
using Paramore.Brighter.JsonConverters;

namespace Paramore.Brighter.Core.Tests.MessageSerialisation;

// A relational outbox writes Header.Bag with JsonSerialisationOptions and reads it back with
// the same options. A double past decimal's range (about ±7.9e28) must still read back, or
// the whole bag, and so the outbox row, cannot be read (#4877).
public class BagNumberPastDecimalRangeTests
{
    [Test]
    public async Task When_Round_Tripping_A_Bag_Number_Past_Decimal_Range_It_Reads_Back_As_A_Double()
    {
        //Arrange
        var bag = new Dictionary<string, object>
        {
            ["score"] = 1e30,
            ["count"] = 7
        };
        var json = JsonSerializer.Serialize(bag, JsonSerialisationOptions.Options);

        //Act
        var roundTripped = JsonSerializer.Deserialize<Dictionary<string, object>>(json, JsonSerialisationOptions.Options);

        //Assert
        await Assert.That(roundTripped).IsNotNull();
        var score = await Assert.That(roundTripped!["score"]).IsTypeOf<double>();
        await Assert.That(score).IsEqualTo(1e30);
        await Assert.That(roundTripped["count"]).IsEqualTo(7);
    }

    [Test]
    public async Task When_Round_Tripping_A_Bag_Number_Within_Decimal_Range_It_Still_Reads_Back_As_A_Decimal()
    {
        //Arrange
        var bag = new Dictionary<string, object> { ["price"] = 1.5 };
        var json = JsonSerializer.Serialize(bag, JsonSerialisationOptions.Options);

        //Act
        var roundTripped = JsonSerializer.Deserialize<Dictionary<string, object>>(json, JsonSerialisationOptions.Options);

        //Assert
        await Assert.That(roundTripped).IsNotNull();
        await Assert.That(await Assert.That(roundTripped!["price"]).IsTypeOf<decimal>()).IsEqualTo(1.5m);
    }
}
