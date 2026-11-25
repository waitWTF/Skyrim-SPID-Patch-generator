# 02 – Visibility: why NPCs end up naked or invisible, and how to prevent it

Status: research, 2026-11-24. Scope: Skyrim SE/AE (form version 44, CK 1.6.x). Goal of the app: **no naked or invisible NPCs** after an SPID-based outfit distribution.

How to read this:
- **Naked** means the body slot (32) is empty, so the race skin shows (underwear or nude body).
- **Invisible** means an item is equipped in a slot, so the skin is hidden there, but no mesh draws for this actor's race and sex. The result is a missing torso, hands or feet ("floating head").

Confidence markers: **[src]** = taken from a cited source. **[code]** = read from the source code of xEdit, CommonLib or SPID. **[community]** = repeated in modding forums but not verified in the engine. **[unverified]** = our inference; test in game before relying on it.

Source note: UESP and the CK wiki block automated fetches (HTTP 403 / Cloudflare). UESP pages were read as raw wikitext (`index.php?...&action=raw`). Nexus mod pages could not be fetched. xEdit's record definitions (`wbDefinitionsTES5.pas`) were used as the authoritative binary layout, because xEdit reads and writes these records correctly.

---

## 1. Record anatomy (what the parser must read)

### 1.0 Container basics (needed for every record below)

- **Record header, 24 bytes:** `char[4] type`, `uint32 dataSize` (excludes the header), `uint32 flags`, `uint32 formID`, `uint16 timestamp`, `uint16 versionControl`, `uint16 formVersion` (44 for SSE), `uint16 unknown`. If `flags & 0x00040000` (Compressed) is set, the data is `uint32 decompressedSize` followed by a zlib stream. [src: https://en.uesp.net/wiki/Skyrim_Mod:Mod_File_Format]
- **Subrecord header, 6 bytes:** `char[4] type`, `uint16 size`. If a subrecord is longer than 65535 bytes, an `XXXX` subrecord (size 4, holding a `uint32` real size) comes first, and the next subrecord's own size field is 0. [src: same]
- **FormIDs are plugin-relative.** The high byte indexes the plugin's own `MAST` list. Index = master count means "this plugin". Resolve every FormID through the load order (ESL/light plugins: `0xFE` + 12-bit slot). Every cross-reference below (OTFT→ARMO, ARMO→ARMA, ARMA→RACE, NPC_→OTFT) needs this.
- **Overrides win.** The last plugin in load order that contains a record supplies the effective version. Analysis must run on the winning override of each record, not the first definition.
- **The same signature can mean different things in different records.** `MODL` is a model path (zstring) in many records, but in ARMO it is a FormID pointing to an ARMA, and in ARMA it is a RACE FormID. `RNAM` is a RACE in ARMO and ARMA, an "Armor Race" in RACE, and a race in NPC_. Parse by record type, never by subrecord signature alone.

### 1.1 OTFT – Outfit

| Subrecord | Type / size | Meaning |
|---|---|---|
| `EDID` | zstring | Editor ID |
| `INAM` | `formid[]`, size = 4 × n | Items: each is an **ARMO or LVLI** (xEdit: `wbArrayS(INAM, 'Items', [ARMO, LVLI])`) |

Sources: https://en.uesp.net/wiki/Skyrim_Mod:Mod_File_Format/OTFT, xEdit `RegisterRecordDef(OTFT…)` in https://github.com/TES5Edit/TES5Edit/blob/dev-4.1.6/Core/wbDefinitionsTES5.pas

Notes:
- When an outfit is initialized, each LVLI entry is resolved against the **actor's level**. SPID calls `InventoryChanges::InitOutfitItems(outfit, actorLevel)` [code: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/master/SPID/src/Outfits/OutfitManager%2BEquip.cpp].
- An empty `INAM`, or an OTFT whose LVLIs all roll empty, gives a naked NPC. This is legal data and the engine does not complain.

### 1.2 ARMO – Armor (the inventory item)

Record header flags (xEdit): `0x04` Non-Playable (moved here from BODT since Hearthfire), `0x40` Shield, `0x8000` Visible When Distant. [code: wbDefinitionsTES5.pas `RegisterRecordDef(ARMO…)`]

Subrecords, in xEdit order. Visibility-relevant rows are **bold**.

| Subrecord | Type / size | Meaning |
|---|---|---|
| `EDID` | zstring | Editor ID |
| `VMAD` | struct | Scripts |
| `OBND` | 12 bytes | Bounds |
| `FULL` | lstring (uint32 string ID if the plugin is localized) | Name |
| `EITM` / `EAMT` | formid / uint16 | Enchantment |
| `MOD2` (+`MO2T`, `MO2S`), `ICON`, `MICO` | zstring … | **Male ground/inventory model, not the worn model** |
| `MOD4` (+`MO4T`, `MO4S`), `ICO2`, `MIC2` | zstring … | Female ground/inventory model. If missing, MOD2 is used |
| **`BOD2`** (or legacy `BODT`) | 8 bytes (BODT: 8 or 12) | **Biped slots + armor type**, see 1.5 |
| `DEST`… | struct | Destruction |
| `YNAM` / `ZNAM` | formid | Pickup / drop sound |
| `BMCT` | zstring | Ragdoll constraint template |
| `ETYP`, `BIDS`, `BAMT` | formid | Equip type / bash data (shields) |
| **`RNAM`** | formid → RACE | "Race". Usually `DefaultRace` (0x00000019). Race-specific only for skins (WNAM items). The CK uses it to filter the ARMA list. It does **not** decide who can see the item; the ARMA races do (see 2.2). [src UESP ARMO; community] |
| `KSIZ` / `KWDA` | uint32 / formid[KSIZ] | Keywords |
| `DESC` | lstring | Description |
| **`MODL`** (repeating) | formid → **ARMA** | **"Armature" list. One entry per addon. Several ARMAs can serve different races, or one race with several slots/pieces** |
| `DATA` | 8 bytes: `int32 value`, `float weight` | |
| `DNAM` | int32 | Armor rating × 100 |
| **`TNAM`** | formid → ARMO | **Template armor.** Used by CK-generated enchanted variants. In SSE the engine does **not** copy the ARMA list from the template at runtime [unverified]. Treat TNAM as information only and validate this record's own `MODL` list. |

Sources: https://en.uesp.net/wiki/Skyrim_Mod:Mod_File_Format/ARMO, wbDefinitionsTES5.pas.

### 1.3 ARMA – Armor Addon (the worn mesh, per race)

| Subrecord | Type / size | Meaning |
|---|---|---|
| `EDID` | zstring | |
| **`BOD2`** (or `BODT`) | 8 bytes (BODT 12) | **Slots this addon fills.** Skill is always 2 (None) in ARMA. In legacy BODT, general flag `0x01` = Modulates Voice |
| **`RNAM`** | formid → RACE | **Primary race** (required). Most vanilla addons use `DefaultRace` |
| **`DNAM`** | 12 bytes | `uint8 malePriority`, `uint8 femalePriority`, **`uint8 weightSliderMale`**, **`uint8 weightSliderFemale`** (flags: `0x01` unknown, **`0x02` Enabled** = the engine expects both `_0.nif` and `_1.nif`), `uint8[2] unknown`, `uint8 detectionSoundValue`, `uint8 unknown`, `float weaponAdjust` |
| **`MOD2`** (+`MO2T`, `MO2S`) | zstring | **Male third-person (world) model**, relative to `Data\Meshes\` |
| **`MOD3`** (+`MO3T`, `MO3S`) | zstring | **Female third-person (world) model** |
| `MOD4` (+`MO4T`, `MO4S`) | zstring | Male first-person model |
| `MOD5` (+`MO5T`, `MO5S`) | zstring | Female first-person model |
| `NAM0` / `NAM1` | formid → TXST | Male / female skin texture |
| `NAM2` / `NAM3` | formid → FLST | Male / female skin texture swap list (xEdit naming; UESP calls them 1st-person textures) |
| **`MODL`** (repeating, sorted) | formid → RACE | **Additional races** |
| `SNDD` | formid → FSTS | Footstep set |
| `ONAM` | formid → ARTO | Art object |

`MOxT` = model texture hash data (array of 12-byte entries, skip it). `MOxS` = alternate textures: `uint32 count`, then per entry `uint32 nameLen`, `char[nameLen] name`, `formid TXST`, `int32 3DIndex`.

Gender and viewpoint fallback per UESP:
- "If MOD3 is not present, MOD2 is both genders."
- "If MOD4 is not present, MOD2/3 are all viewpoints."
- Some records have only MOD2/MOD4, or only MOD3/MOD5 (gender-specific items, e.g. Astrid). [src: https://en.uesp.net/wiki/Skyrim_Mod:Mod_File_Format/ARMA]

The reverse case (MOD3 present, MOD2 missing) has no documented fallback, so male actors draw nothing.

Weight slider:
- When `0x02` is set for a sex, the engine blends `<name>_0.nif` (weight 0) and `<name>_1.nif` (weight 100).
- The stored path normally ends in `_1.nif` (or `_0.nif`). The engine derives the sibling file.
- Both files must exist. A missing sibling is a classic cause of invisible pieces or a crash at some weights [community]. xEdit has commented-out code that defaults the flag to 2. [code]

### 1.4 LVLI – Leveled Item

| Subrecord | Type / size | Meaning |
|---|---|---|
| `EDID` | zstring | |
| `OBND` | 12 bytes | Always zero |
| **`LVLD`** | uint8 | **Chance None (0–100)**. 75 means a 25 % chance to spawn anything |
| **`LVLF`** | uint8 flags | `0x01` Calculate from all levels ≤ player's level (when an NPC uses it, the reference level is the NPC's level), `0x02` **Calculate for each item in count**, `0x04` **Use All**, `0x08` Special Loot |
| **`LVLG`** | formid → GLOB | **If present, the global's value replaces LVLD as chance none** (runtime value, so it is unknown statically) |
| `LLCT` | uint8 | Entry count (max 255) |
| **`LVLO`** (repeating) | 12 bytes | `uint16 level`, `uint8[2] unused`, `formid item` (ARMO, LVLI, WEAP, …), `uint16 count`, `uint8[2] unused` |
| `COED` (optional, after its LVLO) | 12 bytes | `formid owner`, `uint32 globalOrRank`, `float itemCondition` |

Sources: https://en.uesp.net/wiki/Skyrim_Mod:Mod_File_Format/LVLI, wbDefinitionsTES5.pas `RegisterRecordDef(LVLI…)`, and `wbLeveledListEntry` in https://github.com/TES5Edit/TES5Edit/blob/dev-4.1.6/Core/wbDefinitionsCommon.pas. UESP shows level and count as uint32. xEdit reads them as uint16 plus 2 bytes of padding. Reading the low 16 bits works either way.

How a list resolves (rules the static simulator must follow):
- **Without Use All:** take the entries with `level ≤ actorLevel`. Without `0x01`, use only the highest level that qualifies; with `0x01`, use all qualifying levels. Pick one entry at random. Then apply chance none.
- **Nested LVLIs** each roll their own chance none.
- **No entry qualifies** (every entry level is above the NPC's level), so the list is empty for that NPC. Low-level NPCs are the common case.
- **Use All** adds every entry, and each nested list still rolls.
- **"Calculate for each item"** only matters when count > 1.

### 1.5 BOD2 / BODT – biped slot layout

- **`BOD2` (8 bytes):** `uint32 bipedFlags`, `uint32 armorType` (0 Light, 1 Heavy, 2 None).
- **`BODT` (12 bytes, older records; 8-byte variant in a few Skyrim.esm records):** `uint32 bipedFlags`, `uint8 generalFlags` (`0x01` ARMA Modulates Voice, `0x10` ARMO Non-Playable), `uint8[3] junk`, `uint32 armorType` (missing in the 8-byte variant; default None). xEdit converts BODT to BOD2 on load. Our parser should normalise the same way.

Slot bit = `1 << (slotNumber − 30)`:

| Bit | Slot | Name (humanoid) | Bit | Slot | Name |
|---|---|---|---|---|---|
| 0x00000001 | 30 | Head | 0x00004000 | 44 | (unnamed; often face/mouth) |
| 0x00000002 | 31 | Hair | 0x00008000 | 45 | (neck/cape) |
| **0x00000004** | **32** | **Body** | 0x00010000 | 46 | (cloak) |
| 0x00000008 | 33 | Hands | 0x00020000 | 47 | (backpack) |
| 0x00000010 | 34 | Forearms | 0x00040000 | 48 | |
| 0x00000020 | 35 | Amulet | 0x00080000 | 49 | |
| 0x00000040 | 36 | Ring | 0x00100000 | 50 | DecapitateHead |
| 0x00000080 | 37 | Feet | 0x00200000 | 51 | Decapitate |
| 0x00000100 | 38 | Calves | 0x00400000–0x40000000 | 52–60 | unnamed |
| 0x00000200 | 39 | Shield | 0x80000000 | 61 | FX01 |
| 0x00000400 | 40 | Tail | | | |
| 0x00000800 | 41 | LongHair | | | |
| 0x00001000 | 42 | Circlet | | | |
| 0x00002000 | 43 | Ears | | | |

Sources: https://en.uesp.net/wiki/Skyrim_Mod:Mod_File_Format/BOD2_Field, https://en.uesp.net/wiki/Skyrim_Mod:Mod_File_Format/BODT_Field. Slots 44–49 have community-convention names only. Papyrus `Armor.kSlotMask30…kSlotMask61` use the same bits [src: SKSE `Armor.psc`].

**ARMO slots and ARMA slots are separate fields.** The ARMO's BOD2 decides equip conflicts (what gets unequipped). Each ARMA's BOD2 decides which skin parts are hidden and where the mesh is attached. When they disagree, you get holes or clipping.

### 1.6 NPC_ and RACE fields we also need

**NPC_** [src: https://en.uesp.net/wiki/Skyrim_Mod:Mod_File_Format/NPC_]
- `ACBS` (24 bytes): `uint32 flags`, `int16 magickaOffset`, `int16 staminaOffset`, `uint16 level` (or PC-level multiplier × 1000 if flag `0x80`), `uint16 calcMinLevel`, `uint16 calcMaxLevel`, `uint16 speedMult`, `uint16 dispositionBase`, **`uint16 templateFlags`**, `uint16 healthOffset`, `uint16 bleedoutOverride`.
  - Flags: `0x01` Female, `0x02` Essential, `0x08` Respawn, `0x20` Unique, `0x80` PC Level Mult, `0x800` Protected, `0x4000` Summonable, `0x100000` Simple Actor, `0x20000000` Ghost, `0x80000000` Invulnerable.
  - Template flags: `0x01` **Use Traits** (race, sex, skin come from the template), `0x02` Use Stats (level), `0x80` Use Base Data, **`0x100` Use Inventory** (inventory, outfits, geared-up item).
- `TPLT` formid → NPC_ or LVLN. `RNAM` race. **`WNAM` skin ARMO** (overrides the race skin).
- **`DOFT` default outfit**, **`SOFT` sleep outfit**.
- `COCT` uint32, then `CNTO` × n (8 bytes: `formid item`, `int32 count`) with optional `COED`.

**RACE** [src: https://en.uesp.net/wiki/Skyrim_Mod:Mod_File_Format/RACE]
- `WNAM` skin ARMO.
- `BODT`/`BOD2` (the race's biped slots).
- `DATA` flags: `0x01` Playable, **`0x04` Child**.
- `NAM8` morph race.
- **`RNAM` Armor Race**: the race whose addons this race borrows (xEdit: `wbFormIDCk(RNAM, 'Armor race', [RACE, NULL])`).

UESP: "The RNAM record being set to a vanilla race obviates any need to change armor … records to account for the new race."

---

## 2. Every cause of naked or invisible NPCs

### 2.1 ARMA missing the world model for the actor's sex
- **Female actor:** MOD3 is missing. UESP says MOD2 is then used for both sexes, so the result is a male mesh on a female body (clipping or gaps), not invisibility [src]. In-engine confirmation is pending [unverified].
- **Male actor:** MOD2 is missing and MOD3 is present. Nothing draws, so the piece is invisible.
- Both missing: invisible for everyone.
- An empty string counts as missing.

### 2.2 Actor race not covered by any ARMA of the item
- At equip time the engine selects, from the ARMO's `MODL` list, the ARMA whose `RNAM` or `MODL` (additional races) matches the actor's race.
- The match also counts if the actor's race borrows a matching race through its RACE `RNAM` (Armor Race).
- CommonLib's reimplementation walks the whole `armorParentRace` chain (`TESObjectARMA::IsValidRace` → `HasArmorRace`) [code: https://github.com/CharmedBaryon/CommonLibSSE-NG/blob/main/src/RE/T/TESObjectARMA.cpp].
- **There is no implicit fallback to DefaultRace.** DefaultRace only helps when the actor's race lists DefaultRace as its Armor Race, or when an ARMA lists the actor's race [code; forum: https://forums.nexusmods.com/topic/1340270-custom-races-and-armoraddons].
- If no ARMA matches, the item still **equips** (slots occupied, skin hidden) and draws nothing. That is a **missing torso or invisible piece**.

Typical victims:
- **Vampire variants** (`NordRaceVampire`, … since Dawnguard). Vanilla addons list them explicitly; many mod addons only list the 10 playable races. Forum reports describe invisible pieces fixed by adding the vampire races to Additional Races [community, same forum thread].
- **Beast races** (Khajiit and Argonian): often deliberately use separate addons for feet and head. A mod that ships only a human addon gives invisible feet or helmets.
- **Child races.** Children are separate races with the Child flag [src: https://en.uesp.net/wiki/Skyrim:Child]. Adult addons never cover them. UESP also documents a Hearthfire bug where children switch to underwear after being given clothes.
- **Elder, Snow Elf, Dremora, Afflicted, Manakin races, and modded custom races** whose Armor Race is unset.
- SPID itself refuses an outfit if any **direct ARMO** in it has no ARMA valid for the actor's race (`Manager::CanEquipOutfit`). LVLI entries are **not** checked [code: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/master/SPID/src/Outfits/OutfitManager.cpp]. Invisible pieces are therefore most likely to come from leveled lists.

### 2.3 Biped slot conflicts inside one outfit
- When an item is equipped, every worn item whose ARMO slot mask overlaps it is unequipped.
- Inside one outfit, two items that share any bit means one of them ends up unworn. The order is not guaranteed [unverified].
- Dangerous case: a multi-slot item (e.g. a robe covering 32|33|37|38) loses to a smaller item that shares one slot (gloves on 33). The body slot ends up **empty**, so the NPC is naked.

### 2.4 Armor covers slot 32 but its mesh has no body
- Revealing armors, "armor-only" meshes made for a separate body replacer, and armors that assume a body mod (CBBE/UNP/3BA/BHUNP) the user does not have.
- The skin body is hidden (slot 32 occupied) but the NIF contains no body geometry, giving see-through gaps.
- Detectable only from the mesh. In the NIF, a `BSDismemberSkinInstance` partition with body part `32` (SBP_32_BODY) should belong to a shape that is actually skin, or the shape name or texture should point at a body texture (`actors\character\…\body`). The heuristic is [unverified].

### 2.5 Outfit items vs. inventory items
- NPCs auto-equip the "best" armor from their inventory (by armor rating and value). Inventory items from `CNTO`, death items or the player can beat outfit pieces.
- Outfit pieces are tagged in the inventory (engine ExtraOutfitItem data). When the outfit changes, only tagged items are removed. Untagged armor stays and may be re-equipped, causing mixed or partial outfits, or slot conflicts (2.3).
- SPID's hook re-initializes outfit items only when the actor **does not have them** (`actor->HasOutfitItems`). Skipped for dead actors whose inventory change was saved [code: OutfitManager+Equip.cpp].

### 2.6 NPCs that carry outfit items in their base inventory (CNTO)
- If an NPC_ `CNTO` contains ARMO that overlaps the distributed outfit's slots, the inventory copy competes with the outfit copy (2.5).
- Clothing-in-inventory instead of outfit: SPID-outfit mod pages describe NPCs dressed through items rather than an OTFT never changing outfits under SPID [community, Nexus search results e.g. https://www.nexusmods.com/skyrimspecialedition/mods/68841].

### 2.7 Engine unequip cascade / "same outfit" quirk
- Covered in 2.3: equipping one item unequips every overlapping item.
- Separately, SPID outfit mods report that **assigning an NPC the outfit they already wear can leave them naked** because of an engine limitation [community, Nexus search results].
- SPID's changelog lists fixes for **"outfit stacking"**: an actor that is re-rolled to a different outfit, or to none, accumulates or loses items, "cause of naked NPCs". It also added a "double forced outfit equip" for an unreproducible naked-NPC report [src: SPID changelog, https://www.nexusmods.com/skyrimspecialedition/mods/36869].

### 2.8 Leveled list "chance none" and level gating
- `LVLD > 0` anywhere on the path from OTFT to a body item, an `LVLG` global, or all entries above the NPC's level. Any of these can leave slot 32 empty.
- Some vanilla outfits rely on this on purpose (beggars, prisoners). It is a problem only when the user's goal is "never naked".

### 2.9 Meshes missing on disk (BSA vs. loose)
- ARMA paths resolve under `Data\Meshes\`. Lookup order: loose files win over archives.
- Archives load when named after a plugin (`<plugin>.bsa`, `<plugin> - Textures.bsa`), or when listed in `Skyrim.ini` `[Archive] sResourceArchiveList` / `sResourceArchiveList2`. SSE BSA format is v105 (LZ4) [src: https://en.uesp.net/wiki/Skyrim_Mod:Archive_File_Format].
- A missing NIF draws nothing, so the piece is **invisible**.
- A missing texture is **not** invisible: it shows purple or "missing texture" art and needs a separate warning.
- Mod managers matter: MO2 uses a virtual file system, so the app must read the profile's `modlist.txt` and mods folders, or the generated `Data` view.

### 2.10 Skeleton / HDT-SMP / body physics (out of scope)
Armors weighted to bones the skeleton lacks (XPMSSE needed), broken SMP XMLs, or CBPC configs can make meshes vanish or explode. Not detectable from plugin data. We only report "requires XPMSE / SMP" when the mod declares it.

### 2.11 Template "Use Inventory" (0x100) and "Use Traits" (0x01)
- **Use Inventory:** the NPC's own `DOFT`, `SOFT` and `CNTO` are **ignored**; outfit and inventory come from `TPLT`, recursively, through LVLN entries too.
- **Use Traits:** race, sex and skin also come from the template.
- Static analysis must resolve the template chain to know the effective outfit, race and sex. With an LVLN template there are several possible bases, so evaluate all of them.
- SPID distributes to the runtime actor, so its outfit lands on the actor either way. But SPID's `CanEquipOutfit` returns false when **the actor base has no default outfit** ("Actors that don't have default outfit can't wear any outfit") [code].

### 2.12 Sleep outfit
`SOFT` is worn while sleeping. If it is empty or broken, NPCs look naked in bed. If the user wants "never naked" even in beds, check it too.

### 2.13 SPID-specific behaviour
- **Applied on load, not instantly.** `SetDefaultOutfit` "does not apply outfits immediately … applied once the actor is loaded", inside SPID's `Load3D` hook. During save loading, equip is deferred until after the SKSE load event [code: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/master/SPID/src/Outfits/OutfitManager.h]. Actors already in a loaded cell can keep their old clothes until their 3D reloads (cell change, `recycleactor`, `disable`/`enable`).
- **Outfit mod removed.** SPID 7.x reverts to the original outfit when the distributed outfit can't be looked up [src: https://github.com/powerof3/Spell-Perk-Item-Distributor/issues/73]. Older versions, or items removed with the plugin, leave empty slots until the outfit re-initializes. Users are told to run `resetinventory` [community].
- **Manual SetOutfit suspends SPID.** If any script calls `SetOutfit` with something other than the plugin-defined outfit, SPID suspends its replacement until `SetOutfit(initialOutfit)` is called again [code, OutfitManager.h comments].
- **`resetinventory`.** SPID hooks it to re-initialize the **distributed** outfit (`ProcessResetInventory`) [code].
- **Dead NPCs.** Only replacements for dead NPCs persist in the co-save. Death-distributed outfits have the highest priority [src: issues #74, #65].
- **Open reports:** some guards get no outfits (#62); NPCs from Populated Cities don't re-initialize outfits (#86, closed as not reproducible) [src: https://github.com/powerof3/Spell-Perk-Item-Distributor/issues].

### 2.14 Race skin / WNAM (naked becomes invisible)
- If an NPC's or race's skin ARMO (`WNAM`) has no ARMA for the race or sex, the **naked** body is invisible.
- This is not caused by outfits, but removing clothes exposes it. Check it, because "undressed by our reset" plus a broken skin gives the worst result.

---

## 3. Detection and auto-fix tables

Severity scale:
- **S1** invisible body part
- **S2** naked torso
- **S3** partial or mismatched outfit (gaps, missing pieces, clipping)
- **S4** cosmetic or informational

### 3.1 Model and race coverage

| Condition | Static detection (plugin data only) | Needs mesh/BSA access | Severity | Suggested auto-fix |
|---|---|---|---|---|
| ARMA has no world model for male (MOD2 missing or empty) | For each NPC→outfit→ARMO→ARMA chosen for the NPC's race: male NPC and `MOD2` missing | – | S1 | Swap the piece for a same-slot item that has a male model, or drop the outfit for male NPCs (filter the SPID line with sex `M`/`F`) |
| ARMA has no female model (MOD3 missing) | Female NPC and `MOD3` missing (MOD2 used as fallback) | Check MOD2 mesh exists | S3 (S1 if MOD2 is also missing) | Warn. Offer to restrict the outfit to male NPCs |
| Model path points to a file that doesn't exist | – | Resolve `meshes\<path>` in loose files, then in loaded BSAs | S1 | Exclude the item from distribution. Name the mod that should provide it |
| Weight slider enabled but `_0`/`_1` sibling missing | `DNAM.weightSlider{M,F} & 0x02` | Check both `_0.nif` and `_1.nif` | S1 / possible crash | Exclude the item, or warn |
| Actor race not covered by any ARMA of an ARMO | Compute coverage: race R covered if R or any RACE.RNAM ancestor ∈ {ARMA.RNAM} ∪ ARMA.MODL, for any ARMA in ARMO.MODL. Includes vampire, child, beast and custom races | – | S1 (if body slot), S3 otherwise | Exclude those races in the SPID line (race filter), or pick an alternative outfit for them. **Optional patch:** add the race to ARMA `MODL` in our generated ESP. Only if the meshes fit, e.g. vampire variant → base race. Never for beast races or children |
| Race's own skin (WNAM) not covered | Same coverage check for RACE.WNAM / NPC_.WNAM ARMAs | Mesh exists | S1 when undressed | Warn only (not our data) |
| ARMO slot 32 but no ARMA with slot 32 for this race | ARMO BOD2 has 0x4; chosen ARMA's BOD2 lacks 0x4 | – | S1 (skin hidden, nothing drawn) | Exclude the item |
| ARMO slot 32 but mesh has no body geometry | – | Parse NIF: is there a shape in partition 32 with a skin/body texture? | S1/S3 | Warn "needs body replacer X"; let the user whitelist |
| ARMO with an empty `MODL` list | ARMO has no `MODL` | – | S1 | Exclude |
| TNAM template armor present | Note the template; validate this record's own `MODL` | – | S4 | None |

### 3.2 Outfit composition

| Condition | Static detection | Needs mesh/BSA | Severity | Suggested auto-fix |
|---|---|---|---|---|
| No body item at all | Expand OTFT (and LVLIs) and union slot masks; 0x4 never present | – | S2 | Add a fallback body item (e.g. a vanilla clothes LVLI covering 32) to our generated outfit |
| Slot overlap between pieces | Pairwise `maskA & maskB ≠ 0` across expanded items (worst case over LVLI alternatives) | – | S3; S2 if a body item can lose | Remove the smaller overlapping piece, or split it into another outfit variant |
| LVLI may roll empty for the body slot | Path from OTFT to every body item has `LVLD > 0`, `LVLG` set, or no entry ≤ NPC level. Compute P(empty) per NPC level band | – | S2 | In our generated outfits, wrap with a copied LVLI with chance none 0 and the lowest entry level 1. Or add a fallback body item |
| Outfit empty | `INAM` count 0 | – | S2 | Don't distribute it |
| Non-ARMO / non-LVLI in INAM | Type check | – | S4 | Strip |
| Sleep outfit empty or broken | `SOFT` resolves to no body item | – | S2 (in bed) | Optional: also set a sleep outfit |

### 3.3 Actor and inventory context

| Condition | Static detection | Needs mesh/BSA | Severity | Suggested auto-fix |
|---|---|---|---|---|
| NPC has no DOFT (SPID can't apply) | Effective NPC (after template resolution) has no `DOFT` | – | S4 (stays as is) | Report. Optionally give such NPCs a DOFT in our patch |
| Template Use Inventory | `ACBS.templateFlags & 0x100` | – | S4 | Analyse the template's outfit, not the NPC's |
| Use Traits changes race/sex | `& 0x01`; resolve the chain, including all LVLN options | – | S4 | Analyse every possible race/sex combination |
| Base inventory has armor overlapping the outfit | `CNTO` ARMO whose mask overlaps the outfit's union mask | – | S3 (S2 if it displaces a body item and is itself invisible) | Report. The runtime reset script (section 4) removes it |
| Base inventory armor invisible for race | Coverage check on `CNTO` armors | Mesh exists | S1 | Report. Runtime removal |
| Death item / player-given items | Not in plugins | – | S3 | Runtime only (section 4) |
| Children, creatures, summons | Race Child flag; non-humanoid race (no slot 32 in RACE BOD2) | – | – | Exclude from distribution by default |

### 3.4 Runtime and SPID lifecycle

| Condition | Static detection | Needs mesh/BSA | Severity | Suggested auto-fix |
|---|---|---|---|---|
| Outfit not applied until cell reload | – | – | S4 | Tell the user: change cells or wait. The optional script re-applies on load |
| Outfit mod later removed | Compare our patch's masters against the load order on each run | – | S2 | SPID ≥ 7.x reverts. Recommend `resetinventory` or our script |
| Other mod calls SetOutfit on the same NPC | Scan VMAD scripts for `SetOutfit`? Not reliable | – | S3 | Report a known conflict list |
| Same outfit assigned again / outfit stacking | – | – | S2 | Require a recent SPID version. Our script uses an empty-then-target outfit swap |
| Skeleton / physics | – | Out of scope | – | Out of scope |

---

## 4. Facts for an inventory-reset Papyrus/SKSE script

### 4.1 Core API (signatures from source)

**Vanilla** [src: https://github.com/ianpatt/skse64/tree/master/scripts/vanilla]
- `Actor.SetOutfit(Outfit akOutfit, bool abSleepOutfit = false)`. Sets and wears. `abSleepOutfit = true` sets the **sleep** outfit instead of the default.
  - It acts on the actor's base (leveled base for leveled actors), so every reference sharing the base is affected.
  - Re-setting the same outfit is a no-op or can leave the NPC naked [community], so force a change with `SetOutfit(EmptyOutfit)` then `SetOutfit(target)`.
  - Any SetOutfit with a non-plugin outfit **suspends SPID's replacement** for that NPC (2.13).
- `ObjectReference.RemoveAllItems(ObjectReference akTransferTo = None, bool abKeepOwnership = false, bool abRemoveQuestItems = false)`. Pitfalls:
  - It removes **equipped** items, so the NPC is naked until the outfit re-inits.
  - It removes outfit-tagged items, and the engine may not re-add them until the outfit changes or the inventory is reset.
  - It also removes player-given gear (data loss for followers).
  - It fires `OnItemRemoved` per stack, which is slow on big inventories.
  - With `abRemoveQuestItems = false`, quest-alias items stay.
  - **Do not use it as the reset tool.** Remove targeted items instead.
- `Actor.UnequipAll()`, `Actor.EquipItem(Form, abPreventRemoval, abSilent)`, `Actor.IsEquipped(Form)`.
- `Actor.IsEssential()`, `ActorBase.IsProtected()`, `ActorBase.IsEssential()`, `Actor.IsPlayerTeammate()`, `Actor.IsCommandedActor()` (summons/thralls), `Actor.IsDead()`, `Actor.IsChild()`, `Actor.GetRace()`, `Actor.GetLeveledActorBase()`, `ActorBase.GetSex()`.
- Events: `OnLoad()` ("fired every time this object is loaded"), `OnCellAttach()`, `OnItemAdded(Form, int, ObjectReference, ObjectReference akSourceContainer)`.

**SKSE** [src: https://github.com/ianpatt/skse64/tree/master/scripts/modified]
- `Form Actor.GetWornForm(int slotMask)`, where `slotMask = Armor.GetMaskForSlot(slot)`.
- `ActorBase.GetOutfit(bool bSleepOutfit = false)`, `Outfit.GetNumParts()`, `Outfit.GetNthPart(int)`.
- `Armor.GetSlotMask()`, `Armor.GetNumArmorAddons()`, `Armor.GetNthArmorAddon(int)`, `Armor.GetModelPath(bool bFemale)` (ground model).
- `ArmorAddon.GetModelPath(bool firstPerson, bool female)`, `ArmorAddon.GetSlotMask()`, `ArmorAddon.GetNumAdditionalRaces()`, `ArmorAddon.GetNthAdditionalRace(int)`.
  - **No getter for the ARMA's primary race** (RNAM) exists, so a full race check isn't possible in Papyrus. Ship the result of our static analysis instead (see 4.4).
- `ObjectReference.ResetInventory()`: same as the console `resetinventory`. It rebuilds the inventory from the base. SPID hooks it to keep the distributed outfit.
- `Actor.QueueNiNodeUpdate()`: refreshes 3D. "DO NOT USE WHILE MOUNTED".
- `Race.IsChildRace()`.

**PO3 Papyrus Extender** (`PO3_SKSEFunctions`, `PO3_Events_Form`) [src: https://github.com/powerof3/PapyrusExtenderSSE/blob/master/Papyrus/Source/scripts/PO3_SKSEFunctions.psc]
- `Actor[] GetPlayerFollowers()`: follower detection.
- `Form[] AddItemsOfTypeToArray(ObjectReference, int aiFormType, bool abNoEquipped=true, bool abNoFavorited=false, bool abNoQuestItem=false)`. Use `aiFormType = 26` (ARMO) and `abNoQuestItem = true` to list removable armor without quest items.
- `Form[] GetQuestItems(ObjectReference, …)`, `Bool IsQuestItem(ObjectReference)`, `Alias[] GetRefAliases(ObjectReference)`. Any alias on the actor means a quest owns it, so skip or be careful.
- `Form[] AddAllEquippedItemsToArray(Actor)`, `Form[] AddAllEquippedItemsBySlotToArray(Actor, int[] aiSlots)`.
- `UnequipAllOfType(Actor, int armorType, int[] slotsToSkip)`, `RemoveArmorOfType(Actor, int armorType, int[] slotsToSkip, bool abEquippedOnly)`.
- `RemoveAllModItems(ObjectReference, string asModName, bool abOnlyUnequip)`: clean items of a removed or replaced outfit mod.
- `Bool ResetActor3D(Actor, string)`, `Actor GetCommandingActor(Actor)`.
- `string GetFormEditorID(Form)`: needs powerofthree's Tweaks "Load EditorIDs" for most form types.
- `Actor[] GetActorsByProcessingLevel(int)` (0 = high/loaded actors), `FindAllReferencesOfFormType(ObjectReference, int formType, float radius)` (62 = ACHR).
- Events: `RegisterForCellFullyLoaded(Form)` → `OnCellFullyLoaded(Cell)`; `RegisterForActorResurrected` → `OnActorResurrected(Actor, bool abResetInventory)`; quest start/stop/stage events.

**powerofthree's Tweaks** [src: https://github.com/powerof3/po3-Tweaks, Nexus 51073]: provides no outfit functions. It matters only for **Load EditorIDs** (readable report names via `GetFormEditorID`) and `IsTweakInstalled(String)`.

### 4.2 What the reset must skip or protect

- **Player.**
- **Followers:** `IsPlayerTeammate()`; `CurrentFollowerFaction` rank ≥ 0 (Skyrim.esm 0x0005C84E); PO3 `GetPlayerFollowers()`. Their gear is player-managed. Default: never strip them, only report.
- **Quest-owned actors:** any ref alias (PO3 `GetRefAliases`). Alias flags live in QUST alias `FNAM` (uint32): bit 0 Reserves Reference, bit 2 **Quest Object**, bit 6 **Essential**, bit 10 **Protected**, bit 4 Allow Dead, bit 7 Allow Disabled [code: wbDefinitionsTES5.pas QUST]. Quest-object **items** are kept with `abNoQuestItem=true`.
- **Essential / protected:** `ACBS` 0x02 / 0x800 statically; `IsEssential()` / `ActorBase.IsProtected()` at runtime. These are usually important NPCs whose outfit is scripted. Default: process them, but never strip quest items.
- **Summons, thralls, ghosts:** `IsCommandedActor()`, ACBS Ghost 0x20000000.
- **Dead actors:** SPID treats them specially; skip by default.
- **Children:** `IsChild()`. Skip.
- **Player-given items:** there is no vanilla API to know an item's origin. Options:
  - (a) Never touch followers or spouses.
  - (b) Track with an `OnItemAdded` handler on a ReferenceAlias (`akSourceContainer == PlayerRef`), recorded via PapyrusUtil StorageUtil. Only works for aliased actors.
  - (c) Only remove items whose `GetFormModName` (PO3) is a known outfit plugin or is in the base `CNTO`.
  - (c) is the safest automatic choice.

### 4.3 Running it on the next load

Options, best first:
1. **SPID-distributed ability.**
   - Add `Spell = OurResetAbility|…` to our generated `_DISTR.ini`, with the same filters as the outfit.
   - The magic effect script's `OnEffectStart` runs when the actor loads, reaching each affected NPC without scanning.
   - Gate it with a version int (StorageUtil or a faction rank) so the reset runs once per actor.
   - Remove the ability after it runs, or make it a no-op.
2. **PO3 `RegisterForCellFullyLoaded`** on a player-alias script.
   - Then iterate `GetActorsByProcessingLevel(0)`.
   - Catches actors already loaded, which is the SPID "not until cell reload" gap.
3. **Quest + ReferenceAlias `OnLoad`/`OnCellAttach`.** Only for a fixed set of named NPCs.
4. **Player alias `OnPlayerLoadGame`** for a one-shot pass over loaded actors.

Suggested per-actor sequence:
1. Skip per 4.2.
2. `target = GetLeveledActorBase().GetOutfit()`.
3. Remove non-quest, unequipped armor that overlaps the outfit's slots (PO3 `AddItemsOfTypeToArray(…, 26, false, false, true)`, then `RemoveItem`).
4. `SetOutfit(EmptyOutfit)`, then `SetOutfit(target)`. Or use `ResetInventory()` when the NPC has no player items.
5. Wait about 0.5 s.
6. Verify (4.4).

### 4.4 Detecting empty or invisible body slots for the post-run report

```papyrus
int kBody = 0x00000004 ; Armor.GetMaskForSlot(32)
Armor worn = akActor.GetWornForm(kBody) as Armor
if !worn
    ; naked torso (skin shows)
elseif !HasModelFor(worn, akActor.GetLeveledActorBase().GetSex() == 1, akActor.GetRace())
    ; invisible torso
endif
```

- `HasModelFor`: loop `GetNthArmorAddon`, keep addons with `GetSlotMask() & kBody`, and require `GetModelPath(false, isFemale) != ""`. Race: check `GetNthAdditionalRace` contains the race. The **primary race is not exposed**, so also look the item up in a `FormList` of "ARMO × race known invalid" that our static analyser generates. Repeat for 33 (hands), 37 (feet), 30/31 (head/hair, informational).
- File existence at runtime: `MiscUtil.FileExists` (PapyrusUtil) on `Data/meshes/<path>` only sees loose files, not BSAs. Do that check statically instead.
- Output: `Debug.Trace` or PapyrusUtil `MiscUtil.WriteToFile` to a log that the app imports and shows as the post-run report.

### 4.5 Compiling .psc → .pex

- **Official:** `PapyrusCompiler.exe` from the Creation Kit (Steam, Windows, .NET Framework). It needs the vanilla `Scripts.zip` sources (shipped with the CK), SKSE's `.psc` and PO3's `.psc` as imports, plus `TESV_Papyrus_Flags.flg`. People report running it under Wine/CrossOver on macOS/Linux [community, unverified by us].
- **Caprica** (MIT, https://github.com/Orvid/Caprica):
  - **Upstream is Windows-only.** The README says it only compiles under MSVC; `main.cpp` includes `<Windows.h>` and uses `FindFirstFileA`; CI builds only on `windows-latest`. Releases ship `Caprica.exe` only (latest v0.3.0, 2023-10-02).
  - **Fork with a native port:** https://github.com/kxgcayh/Caprica (commit 2026-11-04, "port caprica to macOS and Linux"). It replaces Win32/MSVC/SSE code, builds with Clang on macOS and Linux (x64 and ARM64), and has CI smoke tests on all three OSes. It ships **no binaries**; we would build it ourselves. Not vetted for output parity.
  - Other active forks (gabriel-andreescu, KrisV-777, SkyrimScriptingBeta, which adds `-fwasm-exceptions`, i.e. a WebAssembly direction) remain Windows/MSVC-first.
- **Recommendation:** ship **precompiled `.pex`** with the app, compiled once on Windows CI with the CK compiler or Caprica. Users then never compile. If scripts must be generated per user, prefer data-driven scripts (FormLists/JSON read at runtime) over generated source.
- Licensing caveat: vanilla `.psc` sources come with the CK. Don't redistribute them; only our compiled `.pex`.

---

## Sources
- UESP file format pages (raw wikitext):
  - https://en.uesp.net/wiki/Skyrim_Mod:Mod_File_Format/ARMO
  - …/ARMA
  - …/OTFT
  - …/LVLI
  - …/NPC_
  - …/RACE
  - …/BOD2_Field
  - …/BODT_Field
  - https://en.uesp.net/wiki/Skyrim_Mod:Mod_File_Format
  - https://en.uesp.net/wiki/Skyrim_Mod:Archive_File_Format
  - https://en.uesp.net/wiki/Skyrim:Child
- xEdit record definitions:
  - https://github.com/TES5Edit/TES5Edit/blob/dev-4.1.6/Core/wbDefinitionsTES5.pas
  - https://github.com/TES5Edit/TES5Edit/blob/dev-4.1.6/Core/wbDefinitionsCommon.pas
  - Docs: https://tes5edit.github.io/docs/
- CommonLibSSE-NG `TESObjectARMA::IsValidRace`: https://github.com/CharmedBaryon/CommonLibSSE-NG/blob/main/src/RE/T/TESObjectARMA.cpp
- SPID source and issues:
  - https://github.com/powerof3/Spell-Perk-Item-Distributor/tree/master/SPID/src/Outfits
  - Issues #62, #64, #65, #73, #74, #75, #86: https://github.com/powerof3/Spell-Perk-Item-Distributor/issues
  - Nexus: https://www.nexusmods.com/skyrimspecialedition/mods/36869
- SKSE scripts: https://github.com/ianpatt/skse64/tree/master/scripts
- PO3 Papyrus Extender: https://github.com/powerof3/PapyrusExtenderSSE
- powerofthree's Tweaks: https://github.com/powerof3/po3-Tweaks
- Custom race / vampire addon threads: https://forums.nexusmods.com/topic/1340270-custom-races-and-armoraddons
- Caprica:
  - https://github.com/Orvid/Caprica
  - https://github.com/kxgcayh/Caprica
- Not reachable by automated fetch: ck.uesp.net (Cloudflare), Nexus mod pages (403), r/skyrimmods wiki (not fetched). The CK wiki pages for `SetOutfit`, `RemoveAllItems` and `GetWornForm` should be read manually to confirm the community notes marked above.
