using System;
using System.Collections.Generic;
using System.Linq;
using CombatExtended;
using CombatExtended.AI;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace CE_MagazineFed
{
    internal static class CE_Reflection
    {
        private static readonly AccessTools.FieldRef<CompAmmoUser, int> lastReloadJobTickRef;
        private static readonly FastInvokeHandler doOutOfAmmoActionHandler;
        public static readonly System.Reflection.FieldInfo RgStanceField;

        static CE_Reflection()
        {
            var lastTickField = AccessTools.Field(typeof(CompAmmoUser), "_lastReloadJobTick");
            if (lastTickField != null)
            {
                lastReloadJobTickRef = AccessTools.FieldRefAccess<CompAmmoUser, int>(lastTickField);
            }

            var doOutOfAmmoMethod = AccessTools.Method(typeof(CompAmmoUser), "DoOutOfAmmoAction");
            if (doOutOfAmmoMethod != null)
            {
                doOutOfAmmoActionHandler = MethodInvoker.GetHandler(doOutOfAmmoMethod);
            }

            RgStanceField = AccessTools.Field(typeof(CompAmmoUser), "rgStance");
        }

        public static int GetLastReloadJobTick(CompAmmoUser comp)
        {
            return (comp != null && lastReloadJobTickRef != null) ? lastReloadJobTickRef(comp) : -1;
        }

        public static void SetLastReloadJobTick(CompAmmoUser comp, int tick)
        {
            if (comp != null && lastReloadJobTickRef != null)
            {
                lastReloadJobTickRef(comp) = tick;
            }
        }

        public static void InvokeDoOutOfAmmoAction(CompAmmoUser comp)
        {
            if (comp != null && doOutOfAmmoActionHandler != null)
            {
                doOutOfAmmoActionHandler(comp, Array.Empty<object>());
            }
        }

        public static Type GetRgStance() => RgStanceField?.GetValue(null) as Type;
    }

    // =========================================================================
    // 1. Shooting: sync mixed ammo order before shot & pop after shot
    // =========================================================================

    [HarmonyPatch(typeof(CompAmmoUser), nameof(CompAmmoUser.TryPrepareShot))]
    public static class Patch_CompAmmoUser_TryPrepareShot
    {
        public static void Prefix(CompAmmoUser __instance)
        {
            if (!MagazineUtility.IsManagedWeapon(__instance) || !MagazineUtility.ShouldUseMagazineSystem(__instance)) return;
            var cm = __instance.parent.TryGetComp<CompWeaponMagazine>();
            if (cm == null) return;
            cm.SyncFromCompAmmo();
            if (cm.loadedRounds.Count > 0 && cm.loadedRounds[0] != null)
            {
                __instance.CurrentAmmo = cm.loadedRounds[0];
            }
        }
    }

    [HarmonyPatch(typeof(CompAmmoUser), nameof(CompAmmoUser.Notify_ShotFired))]
    public static class Patch_CompAmmoUser_Notify_ShotFired
    {
        public static void Postfix(CompAmmoUser __instance, int ammoConsumedPerShot)
        {
            if (!MagazineUtility.IsManagedWeapon(__instance) || !MagazineUtility.ShouldUseMagazineSystem(__instance)) return;
            var cm = __instance.parent.TryGetComp<CompWeaponMagazine>();
            if (cm == null) return;
            cm.ConsumeFiredRounds(ammoConsumedPerShot <= 0 ? 1 : ammoConsumedPerShot);
        }
    }

    [HarmonyPatch(typeof(CompAmmoUser), nameof(CompAmmoUser.ResetAmmoCount))]
    public static class Patch_CompAmmoUser_ResetAmmoCount
    {
        public static void Postfix(CompAmmoUser __instance)
        {
            var cm = __instance.parent.TryGetComp<CompWeaponMagazine>();
            if (cm == null || !__instance.UseAmmo || !__instance.HasMagazine) return;
            cm.loadedRounds.Clear();
            AmmoDef fill = __instance.CurrentAmmo ?? __instance.SelectedAmmo ?? __instance.CurAmmoSet?.ammoTypes?.FirstOrDefault()?.ammo;
            if (fill != null)
            {
                for (int i = 0; i < __instance.CurMagCount; i++)
                {
                    cm.loadedRounds.Add(fill);
                }
            }
            if (MagazineUtility.IsMagazineFedWeapon(__instance))
            {
                cm.hasInsertedMagazine = __instance.CurMagCount > 0;
                cm.insertedMagAmmoSet = __instance.CurMagCount > 0 ? __instance.CurAmmoSet : null;
                cm.insertedMagCapacity = __instance.CurMagCount > 0 ? __instance.MagSize : 0;
                cm.insertedMagSourceWeaponDef = __instance.CurMagCount > 0 ? __instance.parent?.def : null;
            }
        }
    }

    // =========================================================================
    // 2. Ammo availability & FullMagazine checks for mag-fed and mixed weapons
    // =========================================================================

    [HarmonyPatch(typeof(CompAmmoUser), nameof(CompAmmoUser.HasAmmo), MethodType.Getter)]
    public static class Patch_CompAmmoUser_HasAmmo
    {
        public static bool Prefix(CompAmmoUser __instance, ref bool __result)
        {
            if (!MagazineUtility.IsMagazineFedWeapon(__instance) || !MagazineUtility.ShouldUseMagazineSystem(__instance))
            {
                return true;
            }
            Pawn holder = __instance.Holder;
            __result = MagazineUtility.HasLoadedMagazineInInventory(holder, __instance.CurAmmoSet, __instance.MagSize)
                       || MagazineUtility.CanFieldPackMagazine(holder, __instance);
            return false;
        }
    }

    [HarmonyPatch(typeof(CompAmmoUser), nameof(CompAmmoUser.MagsLeft), MethodType.Getter)]
    public static class Patch_CompAmmoUser_MagsLeft
    {
        public static bool Prefix(CompAmmoUser __instance, ref int __result)
        {
            if (!MagazineUtility.IsMagazineFedWeapon(__instance) || !MagazineUtility.ShouldUseMagazineSystem(__instance))
            {
                return true;
            }
            __result = MagazineUtility.TotalRoundsInInventoryMagazines(__instance.Holder, __instance.CurAmmoSet, __instance.MagSize);
            return false;
        }
    }

    [HarmonyPatch(typeof(CompAmmoUser), nameof(CompAmmoUser.MagsLeftReadOnly), MethodType.Getter)]
    public static class Patch_CompAmmoUser_MagsLeftReadOnly
    {
        public static bool Prefix(CompAmmoUser __instance, ref int __result)
        {
            if (!MagazineUtility.IsMagazineFedWeapon(__instance) || !MagazineUtility.ShouldUseMagazineSystem(__instance))
            {
                return true;
            }
            __result = MagazineUtility.TotalRoundsInInventoryMagazines(__instance.Holder, __instance.CurAmmoSet, __instance.MagSize);
            return false;
        }
    }

    [HarmonyPatch(typeof(CompAmmoUser), nameof(CompAmmoUser.MagsLeftSameTypeReadOnly), MethodType.Getter)]
    public static class Patch_CompAmmoUser_MagsLeftSameTypeReadOnly
    {
        public static bool Prefix(CompAmmoUser __instance, ref int __result)
        {
            if (!MagazineUtility.IsMagazineFedWeapon(__instance) || !MagazineUtility.ShouldUseMagazineSystem(__instance))
            {
                return true;
            }
            AmmoDef curAmmo = __instance.CurrentAmmo ?? __instance.SelectedAmmo;
            int inMags = MagazineUtility.CountRoundsOfDefInInventoryMagazines(__instance.Holder, __instance.CurAmmoSet, __instance.MagSize, curAmmo);
            if (inMags == 0 && curAmmo != null && MagazineUtility.CanFieldPackMagazine(__instance.Holder, __instance))
            {
                inMags = MagazineUtility.CountLooseAmmoInInventory(__instance.Holder, curAmmo);
            }
            __result = inMags;
            return false;
        }
    }

    [HarmonyPatch(typeof(CompAmmoUser), nameof(CompAmmoUser.FullMagazine), MethodType.Getter)]
    public static class Patch_CompAmmoUser_FullMagazine
    {
        public static bool Prefix(CompAmmoUser __instance, ref bool __result)
        {
            if (!MagazineUtility.IsManagedWeapon(__instance) || !MagazineUtility.ShouldUseMagazineSystem(__instance))
            {
                return true;
            }
            // Mixed magazines / mixed single-load tubes can have CurrentAmmo != SelectedAmmo while completely full!
            __result = __instance.HasMagazine && __instance.CurMagCount >= __instance.MagSize;
            return false;
        }
    }

    // =========================================================================
    // 3. Unloading: eject magazine intact (mag-fed) OR unload mixed rounds accurately (single-load)
    // =========================================================================

    [HarmonyPatch(typeof(CompAmmoUser), nameof(CompAmmoUser.TryUnload), new[] { typeof(Thing), typeof(bool) }, new[] { ArgumentType.Out, ArgumentType.Normal })]
    public static class Patch_CompAmmoUser_TryUnload
    {
        public static bool Prefix(CompAmmoUser __instance, out Thing droppedAmmo, bool forceUnload, ref bool __result)
        {
            droppedAmmo = null;
            var cm = __instance.parent?.TryGetComp<CompWeaponMagazine>();
            if (cm == null) return true;

            bool unheldManagedWeapon = __instance.Holder == null
                && __instance.turret == null
                && !(__instance.parent is Building_AutoloaderCE);

            if (!unheldManagedWeapon && !MagazineUtility.ShouldUseMagazineSystem(__instance))
            {
                return true;
            }

            // Case A: Magazine-fed weapon -> eject physical magazine intact!
            if (MagazineUtility.IsMagazineFedWeapon(__instance))
            {
                if (!__instance.HasMagazine || (__instance.Holder == null && __instance.parent.MapHeld == null))
                {
                    __result = false;
                    return false;
                }
                if (!cm.hasInsertedMagazine && __instance.CurMagCount <= 0)
                {
                    __result = false;
                    return false;
                }
                Thing_CEMagazine ejected = cm.EjectInsertedMagazine(__instance.Holder);
                droppedAmmo = ejected;
                __result = ejected != null;
                return false;
            }

            // Case B: Single-load multi-capacity weapon -> unload every distinct AmmoDef in loadedRounds accurately
            if (MagazineUtility.IsSingleLoadMultiCapacityWeapon(__instance))
            {
                if (!__instance.HasMagazine || (__instance.Holder == null && __instance.parent.MapHeld == null))
                {
                    __result = false;
                    return false;
                }
                if (!__instance.UseAmmo || __instance.CurMagCount == 0)
                {
                    __result = true;
                    return false;
                }
                if (!forceUnload && __instance.turret == null)
                {
                    // During normal top-up reload, do NOT unload existing shells from pump shotgun tube!
                    __result = true;
                    return false;
                }

                cm.SyncFromCompAmmo();
                var counts = new Dictionary<AmmoDef, int>();
                for (int i = 0; i < cm.loadedRounds.Count; i++)
                {
                    var ad = cm.loadedRounds[i];
                    if (ad == null) continue;
                    if (counts.TryGetValue(ad, out int cur)) counts[ad] = cur + 1;
                    else counts[ad] = 1;
                }
                cm.loadedRounds.Clear();
                __instance.CurMagCount = 0;

                foreach (var kv in counts)
                {
                    if (__instance.Holder != null)
                    {
                        MagazineUtility.AddOrDropLooseAmmo(__instance.Holder, kv.Key, kv.Value);
                    }
                    else if (__instance.parent.MapHeld != null)
                    {
                        int rem = kv.Value;
                        while (rem > 0)
                        {
                            int stack = Math.Min(rem, kv.Key.stackLimit);
                            Thing t = ThingMaker.MakeThing(kv.Key);
                            t.stackCount = stack;
                            if (GenPlace.TryPlaceThing(t, __instance.parent.PositionHeld, __instance.parent.MapHeld, ThingPlaceMode.Near, out Thing placed) && droppedAmmo == null)
                            {
                                droppedAmmo = placed;
                            }
                            rem -= stack;
                        }
                    }
                }
                __result = true;
                return false;
            }

            return true;
        }
    }

    // =========================================================================
    // 4. Reload Dispatch: Mag Swap vs Field-Pack (Requirement A4) vs Single-Load Plan (#5)
    // =========================================================================

    [HarmonyPatch(typeof(CompAmmoUser), nameof(CompAmmoUser.TryMakeReloadJob))]
    public static class Patch_CompAmmoUser_TryMakeReloadJob
    {
        public static bool Prefix(CompAmmoUser __instance, ref Job __result)
        {
            if (!MagazineUtility.IsMagazineFedWeapon(__instance) || !MagazineUtility.ShouldUseMagazineSystem(__instance))
            {
                return true;
            }
            Pawn holder = __instance.Holder;
            if (holder == null)
            {
                __result = null;
                return false;
            }

            if (holder.Faction != Faction.OfPlayer)
            {
                MagazineUtility.EnsureNpcWeaponMagazinesPacked(holder, __instance.parent);
            }

            var cm = __instance.parent.TryGetComp<CompWeaponMagazine>();
            Thing_CEMagazine chosen = cm?.pendingSelectedMag;
            if (chosen != null && (chosen.Destroyed || chosen.IsEmpty || holder.inventory?.innerContainer == null || !holder.inventory.innerContainer.Contains(chosen)))
            {
                chosen = null;
            }
            if (chosen == null)
            {
                chosen = MagazineUtility.FindBestLoadedMagazine(holder, __instance, minLoadedCountExclusive: 0);
            }

            if (chosen != null)
            {
                __result = JobMaker.MakeJob(CEMF_DefOf.CEMF_ReloadMagazine, holder, __instance.parent, chosen);
                return false;
            }

            // No loaded magazine available -> if loose ammo + magazine shell exist, use slow field-packing (A4)!
            if (MagazineUtility.CanFieldPackMagazine(holder, __instance))
            {
                __result = JobMaker.MakeJob(CEMF_DefOf.CEMF_FieldPackAndReload, holder, __instance.parent);
                return false;
            }

            __result = null;
            return false;
        }
    }

    [HarmonyPatch(typeof(CompAmmoUser), nameof(CompAmmoUser.TryStartReload))]
    public static class Patch_CompAmmoUser_TryStartReload
    {
        public static bool Prefix(CompAmmoUser __instance)
        {
            if (!MagazineUtility.IsMagazineFedWeapon(__instance) || !MagazineUtility.ShouldUseMagazineSystem(__instance))
            {
                return true;
            }

            var cm = __instance.parent.TryGetComp<CompWeaponMagazine>();
            bool wantEjectOnly = false;
            if (cm != null && cm.pendingEjectOnly)
            {
                wantEjectOnly = true;
                cm.pendingEjectOnly = false;
            }

            Pawn wielder = __instance.Wielder;
            if (wielder == null || !__instance.IsEquippedGun)
            {
                if (cm != null)
                {
                    cm.pendingSelectedMag = null;
                    cm.pendingManualMagChoice = false;
                }
                return false;
            }
            if (wielder.jobs?.curDriver is IJobDriver_Tactical)
            {
                if (cm != null)
                {
                    cm.pendingSelectedMag = null;
                    cm.pendingManualMagChoice = false;
                }
                return false;
            }
            Type rgStance = CE_Reflection.GetRgStance();
            if (rgStance != null && wielder.stances?.curStance != null && wielder.stances.curStance.GetType() == rgStance)
            {
                if (cm != null)
                {
                    cm.pendingSelectedMag = null;
                    cm.pendingManualMagChoice = false;
                }
                return false;
            }

            JobDef curDef = wielder.jobs?.curJob?.def;
            if (curDef == CEMF_DefOf.CEMF_ReloadMagazine || curDef == CEMF_DefOf.CEMF_FieldPackAndReload || curDef == CE_JobDefOf.ReloadWeapon)
            {
                if (cm != null)
                {
                    cm.pendingSelectedMag = null;
                    cm.pendingManualMagChoice = false;
                }
                return false;
            }

            int lastTick = CE_Reflection.GetLastReloadJobTick(__instance);
            if (lastTick == GenTicks.TicksGame)
            {
                if (cm != null)
                {
                    cm.pendingSelectedMag = null;
                    cm.pendingManualMagChoice = false;
                }
                return false;
            }

            if (wantEjectOnly)
            {
                if (cm == null || (!cm.hasInsertedMagazine && __instance.CurMagCount <= 0)) return false;
                cm.pendingManualMagChoice = false;

                Job ejectJob = JobMaker.MakeJob(CEMF_DefOf.CEMF_ReloadMagazine, wielder, __instance.parent);
                ejectJob.count = 1;
                CE_Reflection.SetLastReloadJobTick(__instance, GenTicks.TicksGame);
                ejectJob.playerForced = true;
                MoveWhileReloadUtility.StartJobPreservingMove(wielder, ejectJob, useOrderedJob: false);
                return false;
            }

            if (!__instance.HasAmmo)
            {
                if (cm != null)
                {
                    cm.pendingSelectedMag = null;
                    cm.pendingManualMagChoice = false;
                }
                CE_Reflection.InvokeDoOutOfAmmoAction(__instance);
                return false;
            }

            Job job = __instance.TryMakeReloadJob();
            if (job != null)
            {
                CE_Reflection.SetLastReloadJobTick(__instance, GenTicks.TicksGame);
                job.playerForced = wielder.Faction == Faction.OfPlayer && wielder.Drafted;
                MoveWhileReloadUtility.StartJobPreservingMove(wielder, job, useOrderedJob: false, cancelBusyStances: false);
            }
            if (cm != null)
            {
                cm.pendingSelectedMag = null;
                cm.pendingManualMagChoice = false;
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(CompAmmoUser), nameof(CompAmmoUser.TryFindAmmoInInventory))]
    public static class Patch_CompAmmoUser_TryFindAmmoInInventory
    {
        public static bool Prefix(CompAmmoUser __instance, out Thing ammoThing, ref bool __result)
        {
            ammoThing = null;
            if (!MagazineUtility.ShouldUseMagazineSystem(__instance)) return true;

            // Mag-fed weapons NEVER load loose bullets directly!
            if (MagazineUtility.IsMagazineFedWeapon(__instance))
            {
                __result = false;
                return false;
            }

            // Single-load multi-capacity weapons (e.g. pump shotgun): pick exact next planned shell!
            if (MagazineUtility.IsSingleLoadMultiCapacityWeapon(__instance))
            {
                Pawn holder = __instance.Holder;
                var compInv = __instance.CompInventory;
                var cm = __instance.parent.TryGetComp<CompWeaponMagazine>();
                if (holder == null || compInv == null || cm == null) return true;

                if (cm.TryGetNextSingleLoadPlannedAmmo(holder, out AmmoDef desired, out _))
                {
                    var ammoList = compInv.ammoList;
                    for (int i = 0; i < ammoList.Count; i++)
                    {
                        if (ammoList[i].def == desired && ammoList[i].stackCount > 0)
                        {
                            ammoThing = ammoList[i];
                            __instance.SelectedAmmo = desired;
                            __result = true;
                            return false;
                        }
                    }
                }

                // Fallback: honor SelectedAmmo first if available, then any compatible loose ammo in inventory
                if (__instance.SelectedAmmo != null)
                {
                    for (int i = 0; i < compInv.ammoList.Count; i++)
                    {
                        if (compInv.ammoList[i].def == __instance.SelectedAmmo && compInv.ammoList[i].stackCount > 0)
                        {
                            ammoThing = compInv.ammoList[i];
                            __result = true;
                            return false;
                        }
                    }
                }
                foreach (var al in __instance.CurAmmoSet.ammoTypes)
                {
                    for (int i = 0; i < compInv.ammoList.Count; i++)
                    {
                        if (compInv.ammoList[i].def == al.ammo && compInv.ammoList[i].stackCount > 0)
                        {
                            ammoThing = compInv.ammoList[i];
                            __instance.SelectedAmmo = al.ammo;
                            __result = true;
                            return false;
                        }
                    }
                }
                __result = false;
                return false;
            }

            return true;
        }
    }

    [HarmonyPatch(typeof(CompAmmoUser), nameof(CompAmmoUser.LoadAmmo))]
    public static class Patch_CompAmmoUser_LoadAmmo
    {
        public static bool Prefix(CompAmmoUser __instance, Thing ammo, bool emptyMag)
        {
            if (!MagazineUtility.ShouldUseMagazineSystem(__instance)) return true;

            if (MagazineUtility.IsMagazineFedWeapon(__instance))
            {
                // Block direct loose-ammo insertion into magazine-fed weapons
                return false;
            }

            // Single-load multi-capacity weapons (e.g. pump shotgun): insert round into exact firing-order slot!
            if (MagazineUtility.IsSingleLoadMultiCapacityWeapon(__instance))
            {
                Pawn holder = __instance.Holder;
                var cm = __instance.parent.TryGetComp<CompWeaponMagazine>();
                if (holder == null || cm == null) return true;

                cm.SyncFromCompAmmo();
                if (cm.loadedRounds.Count >= __instance.MagSize) return false;

                bool fromInv = false;
                Thing ammoThing = ammo;
                if (ammoThing == null)
                {
                    if (!__instance.TryFindAmmoInInventory(out ammoThing))
                    {
                        CE_Reflection.InvokeDoOutOfAmmoAction(__instance);
                        return false;
                    }
                    fromInv = true;
                }

                AmmoDef loadedDef = ammoThing.def as AmmoDef;
                if (loadedDef == null) return true;

                bool insertAtFront = false;
                if (cm.TryGetNextSingleLoadPlannedAmmo(holder, out AmmoDef planned, out bool front) && planned == loadedDef)
                {
                    insertAtFront = front;
                }

                // Consume 1 shell
                if (ammoThing.stackCount > 1)
                {
                    ammoThing.stackCount--;
                }
                else
                {
                    if (fromInv || ammoThing.holdingOwner != null)
                    {
                        ammoThing.holdingOwner?.Remove(ammoThing);
                    }
                    if (!ammoThing.Destroyed)
                    {
                        ammoThing.Destroy(DestroyMode.Vanish);
                    }
                }

                if (insertAtFront)
                {
                    cm.loadedRounds.Insert(0, loadedDef);
                }
                else
                {
                    cm.loadedRounds.Add(loadedDef);
                }

                cm.PushToCompAmmo();
                __instance.CompInventory?.UpdateInventory();

                if (__instance.parent.def.soundInteract != null && holder.MapHeld != null)
                {
                    __instance.parent.def.soundInteract.PlayOneShot(new TargetInfo(holder.PositionHeld, holder.MapHeld));
                }
                return false;
            }

            return true;
        }
    }

    // =========================================================================
    // 5. JobGiver_CheckReload: use loaded magazines for opportunistic & auto reload
    // =========================================================================

    [HarmonyPatch(typeof(JobGiver_CheckReload), nameof(JobGiver_CheckReload.TryGiveJob))]
    public static class Patch_JobGiver_CheckReload_TryGiveJob
    {
        public static bool Prefix(Pawn pawn, ref Job __result)
        {
            if (pawn == null || !MagazineUtility.ShouldUseMagazineSystem(pawn)) return true;

            var weapons = new List<ThingWithComps>();
            ThingWithComps primary = pawn.equipment?.Primary;
            CompAmmoUser primaryComp = primary?.TryGetComp<CompAmmoUser>();

            if (pawn.Drafted)
            {
                if (primaryComp == null || !MagazineUtility.IsMagazineFedWeapon(primaryComp))
                {
                    return true;
                }
                if (!primaryComp.IsOpportunisticReloadActive)
                {
                    __result = null;
                    return false;
                }
                if (Find.TickManager.TicksGame - pawn.LastAttackTargetTick < primaryComp.MinimalTicksAfterFight)
                {
                    __result = null;
                    return false;
                }
                if (pawn.Map != null)
                {
                    foreach (Pawn other in pawn.Map.mapPawns.AllPawnsSpawned)
                    {
                        if (!other.Downed && !other.Dead
                            && other.Position.InHorDistOf(pawn.Position, primaryComp.SafeDistanceToReload)
                            && !other.IsPsychologicallyInvisible()
                            && other.HostileTo(pawn))
                        {
                            __result = null;
                            return false;
                        }
                    }
                }
                weapons.Add(primary);
            }
            else
            {
                if (primaryComp != null && MagazineUtility.IsManagedWeapon(primaryComp))
                {
                    weapons.Add(primary);
                }
                var compInv = pawn.TryGetComp<CompInventory>();
                if (compInv != null)
                {
                    foreach (var w in compInv.rangedWeaponList)
                    {
                        var ca = w.TryGetComp<CompAmmoUser>();
                        if (MagazineUtility.IsManagedWeapon(ca) && !weapons.Contains(w))
                        {
                            weapons.Add(w);
                        }
                    }
                }
            }

            // Only override if pawn actually has a mag-fed weapon to check; single-load weapons can run vanilla CheckReload cleanly
            bool anyMagFed = weapons.Any(w => MagazineUtility.IsMagazineFedWeapon(w.TryGetComp<CompAmmoUser>()));
            if (!anyMagFed) return true;

            for (int i = 0; i < weapons.Count; i++)
            {
                ThingWithComps weapon = weapons[i];
                var ca = weapon.TryGetComp<CompAmmoUser>();
                if (ca == null) continue;

                if (MagazineUtility.IsMagazineFedWeapon(ca))
                {
                    if ((Controller.settings.OpportunisticReloadMode == OpportunisticReloadMode.Any
                        || (Controller.settings.OpportunisticReloadMode == OpportunisticReloadMode.DraftedOnly && pawn.Drafted))
                        && ca.CurMagCount > ca.TryReloadOn)
                    {
                        continue;
                    }

                    if (ca.CurMagCount < ca.MagSize)
                    {
                        if (pawn.Faction != Faction.OfPlayer)
                        {
                            MagazineUtility.EnsureNpcWeaponMagazinesPacked(pawn, weapon);
                        }
                        var bestMag = MagazineUtility.FindBestLoadedMagazine(pawn, ca, minLoadedCountExclusive: ca.CurMagCount);
                        if (bestMag != null)
                        {
                            __result = JobMaker.MakeJob(CEMF_DefOf.CEMF_ReloadMagazine, pawn, weapon, bestMag);
                            return false;
                        }
                        if (ca.CurMagCount <= 0 && MagazineUtility.CanFieldPackMagazine(pawn, ca))
                        {
                            __result = JobMaker.MakeJob(CEMF_DefOf.CEMF_FieldPackAndReload, pawn, weapon);
                            return false;
                        }
                    }
                }
                else if (MagazineUtility.IsSingleLoadMultiCapacityWeapon(ca))
                {
                    if (ca.CurMagCount < ca.MagSize && ca.TryFindAmmoInInventory(out _))
                    {
                        __result = ca.TryMakeReloadJob();
                        return false;
                    }
                }
            }

            // If any unmanaged (e.g. single-shot or VanillaCE) weapon in inventory still needs reloading, let vanilla CheckReload handle it
            if (!pawn.Drafted)
            {
                var compInv = pawn.TryGetComp<CompInventory>();
                if (compInv != null)
                {
                    for (int i = 0; i < compInv.rangedWeaponList.Count; i++)
                    {
                        var ca = compInv.rangedWeaponList[i].TryGetComp<CompAmmoUser>();
                        if (ca != null && !MagazineUtility.IsManagedWeapon(ca) && ca.CurMagCount < ca.MagSize && ca.HasAmmo)
                        {
                            return true;
                        }
                    }
                }
            }

            __result = null;
            return false;
        }
    }

    [HarmonyPatch(typeof(JobGiver_CheckReload), nameof(JobGiver_CheckReload.GetPriority))]
    public static class Patch_JobGiver_CheckReload_GetPriority
    {
        public static bool Prefix(Pawn pawn, ref float __result)
        {
            if (pawn == null || pawn.Drafted || !MagazineUtility.ShouldUseMagazineSystem(pawn)) return true;

            var weapons = MagazineUtility.GetManagedWeapons(pawn);
            bool anyMagFed = weapons.Any(w => MagazineUtility.IsMagazineFedWeapon(w.TryGetComp<CompAmmoUser>()));
            if (!anyMagFed) return true;

            for (int i = 0; i < weapons.Count; i++)
            {
                var ca = weapons[i].TryGetComp<CompAmmoUser>();
                if (ca == null) continue;
                if (MagazineUtility.IsMagazineFedWeapon(ca))
                {
                    if (Controller.settings.OpportunisticReloadMode == OpportunisticReloadMode.Any
                        && ca.CurMagCount > ca.TryReloadOn)
                    {
                        continue;
                    }

                    if (ca.CurMagCount < ca.MagSize)
                    {
                        var bestMag = MagazineUtility.FindBestLoadedMagazine(pawn, ca, minLoadedCountExclusive: ca.CurMagCount);
                        if (bestMag != null)
                        {
                            __result = 9.1f;
                            return false;
                        }
                        if (pawn.Faction != Faction.OfPlayer
                            && MagazineUtility.GetMagazinesInInventory(pawn, ca.CurAmmoSet, ca.MagSize).Count == 0
                            && MagazineUtility.CountCompatibleLooseAmmoInInventory(pawn, ca.CurAmmoSet) > ca.CurMagCount)
                        {
                            // Read-only probe matching EnsureNpcWeaponMagazinesPacked in TryGiveJob
                            __result = 9.1f;
                            return false;
                        }
                        if (ca.CurMagCount <= 0 && MagazineUtility.CanFieldPackMagazine(pawn, ca))
                        {
                            __result = 9.1f;
                            return false;
                        }
                    }
                }
                else if (MagazineUtility.IsSingleLoadMultiCapacityWeapon(ca))
                {
                    if (ca.CurMagCount < ca.MagSize && ca.TryFindAmmoInInventory(out _))
                    {
                        __result = 9.1f;
                        return false;
                    }
                }
            }

            var compInv = pawn.TryGetComp<CompInventory>();
            if (compInv != null)
            {
                for (int i = 0; i < compInv.rangedWeaponList.Count; i++)
                {
                    var ca = compInv.rangedWeaponList[i].TryGetComp<CompAmmoUser>();
                    if (ca != null && !MagazineUtility.IsManagedWeapon(ca) && ca.CurMagCount < ca.MagSize && ca.HasAmmo)
                    {
                        return true;
                    }
                }
            }

            __result = 0f;
            return false;
        }
    }

    // =========================================================================
    // 6. UI Integration: Command_Reload menu, GizmoAmmoStatus strip, Manage Gizmo
    // =========================================================================

    [HarmonyPatch(typeof(Command_Reload), "BuildAmmoOptions")]
    public static class Patch_Command_Reload_BuildAmmoOptions
    {
        private static List<CompAmmoUser> GetSelectedCompatibleMagFedComps(CompAmmoUser primaryCa)
        {
            var result = new List<CompAmmoUser>();
            if (primaryCa != null) result.Add(primaryCa);

            var selPawns = Find.Selector?.SelectedPawns;
            if (selPawns == null || selPawns.Count <= 1 || primaryCa?.CurAmmoSet == null) return result;

            for (int i = 0; i < selPawns.Count; i++)
            {
                Pawn p = selPawns[i];
                if (p == null || p.Dead || p == primaryCa.Wielder) continue;
                if (!MagazineUtility.ShouldUseMagazineSystem(p)) continue;

                var otherCa = p.equipment?.Primary?.TryGetComp<CompAmmoUser>();
                if (otherCa == null || result.Contains(otherCa)) continue;
                if (!MagazineUtility.IsMagazineFedWeapon(otherCa)) continue;
                if (MagazineUtility.AreAmmoSetsEquivalent(otherCa.CurAmmoSet, primaryCa.CurAmmoSet) && otherCa.MagSize == primaryCa.MagSize)
                {
                    result.Add(otherCa);
                }
            }
            return result;
        }

        private static List<CompAmmoUser> GetSelectedCompatibleSingleLoadComps(CompAmmoUser primaryCa)
        {
            var result = new List<CompAmmoUser>();
            if (primaryCa != null) result.Add(primaryCa);

            var selPawns = Find.Selector?.SelectedPawns;
            if (selPawns == null || selPawns.Count <= 1 || primaryCa?.CurAmmoSet == null) return result;

            for (int i = 0; i < selPawns.Count; i++)
            {
                Pawn p = selPawns[i];
                if (p == null || p.Dead || p == primaryCa.Wielder) continue;
                if (!MagazineUtility.ShouldUseMagazineSystem(p)) continue;

                var otherCa = p.equipment?.Primary?.TryGetComp<CompAmmoUser>();
                if (otherCa == null || result.Contains(otherCa)) continue;
                if (!MagazineUtility.IsSingleLoadMultiCapacityWeapon(otherCa)) continue;
                if (MagazineUtility.AreAmmoSetsEquivalent(otherCa.CurAmmoSet, primaryCa.CurAmmoSet))
                {
                    result.Add(otherCa);
                }
            }
            return result;
        }

        public static bool Prefix(Command_Reload __instance, ref List<FloatMenuOption> __result)
        {
            CompAmmoUser ca = __instance.compAmmo;
            if (ca == null || !MagazineUtility.ShouldUseMagazineSystem(ca)) return true;

            bool isMagFed = MagazineUtility.IsMagazineFedWeapon(ca);
            bool isSingleLoad = !isMagFed && MagazineUtility.IsSingleLoadMultiCapacityWeapon(ca);
            if (!isMagFed && !isSingleLoad) return true;

            Pawn wielder = ca.Wielder;
            var cm = ca.parent.TryGetComp<CompWeaponMagazine>();
            var options = new List<FloatMenuOption>();

            if (wielder != null && isSingleLoad)
            {
                var groupComps = GetSelectedCompatibleSingleLoadComps(ca);
                bool canAct = !wielder.Dead && !wielder.Downed && !wielder.InMentalState;

                var ammoOrder = new List<AmmoDef>();
                var ammoTotals = new Dictionary<AmmoDef, int>();
                if (ca.CurAmmoSet?.ammoTypes != null)
                {
                    for (int i = 0; i < ca.CurAmmoSet.ammoTypes.Count; i++)
                    {
                        AmmoDef ad = ca.CurAmmoSet.ammoTypes[i]?.ammo;
                        if (ad == null || ammoTotals.ContainsKey(ad)) continue;
                        int total = 0;
                        for (int g = 0; g < groupComps.Count; g++)
                        {
                            Pawn gw = groupComps[g].Wielder;
                            if (gw != null && !gw.Dead)
                            {
                                total += MagazineUtility.CountLooseAmmoInInventory(gw, ad);
                            }
                        }
                        if (total > 0)
                        {
                            ammoOrder.Add(ad);
                            ammoTotals[ad] = total;
                        }
                    }
                }

                if (ammoOrder.Count > 0)
                {
                    for (int i = 0; i < ammoOrder.Count; i++)
                    {
                        AmmoDef capturedAmmo = ammoOrder[i];
                        int totalCount = ammoTotals[capturedAmmo];
                        string shortName = MagazineUtility.GetShortAmmoLabel(capturedAmmo);
                        bool isActive = cm != null && cm.tempSingleLoadAmmo == capturedAmmo;
                        string label = isActive
                            ? "CEMF_Menu_SwitchSingleLoadAmmoActive".Translate(shortName, totalCount)
                            : "CEMF_Menu_SwitchSingleLoadAmmo".Translate(shortName, totalCount);

                        options.Add(new FloatMenuOption(label, canAct ? () =>
                        {
                            for (int g = 0; g < groupComps.Count; g++)
                            {
                                var gCa = groupComps[g];
                                Pawn gw = gCa.Wielder;
                                if (gw == null || gw.Dead || gw.Downed || gw.InMentalState) continue;
                                if (MagazineUtility.CountLooseAmmoInInventory(gw, capturedAmmo) <= 0) continue;

                                var gCm = gCa.parent?.TryGetComp<CompWeaponMagazine>();
                                if (gCm == null) continue;

                                gCm.SyncFromCompAmmo();
                                gCm.tempSingleLoadAmmo = capturedAmmo;
                                gCa.SelectedAmmo = capturedAmmo;

                                bool fullWithDifferentAmmo = gCa.CurMagCount >= gCa.MagSize && gCm.loadedRounds.Any(r => r != capturedAmmo);
                                if (fullWithDifferentAmmo)
                                {
                                    gCa.TryUnload(out _, forceUnload: true);
                                    gCa.TryStartReload();
                                }
                                else if (gCa.CurMagCount < gCa.MagSize)
                                {
                                    gCa.TryStartReload();
                                }
                            }
                        } : (Action)null, capturedAmmo));
                    }
                }
                else
                {
                    options.Add(new FloatMenuOption("CEMF_Menu_NoLooseAmmo".Translate(), null));
                }

                bool anyOverrideActive = groupComps.Any(g => g.parent?.TryGetComp<CompWeaponMagazine>()?.tempSingleLoadAmmo != null);
                if (anyOverrideActive)
                {
                    var mgr = GameComponent_MagazineManager.Instance;
                    var primaryCfg = mgr?.GetOrCreateConfig(wielder, ca);
                    string planSummary = primaryCfg?.GetPlan(0)?.GetCompactSummary() ?? "";
                    options.Add(new FloatMenuOption("CEMF_Menu_RestoreSingleLoadPlan".Translate(planSummary), canAct ? () =>
                    {
                        for (int g = 0; g < groupComps.Count; g++)
                        {
                            var gCa = groupComps[g];
                            Pawn gw = gCa.Wielder;
                            if (gw == null || gw.Dead || gw.Downed || gw.InMentalState) continue;
                            var gCm = gCa.parent?.TryGetComp<CompWeaponMagazine>();
                            if (gCm == null) continue;

                            gCm.ClearTempSingleLoadAmmo();
                            gCm.SyncFromCompAmmo();

                            var gCfg = mgr?.GetOrCreateConfig(gw, gCa);
                            var plan = gCfg?.GetPlan(0);
                            if (plan == null || plan.MatchesExactly(gCm.loadedRounds)) continue;

                            if (MagazineUtility.CanRestoreSingleLoadWeapon(gw, gCa, gCm, plan, includeStockpile: false))
                            {
                                if (MagazineUtility.AnalyzeSingleLoadRestore(gCm.loadedRounds, plan, out int frontMismatch, out _, out _) && frontMismatch > 0)
                                {
                                    MagazineUtility.EjectFrontRoundsForSingleLoad(gw, gCa, gCm, frontMismatch);
                                }
                                if (gCa.CurMagCount < gCa.MagSize)
                                {
                                    gCa.TryStartReload();
                                }
                            }
                        }
                    } : (Action)null));
                }

                if (groupComps.Any(g => g.CurMagCount > 0))
                {
                    options.Add(new FloatMenuOption("CEMF_Menu_UnloadWeapon".Translate(), canAct ? () =>
                    {
                        for (int g = 0; g < groupComps.Count; g++)
                        {
                            var gCa = groupComps[g];
                            Pawn gw = gCa.Wielder;
                            if (gw == null || gw.Dead || gw.Downed || gw.InMentalState) continue;
                            if (gCa.CurMagCount > 0)
                            {
                                gCa.TryUnload(out _, forceUnload: true);
                            }
                        }
                    } : (Action)null));
                }

                options.Add(new FloatMenuOption("CEMF_Menu_OpenManager".Translate(), () =>
                {
                    Find.WindowStack.Add(new Window_MagazineManager(wielder, ca.parent));
                }));

                __result = options;
                return false;
            }

            if (wielder != null)
            {
                var loadedMags = MagazineUtility.GetLoadedMagazinesInInventory(wielder, ca.CurAmmoSet, ca.MagSize);
                if (loadedMags.Count > 0)
                {
                    for (int i = 0; i < loadedMags.Count; i++)
                    {
                        Thing_CEMagazine mag = loadedMags[i];
                        string summary = mag.GetCompactAmmoSummary();
                        string label = mag.preferredPlanIndex >= 0
                            ? "CEMF_Menu_InsertMag".Translate(mag.preferredPlanIndex + 1, mag.LoadedCount, mag.capacity, summary)
                            : "CEMF_Menu_InsertLooseMag".Translate(mag.LoadedCount, mag.capacity, summary);
                        var selectedComp = MagazineUtility.ResolveMagazineComposition(wielder, mag);
                        options.Add(new FloatMenuOption(label, () =>
                        {
                            var groupComps = GetSelectedCompatibleMagFedComps(ca);
                            for (int g = 0; g < groupComps.Count; g++)
                            {
                                var gCa = groupComps[g];
                                var gCm = gCa.parent?.TryGetComp<CompWeaponMagazine>();
                                if (gCa == ca)
                                {
                                    if (gCm != null)
                                    {
                                        gCm.pendingSelectedMag = mag;
                                        gCm.pendingManualMagChoice = true;
                                    }
                                }
                                else if (gCa.Wielder != null && gCm != null)
                                {
                                    var peerPick = MagazineUtility.FindBestLoadedMagazine(gCa.Wielder, gCa.CurAmmoSet, gCa.MagSize, selectedComp, minLoadedCountExclusive: 0);
                                    if (peerPick == null && mag.preferredPlanIndex >= 0)
                                    {
                                        var peerMags = MagazineUtility.GetLoadedMagazinesInInventory(gCa.Wielder, gCa.CurAmmoSet, gCa.MagSize);
                                        peerPick = peerMags.Find(m => m.preferredPlanIndex == mag.preferredPlanIndex);
                                    }
                                    gCm.pendingSelectedMag = peerPick;
                                    gCm.pendingManualMagChoice = peerPick != null;
                                }
                                gCa.TryStartReload();
                            }
                        }));
                    }
                }
                else if (MagazineUtility.CanFieldPackMagazine(wielder, ca))
                {
                    options.Add(new FloatMenuOption("CEMF_Menu_FieldPack".Translate(), () =>
                    {
                        var groupComps = GetSelectedCompatibleMagFedComps(ca);
                        for (int g = 0; g < groupComps.Count; g++)
                        {
                            var gCm = groupComps[g].parent?.TryGetComp<CompWeaponMagazine>();
                            if (gCm != null) gCm.pendingManualMagChoice = false;
                            groupComps[g].TryStartReload();
                        }
                    }));
                }
                else
                {
                    options.Add(new FloatMenuOption("CEMF_Menu_NoMagOrAmmo".Translate(), null));
                }

                if (cm != null && (cm.hasInsertedMagazine || ca.CurMagCount > 0))
                {
                    bool canAct = !wielder.Dead && !wielder.Downed && !wielder.InMentalState;
                    options.Add(new FloatMenuOption("CEMF_Menu_EjectMag".Translate(), canAct ? () =>
                    {
                        var groupComps = GetSelectedCompatibleMagFedComps(ca);
                        for (int g = 0; g < groupComps.Count; g++)
                        {
                            var gCa = groupComps[g];
                            var gCm = gCa.parent?.TryGetComp<CompWeaponMagazine>();
                            if (gCm != null && (gCm.hasInsertedMagazine || gCa.CurMagCount > 0))
                            {
                                gCm.pendingManualMagChoice = false;
                                gCm.pendingEjectOnly = true;
                                gCa.TryStartReload();
                            }
                        }
                    } : (Action)null));
                }

                options.Add(new FloatMenuOption("CEMF_Menu_OpenManager".Translate(), () =>
                {
                    Find.WindowStack.Add(new Window_MagazineManager(wielder, ca.parent));
                }));
            }

            __result = options;
            return false;
        }
    }

    /// <summary>
    /// Command_Action that groups across multiple selected pawns on the gizmo bar without opening duplicate windows.
    /// </summary>
    internal class Command_SingleWindowAction : Command_Action
    {
        public override bool InheritInteractionsFrom(Gizmo other) => false;
    }

    /// <summary>
    /// Tactical Port Load gizmo supporting both single-pawn and multi-select drafted pawns without per-frame allocations.
    /// </summary>
    internal class Command_PortLoad : Command_Action
    {
        public CompAmmoUser compAmmo;
        private List<CompAmmoUser> groupedUsers;

        public override bool GroupsWith(Gizmo other)
        {
            return other is Command_PortLoad;
        }

        public override bool InheritInteractionsFrom(Gizmo other) => false;

        public override void MergeWith(Gizmo other)
        {
            if (other is Command_PortLoad otherCmd && otherCmd.compAmmo != null)
            {
                if (groupedUsers == null)
                {
                    groupedUsers = new List<CompAmmoUser> { compAmmo };
                }
                if (!groupedUsers.Contains(otherCmd.compAmmo))
                {
                    groupedUsers.Add(otherCmd.compAmmo);
                }
            }
        }

        public override void ProcessInput(Event ev)
        {
            base.ProcessInput(ev);
            var users = groupedUsers ?? (compAmmo != null ? new List<CompAmmoUser> { compAmmo } : new List<CompAmmoUser>());
            var draftedUsers = new List<CompAmmoUser>();
            for (int i = 0; i < users.Count; i++)
            {
                var u = users[i];
                if (u?.Wielder != null && u.Wielder.Drafted && !u.Wielder.Dead && u.parent != null && !u.parent.Destroyed)
                {
                    draftedUsers.Add(u);
                }
            }

            if (draftedUsers.Count == 0) return;

            // Aggregate compatible loose ammo across selected drafted SingleLoad weapon wielders
            var ammoTotals = new Dictionary<AmmoDef, int>();
            var ammoOrder = new List<AmmoDef>();

            for (int uIdx = 0; uIdx < draftedUsers.Count; uIdx++)
            {
                var ca = draftedUsers[uIdx];
                var container = ca.Wielder.inventory?.innerContainer;
                if (ca.CurAmmoSet?.ammoTypes == null || container == null) continue;

                foreach (var link in ca.CurAmmoSet.ammoTypes)
                {
                    AmmoDef ad = link.ammo;
                    if (ad == null) continue;
                    int count = 0;
                    for (int i = 0; i < container.Count; i++)
                    {
                        if (container[i].def == ad && container[i].stackCount > 0)
                        {
                            count += container[i].stackCount;
                        }
                    }
                    if (count > 0)
                    {
                        if (ammoTotals.TryGetValue(ad, out int cur))
                        {
                            ammoTotals[ad] = cur + count;
                        }
                        else
                        {
                            ammoTotals[ad] = count;
                            ammoOrder.Add(ad);
                        }
                    }
                }
            }

            var opts = new List<FloatMenuOption>();
            bool singleUser = draftedUsers.Count == 1;
            CompAmmoUser primaryCa = draftedUsers[0];
            var primaryCm = primaryCa.parent.TryGetComp<CompWeaponMagazine>();
            primaryCm?.SyncFromCompAmmo();
            bool primaryFull = primaryCa.CurMagCount >= primaryCa.MagSize;
            AmmoDef primaryChambered = primaryCm?.NextRound;

            for (int i = 0; i < ammoOrder.Count; i++)
            {
                AmmoDef capturedAmmo = ammoOrder[i];
                int totalCount = ammoTotals[capturedAmmo];
                string shortName = MagazineUtility.GetShortAmmoLabel(capturedAmmo);

                string label;
                if (singleUser)
                {
                    string chamberTag = (primaryChambered == capturedAmmo && primaryCa.CurMagCount > 0)
                        ? "CEMF_PortLoad_ChamberTag".Translate().RawText
                        : "";
                    label = (primaryFull
                        ? "CEMF_PortLoad_OptionFull".Translate(shortName, totalCount).RawText
                        : "CEMF_PortLoad_Option".Translate(shortName, totalCount).RawText) + chamberTag;
                }
                else
                {
                    label = "CEMF_PortLoad_Option".Translate(shortName, totalCount).RawText;
                }

                opts.Add(new FloatMenuOption(label, () =>
                {
                    for (int uIdx = 0; uIdx < draftedUsers.Count; uIdx++)
                    {
                        var ca = draftedUsers[uIdx];
                        Pawn wielder = ca.Wielder;
                        if (wielder == null || wielder.Dead || !wielder.Drafted || ca.parent == null || ca.parent.Destroyed) continue;
                        if (ca.CurAmmoSet?.ammoTypes == null || !ca.CurAmmoSet.ammoTypes.Any(l => l.ammo == capturedAmmo)) continue;

                        Thing sample = null;
                        var container = wielder.inventory?.innerContainer;
                        if (container != null)
                        {
                            for (int k = 0; k < container.Count; k++)
                            {
                                if (container[k].def == capturedAmmo && container[k].stackCount > 0)
                                {
                                    sample = container[k];
                                    break;
                                }
                            }
                        }
                        if (sample == null) continue;

                        var cm = ca.parent.TryGetComp<CompWeaponMagazine>();
                        if (cm != null) cm.pendingPortLoadAmmo = capturedAmmo;
                        Job job = JobMaker.MakeJob(CEMF_DefOf.CEMF_PortLoad, wielder, ca.parent, sample);
                        job.playerForced = true;
                        MoveWhileReloadUtility.StartJobPreservingMove(wielder, job, useOrderedJob: false);
                    }
                }, capturedAmmo));
            }

            if (opts.Count == 0)
            {
                opts.Add(new FloatMenuOption("CEMF_PortLoad_NoAmmo".Translate(), null));
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }
    }

    /// <summary>
    /// Grouped "Pack Now" gizmo shown on undrafted colonists and player-controlled mechanoids
    /// (also replaces CE's vanilla TakeAmmoNow button on mechanoids). Supports multi-select batch ordering.
    /// </summary>
    internal class Command_PackNow : Command_Action
    {
        public Pawn pawn;
        private List<Pawn> groupedPawns;

        public override bool GroupsWith(Gizmo other)
        {
            return other is Command_PackNow;
        }

        public override bool InheritInteractionsFrom(Gizmo other) => false;

        public override void MergeWith(Gizmo other)
        {
            if (other is Command_PackNow otherCmd && otherCmd.pawn != null)
            {
                if (groupedPawns == null)
                {
                    groupedPawns = new List<Pawn>();
                    if (pawn != null) groupedPawns.Add(pawn);
                }
                if (!groupedPawns.Contains(otherCmd.pawn))
                {
                    groupedPawns.Add(otherCmd.pawn);
                }
            }
        }

        public override void ProcessInput(Event ev)
        {
            base.ProcessInput(ev);
            var pawns = groupedPawns ?? (pawn != null ? new List<Pawn> { pawn } : new List<Pawn>());
            pawns.RemoveAll(p => p == null || p.Dead);
            if (pawns.Count == 0) return;

            if (pawns.Count == 1)
            {
                MagazineUtility.TryOrderPackNow(pawns[0], showMessages: true);
                return;
            }

            int ordered = 0;
            bool allDrafted = true;
            for (int i = 0; i < pawns.Count; i++)
            {
                if (!pawns[i].Drafted) allDrafted = false;
                if (MagazineUtility.TryOrderPackNow(pawns[i], showMessages: false))
                {
                    ordered++;
                }
            }

            if (ordered > 0)
            {
                Messages.Message("CEMF_UI_PackNowBatchOrdered".Translate(ordered), MessageTypeDefOf.PositiveEvent, false);
            }
            else if (allDrafted)
            {
                Messages.Message("CEMF_UI_PackNowDrafted".Translate(pawns[0].LabelShortCap), pawns[0], MessageTypeDefOf.RejectInput, false);
            }
            else
            {
                Messages.Message("CEMF_UI_PackNowNotNeeded".Translate(pawns[0].LabelShortCap), MessageTypeDefOf.NeutralEvent, false);
            }
        }
    }

    [HarmonyPatch(typeof(CompAmmoUser), nameof(CompAmmoUser.CompGetGizmosExtra))]
    public static class Patch_CompAmmoUser_CompGetGizmosExtra
    {
        public static IEnumerable<Gizmo> Postfix(IEnumerable<Gizmo> gizmos, CompAmmoUser __instance)
        {
            foreach (var g in gizmos)
            {
                yield return g;
            }

            Pawn wielder = __instance.Wielder;
            if (wielder != null
                && (wielder.IsColonistPlayerControlled || MagazineUtility.IsPlayerControlledMechanoid(wielder))
                && MagazineUtility.ShouldUseMagazineSystem(wielder)
                && MagazineUtility.IsManagedWeapon(__instance))
            {
                bool hideDraftedGizmos = wielder.Drafted && (CE_MagazineFedMod.Settings?.hideDraftedMagGizmos ?? false);
                if (!hideDraftedGizmos)
                {
                    yield return new Command_SingleWindowAction
                    {
                        defaultLabel = "CEMF_Gizmo_ManageLabel".Translate(),
                        defaultDesc = "CEMF_Gizmo_ManageDesc".Translate(),
                        icon = CEMF_Textures.ManageMags,
                        action = () =>
                        {
                            Find.WindowStack.Add(new Window_MagazineManager(wielder, __instance.parent));
                        }
                    };

                    if (!wielder.Drafted || (MoveWhileReloadUtility.CanMoveWhileReloading(wielder) && JobGiver_PackMagazines.HasInventoryOnlyPackingWork(wielder)))
                    {
                        yield return new Command_PackNow
                        {
                            pawn = wielder,
                            defaultLabel = "CEMF_Gizmo_PackNowLabel".Translate(),
                            defaultDesc = "CEMF_Gizmo_PackNowDesc".Translate(),
                            icon = CEMF_Textures.PackNow,
                            action = () => { }
                        };
                    }
                }

                // Port Load gizmo for SingleLoad multi-capacity weapons (only shown when Drafted)
                if (wielder.Drafted && MagazineUtility.IsSingleLoadMultiCapacityWeapon(__instance))
                {
                    var portCmd = new Command_PortLoad
                    {
                        compAmmo = __instance,
                        defaultLabel = "CEMF_Gizmo_PortLoadLabel".Translate(),
                        defaultDesc = "CEMF_Gizmo_PortLoadDesc".Translate(),
                        icon = CEMF_Textures.PortLoad,
                        action = () => { }
                    };

                    if (!MagazineUtility.HasCompatibleLooseAmmoInInventory(wielder, __instance.CurAmmoSet))
                    {
                        portCmd.Disable("CEMF_PortLoad_NoAmmo".Translate());
                    }

                    yield return portCmd;
                }
            }
        }
    }

    [HarmonyPatch(typeof(Pawn), nameof(Pawn.GetGizmos))]
    public static class Patch_Pawn_GetGizmos
    {
        public static IEnumerable<Gizmo> Postfix(IEnumerable<Gizmo> gizmos, Pawn __instance)
        {
            foreach (var g in gizmos)
            {
                yield return g;
            }

            bool isMech = MagazineUtility.IsPlayerControlledMechanoid(__instance);
            if (__instance == null || (!__instance.IsColonistPlayerControlled && !isMech)) yield break;
            if (!MagazineUtility.ShouldUseMagazineSystem(__instance)) yield break;

            // If primary weapon is already a managed weapon, CompAmmoUser already yielded the gizmo
            var primaryComp = __instance.equipment?.Primary?.TryGetComp<CompAmmoUser>();
            if (MagazineUtility.IsManagedWeapon(primaryComp)) yield break;

            // Otherwise, if pawn carries any managed weapon in inventory, still show the Manage Magazines gizmo!
            if (__instance.Drafted && (CE_MagazineFedMod.Settings?.hideDraftedMagGizmos ?? false)) yield break;
            var managed = MagazineUtility.GetManagedWeapons(__instance);
            if (managed.Count > 0)
            {
                yield return new Command_SingleWindowAction
                {
                    defaultLabel = "CEMF_Gizmo_ManageLabel".Translate(),
                    defaultDesc = "CEMF_Gizmo_ManageDesc".Translate(),
                    icon = CEMF_Textures.ManageMags,
                    action = () =>
                    {
                        Find.WindowStack.Add(new Window_MagazineManager(__instance, managed[0]));
                    }
                };

                if (!__instance.Drafted || (MoveWhileReloadUtility.CanMoveWhileReloading(__instance) && JobGiver_PackMagazines.HasInventoryOnlyPackingWork(__instance)))
                {
                    yield return new Command_PackNow
                    {
                        pawn = __instance,
                        defaultLabel = "CEMF_Gizmo_PackNowLabel".Translate(),
                        defaultDesc = "CEMF_Gizmo_PackNowDesc".Translate(),
                        icon = CEMF_Textures.PackNow,
                        action = () => { }
                    };
                }
            }
        }
    }

    [HarmonyPatch(typeof(GizmoAmmoStatus), nameof(GizmoAmmoStatus.GizmoOnGUI))]
    public static class Patch_GizmoAmmoStatus_GizmoOnGUI
    {
        public static void Postfix(GizmoAmmoStatus __instance, Vector2 topLeft, float maxWidth)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (!(CE_MagazineFedMod.Settings?.showMultiColorGizmoBar ?? true)) return;
            var ca = __instance.compAmmo;
            if (ca == null || !MagazineUtility.IsManagedWeapon(ca)) return;

            var cm = ca.parent.TryGetComp<CompWeaponMagazine>();
            if (cm == null) return;
            cm.SyncFromCompAmmo();

            if (cm.loadedRounds.Count == 0 || ca.MagSize <= 0) return;

            // Draw sleek 5px color-coded firing-order strip along bottom edge of gizmo (run-length merged)
            float width = __instance.GetWidth(maxWidth);
            Rect stripRect = new Rect(topLeft.x + 8f, topLeft.y + 66f, width - 16f, 5f);
            MagazineUtility.DrawMergedColorStrip(stripRect, cm.loadedRounds, ca.MagSize, new Color(0.08f, 0.08f, 0.1f, 0.9f));
        }
    }

    [HarmonyPatch(typeof(GizmoAmmoStatus), nameof(GizmoAmmoStatus.GetTooltip))]
    public static class Patch_GizmoAmmoStatus_GetTooltip
    {
        public static void Postfix(GizmoAmmoStatus __instance, ref string __result)
        {
            var ca = __instance.compAmmo;
            if (ca == null || !MagazineUtility.IsManagedWeapon(ca) || !MagazineUtility.ShouldUseMagazineSystem(ca)) return;

            var cm = ca.parent.TryGetComp<CompWeaponMagazine>();
            if (cm == null) return;
            cm.SyncFromCompAmmo();

            string extra = "\n\n";
            if (cm.NextRound != null)
            {
                extra += "CEMF_Gizmo_NextRound".Translate(cm.NextRound.LabelCap) + "\n";
                extra += "CEMF_MagInspectContents".Translate(cm.GetLoadedBreakdownSummary()) + "\n";
            }

            if (MagazineUtility.IsMagazineFedWeapon(ca) && ca.Holder != null)
            {
                var loadedMags = MagazineUtility.GetLoadedMagazinesInInventory(ca.Holder, ca.CurAmmoSet, ca.MagSize);
                int totalRounds = loadedMags.Sum(m => m.LoadedCount);
                extra += "CEMF_Gizmo_SpareMags".Translate(loadedMags.Count, totalRounds);
                if (cm.hasManualMagPref)
                {
                    string prefSummary = cm.GetManualPrefCompactSummary();
                    if (!string.IsNullOrEmpty(prefSummary))
                    {
                        extra += "\n" + "CEMF_Gizmo_ManualMagPref".Translate(prefSummary);
                    }
                }
            }
            else if (MagazineUtility.IsSingleLoadMultiCapacityWeapon(ca))
            {
                if (cm.tempSingleLoadAmmo != null)
                {
                    extra += "CEMF_Gizmo_SingleLoadTemp".Translate(MagazineUtility.GetShortAmmoLabel(cm.tempSingleLoadAmmo));
                }
                else if (cm.NextRound != null)
                {
                    extra += "CEMF_Gizmo_SingleLoadPlan".Translate(cm.NextRound.LabelCap);
                }
            }

            __result += extra;
        }
    }

    // =========================================================================
    // 7. CE Loadout & HoldTracker Integration (never drop mags, count rounds in mags!)
    // =========================================================================

    [HarmonyPatch]
    public static class Patch_Utility_HoldTracker_GetStorageByThingDef
    {
        public static bool Prepare() => TargetMethod() != null;

        public static System.Reflection.MethodBase TargetMethod()
        {
            var type = AccessTools.TypeByName("CombatExtended.Utility_HoldTracker");
            return type != null ? AccessTools.Method(type, "GetStorageByThingDef", new[] { typeof(Pawn) }) : null;
        }

        public static void Postfix(Pawn pawn, Dictionary<ThingDef, Integer> __result)
        {
            if (pawn?.inventory?.innerContainer == null || __result == null) return;

            // Remove CEMF_Magazine from raw ThingDef excess tracking so CE Loadout never drops magazines
            if (CEMF_DefOf.CEMF_Magazine != null && __result.ContainsKey(CEMF_DefOf.CEMF_Magazine))
            {
                __result.Remove(CEMF_DefOf.CEMF_Magazine);
            }

            // Count rounds stored inside inventory magazines toward their AmmoDef totals
            var container = pawn.inventory.innerContainer;
            for (int i = 0; i < container.Count; i++)
            {
                if (container[i] is Thing_CEMagazine mag && mag.rounds != null)
                {
                    for (int r = 0; r < mag.rounds.Count; r++)
                    {
                        var ad = mag.rounds[r];
                        if (ad == null) continue;
                        if (__result.TryGetValue(ad, out var integer)) integer.value += 1;
                        else __result[ad] = new Integer(1);
                    }
                }
            }
        }
    }

    [HarmonyPatch]
    public static class Patch_Utility_HoldTracker_GetExcessThing
    {
        public static bool Prepare() => TargetMethod() != null;

        public static System.Reflection.MethodBase TargetMethod()
        {
            var type = AccessTools.TypeByName("CombatExtended.Utility_HoldTracker");
            return type != null
                ? AccessTools.Method(type, "GetExcessThing", new[] { typeof(Pawn), typeof(Thing).MakeByRefType(), typeof(int).MakeByRefType() })
                    ?? AccessTools.Method(type, "GetExcessThing")
                : null;
        }

        public static void Postfix(ref Thing dropThing, ref int dropCount, ref bool __result)
        {
            if (__result && dropThing is Thing_CEMagazine)
            {
                dropThing = null;
                dropCount = 0;
                __result = false;
            }
        }
    }

    // =========================================================================
    // 8. Prevent auto-picking up loose ammo for magazine-fed weapons
    // =========================================================================

    [HarmonyPatch(typeof(JobGiver_TakeAndEquip), nameof(JobGiver_TakeAndEquip.GetPriority))]
    public static class Patch_JobGiver_TakeAndEquip_GetPriority
    {
        public static bool Prefix(Pawn pawn, ref float __result)
        {
            if (MagazineUtility.ShouldBlockTakeAndEquipLooseAmmo(pawn))
            {
                __result = 0f;
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(JobGiver_TakeAndEquip), "TryGiveJob")]
    public static class Patch_JobGiver_TakeAndEquip_TryGiveJob
    {
        public static bool Prefix(Pawn pawn, ref Job __result)
        {
            if (MagazineUtility.ShouldBlockTakeAndEquipLooseAmmo(pawn))
            {
                __result = null;
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(JobGiver_UpdateLoadout), "FindPickup")]
    public static class Patch_JobGiver_UpdateLoadout_FindPickup
    {
        public static bool Prefix(Pawn pawn, LoadoutSlot curSlot, ref Thing curThing, ref Pawn curCarrier)
        {
            if (curSlot?.thingDef != null && MagazineUtility.IsLooseAmmoBlockedForAutoPickup(pawn, curSlot.thingDef))
            {
                curThing = null;
                curCarrier = null;
                return false;
            }
            return true;
        }

        public static void Postfix(Pawn pawn, ref Thing curThing, ref Pawn curCarrier)
        {
            if (curThing != null && MagazineUtility.IsLooseAmmoBlockedForAutoPickup(pawn, curThing.def))
            {
                curThing = null;
                curCarrier = null;
            }
        }
    }

    [HarmonyPatch(typeof(CompAmmoUser), nameof(CompAmmoUser.TryPickupAmmo))]
    public static class Patch_CompAmmoUser_TryPickupAmmo
    {
        public static bool Prefix(CompAmmoUser __instance, ref bool __result)
        {
            if (!(CE_MagazineFedMod.Settings?.preventAutoPickupLooseAmmo ?? true)) return true;
            if (!MagazineUtility.IsMagazineFedWeapon(__instance) || !MagazineUtility.ShouldUseMagazineSystem(__instance))
            {
                return true;
            }
            // Do not auto-pickup loose ammo for mag-fed weapons when out of ammo
            __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(CompMechAmmo), nameof(CompMechAmmo.CompGetGizmosExtra))]
    public static class Patch_CompMechAmmo_CompGetGizmosExtra
    {
        public static IEnumerable<Gizmo> Postfix(IEnumerable<Gizmo> gizmos, CompMechAmmo __instance)
        {
            if (__instance?.ParentPawn != null
                && MagazineUtility.ShouldUseMagazineSystem(__instance.ParentPawn)
                && MagazineUtility.IsManagedWeapon(__instance.AmmoUser))
            {
                yield break;
            }
            foreach (var g in gizmos)
            {
                yield return g;
            }
        }
    }

    [HarmonyPatch(typeof(CompMechAmmo), nameof(CompMechAmmo.TryMakeAmmoJob))]
    public static class Patch_CompMechAmmo_TryMakeAmmoJob
    {
        public static bool Prefix(CompMechAmmo __instance, bool forced)
        {
            if (__instance?.ParentPawn == null) return true;
            if (!MagazineUtility.ShouldUseMagazineSystem(__instance.ParentPawn)) return true;
            if (!MagazineUtility.IsManagedWeapon(__instance.AmmoUser)) return true;

            if (forced)
            {
                MagazineUtility.TryOrderPackNow(__instance.ParentPawn, showMessages: true);
            }
            return false;
        }
    }

    // =========================================================================
    // 9. NPC / Enemy Spawn Magazine Packing (when FactionScope == AllFactions)
    // =========================================================================

    [HarmonyPatch(typeof(LoadoutPropertiesExtension), nameof(LoadoutPropertiesExtension.GenerateLoadoutFor))]
    public static class Patch_LoadoutPropertiesExtension_GenerateLoadoutFor
    {
        public static void Postfix(Pawn pawn)
        {
            if (CE_MagazineFedMod.Settings?.factionScope != FactionScope.AllFactions) return;
            MagazineUtility.PackNpcInventoryIntoMagazines(pawn);
        }
    }

    [HarmonyPatch(typeof(PawnInventoryGenerator), nameof(PawnInventoryGenerator.GenerateInventoryFor))]
    public static class Patch_PawnInventoryGenerator_GenerateInventoryFor
    {
        public static void Postfix(Pawn p)
        {
            if (CE_MagazineFedMod.Settings?.factionScope != FactionScope.AllFactions) return;
            MagazineUtility.PackNpcInventoryIntoMagazines(p);
        }
    }

    // =========================================================================
    // 10. Magazine Bulk base value = fixed full-magazine bulk (no extra offset line)
    // =========================================================================

    [HarmonyPatch(typeof(StatWorker), nameof(StatWorker.GetBaseValueFor))]
    public static class Patch_StatWorker_GetBaseValueFor
    {
        public static void Postfix(StatDef ___stat, StatRequest request, ref float __result)
        {
            if (___stat == CE_StatDefOf.Bulk && request.HasThing && request.Thing is Thing_CEMagazine mag)
            {
                __result = mag.GetFullMagazineBulk();
            }
        }
    }

    // =========================================================================
    // 11. Universal safety redirect for direct CE ReloadWeapon jobs on mag-fed weapons
    //     (catches Harmony_JobGiver_ConfigurableHostilityResponse, CompUnderBarrel, and third-party AI mods
    //      that construct CE_JobDefOf.ReloadWeapon directly instead of calling CompAmmoUser.TryMakeReloadJob)
    // =========================================================================

    [HarmonyPatch(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.StartJob))]
    public static class Patch_Pawn_JobTracker_StartJob_RedirectReloadWeapon
    {
        public static bool Prefix(Pawn ___pawn, ref Job newJob)
        {
            if (___pawn == null || newJob == null || newJob.def != CE_JobDefOf.ReloadWeapon) return true;
            ThingWithComps weapon = newJob.targetB.Thing as ThingWithComps;
            if (weapon == null) return true;

            var ca = weapon.TryGetComp<CompAmmoUser>();
            if (ca == null || !MagazineUtility.IsMagazineFedWeapon(ca) || !MagazineUtility.ShouldUseMagazineSystem(ca))
            {
                return true;
            }

            JobDef curDef = ___pawn.CurJobDef;
            if (curDef == CEMF_DefOf.CEMF_ReloadMagazine || curDef == CEMF_DefOf.CEMF_FieldPackAndReload)
            {
                // Already executing our reload job; prevent external callers (e.g. ConfigurableHostilityResponse
                // which only checks `curDriver is JobDriver_Reload`) from restarting reload progress from 0%.
                return false;
            }

            Job redirected = ca.TryMakeReloadJob();
            if (redirected == null)
            {
                return false;
            }
            CE_Reflection.SetLastReloadJobTick(ca, GenTicks.TicksGame);
            redirected.playerForced = newJob.playerForced;
            newJob = redirected;
            return true;
        }
    }

    // =========================================================================
    // 11b. CE CompUnderBarrel integration:
    //      Preserve isolated per-barrel magazine state (loadedRounds, seated magazine shell,
    //      manual ammo preference, temporary SingleLoad override) across SwitchToUB / SwithToB.
    // =========================================================================

    [HarmonyPatch]
    public static class Patch_CompUnderBarrel_SwitchToUB
    {
        public static bool Prepare() => TargetMethod() != null;

        public static System.Reflection.MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(CompUnderBarrel), "SwitchToUB");
        }

        public static void Prefix(CompUnderBarrel __instance, out (bool active, bool deferredUnload) __state)
        {
            __state = (false, false);
            if (__instance == null || __instance.usingUnderBarrel || __instance.OneAmmoHolder) return;
            var cm = __instance.parent?.TryGetComp<CompWeaponMagazine>();
            if (cm == null) return;
            if (__instance.requiresReload)
            {
                __state = (true, true);
            }
            else
            {
                cm.BeginBarrelSwitch(switchingToUnderBarrel: true, outgoingWillUnload: false);
                __state = (true, false);
            }
        }

        public static void Postfix(CompUnderBarrel __instance, (bool active, bool deferredUnload) __state)
        {
            if (__instance == null) return;
            CancelActiveCustomReload(__instance);
            if (__state.active)
            {
                var cm = __instance.parent?.TryGetComp<CompWeaponMagazine>();
                if (cm != null)
                {
                    if (__state.deferredUnload)
                    {
                        cm.BeginBarrelSwitch(switchingToUnderBarrel: true, outgoingWillUnload: true);
                    }
                    cm.CompleteBarrelSwitch();
                }
            }
        }

        internal static void CancelActiveCustomReload(CompUnderBarrel ub)
        {
            Pawn wielder = ub?.CompAmmo?.Wielder;
            if (wielder?.jobs == null) return;
            JobDef curDef = wielder.CurJobDef;
            if (curDef == CEMF_DefOf.CEMF_ReloadMagazine
                || curDef == CEMF_DefOf.CEMF_FieldPackAndReload
                || curDef == CEMF_DefOf.CEMF_PortLoad)
            {
                if (wielder.CurJob?.targetB.Thing == ub.parent)
                {
                    wielder.jobs.EndCurrentJob(JobCondition.InterruptForced, true);
                }
            }
        }
    }

    [HarmonyPatch]
    public static class Patch_CompUnderBarrel_SwithToB
    {
        public static bool Prepare() => TargetMethod() != null;

        public static System.Reflection.MethodBase TargetMethod()
        {
            // CE spells this method "SwithToB"; fall back to "SwitchToB" if ever renamed upstream
            return AccessTools.Method(typeof(CompUnderBarrel), "SwithToB")
                ?? AccessTools.Method(typeof(CompUnderBarrel), "SwitchToB");
        }

        public static void Prefix(CompUnderBarrel __instance, out (bool active, bool deferredUnload) __state)
        {
            __state = (false, false);
            if (__instance == null || !__instance.usingUnderBarrel || __instance.OneAmmoHolder) return;
            var cm = __instance.parent?.TryGetComp<CompWeaponMagazine>();
            if (cm == null) return;
            if (__instance.requiresReload)
            {
                __state = (true, true);
            }
            else
            {
                cm.BeginBarrelSwitch(switchingToUnderBarrel: false, outgoingWillUnload: false);
                __state = (true, false);
            }
        }

        public static void Postfix(CompUnderBarrel __instance, (bool active, bool deferredUnload) __state)
        {
            if (__instance == null) return;
            Patch_CompUnderBarrel_SwitchToUB.CancelActiveCustomReload(__instance);
            if (__state.active)
            {
                var cm = __instance.parent?.TryGetComp<CompWeaponMagazine>();
                if (cm != null)
                {
                    if (__state.deferredUnload)
                    {
                        cm.BeginBarrelSwitch(switchingToUnderBarrel: false, outgoingWillUnload: true);
                    }
                    cm.CompleteBarrelSwitch();
                }
            }
        }
    }

    // =========================================================================
    // 12. CAI 5000 (CombatAI) soft compatibility:
    //     Protect CEMF_ReloadMagazine, CEMF_FieldPackAndReload, CEMF_PortLoad, and Phase-3 CEMF_PackMagazines
    //     from being interrupted by CombatAI's tactical cover/reaction/forcedTarget ticks (which only whitelist CE ReloadWeapon).
    //     Preserves CompTickRare internal state updates, third-party patches, OnScanFinished sight/enemy state,
    //     grenade/AOE evasion (CombatAI_Goto_Retreat), and melee defense reactions.
    // =========================================================================

    internal static class CombatAICompatHelper
    {
        private const string CombatAICompTypeName = "CombatAI.Comps.ThingComp_CombatAI";
        private static readonly HashSet<string> WarnedResolutionIssues = new HashSet<string>(StringComparer.Ordinal);

        [ThreadStatic]
        internal static Pawn OnScanGuardedPawn;

        [ThreadStatic]
        internal static Pawn CompTickRareGuardedPawn;

        public static Type CombatAICompType => AccessTools.TypeByName(CombatAICompTypeName);
        public static bool IsCombatAIInstalled => CombatAICompType != null;

        public static bool IsProtectedReloadJob(Pawn pawn)
        {
            JobDef curDef = pawn?.CurJobDef;
            if (curDef == null) return false;
            if (curDef == CEMF_DefOf.CEMF_ReloadMagazine
                || curDef == CEMF_DefOf.CEMF_FieldPackAndReload
                || curDef == CEMF_DefOf.CEMF_PortLoad)
            {
                return true;
            }
            if (curDef == CEMF_DefOf.CEMF_PackMagazines)
            {
                return pawn.jobs?.curDriver is JobDriver_PackMagazines packDriver && packDriver.IsInPackingPhase;
            }
            return false;
        }

        public static bool IsNonEmergencyCombatAIMove(JobDef def)
        {
            if (def == null) return false;
            return def == JobDefOf.Goto || string.Equals(def.defName, "CombatAI_Goto_Cover", StringComparison.Ordinal);
        }

        public static void TryRedirectPathWhileReloading(Pawn pawn, Job newJob)
        {
            if (pawn == null || newJob == null) return;
            if (!MoveWhileReloadUtility.IsManagedMovableJobActive(pawn)) return;
            if (pawn.pather == null || !pawn.Spawned || pawn.Dead || pawn.Downed) return;

            IntVec3 dest = newJob.targetA.IsValid ? newJob.targetA.Cell : IntVec3.Invalid;
            if (dest.IsValid && dest != pawn.Position && pawn.Map != null && dest.InBounds(pawn.Map))
            {
                pawn.pather.StartPath(dest, PathEndMode.OnCell);
            }
        }

        public static System.Reflection.MethodInfo ResolveCombatAIMethod(
            string methodName,
            Type[] preferredParams = null,
            Type expectedReturnType = null)
        {
            Type type = CombatAICompType;
            if (type == null) return null;

            System.Reflection.MethodInfo method = null;
            if (preferredParams != null)
            {
                method = AccessTools.Method(type, methodName, preferredParams);
            }

            if (method == null)
            {
                const System.Reflection.BindingFlags flags =
                    System.Reflection.BindingFlags.Instance
                    | System.Reflection.BindingFlags.Public
                    | System.Reflection.BindingFlags.NonPublic;
                var candidates = type.GetMethods(flags).Where(m => m.Name == methodName).ToList();
                if (candidates.Count == 1)
                {
                    method = candidates[0];
                }
                else if (candidates.Count > 1)
                {
                    if (expectedReturnType != null)
                    {
                        var returnMatches = candidates.Where(m => m.ReturnType == expectedReturnType).ToList();
                        if (returnMatches.Count == 1)
                        {
                            method = returnMatches[0];
                        }
                    }
                    if (method == null)
                    {
                        WarnOnce(methodName, $"Ambiguous overloads ({candidates.Count}) for {CombatAICompTypeName}.{methodName}; compatibility patch skipped.");
                        return null;
                    }
                }
            }

            if (method == null)
            {
                WarnOnce(methodName, $"Could not find {CombatAICompTypeName}.{methodName}; CAI 5000 compatibility patch skipped.");
                return null;
            }

            if (expectedReturnType != null && method.ReturnType != expectedReturnType)
            {
                WarnOnce(methodName, $"Unexpected return type '{method.ReturnType.Name}' (expected '{expectedReturnType.Name}') for {CombatAICompTypeName}.{methodName}; CAI 5000 compatibility patch skipped.");
                return null;
            }

            return method;
        }

        private static void WarnOnce(string key, string message)
        {
            if (WarnedResolutionIssues.Add(key))
            {
                Log.Warning($"[CE_MagazineFed] {message}");
            }
        }
    }

    [HarmonyPatch]
    public static class Patch_CombatAI_CompTickRare_PreserveReload
    {
        public static bool Prepare() => TargetMethod() != null;

        public static System.Reflection.MethodBase TargetMethod()
        {
            return CombatAICompatHelper.ResolveCombatAIMethod("CompTickRare", Type.EmptyTypes, typeof(void));
        }

        public static void Prefix(ThingComp __instance, out Pawn __state)
        {
            // Keep CompTickRare running (so CAI timers, duties, and third-party patches still tick),
            // and only guard its forcedTarget Goto StartJob/ClearQueuedJobs from interrupting reloads.
            __state = CombatAICompatHelper.CompTickRareGuardedPawn;
            Pawn pawn = __instance?.parent as Pawn;
            CombatAICompatHelper.CompTickRareGuardedPawn = (pawn != null && CombatAICompatHelper.IsProtectedReloadJob(pawn)) ? pawn : null;
        }

        public static Exception Finalizer(Pawn __state, Exception __exception)
        {
            CombatAICompatHelper.CompTickRareGuardedPawn = __state;
            return __exception;
        }
    }

    [HarmonyPatch]
    public static class Patch_CombatAI_TryRangedReaction_PreserveReload
    {
        public static bool Prepare() => TargetMethod() != null;

        public static System.Reflection.MethodBase TargetMethod()
        {
            return CombatAICompatHelper.ResolveCombatAIMethod("TryRangedReaction", preferredParams: null, expectedReturnType: typeof(void));
        }

        public static bool Prefix(ThingComp __instance)
        {
            Pawn pawn = __instance?.parent as Pawn;
            if (pawn != null && CombatAICompatHelper.IsProtectedReloadJob(pawn))
            {
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch]
    public static class Patch_CombatAI_TrySearchAndDestroy_PreserveReload
    {
        public static bool Prepare() => TargetMethod() != null;

        public static System.Reflection.MethodBase TargetMethod()
        {
            return CombatAICompatHelper.ResolveCombatAIMethod("TrySearchAndDestroy", Type.EmptyTypes, typeof(bool));
        }

        public static bool Prefix(ThingComp __instance, ref bool __result)
        {
            Pawn pawn = __instance?.parent as Pawn;
            if (pawn != null && CombatAICompatHelper.IsProtectedReloadJob(pawn))
            {
                __result = false;
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch]
    public static class Patch_CombatAI_TryIssueMechanoidReturnToRange_PreserveReload
    {
        public static bool Prepare() => TargetMethod() != null;

        public static System.Reflection.MethodBase TargetMethod()
        {
            return CombatAICompatHelper.ResolveCombatAIMethod("TryIssueMechanoidReturnToRange", Type.EmptyTypes, typeof(bool));
        }

        public static bool Prefix(ThingComp __instance, ref bool __result)
        {
            Pawn pawn = __instance?.parent as Pawn;
            if (pawn != null && CombatAICompatHelper.IsProtectedReloadJob(pawn))
            {
                __result = false;
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch]
    public static class Patch_CombatAI_OnScanFinished_GuardStopAll
    {
        public static bool Prepare() => TargetMethod() != null;

        public static System.Reflection.MethodBase TargetMethod()
        {
            return CombatAICompatHelper.ResolveCombatAIMethod("OnScanFinished", new[] { typeof(int).MakeByRefType() }, typeof(void));
        }

        public static void Prefix(ThingComp __instance, out Pawn __state)
        {
            __state = CombatAICompatHelper.OnScanGuardedPawn;
            Pawn pawn = __instance?.parent as Pawn;
            CombatAICompatHelper.OnScanGuardedPawn = (pawn != null && CombatAICompatHelper.IsProtectedReloadJob(pawn)) ? pawn : null;
        }

        public static Exception Finalizer(Pawn __state, Exception __exception)
        {
            CombatAICompatHelper.OnScanGuardedPawn = __state;
            return __exception;
        }
    }

    [HarmonyPatch]
    public static class Patch_CombatAI_TryMeleeReaction_ReleaseStopAllGuard
    {
        public static bool Prepare() => TargetMethod() != null;

        public static System.Reflection.MethodBase TargetMethod()
        {
            return CombatAICompatHelper.ResolveCombatAIMethod("TryMeleeReaction", new[] { typeof(float), typeof(int).MakeByRefType() }, typeof(void));
        }

        public static void Prefix(out Pawn __state)
        {
            // Temporarily release the guard only while inside TryMeleeReaction so genuine melee defense can interrupt reload,
            // then restore the previous guard state on exit.
            __state = CombatAICompatHelper.OnScanGuardedPawn;
            CombatAICompatHelper.OnScanGuardedPawn = null;
        }

        public static Exception Finalizer(Pawn __state, Exception __exception)
        {
            CombatAICompatHelper.OnScanGuardedPawn = __state;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.StopAll))]
    public static class Patch_Pawn_JobTracker_StopAll_CombatAIGuard
    {
        public static bool Prepare() => CombatAICompatHelper.IsCombatAIInstalled;

        public static bool Prefix(Pawn ___pawn)
        {
            if (___pawn == null) return true;
            if ((___pawn == CombatAICompatHelper.OnScanGuardedPawn || ___pawn == CombatAICompatHelper.CompTickRareGuardedPawn)
                && CombatAICompatHelper.IsProtectedReloadJob(___pawn))
            {
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.ClearQueuedJobs))]
    public static class Patch_Pawn_JobTracker_ClearQueuedJobs_CombatAIGuard
    {
        public static bool Prepare() => CombatAICompatHelper.IsCombatAIInstalled;

        public static bool Prefix(Pawn ___pawn)
        {
            if (___pawn != null
                && ___pawn == CombatAICompatHelper.CompTickRareGuardedPawn
                && CombatAICompatHelper.IsProtectedReloadJob(___pawn))
            {
                // Prevent CAI CompTickRare's forcedTarget move from wiping queued jobs while reloading
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.StartJob))]
    public static class Patch_Pawn_JobTracker_StartJob_CombatAIGuard
    {
        public static bool Prepare() => CombatAICompatHelper.IsCombatAIInstalled;

        public static bool Prefix(Pawn ___pawn, Job newJob)
        {
            if (___pawn == null || newJob == null) return true;
            if (!CombatAICompatHelper.IsProtectedReloadJob(___pawn)) return true;

            if (___pawn == CombatAICompatHelper.CompTickRareGuardedPawn && newJob.def == JobDefOf.Goto)
            {
                // Preserve active reload during CompTickRare forcedTarget movement (mirroring CAI's CE ReloadWeapon whitelist)
                CombatAICompatHelper.TryRedirectPathWhileReloading(___pawn, newJob);
                return false;
            }

            if (___pawn == CombatAICompatHelper.OnScanGuardedPawn && CombatAICompatHelper.IsNonEmergencyCombatAIMove(newJob.def))
            {
                // Block non-emergency Goto / CombatAI_Goto_Cover from cancelling reload (allowing CombatAI_Goto_Retreat for grenade/AOE evasion)
                CombatAICompatHelper.TryRedirectPathWhileReloading(___pawn, newJob);
                return false;
            }

            return true;
        }
    }

    // =========================================================================
    // 13. Misc. Training (TrainingFacility) soft compatibility:
    //     JobDriver_ShootingRange only inspects round 0 once (weaponCheckResult == 0) using vanilla VerbUtility,
    //     which misses explosive/incendiary/EMP rounds loaded in later magazine slots as well as CE secondaryDamage
    //     (e.g. AP-HE Bomb_Secondary, AP-I Flame_Secondary). Detect any dangerous round in the loaded magazine
    //     and switch weaponCheckResult to -1 so the pawn safely throws stones instead of blowing up the range.
    // =========================================================================

    [HarmonyPatch]
    public static class Patch_MiscTraining_ShootingRange_DangerousMixedAmmo
    {
        private const string ShootingRangeDriverTypeName = "TrainingFacility.JobDriver_ShootingRange";
        private static AccessTools.FieldRef<JobDriver, int> weaponCheckResultRef;

        public static bool Prepare()
        {
            Type type = AccessTools.TypeByName(ShootingRangeDriverTypeName);
            if (type == null) return false;

            var method = TargetMethod();
            var field = AccessTools.Field(type, "weaponCheckResult");
            if (method == null || field == null || field.FieldType != typeof(int))
            {
                Log.Warning($"[CE_MagazineFed] Detected {ShootingRangeDriverTypeName} but could not bind WatchTickAction/weaponCheckResult; Misc. Training mixed-ammo safety patch skipped.");
                return false;
            }

            weaponCheckResultRef = AccessTools.FieldRefAccess<JobDriver, int>(field);
            return weaponCheckResultRef != null;
        }

        public static System.Reflection.MethodBase TargetMethod()
        {
            Type type = AccessTools.TypeByName(ShootingRangeDriverTypeName);
            if (type == null) return null;
            return AccessTools.Method(type, "WatchTickAction", new[] { typeof(int) })
                ?? AccessTools.Method(type, "WatchTickAction");
        }

        public static void Prefix(JobDriver __instance)
        {
            if (__instance == null || weaponCheckResultRef == null) return;
            int curCheck = weaponCheckResultRef(__instance);
            if (curCheck < 0) return;

            Pawn pawn = __instance.pawn;
            if (pawn == null) return;

            // Check on initial tick (curCheck == 0) and right before each 350-tick firing cadence
            if (curCheck != 0 && !pawn.IsHashIntervalTick(350)) return;

            if (HasDangerousLoadedTrainingAmmo(pawn))
            {
                weaponCheckResultRef(__instance) = -1;
            }
        }

        private static bool HasDangerousLoadedTrainingAmmo(Pawn pawn)
        {
            ThingWithComps primary = pawn.equipment?.Primary;
            if (primary == null) return false;

            var ca = primary.TryGetComp<CompAmmoUser>();
            if (ca == null || !ca.UseAmmo || ca.CurAmmoSet?.ammoTypes == null) return false;

            var cm = primary.TryGetComp<CompWeaponMagazine>();
            if (cm != null && MagazineUtility.IsManagedWeapon(ca) && MagazineUtility.ShouldUseMagazineSystem(ca))
            {
                cm.SyncFromCompAmmo();
                if (cm.loadedRounds != null && cm.loadedRounds.Count > 0)
                {
                    var checkedAmmo = new HashSet<AmmoDef>();
                    for (int i = 0; i < cm.loadedRounds.Count; i++)
                    {
                        AmmoDef ammo = cm.loadedRounds[i];
                        if (ammo == null || !checkedAmmo.Add(ammo)) continue;
                        if (IsDangerousAmmoForSet(ca.CurAmmoSet, ammo))
                        {
                            return true;
                        }
                    }
                    return false;
                }
            }

            AmmoDef current = ca.CurrentAmmo ?? ca.SelectedAmmo;
            return current != null && IsDangerousAmmoForSet(ca.CurAmmoSet, current);
        }

        private static bool IsDangerousAmmoForSet(AmmoSetDef ammoSet, AmmoDef ammo)
        {
            var links = ammoSet?.ammoTypes;
            if (links == null || ammo == null) return false;
            for (int i = 0; i < links.Count; i++)
            {
                if (links[i].ammo == ammo)
                {
                    return IsDangerousTrainingProjectile(links[i].projectile);
                }
            }
            return false;
        }

        private static bool IsDangerousTrainingProjectile(ThingDef projDef)
        {
            if (projDef == null) return false;
            if (projDef.thingClass != null
                && (typeof(ProjectileCE_Explosive).IsAssignableFrom(projDef.thingClass)
                    || typeof(Projectile_Explosive).IsAssignableFrom(projDef.thingClass)))
            {
                return true;
            }
            if (projDef.GetCompProperties<CompProperties_Explosive>() != null
                || projDef.GetCompProperties<CompProperties_Fragments>() != null)
            {
                return true;
            }

            ProjectileProperties props = projDef.projectile;
            if (props == null) return false;
            if (props.explosionRadius > 0f || props.ai_IsIncendiary || props.postExplosionSpawnThingDef != null)
            {
                return true;
            }
            if (IsDangerousTrainingDamage(props.damageDef))
            {
                return true;
            }

            if (props is ProjectilePropertiesCE propsCE && propsCE.secondaryDamage != null)
            {
                for (int i = 0; i < propsCE.secondaryDamage.Count; i++)
                {
                    var sd = propsCE.secondaryDamage[i];
                    if (sd != null && IsDangerousTrainingDamage(sd.def))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsDangerousTrainingDamage(DamageDef dmg)
        {
            if (dmg == null) return false;
            if (dmg.isExplosive
                || dmg == DamageDefOf.Flame
                || dmg == DamageDefOf.Burn
                || dmg == DamageDefOf.Bomb
                || dmg == DamageDefOf.EMP
                || dmg == DamageDefOf.Smoke
                || dmg == DamageDefOf.ToxGas
                || dmg == DamageDefOf.AcidBurn
                || dmg == DamageDefOf.Vaporize)
            {
                return true;
            }

            string name = dmg.defName;
            if (string.IsNullOrEmpty(name)) return false;
            return name.IndexOf("Flame", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Fire", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Burn", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Bomb", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("EMP", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Explos", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Incendiary", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Thermobaric", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Prometheum", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Gas", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Acid", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
