using System.Collections.Generic;
using System.Linq;
using Hallow.Combat;
using Hallow.Core;
using NUnit.Framework;
using UnityEngine;

namespace Hallow.Tests
{
    public class WalletTests
    {
        [Test]
        public void StartsWithGivenCoins_NeverNegative()
        {
            Assert.AreEqual(150, new Wallet(150).Coins);
            Assert.AreEqual(0, new Wallet(-5).Coins);
        }

        [Test]
        public void SpendOnlyWhenAffordable()
        {
            var w = new Wallet(100);
            Assert.IsTrue(w.TrySpend(60));
            Assert.AreEqual(40, w.Coins);
            Assert.IsFalse(w.TrySpend(50));
            Assert.AreEqual(40, w.Coins);
            Assert.IsFalse(w.TrySpend(-1));
        }

        [Test]
        public void AddIgnoresNegative()
        {
            var w = new Wallet();
            w.Add(30);
            w.Add(-10);
            Assert.AreEqual(30, w.Coins);
        }
    }

    public class WaveConfigTests
    {
        static WaveConfig Wave(params (ZombieKind kind, int count)[] entries)
        {
            var w = ScriptableObject.CreateInstance<WaveConfig>();
            foreach (var (kind, count) in entries) w.entries.Add(new WaveEntry { kind = kind, count = count, interval = 1f });
            return w;
        }

        [Test]
        public void QueueHasEveryZombie()
        {
            var w = Wave((ZombieKind.Walker, 10), (ZombieKind.Tank, 2), (ZombieKind.Spitter, 2), (ZombieKind.Boss, 1));
            var q = w.BuildSpawnQueue();
            Assert.AreEqual(15, q.Count);
            Assert.AreEqual(w.TotalCount, q.Count);
            Assert.AreEqual(10, q.Count(k => k == ZombieKind.Walker));
            Assert.AreEqual(2, q.Count(k => k == ZombieKind.Tank));
        }

        [Test]
        public void BossComesLast_TanksAreInterleaved()
        {
            var w = Wave((ZombieKind.Walker, 9), (ZombieKind.Tank, 3), (ZombieKind.Boss, 1));
            var q = w.BuildSpawnQueue();
            Assert.AreEqual(ZombieKind.Boss, q[^1]);
            Assert.AreEqual(ZombieKind.Walker, q[0]);
            int firstTank = q.IndexOf(ZombieKind.Tank);
            Assert.Less(firstTank, 6);
            Assert.AreNotEqual(ZombieKind.Tank, q[firstTank + 1]);
        }

        [Test]
        public void IntervalHasFloor()
        {
            var w = ScriptableObject.CreateInstance<WaveConfig>();
            w.entries.Add(new WaveEntry { kind = ZombieKind.Walker, count = 1, interval = 0f });
            Assert.GreaterOrEqual(w.IntervalFor(ZombieKind.Walker), 0.2f);
            Assert.AreEqual(1f, w.IntervalFor(ZombieKind.Boss));
        }
    }

    public class TargetSelectorTests
    {
        static List<TargetSelector.Candidate> L(params TargetSelector.Candidate[] c) => c.ToList();

        [Test]
        public void PlayerInsideAggroWins()
        {
            var players = L(new TargetSelector.Candidate(new Vector3(5, 0, 0), true));
            var structs = L(new TargetSelector.Candidate(new Vector3(2, 0, 0), true));
            var t = TargetSelector.Choose(Vector3.zero, players, structs, 8f, 6f, true, out int i);
            Assert.AreEqual(TargetType.Player, t);
            Assert.AreEqual(0, i);
        }

        [Test]
        public void DeadOrFarPlayerFallsBackToStructureThenBuilding()
        {
            var players = L(new TargetSelector.Candidate(new Vector3(3, 0, 0), false),
                new TargetSelector.Candidate(new Vector3(20, 0, 0), true));
            var structs = L(new TargetSelector.Candidate(new Vector3(0, 0, 5), true));
            Assert.AreEqual(TargetType.Structure, TargetSelector.Choose(Vector3.zero, players, structs, 8f, 6f, true, out _));
            var farStructs = L(new TargetSelector.Candidate(new Vector3(0, 0, 9), true));
            Assert.AreEqual(TargetType.Building, TargetSelector.Choose(Vector3.zero, players, farStructs, 8f, 6f, true, out _));
            Assert.AreEqual(TargetType.None, TargetSelector.Choose(Vector3.zero, players, farStructs, 8f, 6f, false, out _));
        }

        [Test]
        public void NearestIgnoresHeight()
        {
            var list = L(new TargetSelector.Candidate(new Vector3(4, 0, 0), true),
                new TargetSelector.Candidate(new Vector3(1, 10, 0), true));
            Assert.AreEqual(1, TargetSelector.Nearest(Vector3.zero, list, 8f));
        }
    }

    public class PlacementRulesTests
    {
        [Test]
        public void SnapsToGridKeepsHeight()
        {
            var p = PlacementRules.Snap(new Vector3(1.4f, 0.3f, -2.6f), 1f);
            Assert.AreEqual(new Vector3(1f, 0.3f, -3f), p);
        }

        [Test]
        public void YawSnapsTo45AndWraps()
        {
            Assert.AreEqual(45f, PlacementRules.SnapYaw(50f));
            Assert.AreEqual(0f, PlacementRules.SnapYaw(359f));
            Assert.AreEqual(315f, PlacementRules.SnapYaw(-40f));
        }

        [Test]
        public void ReachAndArea()
        {
            Assert.IsTrue(PlacementRules.WithinReach(Vector3.zero, new Vector3(6, 5, 6), 9f));
            Assert.IsFalse(PlacementRules.WithinReach(Vector3.zero, new Vector3(7, 0, 7), 9f));
            Assert.IsTrue(PlacementRules.InsideArea(new Vector3(50, 0, -50), Vector3.zero, 58f));
            Assert.IsFalse(PlacementRules.InsideArea(new Vector3(60, 0, 0), Vector3.zero, 58f));
        }
    }
}
