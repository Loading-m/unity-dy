using System.Collections.Generic;
using UnityEngine;
using Settings = Fenghuo.Game.Core.BattleSettings;
using Rider = Fenghuo.Game.Presentation.SiegeDirector.Rider;

namespace Fenghuo.Game.Battle
{
    public sealed partial class LegionFormationSystem
    {
        readonly int[] fielded = new int[4];
        readonly float[] armyGuard = new float[4];
        int fieldedFrame = -1;
        // Always consume the service timestamped values. Joining late, pausing,
        // lowering a setting or reconnecting cannot refresh a local countdown.
        readonly float[] haste = new float[4], power = new float[4];
        static float Bound(float bonus,int left,float cap) =>
            left > 0 && float.IsFinite(bonus) ? Mathf.Clamp(bonus,0,cap) : 0;
        void SyncBuff(int nation,Network.UnityNationState n)
        {
            haste[nation]=Bound(n.attackSpeedBonus,n.attackSpeedSeconds,.12f);
            power[nation]=Bound(n.heavyStrikeBonus,n.heavyStrikeSeconds,.08f);
        }
        float BattleSpeed(int nation)=>1+haste[nation];
        static bool OrdinaryWeapon(int kind)=>kind>=0&&kind<=2;
        float BoostedStrike(int nation,float damage,Vector3 point,int kind)=>
            OrdinaryWeapon(kind)?damage*(1+power[nation]):damage;
        void MarkHit(int nation,Vector3 point,float wound,int kind,bool decisive)
        {
            if(show && wound>.0001f && (decisive||OrdinaryWeapon(kind)&&power[nation]>0))
                show.WoundNumber(point,wound,decisive);
        }

        // The display measures combatants in this field, independent of camera
        // culling, callers in chat, empty seats, ram performers and fallen meshes.
        static bool OnStrength(in Fighter s) =>
            !s.absent && !s.behindDoor && s.stamina > 0 &&
            (!s.queued && s.recover <= 0 ||
             s.queued && s.towerSide != 0 && float.IsPositiveInfinity(s.recover));

        // A rider still behind the preceding file belongs to PendingLeaders.
        // Count it here as soon as it appears, including the ride out of camp.
        static bool OnStrength(Rider rider) =>
            !rider.preview && !rider.retired && !rider.inside && !rider.WaitingEntry && rider.hp > 0;

        static void CountFielded(Fighter[] line, int length, List<Rider> riders, int[] totals)
        {
            System.Array.Clear(totals, 0, totals.Length);
            for (int i = 0; i < length; i++)
            {
                ref readonly var unit = ref line[i];
                // The covered stair uses the march queue, but a surviving wall
                // operator remains on strength until emerging with the same HP.
                if (OnStrength(in unit)) totals[unit.nation]++;
            }
            if (riders == null) return;
            foreach (var rider in riders)
                if (OnStrength(rider))
                    totals[rider.faction]++;
        }

        // Only committed non-fielded bodies count. Spare entitlements, a free
        // rally order and unspent gifts cannot defer defeat. Refresh the company
        // after contact resolution: the final casualty closes all idle timers.
        internal int PendingStrength(string nation)
        {
            int n = Id(nation);
            if (!InBattle(n) || !siege || settled) return 0;
            // The rehearsal HUD must wait for the same committed files as
            // the exercise verdict. Neither includes unused call-up rights.
            if (drill) return DrillPending(n);
            CheckCompanies();
            int pending = 0;
            int bracing = stage == 2 && !show.Clearing && show.GateGuard == n ? GateCrew(n) : 0;
            for (int i = 0; i < count; i++)
            {
                ref readonly var s = ref troops[i];
                if (s.nation != n || s.absent || OnStrength(in s)) continue;
                if (s.queued || s.behindDoor) { pending++; continue; }
                if (i >= regularCount || s.onWall || s.arrival != 0) continue;
                // A bracing guard takes an exterior vacancy on the next
                // crossing. Identical row test as StartBreach, no second count.
                if (bracing > 0 && FilledSeat(i,n,out int rank,out int wall)
                    && wall < 0 && rank < bracing) { pending++; continue; }
                if (s.recover > 0 && float.IsFinite(s.recover) && sent[i] < fieldAllowance
                    && ReserveOpen(i,n)) pending++;
            }
            return pending;
        }

        // Percent points: at the default cap, 30 spirit is +3%, 100 is +10%.
        static float AttackPercent(float spirit, float cap) =>
            Mathf.Clamp(spirit, 0, 100) * Mathf.Clamp(cap, 0, .25f);

        static float FieldGuard(int seconds, float reduction) =>
            seconds > 0 && float.IsFinite(reduction) ? Mathf.Clamp(reduction, 0, .12f) : 0;

        static float ScaleDamage(float damage, float percent, float guard = 0) =>
            damage * (1 + .01f * percent) * (1 - guard);

        // Scale a confirmed body hit exactly once, before personal resistance reduces it.
        // Gate HP, direct gift effects and objective progress stay server-owned.
        float ArmyDamage(int attacker, int defender, float damage) =>
            ScaleDamage(damage, AttackPercent(armyMorale[attacker], Settings.Current.moraleAttack), armyGuard[defender]);

        public void GetArmyStatus(string nation, out int alive, out float morale, out float attackPercent)
        {
            int k = Id(nation);
            if (!InBattle(k))
            {
                alive = 0;
                morale = attackPercent = 0;
                return;
            }
            // Share one pass across all four flags and IMGUI layout/repaint passes.
            if (fieldedFrame != Time.frameCount)
            {
                CountFielded(troops, count, show ? show.Riders : null, fielded);
                fieldedFrame = Time.frameCount;
            }
            alive = fielded[k];
            morale = armyMorale[k];
            attackPercent = AttackPercent(morale, Settings.Current.moraleAttack);
        }

#if UNITY_EDITOR
        // Data-only checks. No live service, match, event, actor spawn or gift.
        public static void VerifyArmyStatus()
        {
            if(Bound(.4f,1,.12f)!=.12f || Bound(.7f,4,.08f)!=.08f ||
               Bound(.08f,0,.08f)!=0 || Bound(float.NaN,1,.12f)!=0 ||
               OrdinaryWeapon(3) || !OrdinaryWeapon(0) || !OrdinaryWeapon(1) || !OrdinaryWeapon(2))
                throw new System.Exception("Invalid timed attack bonus");
            var roster = new Fighter[] {
                new() { nation = 0, stamina = 1 },
                new() { nation = 1, stamina = 1, onWall = true },
                new() { nation = 2, stamina = 1, role = 2 },
                new() { nation = 3, stamina = 1, queued = true },
                new() { nation = 3, stamina = 1, behindDoor = true },
                new() { nation = 1, stamina = 1, absent = true },
                new() { nation = 0, stamina = 1, recover = 1 },
                new() { nation = 0, stamina = 0 },
                new() { nation = 2, stamina = 1, arrival = 1 },
                new() { nation = 3, stamina = 1 } // outside the active span
            };
            var mounted = new List<Rider> {
                new() { faction = 1, hp = 1, commander = true },
                new() { faction = 0, hp = 1 },
                new() { faction = 3, hp = 1, inside = true },
                new() { faction = 2, hp = 1, retired = true },
                new() { faction = 1, hp = 1, preview = true },
                new() { faction = 0, hp = 0 },
                new() { faction = 3, hp = 1, sally = true, entry = new() { delay = .75f } }
            };
            var totals = new int[4];
            void Expect(int q, int c, int y, int z)
            {
                if (totals[0] != q || totals[1] != c || totals[2] != y || totals[3] != z)
                    throw new System.Exception("Army status count mismatch");
            }
            CountFielded(roster, roster.Length - 1, mounted, totals);
            Expect(2, 2, 2, 0);
            mounted[^1].entry.delay = 0;
            CountFielded(roster, roster.Length - 1, mounted, totals);
            Expect(2, 2, 2, 1);
            mounted.RemoveAt(mounted.Count - 1);
            roster[1].onWall = false;
            roster[1].queued = true;
            roster[1].towerSide = -1;
            roster[1].recover = float.PositiveInfinity;
            roster[3].recover = float.PositiveInfinity; // a new arrival, not a survivor
            CountFielded(roster, roster.Length - 1, mounted, totals);
            Expect(2, 2, 2, 0);
            roster[1].towerSide = 0;
            roster[1].queued = false;
            roster[1].recover = 0;
            CountFielded(roster, roster.Length - 1, mounted, totals);
            Expect(2, 2, 2, 0);
            roster[1].queued = true;
            roster[1].towerSide = 1;
            roster[1].stamina = 0;
            roster[1].recover = float.PositiveInfinity;
            CountFielded(roster, roster.Length - 1, mounted, totals);
            Expect(2, 1, 2, 0);
            roster[3].recover = 0;
            roster[3].queued = false;
            roster[0].stamina = 0;
            mounted[0].hp = 0;
            CountFielded(roster, roster.Length - 1, mounted, totals);
            Expect(1, 0, 2, 1);
            CountFielded(roster, 0, null, totals);
            Expect(0, 0, 0, 0);

            void Check(float spirit, float cap, float expected)
            {
                float percent = AttackPercent(spirit, cap);
                if (Mathf.Abs(percent - expected) > .0001f ||
                    Mathf.Abs(ScaleDamage(2, percent) - (2 + .02f * expected)) > .0001f)
                    throw new System.Exception("Morale and displayed damage percent diverged");
            }
            Check(0, .1f, 0); Check(30, .1f, 3); Check(28, .1f, 2.8f);
            Check(100, .1f, 10); Check(-5, .1f, 0); Check(120, .9f, 25); Check(100, -.1f, 0);
            if (Mathf.Abs(ScaleDamage(10, 10, FieldGuard(12, .12f)) - 9.68f) > .0001f ||
                FieldGuard(12, .9f) != .12f || FieldGuard(12, -.1f) != 0 || FieldGuard(0, .12f) != 0 ||
                FieldGuard(12, float.NaN) != 0)
                throw new System.Exception("Protect only the target once while a field ward is active");
            VerifyFallenHeight();
            Debug.Log("[ArmyStatus] 6 roster, 7 morale, ward and wall/ground visibility checks passed");
        }
#endif
    }
}
