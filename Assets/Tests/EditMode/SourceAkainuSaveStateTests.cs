using System;
using NUnit.Framework;
using Ordr.Mobile.Combat;
using UnityEngine;

namespace Ordr.Mobile.Tests
{
    public sealed class SourceAkainuSaveStateTests
    {
        private static SourceCombatRuntimeCheckpoint Cast()
        {
            var world = new SourceCombatRuntimeCheckpoint {
                Time = 2, HasSourceModelBasicAttacks = true,
                Timed = new CombatTimedEffectQueueState { Time = 2, NextSequence = 3 }
            };
            world.Actors.Add(new SourceCombatActorCheckpoint { InstanceId = 1, CatalogId = "H-17" });
            world.Enemies.Add(new SourceCombatEnemyCheckpoint { EnemyId = "boss", Kind = CharacterEnemyKind.Boss });
            world.Akainu.Serial = 2;
            world.Akainu.Owners.Add(new SourceAkainuStack { Owner = 1, Enemy = "boss", Stacks = 2 });
            string payload = JsonUtility.ToJson(new SourceAkainuImpact {
                Owner = 1, Serial = 2, Enemy = "boss", Stacks = 2, TargetKind = CharacterEnemyKind.Boss,
                CastAt = 2, Delay = .25, X = 340, Y = 200
            });
            foreach (string part in new[] { "direct", "area", "finish" })
                world.Timed.Pending.Add(new CombatTimedEffectState {
                    Sequence = world.Timed.Pending.Count + 1, CasterId = "1",
                    TargetId = part == "area" ? "practice-akainu-boss:2" : "boss",
                    Kind = "akainu-bq8-" + part + "-v1", Payload = payload, At = 2.25
                });
            return world;
        }

        [Test]
        public void MissingTargetCancelsDirectHitsButLeavesPinnedAreaAndHistory()
        {
            var world = Cast();
            CharacterCombatRuntime.ValidateAkainuState(world);
            var queue = new CombatTimedEffectQueue();
            queue.RestoreState(world.Timed, (kind, json, caster, target) => () => { });
            queue.CancelTarget("boss");
            world.Enemies.Clear();
            world.Timed = queue.CaptureState();
            Assert.AreEqual(1, world.Timed.Pending.Count);
            CharacterCombatRuntime.ValidateAkainuState(world);
            // Once the area lands the historical stack remains serializable.
            queue.Advance(.25, delta => { });
            world.Time = queue.Time;
            world.Timed = queue.CaptureState();
            CharacterCombatRuntime.ValidateAkainuState(world);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void MissingOnePartOfLiveCastIsRejected(int index)
        {
            var world = Cast();
            world.Timed.Pending.RemoveAt(index);
            Assert.Throws<FormatException>(() => CharacterCombatRuntime.ValidateAkainuState(world));
        }

        [Test]
        public void LaneChangeAllowsOnlyCancelledOwnerStateToDisappear()
        {
            var world = Cast();
            world.Akainu.Owners.Clear();
            Assert.Throws<FormatException>(() => CharacterCombatRuntime.ValidateAkainuState(world));
            world.Actors[0].SourceLaneRevision++;
            world.Timed.Pending.RemoveAll(hit => hit.TargetId == "boss");
            CharacterCombatRuntime.ValidateAkainuState(world);
        }
    }
}
