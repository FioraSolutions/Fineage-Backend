using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>#1588: graceful shutdown durably persists many online character snapshots on the worker thread.</summary>
public sealed class CharacterPersistShutdownTests
{
    [Fact]
    public async Task Shutdown_saves_two_hundred_players_character_snapshots()
    {
        const int count = 200;
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        bench.World.StartPersistWorkers();
        var players = new List<BenchPlayer>(count);
        try
        {
            for (int i = 0; i < count; i++)
                players.Add(await bench.EnterAsync($"shutdown{i}", $"Hero{i}", x: 10_000 + i));

            Assert.Equal(count, bench.World.OnlinePlayerCount);
            bench.World.ShutdownGracefully();
            Assert.Equal(0, bench.World.OnlinePlayerCount);

            for (int i = 0; i < players.Count; i++)
            {
                var saved = bench.Store.FindById(players[i].Session.Account, players[i].ObjectId)!;
                Assert.Equal(10_000 + i, saved.X);
            }
        }
        finally
        {
            bench.World.StopCharacterSnapshots();
        }
    }
}