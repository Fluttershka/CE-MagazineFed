# Custom Magazine Texture Guide (XML & C#) / 自定义弹匣贴图教程（中英双语）

For **Combat Extended - Magazine Fed** (`packageId: kuwa.ce.magazinefed`).

> 第三方武器 / 弹药 Mod **无需引用本 Mod 的 C# 程序集**，仅通过 XML 即可完成自定义弹匣贴图绑定；未安装本 Mod 时 RimWorld 会通过 `MayRequire="kuwa.ce.magazinefed"` 自动忽略相关节点。
>
> Third-party weapon/ammo mods **do not need a C# assembly reference**—XML `DefModExtension` handles custom magazine textures cleanly, and RimWorld safely ignores them via `MayRequire="kuwa.ce.magazinefed"` if this mod is not active.

---

## Resolution Priority / 解析优先级（高 → 低）

1. C# Dynamic Resolver (`MagazineTextureAPI.RegisterResolver`, highest priority first) / C# 动态解析回调
2. C# Weapon Registration (`MagazineTextureAPI.RegisterWeaponTexture`) / C# 按武器注册
3. Weapon `ThingDef` XML `CE_MagazineFed.MagazineTextureExtension` / 武器 `ThingDef` 上的 `MagazineTextureExtension`
4. Weapon `ThingDef` XML `CE_MagazineFed.FeedModeExtension` (`magazineTexPath` shorthand) / 武器 `FeedModeExtension` 快捷字段
5. C# AmmoSet Registration (`MagazineTextureAPI.RegisterAmmoSetTexture`, capacity-specific then general) / C# 按口径注册
6. `AmmoSetDef` XML `CE_MagazineFed.MagazineTextureExtension` / `AmmoSetDef` 口径定义上的 `MagazineTextureExtension`
7. Built-in default caliber/capacity icons / 本 Mod 内置默认图标

---

## 中文指南

### 示例 1：直接在武器 `ThingDef` 中绑定自定义弹匣贴图（最简推荐）

```xml
<ThingDef ParentName="BaseHumanMakeableGun">
  <defName>YourMod_PlasmaRifle</defName>
  <!-- ... 武器常规定义与 CombatExtended.CompProperties_AmmoUser ... -->

  <modExtensions>
    <li MayRequire="kuwa.ce.magazinefed" Class="CE_MagazineFed.MagazineTextureExtension">
      <!-- 必填：有弹状态弹匣贴图（位于 Mod 的 Textures/ 目录下，不含 .png 后缀） -->
      <texPath>Things/Item/Ammo/YourMod/PlasmaMag_Loaded</texPath>
      <!-- 可选：0发空弹匣单独贴图；若省略则一直使用 texPath -->
      <emptyTexPath>Things/Item/Ammo/YourMod/PlasmaMag_Empty</emptyTexPath>
      <!-- 可选：地图掉落绘制尺寸（默认 0.75, 0.75） -->
      <drawSize>(0.85, 0.85)</drawSize>
      <!-- 可选：染色（默认纯白 1, 1, 1, 1） -->
      <color>(1, 1, 1, 1)</color>
    </li>
  </modExtensions>
</ThingDef>
```

### 示例 2：在 `FeedModeExtension` 中同时配置供弹模式与弹匣贴图

```xml
<ThingDef ParentName="BaseHumanMakeableGun">
  <defName>YourMod_CustomCarbine</defName>
  <!-- ... -->

  <modExtensions>
    <li MayRequire="kuwa.ce.magazinefed" Class="CE_MagazineFed.FeedModeExtension">
      <defaultFeedMode>MagazineFed</defaultFeedMode>
      <autoAdjustReloadTime>true</autoAdjustReloadTime>
      <!-- 快捷弹匣贴图字段 -->
      <magazineTexPath>Things/Item/Ammo/YourMod/CarbineMag_Full</magazineTexPath>
      <emptyMagazineTexPath>Things/Item/Ammo/YourMod/CarbineMag_Empty</emptyMagazineTexPath>
      <magazineDrawSize>(0.75, 0.75)</magazineDrawSize>
      <magazineColor>(1, 1, 1, 1)</magazineColor>
    </li>
  </modExtensions>
</ThingDef>
```

### 示例 3：为整组 `AmmoSetDef` 口径定制弹匣贴图（支持按容量分档与精确覆盖）

```xml
<CombatExtended.AmmoSetDef>
  <defName>AmmoSet_YourCustomCaliber</defName>
  <!-- ... 弹药列表 ... -->

  <modExtensions>
    <li MayRequire="kuwa.ce.magazinefed" Class="CE_MagazineFed.MagazineTextureExtension">
      <!-- 可选：小/中/弹鼓容量分界阈值（默认值即为 18 与 50） -->
      <smallMaxCapacity>18</smallMaxCapacity>
      <drumMinCapacity>50</drumMinCapacity>

      <!-- 按容量档位指定贴图（*_Empty 均为可选） -->
      <smallTexPath>Things/Item/Ammo/YourMod/Mag_Small</smallTexPath>
      <smallEmptyTexPath>Things/Item/Ammo/YourMod/Mag_Small_Empty</smallEmptyTexPath>

      <mediumTexPath>Things/Item/Ammo/YourMod/Mag_Standard</mediumTexPath>
      <mediumEmptyTexPath>Things/Item/Ammo/YourMod/Mag_Standard_Empty</mediumEmptyTexPath>

      <drumTexPath>Things/Item/Ammo/YourMod/Mag_Drum</drumTexPath>
      <drumEmptyTexPath>Things/Item/Ammo/YourMod/Mag_Drum_Empty</drumEmptyTexPath>

      <!-- 可选：针对特定精确弹容的单独覆盖（优先级高于档位） -->
      <byCapacity>
        <li>
          <capacity>45</capacity>
          <texPath>Things/Item/Ammo/YourMod/Mag_45rd</texPath>
          <emptyTexPath>Things/Item/Ammo/YourMod/Mag_45rd_Empty</emptyTexPath>
          <drawSize>(0.85, 0.85)</drawSize>
        </li>
      </byCapacity>

      <!-- 兜底默认路径 -->
      <texPath>Things/Item/Ammo/YourMod/Mag_Standard</texPath>
    </li>
  </modExtensions>
</CombatExtended.AmmoSetDef>
```

### 示例 4：通过 `Patches/` 补丁为已有武器添加自定义弹匣贴图

```xml
<?xml version="1.0" encoding="utf-8"?>
<Patch>
  <Operation Class="PatchOperationFindMod">
    <mods>
      <li>Combat Extended - Magazine Fed</li>
    </mods>
    <match Class="PatchOperationConditional">
      <xpath>Defs/ThingDef[defName="YourMod_PlasmaRifle"]/modExtensions</xpath>
      <match Class="PatchOperationAdd">
        <xpath>Defs/ThingDef[defName="YourMod_PlasmaRifle"]/modExtensions</xpath>
        <value>
          <li Class="CE_MagazineFed.MagazineTextureExtension">
            <texPath>Things/Item/Ammo/YourMod/PlasmaMag_Loaded</texPath>
            <emptyTexPath>Things/Item/Ammo/YourMod/PlasmaMag_Empty</emptyTexPath>
          </li>
        </value>
      </match>
      <nomatch Class="PatchOperationAdd">
        <xpath>Defs/ThingDef[defName="YourMod_PlasmaRifle"]</xpath>
        <value>
          <modExtensions>
            <li Class="CE_MagazineFed.MagazineTextureExtension">
              <texPath>Things/Item/Ammo/YourMod/PlasmaMag_Loaded</texPath>
              <emptyTexPath>Things/Item/Ammo/YourMod/PlasmaMag_Empty</emptyTexPath>
            </li>
          </modExtensions>
        </value>
      </nomatch>
    </match>
  </Operation>
</Patch>
```

> **贴图规范**：建议使用方形透明背景 PNG（推荐 `128×128` 或 `256×256`）。路径填写相对于 `Textures/` 的路径（不含 `.png` 后缀）。若路径填写有误，游戏日志仅输出一次警告并自动回退到默认弹匣贴图，不会报错或显示红叉。

---

## English Guide

### Example 1: Custom Magazine Texture Directly on a Weapon `ThingDef` (Recommended)

```xml
<ThingDef ParentName="BaseHumanMakeableGun">
  <defName>YourMod_PlasmaRifle</defName>
  <!-- ... standard weapon fields & CombatExtended.CompProperties_AmmoUser ... -->

  <modExtensions>
    <li MayRequire="kuwa.ce.magazinefed" Class="CE_MagazineFed.MagazineTextureExtension">
      <!-- Required: texture path for loaded magazines (inside Textures/, without .png) -->
      <texPath>Things/Item/Ammo/YourMod/PlasmaMag_Loaded</texPath>
      <!-- Optional: separate texture when magazine has 0 rounds; falls back to texPath if omitted -->
      <emptyTexPath>Things/Item/Ammo/YourMod/PlasmaMag_Empty</emptyTexPath>
      <!-- Optional: world draw size on ground (default: 0.75, 0.75) -->
      <drawSize>(0.85, 0.85)</drawSize>
      <!-- Optional: tint color (default: 1, 1, 1, 1) -->
      <color>(1, 1, 1, 1)</color>
    </li>
  </modExtensions>
</ThingDef>
```

### Example 2: Combined Feed Mode + Magazine Texture Shorthand in `FeedModeExtension`

```xml
<ThingDef ParentName="BaseHumanMakeableGun">
  <defName>YourMod_CustomCarbine</defName>
  <!-- ... -->

  <modExtensions>
    <li MayRequire="kuwa.ce.magazinefed" Class="CE_MagazineFed.FeedModeExtension">
      <defaultFeedMode>MagazineFed</defaultFeedMode>
      <autoAdjustReloadTime>true</autoAdjustReloadTime>
      <!-- Shorthand custom magazine texture fields -->
      <magazineTexPath>Things/Item/Ammo/YourMod/CarbineMag_Full</magazineTexPath>
      <emptyMagazineTexPath>Things/Item/Ammo/YourMod/CarbineMag_Empty</emptyMagazineTexPath>
      <magazineDrawSize>(0.75, 0.75)</magazineDrawSize>
      <magazineColor>(1, 1, 1, 1)</magazineColor>
    </li>
  </modExtensions>
</ThingDef>
```

### Example 3: Shared `AmmoSetDef` Texture with Size Tiers & Exact-Capacity Overrides

```xml
<CombatExtended.AmmoSetDef>
  <defName>AmmoSet_YourCustomCaliber</defName>
  <!-- ... ammoTypes list ... -->

  <modExtensions>
    <li MayRequire="kuwa.ce.magazinefed" Class="CE_MagazineFed.MagazineTextureExtension">
      <!-- Optional capacity tier thresholds (defaults: 18 and 50) -->
      <smallMaxCapacity>18</smallMaxCapacity>
      <drumMinCapacity>50</drumMinCapacity>

      <!-- Capacity tier textures (*EmptyTexPath fields are optional) -->
      <smallTexPath>Things/Item/Ammo/YourMod/Mag_Small</smallTexPath>
      <smallEmptyTexPath>Things/Item/Ammo/YourMod/Mag_Small_Empty</smallEmptyTexPath>

      <mediumTexPath>Things/Item/Ammo/YourMod/Mag_Standard</mediumTexPath>
      <mediumEmptyTexPath>Things/Item/Ammo/YourMod/Mag_Standard_Empty</mediumEmptyTexPath>

      <drumTexPath>Things/Item/Ammo/YourMod/Mag_Drum</drumTexPath>
      <drumEmptyTexPath>Things/Item/Ammo/YourMod/Mag_Drum_Empty</drumEmptyTexPath>

      <!-- Optional exact-capacity overrides (takes precedence over size tiers) -->
      <byCapacity>
        <li>
          <capacity>45</capacity>
          <texPath>Things/Item/Ammo/YourMod/Mag_45rd</texPath>
          <emptyTexPath>Things/Item/Ammo/YourMod/Mag_45rd_Empty</emptyTexPath>
          <drawSize>(0.85, 0.85)</drawSize>
        </li>
      </byCapacity>

      <!-- Fallback texture path -->
      <texPath>Things/Item/Ammo/YourMod/Mag_Standard</texPath>
    </li>
  </modExtensions>
</CombatExtended.AmmoSetDef>
```

### Example 4: Standalone `Patches/` XML Patch for Existing Weapons

```xml
<?xml version="1.0" encoding="utf-8"?>
<Patch>
  <Operation Class="PatchOperationFindMod">
    <mods>
      <li>Combat Extended - Magazine Fed</li>
    </mods>
    <match Class="PatchOperationConditional">
      <xpath>Defs/ThingDef[defName="YourMod_PlasmaRifle"]/modExtensions</xpath>
      <match Class="PatchOperationAdd">
        <xpath>Defs/ThingDef[defName="YourMod_PlasmaRifle"]/modExtensions</xpath>
        <value>
          <li Class="CE_MagazineFed.MagazineTextureExtension">
            <texPath>Things/Item/Ammo/YourMod/PlasmaMag_Loaded</texPath>
            <emptyTexPath>Things/Item/Ammo/YourMod/PlasmaMag_Empty</emptyTexPath>
          </li>
        </value>
      </match>
      <nomatch Class="PatchOperationAdd">
        <xpath>Defs/ThingDef[defName="YourMod_PlasmaRifle"]</xpath>
        <value>
          <modExtensions>
            <li Class="CE_MagazineFed.MagazineTextureExtension">
              <texPath>Things/Item/Ammo/YourMod/PlasmaMag_Loaded</texPath>
              <emptyTexPath>Things/Item/Ammo/YourMod/PlasmaMag_Empty</emptyTexPath>
            </li>
          </modExtensions>
        </value>
      </nomatch>
    </match>
  </Operation>
</Patch>
```

> **Texture Guidelines**: Use a square transparent PNG (`128×128` or `256×256` recommended) placed under `Textures/` (omit `.png` in XML). Missing or misspelled paths log a single warning and fall back cleanly to the default magazine icon without throwing red errors.
