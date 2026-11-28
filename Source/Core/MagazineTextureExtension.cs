using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace CE_MagazineFed
{
    /// <summary>
    /// Optional per-capacity entry inside <see cref="MagazineTextureExtension.byCapacity"/>,
    /// primarily useful when attaching an extension to an AmmoSetDef shared across multiple mag sizes.
    /// </summary>
    public class MagazineCapacityTextureEntry
    {
        public int capacity;
        public string texPath;
        public string emptyTexPath;
        public Vector2 drawSize = Vector2.zero;
        public Color color = Color.white;

        public bool HasAnyTexPath => !string.IsNullOrEmpty(texPath) || !string.IsNullOrEmpty(emptyTexPath);
    }

    /// <summary>
    /// Optional DefModExtension allowing third-party weapon or ammo mods to specify custom
    /// magazine textures in XML without requiring any C# assembly reference.
    /// May be attached to a weapon ThingDef (highest XML priority) or a CE AmmoSetDef.
    /// </summary>
    public class MagazineTextureExtension : DefModExtension
    {
        /// <summary>
        /// Custom texture path for a loaded magazine (or all states if emptyTexPath is omitted).
        /// </summary>
        public string texPath;

        /// <summary>
        /// Optional custom texture path used when the magazine is empty (0 rounds).
        /// </summary>
        public string emptyTexPath;

        /// <summary>
        /// Ground draw size for Thing_CEMagazine. Defaults to (0.75, 0.75).
        /// </summary>
        public Vector2 drawSize = new Vector2(0.75f, 0.75f);

        /// <summary>
        /// Optional tint color applied to the magazine graphic and UI icon.
        /// </summary>
        public Color color = Color.white;

        // Optional size-tier overrides (especially useful on AmmoSetDef)
        public string smallTexPath;
        public string smallEmptyTexPath;
        public string mediumTexPath;
        public string mediumEmptyTexPath;
        public string drumTexPath;
        public string drumEmptyTexPath;

        public int smallMaxCapacity = 18;
        public int drumMinCapacity = 50;

        /// <summary>
        /// Optional exact-capacity texture overrides.
        /// </summary>
        public List<MagazineCapacityTextureEntry> byCapacity;

        public bool TryResolveVisual(int capacity, bool isEmpty, out MagazineVisualInfo visual)
        {
            visual = default;
            Vector2 baseSize = MagazineVisualInfo.NormalizeDrawSize(drawSize);
            Color baseColor = MagazineVisualInfo.NormalizeColor(color);

            // 1. Exact capacity match
            if (byCapacity != null)
            {
                for (int i = 0; i < byCapacity.Count; i++)
                {
                    MagazineCapacityTextureEntry entry = byCapacity[i];
                    if (entry != null && entry.capacity == capacity && entry.HasAnyTexPath)
                    {
                        visual = new MagazineVisualInfo(
                            entry.texPath,
                            entry.emptyTexPath,
                            (entry.drawSize.x > 0f && entry.drawSize.y > 0f) ? entry.drawSize : baseSize,
                            entry.color == default ? baseColor : entry.color);
                        return true;
                    }
                }
            }

            // 2. Capacity tier match (small / medium / drum)
            string tierTex = null;
            string tierEmptyTex = null;
            if (capacity <= smallMaxCapacity)
            {
                tierTex = smallTexPath;
                tierEmptyTex = smallEmptyTexPath;
            }
            else if (capacity >= drumMinCapacity)
            {
                tierTex = drumTexPath;
                tierEmptyTex = drumEmptyTexPath;
            }
            else
            {
                tierTex = mediumTexPath;
                tierEmptyTex = mediumEmptyTexPath;
            }

            if (!string.IsNullOrEmpty(tierTex) || !string.IsNullOrEmpty(tierEmptyTex))
            {
                visual = new MagazineVisualInfo(
                    !string.IsNullOrEmpty(tierTex) ? tierTex : texPath,
                    !string.IsNullOrEmpty(tierEmptyTex) ? tierEmptyTex : emptyTexPath,
                    baseSize,
                    baseColor);
                return !string.IsNullOrEmpty(visual.ResolveTexPath(isEmpty));
            }

            // 3. Fallback to base texPath / emptyTexPath
            if (!string.IsNullOrEmpty(texPath) || !string.IsNullOrEmpty(emptyTexPath))
            {
                visual = new MagazineVisualInfo(texPath, emptyTexPath, baseSize, baseColor);
                return true;
            }

            return false;
        }
    }
}
