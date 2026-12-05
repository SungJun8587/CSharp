using GameViewer.Core.Data;
using GameViewer.Core.Protocol;
using GameViewer.Core.World;
using Pk = GameViewer.Core.Protocol.ServerPackets;

namespace GameViewer.Tests
{
    public static class AoiResetTests
    {
        public static void Replay()
        {
            WorldModel world = new WorldModel(new GameData(), 100);
            world.InitSelf(10, 10, 1, 0);
            world.MyLevel = 12;
            world.Wallet[1] = 50;
            world.Apply(Pk.F(Pk.Spawn(200, EntityType.Player, 11, 10, 11, 10, 0, false, 10, 10, false, 1)), 1);
            world.PlayerNames[200] = "old";
            world.PlayerRanks[200] = 2;
            world.Apply(Pk.F(new ZcAoiResetNotify { SelfId = 999 }.ToBytes()), 2);
            T.Check(world.Entities.ContainsKey(200), "wrong character reset rejected");
            byte[] reset = new ZcAoiResetNotify { SelfId = 100 }.ToBytes();
            world.Apply(Pk.F(reset), 3);
            T.Check(!world.Entities.ContainsKey(200), "stale entity removed");
            T.Check(!world.PlayerNames.ContainsKey(200) && !world.PlayerRanks.ContainsKey(200), "stale metadata removed");
            T.Check(world.Self != null && world.Entities.ContainsKey(100), "self preserved");
            T.Check(world.MyLevel == 12 && world.Wallet[1] == 50, "progress preserved");
            T.Check(world.ItemFlies.Count == 0, "no pickup effect");
            world.Apply(Pk.F(reset), 4);
            world.Apply(Pk.F(Pk.Spawn(300, EntityType.Player, 12, 10, 12, 10, 0, false, 10, 10, false, 1)), 5);
            T.Check(world.Entities.Count == 2 && world.Entities.ContainsKey(300), "replay restores current AOI");
        }
    }
}
