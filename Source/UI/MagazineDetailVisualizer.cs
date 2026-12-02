using System;
using System.Collections.Generic;
using System.Linq;
using CombatExtended;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace CE_MagazineFed
{
    /// <summary>
    /// Renders an interactive visual diagram of all round slots (both loaded cartridges and empty slots)
    /// inside a <see cref="Thing_CEMagazine"/>. Shared by the InfoCard detail page and the map Inspect Tab.
    /// Designed for near-zero steady-state IMGUI allocations and clean compatibility with UI/storage mods.
    /// </summary>
    public static class MagazineDetailVisualizer
    {
        private static readonly Color PanelBgColor = new Color(0.08f, 0.10f, 0.13f, 0.96f);
        private static readonly Color PanelBorderColor = new Color(0.28f, 0.34f, 0.42f, 0.85f);
        private static readonly Color GridWellBgColor = new Color(0.05f, 0.06f, 0.08f, 0.96f);
        private static readonly Color EmptyBarBgColor = new Color(0.14f, 0.17f, 0.21f, 0.95f);
        private static readonly Color EmptyCellBgColor = new Color(0.09f, 0.11f, 0.14f, 0.94f);
        private static readonly Color EmptyCellTopColor = new Color(0.20f, 0.24f, 0.30f, 0.70f);
        private static readonly Color EmptyCellBorderColor = new Color(0.30f, 0.35f, 0.43f, 0.75f);
        private static readonly Color EmptyCellTextColor = new Color(0.46f, 0.51f, 0.60f, 0.82f);
        private static readonly Color NextRoundBorderColor = new Color(1.00f, 0.85f, 0.28f, 0.98f);
        private static readonly Color TitleColor = new Color(0.95f, 0.84f, 0.56f, 1f);
        private static readonly Color SubtleTextColor = new Color(0.72f, 0.78f, 0.86f, 1f);

        private const float OuterPad = 10f;
        private const float HeaderRowH = 24f;
        private const float SubRowH = 18f;
        private const float StripBarH = 12f;
        private const float LegendRowH = 22f;
        private const float VerticalChrome = OuterPad * 2f + HeaderRowH + 3f + SubRowH + 5f + StripBarH + 6f + 6f + LegendRowH + 8f;

        private const int PrebuiltIndexCount = 256;
        private static readonly string[] SlotIndexStrings = BuildSlotIndexStrings();

        private struct CachedAmmoVisual
        {
            public string shortLabel;
            public string shortLabel5;
            public string shortLabel7;
            public Color tipColor;
            public Color bodyColor;
            public Color indexColor;
            public Color labelColor;
        }

        private struct LegendItem
        {
            public AmmoDef ammoDef;
            public int count;
            public string label;
            public float textWidth;
            public Color swatchColor;
            public string tipClick;
            public string tipPlain;
        }

        private sealed class CachedPanelView
        {
            public int thingId = -1;
            public int capacity = -1;
            public int loadedCount = -1;
            public int roundsHash;
            public AmmoSetDef ammoSet;
            public LoadedLanguage language;

            public string headerLeft;
            public string headerRight;
            public float headerRightWidth;
            public string orderHint;
            public string nextStr;
            public float nextWidth;
            public string emptyCellGlyph;
            public string emptyLegendLabel;
            public float emptyEntryWidth;
            public readonly List<LegendItem> legendItems = new List<LegendItem>();
            public string overflowTooltip;
        }

        private static readonly Dictionary<AmmoDef, CachedAmmoVisual> AmmoVisualCache = new Dictionary<AmmoDef, CachedAmmoVisual>();
        private static LoadedLanguage ammoCacheLanguage;
        private static readonly Dictionary<int, CachedPanelView> ViewCaches = new Dictionary<int, CachedPanelView>();

        // Single-slot hover tooltip cache to avoid per-frame string formatting while hovering a slot
        private static int lastHoverMagId = -1;
        private static int lastHoverRoundsHash;
        private static int lastHoverSlotIdx = -1;
        private static bool lastHoverHyperlink;
        private static LoadedLanguage lastHoverLanguage;
        private static string cachedHoverTooltip;

        private static string[] BuildSlotIndexStrings()
        {
            var arr = new string[PrebuiltIndexCount];
            for (int i = 0; i < PrebuiltIndexCount; i++)
            {
                arr[i] = (i + 1).ToString();
            }
            return arr;
        }

        private static string GetSlotIndexString(int zeroBasedIndex)
        {
            return (uint)zeroBasedIndex < PrebuiltIndexCount
                ? SlotIndexStrings[zeroBasedIndex]
                : (zeroBasedIndex + 1).ToString();
        }

        private static CachedAmmoVisual GetAmmoVisual(AmmoDef def)
        {
            LoadedLanguage curLang = LanguageDatabase.activeLanguage;
            if (ammoCacheLanguage != curLang)
            {
                AmmoVisualCache.Clear();
                ammoCacheLanguage = curLang;
            }

            if (AmmoVisualCache.TryGetValue(def, out CachedAmmoVisual cached))
            {
                return cached;
            }

            string fullShort = MagazineUtility.GetShortAmmoLabel(def) ?? "?";
            Color col = MagazineUtility.GetAmmoColor(def);
            Color body = new Color(col.r * 0.78f, col.g * 0.78f, col.b * 0.78f, 0.96f);
            float luma = 0.299f * body.r + 0.587f * body.g + 0.114f * body.b;

            cached = new CachedAmmoVisual
            {
                shortLabel = fullShort,
                shortLabel5 = fullShort.Length > 5 ? fullShort.Substring(0, 5) : fullShort,
                shortLabel7 = fullShort.Length > 7 ? fullShort.Substring(0, 7) : fullShort,
                tipColor = col,
                bodyColor = body,
                indexColor = luma > 0.55f ? new Color(0.08f, 0.08f, 0.10f, 0.92f) : new Color(0.95f, 0.97f, 1.0f, 0.92f),
                labelColor = luma > 0.65f ? new Color(0.06f, 0.07f, 0.09f, 0.96f) : Color.white
            };
            AmmoVisualCache[def] = cached;
            return cached;
        }

        private static int ComputeRoundsHash(List<AmmoDef> rounds, int count)
        {
            int hash = count;
            if (rounds != null)
            {
                int n = Math.Min(count, rounds.Count);
                for (int i = 0; i < n; i++)
                {
                    AmmoDef ad = rounds[i];
                    hash = unchecked((hash * 397) ^ (ad != null ? ad.shortHash : 0));
                }
            }
            return hash;
        }

        private static CachedPanelView GetOrUpdatePanelView(Thing_CEMagazine mag, int capacity, int loadedCount, int emptyCount, out int roundsHash)
        {
            roundsHash = ComputeRoundsHash(mag.rounds, loadedCount);
            LoadedLanguage curLang = LanguageDatabase.activeLanguage;

            if (!ViewCaches.TryGetValue(mag.thingIDNumber, out CachedPanelView ViewCache))
            {
                if (ViewCaches.Count >= 8) ViewCaches.Clear();
                ViewCache = new CachedPanelView();
                ViewCaches[mag.thingIDNumber] = ViewCache;
            }

            if (ViewCache.thingId == mag.thingIDNumber
                && ViewCache.capacity == capacity
                && ViewCache.loadedCount == loadedCount
                && ViewCache.roundsHash == roundsHash
                && ViewCache.ammoSet == mag.ammoSet
                && ViewCache.language == curLang)
            {
                return ViewCache;
            }

            ViewCache.thingId = mag.thingIDNumber;
            ViewCache.capacity = capacity;
            ViewCache.loadedCount = loadedCount;
            ViewCache.roundsHash = roundsHash;
            ViewCache.ammoSet = mag.ammoSet;
            ViewCache.language = curLang;

            string caliberStr = mag.ammoSet != null ? mag.ammoSet.LabelCap.RawText : "-";
            ViewCache.headerLeft = "CEMF_Detail_PanelTitle".Translate(caliberStr).RawText;
            ViewCache.headerRight = "CEMF_Detail_CountSummary".Translate(loadedCount, capacity, emptyCount).RawText;

            GameFont prevFont = Text.Font;
            bool prevWrap = Text.WordWrap;
            Text.WordWrap = false;

            Text.Font = GameFont.Small;
            ViewCache.headerRightWidth = Text.CalcSize(ViewCache.headerRight).x + 12f;

            Text.Font = GameFont.Tiny;
            ViewCache.orderHint = "CEMF_Detail_OrderHint".Translate(capacity).RawText;
            ViewCache.nextStr = mag.NextRound != null
                ? "CEMF_Gizmo_NextRound".Translate(mag.NextRound.LabelCap.RawText).RawText
                : "CEMF_CannotUnloadEmpty".Translate().RawText;
            ViewCache.nextWidth = Text.CalcSize(ViewCache.nextStr).x + 10f;
            ViewCache.emptyCellGlyph = "CEMF_Detail_EmptyCell".Translate().RawText;

            const float swatchSize = 11f;
            if (emptyCount > 0)
            {
                ViewCache.emptyLegendLabel = "CEMF_Detail_LegendEmpty".Translate(emptyCount).RawText;
                ViewCache.emptyEntryWidth = swatchSize + 5f + Text.CalcSize(ViewCache.emptyLegendLabel).x + 6f;
            }
            else
            {
                ViewCache.emptyLegendLabel = null;
                ViewCache.emptyEntryWidth = 0f;
            }

            ViewCache.legendItems.Clear();
            ViewCache.overflowTooltip = null;
            if (mag.rounds != null && loadedCount > 0)
            {
                var counts = new Dictionary<AmmoDef, int>();
                var order = new List<AmmoDef>();
                int n = Math.Min(loadedCount, mag.rounds.Count);
                for (int i = 0; i < n; i++)
                {
                    AmmoDef ad = mag.rounds[i];
                    if (ad == null) continue;
                    if (counts.TryGetValue(ad, out int cur))
                    {
                        counts[ad] = cur + 1;
                    }
                    else
                    {
                        counts[ad] = 1;
                        order.Add(ad);
                    }
                }

                string clickHint = "CEMF_Detail_ClickAmmoHint".Translate().RawText;
                for (int i = 0; i < order.Count; i++)
                {
                    AmmoDef ad = order[i];
                    int cnt = counts[ad];
                    CachedAmmoVisual vis = GetAmmoVisual(ad);
                    string lbl = $"{cnt}× {vis.shortLabel}";
                    string plainTip = $"{ad.LabelCap.RawText} (×{cnt})";
                    ViewCache.legendItems.Add(new LegendItem
                    {
                        ammoDef = ad,
                        count = cnt,
                        label = lbl,
                        textWidth = Text.CalcSize(lbl).x + 4f,
                        swatchColor = vis.tipColor,
                        tipPlain = plainTip,
                        tipClick = $"{plainTip}\n{clickHint}"
                    });
                }

                if (ViewCache.legendItems.Count > 1)
                {
                    ViewCache.overflowTooltip = string.Join("\n", ViewCache.legendItems.Select(it => it.tipPlain));
                }
            }

            Text.Font = prevFont;
            Text.WordWrap = prevWrap;
            return ViewCache;
        }

        private static string GetCachedSlotTooltip(int magId, int roundsHash, int idx, AmmoDef roundDef, bool allowHyperlink)
        {
            LoadedLanguage curLang = LanguageDatabase.activeLanguage;
            if (lastHoverMagId == magId
                && lastHoverRoundsHash == roundsHash
                && lastHoverSlotIdx == idx
                && lastHoverHyperlink == allowHyperlink
                && lastHoverLanguage == curLang
                && cachedHoverTooltip != null)
            {
                return cachedHoverTooltip;
            }

            lastHoverMagId = magId;
            lastHoverRoundsHash = roundsHash;
            lastHoverSlotIdx = idx;
            lastHoverHyperlink = allowHyperlink;
            lastHoverLanguage = curLang;

            if (roundDef == null)
            {
                cachedHoverTooltip = "CEMF_Detail_SlotTooltipEmpty".Translate(idx + 1).RawText;
            }
            else
            {
                string tipKey = idx == 0
                    ? (allowHyperlink ? "CEMF_Detail_SlotTooltipFirstClick" : "CEMF_Detail_SlotTooltipFirst")
                    : (allowHyperlink ? "CEMF_Detail_SlotTooltipLoadedClick" : "CEMF_Detail_SlotTooltipLoaded");
                cachedHoverTooltip = tipKey.Translate(idx + 1, roundDef.LabelCap.RawText).RawText;
            }
            return cachedHoverTooltip;
        }

        /// <summary>
        /// Computes a snug panel height for <paramref name="mag"/> at <paramref name="availableWidth"/>,
        /// avoiding unnecessary scrollbars on small/standard magazines while capping large drums cleanly.
        /// </summary>
        public static float CalculatePreferredHeight(Thing_CEMagazine mag, float availableWidth, float maxHeight)
        {
            float safeMax = Mathf.Max(120f, maxHeight);
            float safeMin = Mathf.Min(175f, safeMax);
            if (mag == null) return safeMin;

            int capacity = Math.Max(1, Math.Max(mag.capacity, mag.LoadedCount));
            float gridInnerW = Mathf.Max(120f, availableWidth - OuterPad * 2f - 4f);
            ComputeGridMetrics(capacity, gridInnerW, out int cols, out _, out float cellH, out float cellGap);
            int rows = Mathf.CeilToInt((float)capacity / cols);
            float naturalGridH = rows * (cellH + cellGap) + cellGap + 4f;

            return Mathf.Clamp(VerticalChrome + naturalGridH, safeMin, safeMax);
        }

        private static void ComputeGridMetrics(int capacity, float gridInnerW, out int cols, out float cellW, out float cellH, out float cellGap)
        {
            cellGap = capacity > 60 ? 2f : 3f;
            if (gridInnerW >= 620f)
            {
                if (capacity <= 10) cols = Math.Max(8, capacity);
                else if (capacity <= 60) cols = 15;
                else cols = 20;
            }
            else
            {
                if (capacity <= 8) cols = Math.Max(6, capacity);
                else if (capacity <= 30) cols = 10;
                else cols = 12;
            }

            float rawCellW = (gridInnerW - (cols + 1) * cellGap) / cols;
            cellW = Mathf.Clamp(rawCellW, 20f, 64f);
            cellH = Mathf.Clamp(cellW * 0.78f, 26f, 40f);
        }

        /// <summary>
        /// Draws the full visual round-arrangement panel for <paramref name="mag"/> inside <paramref name="rect"/>.
        /// Returns <c>true</c> if the user clicked an ammo hyperlink that replaced/closed the active InfoCard.
        /// </summary>
        public static bool DrawMagazineContentsPanel(Rect rect, Thing_CEMagazine mag, ref Vector2 scrollPos, bool allowAmmoHyperlink = true)
        {
            if (mag == null || rect.width <= 40f || rect.height <= 80f) return false;

            GameFont prevFont = Text.Font;
            TextAnchor prevAnchor = Text.Anchor;
            Color prevColor = GUI.color;
            bool prevWordWrap = Text.WordWrap;

            try
            {
                int capacity = Math.Max(1, Math.Max(mag.capacity, mag.LoadedCount));
                int loadedCount = Math.Min(capacity, mag.LoadedCount);
                int emptyCount = Math.Max(0, capacity - loadedCount);
                CachedPanelView view = GetOrUpdatePanelView(mag, capacity, loadedCount, emptyCount, out int roundsHash);

                // Tactical panel container
                Widgets.DrawBoxSolid(rect, PanelBgColor);
                GUI.color = PanelBorderColor;
                Widgets.DrawBox(rect, 1);
                GUI.color = Color.white;

                float innerX = rect.x + OuterPad;
                float innerW = rect.width - OuterPad * 2f;
                float y = rect.y + OuterPad;

                // 1. Header row: Title + Caliber on left, Loaded/Empty counter on right
                Text.Font = GameFont.Small;
                Text.WordWrap = false;
                float rightW = Mathf.Min(innerW * 0.45f, view.headerRightWidth);
                GUI.color = TitleColor;
                Widgets.Label(new Rect(innerX, y, innerW - rightW - 6f, HeaderRowH), view.headerLeft);

                Text.Anchor = TextAnchor.MiddleRight;
                GUI.color = loadedCount == 0
                    ? new Color(0.85f, 0.46f, 0.42f)
                    : (emptyCount == 0 ? new Color(0.46f, 0.90f, 0.56f) : new Color(0.95f, 0.80f, 0.40f));
                Widgets.Label(new Rect(innerX + innerW - rightW, y, rightW, HeaderRowH), view.headerRight);
                Text.Anchor = TextAnchor.UpperLeft;
                y += HeaderRowH + 3f;

                // 2. Sub-header: Firing order legend + Next round readout
                Text.Font = GameFont.Tiny;
                GUI.color = SubtleTextColor;
                float nextW = Mathf.Min(innerW * 0.45f, view.nextWidth);
                Widgets.Label(new Rect(innerX, y, innerW - nextW - 8f, SubRowH), view.orderHint);

                Text.Anchor = TextAnchor.UpperRight;
                GUI.color = mag.NextRound != null ? NextRoundBorderColor : EmptyCellTextColor;
                Widgets.Label(new Rect(innerX + innerW - nextW, y, nextW, SubRowH), view.nextStr);
                Text.Anchor = TextAnchor.UpperLeft;
                y += SubRowH + 5f;

                // 3. Full-width merged overview bar (filled rounds + empty tail)
                Rect barRect = new Rect(innerX, y, innerW, StripBarH);
                MagazineUtility.DrawMergedColorStrip(barRect, mag.rounds, capacity, EmptyBarBgColor);
                GUI.color = new Color(0.35f, 0.41f, 0.50f, 0.85f);
                Widgets.DrawBox(barRect, 1);
                GUI.color = Color.white;
                y += StripBarH + 6f;

                // 4. Individual round & empty slot grid
                float gridH = Mathf.Max(48f, rect.yMax - OuterPad - LegendRowH - 6f - y);
                Rect gridOuter = new Rect(innerX, y, innerW, gridH);
                Widgets.DrawBoxSolid(gridOuter, GridWellBgColor);
                GUI.color = new Color(0.22f, 0.27f, 0.34f, 0.85f);
                Widgets.DrawBox(gridOuter, 1);
                GUI.color = Color.white;

                Rect scrollOut = gridOuter.ContractedBy(2f);
                ComputeGridMetrics(capacity, scrollOut.width, out int cols, out float cellW, out float cellH, out float cellGap);
                int rows = Mathf.CeilToInt((float)capacity / cols);
                float totalGridH = rows * (cellH + cellGap) + cellGap;

                bool needsScroll = totalGridH > scrollOut.height + 0.5f;
                float viewW = needsScroll ? Mathf.Max(40f, scrollOut.width - 16f) : scrollOut.width;
                if (needsScroll)
                {
                    ComputeGridMetrics(capacity, viewW, out cols, out cellW, out cellH, out cellGap);
                    rows = Mathf.CeilToInt((float)capacity / cols);
                    totalGridH = rows * (cellH + cellGap) + cellGap;
                }

                // Center the grid horizontally if cells were capped at max width (e.g. small pistol clips)
                float usedRowW = cols * cellW + (cols + 1) * cellGap;
                float startOffsetX = usedRowW < viewW ? Mathf.Floor((viewW - usedRowW) * 0.5f) : 0f;

                Rect viewRect = new Rect(0f, 0f, viewW, Mathf.Max(scrollOut.height, totalGridH));
                Widgets.BeginScrollView(scrollOut, ref scrollPos, viewRect);

                AmmoDef clickedAmmoDef = null;
                int magId = mag.thingIDNumber;

                for (int idx = 0; idx < capacity; idx++)
                {
                    int r = idx / cols;
                    int c = idx % cols;
                    float cy = cellGap + r * (cellH + cellGap);

                    // Viewport culling for very large drums
                    if (cy + cellH < scrollPos.y - 4f || cy > scrollPos.y + scrollOut.height + 4f)
                    {
                        continue;
                    }

                    Rect cell = new Rect(
                        startOffsetX + cellGap + c * (cellW + cellGap),
                        cy,
                        cellW,
                        cellH);

                    AmmoDef roundDef = (mag.rounds != null && idx < mag.rounds.Count) ? mag.rounds[idx] : null;
                    if (roundDef != null)
                    {
                        DrawLoadedSlot(cell, idx, roundDef, magId, roundsHash, allowAmmoHyperlink, ref clickedAmmoDef);
                    }
                    else
                    {
                        DrawEmptySlot(cell, idx, view.emptyCellGlyph, magId, roundsHash);
                    }
                }

                Widgets.EndScrollView();

                // 5. Footer legend row: distinct loaded ammo types + empty slot count
                Rect legendRect = new Rect(innerX, gridOuter.yMax + 6f, innerW, LegendRowH);
                DrawLegendRow(legendRect, view, emptyCount, allowAmmoHyperlink, ref clickedAmmoDef);

                if (clickedAmmoDef != null)
                {
                    new Dialog_InfoCard.Hyperlink(clickedAmmoDef).ActivateHyperlink();
                    return true;
                }
                return false;
            }
            finally
            {
                Text.Font = prevFont;
                Text.Anchor = prevAnchor;
                GUI.color = prevColor;
                Text.WordWrap = prevWordWrap;
            }
        }

        private static void DrawLoadedSlot(Rect cell, int idx, AmmoDef roundDef, int magId, int roundsHash, bool allowHyperlink, ref AmmoDef clickedAmmoDef)
        {
            CachedAmmoVisual vis = GetAmmoVisual(roundDef);

            Widgets.DrawBoxSolid(cell, vis.bodyColor);
            // Bright top bullet-tip cap
            Widgets.DrawBoxSolid(new Rect(cell.x, cell.y, cell.width, 4f), vis.tipColor);
            // Subtle bottom rim shade
            Widgets.DrawBoxSolid(new Rect(cell.x, cell.yMax - 3f, cell.width, 3f), new Color(0f, 0f, 0f, 0.26f));

            // Slot #1 highlight border (next round to be fired)
            if (idx == 0)
            {
                GUI.color = NextRoundBorderColor;
                Widgets.DrawBox(cell, 2);
            }

            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.UpperLeft;
            GUI.color = vis.indexColor;
            Widgets.Label(new Rect(cell.x + 2f, cell.y + 3f, cell.width - 4f, 14f), GetSlotIndexString(idx));

            if (cell.width >= 30f && cell.height >= 26f)
            {
                string shortLbl = cell.width < 46f ? vis.shortLabel5 : (cell.width < 58f ? vis.shortLabel7 : vis.shortLabel);
                Text.Anchor = TextAnchor.MiddleCenter;
                GUI.color = vis.labelColor;
                Widgets.Label(new Rect(cell.x + 1f, cell.y + 11f, cell.width - 2f, cell.height - 13f), shortLbl);
                Text.Anchor = TextAnchor.UpperLeft;
            }
            GUI.color = Color.white;

            if (Mouse.IsOver(cell))
            {
                Widgets.DrawHighlight(cell);
                if (idx != 0)
                {
                    GUI.color = Color.white;
                    Widgets.DrawBox(cell, 1);
                }

                TooltipHandler.TipRegion(cell, GetCachedSlotTooltip(magId, roundsHash, idx, roundDef, allowHyperlink));

                if (allowHyperlink && Event.current.type == EventType.MouseDown && Event.current.button == 0)
                {
                    Event.current.Use();
                    SoundDefOf.Click.PlayOneShotOnCamera();
                    clickedAmmoDef = roundDef;
                }
            }
        }

        private static void DrawEmptySlot(Rect cell, int idx, string emptyGlyph, int magId, int roundsHash)
        {
            Widgets.DrawBoxSolid(cell, EmptyCellBgColor);
            Widgets.DrawBoxSolid(new Rect(cell.x, cell.y, cell.width, 3f), EmptyCellTopColor);

            GUI.color = EmptyCellBorderColor;
            Widgets.DrawBox(cell, 1);

            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.UpperLeft;
            GUI.color = EmptyCellTextColor;
            Widgets.Label(new Rect(cell.x + 2f, cell.y + 3f, cell.width - 4f, 14f), GetSlotIndexString(idx));

            if (cell.width >= 26f && cell.height >= 26f)
            {
                Text.Anchor = TextAnchor.MiddleCenter;
                GUI.color = new Color(EmptyCellTextColor.r, EmptyCellTextColor.g, EmptyCellTextColor.b, 0.65f);
                Widgets.Label(new Rect(cell.x + 1f, cell.y + 11f, cell.width - 2f, cell.height - 13f), emptyGlyph);
                Text.Anchor = TextAnchor.UpperLeft;
            }
            GUI.color = Color.white;

            if (Mouse.IsOver(cell))
            {
                Widgets.DrawHighlight(cell);
                TooltipHandler.TipRegion(cell, GetCachedSlotTooltip(magId, roundsHash, idx, null, false));
            }
        }

        private static void DrawLegendRow(Rect rect, CachedPanelView view, int emptyCount, bool allowHyperlink, ref AmmoDef clickedAmmoDef)
        {
            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleLeft;
            Text.WordWrap = false;

            float x = rect.x;
            float maxX = rect.xMax;
            const float swatchSize = 11f;
            float swatchY = rect.y + (rect.height - swatchSize) * 0.5f;

            float ammoMaxX = emptyCount > 0 ? (maxX - view.emptyEntryWidth - 8f) : maxX;
            var items = view.legendItems;

            int hiddenTypes = 0;
            for (int i = 0; i < items.Count; i++)
            {
                LegendItem it = items[i];
                float itemW = swatchSize + 4f + it.textWidth + 10f;

                if (x + itemW > ammoMaxX && i > 0)
                {
                    hiddenTypes = items.Count - i;
                    break;
                }

                float clampedW = Mathf.Max(0f, Mathf.Min(itemW - 6f, ammoMaxX - x));
                if (clampedW < swatchSize + 4f)
                {
                    hiddenTypes = items.Count - i;
                    break;
                }
                Rect itemRect = new Rect(x, rect.y, clampedW, rect.height);
                Rect swatchRect = new Rect(itemRect.x, swatchY, swatchSize, swatchSize);
                Widgets.DrawBoxSolid(swatchRect, it.swatchColor);
                GUI.color = new Color(0f, 0f, 0f, 0.45f);
                Widgets.DrawBox(swatchRect, 1);

                GUI.color = Color.white;
                Widgets.Label(new Rect(swatchRect.xMax + 4f, itemRect.y, itemRect.width - swatchSize - 4f, itemRect.height), it.label);

                if (Mouse.IsOver(itemRect))
                {
                    Widgets.DrawHighlight(itemRect);
                    TooltipHandler.TipRegion(itemRect, allowHyperlink ? it.tipClick : it.tipPlain);

                    if (allowHyperlink && Event.current.type == EventType.MouseDown && Event.current.button == 0)
                    {
                        Event.current.Use();
                        SoundDefOf.Click.PlayOneShotOnCamera();
                        clickedAmmoDef = it.ammoDef;
                    }
                }

                x += itemW;
            }

            if (hiddenTypes > 0 && ammoMaxX - x >= 18f)
            {
                GUI.color = SubtleTextColor;
                Rect moreRect = new Rect(x, rect.y, ammoMaxX - x, rect.height);
                Widgets.Label(moreRect, $"+{hiddenTypes}…");
                if (view.overflowTooltip != null && Mouse.IsOver(moreRect))
                {
                    TooltipHandler.TipRegion(moreRect, view.overflowTooltip);
                }
            }

            if (emptyCount > 0 && view.emptyLegendLabel != null)
            {
                float ex = items.Count == 0 ? rect.x : Mathf.Max(x + 4f, maxX - view.emptyEntryWidth);
                Rect eSwatch = new Rect(ex, swatchY, swatchSize, swatchSize);
                Widgets.DrawBoxSolid(eSwatch, EmptyCellBgColor);
                GUI.color = EmptyCellBorderColor;
                Widgets.DrawBox(eSwatch, 1);

                GUI.color = SubtleTextColor;
                Widgets.Label(new Rect(eSwatch.xMax + 5f, rect.y, maxX - eSwatch.xMax - 5f, rect.height), view.emptyLegendLabel);
            }

            GUI.color = Color.white;
            Text.Anchor = TextAnchor.UpperLeft;
        }
    }

    /// <summary>
    /// Map inspect-pane tab for selected <see cref="Thing_CEMagazine"/> items on the ground or shelves.
    /// </summary>
    public class ITab_MagazineContents : ITab
    {
        private Vector2 scrollPos;
        private int lastMagId = -1;

        public ITab_MagazineContents()
        {
            size = new Vector2(490f, 360f);
            labelKey = "CEMF_Tab_MagContents";
        }

        public override bool IsVisible => SelThing is Thing_CEMagazine;

        protected override void FillTab()
        {
            if (!(SelThing is Thing_CEMagazine mag)) return;
            if (lastMagId != mag.thingIDNumber)
            {
                lastMagId = mag.thingIDNumber;
                scrollPos = Vector2.zero;
            }

            Rect rect = new Rect(0f, 0f, size.x, size.y).ContractedBy(10f);
            MagazineDetailVisualizer.DrawMagazineContentsPanel(rect, mag, ref scrollPos, allowAmmoHyperlink: true);
        }
    }

    /// <summary>
    /// Injects the visual round-arrangement panel at the top of <see cref="Dialog_InfoCard"/> whenever inspecting
    /// a <see cref="Thing_CEMagazine"/> (from ground, shelves, pawn inventory/gear, caravans, or trade windows).
    /// </summary>
    [HarmonyPatch(typeof(Dialog_InfoCard), "FillCard")]
    public static class Patch_Dialog_InfoCard_FillCard_MagazineVisualizer
    {
        private static readonly Dictionary<int, Vector2> ScrollPositions = new Dictionary<int, Vector2>();

        public static bool Prefix(Dialog_InfoCard.InfoCardTab ___tab, Thing ___thing, ref Rect cardRect)
        {
            if (___tab != Dialog_InfoCard.InfoCardTab.Stats) return true;

            Thing innerThing = ___thing;
            if (innerThing is MinifiedThing minified)
            {
                innerThing = minified.InnerThing;
            }
            if (!(innerThing is Thing_CEMagazine mag)) return true;

            // Leave standard stats untouched if an external mod embedded FillCard into a tiny sub-panel
            if (cardRect.height < 230f) return true;

            if (ScrollPositions.Count > 16) ScrollPositions.Clear();
            ScrollPositions.TryGetValue(mag.thingIDNumber, out Vector2 scrollPos);

            // Guarantee at least 185px below for StatsReportUtility even under high UI scale / compact windows
            float maxPanelH = Mathf.Min(295f, Mathf.Max(140f, cardRect.height - 185f));
            float panelH = MagazineDetailVisualizer.CalculatePreferredHeight(mag, cardRect.width, maxPanelH);
            Rect visualRect = new Rect(cardRect.x, cardRect.y, cardRect.width, panelH);

            bool navigatedViaHyperlink = MagazineDetailVisualizer.DrawMagazineContentsPanel(visualRect, mag, ref scrollPos, allowAmmoHyperlink: true);
            ScrollPositions[mag.thingIDNumber] = scrollPos;
            if (navigatedViaHyperlink)
            {
                // Stop FillCard immediately so the closed magazine InfoCard does not repopulate
                // StatsReportUtility's static cache over the newly opened ammo InfoCard.
                return false;
            }

            cardRect.yMin = visualRect.yMax + 10f;
            return true;
        }
    }
}
