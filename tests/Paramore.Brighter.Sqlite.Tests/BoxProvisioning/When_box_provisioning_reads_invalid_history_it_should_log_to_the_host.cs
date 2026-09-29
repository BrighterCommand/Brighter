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

using System;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.BoxProvisioning;
using Paramore.Brighter.BoxProvisioning.Sqlite;
using Paramore.Brighter.Sqlite.Tests.BoxProvisioning.TestDoubles;

namespace Paramore.Brighter.Sqlite.Tests.BoxProvisioning;

public class BoxProvisioningHostLoggingTests
{
    [Test]
    public async Task When_box_provisioning_reads_invalid_history_it_should_log_to_the_host()
    {
        //Arrange
        var connectionString = $"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False";
        using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        var configuration = new RelationalDatabaseConfiguration(connectionString, outBoxTableName: "Messages");
        var capture = new CapturingLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Debug).AddProvider(capture));
        new StubBrighterBuilder(services).UseBoxProvisioning(options => options.AddSqliteOutbox(configuration));
        using var provider = services.BuildServiceProvider();
        var provisioner = provider.GetRequiredService<IAmABoxProvisioner>();
        await provisioner.ProvisionAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "ALTER TABLE __BrighterMigrationHistory RENAME COLUMN MigrationVersion TO OldVersion";
        await command.ExecuteNonQueryAsync();
        capture.Logger.Entries.Clear();

        //Act
        await Assert.That(() => provisioner.ProvisionAsync()).ThrowsExactly<SqliteException>();

        //Assert
        await Assert.That(System.Linq.Enumerable.Any(capture.Logger.Entries, entry => entry.Level == LogLevel.Debug &&
            entry.Exception is SqliteException && entry.Message.Contains("Pre-lock maxVersion hint"))).IsTrue();
        await Assert.That(System.Linq.Enumerable.Any(capture.Logger.Entries, entry => entry.Level == LogLevel.Information &&
            entry.Message.Contains("Box migration history for Messages"))).IsTrue();
    }
}
