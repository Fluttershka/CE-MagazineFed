using System;
using System.Collections.Generic;
using CombatExtended;
using UnityEngine;
using Verse;

namespace CE_MagazineFed
{
    /// <summary>
    /// Describes the custom visual appearance of a magazine.
    /// </summary>
    public struct MagazineVisualInfo
    {
        public static readonly Vector2 DefaultDrawSize = new Vector2(0.75f, 0.75f);

        public string texPath;
        public string emptyTexPath;
        public Vector2 drawSize;
        public Color color;

        public MagazineVisualInfo(string texPath, string emptyTexPath = null, Vector2? drawSize = null, Color? color = null)
        {
            this.texPath = texPath;
            this.emptyTexPath = emptyTexPath;
            this.drawSize = drawSize.HasValue ? NormalizeDrawSize(drawSize.Value) : DefaultDrawSize;
            this.color = color.HasValue ? NormalizeColor(color.Value) : Color.white;
        }

        public static Vector2 NormalizeDrawSize(Vector2 size)
        {
            return (size.x > 0f && size.y > 0f) ? size : DefaultDrawSize;
        }

        public static Color NormalizeColor(Color col)
        {
            return col.a > 0f ? col : Color.white;
        }

        public string ResolveTexPath(bool isEmpty)
        {
            if (isEmpty && !string.IsNullOrEmpty(emptyTexPath))
            {
                return emptyTexPath;
            }
            return !string.IsNullOrEmpty(texPath) ? texPath : emptyTexPath;
        }
    }

    /// <summary>
    /// Dynamic resolver callback for C# mods that want full runtime control over magazine textures.
    /// Return true and populate <paramref name="visual"/> to override; return false to continue fallback chain.
    /// </summary>
    public delegate bool MagazineVisualResolver(ThingDef weaponDef, AmmoSetDef ammoSet, int capacity, bool isEmpty, ref MagazineVisualInfo visual);

    /// <summary>
    /// Public C# API &amp; unified XML/runtime resolver for custom magazine textures.
    /// Resolution order:
    /// 1. Registered dynamic resolvers (highest priority first)
    /// 2. Runtime weapon registration (by ThingDef or defName)
    /// 3. Weapon ThingDef XML MagazineTextureExtension
    /// 4. Weapon ThingDef XML FeedModeExtension (magazineTexPath shorthand)
    /// 5. Runtime AmmoSetDef registration (capacity-specific, then general)
    /// 6. AmmoSetDef XML MagazineTextureExtension
    /// 7. Built-in default CE_MagazineFed caliber/capacity icons
    /// </summary>
    public static class MagazineTextureAPI
    {
        private struct AmmoSetCapacityKey : IEquatable<AmmoSetCapacityKey>
        {
            public readonly AmmoSetDef ammoSet;
            public readonly int capacity;

            public AmmoSetCapacityKey(AmmoSetDef ammoSet, int capacity)
            {
                this.ammoSet = ammoSet;
                this.capacity = capacity;
            }

            public bool Equals(AmmoSetCapacityKey other) => ammoSet == other.ammoSet && capacity == other.capacity;
            public override bool Equals(object obj) => obj is AmmoSetCapacityKey other && Equals(other);
            public override int GetHashCode() => unchecked(((ammoSet != null ? ammoSet.GetHashCode() : 0) * 397) ^ capacity);
        }

        private struct AmmoSetNameCapacityKey : IEquatable<AmmoSetNameCapacityKey>
        {
            public readonly string ammoSetDefName;
            public readonly int capacity;

            public AmmoSetNameCapacityKey(string ammoSetDefName, int capacity)
            {
                this.ammoSetDefName = ammoSetDefName;
                this.capacity = capacity;
            }

            public bool Equals(AmmoSetNameCapacityKey other) => string.Equals(ammoSetDefName, other.ammoSetDefName, StringComparison.Ordinal) && capacity == other.capacity;
            public override bool Equals(object obj) => obj is AmmoSetNameCapacityKey other && Equals(other);
            public override int GetHashCode() => unchecked(((ammoSetDefName != null ? ammoSetDefName.GetHashCode() : 0) * 397) ^ capacity);
        }

        private struct ResolverEntry
        {
            public int priority;
            public MagazineVisualResolver resolver;
        }

        private static readonly object RegistryLock = new object();
        private static readonly Dictionary<ThingDef, MagazineVisualInfo> WeaponRegistry = new Dictionary<ThingDef, MagazineVisualInfo>();
        private static readonly Dictionary<string, MagazineVisualInfo> WeaponNameRegistry = new Dictionary<string, MagazineVisualInfo>(StringComparer.Ordinal);
        private static readonly Dictionary<AmmoSetDef, MagazineVisualInfo> AmmoSetRegistry = new Dictionary<AmmoSetDef, MagazineVisualInfo>();
        private static readonly Dictionary<string, MagazineVisualInfo> AmmoSetNameRegistry = new Dictionary<string, MagazineVisualInfo>(StringComparer.Ordinal);
        private static readonly Dictionary<AmmoSetCapacityKey, MagazineVisualInfo> AmmoSetCapacityRegistry = new Dictionary<AmmoSetCapacityKey, MagazineVisualInfo>();
        private static readonly Dictionary<AmmoSetNameCapacityKey, MagazineVisualInfo> AmmoSetNameCapacityRegistry = new Dictionary<AmmoSetNameCapacityKey, MagazineVisualInfo>();
        private static readonly List<ResolverEntry> DynamicResolvers = new List<ResolverEntry>();
        private static readonly HashSet<string> WarnedMissingTexPaths = new HashSet<string>(StringComparer.Ordinal);

        private static volatile int visualRegistryVersion = 1;
        private static volatile bool hasDynamicResolvers = false;

        internal static int VisualRegistryVersion => visualRegistryVersion;
        internal static bool HasDynamicResolvers => hasDynamicResolvers;

        public static void RegisterWeaponTexture(ThingDef weaponDef, string texPath, string emptyTexPath = null, Vector2? drawSize = null, Color? color = null)
        {
            if (weaponDef == null) throw new ArgumentNullException(nameof(weaponDef));
            if (string.IsNullOrEmpty(texPath) && string.IsNullOrEmpty(emptyTexPath)) return;

            lock (RegistryLock)
            {
                WeaponRegistry[weaponDef] = new MagazineVisualInfo(texPath, emptyTexPath, drawSize, color);
                visualRegistryVersion++;
            }
        }

        public static void RegisterWeaponTexture(string weaponDefName, string texPath, string emptyTexPath = null, Vector2? drawSize = null, Color? color = null)
        {
            if (string.IsNullOrEmpty(weaponDefName)) throw new ArgumentNullException(nameof(weaponDefName));
            if (string.IsNullOrEmpty(texPath) && string.IsNullOrEmpty(emptyTexPath)) return;

            lock (RegistryLock)
            {
                WeaponNameRegistry[weaponDefName] = new MagazineVisualInfo(texPath, emptyTexPath, drawSize, color);
                visualRegistryVersion++;
            }
        }

        public static bool UnregisterWeaponTexture(ThingDef weaponDef)
        {
            if (weaponDef == null) return false;
            lock (RegistryLock)
            {
                bool removed = WeaponRegistry.Remove(weaponDef);
                if (removed) visualRegistryVersion++;
                return removed;
            }
        }

        public static bool UnregisterWeaponTexture(string weaponDefName)
        {
            if (string.IsNullOrEmpty(weaponDefName)) return false;
            lock (RegistryLock)
            {
                bool removed = WeaponNameRegistry.Remove(weaponDefName);
                if (removed) visualRegistryVersion++;
                return removed;
            }
        }

        public static void RegisterAmmoSetTexture(AmmoSetDef ammoSet, string texPath, string emptyTexPath = null, int? capacity = null, Vector2? drawSize = null, Color? color = null)
        {
            if (ammoSet == null) throw new ArgumentNullException(nameof(ammoSet));
            if (string.IsNullOrEmpty(texPath) && string.IsNullOrEmpty(emptyTexPath)) return;

            var info = new MagazineVisualInfo(texPath, emptyTexPath, drawSize, color);
            lock (RegistryLock)
            {
                if (capacity.HasValue)
                {
                    AmmoSetCapacityRegistry[new AmmoSetCapacityKey(ammoSet, capacity.Value)] = info;
                }
                else
                {
                    AmmoSetRegistry[ammoSet] = info;
                }
                visualRegistryVersion++;
            }
        }

        public static void RegisterAmmoSetTexture(string ammoSetDefName, string texPath, string emptyTexPath = null, int? capacity = null, Vector2? drawSize = null, Color? color = null)
        {
            if (string.IsNullOrEmpty(ammoSetDefName)) throw new ArgumentNullException(nameof(ammoSetDefName));
            if (string.IsNullOrEmpty(texPath) && string.IsNullOrEmpty(emptyTexPath)) return;

            var info = new MagazineVisualInfo(texPath, emptyTexPath, drawSize, color);
            lock (RegistryLock)
            {
                if (capacity.HasValue)
                {
                    AmmoSetNameCapacityRegistry[new AmmoSetNameCapacityKey(ammoSetDefName, capacity.Value)] = info;
                }
                else
                {
                    AmmoSetNameRegistry[ammoSetDefName] = info;
                }
                visualRegistryVersion++;
            }
        }

        public static bool UnregisterAmmoSetTexture(AmmoSetDef ammoSet, int? capacity = null)
        {
            if (ammoSet == null) return false;
            lock (RegistryLock)
            {
                bool removed = capacity.HasValue
                    ? AmmoSetCapacityRegistry.Remove(new AmmoSetCapacityKey(ammoSet, capacity.Value))
                    : AmmoSetRegistry.Remove(ammoSet);
                if (removed) visualRegistryVersion++;
                return removed;
            }
        }

        public static bool UnregisterAmmoSetTexture(string ammoSetDefName, int? capacity = null)
        {
            if (string.IsNullOrEmpty(ammoSetDefName)) return false;
            lock (RegistryLock)
            {
                bool removed = capacity.HasValue
                    ? AmmoSetNameCapacityRegistry.Remove(new AmmoSetNameCapacityKey(ammoSetDefName, capacity.Value))
                    : AmmoSetNameRegistry.Remove(ammoSetDefName);
                if (removed) visualRegistryVersion++;
                return removed;
            }
        }

        public static void RegisterResolver(MagazineVisualResolver resolver, int priority = 0)
        {
            if (resolver == null) throw new ArgumentNullException(nameof(resolver));
            lock (RegistryLock)
            {
                DynamicResolvers.RemoveAll(r => r.resolver == resolver);
                DynamicResolvers.Add(new ResolverEntry { priority = priority, resolver = resolver });
                DynamicResolvers.Sort((a, b) => b.priority.CompareTo(a.priority));
                hasDynamicResolvers = DynamicResolvers.Count > 0;
                visualRegistryVersion++;
            }
        }

        public static bool UnregisterResolver(MagazineVisualResolver resolver)
        {
            if (resolver == null) return false;
            lock (RegistryLock)
            {
                int removed = DynamicResolvers.RemoveAll(r => r.resolver == resolver);
                if (removed > 0)
                {
                    hasDynamicResolvers = DynamicResolvers.Count > 0;
                    visualRegistryVersion++;
                    return true;
                }
                return false;
            }
        }

        /// <summary>
        /// Notifies Thing_CEMagazine graphic caches to refresh after external dynamic state changes.
        /// </summary>
        public static void InvalidateCaches()
        {
            lock (RegistryLock)
            {
                visualRegistryVersion++;
            }
        }

        public static bool HasCustomMagazineTexture(ThingDef weaponDef, AmmoSetDef ammoSet, int capacity)
        {
            return TryResolveCustomVisual(weaponDef, ammoSet, capacity, isEmpty: false, out _)
                || TryResolveCustomVisual(weaponDef, ammoSet, capacity, isEmpty: true, out _);
        }

        public static bool TryResolveCustomVisual(ThingDef weaponDef, AmmoSetDef ammoSet, int capacity, bool isEmpty, out MagazineVisualInfo visual)
        {
            visual = default;

            // 1. Registered dynamic resolvers (highest priority first)
            if (hasDynamicResolvers)
            {
                List<ResolverEntry> snapshot;
                lock (RegistryLock)
                {
                    snapshot = new List<ResolverEntry>(DynamicResolvers);
                }
                for (int i = 0; i < snapshot.Count; i++)
                {
                    var candidate = new MagazineVisualInfo(null, null, MagazineVisualInfo.DefaultDrawSize, Color.white);
                    try
                    {
                        if (snapshot[i].resolver(weaponDef, ammoSet, capacity, isEmpty, ref candidate)
                            && !string.IsNullOrEmpty(candidate.ResolveTexPath(isEmpty)))
                        {
                            candidate.drawSize = MagazineVisualInfo.NormalizeDrawSize(candidate.drawSize);
                            candidate.color = MagazineVisualInfo.NormalizeColor(candidate.color);
                            visual = candidate;
                            return true;
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warning($"[CE_MagazineFed] Custom MagazineVisualResolver threw exception: {ex.Message}");
                    }
                }
            }

            // 2. Runtime weapon registry (ThingDef or defName)
            if (weaponDef != null)
            {
                lock (RegistryLock)
                {
                    if (WeaponRegistry.TryGetValue(weaponDef, out visual) && !string.IsNullOrEmpty(visual.ResolveTexPath(isEmpty)))
                    {
                        return true;
                    }
                    if (!string.IsNullOrEmpty(weaponDef.defName)
                        && WeaponNameRegistry.TryGetValue(weaponDef.defName, out visual)
                        && !string.IsNullOrEmpty(visual.ResolveTexPath(isEmpty)))
                    {
                        return true;
                    }
                }

                // 3. Weapon ThingDef XML MagazineTextureExtension
                var texExt = weaponDef.GetModExtension<MagazineTextureExtension>();
                if (texExt != null && texExt.TryResolveVisual(capacity, isEmpty, out visual)
                    && !string.IsNullOrEmpty(visual.ResolveTexPath(isEmpty)))
                {
                    return true;
                }

                // 4. Weapon ThingDef XML FeedModeExtension shorthand
                var feedExt = weaponDef.GetModExtension<FeedModeExtension>();
                if (feedExt != null && (!string.IsNullOrEmpty(feedExt.magazineTexPath) || !string.IsNullOrEmpty(feedExt.emptyMagazineTexPath)))
                {
                    visual = new MagazineVisualInfo(
                        feedExt.magazineTexPath,
                        feedExt.emptyMagazineTexPath,
                        MagazineVisualInfo.NormalizeDrawSize(feedExt.magazineDrawSize),
                        MagazineVisualInfo.NormalizeColor(feedExt.magazineColor));
                    return true;
                }
            }

            // 5. Runtime AmmoSetDef registry (exact capacity first, then general; also falls back to canonical oneAmmoHolder AmmoSetDef)
            if (ammoSet != null)
            {
                AmmoSetDef canonicalSet = MagazineUtility.GetCanonicalAmmoSet(ammoSet);
                // 5. Runtime C# AmmoSet registrations (exact set, then canonical set)
                if (TryResolveAmmoSetRegistry(ammoSet, capacity, isEmpty, out visual))
                {
                    return true;
                }
                if (canonicalSet != null && canonicalSet != ammoSet
                    && TryResolveAmmoSetRegistry(canonicalSet, capacity, isEmpty, out visual))
                {
                    return true;
                }
                // 6. AmmoSetDef XML MagazineTextureExtension (exact set, then canonical set)
                if (TryResolveAmmoSetXmlExtension(ammoSet, capacity, isEmpty, out visual))
                {
                    return true;
                }
                if (canonicalSet != null && canonicalSet != ammoSet
                    && TryResolveAmmoSetXmlExtension(canonicalSet, capacity, isEmpty, out visual))
                {
                    return true;
                }
            }

            visual = default;
            return false;
        }

        private static bool TryResolveAmmoSetRegistry(AmmoSetDef ammoSet, int capacity, bool isEmpty, out MagazineVisualInfo visual)
        {
            visual = default;
            if (ammoSet == null) return false;

            lock (RegistryLock)
            {
                if (AmmoSetCapacityRegistry.TryGetValue(new AmmoSetCapacityKey(ammoSet, capacity), out visual)
                    && !string.IsNullOrEmpty(visual.ResolveTexPath(isEmpty)))
                {
                    return true;
                }
                if (!string.IsNullOrEmpty(ammoSet.defName)
                    && AmmoSetNameCapacityRegistry.TryGetValue(new AmmoSetNameCapacityKey(ammoSet.defName, capacity), out visual)
                    && !string.IsNullOrEmpty(visual.ResolveTexPath(isEmpty)))
                {
                    return true;
                }
                if (AmmoSetRegistry.TryGetValue(ammoSet, out visual)
                    && !string.IsNullOrEmpty(visual.ResolveTexPath(isEmpty)))
                {
                    return true;
                }
                if (!string.IsNullOrEmpty(ammoSet.defName)
                    && AmmoSetNameRegistry.TryGetValue(ammoSet.defName, out visual)
                    && !string.IsNullOrEmpty(visual.ResolveTexPath(isEmpty)))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool TryResolveAmmoSetXmlExtension(AmmoSetDef ammoSet, int capacity, bool isEmpty, out MagazineVisualInfo visual)
        {
            visual = default;
            if (ammoSet == null) return false;
            var ammoTexExt = ammoSet.GetModExtension<MagazineTextureExtension>();
            if (ammoTexExt != null && ammoTexExt.TryResolveVisual(capacity, isEmpty, out visual)
                && !string.IsNullOrEmpty(visual.ResolveTexPath(isEmpty)))
            {
                return true;
            }
            return false;
        }

        /// <summary>
        /// Resolves validated texture path, drawSize, and color for Thing_CEMagazine rendering,
        /// safely falling back to built-in magazine icons if a custom texture is missing.
        /// </summary>
        public static void GetResolvedGraphicData(
            ThingDef weaponDef,
            AmmoSetDef ammoSet,
            int capacity,
            bool isEmpty,
            out string texPath,
            out Vector2 drawSize,
            out Color color)
        {
            if (TryResolveCustomVisual(weaponDef, ammoSet, capacity, isEmpty, out MagazineVisualInfo visual))
            {
                string candidate = visual.ResolveTexPath(isEmpty);
                if (!string.IsNullOrEmpty(candidate))
                {
                    if (ContentFinder<Texture2D>.Get(candidate, reportFailure: false) != null)
                    {
                        texPath = candidate;
                        drawSize = MagazineVisualInfo.NormalizeDrawSize(visual.drawSize);
                        color = MagazineVisualInfo.NormalizeColor(visual.color);
                        return;
                    }

                    if (isEmpty && !string.IsNullOrEmpty(visual.emptyTexPath) && !string.IsNullOrEmpty(visual.texPath)
                        && !string.Equals(visual.emptyTexPath, visual.texPath, StringComparison.Ordinal))
                    {
                        WarnMissingTextureOnce(visual.emptyTexPath, weaponDef, ammoSet);
                        if (ContentFinder<Texture2D>.Get(visual.texPath, reportFailure: false) != null)
                        {
                            texPath = visual.texPath;
                            drawSize = MagazineVisualInfo.NormalizeDrawSize(visual.drawSize);
                            color = MagazineVisualInfo.NormalizeColor(visual.color);
                            return;
                        }
                    }

                    WarnMissingTextureOnce(candidate, weaponDef, ammoSet);
                }
            }

            texPath = CEMF_Textures.GetMagazineTexPath(ammoSet, capacity);
            drawSize = MagazineVisualInfo.DefaultDrawSize;
            color = Color.white;
        }

        public static bool TryGetCustomMagazineIcon(ThingDef weaponDef, AmmoSetDef ammoSet, int capacity, bool isEmpty, out Texture2D icon, out Color color)
        {
            icon = null;
            color = Color.white;
            if (!TryResolveCustomVisual(weaponDef, ammoSet, capacity, isEmpty, out MagazineVisualInfo visual))
            {
                return false;
            }

            string candidate = visual.ResolveTexPath(isEmpty);
            if (!string.IsNullOrEmpty(candidate))
            {
                if (!IsKnownMissingTexture(candidate))
                {
                    Texture2D tex = ContentFinder<Texture2D>.Get(candidate, reportFailure: false);
                    if (tex != null)
                    {
                        icon = tex;
                        color = MagazineVisualInfo.NormalizeColor(visual.color);
                        return true;
                    }
                    WarnMissingTextureOnce(candidate, weaponDef, ammoSet);
                }

                if (isEmpty && !string.IsNullOrEmpty(visual.texPath) && !string.Equals(candidate, visual.texPath, StringComparison.Ordinal)
                    && !IsKnownMissingTexture(visual.texPath))
                {
                    Texture2D fallbackTex = ContentFinder<Texture2D>.Get(visual.texPath, reportFailure: false);
                    if (fallbackTex != null)
                    {
                        icon = fallbackTex;
                        color = MagazineVisualInfo.NormalizeColor(visual.color);
                        return true;
                    }
                    WarnMissingTextureOnce(visual.texPath, weaponDef, ammoSet);
                }
            }
            return false;
        }

        public static Texture2D GetMagazineIcon(ThingDef weaponDef, AmmoSetDef ammoSet, int capacity, bool isEmpty, out Color color)
        {
            if (TryGetCustomMagazineIcon(weaponDef, ammoSet, capacity, isEmpty, out Texture2D custom, out color))
            {
                return custom;
            }
            color = Color.white;
            return CEMF_Textures.GetMagazineIcon(ammoSet, capacity);
        }

        public static Texture2D GetMagazineIcon(ThingDef weaponDef, AmmoSetDef ammoSet, int capacity, bool isEmpty = false)
        {
            return GetMagazineIcon(weaponDef, ammoSet, capacity, isEmpty, out _);
        }

        private static bool IsKnownMissingTexture(string texPath)
        {
            if (string.IsNullOrEmpty(texPath)) return true;
            lock (RegistryLock)
            {
                return WarnedMissingTexPaths.Contains(texPath);
            }
        }

        private static void WarnMissingTextureOnce(string texPath, ThingDef weaponDef, AmmoSetDef ammoSet)
        {
            if (string.IsNullOrEmpty(texPath)) return;
            lock (RegistryLock)
            {
                if (!WarnedMissingTexPaths.Add(texPath)) return;
            }
            string src = weaponDef?.defName ?? ammoSet?.defName ?? "Unknown";
            Log.Warning($"[CE_MagazineFed] Custom magazine texture '{texPath}' (for '{src}') was not found. Falling back to default magazine icon.");
        }
    }
}
