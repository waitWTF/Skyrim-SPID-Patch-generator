# How assignments become SPID lines

This is the method the app uses to turn "who gets what, and how often" into `_DISTR.ini` lines (PLAN §4). It is implemented in `src/Core/Spid/` and covered by `tests/Core.Tests/Spid/`. Facts about SPID come from [`docs/research/01-spid.md`](research/01-spid.md), cited as "01 §x".

## 1. What SPID does with outfit lines

SPID 7.2 and later builds one ordered list of outfit lines (01 §2.1):

1. Every `Outfit =` line, file by file, lines top to bottom within a file.
   - Files are sorted by full path, **byte-wise and case-sensitive**: `B_DISTR.ini` comes before `a_DISTR.ini`, and `_` sorts between upper and lower case (01 §1.11).
2. After those, `Form =` lines whose record turns out to be an outfit. This is why the app always writes `Outfit`.

For each actor SPID walks the list and **stops at the first line** where all three of these hold:

- the chance roll passes,
- all filters fit,
- the actor can wear the outfit. That means the NPC has a default outfit, and every piece has an ArmorAddon for its race.

If no line applies, the actor keeps its original outfit.

- The chance is rolled before the filters. The roll is independent, so the order of the checks does not change any probability (01 §3.1).
- A plain chance is re-rolled once per game launch per actor.
- `40!` (SPID 7.3+) makes the roll stable per actor and character.
- `FinalOutfit` (SPID 7.2+) locks the result into the save (01 §2.1–2.2).

## 2. Probability of each outfit

For line *i* in SPID order and one actor:

- *c_i* = chance / 100
- *e_i* ∈ {0, 1}: the filters fit
- *q_i* ∈ {0, 1}: the actor can wear the outfit

```
P(line i applies)      = c_i·e_i·q_i · ∏_{j<i} (1 − c_j·e_j·q_j)
P(keeps original)      = ∏_{j} (1 − c_j·e_j·q_j)
```

(01 §3.2.) `SpidSimulator` computes exactly this for every actor. `SpidActorResult` reports:

- per line: the conditional chance *c_i*, the probability that SPID gets that far, and the probability that the line wins.
- per outcome: the outfit, or "keeps original", with its probability.

**Keyword lines** (01 §1.12):

- 100 % keyword lines are applied first, repeated until nothing changes, so chains of keywords work.
- Random keyword lines are enumerated exactly when a later filter refers to them. Up to 10 such rolls are enumerated (`SpidOptions.MaxEnumeratedKeywordRolls`). Beyond that the result is marked approximate.

**Item lines** don't compete with each other. Each matching item line applies with probability *c_i·e_i*.

## 3. "Pick one at random": conditional chances

Suppose the user wants these shares for one target group:

- outfits *p_1 … p_n*, with Σp ≤ 100 %
- the rest (keep = 100 − Σp) keeps the original outfit

The app writes *n* consecutive lines in **one file**, in that order, with **identical filter sections**. Line *k* gets this chance:

```
c_k = p_k / (1 − Σ_{j<k} p_j)          (percentages: c_k = 100 · p_k / (100 − Σ_{j<k} p_j))
```

`ChanceMath.ConditionalChances` (or `ChanceMath.Plan`) does this:

- It rounds every chance to **4 decimals**.
- It drops zero shares.
- It writes the last chance as exactly **100** when keep = 0.
- It rejects totals above 100.

The rounded chances are then turned back into the real shares, which are shown to the user:

```
effective_k = c_k · ∏_{j<k} (1 − c_j)         keep = ∏ (1 − c_j)
```

This inverse is `ChanceMath.EffectiveShares` and `ChanceMath.KeepOriginal`.

### Worked example: A 40 % / B 35 % / keep 25 %

| Line | Calculation | Written chance | Effective share |
|---|---|---|---|
| A | 40 / 100 | **40** | 40 % |
| B | 35 / (100 − 40) = 0.583333… | **58.3333** | 0.60 × 0.583333 = 34.99998 % |
| (keep) | | | 0.60 × 0.416667 = 25.00002 % |

```ini
; group "Bandit looks" - generated, do not reorder
Outfit = 0x801~MyOutfits.esp|NONE|BanditFaction|NONE|-C|NONE|40
Outfit = 0x802~MyOutfits.esp|NONE|BanditFaction|NONE|-C|NONE|58.3333
```

- Rounding to 4 decimals keeps every effective share within 0.01 % of its target. A property test checks this on 5 000 random share sets.
- A seeded 100 000-actor Monte-Carlo run confirms the simulator's analytic numbers.

### Stability modes (PLAN §4.2, D4)

| Mode | How it is written | Needs |
|---|---|---|
| Stays the same per character (default) | chance with `!`, e.g. `58.3333!` | SPID 7.3 |
| Re-rolls each game launch | plain chance | any |
| Locked into the save | `FinalOutfit =` | SPID 7.2 |

Any edit to a `!` line changes every roll for that line (01 §3.1).

## 4. "Always gets" and extras

- **Always gets:** one `Outfit` line at 100 %, placed *after* the group's random lines, so it catches whatever those lines leave.
- **Extras, each on its own chance:** independent `Item` lines. `ChanceMath.Independent` gives the odds shown in the UI:
  - "all" = ∏c
  - "at least one" = 1 − ∏(1 − c)
  - "exactly k", from the Poisson-binomial distribution
  - For two extras at 30 %, about 9 in 100 NPCs get both and 51 in 100 get at least one.

## 5. Canonical lines (so SPID never rewrites the file)

SPID rewrites a line inside the user's INI whenever its sanitizer changes it (01 §1.4). That would make the file show up in MO2's overwrite folder. `SpidWriter` therefore emits:

- explicit, case-exact keys: `Outfit`, `FinalOutfit`, `SleepOutfit`, `DeathItem`, `Item`, `Keyword`…
- `0xLOCALID~Plugin.ext`:
  - The load-order byte is removed: `0xFE001ABC` becomes `0xABC`, the low 3 hex digits for light plugins. Full plugins keep the low 6 digits.
  - There are **no leading zeros**, because SPID strips them and rewrites the line: `0x801`, not `0x000801`.
- no spaces around `|` or `,`
- `NONE` for empty sections in the middle; trailing default sections are left out (`Outfit = A|NONE|BanditFaction`)
- the chance left out when it is 100 and not stable
- traits in a fixed order (`M`/`F`, `U`, `S`, `C`, `L`, `T`, `D`)
- comments only on their own line (`; …`). SPID has no inline comments; an inline `;` becomes part of the value (01 §1.9).
- no `[Section]` headers. Lines below a header are ignored (01 §1.9).

Round trip: `SpidParser.ParseLine(SpidWriter.Write(e)).Entry == e`. This is tested on the 01 §6.2 corpus and on 2 000 random entries.

## 6. Version notes (01 §5)

| Behaviour | 6.4 – 7.1 (`SpidVersion.V6`) | 7.2 (`V7_2`) | 7.3 (`V7_3`, default) |
|---|---|---|---|
| Which file's outfit line wins | **last** file (files checked Z→A) | first file (A→Z) | first file (A→Z) |
| `FinalOutfit` | rejected (line skipped) | ✓ | ✓ |
| `!` stable chance | ignored (re-rolls) | ignored | ✓ |
| `D` (dead) trait | ignored | ✓ | ✓ |
| Outfit storage | base NPC | per actor, co-save | per actor, co-save |

- Within a single file every version from 6.4 on is first-wins. The single-file group layout in §3 therefore works on all of them.
- Only the order *between* files flips. `SpidOptions.For(version)` picks the order, and `CrossFileOrder` overrides it.

### Cross-mod order: how our rules win over other mods

Which mod dresses an NPC is decided by file names alone (§1). `Build.WinsOverOtherMods` (on by default for new builds) picks names that put the build's file where SPID checks it first:

| SPID file order | Option on | Option off |
|---|---|---|
| A→Z (7.2+, first file wins) | `!SSPG_<prio>_<Slug>_DISTR.ini` | `SSPG_<prio>_<Slug>_DISTR.ini` |
| Z→A (6.4 – 7.1, last file wins) | `~SSPG_<prio>_<Slug>_DISTR.ini` | `SSPG_<prio>_<Slug>_DISTR.ini` |

- `!` is 0x21, below digits (0x30), `_` (0x5F) and both letter cases. So `!SSPG_…` sorts before `AAA_…`, `000_…`, `_…`, `#…`, `$…` and lowercase names, byte-wise or ignoring case. Only another name that starts with `!` (or a control character) can come earlier. `CrossModOrderTests` checks this with `SpidSimulator.OrderPaths`.
- `~` is 0x7E, above every letter, so `~SSPG_…` is checked first when SPID reads files Z→A. The strategy follows `SpidTarget.ToOptions().CrossFileOrder`, so an explicit `CrossFileOrder` override wins over the version.
- Between our own builds the priority digits still decide. Under A→Z the lower number is checked first; under Z→A the higher number is.
- With the option off, any mod whose name sorts earlier wins first, and the build's "keep their own clothes" share is really "whatever later files give".
- **Names freeze on the first save** (slug, priority, lead character). If the option or the SPID version changes after a save, the next save renames the files: the plan shows the old files as *Removed* and the new ones as *Added* (`GenerationPlan.RenamedFrom`). The old INI's own lines move into the new file, and the backup comes first, as always. If the build has a plugin, it is renamed too. The user turns on the new plugin, and outfits a save already locked in from the old plugin may be lost.
- Builds saved before the option existed read it as *off*, so their names never change by themselves.
- Demo: with the option on, the bandit archers get Scrap Plate 40 % and Patched Leathers 35 % from our lines, even next to the demo's `DemoBanditArmors_DISTR.ini`. The other 25 % fall through to that file's lines.

## 7. Caveats the app must show

- **Race fall-through.** If the actor can't wear A, A's share passes to B. With A 40 / B 35, a Khajiit who can't wear A gets B 58.33 % and keeps the original 41.67 % (tested).
  - Fix: split the assignment by race coverage before compiling (PLAN §7).
- **Other mods' lines.**
  - Any earlier-sorting `_DISTR` file whose line fits the actor wins first, unless the build wins over other mods (§6).
  - "Keep original 25 %" really means "falls through to later files".
  - The optimizer reports such overlaps.
- **No default outfit.** Such NPCs never get a SPID outfit (01 §2.3).
- **Level filters on random groups** are re-checked for NPCs whose level follows the player. Avoid them (01 §1.7). The optimizer flags them.
- **Children.** Adult outfit groups get `-C` by default (01 §4).
- **Essential NPCs.** There is no essential trait. Exclude them by name (01 §4).

## 8. Points SPID's docs and code disagree on (all configurable in `SpidOptions`)

| Point | Default (the code's behaviour) | Option |
|---|---|---|
| File order across files (01 §7.1) | 7.2+: A→Z | `CrossFileOrder` |
| "Alphabetical" vs byte order (01 §7.2) | byte-wise, case-sensitive | `PathOrder` |
| `5/` half-open level (01 §7.3) | line rejected | `AcceptHalfOpenLevelRange` |
| `14(50)` single skill value (01 §7.4) | "at least 50" | `SingleSkillValueIsExact` |
| `-A+B` (01 §1.5) | `-A` read literally, never matches | `ModifiersInsidePlusAreLiteral` |
| How `,`, `+` and `*` combine in 7.x | documented expression meaning: `A+B,C` = (A∧B) ∨ C | `FilterCombination = LegacyBuckets` for the old "all `+` atoms AND any plain AND any wildcard" model |
| Filter form missing from the load order | whole line skipped | `UnresolvedFilter` |
