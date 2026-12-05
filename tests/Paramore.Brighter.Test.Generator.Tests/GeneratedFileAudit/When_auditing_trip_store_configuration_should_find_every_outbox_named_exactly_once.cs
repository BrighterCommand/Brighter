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

using System;
using System.Linq;
using Xunit;

namespace Paramore.Brighter.Test.Generator.Tests.GeneratedFileAudit;

/// <summary>
/// <see cref="TrippedTopicStoreAudit"/> over the real repository tree: every
/// <c>src/Paramore.Brighter.Outbox.*</c> directory, other than Hosting, is named by exactly one
/// trip store.
/// </summary>
public class RealTreeTrippedTopicStoreAuditTests
{
    [Fact]
    public void When_auditing_trip_store_configuration_should_find_every_outbox_named_exactly_once()
    {
        // Arrange
        var testsRoot = GeneratedTreeAudit.LocateTestsRoot();
        var expectedBackends = new[]
        {
            "DynamoDB", "DynamoDB.V4", "Firestore", "MongoDb", "MsSql", "MySql", "PostgreSql", "Spanner", "Sqlite"
        };

        // Act
        var audit = TrippedTopicStoreAudit.OfRepository(testsRoot);

        // Assert
        Assert.Empty(audit.Unconfigured);
        Assert.Empty(audit.ConfiguredMoreThanOnce);

        var namedOnce = audit.NamingCounts
            .Where(count => count.Value == 1)
            .Select(count => count.Key)
            .OrderBy(name => name, StringComparer.Ordinal);
        Assert.Equal(
            expectedBackends.Select(backend => $"Paramore.Brighter.Outbox.{backend}")
                .OrderBy(name => name, StringComparer.Ordinal),
            namedOnce);
        Assert.Equal(expectedBackends.Length, audit.NamingCounts.Count);
        Assert.Equal(1, audit.NamingCounts["Paramore.Brighter.Outbox.DynamoDB"]);
    }
}
