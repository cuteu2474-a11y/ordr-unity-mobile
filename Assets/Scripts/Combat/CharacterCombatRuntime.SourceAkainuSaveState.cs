using System;
using System.Collections.Generic;
using UnityEngine;

namespace Ordr.Mobile.Combat
{
    [Serializable]
    public sealed class SourceAkainuStack
    {
        public long Owner;
        public string Enemy;
        public int Stacks;
    }

    [Serializable]
    public sealed class SourceAkainuCheckpoint
    {
        public long Serial;
        public List<SourceAkainuStack> Owners = new List<SourceAkainuStack>();
    }

    [Serializable]
    public sealed class SourceAkainuImpact
    {
        public long Owner, Serial, Revision;
        public int Stacks;
        public string Enemy;
        public CharacterEnemyKind TargetKind;
        public bool Lane;
        public double X, Y, CastAt, Delay;
    }

    public sealed partial class CharacterCombatRuntime
    {
        private const string AkainuDirect = "akainu-bq8-direct-v1";
        private const string AkainuArea = "akainu-bq8-area-v1";
        private const string AkainuFinish = "akainu-bq8-finish-v1";

        private static string AkainuPoint(long serial) =>
            "practice-akainu-boss:" + InstanceKey(serial);

        private static SourceScriptAttackSpec AkainuPacket(SourceAkainuImpact p)
        {
            SourceScriptHit finisher = p.TargetKind == CharacterEnemyKind.Boss
                ? new SourceScriptHit(SourceScriptHitShape.Direct,
                    0, 0, 2500000.0 * p.Stacks, 1, 1,
                    Ordr323AttackType.Spells)
                : new SourceScriptHit(SourceScriptHitShape.Direct,
                    0, 0, 0, 1, 1, Ordr323AttackType.Chaos,
                    enragedMaxHealthPercent: 18);
            return new SourceScriptAttackSpec("H-17", "h03Z",
                "Bq8", 1, 1, Array.Empty<SourceScriptHit>(),
                new[] {
                    new SourceScriptHit(SourceScriptHitShape.Direct,
                        0, 0, 250000.0 * p.Stacks, 1, 1,
                        Ordr323AttackType.Spells),
                    new SourceScriptHit(SourceScriptHitShape.Circle,
                        500, 0, 100000, 1, 1, Ordr323AttackType.Spells),
                    finisher
                }, null);
        }

        private Action AkainuHit(CharacterInstance actor, SpatialCombatEnemy victim,
            SourceAkainuImpact p, SourceScriptAttackSpec packet, int part)
        {
            var hit = new[] { packet.OnProc[part] };
            return () => {
                if (CanFinishSourceModelDelayedAttack(actor.Id, p.Lane, p.Revision))
                    ApplySourceScriptHits(actor, victim, packet, hit, p.X, p.Y);
            };
        }

        private void ScheduleAkainuImpact(CharacterInstance actor,
            SpatialCombatEnemy victim, SourceAkainuImpact p)
        {
            string owner = InstanceKey(actor.Id), json = JsonUtility.ToJson(p);
            var packet = AkainuPacket(p);
            // Victim-bound hits cancel on removal. The middle hit belongs
            // to the cast point and survives even if an enemy ID is reused.
            effectExecutor.ScheduleRestorableSourceAttack(owner, victim.Id, p.Delay,
                AkainuDirect, json, AkainuHit(actor, victim, p, packet, 0));
            effectExecutor.ScheduleRestorableSourceAttack(owner, AkainuPoint(p.Serial),
                p.Delay, AkainuArea, json, AkainuHit(actor, null, p, packet, 1));
            effectExecutor.ScheduleRestorableSourceAttack(owner, victim.Id, p.Delay,
                AkainuFinish, json, AkainuHit(actor, victim, p, packet, 2));
        }

        private SourceAkainuCheckpoint CaptureAkainu()
        {
            var record = new SourceAkainuCheckpoint { Serial = sourceAkainuBossSerial };
            var owners = new List<long>(sourceAkainuStacks.Keys);
            owners.Sort();
            foreach (long id in owners)
            {
                var row = sourceAkainuStacks[id];
                record.Owners.Add(new SourceAkainuStack {
                    Owner = id, Enemy = row.Enemy, Stacks = row.Stacks
                });
            }
            return record;
        }

        private void RestoreAkainu(SourceAkainuCheckpoint record)
        {
            sourceAkainuBossSerial = record.Serial;
            foreach (var row in record.Owners)
                sourceAkainuStacks.Add(row.Owner, new SourceAkainuStack {
                    Owner = row.Owner, Enemy = row.Enemy, Stacks = row.Stacks
                });
        }

        private static int AkainuPart(string kind)
        {
            switch (kind)
            {
                case AkainuDirect: return 0;
                case AkainuArea: return 1;
                case AkainuFinish: return 2;
                default: return -1;
            }
        }

        private static SourceAkainuImpact ReadAkainu(string json)
        {
            if (string.IsNullOrEmpty(json) || json.Length > 8192)
                throw new FormatException("아카이누 예약 데이터가 없습니다.");
            SourceAkainuImpact p;
            try { p = JsonUtility.FromJson<SourceAkainuImpact>(json); }
            catch (ArgumentException e) { throw new FormatException("아카이누 예약 형식 오류", e); }
            if (p == null || JsonUtility.ToJson(p) != json)
                throw new FormatException("아카이누 예약 형식 오류");
            return p;
        }

        private Action RestoreAkainuHit(string kind, string json, string caster, string target)
        {
            int part = AkainuPart(kind);
            if (part < 0) return null;
            var p = ReadAkainu(json);
            CharacterInstance actor;
            SpatialCombatEnemy victim = null;
            if (!characters.TryGetValue(p.Owner, out actor) || actor.Catalog.Id != "H-17" ||
                caster != InstanceKey(p.Owner) ||
                (part == 1 ? target != AkainuPoint(p.Serial) :
                    target != p.Enemy || !enemies.TryGetValue(target, out victim)))
                return null;
            return AkainuHit(actor, victim, p, AkainuPacket(p), part);
        }

        public static void ValidateAkainuState(SourceCombatRuntimeCheckpoint world)
        {
            var record = world?.Akainu;
            if (record?.Owners == null || record.Serial < 0 || world.Actors == null ||
                world.Enemies == null || world.Timed?.Pending == null ||
                (!world.HasSourceModelBasicAttacks && record.Serial != 0))
                throw new FormatException("아카이누 전투 장부 오류");
            var actors = new Dictionary<long, SourceCombatActorCheckpoint>();
            foreach (var actor in world.Actors)
                if (actor != null && actor.CatalogId == "H-17")
                    actors.Add(actor.InstanceId, actor);
            var owners = new HashSet<long>();
            long remaining = record.Serial;
            foreach (var row in record.Owners)
            {
                if (row == null || !actors.ContainsKey(row.Owner) || !owners.Add(row.Owner) ||
                    string.IsNullOrWhiteSpace(row.Enemy) || row.Stacks < 1 ||
                    row.Stacks > remaining)
                    throw new FormatException("아카이누 연속 타격 소유권 오류");
                remaining -= row.Stacks;
            }
            var victims = new Dictionary<string, CharacterEnemyKind>(StringComparer.Ordinal);
            foreach (var enemy in world.Enemies)
                if (enemy != null) victims.Add(enemy.EnemyId, enemy.Kind);
            var casts = new Dictionary<long, CombatTimedEffectState[]>();
            foreach (var hit in world.Timed.Pending)
            {
                int part = AkainuPart(hit?.Kind);
                if (part < 0) continue;
                var p = ReadAkainu(hit.Payload);
                SourceCombatActorCheckpoint actor;
                CharacterEnemyKind kind;
                if (!actors.TryGetValue(p.Owner, out actor) || p.Serial <= 0 ||
                    p.Serial > record.Serial || p.Stacks <= 0 || p.Stacks > p.Serial ||
                    string.IsNullOrWhiteSpace(p.Enemy) ||
                    (p.TargetKind != CharacterEnemyKind.Boss && p.TargetKind != CharacterEnemyKind.Enraged) ||
                    hit.CasterId != InstanceKey(p.Owner) ||
                    p.Revision < 0 || p.Revision > actor.SourceLaneRevision ||
                    (p.Revision == actor.SourceLaneRevision &&
                        (p.Lane != actor.StoryDeployed || !owners.Contains(p.Owner))) ||
                    !KingKobyFinite(p.X) || !KingKobyFinite(p.Y) ||
                    !KingKobyFinite(p.CastAt) || p.CastAt < 0 || p.CastAt > world.Time ||
                    !KingKobyFinite(p.Delay) || p.Delay < .11 ||
                    !KingKobyFinite(hit.At) || hit.At < world.Time || hit.At != p.CastAt + p.Delay ||
                    (part == 1 ? hit.TargetId != AkainuPoint(p.Serial) :
                        hit.TargetId != p.Enemy || !victims.TryGetValue(p.Enemy, out kind) || kind != p.TargetKind))
                    throw new FormatException("아카이누 예약 대상·시계 오류");
                CombatTimedEffectState[] group;
                if (!casts.TryGetValue(p.Serial, out group))
                    casts.Add(p.Serial, group = new CombatTimedEffectState[3]);
                if (group[part] != null) throw new FormatException("아카이누 중복 타격");
                group[part] = hit;
            }
            foreach (var g in casts.Values)
                if (g[1] == null || (g[0] == null) != (g[2] == null) ||
                    (g[0] != null && (g[0].Payload != g[1].Payload || g[2].Payload != g[1].Payload ||
                        g[0].Sequence + 1 != g[1].Sequence || g[1].Sequence + 1 != g[2].Sequence)))
                    throw new FormatException("아카이누 연속 타격 순서 오류");
        }
    }
}
