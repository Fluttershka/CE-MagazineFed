using System;
using System.Collections.Generic;
using System.Linq;
using CombatExtended;
using RimWorld;
using Verse;

namespace CE_MagazineFed
{
    public class CompProperties_WeaponMagazine : CompProperties
    {
        public CompProperties_WeaponMagazine()
        {
            compClass = typeof(CompWeaponMagazine);
        }
    }

    /// <summary>
    /// Attached to all CE weapons (with CompAmmoUser).
    /// Tracks the exact ordered rounds loaded in the weapon's magazine or internal tube/cylinder,
    /// plus whether a physical magazine is currently inserted into the magwell.
    /// </summary>
    public class CompWeaponMagazine : ThingComp
    {
        /// <summary>
        /// Exact ordered rounds currently loaded in the weapon. Index 0 = next round to fire.
        /// </summary>
        public List<AmmoDef> loadedRounds = new List<AmmoDef>();

        /// <summary>
        /// For mag-fed weapons: whether a magazine body is currently seated in the gun.
        /// </summary>
        public bool hasInsertedMagazine = true;

        /// <summary>
        /// Remembers which plan slot (0..N-1) the currently inserted magazine belonged to.
        /// </summary>
        public int insertedMagPlanIndex = 0;

        public AmmoSetDef insertedMagAmmoSet;
        public int insertedMagCapacity;
        public ThingDef insertedMagSourceWeaponDef;

        /// <summary>
        /// Persistent manual preference set when player right-click picks a specific magazine.
        /// Guides subsequent auto-reloads toward the same recipe or dominant ammo type until cleared.
        /// </summary>
        public bool hasManualMagPref = false;
        public List<AmmoDef> manualPrefAmmoDefs = new List<AmmoDef>();
        public List<int> manualPrefAmmoCounts = new List<int>();

        /// <summary>
        /// Persistent temporary ammo override for SingleLoad multi-capacity weapons via Reload right-click menu.
        /// Cleared manually ("Restore preset plan") or automatically on out-of-combat PackMagazines.
        /// </summary>
        public AmmoDef tempSingleLoadAmmo;

        /// <summary>
        /// Isolated backup state for the inactive barrel on CE weapons with <see cref="CompUnderBarrel"/>.
        /// Keeps the main barrel's mixed-ammo sequence, seated magazine shell, and manual preferences intact
        /// while switched to the underbarrel (and vice versa).
        /// </summary>
        public bool hasStoredBarrelState = false;
        public bool storedBarrelWasUnderBarrel = false;
        public List<AmmoDef> storedLoadedRounds = new List<AmmoDef>();
        public bool storedHasInsertedMagazine = true;
        public int storedInsertedMagPlanIndex = 0;
        public AmmoSetDef storedInsertedMagAmmoSet;
        public int storedInsertedMagCapacity;
        public ThingDef storedInsertedMagSourceWeaponDef;
        public bool storedHasManualMagPref = false;
        public List<AmmoDef> storedManualPrefAmmoDefs = new List<AmmoDef>();
        public List<int> storedManualPrefAmmoCounts = new List<int>();
        public AmmoDef storedTempSingleLoadAmmo;

        /// <summary>
        /// Transient: specific magazine chosen by player from right-click menu to swap in next.
        /// </summary>
        [Unsaved]
        public Thing_CEMagazine pendingSelectedMag;

        /// <summary>
        /// Transient: true when `pendingSelectedMag` was manually chosen from the right-click menu.
        /// </summary>
        [Unsaved]
        public bool pendingManualMagChoice;

        /// <summary>
        /// Transient: whether the next reload trigger should perform a timed magazine ejection only.
        /// </summary>
        [Unsaved]
        public bool pendingEjectOnly;

        /// <summary>
        /// Transient: specific ammo chosen by player for a tactical Port Load on SingleLoad weapons.
        /// </summary>
        [Unsaved]
        public AmmoDef pendingPortLoadAmmo;

        [Unsaved]
        private CompAmmoUser cachedCompAmmo;

        public CompAmmoUser CompAmmo => cachedCompAmmo ?? (cachedCompAmmo = parent?.TryGetComp<CompAmmoUser>());

        public AmmoDef NextRound => loadedRounds != null && loadedRounds.Count > 0 ? loadedRounds[0] : CompAmmo?.CurrentAmmo;

        public override void PostPostMake()
        {
            base.PostPostMake();
            var ca = CompAmmo;
            bool hasRounds = ca != null && ca.CurMagCount > 0;
            hasInsertedMagazine = hasRounds || (CE_MagazineFedMod.Settings?.autoProvisionEmptyMags ?? true);
            if (hasInsertedMagazine && ca != null)
            {
                insertedMagAmmoSet = ca.CurAmmoSet;
                insertedMagCapacity = ca.MagSize;
                insertedMagSourceWeaponDef = parent?.def;
            }
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            SyncFromCompAmmo();
        }

        /// <summary>
        /// Reconciles `loadedRounds` with `CompAmmoUser.CurMagCount` in case an external mod,
        /// mid-save load, weapon generator, or dev-mode command changed CurMagCount directly.
        /// </summary>
        public void SyncFromCompAmmo()
        {
            var ca = CompAmmo;
            if (ca == null || !ca.UseAmmo || !ca.HasMagazine) return;
            if (loadedRounds == null) loadedRounds = new List<AmmoDef>();

            int target = ca.CurMagCount;
            AmmoDef fill = ca.CurrentAmmo ?? ca.SelectedAmmo ?? ca.CurAmmoSet?.ammoTypes?.FirstOrDefault()?.ammo;

            // Sanitize any stale rounds that no longer belong to CurAmmoSet (e.g. caliber/underbarrel switch)
            if (ca.CurAmmoSet?.ammoTypes != null && fill != null)
            {
                for (int i = 0; i < loadedRounds.Count; i++)
                {
                    AmmoDef r = loadedRounds[i];
                    if (r == null || !IsValidForSet(ca.CurAmmoSet, r))
                    {
                        loadedRounds[i] = fill;
                    }
                }
            }

            if (loadedRounds.Count < target)
            {
                int diff = target - loadedRounds.Count;
                for (int i = 0; i < diff; i++)
                {
                    if (fill != null) loadedRounds.Add(fill);
                }
            }
            else if (loadedRounds.Count > target)
            {
                int remove = loadedRounds.Count - target;
                loadedRounds.RemoveRange(0, remove);
            }

            if (MagazineUtility.IsMagazineFedWeapon(ca) && loadedRounds.Count > 0 && !hasInsertedMagazine)
            {
                hasInsertedMagazine = true;
                insertedMagAmmoSet = ca.CurAmmoSet;
                insertedMagCapacity = ca.MagSize;
                insertedMagSourceWeaponDef = parent?.def;
            }

            if (loadedRounds.Count > 0 && loadedRounds[0] != null && ca.CurrentAmmo != loadedRounds[0])
            {
                ca.CurrentAmmo = loadedRounds[0];
            }
        }

        /// <summary>
        /// Pushes `loadedRounds` state into `CompAmmoUser.CurMagCount` and `CompAmmoUser.CurrentAmmo`.
        /// </summary>
        public void PushToCompAmmo()
        {
            var ca = CompAmmo;
            if (ca == null) return;
            if (loadedRounds == null) loadedRounds = new List<AmmoDef>();

            if (loadedRounds.Count > 0 && loadedRounds[0] != null)
            {
                ca.CurrentAmmo = loadedRounds[0];
            }
            ca.CurMagCount = loadedRounds.Count;
        }

        /// <summary>
        /// Consumes `count` rounds from the front of `loadedRounds` after firing.
        /// </summary>
        public void ConsumeFiredRounds(int count)
        {
            if (loadedRounds == null) loadedRounds = new List<AmmoDef>();
            if (count <= 0) count = 1;
            int remove = Math.Min(count, loadedRounds.Count);
            if (remove > 0)
            {
                loadedRounds.RemoveRange(0, remove);
            }

            var ca = CompAmmo;
            if (ca != null && loadedRounds.Count > 0 && loadedRounds[0] != null)
            {
                ca.CurrentAmmo = loadedRounds[0];
            }
        }

        /// <summary>
        /// Ejects the currently inserted magazine as a physical Thing_CEMagazine into pawn inventory (or ground).
        /// </summary>
        public Thing_CEMagazine EjectInsertedMagazine(Pawn holder)
        {
            var ca = CompAmmo;
            if (ca == null || !MagazineUtility.IsMagazineFedWeapon(ca)) return null;
            SyncFromCompAmmo();

            if (!hasInsertedMagazine && loadedRounds.Count == 0) return null;
            if (holder == null && parent.MapHeld == null) return null;

            AmmoSetDef set = insertedMagAmmoSet ?? ca.CurAmmoSet;
            int cap = insertedMagCapacity > 0 ? insertedMagCapacity : ca.MagSize;
            ThingDef sourceDef = insertedMagSourceWeaponDef ?? parent?.def;
            var mag = Thing_CEMagazine.Create(set, cap, insertedMagPlanIndex, sourceDef);
            mag.rounds.AddRange(loadedRounds);

            bool placed = false;
            if (holder != null)
            {
                placed = holder.inventory?.innerContainer != null && holder.inventory.innerContainer.TryAdd(mag, true);
                if (!placed && holder.MapHeld != null)
                {
                    placed = GenPlace.TryPlaceThing(mag, holder.PositionHeld, holder.MapHeld, ThingPlaceMode.Near);
                }
            }
            else if (parent.MapHeld != null)
            {
                placed = GenPlace.TryPlaceThing(mag, parent.PositionHeld, parent.MapHeld, ThingPlaceMode.Near);
            }

            if (!placed)
            {
                if (!mag.Destroyed) mag.Destroy(DestroyMode.Vanish);
                return null;
            }

            loadedRounds.Clear();
            hasInsertedMagazine = false;
            insertedMagSourceWeaponDef = null;
            ca.CurMagCount = 0;
            holder?.TryGetComp<CompInventory>()?.UpdateInventory();

            return mag;
        }

        /// <summary>
        /// Inserts a physical Thing_CEMagazine from inventory into this weapon, destroying the inventory entity.
        /// </summary>
        public bool InsertMagazine(Thing_CEMagazine mag, Pawn holder)
        {
            var ca = CompAmmo;
            if (ca == null || mag == null || mag.Destroyed) return false;
            if (!mag.Matches(ca.CurAmmoSet, ca.MagSize)) return false;

            // Eject any currently seated magazine first
            if (hasInsertedMagazine || loadedRounds.Count > 0)
            {
                EjectInsertedMagazine(holder);
            }

            loadedRounds.Clear();
            loadedRounds.AddRange(mag.rounds);
            hasInsertedMagazine = true;
            insertedMagPlanIndex = mag.preferredPlanIndex >= 0 ? mag.preferredPlanIndex : 0;
            insertedMagAmmoSet = mag.ammoSet;
            insertedMagCapacity = mag.capacity;
            insertedMagSourceWeaponDef = mag.sourceWeaponDef ?? parent?.def;

            // Remove magazine entity from inventory/map since it now lives inside the weapon
            if (mag.holdingOwner != null)
            {
                mag.holdingOwner.Remove(mag);
            }
            if (!mag.Destroyed)
            {
                mag.Destroy(DestroyMode.Vanish);
            }

            PushToCompAmmo();
            AmmoDef dom = MagazineUtility.GetPrimaryDominantAmmo(loadedRounds);
            if (dom != null)
            {
                ca.SelectedAmmo = dom;
            }
            holder?.TryGetComp<CompInventory>()?.UpdateInventory();
            return true;
        }

        public void SetManualMagPreference(Pawn holder, Thing_CEMagazine mag)
        {
            if (mag == null)
            {
                ClearManualMagPreference();
                return;
            }

            if (manualPrefAmmoDefs == null) manualPrefAmmoDefs = new List<AmmoDef>();
            if (manualPrefAmmoCounts == null) manualPrefAmmoCounts = new List<int>();
            manualPrefAmmoDefs.Clear();
            manualPrefAmmoCounts.Clear();

            var comp = MagazineUtility.ResolveMagazineComposition(holder, mag);
            foreach (var kv in comp)
            {
                if (kv.Key != null && kv.Value > 0)
                {
                    manualPrefAmmoDefs.Add(kv.Key);
                    manualPrefAmmoCounts.Add(kv.Value);
                }
            }

            hasManualMagPref = manualPrefAmmoDefs.Count > 0;
            var ca = CompAmmo;
            if (ca != null)
            {
                AmmoDef dom = MagazineUtility.GetPrimaryDominantAmmo(mag.rounds) ?? mag.NextRound;
                if (dom != null)
                {
                    ca.SelectedAmmo = dom;
                }
            }
        }

        public void ClearManualMagPreference()
        {
            hasManualMagPref = false;
            manualPrefAmmoDefs?.Clear();
            manualPrefAmmoCounts?.Clear();
        }

        public Dictionary<AmmoDef, int> GetManualPrefComposition()
        {
            if (!hasManualMagPref || manualPrefAmmoDefs == null || manualPrefAmmoCounts == null || manualPrefAmmoDefs.Count == 0)
            {
                return null;
            }

            var dict = new Dictionary<AmmoDef, int>();
            int n = Math.Min(manualPrefAmmoDefs.Count, manualPrefAmmoCounts.Count);
            for (int i = 0; i < n; i++)
            {
                AmmoDef def = manualPrefAmmoDefs[i];
                int cnt = manualPrefAmmoCounts[i];
                if (def != null && cnt > 0)
                {
                    if (dict.TryGetValue(def, out int existing)) dict[def] = existing + cnt;
                    else dict[def] = cnt;
                }
            }
            return dict.Count > 0 ? dict : null;
        }

        public string GetManualPrefCompactSummary()
        {
            var comp = GetManualPrefComposition();
            if (comp == null || comp.Count == 0) return "";
            if (comp.Count == 1)
            {
                return MagazineUtility.GetShortAmmoLabel(comp.First().Key);
            }
            return string.Join("+", comp.OrderByDescending(kv => kv.Value).Take(3).Select(kv => $"{kv.Value}{MagazineUtility.GetShortAmmoLabel(kv.Key)}"));
        }

        public void ClearTempSingleLoadAmmo()
        {
            tempSingleLoadAmmo = null;
        }

        /// <summary>
        /// Determines the next AmmoDef to load into a single-load multi-capacity weapon (e.g. pump shotgun)
        /// according to the pawn's AmmoPlan (or active right-click tactical override), and whether it should be inserted at index 0.
        /// </summary>
        public bool TryGetNextSingleLoadPlannedAmmo(Pawn pawn, out AmmoDef desiredAmmo, out bool insertAtFront)
        {
            desiredAmmo = null;
            insertAtFront = false;

            var ca = CompAmmo;
            if (ca == null || !MagazineUtility.IsSingleLoadMultiCapacityWeapon(ca)) return false;
            // Only player-controlled / colony pawns have custom mixed-ammo plans; avoid creating save entries for transient NPCs
            if (pawn == null || (pawn.Faction != Faction.OfPlayer && !pawn.IsColonist && !pawn.IsColonyMech)) return false;
            SyncFromCompAmmo();

            if (loadedRounds.Count >= ca.MagSize) return false;

            if (tempSingleLoadAmmo != null)
            {
                if (!IsValidForSet(ca.CurAmmoSet, tempSingleLoadAmmo))
                {
                    tempSingleLoadAmmo = null;
                }
                else if (MagazineUtility.CountLooseAmmoInInventory(pawn, tempSingleLoadAmmo) > 0)
                {
                    desiredAmmo = tempSingleLoadAmmo;
                    insertAtFront = false;
                    return true;
                }
            }

            var mgr = GameComponent_MagazineManager.Instance;
            var config = mgr?.GetOrCreateConfig(pawn, ca);
            if (config == null) return false;

            var plan = config.GetPlan(0);
            plan.Normalize();

            if (loadedRounds.Count == 0 || plan.IsPrefixMatch(loadedRounds))
            {
                // Filling from empty or continuing a prefix: append next slot
                desiredAmmo = plan.slots[loadedRounds.Count];
                insertAtFront = false;
                return desiredAmmo != null;
            }

            if (plan.IsSuffixMatch(loadedRounds))
            {
                // Normal post-fire top-up: missing front rounds are indices 0..(missing-1),
                // push index (missing-1) to front so full sequence restores exact firing order!
                int missing = plan.capacity - loadedRounds.Count;
                desiredAmmo = plan.slots[missing - 1];
                insertAtFront = true;
                return desiredAmmo != null;
            }

            // Fallback: use slot at current count
            int idx = Math.Min(loadedRounds.Count, plan.capacity - 1);
            desiredAmmo = plan.slots[idx];
            insertAtFront = false;
            return desiredAmmo != null;
        }

        public string GetLoadedBreakdownSummary()
        {
            SyncFromCompAmmo();
            return FormatRoundsBreakdown(loadedRounds);
        }

        public static string FormatRoundsBreakdown(List<AmmoDef> rounds)
        {
            if (rounds == null || rounds.Count == 0) return "CEMF_MagEmpty".Translate();
            var dict = new Dictionary<AmmoDef, int>();
            for (int i = 0; i < rounds.Count; i++)
            {
                var ad = rounds[i];
                if (ad == null) continue;
                if (dict.TryGetValue(ad, out int cur)) dict[ad] = cur + 1;
                else dict[ad] = 1;
            }
            return string.Join(", ", dict.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Value}x {MagazineUtility.GetShortAmmoLabel(kv.Key)}"));
        }

        private static bool IsValidForSet(AmmoSetDef set, AmmoDef def)
        {
            if (set?.ammoTypes == null || def == null) return false;
            for (int i = 0; i < set.ammoTypes.Count; i++)
            {
                if (set.ammoTypes[i].ammo == def) return true;
            }
            return false;
        }

        /// <summary>
        /// Called right before CE's <see cref="CompUnderBarrel.SwitchToUB"/> or <c>SwithToB</c> swaps CompAmmoUser.props.
        /// Saves the outgoing barrel's exact mixed-ammo sequence and seated magazine metadata into the inactive-barrel slot,
        /// and restores the incoming barrel's previously saved state (if any).
        /// </summary>
        public void BeginBarrelSwitch(bool switchingToUnderBarrel, bool outgoingWillUnload = false)
        {
            var compUb = parent?.TryGetComp<CompUnderBarrel>();
            if (compUb != null && compUb.OneAmmoHolder) return;
            if (hasStoredBarrelState && storedBarrelWasUnderBarrel != switchingToUnderBarrel) return;

            if (!outgoingWillUnload)
            {
                SyncFromCompAmmo();
            }

            pendingSelectedMag = null;
            pendingManualMagChoice = false;
            pendingEjectOnly = false;
            pendingPortLoadAmmo = null;

            if (outgoingWillUnload)
            {
                loadedRounds?.Clear();
                hasInsertedMagazine = false;
                insertedMagAmmoSet = null;
                insertedMagCapacity = 0;
                insertedMagSourceWeaponDef = null;
            }

            if (loadedRounds == null) loadedRounds = new List<AmmoDef>();
            if (storedLoadedRounds == null) storedLoadedRounds = new List<AmmoDef>();
            if (manualPrefAmmoDefs == null) manualPrefAmmoDefs = new List<AmmoDef>();
            if (manualPrefAmmoCounts == null) manualPrefAmmoCounts = new List<int>();
            if (storedManualPrefAmmoDefs == null) storedManualPrefAmmoDefs = new List<AmmoDef>();
            if (storedManualPrefAmmoCounts == null) storedManualPrefAmmoCounts = new List<int>();

            if (!hasStoredBarrelState)
            {
                // First switch: archive outgoing barrel and initialize incoming barrel clean for Postfix SyncFromCompAmmo
                storedLoadedRounds.Clear();
                storedLoadedRounds.AddRange(loadedRounds);
                storedHasInsertedMagazine = hasInsertedMagazine;
                storedInsertedMagPlanIndex = insertedMagPlanIndex;
                storedInsertedMagAmmoSet = insertedMagAmmoSet;
                storedInsertedMagCapacity = insertedMagCapacity;
                storedInsertedMagSourceWeaponDef = insertedMagSourceWeaponDef;
                storedHasManualMagPref = hasManualMagPref;
                storedManualPrefAmmoDefs.Clear();
                storedManualPrefAmmoDefs.AddRange(manualPrefAmmoDefs);
                storedManualPrefAmmoCounts.Clear();
                storedManualPrefAmmoCounts.AddRange(manualPrefAmmoCounts);
                storedTempSingleLoadAmmo = tempSingleLoadAmmo;

                hasStoredBarrelState = true;
                storedBarrelWasUnderBarrel = !switchingToUnderBarrel;

                loadedRounds.Clear();
                hasInsertedMagazine = false;
                insertedMagPlanIndex = 0;
                insertedMagAmmoSet = null;
                insertedMagCapacity = 0;
                insertedMagSourceWeaponDef = null;
                hasManualMagPref = false;
                manualPrefAmmoDefs.Clear();
                manualPrefAmmoCounts.Clear();
                tempSingleLoadAmmo = null;
            }
            else
            {
                // Swap active <-> stored barrel states
                var tmpRounds = loadedRounds;
                loadedRounds = storedLoadedRounds;
                storedLoadedRounds = tmpRounds;

                bool tmpHasMag = hasInsertedMagazine;
                hasInsertedMagazine = storedHasInsertedMagazine;
                storedHasInsertedMagazine = tmpHasMag;

                int tmpPlanIdx = insertedMagPlanIndex;
                insertedMagPlanIndex = storedInsertedMagPlanIndex;
                storedInsertedMagPlanIndex = tmpPlanIdx;

                AmmoSetDef tmpSet = insertedMagAmmoSet;
                insertedMagAmmoSet = storedInsertedMagAmmoSet;
                storedInsertedMagAmmoSet = tmpSet;

                int tmpCap = insertedMagCapacity;
                insertedMagCapacity = storedInsertedMagCapacity;
                storedInsertedMagCapacity = tmpCap;

                ThingDef tmpSrc = insertedMagSourceWeaponDef;
                insertedMagSourceWeaponDef = storedInsertedMagSourceWeaponDef;
                storedInsertedMagSourceWeaponDef = tmpSrc;

                bool tmpHasPref = hasManualMagPref;
                hasManualMagPref = storedHasManualMagPref;
                storedHasManualMagPref = tmpHasPref;

                var tmpPrefDefs = manualPrefAmmoDefs;
                manualPrefAmmoDefs = storedManualPrefAmmoDefs;
                storedManualPrefAmmoDefs = tmpPrefDefs;

                var tmpPrefCounts = manualPrefAmmoCounts;
                manualPrefAmmoCounts = storedManualPrefAmmoCounts;
                storedManualPrefAmmoCounts = tmpPrefCounts;

                AmmoDef tmpTempAmmo = tempSingleLoadAmmo;
                tempSingleLoadAmmo = storedTempSingleLoadAmmo;
                storedTempSingleLoadAmmo = tmpTempAmmo;

                storedBarrelWasUnderBarrel = !switchingToUnderBarrel;
            }
        }

        /// <summary>
        /// Called right after CE's barrel switch finishes so the newly active barrel reconciles cleanly with CompAmmoUser.
        /// </summary>
        public void CompleteBarrelSwitch()
        {
            SyncFromCompAmmo();
        }

        /// <summary>
        /// Returns the known loaded rounds list for either the active or inactive barrel (for UI preview in Window_MagazineManager).
        /// </summary>
        public List<AmmoDef> GetRoundsForBarrel(bool wantUnderBarrel, out bool barrelHasInsertedMag, out int barrelPlanIndex)
        {
            var compUb = parent?.TryGetComp<CompUnderBarrel>();
            bool currentlyUb = compUb != null && compUb.usingUnderBarrel;
            if (wantUnderBarrel == currentlyUb || (compUb != null && compUb.OneAmmoHolder))
            {
                SyncFromCompAmmo();
                barrelHasInsertedMag = hasInsertedMagazine;
                barrelPlanIndex = insertedMagPlanIndex;
                return loadedRounds ?? new List<AmmoDef>();
            }

            if (hasStoredBarrelState && storedBarrelWasUnderBarrel == wantUnderBarrel)
            {
                barrelHasInsertedMag = storedHasInsertedMagazine;
                barrelPlanIndex = storedInsertedMagPlanIndex;
                return storedLoadedRounds ?? new List<AmmoDef>();
            }

            // Inactive barrel has never been switched to yet: derive from CompUnderBarrel's saved count/ammo
            barrelHasInsertedMag = false;
            barrelPlanIndex = 0;
            var result = new List<AmmoDef>();
            if (compUb != null)
            {
                int count = wantUnderBarrel ? compUb.UnderBarrelMagCount : compUb.mainGunMagCount;
                AmmoDef ammo = wantUnderBarrel
                    ? (compUb.UnderBarrelLoadedAmmo ?? compUb.Props?.propsUnderBarrel?.ammoSet?.ammoTypes?.FirstOrDefault()?.ammo)
                    : (compUb.mainGunLoadedAmmo ?? parent?.def?.GetCompProperties<CompProperties_AmmoUser>()?.ammoSet?.ammoTypes?.FirstOrDefault()?.ammo);
                if (count > 0 && ammo != null)
                {
                    barrelHasInsertedMag = true;
                    for (int i = 0; i < count; i++) result.Add(ammo);
                }
            }
            return result;
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Collections.Look(ref loadedRounds, "loadedRounds", LookMode.Def);
            Scribe_Values.Look(ref hasInsertedMagazine, "hasInsertedMagazine", true, true);
            Scribe_Values.Look(ref insertedMagPlanIndex, "insertedMagPlanIndex", 0);
            Scribe_Defs.Look(ref insertedMagAmmoSet, "insertedMagAmmoSet");
            Scribe_Values.Look(ref insertedMagCapacity, "insertedMagCapacity", 0);
            Scribe_Defs.Look(ref insertedMagSourceWeaponDef, "insertedMagSourceWeaponDef");
            Scribe_Values.Look(ref hasManualMagPref, "hasManualMagPref", false);
            Scribe_Collections.Look(ref manualPrefAmmoDefs, "manualPrefAmmoDefs", LookMode.Def);
            Scribe_Collections.Look(ref manualPrefAmmoCounts, "manualPrefAmmoCounts", LookMode.Value);
            Scribe_Defs.Look(ref tempSingleLoadAmmo, "tempSingleLoadAmmo");

            Scribe_Values.Look(ref hasStoredBarrelState, "hasStoredBarrelState", false);
            Scribe_Values.Look(ref storedBarrelWasUnderBarrel, "storedBarrelWasUnderBarrel", false);
            Scribe_Collections.Look(ref storedLoadedRounds, "storedLoadedRounds", LookMode.Def);
            Scribe_Values.Look(ref storedHasInsertedMagazine, "storedHasInsertedMagazine", true);
            Scribe_Values.Look(ref storedInsertedMagPlanIndex, "storedInsertedMagPlanIndex", 0);
            Scribe_Defs.Look(ref storedInsertedMagAmmoSet, "storedInsertedMagAmmoSet");
            Scribe_Values.Look(ref storedInsertedMagCapacity, "storedInsertedMagCapacity", 0);
            Scribe_Defs.Look(ref storedInsertedMagSourceWeaponDef, "storedInsertedMagSourceWeaponDef");
            Scribe_Values.Look(ref storedHasManualMagPref, "storedHasManualMagPref", false);
            Scribe_Collections.Look(ref storedManualPrefAmmoDefs, "storedManualPrefAmmoDefs", LookMode.Def);
            Scribe_Collections.Look(ref storedManualPrefAmmoCounts, "storedManualPrefAmmoCounts", LookMode.Value);
            Scribe_Defs.Look(ref storedTempSingleLoadAmmo, "storedTempSingleLoadAmmo");

            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (loadedRounds == null) loadedRounds = new List<AmmoDef>();
                loadedRounds.RemoveAll(r => r == null);
                if (storedLoadedRounds == null) storedLoadedRounds = new List<AmmoDef>();
                storedLoadedRounds.RemoveAll(r => r == null);
                if (insertedMagAmmoSet != null) insertedMagAmmoSet = MagazineUtility.GetCanonicalAmmoSet(insertedMagAmmoSet);
                if (storedInsertedMagAmmoSet != null) storedInsertedMagAmmoSet = MagazineUtility.GetCanonicalAmmoSet(storedInsertedMagAmmoSet);

                SanitizeManualPrefLists(ref manualPrefAmmoDefs, ref manualPrefAmmoCounts, ref hasManualMagPref);
                SanitizeManualPrefLists(ref storedManualPrefAmmoDefs, ref storedManualPrefAmmoCounts, ref storedHasManualMagPref);
            }
        }

        private static void SanitizeManualPrefLists(ref List<AmmoDef> defs, ref List<int> counts, ref bool hasPref)
        {
            if (defs == null) defs = new List<AmmoDef>();
            if (counts == null) counts = new List<int>();
            int pairCount = Math.Min(defs.Count, counts.Count);
            var cleanDefs = new List<AmmoDef>(pairCount);
            var cleanCounts = new List<int>(pairCount);
            for (int i = 0; i < pairCount; i++)
            {
                if (defs[i] != null && counts[i] > 0)
                {
                    cleanDefs.Add(defs[i]);
                    cleanCounts.Add(counts[i]);
                }
            }
            defs = cleanDefs;
            counts = cleanCounts;
            if (defs.Count == 0)
            {
                hasPref = false;
            }
        }
    }
}
