# 01 — SPID (Spell Perk Item Distributor): grammar and outfit semantics

Research date: 2026-11-24. Scope: Skyrim SE/AE (and VR notes) SPID by powerofthree, maintained by powerofthree and adya.

## How this was researched (read first)

- **Primary source: the GitHub repo at commit `105725c` (2026-10-13), version 7.3.3.** I read the parser, distribution, filter and outfit-manager source and the bundled `resources/SPID Complete Reference.txt`. That file is the BBCode source of the Nexus article "SPID: The Complete Reference", stamped "as of SPID 7.3.0", changelog dated 29.04.26 ([ref-head]).
- **Nexus (mod page 36869, articles 6617 and 10421) returned HTTP 403 to automated fetches.** Nothing here was read directly from Nexus. Statements about the Nexus page come either from the repo copy of the reference article, or from search snippets, which are marked as such.
- **The GitHub repo has no wiki and no CHANGELOG file.** Release notes for 7.x are only "Full Changelog" compare links ([releases]). Version history was rebuilt from git tags and commit messages ([commits]), and each finding is mapped to the first tag that contains it.
- Where the documentation and the code disagree, **the code at the cited commit is treated as authoritative.** Every disagreement is flagged with ⚠️.

Link conventions: `[ref-…]` = the Complete Reference (repo copy). `[src-…]` = SPID source at commit 105725c. `[clib-…]` = powerof3/CLibUtil, the shared helper library SPID uses for config discovery and parsing.

---

## 1. Current version and the `_DISTR.ini` line grammar

### 1.1 Version

| Item | Value | Source |
|---|---|---|
| Latest release | **7.3.3**, published 2026-08-26 | [releases], [src-cmake] (`set(VERSION 7.3.3)`) |
| Previous | 7.3.2 (2026-07-29), 7.3.1 (2026-06-17), 7.3.0 (2026-05-09), 7.2.1 (2026-04-03), 7.2.0 (2026-03-30, after 24 RCs from 2024-07 to 2025-10), 7.1.3 (2024-04-17), 7.0.0 (2024-04-07), last 6.x = 6.8.2 / 6.8.5.rc9 (2024-03) | [releases] |
| Unreleased on `main` | Performance commits (2026-10-11..13). No syntax changes. | [commits] |

### 1.2 Line shape

```
Type = FormOrEditorID|StringFilters|FormFilters|LevelFilters|Traits|CountOrPackageIndex|Chance
```

- **Required:** Type and FormOrEditorID.
- **Optional:** the other six sections. Each may be left empty or written `NONE`.
- **Defaults:** count 1, package index 0, chance 100 ([ref-syntax]).
- **How the parser handles it:**
  - The value is split on `|`.
  - **More than 7 sections is an error** ("Too many sections. Expected at most 7").
  - Missing trailing sections are filled with `""` ([src-parser]).
  - `NONE` is matched case-insensitively. An empty string and `NONE` are treated the same ([clib-dist] `is_valid_entry`).

### 1.3 Type keys (left of `=`)

- **Valid keys** are `Form`, `Spell`, `Perk`, `Item`, `Shout`, `LevSpell`, `Package`, `Outfit`, `Keyword`, `Faction`, `SleepOutfit`, `Skin` ([src-lookupconfigs-h] `names`).
- **Key matching is case-sensitive.** It is an exact `std::find` against that list. `outfit = …` throws "Unsupported form type" ([src-lookupconfigs-h] `GetType`).
- **Prefixes:**
  - `Final` (7.2.0+): `FinalOutfit`. It is only honoured on outfits; on other types a warning is logged and the prefix is dropped ([src-lookupconfigs-cpp] `TryParse`, [src-lookupconfigs-h] `DefaultKeyComponentParser`).
  - `Death` (on-death distribution, 7.1.0+): `DeathItem`, `DeathOutfit`, `FinalDeathOutfit`, … ([src-death] `DeathKeyComponentParser`).
  - `Linked…` / `GlobalLinked…`: a separate grammar, see §1.10.
  - `ExclusiveGroup`: a separate grammar, see §4.
- **`Form` type inference** (`Form = X`) picks the type from the record. It **cannot infer `SleepOutfit` or `Skin`** ([ref-syntax]).
- ⚠️ **Inferred outfit lines sort after every explicit `Outfit =` line,** whatever their file and line position. Generic `Form` entries are looked up after all typed buckets and appended to the outfit list ([src-lookupforms] lines 34–75). **The app should always write `Outfit`, never `Form`.**

Distributable record types per key ([ref-syntax]):

| Key | Records |
|---|---|
| `Item` | ALCH, AMMO, ARMO, BOOK, INGR, KEYM, **LVLI**, MISC, SCRL, SLGM, WEAP |
| `Outfit` / `SleepOutfit` | OTFT |
| `Keyword` | KYWD. An unknown EditorID **creates a new keyword dynamically**. |
| `Package` | PACK, or FLST (packages only, otherwise likely crash) |
| `Skin` | ARMO |

### 1.4 FormOrEditorID

The forms are classified by `get_record_type` in this order ([clib-dist]):

1. **Contains `~`** → `0xID~Plugin.ext` (FormID plus plugin).
2. **Contains `.es`** → plugin name only. This is only meaningful in **Form filters** ("NPCs defined in this plugin") ([ref-formfilters]).
3. **Only hex** → raw FormID with no plugin. This is a load-order-dependent runtime ID: fragile, so **never generate it.**
4. **Anything else** → EditorID.

Sanitizer rewrites applied before parsing ([src-lookupconfigs-cpp] `sanitize`):

- ` - ` (space-hyphen-space) → `~`. This handles the legacy form `0x800 - Plugin.esp`.
- Whitespace around `|` and `,` is stripped.
- `00012345` → `0x12345`. Leading zeros after `0x` are stripped.
- **VR only:** `0x02xxxxxx` → `0xxxxxxx~Dawnguard.esm` and `0x04xxxxxx` → `…~Dragonborn.esm`.
- ⚠️ **SPID writes the sanitized lines back into your INI on disk** (`ini.SaveFile`) whenever a line changed ([src-lookupconfigs-cpp] lines ~150–158). **The app should emit lines that are already canonical** (no spaces around `|`/`,`, `0x` hex, `~` separator), so that SPID never rewrites the file. A rewrite would otherwise appear in MO2's overwrite folder.

**`Plugin.esp|0x800` is not a SPID syntax.** `|` is the section separator, so `Plugin.esp` would become the distributable form (a plugin, which is invalid) and `0x800` a string filter. Only `0x800~Plugin.esp` is valid ([clib-dist], [src-parser]).

**Light (ESL / ESL-flagged ESP) plugins:**

- With a plugin name, SPID calls `TESDataHandler::LookupForm(formID, modName)`, which takes the **plugin-local** ID ([src-formdata] `get_form_or_mod`).
- **Full plugins:** write the low 6 hex digits without the load-order byte (`0x12345~Mod.esp`).
- **Light plugins:** write the low 3 hex digits, range 0x800–0xFFF (`0x800~Mod.esl`).
- The reference points to the Nexus article "FormIDs and You" for this convention ([ref-distform]).
- ⚠️ Whether `LookupForm` also masks a full `0xFE00A800`-style ID could not be verified from SPID source, because it is in CommonLibSSE-NG. **Always strip the prefix.**
- MergeMapper is supported: merged-plugin FormIDs are remapped automatically ([src-formdata] `get_merged_IDs`).

**EditorIDs:**

- SPID resolves them with `TESForm::LookupByEditorID` ([src-formdata]).
- The reference says EditorIDs are the more stable choice, because they survive merging, ESL conversion and compaction ([ref-distform]).
- SPID logs whether powerofthree's Tweaks is loaded ([src-main] line 30). Tweaks is what makes EditorIDs available for many record types at runtime.
- Search snippets from a Step forum post and the SPID VR page say EditorID lookup "requires powerofthree's Tweaks" ([step-forum], [nexus-vr]). This was not verifiable on the main Nexus page (403). **Treat Tweaks as recommended or required whenever the app emits EditorIDs.**

### 1.5 String filters (section 2)

- **What they match** ([ref-stringfilters], [src-lookupnpc]):
  - NPC name.
  - NPC EditorID.
  - Template EditorIDs. For leveled NPCs: the original base and the template base.
  - NPC keywords, including SPID-distributed ones.
  - Race keywords.
- Exact matches are case-insensitive (`iequals`).

| Syntax | Meaning | Source |
|---|---|---|
| `A,B` | A **OR** B | [ref-filtering] |
| `A+B` | A **AND** B (all must match) | [ref-stringfilters] |
| `-A` | NOT A. All exclusions are ANDed: `A,B,-X` = (A OR B) AND NOT X. | [ref-stringfilters] |
| `*A` | Partial (substring, case-insensitive) match on name, EditorIDs and keywords. **Note:** `*Guard` also matches "Bodyguard". | [ref-stringfilters], [src-lookupnpc] `ContainsStringFilter` |

**Only one modifier is allowed per expression.** `-*Guard`, `-A+B` and `A-B` are invalid ([ref-stringfilters]).

In code, `+` is checked first. So in `-A+B` the term `-A` becomes a literal string that must match, and it silently never matches ([src-lookupconfigs-h] `StringFiltersComponentParser`).

### 1.6 Form filters (section 3)

- **Supported record types** ([ref-formfilters], [src-lookupnpc] `has_form`):
  - CSTY (combat style), CLAS (class), FACT (faction membership), RACE
  - OTFT: the NPC's **initial** default outfit from plugins
  - PERK
  - NPC_: the NPC itself or its reachable templates
  - ACHR: a specific reference (7.3+)
  - VTYP (voice type)
  - SPEL (known spell)
  - ARMO (skin)
  - LCTN: the *editor* location, not the current one
  - FLST: recursive
  - A plugin name, which matches NPCs defined in that plugin
- **Operators:** `,` OR, `+` AND, `-` NOT. **There is no `*` here.**
- **The OTFT filter is useful for the app.** `||BanditArmorHeavyOutfit` targets "NPCs whose plugin-defined outfit is X". SPID compares against the cached *initial* outfit, not the outfit it distributed ([src-outfit-h] `HasDefaultOutfit`).

### 1.7 Level filters (section 4)

From [ref-levelfilters] and [src-lookupconfigs-h] `LevelFiltersComponentParser`:

**Actor level**
- `min/max` is inclusive, e.g. `5/10`.
- `min` means at least min, e.g. `5`.
- `x/x` means exactly x.
- **Only one actor-level expression is kept.** In `5/10,7/12` only `7/12` survives.

**Skill level**
- Written `skillIndex(min/max)`, e.g. `14(50/100)`.
- Indices: 0 OneHanded, 1 TwoHanded, 2 Archery, 3 Block, 4 Smithing, 5 HeavyArmor, 6 LightArmor, 7 Pickpocket, 8 Lockpicking, 9 Sneak, 10 Alchemy, 11 Speech, 12 Alteration, 13 Conjuration, 14 Destruction, 15 Illusion, 16 Restoration, 17 Enchanting.
- The code accepts indices below 18.

**Skill weight**
- Same form with a `w` prefix: `w1(2/3)`.

**Discrepancies between the docs and the code:**
- ⚠️ The reference documents `min/` as a valid half-open range. The code splits `5/` into `["5",""]` and calls `stoul("")`, which throws. **The whole line is then rejected.** Use `5`, not `5/`.
- ⚠️ A source comment says a single-value skill such as `14(50)` is an "exact match". The code builds `Range(min)`, whose max is 255, so it actually means "at least 50". **Always emit an explicit `min/max`.**

**Lines with level filters become "leveled distribution" entries,** which are re-checked for PC-level-mult NPCs ([ref-levelfilters]). **Avoid level filters on randomized outfit groups.**

### 1.8 Traits (section 5)

- Traits are separated by `/` (AND), and each trait can be negated with `-` ([ref-traits], [src-lookupconfigs-h] `TraitsFilterComponentParser`).
- Unlike other sections, **mixing negated and plain traits is allowed**: `F/-U/L/-S`.

| Letter | Meaning | Negation | Notes |
|---|---|---|---|
| `M` / `F` | Male / Female | `-M` = F, `-F` = M | Same internal field. If both are given, the last one wins. |
| `U` | Unique | `-U` | `npc->IsUnique()` |
| `S` | Summonable | `-S` | `npc->IsSummonable()` |
| `C` | Child | `-C` | `IsChild()`, or the race EditorID contains "RaceChild" ([src-lookupnpc]) |
| `L` | Leveled (PC level mult) | `-L` | |
| `T` | Player teammate | `-T` | Teammate, or in PotentialFollowerFaction 0x5C84D ([src-lookupnpc]) |
| `D` | Dead (died or Starts Dead), **7.2+** | `-D` | [ref-head] changelog 09.06.25 |

- **Unknown tokens are silently ignored** (the `default: break;` in the parser). A typo such as `Fem` filters nothing.
- **There is no "Essential" or "Protected" trait.** See §4.

### 1.9 Count / package index (section 6) and chance (section 7)

**Count / package index**
- **Items:** `N` or a random range `min-max`, e.g. `10-20`. **Outfits ignore this section.**
- **Packages:** a 0-based insert index.
- **FLST package lists:** the list type, 0–4 ([ref-count]).

**Chance**
- A decimal value from 0 to 100. The default is 100.
- A trailing `!` (**7.3.0+**) makes the chance deterministic ([ref-chance], [src-lookupconfigs-h] `ChanceComponentParser`). See §3.
- Parsing uses `std::stod`, so leading-number parsing applies. ⚠️ `50 ; comment` would probably parse as 50, but this is undefined territory (see the comments paragraph below).

**Comments and inline `;`**
- SPID uses CSimpleIni (bundled in CLibUtil). **Only whole-line comments starting with `;` or `#` are recognized** ([clib-simpleini] `IsComment`, `FindEntry`).
- **An inline `; text` after a value is part of the value.** In the form field it becomes part of the EditorID and the line fails. If the comment contains a `|`, it shifts the sections.
- **Never emit inline comments.**

**Sections**
- **Only entries outside any `[Section]` are read** (`ini.GetSection("")`, [src-lookupconfigs-cpp] line 117).
- Lines placed under a `[Header]` are ignored silently.

**Duplicate keys**
- Fine: multi-key mode is enabled (`SetMultiKey()`).

### 1.10 Linked distribution (7.0.0+)

- **Grammar:** `[Global]Linked[Final][Death]Type = Form|ParentForms(required)|Count|Chance` ([src-linked] `LinkedKeyComponentParser` and `TryParse`).
- **Behavior:** the form is distributed only to NPCs that received one of the listed parent forms in the same pass.
- **Not needed for v1 of the app.**

### 1.11 File naming and load order

- **Discovery** ([clib-dist] `get_configs`, [src-lookupconfigs-cpp] line 94):
  - Non-recursive scan of `Data\` (the root only).
  - Extension must be exactly `.ini`.
  - The full path must contain `_DISTR`. The check is `rfind`, case-sensitive. It is not strictly a suffix, but the reference describes it as "a _DISTR suffix" ([ref-load]).
- ⚠️ **Order.** The reference says files are ordered "alphabetically from A to Z" ([ref-load]). The code runs `std::ranges::sort` on full path strings, which is **byte-wise and case-sensitive**: uppercase sorts before lowercase, and `_` (0x5F) sorts between them.
  - Example: `ZZ_DISTR.ini` sorts before `aa_DISTR.ini`.
  - **The app should use a consistent case for its prefix** and treat ordering as ASCII, or make it configurable.
- **Within a file** lines are read top to bottom. The relative order per type is kept across files and lines ([ref-load]).

### 1.12 Types the app needs

| Type | Semantics |
|---|---|
| `Outfit` | Default worn outfit. Per-actor and resolved by the Outfit Manager in 7.2+ (§2). |
| `SleepOutfit` | First matching line wins. Sets `npc->sleepOutfit` on the base NPC (no per-actor manager) ([src-distribute] lines ~117–125). |
| `DeathItem` | Item added on death. In 7.1+ this is the generic `Death`+`Item` key; any type can be prefixed `Death` ([src-death]; PR #45 "Allow distributing anything on death", [rel-710]). |
| `Item` | Added to the base NPC container. All matching lines apply, and counts accumulate. LVLI is resolved at the NPC level ([src-distribute-h] items `for_each_form`). |
| `Keyword` | All matching lines apply. Keywords are dependency-sorted so that a keyword can filter on another distributed keyword ([ref-order]). |

---

## 2. Outfit semantics (7.2.0 and later; current)

### 2.1 Resolution when several Outfit lines match one NPC

**Rule: first match wins within a distribution pass.**

- `for_first_form<RE::BGSOutfit>` walks the outfit list in order and **stops at the first line** where all three conditions hold ([src-distribute-h] lines ~100–117, [src-distribute] line 127–129, comment "terminate as soon as valid outfit is confirmed"):
  1. The NPC is not excluded by an ExclusiveGroup.
  2. The chance roll and all filters pass.
  3. The outfit is accepted.
- An outfit is **accepted** when `SetOutfit`/`CanEquipOutfit` succeeds:
  - **The NPC must have a non-null default outfit.**
  - Every ARMO in the outfit must have an ARMA valid for the actor's race ([src-outfit-cpp] `CanEquipOutfit`).
- **If acceptance fails, iteration continues to the next line.** The failed line's chance roll is simply spent.

**List order:**
1. All `Outfit =` lines, files in byte-sorted path order (A→Z), lines top to bottom within each file.
2. Then `Form =` lines whose type was inferred as an outfit ([src-lookupforms], [src-formdata] `EmplaceForm`, no sort since 7.2.0.rc14).

**Consequence:** a file that sorts earlier beats a later one. This is the **opposite of plugin load-order intuition** and the opposite of SPID 6.4–7.1 (§5).

**`Final` (key prefix `FinalOutfit`, since 7.2.0.rc8):**
- Within one pass it changes nothing, because the first line wins anyway.
- It matters **across passes and sessions**:
  - A pending replacement that is Final cannot be overwritten by later regular, linked or death distributions ([src-resolution] `ResolvePendingOutfit`, "Regular Distribution: … allowed to overwrite non-final outfits").
  - A **worn** Final replacement loaded from the save is **kept** when a new session's distribution picks a different outfit, or picks none ([src-resolution] `ResolveWornOutfit`, "Regular Alive Distribution: if (!W.isFinalOutfit)").
- **Final therefore means "locked into this save permanently for this actor"**, until the reference is reset or recycled ([src-equip] `ProcessResetReference` reverts it).

**Death outfits** (`DeathOutfit` / `FinalDeathOutfit`) have the highest priority. Once an actor is dead and its outfit was looted, it is not changed ([src-outfit-h] `SetDeathOutfit` doc comment, [src-resolution]).

### 2.2 Storage, persistence and re-rolls

| Aspect | Behavior (7.2+) | Source |
|---|---|---|
| Where | Per **actor reference** (ACHR FormID), not per base NPC. `npc->defaultOutfit` is **not** changed: SPID swaps it temporarily during inventory init and filtering. | [src-outfit-h] `OutfitReplacementMap`, [src-outfit-cpp] `ProcessFilterInventoryItems`, [src-saveload] V1 loader comment "we won't change it" |
| When rolled | Lazily, when the actor is processed (`ShouldBackgroundClone` hook), **once per game session per actor** (`processedActors`). Equipped on `Load3D`. | [src-outfit-cpp] `ProcessShouldBackgroundClone` ("we only support a single distribution per game session"), [src-equip] `ProcessLoad3D`, [ref-when] |
| Saved | Yes. Worn replacements (actor, outfit, isDeath, isFinal) are serialized to the **SKSE co-save** (record `'OTFT'`, version 3). | [src-saveload] `Save`/`SaveReplacement` |
| On load in a new game session | Saved replacements are loaded, then **re-rolled on first processing** in this session. A new non-Final pick overwrites the saved one. If nothing is picked and the actor is alive and not Final, SPID **reverts to the plugin default**. Final and death outfits persist. | [src-resolution], [src-outfit-cpp] `ProcessShouldBackgroundClone` (calls `SetOutfit(actor, nullptr …)` when nothing is pending) |
| Loading another save in the same session | That session's picks are re-applied ("Processed marker is session-bound… re-apply the same outfit on all loaded games"). | [src-outfit-h] `IsProcessed` doc, [src-saveload] `Revert` |
| Reproducibility | Non-deterministic per launch unless the chance uses `!` (7.3+) or the line is `Final`. | [ref-chance], §3 |
| Uninstall | The reference says SPID leaves no trace in plugins or saves ([ref-general]). ⚠️ That text predates the 7.2 outfit co-save. **Outfit replacements are in the co-save.** If an outfit's plugin disappears, the replacement is marked corrupted and reverted. | [src-outfit-h] `IsCorrupted`, [src-saveload] loaders |
| Papyrus `SetOutfit` by other mods | Setting a *different* outfit **suspends** SPID's replacement. Setting the initial outfit again **resumes** it. | [src-papyrus] `ProcessSetOutfitActor` |
| Empty outfit | Allowed. The log warns that the NPC "will appear naked". | [src-outfit-cpp] `ApplyOutfit` |
| Distributed items | Hidden from the inventory UI (not lootable as duplicates). | [src-outfit-h] `FilterInventoryItems` hooks, commit b0aa1f7 [commits] |

### 2.3 Default outfit and templates

- **NPCs with no default outfit (DOFT = NULL) can never receive a SPID outfit** ([src-outfit-cpp] `CanEquipOutfit`, `SetOutfit`).
- **"Keep original"** simply means no SPID line won. The engine's default outfit stays, or is restored if a previous session had replaced it.
- **Filters always evaluate the final, merged NPC** after templates are applied ([ref-templates]).
  - For leveled actors, string and form filters can also hit the *original* NPC, the nearest LVLN, and the picked template.
  - Deeper templates in the chain are unreachable ([ref-templates], [src-lookupnpc] `IDs` construction).
- **Use Inventory / Use Traits template flags:**
  - SPID's source has no explicit handling of these flags. It relies on the engine-resolved `actor->GetActorBase()`. So:
    - Gender, unique and other trait filters follow whatever the engine resolved under "Use Traits".
    - The default outfit SPID checks or replaces is the resolved base's outfit under "Use Inventory".
  - ⚠️ Not documented. Treat as **unclear**.
  - The `OTFT` form filter compares against `initialOutfits`, cached by NPC FormID at `TESNPC::InitItemImpl` ([src-papyrus] `ProcessInitItemImpl`). Whether this cache is populated for runtime-created leveled NPCs (`FF…` bases) was **not verified**.
  - **Recommendation:** prefer race, faction, class or keyword filters for leveled populations.

---

## 3. Chance evaluation and the "exactly one of N" formula

### 3.1 Facts

- **The chance is rolled first**, before string, form, level and trait filters ("Fail chance first to avoid running unnecessary checks") ([src-filters] `PassedFilters`).
  - The roll is independent of the filters, so evaluation order does not change probabilities.
  - It does matter for PC-level-mult bookkeeping: a failed roll on a leveled entry is remembered as "rejected" ([src-distribute-h] `passed_filters`).
- **Roll:** `rand ∈ [0,1)`. The line fails if `rand > chance/100`. A chance ≥ 100 is never rolled ([src-filters]).
- **Default (no `!`): a fresh RNG roll every time the NPC is processed.** Outfits are processed once per session, so that is once per game launch per actor ([ref-chance]).
- **Deterministic (`50!`, 7.3.0+):**
  - Seed = `hash(lineText)` combined with player-character ID and actor FormID.
  - It is stable per actor, per character, per exact line text. **Any edit to the line changes every roll** ([ref-chance], [src-lookupconfigs-cpp] `lineSeed`, [src-filters]).
  - Different lines get independent-looking streams because their text differs.
  - ⚠️ Two **byte-identical** values under different keys would share a seed. This is irrelevant here, because the form field differs.
  - `lineSeed` uses MSVC `std::hash`, so the app cannot predict outcomes. It can only reason about probabilities.
- **History:**
  - 6.6.x seeded every roll by actor FormID and distributed form ([hist-660] `szudzik_pair`).
  - 6.7.0 reverted to random ([commits] a54cc0e "revert deterministic RNG seed").
  - 7.3.0 re-added determinism as opt-in `!` ([commits] e7ff220).

### 3.2 Math for N outfit lines (first-wins)

Let the lines be ordered as SPID orders them (§2.1). For a given actor, define for line *i*:

- *e_i* ∈ {0,1}: all filters pass.
- *q_i* ∈ {0,1}: the outfit is equippable (the race check passes and DOFT is non-null).
- *c_i* = chance/100.

Then:

```
P(line i is applied) = c_i·e_i·q_i · ∏_{j<i} (1 − c_j·e_j·q_j)
P(no line applies → keep default) = ∏_{j=1..N} (1 − c_j·e_j·q_j)
```

The rolls are independent per line. With `!` they are pseudo-independent per line, fixed per actor and character.

### 3.3 "Exactly one of A 40% / B 35% / keep original 25%"

Assume first-wins (7.2+, and also 6.4–7.1 *within one file*; see §5). Then:

1. Put A and B **consecutively in the same file, in that order, with identical filter sections.**
2. Use sequential conditional chances. For targets *p_1, p_2, …, p_k* with Σ*p* ≤ 1:

```
c_k = p_k / (1 − Σ_{j<k} p_j)        (as a percentage: ×100)
```

- c_A = 0.40 / 1 = **40%**
- c_B = 0.35 / (1 − 0.40) = 0.58333… → **58.3333%**
- Check: P(A) = 0.40. P(B) = 0.60 × 0.583333 = 0.35. P(keep) = 0.60 × 0.416667 = 0.25.
- If the shares sum to 100% (no "keep"), the last line's chance is exactly 100.

```ini
; group "Bandit looks" — generated, do not reorder
Outfit = 0x000801~MyOutfits.esp|NONE|BanditFaction|NONE|-C|NONE|40
Outfit = 0x000802~MyOutfits.esp|NONE|BanditFaction|NONE|-C|NONE|58.3333
```

**Last-wins variant** (only for legacy builds that reverse order; see §5): iterate from the bottom instead.

- The line evaluated first is the *last* one written. It gets *p_n*; the one above it gets *p_{n−1}/(1−p_n)*, and so on.
- Equivalently, write the same lines in reverse order.
- Because legacy 6.4–7.1 reversed **files** but not lines within a file, the single-file layout above is correct for 6.4 → 7.3.3. Only 6.3.x reversed lines too.

**Caveats the app must surface:**

- **The q_i problem.** If A cannot be worn by the actor's race (for example a beast race without matching ARMA), A's slot falls through to B. The distribution then becomes P(B) = 0.583 for those actors.
  - **Fix:** constrain groups by race. Alternatively, accept the skew and warn about it.
- **Other mods' outfit lines.**
  - Any earlier-sorting `_DISTR` file whose line matches the actor wins first. Your "keep original 25%" only means "fall through to later files".
  - A later file can still dress the actor in that 25%.
  - **True exclusivity is impossible to guarantee from one file.** Choosing a file name that sorts first maximizes priority in 7.2+.
- **Generated LVLI/OTFT alternative.**
  - An OTFT may contain a leveled item list (LVLI) whose "chance none" and entries randomize individual pieces, per vanilla outfit behavior.
  - This needs a plugin, which is outside a pure INI app, and randomizes per piece rather than per outfit set.
  - The SPID-only sequential method above is the recommended approach.
- **Rolls are per game launch** unless `!` is used, so NPCs change looks between sessions. Offer three modes: per-launch (plain), stable per character (`!`, 7.3+), or locked into the save (`FinalOutfit`, 7.2+).
- **`Final` and `!` interact.** With `FinalOutfit` and *non-deterministic* chances, the first session's roll gets locked forever. If the first session picks nothing, there is no lock, and a later session can roll again.

---

## 4. Exclusions, gender, child, unique, summonable, essential

- **Exclusions:**
  - `-` in string and form filters, ANDed with everything else ([ref-stringfilters], [ref-formfilters]).
  - Example: exclude two named NPCs with `-Balgruuf,-Nazeem`.
  - Exclude by plugin with `-SomeMod.esp`. This is inferred from the parser, since a plugin name is a valid form-filter record ([clib-dist] `kMod`, [src-lookupnpc] `HasFormFilter`).
- **ExclusiveGroup** (7.0.0+):
  - Syntax: `ExclusiveGroup = Name|FormA,FormB,-FormC`.
  - Meaning: if an NPC already has one member of the group, other members are not distributed ([src-exclusive], [src-lookupnpc] `HasMutuallyExclusiveForm`).
  - For outfits, "has" means the *initial* default outfit.
  - **Not useful for random selection.** First-wins already guarantees a single outfit.
- **Gender:** `F` or `M`. `-F` ≡ `M` and `-M` ≡ `F` ([src-lookupconfigs-h] `case "M"_h: case "-F"_h:`).
- **Child:** `C` / `-C`. **Outfits for adults should always add `-C`**, because adult armor ARMA usually fails on child races anyway (q_i).
- **Unique:** `U` / `-U`. **Summonable:** `S` / `-S`. **Teammate:** `T` / `-T`. **Dead:** `D` / `-D`.
- **Combining traits:** `-U/F/-C` = non-unique AND female AND adult ([ref-traits]).
- **Essential / Protected: no trait exists** ([src-lookupconfigs-h] trait switch, [ref-traits]). Approximations:
  - `U` (essentials are mostly unique).
  - Excluding specific NPCs or factions.
  - A keyword written by another tool.
- **Dead NPCs:**
  - Regular distribution also runs on dead NPCs. **Use `-D` to restrict to the living** ([src-distribute] comment in `Distribute(NPCData&, bool)`).
  - Since 7.3.2, on-death distribution is disabled for summons ([commits] 25840af).

---

## 5. Version-dependent behavior

Legend: ✅ current (7.3.3) · 🆕 introduced in · ⚠️ removed or changed · ❓ unverified.

| # | Behavior | Versions | Source |
|---|---|---|---|
| 1 | **Outfit storage.** ≤7.1.3: SPID writes `npc->defaultOutfit` on the **base NPC**, guarded by a `SPID_Processed` keyword. 7.2.0+: per-actor Outfit Manager, co-save persistence, Papyrus suspend/resume, hidden items. | ⚠️ changed in 🆕7.2.0 (rc1–rc24, 2024-07 → 2025-10) | [hist-713] `Distribute.cpp` (`npc->defaultOutfit = a_outfit`), [commits] 04bcdfe "Massive rewrite for outfits", f7701ec, d7f7278 "transient Outfits distribution" |
| 2 | **Multi-file outfit order.** 6.0–6.2: per-form map order (❓). 6.3.x: whole list reversed (last line of last file first → effectively last-wins). 6.4.0–7.2.0.rc13: **files Z→A, lines top→bottom, first wins**. ✅ 7.2.0+: **files A→Z, lines top→bottom, first wins**. | ⚠️ changed at 6.4.0 and 7.2.0.rc14 | [hist-630] (`vec | std::views::reverse`), [hist-640], [hist-713] `FormData.h` stable_sort by path desc, [commits] f0f0299 "Removed reverting order of outfits and skins" (first tag 7.2.0.rc14) |
| 2a | ⚠️ **Doc conflict.** The reference's own changelog (17.04.24) says "The reverse ordering was removed in SPID 6.5.0". The code shows file-level reversal still present in 6.5.0–7.1.3 and removed only in 7.2.0.rc14. **Trust the code; make ordering configurable.** | — | [ref-head] vs [hist-650]/[hist-713] |
| 3 | `Final` outfit prefix (`FinalOutfit`, `FinalDeathOutfit`, `LinkedFinalOutfit`) | 🆕7.2.0 (first in rc8) | [commits] b6e2f4b |
| 4 | `SleepOutfit` type | Present since ≥6.0 ✅ (first-wins, base-NPC write) | [hist-600] `Distribute.cpp`, [src-distribute] |
| 5 | `DeathItem` | ≤7.0: a dedicated type (`kDeathItem`). 🆕7.1.0: generic `Death<Type>` (any type on death, incl. outfits); `DeathItem` still valid ✅ | [hist-600], [rel-710] PR #45 |
| 6 | Distribution timing. 6.8.0: "Distribute everything except item/outfits on data load". ✅ 7.2+: **lazy on actor load** (reference: "typically, on cell load"); outfits once per session per actor. | ⚠️ changed | [commits] 8349e70, [ref-when], [src-outfit-cpp] |
| 7 | Chance. ≤6.5: random. 6.6.x: deterministic by actor and form. 6.7.0+: random. 🆕7.3.0: opt-in deterministic `!`. | ⚠️ | [hist-660], [commits] a54cc0e, e7ff220 |
| 8 | Chance is rolled before filters | Since 6.3/6.4 ("Do rng check first before any filters", 2022-12) ✅ | [commits] 6ecc7a4, [src-filters] |
| 9 | `D` (Dead) trait | 🆕7.2 | [ref-head] changelog 09.06.25 |
| 10 | ACHR (actor reference) form filter | 🆕7.3 | [ref-head] changelog 29.04.26 |
| 11 | Linked distribution, ExclusiveGroup | 🆕7.0.0 | [commits] f54e8a5, 1e407a1 (first tag 7.0.0) |
| 12 | Keyword distribution with dependency sorting; dynamic keyword creation | ✅ (long-standing) | [ref-order], [ref-syntax] |
| 13 | **KID interop.** No runtime dependency: "Remove KID dependency, nothing was using it" (6.3 era). SPID string filters see NPC and race keywords, including SPID-distributed ones. KID distributes keywords to *items*, which SPID filters do not read. ❓ No NPC-level interop documented. | ⚠️ removed ~6.3 | [commits] 92702b0, [src-lookupnpc] |
| 14 | Skip outfit if race can't wear it | 🆕6.7.0 ✅ | [commits] a54cc0e, [src-outfit-cpp] `CanEquipOutfit` |
| 15 | Equip from main thread; summon outfit fixes; recycle-actor revert fix | 7.3.1–7.3.2 | [commits] 31e76d3, 6a3b20f, 621c203 |

**Runtime requirements:**

- **SSE/AE:** SKSE64 plus Address Library for SKSE Plugins ([src-readme] "User Requirements", [src-main] `UsesAddressLibrary()`).
- **Single DLL:** SPID is built with CommonLibSSE-NG (`CompatibleVersions({ RUNTIME_SSE_LATEST })` plus address-independent mode). One DLL covers SE 1.5.97 and AE 1.6.x ([src-cmake], [src-main]).
- **AE 1.6.1130+** has dedicated hook variants ([src-hooks] `FilterInventoryItems…AE1130`, `exact_versions{ RUNTIME_SSE_1_6_640 }`).
- **VR:**
  - A separate Nexus page, mods/59121, built from the same repo with `ENABLE_SKYRIM_VR`.
  - Needs VR Address Library ([src-readme]).
  - Has VR-specific Dawnguard/Dragonborn FormID rewriting ([src-lookupconfigs-cpp] `sanitize`).
  - Per search snippet, "powerofthree's Tweaks VR" is listed as required for EditorIDs ([nexus-vr]).
- ❓ **Minimum SKSE build numbers** are listed only on the Nexus page, which was unreachable. Treat as unverified.
- **Optional:** MergeMapper for merged plugins ([src-formdata]). powerofthree's Tweaks for EditorID lookups (§1.4).

---

## 6. EBNF and examples

### 6.1 EBNF (7.3.3, regular lines)

```ebnf
file          = { line , NL } ;
line          = blank | comment | section_hdr | entry ;          (* section_hdr: entries BELOW it are ignored *)
comment       = ( ";" | "#" ) , { any_char } ;                   (* whole-line only; no inline comments *)
entry         = ws , key , ws , "=" , ws , value , ws ;
key           = [ "Final" ] , [ "Death" ] , type
              | [ "Global" ] , "Linked" , [ "Final" ] , [ "Death" ] , type   (* linked grammar, see §1.10 *)
              | "ExclusiveGroup" ;                                           (* ExclusiveGroup = Name|formfilters *)
type          = "Form" | "Spell" | "Perk" | "Item" | "Shout" | "LevSpell" | "Package"
              | "Outfit" | "Keyword" | "Faction" | "SleepOutfit" | "Skin" ;   (* case-sensitive *)
value         = form , [ "|" , strings , [ "|" , forms , [ "|" , levels ,
                [ "|" , traits , [ "|" , count , [ "|" , chance ] ] ] ] ] ] ; (* max 7 sections *)
opt(x)        = "" | "NONE" | x ;                                (* NONE case-insensitive *)
form          = formid_plugin | editor_id ;                      (* raw hex allowed but load-order dependent *)
formid_plugin = hexid , "~" , plugin ;                           (* legacy: hexid " - " plugin *)
hexid         = [ "0x" ] , hexdigit , { hexdigit } ;             (* plugin-local ID; ESL: 0x800..0xFFF *)
plugin        = name , ( ".esp" | ".esm" | ".esl" ) ;
strings       = opt( str_expr , { "," , str_expr } ) ;
str_expr      = text | "-" , text | "*" , text | text , "+" , text , { "+" , text } ;
forms         = opt( frm_expr , { "," , frm_expr } ) ;
frm_expr      = fref | "-" , fref | fref , "+" , fref , { "+" , fref } ;
fref          = formid_plugin | editor_id | plugin ;
levels        = opt( lvl_expr , { "," , lvl_expr } ) ;           (* only the LAST actor-level expr kept *)
lvl_expr      = uint , [ "/" , uint ]                            (* "5/" is REJECTED in code *)
              | [ "w" ] , skill_idx , "(" , uint , [ "/" , uint ] , ")" ;    (* skill_idx 0..17 *)
traits        = opt( trait , { "/" , trait } ) ;
trait         = [ "-" ] , ( "M" | "F" | "U" | "S" | "C" | "L" | "T" | "D" ) ;
count         = opt( int , [ "-" , int ] ) ;                     (* items: count or range; packages: index *)
chance        = opt( decimal , [ "!" ] ) ;                       (* 0..100; "!" = deterministic, 7.3.0+ *)
ws            = { " " | "\t" } ;                                 (* spaces around | and , are stripped *)
```

### 6.2 Example lines

The plugin names below are placeholders. Example 2 uses vanilla EditorIDs.

| # | Line | Notes |
|---|---|---|
| 1 | `Outfit = 0x800~MyOutfits.esl\|NONE\|BanditFaction\|NONE\|-C\|NONE\|40` | FormID in an ESL, faction filter, adults, 40%. Canonical form. |
| 2 | `Outfit = ArmorElvenOutfit\|Whiterun Guard` | EditorID plus an exact name match (spaces allowed inside a field). Remaining sections are defaulted. |
| 3 | `Outfit = 0x12345~My Outfits.esp\|*Guard,-Captain\|NONE\|NONE\|M/-U` | Partial name match, a name exclusion, male non-unique. The plugin name contains a space; that is fine because only spaces around `\|`/`,` are stripped. |
| 4 | `FinalOutfit = MyNobleOutfit\|\|NordRace+JobJarlFaction\|\|F` | `Final`, AND of race and faction, empty sections instead of NONE. |
| 5 | `Outfit = 0x801~MyOutfits.esp\|\|\|\|\|\|58.3333` | 6 pipes = 7 sections. This is OK. |
| 6 | `Outfit = 0x801~MyOutfits.esp\|\|\|\|\|\|\|50` | **Invalid:** 7 pipes = 8 sections, "Too many sections". |
| 7 | `Outfit = 0x801~MyOutfits.esp\|NONE\|NONE\|NONE\|NONE\|NONE\|50!` | Deterministic 50% (7.3+). |
| 8 | `Outfit = MyOutfit \| ActorTypeNPC , -ActorTypeCreature \| NONE` | Spaces around separators are stripped. ⚠️ SPID will rewrite this line in the file. |
| 9 | `Outfit = MyOutfit ; bandit look` | **Broken:** the EditorID becomes `MyOutfit ; bandit look`. Inline comments are not supported. |
| 10 | `; Outfit = MyOutfit\|\|BanditFaction` | Whole-line comment. Ignored. |
| 11 | `# also a comment` | Whole-line comment. Ignored. |
| 12 | `SleepOutfit = 0x900~MyOutfits.esp\|\|TownWhiterunFaction\|\|-C` | Sleep outfit. Must be explicit, because it cannot be inferred. |
| 13 | `DeathItem = 0xABC~MyLoot.esp\|\|BanditFaction\|\|\|1-3\|25` | Death item, random count 1–3, 25%. |
| 14 | `Item = LItemBanditBossShield\|\|BanditFaction\|10/30\|-C\|1` | LVLI, level 10–30. |
| 15 | `Keyword = MyApp_Group_Bandits\|\|BanditFaction,ForswornFaction` | Creates and distributes a custom keyword. The keyword can then be used as a string filter: `Outfit = X\|MyApp_Group_Bandits`. |
| 16 | `Outfit = 0x802~MyOutfits.esp\|\|-NordRace,-ImperialRace,MyMod.esp\|\|-C` | Exclusions are ANDed; the plugin-name filter matches NPCs from MyMod.esp. |
| 17 | `Outfit = 0x803~MyOutfits.esp\|\|\|14(50/100),5\|F` | Destruction 50–100 AND level ≥5, female. |
| 18 | `Outfit = 0x803~MyOutfits.esp\|\|\|5/` | **Rejected by code** (`stoul("")`) despite the docs. Write `5`. |
| 19 | `Form = MyOutfit\|\|BanditFaction` | Inferred as an Outfit, but **sorted after all `Outfit =` lines**. Avoid. |
| 20 | `outfit = MyOutfit` | **Invalid:** keys are case-sensitive. |
| 21 | `Outfit = MyOutfits.esp\|0x800` | **Invalid:** `Plugin\|ID` is not a SPID form syntax. |
| 22 | `Outfit = 0x800 - MyOutfits.esl\|\|BanditFaction` | Legacy hyphen syntax, sanitized to `~`. SPID rewrites the file. |
| 23 | `Outfit = 0x0000801~MyOutfits.esp\|\|0x00013746~Skyrim.esm` | Mixed: FormID form filter (NordRace) with leading zeros. These are sanitized to `0x801` / `0x13746`. Prefer canonical. |
| 24 | `ExclusiveGroup = Weapons\|IronSword,SteelSword` | Exclusive group (not needed for outfits). |

All table pipes above are escaped (`\|`) only for Markdown. In the INI they are plain `|`.

---

## 7. Disagreements and open points (make these configurable)

1. **Cross-file outfit precedence.**
   - 7.2+ code: earliest byte-sorted file wins.
   - 6.4–7.1 code: latest file wins.
   - The reference says reversal ended in 6.5.0, which contradicts the code.
   - **Setting:** "target SPID version" or "precedence: first-file-wins / last-file-wins". Default to 7.2+.
2. **File sort order.** The docs say "alphabetical A–Z"; the code is case-sensitive ASCII. **Setting:** sort mode for previews. Default to ASCII.
3. **`min/` level syntax.** The docs say it is valid; the code rejects it. **The app should never emit it.**
4. **Single-value skill `idx(n)`.** A code comment says "exact"; the code behaves as "≥ n". **Emit explicit ranges.**
5. **"SPID leaves no trace in saves."** True for non-outfit types. False for 7.2+ outfits, which live in the co-save.
6. **EditorID support needs powerofthree's Tweaks.** This is from search snippets only. **Setting:** "prefer FormID~Plugin vs EditorID". Default to FormID~Plugin for app-generated outfits.
7. **Minimum SKSE and AE build numbers** are unverified (Nexus 403).
8. **Template flag ("Use Inventory") interaction** is not documented. Test in game before relying on DOFT-based filters on leveled NPCs.

## Implications for the app

- **Target SPID ≥ 7.2.0** (current 7.3.3). Gate `!` on ≥ 7.3.0 and `FinalOutfit` on ≥ 7.2.0 behind a "SPID version" setting. Warn that 6.x/7.1 resolve cross-file conflicts in reverse.
- **Emit canonical lines** so that SPID never rewrites the file:
  - Explicit `Outfit`/`SleepOutfit`/`DeathItem` keys (case-exact).
  - `0xLOCALID~Plugin.ext` with the load-order byte stripped (3 hex digits for ESL, 6 for full plugins).
  - No spaces around `|`/`,`, `NONE` for empty sections.
  - At most 7 sections, no inline comments, and no `[Section]` headers above entries.
- **Implement "pick one of N with remainder = keep original"** as consecutive lines in one file, with identical filters and conditional chances `c_k = p_k/(1−Σ_{j<k}p_j)`. Round to 4 decimals and show the resulting effective percentages back to the user.
- **Default every outfit group to `-C`** and suggest race constraints. Explain that race-incompatible outfits fall through to the next line and skew the odds.
- **Offer three persistence modes:**
  - "re-roll each launch" (plain chance)
  - "stable per character" (`!`)
  - "lock into save" (`FinalOutfit`)
  
  Explain that any change to a line re-rolls deterministic results.
- **Name output files** with a stable, consistently cased prefix that sorts early in ASCII, e.g. `AAA_MyApp_<Group>_DISTR.ini`, if the user wants priority. Show a conflict preview that simulates SPID's order across the user's other `_DISTR` files.
- **Flag NPCs or filters that cannot work:** NPCs without a default outfit, empty outfits (naked), level filters on randomized groups, and unknown trait letters.
- **Parsing other mods' INIs:** do it with the same rules (case-sensitive keys, whole-line comments, global section only, `~`/` - ` FormIDs) so that the conflict simulation matches SPID.

---

[releases]: https://github.com/powerof3/Spell-Perk-Item-Distributor/releases
[rel-710]: https://github.com/powerof3/Spell-Perk-Item-Distributor/releases/tag/7.1.0
[commits]: https://github.com/powerof3/Spell-Perk-Item-Distributor/commits/main
[step-forum]: https://stepmodifications.org/forum/topic/15591-spell-perk-item-distributor-by-powerofthree/
[nexus-vr]: https://www.nexusmods.com/skyrimspecialedition/mods/59121
[ref-head]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/resources/SPID%20Complete%20Reference.txt#L1-L21
[ref-general]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/resources/SPID%20Complete%20Reference.txt#L62-L64
[ref-load]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/resources/SPID%20Complete%20Reference.txt#L67-L74
[ref-when]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/resources/SPID%20Complete%20Reference.txt#L77-L80
[ref-order]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/resources/SPID%20Complete%20Reference.txt#L83-L105
[ref-syntax]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/resources/SPID%20Complete%20Reference.txt#L108-L164
[ref-distform]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/resources/SPID%20Complete%20Reference.txt#L167-L179
[ref-filtering]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/resources/SPID%20Complete%20Reference.txt#L181-L202
[ref-stringfilters]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/resources/SPID%20Complete%20Reference.txt#L204-L267
[ref-formfilters]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/resources/SPID%20Complete%20Reference.txt#L270-L342
[ref-levelfilters]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/resources/SPID%20Complete%20Reference.txt#L344-L410
[ref-traits]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/resources/SPID%20Complete%20Reference.txt#L413-L462
[ref-templates]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/resources/SPID%20Complete%20Reference.txt#L465-L497
[ref-count]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/resources/SPID%20Complete%20Reference.txt#L499-L555
[ref-chance]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/resources/SPID%20Complete%20Reference.txt#L557-L595
[src-readme]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/README.md
[src-cmake]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/SPID/CMakeLists.txt
[src-main]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/SPID/src/main.cpp
[src-parser]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/SPID/src/Parser.h
[src-lookupconfigs-h]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/SPID/src/LookupConfigs.h
[src-lookupconfigs-cpp]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/SPID/src/LookupConfigs.cpp
[src-lookupforms]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/SPID/src/LookupForms.cpp
[src-formdata]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/SPID/src/FormData.h
[src-filters]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/SPID/src/LookupFilters.cpp#L196-L230
[src-lookupnpc]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/SPID/src/LookupNPC.cpp
[src-distribute]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/SPID/src/Distribute.cpp
[src-distribute-h]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/SPID/src/Distribute.h
[src-death]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/SPID/src/DeathDistribution.cpp
[src-linked]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/SPID/src/LinkedDistribution.cpp
[src-exclusive]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/SPID/src/ExclusiveGroups.cpp
[src-outfit-h]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/SPID/src/Outfits/OutfitManager.h
[src-outfit-cpp]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/SPID/src/Outfits/OutfitManager.cpp
[src-resolution]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/SPID/src/Outfits/OutfitManager%2BResolution.cpp
[src-saveload]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/SPID/src/Outfits/OutfitsManager%2BSaveLoad.cpp
[src-equip]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/SPID/src/Outfits/OutfitManager%2BEquip.cpp
[src-papyrus]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/SPID/src/Outfits/OutfitManager%2BPapyrus.cpp
[src-hooks]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/105725c1318c7740b406c34ae7225e3973a7398e/SPID/src/Outfits/OutfitManager%2BHooks.cpp
[hist-600]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/v6.0.0/SPID/src/Distribute.cpp
[hist-630]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/v6.3.0/SPID/include/Distribute.h
[hist-640]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/v6.4.0/SPID/include/FormData.h
[hist-650]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/v6.5.0/SPID/include/FormData.h
[hist-660]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/v6.6.0/SPID/src/LookupFilters.cpp
[hist-713]: https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/7.1.3/SPID/include/FormData.h
[clib-dist]: https://github.com/powerof3/CLibUtil/blob/5f845f38089c7ee92f01c000de420570b8cfee0c/include/CLIBUtil/distribution.hpp
[clib-simpleini]: https://github.com/powerof3/CLibUtil/blob/5f845f38089c7ee92f01c000de420570b8cfee0c/include/CLIBUtil/detail/SimpleIni.h
