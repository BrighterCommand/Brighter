using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.InMemory.Tests.Data;
using Paramore.Brighter.InMemory.Tests.TestDoubles;
using Xunit;

namespace Paramore.Brighter.InMemory.Tests.Inbox
{
    [Trait("Category", "InMemory")]
    public class InboxEntryTimeToLiveTests
    {
        [Fact]
        public async Task When_expiring_a_cache_entry_no_longer_there()
        {
            //Arrange
            const string contextKey = "Inbox_Cache_Expiry_Tests";

            var timeProvider = new FakeTimeProvider();
            var inbox = new BlockingExpiryInMemoryInbox(timeProvider)
            {
                //set some aggressive outbox reclamation times for the test
                EntryTimeToLive = TimeSpan.FromSeconds(1),
                ExpirationScanInterval = TimeSpan.FromMilliseconds(100)
            };

            var command = new SimpleCommand();

            await inbox.AddAsync(command, contextKey, null);

            //Pause the expiry scan once it starts, so the read below races nothing
            inbox.ArmExpiryBlock();
            timeProvider.Advance(TimeSpan.FromSeconds(1));

            try
            {
                inbox.ClearExpiredMessages();
                Assert.True(inbox.ExpiryEntered.Wait(TimeSpan.FromSeconds(5)), "Expiry scan should have started");

                //Act - the entry is read before the background sweep removes it

                var foundCommand = inbox.Get<SimpleCommand>(command.Id, contextKey, null);

                //Assert - the entry is still present until the sweep completes
                Assert.NotNull(foundCommand);
            }
            finally
            {
                inbox.ReleaseExpiry.Set();
            }

            //Wait for the background sweep to remove the expired entry
            var stopwatch = Stopwatch.StartNew();
            while (inbox.EntryCount > 0 && stopwatch.Elapsed < TimeSpan.FromSeconds(5))
            {
                await Task.Delay(50);
            }

            var afterExpiryExists = await inbox.ExistsAsync<SimpleCommand>(command.Id, contextKey, null);
            Assert.False(afterExpiryExists);
        }

        [Fact]
        public async Task When_expiring_some_but_not_all()
        {
            //Arrange
            const string contextKey = "Inbox_Cache_Expiry_Tests";
            
            var timeProvider = new FakeTimeProvider();
            var inbox = new InMemoryInbox(timeProvider)
            {
                //set some aggressive outbox reclamation times for the test
                EntryTimeToLive = TimeSpan.FromSeconds(1),
                ExpirationScanInterval = TimeSpan.FromMilliseconds(100)
            };

            //Act
            var earlyCommands = new[] {new SimpleCommand(), new SimpleCommand(), new SimpleCommand()};            
            foreach (var command in earlyCommands)
            {
                await inbox.AddAsync(command, contextKey, null);
            }
            
            //expire these and allow another expiration to run
            timeProvider.Advance(TimeSpan.FromSeconds(5));

            inbox.ClearExpiredMessages();

            //Wait for background sweep to actually complete rather than using a fixed delay
            var timeout = TimeSpan.FromSeconds(5);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (inbox.EntryCount > 0 && sw.Elapsed < timeout)
            {
                await Task.Delay(50);
            }

            //add live entries
            var lateCommands = new[] { new SimpleCommand(), new SimpleCommand(), new SimpleCommand()};
            foreach (var command in lateCommands) //This will trigger cleanup
            {
                await inbox.AddAsync(command, contextKey, null);
            }
            
            //Assert
            Assert.Equal(3, inbox.EntryCount);

        }
    }
}
