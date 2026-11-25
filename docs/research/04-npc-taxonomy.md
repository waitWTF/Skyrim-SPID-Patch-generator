# 04 — NPC Taxonomy: categories, vanilla signals, and classifying modded NPCs

Research for the SPID patch generator: a human-readable category tree for every NPC (vanilla, DLC, CC/AE and modded), the record-level signals that identify each category, how SPID configs target these groups today, and a scoring algorithm with user overrides for modded NPCs.

Read-only research, November 2026. FormIDs are written with Skyrim.esm's load-order prefix `00` (for example `0001BCC0`). For DLC and CC records the plugin name comes first, followed by the local ID (`Dawnguard.esm|014217`). Anything marked **(verify)** was not confirmed in a primary dump and must be checked in xEdit before it ships.

---

## 0. Sources and how the IDs were verified

| Source | What it gave | URL |
|---|---|---|
| UESP faction lists A–Z (raw wikitext, 1,305 `edid`/`formid` pairs parsed) | Every vanilla/DLC faction EditorID and FormID used below | https://en.uesp.net/wiki/Skyrim:Factions_J (and `_A` … `_Z`) |
| UESP Classes table | Class EditorIDs and FormIDs, display names | https://en.uesp.net/wiki/Skyrim:Classes |
| UESP NPC_ record format | ACBS flags (Unique, Essential, Protected, Summonable, CharGen preset) and template "Use …" flags, plus the TPLT/CNAM/ZNAM/DOFT/VTCK subrecords | https://en.uesp.net/wiki/Skyrim_Mod:Mod_File_Format/NPC_ |
| Mutagen.Bethesda.FormKeys (SkyrimSE, generated from the masters) | EditorID→FormID for Race, VoiceType, Keyword, CombatStyle, Outfit, LeveledNpc, Npc, Package in Skyrim/Dawnguard/Dragonborn/HearthFires | https://github.com/Mutagen-Modding/Mutagen.Bethesda.FormKeys/tree/release/Mutagen.Bethesda.FormKeys.SkyrimSE |
| FiftyTifty xEdit dump "LvlNPC FormIDs" | `Lvl*` templated NPC_ records (LvlBanditMissile and others) | https://github.com/FiftyTifty/xEdit-Scripts/blob/master/TES5Edit%20Scripts/FyTy/LvlNPC%20FormIDs.txt |
| DSilHand combat-style notes | Real chain `LvlBanditMissile → LCharBanditMissile → SubCharBandit06Missile → EncBandit06MissileWoodElfM` and its combat style | https://github.com/AndersonPaschoalon/Skyrim-DSilHand/blob/master/Docs/DSilHand/Objects/CombatStyle.md |
| SPID source (`LookupNPC.cpp`, `LookupFilters.cpp`) | Exactly what SPID matches (template EditorIDs, race keywords, child detection, form-filter types) | https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/master/SPID/src/LookupNPC.cpp |
| SPID reference article (Nexus; Cloudflare blocked automated fetch, so semantics were taken from the source above) | Syntax reference | https://www.nexusmods.com/skyrimspecialedition/articles/6617 |
| UESP NPC pages | Lemkil, Lydia, Hulda, Viriya, Whiterun Guard, Bandit, Children, Saints & Seducers, Fishing | https://en.uesp.net/wiki/Skyrim:Lemkil etc. |
| Real `_DISTR.ini` files on GitHub | Section 2 examples | Linked per example |

---

## 1. Proposed category tree (2 levels, 92 leaves)

### 1.1 Design principles

- **One primary category per NPC.** The primary category drives the tree. SPID lines are built from it.
- **Overlay tags are not exclusive.** These are shown as filter chips and as "virtual folders": Hold (Whiterun…), Race, Gender, Civil-war alignment (Imperial/Stormcloak), **Follower**, **Spouse candidate**, **Unique**, **Essential/Protected**, Plugin, DLC/CC. This is how "Lydia is a Housecarl *and* a Follower *and* a Spouse candidate *and* Unique" works without double counting. The "Followers" and "Unique NPCs" folders the user asked for are virtual folders over these tags. A user can also make one of them primary.
- **Leaf = what a novice would call them.** EditorID jargon never appears in the tree, only in the details pane.

### 1.2 Tree

Signal column legend: **F** = faction, **C** = class, **L** = leveled-list ancestry (LVLN / `Lvl*` template), **O** = default outfit (DOFT), **V** = voice type, **R** = race, **K** = keyword, **CS** = combat style, **E** = EditorID pattern, **P** = AI package pattern, **Fl** = ACBS flags.

#### A. Townsfolk (15)

| Leaf | Strong signals | Supporting signals |
|---|---|---|
| A1 Farmers | F `JobFarmerFaction` 00051591; C `Farmer` 0001326C | F `FavorJobsGatherWheatFaction` 000A8006; F `*FarmFaction` (e.g. `RoriksteadLemkilsFarmFaction` 0009E135, `TownSnowShodFarmFaction` 0002A450, `PelagiaFarmFaction` 0010DE9C); O `FarmClothesOutfit01` 0001DC10, `FarmClothesOutfit02` 0002D75E, `FarmClothesOutfit03*`, `FarmClothesOutfit04` 0009D5DF, `FarmClothesRandom` 0009D4B5; P `*FarmWork*` (e.g. `ChillfurrowFarmWork8x12`); K `JobFarmer` 0001D9E5 (rarely on NPCs) |
| A2 Hunters | F `HunterFaction` 0004E509 | L `LCharHunter` 00073FC2; O `HunterClothesRND` 00073FC7, `HunterOutfit01`–`04` 00106988–0010698B; F `WEServicesHunterFaction` 000AC9C2; K `JobHunter` 0001E6FA |
| A3 Miners | F `JobMinerFaction` 00051597; C `Miner` 0001326D | F `FavorJobsMineOreFaction` 000A8005; F `*MinersFaction` / `*MinersBarracksFaction` (e.g. `DawnstarQuicksilverMinerFaction` 000877AE, `KarthwastenMinersBarracksFaction` 0006565F, `Dragonborn.esm|039D11 DLC2RavenRockMinersFaction`); O `MinerClothesOutfit01` 0009CCA1, `02` 0009595B, `03` 0010698F; P `*MineWork*` |
| A4 Lumberjacks & Millworkers | F `JobLumberjackFaction` 00051595; C `Lumberjack` 0001326E | F `FavorJobsChopWoodFaction` 000BF210 (**weak**: many non-lumberjacks such as Hulda are in it); F `Town*MillFaction` (e.g. `TownHalfMoonMillFaction` 00029DB2); P `*ChopWood*` |
| A5 Fishers | F `FishermanFaction` 00073FC3; F `RiftenFisheryFaction` 00016C30 | CC Fishing (`ccBGSSSE001-Fish.esm`) NPCs Viriya / Swims-In-Deep-Water; P `*Fishery*`, `*Fishmonger*` |
| A6 Merchants & Shopkeepers | F `JobMerchantFaction` 00051596; F `JobStreetVendorFaction` 0007F6BE | C `VendorFood` 00013256, `VendorPawnbroker` 0001325B; F `Services*` vendor factions (any faction with the vendor flag, read from FACT VENC/VEND data); F `CaravanMerchant` 00072FE8; O `MerchantClothesOutfit01` 00045C34, `02` 00095921 |
| A7 Smiths & Craftspeople | F `JobBlacksmithFaction` 0005091D, `JobFletcherFaction` 00051592, `JobTailorFaction` 000806A8, `JobJewelerFaction` 000806A9 | C `VendorBlacksmith` 00013257, `VendorFletcher` 00013259, `VendorTailor` 00013270; O `BlacksmithOutfit02` 000958AB |
| A8 Alchemists & Healers | F `JobApothecaryFaction` 0005091C | C `VendorApothecary` 00013258; F `JobSpellFaction` 00050921 (spell vendors), C `VendorSpells` 0001325A |
| A9 Innkeepers & Tavern Staff | F `JobInnkeeperFaction` 0005091B; F `JobInnServer` 000DEE93 | F `Services*Inn*` (e.g. `ServicesRiverwoodSleepingGiantInn` 000914F1), F `*InnFaction` (e.g. `RiverwoodSleepingGiantInnFaction` 00035D44); F `JobRentRoomFaction` 0009CC97; O `BarkeepClothes01` 0005FB81, `BarkeepClothes02` 000958AA. Note: Hulda (Bannered Mare) has **no** JobInnkeeperFaction and class Pawnbroker. Only `ServicesWhiterunBanneredMare` identifies her. |
| A10 Bards & Performers | F `JobBardFaction` 00053514; C `Bard` 0001325D | F `BardSingerFaction` 000CF8F9; K `JobMinstrel` 0002CDC1 |
| A11 Carriage Drivers & Stablehands | F `JobCarriageFaction` 000DDDA8; F `JobHostlerFaction` 00051593 | F `JobAnimalTrainerFaction` 0009A7A7 |
| A12 Beggars | F `FavorJobsBeggarsFaction` 00060028; C `Beggar` 0001327B | O `BeggarOutfit` 00028B60, `BeggarNoShoesOutfit` 00028B58, `BeggarWithHatOutfit` 00028B61; `Dragonborn.esm|018F1E DLC2RRBeggarFaction`; P `*Beg*` |
| A13 Drunks & Vagrants | F `FavorJobsDrunksFaction` 00060027 | V `MaleDrunk` 00013AD4 |
| A14 Labourers & Servants | F `JobMiscFaction` 00051599 | E/name `*Servant*`, `*Dockworker*`; P `*CarryFirewood*` |
| A15 Commoners (general) | Fallback for humanoid `ActorTypeNPC` with a `Town*Faction` (e.g. `TownWhiterunFaction` 00028172) and C `Citizen` 0001326B, and no stronger leaf | V `MaleCommoner` 00013AD3 / `FemaleCommoner` 00013ADE, `*EvenToned`, `*OldKindly`… |

#### B. Nobility & Court (4)

| Leaf | Strong signals | Supporting |
|---|---|---|
| B1 Jarls | F `JobJarlFaction` 00050920 | O `JarlClothes*` (e.g. `JarlClothesBalgruuf` 000FBFF8, `JarlClothesElisif` 000DAB7B); F `*JarlFaction` (`MorthalJarlFaction` 000F8A5F, `WinterholdJarlFaction` 00105178) |
| B2 Stewards & Advisors | F `JobStewardFaction` 00050922 | F `WindhelmSteward` 00109956 |
| B3 Court Wizards | F `JobCourtWizardFaction` 0005091E | K `JobCourtWizard` 00044A4B |
| B4 Nobles & Wealthy | No vanilla "noble" faction. Use O `FineClothesOutfit01` 0009D5E0, `FineClothesOutfit02` 000E40DD and variants (`FineClothesOutfit01WithHat` 000DAB74 …) | F `WERoad02NobleFaction` 00102D60; V `FemaleCondescending` 00013AE4, `MaleCondescending` 00013AD9, `*ElfHaughty`; name `Nobleman`/`Noblewoman`; mansion ownership factions such as `SolitudeVittoriaVicciHouseFaction` 0010FE2E |

Housecarls are listed under **Followers** (O3) because that is what players use them for. A "Court" overlay tag keeps them findable here too.

#### C. Clergy & Scholars (3)

| Leaf | Strong | Supporting |
|---|---|---|
| C1 Priests & Temple Staff | F `JobPriestFaction` 0005159A; C `Priest` 00013276 | F `WhiterunTempleofKynarethFaction` 000ECC44, `WindhelmPriestsFaction` 00045F61, `MarkarthDibellaInnerSanctumFaction` 000656ED, `Dragonborn.esm|018420 DLC2RRTempleFaction`; O `MonkOutfit` 000C2A5A / `MonkOutfitNoHood` 000C2A5B; K `JobPriest` 00039221 |
| C2 Vigilants of Stendarr | F `VigilantOfStendarrFaction` 000B3292 | L `LCharVigilantOfStendarr` 000BFB53; C `Vigilant1hMeleeClass` 0010BFEF / `Vigilant2hMeleeClass` 0010BFF0; O `VigilantOfStendarrOutfit` 000B3290 |
| C3 College Mages | F `CollegeofWinterholdFaction` 0001F259 | O `College*Outfit` (e.g. `CollegeApprenticeDestructionOutfit` 000D3DFB); C `CombatMage*` / `Trainer*` |

#### D. Children & Elders (3)

| Leaf | Strong | Supporting |
|---|---|---|
| D1 Children | R `NordRaceChild` 0002C65B, `ImperialRaceChild` 0002C659, `RedguardRaceChild` 0002C65A, `BretonRaceChild` 0002C65C, `BretonRaceChildVampire` 00108272. **Decisive.** SPID itself treats any race whose EditorID contains `RaceChild` as a child. | C `Child` 00013279; V `MaleChild` 00013AE8 / `FemaleChild` 00013AE9; O `ChildOutfit01` 0006D92E, `02` 000958AC, `03` 000958C1 |
| D2 Orphans & Adoptable Children | D1 plus F `RiftenHonorhallOrphanageFaction` 000A251A, or `HearthFires.esm|0183A8 BYOHRelationshipAdoptionChildOwnedFaction`, or `BYOHUrchin_*JobFaction` | F `HonorhallKidsIgnoreCrimeFaction` 000A0324 |
| D3 Elders | R `ElderRace` 00067CD8 (`ElderRaceVampire` 000A82BA → Vampires) | V `MaleOldKindly` 00013AD6, `MaleOldGrumpy` 00013AD7, `FemaleOldKindly` 00013AE1, `FemaleOldGrumpy` 00013AE2 |

#### E. Guards (13)

Generic guard signals: F `IsGuardFaction` 00086EEE (UESP: "GuardFaction (makes an actor a guard)"), F `GuardDialogueFaction` 0002BE3B, C `GuardImperial` 000253F2 / `GuardSonsSkyrim` 000253F3 (both display as "Guard"), V `MaleGuard` 000AA8D3, L `LCharGuardImperial` 000E7B2C / `LCharGuardSons` 000E7B2D and their voice-type variants (`LCharGuardImperialVoiceTypeMaleGuard` 000EA640 …), template NPCs `EncGuardImperialTemplate` 000F6F37 / `EncGuardSonsTemplate` 000F6F38, EditorID `Guard<City><Imperial|Sons>*` (e.g. `GuardWhiterunImperialExterior` 001000EC, `GuardRiftenSonsBarracksPost` 0010DE20), AI packages `Guard<City>*` (365 vanilla packages match `Guard`).

Hold is taken from the crime faction plus the city guard faction. The hold also becomes an overlay tag.

| Leaf | Hold crime faction | City/settlement guard faction | Default outfit |
|---|---|---|---|
| E1 Whiterun | `CrimeFactionWhiterun` 000267EA | `GuardFactionWhiterun` 0002BE39 | `GuardWhiterunOutfit` 000D33C6 (+ `NoHelmet` 000DD052, `NoHelmetNoShield` 00104F3F, `NormalHelmet` 0010B2EF) |
| E2 Haafingar (Solitude) | `CrimeFactionHaafingar` 00029DB0 | `GuardFactionSolitude` 0002EBEE, `GuardFactionHaafingar` 000367BA, `GuardFactionDragonbridge` 0002EBED | `GuardImperialOutfit` 000267EF **(verify: is this the Solitude guard outfit?)** |
| E3 The Reach (Markarth) | `CrimeFactionReach` 0002816C | `GuardFactionMarkarth` 00018AAC, `GuardFactionKarthwasten` 000242B2, `GuardFactionSoljund` 00061369, `GuardFactionKolskeggr` 0001FD6B, `GuardFactionCidhnaMine` 0004E852 | `ReachHoldGuardOutfit` 00035F4E; `CidhnaMineGuardOutfit` 0010E43B |
| E4 Eastmarch (Windhelm) | `CrimeFactionEastmarch` 000267E3 | `GuardFactionWindhelm` 000D27F3 | `GuardWindhelm` 000FF282 (the OTFT EditorID really has no "Outfit" suffix; verify that it is the default) / `GuardSonsOutfit` 000274B1 **(verify)** |
| E5 The Rift (Riften) | `CrimeFactionRift` 0002816B | `GuardFactionRiften` 000D27F2 | `GuardOutfitRift` 00047382, `GuardOutfitRiftNoShield` 000F62F1 |
| E6 Falkreath | `CrimeFactionFalkreath` 00028170 | `GuardFactionFalkreath` 0002EBEC | `GuardFalkreathOutfit` 000FCE7A |
| E7 The Pale (Dawnstar) | `CrimeFactionPale` 0002816E | `GuardFactionDawnstar` 0003B693 | `GuardPaleOutfit` 000874FA |
| E8 Hjaalmarch (Morthal) | `CrimeFactionHjaalmarch` 0002816D | none found in the UESP list (`MorthalGuardhouseFaction` 000F17E6 is ownership) | `GuardOutfitHjaalmarch` 00047380 |
| E9 Winterhold | `CrimeFactionWinterhold` 0002816F | none found | `GuardWinterholdOutfit` 000D7885 |
| E10 Orc Stronghold Guards | `CrimeFactionOrcs` 00028713 | `OrcGuardFaction` 000BBA9F; C `GuardOrc1H` 0002A477 / `GuardOrc2H` 0010E714 | — |
| E11 Raven Rock Guards (Solstheim) | `Dragonborn.esm|018279 DLC2CrimeRavenRockFaction` | `Dragonborn.esm|0195AD DLC2RavenRockGuardFaction` | Bulwark/Redoran outfits (verify) |
| E12 Jailers & Prison Guards | any hold | C `Jailor` 0001325E; F `CWJobFortJailorFaction` 0005A403; E `*KeepPrison`, `*ImperialJail`, `*SonsJail`, `*GuardJail` (patterns from a real SPID config, §2) | `GuardSleepOutfit` 000F122A (sleep outfit) |
| E13 Caravan & Private Guards | `CrimeFactionKhajiitCaravans` 0010CEE9 | `CaravanGuard` 00072FE9; `MS03ChaletGuardOutfit` 00046E85 (Chalet); `WERoad02BodyguardFaction` 00104F48; `Dawnguard.esm|010EC1 DLC1DawnguardExteriorGuardFaction` (or put these under Dawnguard) | — |

Guard captains are tagged with F `JobGuardCaptainFaction` 000813B7 and stay in their hold leaf.

#### F. Soldiers (4)

| Leaf | Strong | Supporting |
|---|---|---|
| F1 Imperial Legion | F `CWImperialFactionNPC` 0001C9FC, `CWImperialFaction` 0002BF9A (the latter alone is not enough: guards of Imperial-held cities are members too) | C `SoldierImperialNotGuard` 0001327F, `CWSoldierClass` 0010B1D8; L `LCharSoldierImperial` 0001FC5B (+ voice variants 00087501, 000A4A38); O `CWSoldierImperialSoldierOutfit` 000964DF, `ArmorImperialLightOutfit` 000AD23E, `ArmorImperialHeavyOutfit` 000AD23C; CS `csCWSoldierMelee` 000D3A0D / `csCWSoldierMissile` 000D3A0E / `csSoldierMissile` 00046B9D / `csSoldierMagic` 00046B9E; V `MaleSoldier` 0001B55F / `FemaleSoldier` 0001B560; F `CWDialogueSoldierFaction` 0006B18C; F `CrimeFactionImperial` 00028848 |
| F2 Stormcloaks | F `CWSonsFactionNPC` 0001C9FD, `CWSonsFaction` 0002BF9B | C `SoldierSonsSkyrimNotGuard` 00013280; L `LCharSoldierSons` 0001FC5C (+ 00087502, 0005B2B7); O `ArmorStormcloakOutfit` 000AD244 (+ `NoHelmet` 000AD245); F `CrimeFactionSons` 00028849 |
| F3 Officers & Field Commanders | F1/F2 plus F `CWJobFortCommanderFaction` 0005A401, `CWImperialFieldCOVoiceTypeFaction` 00050ACA / `CWSonsFieldCOVoiceTypeFaction` 00050ACB | O `CWSoldierImperialOfficerOutfit` 000ABF44, `ArmorImperialHeavyOutfitOfficer` 000AD241, `CWFieldCOOutfitImperial` 0005CBA8; V `MaleNordCommander` 000E5003, `MaleCommander` 00013AD8, `FemaleCommander` 00013AE3 |
| F4 Penitus Oculatus | F `PenitusOculatusFaction` 0002584B, `DBPenitusOculatusFaction` 0004D6C6 | C `EncClassPenitusOculatus` 0007D98D; O `PenitusOculatusOutfit` 000D5EB4; CS `csPenitusOculatusBattlemage` 0004C2AA |

#### G. Bandits (5)

Group signals: F `BanditFaction` 0001BCC0 (plus `BanditAllyFaction` 000E0CD9, `WE06BanditFaction`… and dungeon-specific `dun*BanditFaction`), V `MaleBandit` 0009843B, E `EncBandit*` / `LvlBandit*` / `DLC2EncBandit*`, L root `LChar Bandit*`.

| Leaf | Strong | Supporting |
|---|---|---|
| G1 Bandit Warriors (1H/2H/Tank/Berserker) | C `EncClassBanditMelee` 0001CE17 (display "Bandit"); L `LCharBanditMelee1H` 00039CFC, `LCharBanditMelee2H` 0003DEC8, `LCharBanditMeleeAny` 0003DECD | O `BanditArmorMeleeNoShieldOutfit` 0001E608, `BanditArmorMeleeHeavyOutfit` 00015BE6, `BanditArmorMeleeShield20Outfit` 000C0197; CS `csHumanMeleeLvl1` 0003BE1B … `Lvl7` 000E6C50, `csHumanTankLvl1` 0003CF5A, `csHumanBerserkerLvl1` 0003D2C8; NPC_ `LvlBanditMelee1H` 0003DECB, `LvlBanditMelee2H` 0001E79D, `LvlBanditMeleeTank` 00015BE5, `LvlBanditMeleeBerserker` 0003DECC |
| G2 Bandit Archers | C `EncClassBanditMissile` 00015BE7 (display "Bandit Archer"); L `LCharBanditMissile` 0001E770 → `SubCharBandit0NMissile` | NPC_ `LvlBanditMissile` 0001E79E (+ `Aggro1024` 000B623B, `HoldPosition*`, `Ambush` 00093814…); O `BanditArmorMissileOutfit` 00037C4D; CS `csHumanMissile` 0003BE1D; E `EncBandit0[1-6]Missile*` (e.g. `EncBandit06MissileNordM` 00037C47) |
| G3 Bandit Mages | C `EncClassBanditWizard` 00039D30 (display "Bandit Wizard"); L `LCharBanditWizard` 0001E771 | NPC_ `LvlBanditWizard` 0001E79F; O `BanditMageOutfit` 0006E26F; CS `csHumanMagic` 0003BE1C; spells: Destruction |
| G4 Bandit Chiefs (Bosses) | L `LCharBanditBoss` 0003DF16 and race/voice variants (`LCharBanditBossNordM` 0001A341 …); E `EncBandit0NBoss*` (e.g. `EncBandit06Boss2HRedguardM` 0003DF0E) | CS `csHumanBoss1H` 0003DECE / `csHumanBoss2H` 0003DECF; O `BanditArmorHeavyBossOutfit` 0003DED3, `BanditArmorHeavyBossNoShieldOutfit` 000A95F8; class `Dragonborn.esm|01E8AC DLC2EncClassBanditBoss` exists only in the DLC. Vanilla bosses appear to use the melee class (verify). |
| G5 Solstheim Reavers (DLC2) | L `Dragonborn.esm|01E8A9 DLC2LCharBanditMelee1H`, `…01E8AA DLC2LCharBanditMissile`, `…01E8A8 DLC2LCharBanditMagic`, `…01E8B4 DLC2LCharBanditBoss`; F `Dragonborn.esm|024CAB DLC2BanditDialogueFaction` | E `DLC2EncBandit*`, `DLC2LvlBandit*` |

The user may prefer Reavers split into G1–G4 with a "Solstheim" tag instead of a separate leaf. That is a UI toggle.

#### H. Forsworn (4)

Group: F `ForswornFaction` 00043599 (+ `MS02ForswornFaction` 00054883, `ForswornDogFaction` 000E0CD8), V `MaleForsworn` 0009844F, E `EncForsworn*` / `LvlForsworn*`.

| Leaf | Strong | Supporting |
|---|---|---|
| H1 Forsworn Warriors | C `EncClassForsworn` 00043BCB; L `LCharForswornMelee1H` 0001E792, `LCharForsworn0NMelee[M|F]` | CS `csForswornMelee1H` 000442CC, `csForswornBerserker` 000442CE; O `ForswornArmorMeleeOutfit` 00043BD9; NPC_ `LvlForswornMelee` 0001E7B5 |
| H2 Forsworn Archers | C `EncClassForswornMissile` 00043BCD; L `LCharForswornMissile` 0001E794 | CS `csForswornMissile` 000442CF; O `ForswornArmorMissileOutfit` 00043BDA |
| H3 Forsworn Shamans | C `EncClassForswornShaman` 00043BCC; L `LCharForswornShaman` 0001E795 | CS `csForswornMagic` 000442CD; O `ForswornArmorMagicOutfit` 00043BDB |
| H4 Forsworn Briarhearts & Bosses | L `LCharForswornBossMelee1H` 000442F2, `LCharForswornBossShaman` 000442FD | CS `csForswornBossMelee` 000442D0 / `csForswornBossMagic` 000442D1; O `ForswornArmorBossOutfit` 00044314; name `*Briarheart*` |

#### I. Vampires (4)

| Leaf | Strong | Supporting |
|---|---|---|
| I1 Vampires (common) | F `VampireFaction` 00027242; C `EncClassVampire` 0002E00F; K `Vampire` 000A82BB | R `*RaceVampire` (Nord 00088794, Imperial 00088844, Breton 0008883C, Redguard 00088846, DarkElf 0008883D, HighElf 00088840, WoodElf 00088884, Orc 000A82B9, Khajiit 00088845, Argonian 0008883A, Elder 000A82BA); L `LCharVampire` 00033973 (`01`–`06`); CS `csVampireMelee1H` 0002DFB3 / `Missile` 0002DFB4 / `Magic` 0002DFB5; O `vampireOutfit` 00033840. Per a FollowerForge code comment, Sybille Stentor has only the keyword `Vampire` plus `ActorTypeUndead` 00013796 and no vampire faction. |
| I2 Vampire Masters (bosses) | L `LCharVampireBoss` 000339A9; CS `csVampireBoss` 0002DFB6 | O `VampireArmorBossOutfit` 0002E1E9 |
| I3 Volkihar Clan (Dawnguard) | F `Dawnguard.esm|003376 DLC1VampireFaction` | NPC_ `DLC1LvlVampire*` (e.g. `Dawnguard.esm|00D0AD DLC1LvlVampireFemaleCondescending`); F `Dawnguard.esm|017F71 DLC1VampireCrimeFaction` |
| I4 Vampire Thralls | F `VampireThrallFaction` 0002EB13, `Dawnguard.esm|0162F7 DLC1ThrallFaction` | NPC_ `LvlVampireThrall*` (name "Vampire's Thrall") |

#### J. Mages & Cultists (5)

| Leaf | Strong | Supporting |
|---|---|---|
| J1 Necromancers | F `NecromancerFaction` 00034B74; C `CombatMageNecro` 000C969F | L `LCharWarlockNecromancer` 0001E777, `LCharWarlockBossNecro` 000E104F; O `NecromancerOutfit` 0009EF86 (+ `NoHood`, `Hood50`); NPC_ `LvlWarlockNecromancer` 0001E7CA |
| J2 Hostile Mages (Conjurers & Elementalists) | F `WarlockFaction` 00026724; L `LCharWarlockConjurer` 0006D269, `LCharWarlock0N(Fire|Ice|Storm|Conjurer)` | C `CombatMageConjurer` 0001CE14, `CombatMageElemental` 0001317A, `CombatMageDestruction` 0001E7D0; CS `csWarlock` 00044CD0; V `MaleWarlock` 0009843A; O `WarlockOutfitSimple` 001093AF |
| J3 Miraak Cultists (DLC2) | F `Dragonborn.esm|034FBC DLC2CultistFaction` | L `Dragonborn.esm|030CDC DLC2LCharCultist`, `…03564D DLC2LCharCultistSummoner` |
| J4 Daedric & Other Cultists | F `MS06CultistFaction` 000284FB (Namira), `DA14CultistFaction` 0001F3A9, `DA02CultistsAreEnemies` 0004D91F; Mythic Dawn (MythicDawnOutfitWithHood 0010B009) | E `*Cultist*` |
| J5 Hagravens | F `HagravenFaction` 0004359E; C `EncClassHagraven` 000A93B3 | Usually not `ActorTypeNPC`. Hidden unless "show creatures" is on. |

#### K. Other Hostile Groups (6)

| Leaf | Strong | Supporting |
|---|---|---|
| K1 Thalmor | F `ThalmorFaction` 00039F26, `WEThalmorFaction` 000B80F7, `MGThalmorFaction` 000135A0 | C `EncClassThalmorMelee` 0007289D / `Missile` 00072891 / `Wizard` 00072887; L `LCharThalmorMagic` 0002B128, `LCharThalmorMissile` 0002B12A, `LCharThalmorMagicBoss` 0007DCA9, `SubCharThalmor0N*`; O `ThalmorOutfit01` 00039F22, `ThalmorArmorWithHelmetOutfit` 0002B0FB; CS `csThalmorMelee` 000F9609 |
| K2 Silver Hand | F `SilverHandFaction` 000AA0A4 | NPC_ `LvlSilverhandMelee1H` 0002AB87, `LvlSilverhandMissile` 0002AB88 … These **template vanilla bandit LVLNs** (`LvlSilverhandMissile → LCharBanditMissile`), so the faction must override the bandit evidence (§4). |
| K3 Alik'r Warriors | F `MS08AlikrFaction` 000215D3 | C `EncClassAlikrMelee` 0006766B / `Missile` 0006766C / `Wizard` 0006766D; CS `csAlikrBerserker` 00016E25 |
| K4 Orc Hunters & Raiders | F `DialogueOrcHuntersFaction` 000BA53B, `WE05OrcFaction` 000FF12A | NPC_ `LvlOrcMelee` 0001E7BB, `LvlOrcMissile` 0001E7BC |
| K5 Assassins & Mercenaries (world encounters) | F `DBPenitusOculatusFaction`-adjacent DB hit squads, `WEBountyHunter` 000BC09E | CS `csWEAssassinMelee` 001051F9 / `csWEAssassinMissile` 001051FA; O `DBArmorWornOutfit` |
| K6 Hunters of Hircine | F `DA05HuntersOfHircineFaction` 000955E6 | O `DA05HunterOutfit1`–`3` 000CE093–000CE095 |

#### L. Dawnguard (2)

| Leaf | Strong | Supporting |
|---|---|---|
| L1 Dawnguard Members | F `Dawnguard.esm|014217 DLC1DawnguardFaction` | NPC_ `Dawnguard.esm|014282 DLC1LvlDawnguardMelee1H`, `…003261 DLC1LvlDawnguardMissile` (and `_NoCrime` variants) |
| L2 Vampire Hunters (world) | F `Dawnguard.esm|003375 DLC1HunterFaction` (verify meaning), `DLC1RadiantDisguisedHunterFaction*` | — |

#### M. Guilds (6)

| Leaf | Strong |
|---|---|
| M1 Companions | F `CompanionsFaction` 00048362, `CompanionsCircle` 000FF234 |
| M2 Thieves Guild | F `CrimeFactionThievesGuild` 0010A794 plus the Thieves Guild member faction (verify EditorID, likely `ThievesGuildFaction`) |
| M3 Dark Brotherhood | F `DarkBrotherhoodFaction` (verify EditorID) |
| M4 Bards College | F `SolitudeBardsCollegeFaction` 000C13C7 |
| M5 Blades | F `BladesFaction` (verify); C `Blade` 00021A74 |
| M6 Greybeards | F `CrimeFactionGreybeard` 0010F72B |

#### N. Solstheim (DLC2) (4)

| Leaf | Strong |
|---|---|
| N1 Skaal Villagers | F `Dragonborn.esm|018F9A DLC2SkaalVillageCitizenFaction`, `…027291 DLC2SkaalShamanFaction`, `…031786 DLC2SkaalDialogueFaction` |
| N2 Raven Rock Citizens | F `Dragonborn.esm|018279 DLC2CrimeRavenRockFaction` without guard signals; `DLC2RR*HouseFaction` |
| N3 Tel Mithryn (Telvanni) | F `Dragonborn.esm|017775 DLC2TelMithrynFaction` |
| N4 Morag Tong & Thirsk | F `Dragonborn.esm|02929A DLC2MoragTongFaction`; `…01A514 DLC2ThirskNordFaction` |

#### O. Followers & Companions (5)

These are mostly **overlay tags** that can also be chosen as primary (see §4).

| Leaf | Strong |
|---|---|
| O1 Followers (vanilla) | F `PotentialFollowerFaction` 0005C84D. Runtime: `CurrentFollowerFaction` 0005C84E (CK default rank −1 = not hired), `PlayerFollowerFaction` 00084D1B, `DismissedFollowerFaction` 0005C84C |
| O2 Hirelings (paid) | F `PotentialHireling` 000BCC9A; F `Hireling<Name>CrimeFaction` (Belrand 00103AEC, Erik 00103366, Jenassa 00103367, Marcurio 00103368, Stenvar 00103369, Vorstag 0010336A, `Dragonborn.esm|038562 DLC2HirelingTeldrynCrimeFaction`) |
| O3 Housecarls & Stewards | F `JobHousecarlFaction` 0005091F, `PlayerHousecarlFaction` 000A2C8D, `Housecarl<Hold>CrimeFaction` (Whiterun 0010336E …), `HearthFires.esm|008460 BYOHHousecarlFaction`, `…00308E BYOHHouseStewardFaction`; NPC_ `HousecarlWhiterun` 000A2C8E (Lydia) |
| O4 Spouse Candidates | F `PotentialMarriageFaction` 00019809 (not `MarriageExcludedFaction` 00047A01) |
| O5 Modded Followers | O1 signals from a non-master plugin, or the evidence in §3.4 (custom framework, EditorID tokens, script/quest hints) |

#### P. Unique & Story NPCs (3)

| Leaf | Strong |
|---|---|
| P1 Named Story NPCs | Fl `Unique` (ACBS 0x20) **and** Fl `Essential` (0x02) or `Protected` (0x800), with no other category ≥ suggestion threshold |
| P2 Named Unique NPCs | Fl `Unique` with no other category. NND notes that many named NPCs lack the flag, and some flagged ones have generic names. |
| P3 Ghosts & Spirits | K `ActorTypeGhost` 000D205E; V `MaleUniqueGhost` 000854ED / `FemaleUniqueGhost` 000854EC; NPC_ `LvlBanditGhost*` |

#### Q. Special / Excluded by default (5)

| Leaf | Signal | Why |
|---|---|---|
| Q1 Character-creation presets | Fl `Is CharGen Face Preset` (ACBS 0x04); E `*Preset*` (e.g. `RedguardMalePreset10` 0010ABA2) | Never placed in the world |
| Q2 Mannequins | R `ManakinRace` 0010760A; E `*Mannequin*` | Distributing gear to them breaks displays |
| Q3 Summoned/Conjured | Fl `Summonable` (0x4000); S&S Golden Saint / Dark Seducer summons | SPID trait `S` |
| Q4 Corpses & Start-dead | SPID `D` trait / placed-ref "starts dead" (needs a REFR scan); name `Corpse` | — |
| Q5 Templates & Test actors | NPC_ never placed and only referenced as a TPLT/LVLN entry (`EncGuardImperialTemplate`, `SubChar…` leaves); E `Test*`, `*DUPLICATE*` (e.g. `GuardWhiterunSonsExteriorDUPLICATE000` 001000F3) | Shown under their resolved category, with a "template" badge |

#### R. Uncategorized (1)

`Uncategorized`, with "(suggested: X)" sub-labels.

**Leaf count:** A15 + B4 + C3 + D3 + E13 + F4 + G5 + H4 + I4 + J5 + K6 + L2 + M6 + N4 + O5 + P3 + Q5 + R1 = **92**.

### 1.3 Keyword gate: who counts as an "NPC"

Show an actor in the tree only if its effective race or record carries K `ActorTypeNPC` 00013794. Exclude it if it carries `ActorTypeCreature` 00013795, `ActorTypeAnimal` 00013798, `ActorTypeDaedra` 00013797, `ActorTypeDragon` 00035D59, or `ActorTypeDwarven` 0001397A, unless the user turns on "show creatures". SPID string filters match NPC **and race** keywords, so the gate must also merge race keywords. A real config builds the same gate: `Keyword = isHuman|ActorTypeNPC,-ActorTypeAnimal,-ActorTypeCow,-ActorTypeCreature,-ActorTypeDaedra,…` ([rmb_0_keywords_DISTR.ini](https://github.com/SkyrimLL/Skyrim/blob/main/SE/SmallPatches/_archived/iniFiles/Data/rmb_0_keywords_DISTR.ini)).

### 1.4 Flags (ACBS) and template flags (from UESP NPC_ format)

| ACBS flag | Bit | Use |
|---|---|---|
| Female | 0x01 | Gender chip |
| Essential | 0x02 | Overlay tag; P1 evidence |
| Is CharGen Face Preset | 0x04 | Q1 (exclude) |
| Respawn | 0x08 | Weak evidence for generic and leveled actors |
| Unique | 0x20 | Overlay tag; P1/P2; SPID trait `U` |
| PC Level Mult | 0x80 | Weak evidence for followers, bosses and leveled actors |
| Protected | 0x800 | Overlay tag; P1 evidence |
| Summonable | 0x4000 | Q3; SPID trait `S` |
| Simple Actor | 0x100000 | Exclude from outfit distribution |

| Template data flag ("Use …") | Bit | Inherited fields that matter here |
|---|---|---|
| Use Traits | 0x01 | race, gender, voice type |
| Use Stats | 0x02 | level, **class** |
| Use Factions | 0x04 | factions **and** crime faction |
| Use Spell List | 0x08 | spells, perks |
| Use AI Data | 0x10 | **combat style**, aggression |
| Use AI Packages | 0x20 | package list |
| Use Base Data | 0x80 | name, Essential/Protected/Respawn/Summonable/Simple-Actor flags |
| Use Inventory | 0x100 | **default outfit**, items |
| Use Script | 0x200 | VMAD scripts |
| Use Def Pack List | 0x400 | default package list |
| Use Keywords | 0x1000 | keywords |

EditorID is never inherited.

---

## 2. How SPID users target these groups today

### 2.1 What SPID actually matches (from source)

From [`LookupNPC.cpp`](https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/master/SPID/src/LookupNPC.cpp) and [`LookupFilters.cpp`](https://github.com/powerof3/Spell-Perk-Item-Distributor/blob/master/SPID/src/LookupFilters.cpp):

- Line shape: `Type = Form|StringFilters|FormFilters|LevelFilters|Traits|Count|Chance`. In filters, `,` is OR, `+` is AND, `-` is NOT, and `*` is a partial (contains) match.
- **String filters** match NPC keywords **and race keywords**, the NPC's display name (case-insensitive), and the EditorIDs of `npc->baseTemplateForm`, the leveled actor's `originalBase` (e.g. `LvlBanditMissile`) and its `templateBase` (e.g. `EncBandit06MissileNordM`). Matching `*Bandit` therefore works on leveled bandits through their template EditorIDs. The tool should mirror this.
- **Form filters** support Class, CombatStyle, Faction, Race, Outfit (default outfit), NPC (base or any template ID), placed Actor, VoiceType, Spell, Armor (skin), Location (editor location), Perk, FormList, and a whole plugin file.
- **Traits**: `U` unique, `S` summonable, `C` child, `L` leveled, `T` teammate, `D` dead; `-U/-C` negates. **Child** is `IsChild()` **or** a race EditorID containing `RaceChild`.
- Faction checks use `npc->IsInFaction` at runtime on the **resolved** actor base. Leveled actors are therefore evaluated after template resolution, and the tool's offline resolution (§3.2) has to approximate that.

### 2.2 Real-world lines (verbatim)

| Group | Line | Source |
|---|---|---|
| Bandits by hold | `Outfit = 0x821~BrigandinesOfSkyrim.esp\|NONE\|BanditFaction+HaafingarHold\|NONE\|-U\|NONE\|20` | [East Empire Brigandines_DISTR.ini](https://github.com/SkyrimLL/Skyrim/blob/main/SE/SmallPatches/_archived/iniFiles/Data/EastEmpireBrigandines%20Distribution%20SPID/East%20Empire%20Brigandines_DISTR.ini) (form filter is a Location) |
| Bandits (generic, exclude uniques and children) | `Outfit = 0x800~SkinnyArmorPatch.esp\|ActorTypeNPC\|BanditFaction\|NONE\|-U/-C\|NONE\|1` | [zz_NEFARAM_WorldWardrobe_DISTR.ini](https://github.com/SomeGameStuff/nefaram-files/blob/main/NEFARAM-World-Wardrobe/build-output/zz_NEFARAM_WorldWardrobe_DISTR.ini) |
| Thalmor by role (faction AND class) | `Outfit = 0x83E~LEITEUHTThalmor.esp\|NONE\|ThalmorFaction+EncClassThalmorWizard\|NONE\|NONE\|NONE\|50` | [LEITEThalmor_DISTR.ini](https://github.com/SkyrimLL/Skyrim/blob/main/SE/SmallPatches/_archived/iniFiles/Data/LEITEThalmor_DISTR.ini) |
| Thalmor at a quest location | `Outfit = 0x83D~LEITEUHTThalmor.esp\|NONE\|MS09NorthwatchFaction+EncClassThalmorMelee\|NONE\|NONE\|NONE\|100` | same |
| Several hostile factions | `Spell = TattoosOfSkyrimAb\|ActorTypeNPC\|ForswornFaction,BanditFaction,VampireFaction,VampireThrallFaction,WarlockFaction\|NONE\|-U/-C\|NONE\|100` | [TattoosOfSkyrim_DISTR.ini](https://github.com/RichardLuo0/tattoos-of-skyrim/blob/main/TattoosOfSkyrim_DISTR.ini) |
| Necromancers (exclude creatures) | `Item = 0x39BE6\|-ActorTypeCreature\|NecromancerFaction\|NONE\|NONE\|6-10\|95` | [LmS_DISTR.ini](https://github.com/SkyrimLL/Skyrim/blob/main/SE/SmallPatches/_archived/iniFiles/Data/LmS_DISTR.ini) |
| Innkeepers | `Item = TT_CardPack_L\|NONE\|JobInnkeeperFaction\|NONE\|NONE\|1\|25` | [Triple_Triad_Tamriel_Boards_DISTR.ini](https://github.com/raziell74/skyrim-triple-triad-tamriel-tweaked-expansion) |
| Followers (vanilla factions) | `Keyword = RTR_FollowerKW\|ActorTypeNpc\|PotentialFollowerFaction,CurrentFollowerFaction` | [ReadTheRoom_DISTR.ini](https://github.com/raziell74/skyrim-read-the-room-remastered) |
| Modded followers (no vanilla faction, so listed by EditorID) | `Keyword = RTR_FollowerKW\|Inigounique,JRLucien,00Kaidan,018Auri,k101Daegon,k101Kaeserius,MRTmrissi,JJSofiaFollower,0_Recorder,00Taliesin_Follower` | [ReadTheRoom_CustomFollowers_DISTR.ini](https://github.com/raziell74/skyrim-read-the-room-remastered) |
| Named NPC outfits (maiden dresses) | `Outfit = 0x82E~MaidenOutfits.esp\|ActorTypeNPC\|Illdi` | [NPCsMaidenOutfits_DISTR.ini](https://github.com/SkyrimLL/Skyrim/blob/main/SE/SmallPatches/_archived/iniFiles/Data/NPCsMaidenOutfits_DISTR.ini) |
| Unique NPCs (tag all uniques) | `Keyword = NNDUnique\|-NNDNotUnique\|NONE\|NONE\|U` | [NPCs Names Distributor_DISTR.ini](https://github.com/adya/NPCs-Names-Distributor/blob/main/Required%20Files/NPCs%20Names%20Distributor_DISTR.ini) |

### 2.3 Keyword-tagging pattern (closest prior art to this tool)

The "RMB SPID" configs ([rmb_0_keywords_DISTR.ini](https://github.com/SkyrimLL/Skyrim/blob/main/SE/SmallPatches/_archived/iniFiles/Data/rmb_0_keywords_DISTR.ini), [rmb_kw_1_jobs_DISTR.ini](https://github.com/SkyrimLL/Skyrim/blob/main/SE/SmallPatches/_archived/iniFiles/Data/rmb_kw_1_jobs_DISTR.ini), [rmb_b_guards_rural_shared_DISTR.ini](https://github.com/SkyrimLL/Skyrim/blob/main/SE/SmallPatches/_archived/iniFiles/Data/rmb_b_guards_rural_shared_DISTR.ini), [rmb_a_sons_of_skyrim_guards_DISTR.ini](https://github.com/SkyrimLL/Skyrim/blob/main/SE/SmallPatches/_archived/iniFiles/Data/rmb_a_sons_of_skyrim_guards_DISTR.ini)) do in INI form what this tool does in a GUI. They first distribute **category keywords**, then target outfits by those keywords:

```ini
Keyword = JobFarmer|NONE|0x51591                          ; JobFarmerFaction
Keyword = isFactionGuard|-isFactionDialogueSoldier|0x86EEE  ; IsGuardFaction, minus soldiers
Keyword = isFactionCrimeWhiterun|NONE|0x267EA
Keyword = isFactionGuardHoldWhiterun|isFactionGuard+isFactionCrimeWhiterun
Keyword = isFactionGuardTownMinorWhiterun|isFactionGuardHoldWhiterun,-isFactionGuardWhiterun
Keyword = isCivilWarSoldierSons|isFactionDialogueSoldier+isFactionStormcloak,-isFactionGuardDawnstar,…
Keyword = isFactionSolstheimBandit|*DLC2EncBandit
Keyword = isJailer|*KeepPrison
Outfit = 0x884~RMB SPID - Core Guard Outfits.esp|isRuralGuard+outfitGuardWindhelm
Outfit = 0x8C4~RMB SPID - Sons of Skyrim.esp|isOutfitSoS+outfitGuardWhiterun|||||40
```

Takeaways for the generator:

1. **Hold guards = `IsGuardFaction` AND the hold crime faction.** This is the most reliable rule, and it is the same rule as §1.2 E.
2. **Soldier vs guard:** exclude `CWDialogueSoldierFaction` 0006B18C (and the `…WaitingToAttack/Defend` factions 0006B18D/E and `CWSoldierNoGuardDialogueFaction` 000AB7B9) from guards.
3. **Emitting a keyword per category, then distributing by keyword** keeps the generated INI readable, and users can reuse the keywords. This should be an output option ("Category keywords mode").
4. **Hand-written configs contain errors the tool can catch.** In the same file, `JobLumberjack` is mapped to `0x5CCAE` (that is `JobJusticiar`; `JobLumberjackFaction` is `00051595`), and `isFactionGuardSolitudeImperial` uses `0x10C068`, which is the NPC `GuardSolitudeImperialCastleDour`, not a faction. A generator that resolves EditorIDs and validates form types removes this whole class of bug.

---

## 3. Classifying modded NPCs

### 3.1 Pipeline overview

```
load order ──► record index (NPC_, LVLN, FACT, CLAS, CSTY, OTFT, VTYP, RACE, KYWD, PACK, REFR?)
           ──► for each NPC_: resolve effective record (templates)       §3.2
           ──► extract evidence (signals → (category, weight, reliability))  §3.3
           ──► score categories (noisy-OR + penalties) → confidence      §3.4
           ──► apply user overrides / learned rules                      §3.6
           ──► assign: auto / suggested / uncategorized                  §3.5
```

### 3.2 Template resolution (TPLT + flags, NPC_ or LVLN)

```python
def resolve(npc, depth=0, seen=frozenset()):
    """Return an EffectiveNPC whose fields are lists of (value, weight) pairs.
    weight < 1.0 means 'present in only part of a leveled list'."""
    if depth > 8 or npc.key in seen:                      # cycle / runaway guard
        return EffectiveNPC.from_own(npc, flag_cycle=True)
    eff = EffectiveNPC.from_own(npc)                      # EditorID, name, own fields
    if not npc.tplt:
        return eff
    tmpl = index[npc.tplt]
    if tmpl.type == "NPC_":
        parts = [(resolve(tmpl, depth+1, seen | {npc.key}), 1.0)]
    else:                                                 # LVLN: expand recursively
        leaves = expand_lvln(tmpl)                        # [(NPC_, probability)]
        parts = [(resolve(n, depth+1, seen | {npc.key}), p) for n, p in leaves]
        eff.lvln_ancestry |= lvln_chain(tmpl)             # e.g. {LCharBanditMissile, SubCharBandit06Missile}
    for group, bit in TEMPLATE_FLAGS.items():             # Traits 0x01, Stats 0x02, Factions 0x04 ...
        if npc.template_flags & bit:
            eff[group] = consensus(parts, group)          # weighted by leaf probability
        # else: keep the NPC's own data for that group
    eff.template_editor_ids = [tmpl.edid] + [p.edid for p, _ in parts]  # SPID matches these too
    return eff

def consensus(parts, group):
    # For LVLN templates the value varies per spawn. Keep every value, weighted by
    # the share of leaves that carry it, e.g. EncClassBanditMissile 1.0, NordRace 0.25
    tally = defaultdict(float)
    for eff, p in parts:
        for value, w in eff[group]:
            tally[value] += p * w
    return [(v, min(1.0, w)) for v, w in tally.items()]
```

Notes:
- `expand_lvln` must follow nested LVLN entries (`LChar… → SubChar… → Enc…`), honour "use all" (each entry probability 1), and otherwise weight entries uniformly. Per-level filtering is optional. For categorisation, use all entries regardless of level.
- Signals that come only from a template still count, scaled by the leaf share. A modded actor that templates `LCharBanditMissile` with "Use Factions" **off** and its own `SilverHandFaction` correctly loses the bandit faction but keeps the bandit **class/role** evidence.
- The inherited EditorIDs are kept separately, because string filters in SPID see them (§2.1).

### 3.3 Evidence and weights

Each signal produces `(category_path, w, r)`, where `w` is its base strength and `r` is its reliability (1.0 for own data from a master, 0.9 for own data from a mod, × leaf share for templated data). Group-level evidence (e.g. `BanditFaction`) adds to **every** leaf in the group. Role evidence picks the leaf.

| Signal type | Example | Base weight w |
|---|---|---|
| Defining faction | `BanditFaction`, `IsGuardFaction`, `JobFarmerFaction`, `PotentialFollowerFaction`, `ThalmorFaction`, `ForswornFaction`, `NecromancerFaction` | 0.85 |
| Secondary faction | hold crime faction, `Town*Faction`, `Services*`, `FavorJobs*`, `*FarmFaction` | 0.45 |
| Specific class | `EncClassBanditMissile`, `Farmer`, `Beggar`, `GuardImperial`, `Priest` | 0.75 |
| Generic class | `Citizen`, `CombatWarrior1H`, `CombatSpellsword` … | 0.10 |
| Decisive race | `*RaceChild` → Children | 0.95 |
| Race hint | `*RaceVampire` → Vampires; `ElderRace` → Elders | 0.70 |
| Keyword | `Vampire` 0.80; `Job*` keywords 0.60 | 0.60–0.80 |
| LVLN ancestry | `LCharBanditMissile` → Bandit Archer | 0.80 |
| Default outfit (known vanilla) | `BanditArmorMissileOutfit`, `GuardWhiterunOutfit` | 0.50 |
| Voice type | `MaleChild`/`FemaleChild` 0.80; `MaleGuard` 0.35; `MaleBandit`/`MaleForsworn` 0.35; `MaleWarlock` 0.30; `MaleSoldier` 0.30 | 0.30–0.80 |
| Combat style | `csHumanMissile` (archer role) 0.30; `csHumanBoss*` (boss role) 0.40 | 0.30–0.40 |
| EditorID prefix | `EncBandit`, `LvlForsworn`, `Guard<City>` | 0.60 |
| EditorID token | `Bandit`, `Farmer`, `Follower`, `Guard`, `Merchant`, `Priest` | 0.35 |
| Display-name token | "Bandit Chief", "Farmer", "Whiterun Guard" | 0.30 |
| AI package token | `*FarmWork*`, `*Beg*`, `*MineWork*`, `Guard<City>*` | 0.15 |
| Inventory/spells (role) | bow + arrows → archer; Destruction spells → mage | 0.30 |
| Plugin/context | plugin name contains "Follower"; NPC referenced by a quest alias with follower scripts (if VMAD parsed) | 0.20–0.40 |

Penalties (multiplicative `S *= (1 - p)`):

| Condition | Penalised category | p |
|---|---|---|
| Has `IsGuardFaction` | Soldiers | 0.6 |
| Has `CWDialogueSoldierFaction` / `CWSoldierNoGuardDialogueFaction` | Guards | 0.6 |
| Has `SilverHandFaction` / `VigilantOfStendarrFaction` | Bandits (inherited LVLN) | 0.8 |
| Child race | every non-child, non-overlay category | 0.9 |
| Summonable / CharGen preset | everything except Q | 0.9 |
| Own faction overrides a templated faction (template flag off) | the template-derived group | 0.5 |

### 3.4 Scoring and confidence

```python
def score(eff) -> dict[str, float]:
    S = defaultdict(lambda: 1.0)                      # stores product of (1 - w*r)
    for cat, w, r in evidence(eff):
        for leaf in expand(cat):                      # group evidence → all leaves of the group
            S[leaf] *= (1.0 - w * r)
    scores = {leaf: 1.0 - prod for leaf, prod in S.items()}   # noisy-OR
    for leaf, p in penalties(eff):
        scores[leaf] *= (1.0 - p)
    return scores

def confidence(scores):
    ranked = sorted(scores.items(), key=lambda kv: -kv[1])
    (top, s1), (_, s2) = ranked[0], (ranked[1] if len(ranked) > 1 else (None, 0.0))
    margin = s1 - s2
    conf = s1 * min(1.0, 0.6 + 2.0 * margin)          # full credit once margin ≥ 0.2
    return top, round(conf, 3), ranked[:3]
```

Overlay tags (Follower, Spouse, Unique, Essential, Hold, Race, alignment) are computed independently with their own simple rules. They do **not** compete in this ranking.

### 3.5 Thresholds

| Confidence | Result shown to user |
|---|---|
| ≥ 0.75 | Auto-assigned to the top leaf (green) |
| 0.40 – 0.75 | **Uncategorized (suggested: X)**, plus up to two alternates; one click confirms (amber) |
| < 0.40 | Uncategorized (grey); show "why" (top signals) |
| Any NPC with ≥ 2 leaves above 0.75 in different groups | Auto-assign the top one, but add a "mixed" badge (e.g. Forsworn + Vampire) |

The thresholds are user-tunable in advanced settings. Defaults should be checked against vanilla: aim for ≥ 98% of vanilla `ActorTypeNPC` base records auto-assigned. Sample the result by hand.

### 3.6 User corrections: override, persist, generalise

- **Key:** `"<PluginFileName>|<LocalFormID 6 hex>"`, e.g. `"Skyrim.esm|0136B8"` or `"MyFollower.esp|000801"`. Use the **local** ID (strip the load-order byte; for ESL-flagged files use the 12-bit local ID) so keys survive load-order changes and ESL compaction is detected. Also store the `EditorID` and a record hash.
- **Storage:** `overrides.json` in the tool's profile folder (one per MO2/Vortex profile), and optionally exportable next to the generated patch:

```json
{
  "version": 1,
  "overrides": {
    "MyFollower.esp|000801": {
      "edid": "SFL_SeraphineFollower",
      "primary": "Followers/Modded Followers",
      "tags_add": ["Unique"], "tags_remove": [],
      "scope": "record",
      "source": "user", "at": "2026-11-24T18:00:00Z",
      "record_hash": "b3f1…"
    }
  },
  "rules": [
    { "match": {"plugin": "MyBanditPack.esp", "edid_glob": "MBP_Archer*"},
      "primary": "Bandits/Bandit Archers", "source": "user-generalised" },
    { "match": {"template": "Skyrim.esm|01E770"},           
      "primary": "Bandits/Bandit Archers", "source": "user-generalised" }
  ]
}
```

- **Precedence:** record override → rule (most specific first: record > template > plugin+EditorID glob > plugin) → classifier.
- **Generalising a correction.** After a correction the UI offers: "Apply to all N NPCs in *MyBanditPack.esp* whose EditorID starts with `MBP_Archer`?" and "…to all NPCs that use the same template?". Accepted offers become `rules`.
- **Staleness:** if the plugin is missing, keep the override dormant. If `record_hash` changed, keep the override but show "record changed since you categorised it". If the key no longer resolves but the EditorID does (e.g. ESL compaction changed IDs), re-key it and tell the user.
- **Learning (optional, local only):** recompute per-signal weights from accepted overrides, e.g. by boosting a modded faction that consistently co-occurs with a confirmed category ("`MBP_BanditFaction` → Bandits"). Learned weights are capped at 0.85 and shown in the "why" panel.

### 3.7 Worked examples

#### Example 1 — vanilla bandit archer (a placed `LvlBanditMissile`)

Record chain (FiftyTifty LvlNPC dump, Mutagen FormKeys, DSilHand notes):
`LvlBanditMissile [NPC_:0001E79E]` —TPLT→ `LCharBanditMissile [LVLN:0001E770]` → `SubCharBandit01…06Missile` → leaves such as `EncBandit06MissileNordM [NPC_:00037C47]`, `EncBandit06MissileWoodElfM [NPC_:00039D70]`.
Assume the template flags on `LvlBanditMissile` include Traits/Stats/Factions/AI Data/Inventory (verify the exact mask in xEdit).

Evidence (leaf share 1.0 for all, since every leaf in the list carries these):

| Signal | Category | w | r | w·r |
|---|---|---|---|---|
| F `BanditFaction` 0001BCC0 | Bandits/* | 0.85 | 1.0 | 0.85 |
| C `EncClassBanditMissile` 00015BE7 | Bandits/Archers | 0.75 | 1.0 | 0.75 |
| L ancestry `LCharBanditMissile` | Bandits/Archers | 0.80 | 1.0 | 0.80 |
| E prefix `LvlBandit…` / template `EncBandit…` | Bandits/* | 0.60 | 1.0 | 0.60 |
| E token `Missile` | Bandits/Archers | 0.35 | 1.0 | 0.35 |
| O `BanditArmorMissileOutfit` 00037C4D (verify on the leaves) | Bandits/Archers | 0.50 | 1.0 | 0.50 |
| CS `csHumanMissile` 0003BE1D | archer role | 0.30 | 1.0 | 0.30 |
| V `MaleBandit` (on some leaves, share ≈ 0.4, verify) | Bandits/* | 0.35 | 0.4 | 0.14 |

- Bandit Archers: 1 − (0.15 · 0.25 · 0.20 · 0.40 · 0.65 · 0.50 · 0.70 · 0.86) = 1 − 0.000587 ≈ **0.9994**
- Bandit Warriors (group signals only): 1 − (0.15 · 0.40 · 0.86) = **0.948**
- Margin 0.051 → conf = 0.9994 × min(1, 0.6 + 0.103) = **0.70**. That is below 0.75, which is undesirable for the most common bandit.

**Fix built into the algorithm:** score in two stages. **Stage 1 (group)** ranks groups using group-level evidence only. **Stage 2 (role)** applies only within the winning group: role scores come from role evidence alone, i.e. Archers = 1 − (0.25·0.20·0.65·0.50·0.70) = 0.989 and Warriors = 0 → margin 0.989. Final confidence = conf_group × conf_role.
- Group "Bandits": 1 − (0.15·0.40·0.86) = 0.948, next group (e.g. Silver Hand via E token) ≈ 0 → conf_group = 0.948.
- Role "Archer": 0.989, margin ≈ 0.989 → conf_role = 0.989.
- **Final 0.94 → auto-assigned to Bandits › Bandit Archers.** Overlays: Leveled; Race = mixed (shown as "varies").

(The pseudocode in §3.4 should be read as being applied twice, once per stage. Single-stage scoring is shown above only to explain why the second stage exists.)

#### Example 2 — vanilla farmer: Lemkil `Skyrim.esm|0136B8`

UESP: class Farmer; factions `CrimeFactionWhiterun`, `FavorJobsGatherWheatFaction`, `JobFarmerFaction`, `RoriksteadLemkilsFarmFaction`, `TownRoriksteadFaction`; race Nord; level 4. He has no template, so r = 1.0.

Stage 1 (group = Townsfolk vs others):
- Townsfolk evidence: `JobFarmerFaction` 0.85, `TownRoriksteadFaction` 0.45, `FavorJobsGatherWheatFaction` 0.45, class Farmer 0.75 → 1 − (0.15·0.55·0.55·0.25) = **0.989**
- The next group (Guards, from the crime faction alone at ~0.1) → conf_group ≈ 0.989

Stage 2 (role within Townsfolk):
- Farmers: `JobFarmerFaction` 0.85, class `Farmer` 0.75, `*FarmFaction` 0.45, `FavorJobsGatherWheatFaction` 0.45, outfit `FarmClothes*` 0.50 (verify his DOFT) → 1 − (0.15·0.25·0.55·0.55·0.50) = **0.994**
- Lumberjacks / Labourers: ≈ 0
- conf_role ≈ 0.994 → **final ≈ 0.98 → Townsfolk › Farmers**.
- Overlays: Hold = Whiterun (from `CrimeFactionWhiterun`), Race = Nord, Male. Unique if the flag is set (verify).

#### Example 3 — hypothetical modded follower

`SeraphineFollower.esp|000801`, EditorID `SFL_SeraphineFollower`, name "Seraphine", NordRace, class `CombatSpellsword` 00013177, flags Unique + Essential + PC Level Mult, voice `FemaleYoungEager` 00013ADC, own faction `SFL_SeraphineFaction`. She uses a **custom follower framework**: no `PotentialFollowerFaction`, no `CurrentFollowerFaction`. Her own outfit is `SFL_MageRobesOutfit`. No template.

Evidence (r = 0.9, own data in a mod):

| Signal | Category | w·r |
|---|---|---|
| E token `Follower` in EditorID | Followers/Modded | 0.35·0.9 = 0.315 |
| Plugin name contains "Follower" | Followers/Modded | 0.20·0.9 = 0.18 |
| Unique + Essential + PC Level Mult (follower-like profile) | Followers/Modded | 0.25·0.9 = 0.225 |
| Generic class `CombatSpellsword` | Mages (weak) | 0.10·0.9 = 0.09 |
| Quest with a follower-style alias script referencing her (only if VMAD is parsed) | Followers/Modded | 0.40·0.9 = 0.36 |

Without VMAD parsing:
- Followers/Modded: 1 − (0.685·0.82·0.775) = **0.565**; next best (Named Unique P2 from the flags alone) ≈ 0.30 → margin 0.265 → conf = 0.565 × 1.0 = **0.565**
- → **Uncategorized (suggested: Followers › Modded Followers)**, with the alternate "Unique & Story NPCs › Named Unique".

With VMAD parsing: 1 − (0.685·0.82·0.775·0.64) = **0.721**, which is still a suggestion. That is intended: a novice gets one-click confirmation instead of a silent guess.

The user clicks **Confirm**. The record override `"SeraphineFollower.esp|000801" → Followers/Modded Followers` is written. The tool then offers: "Mark all 1 NPC in SeraphineFollower.esp with `PC Level Mult + Essential + Unique` as followers?" If accepted, that becomes a plugin rule. Generated SPID lines that target followers will emit her explicitly, either `…|SFL_SeraphineFollower|…` or `…|NONE|0x801~SeraphineFollower.esp|…`, because no shared faction exists. The RTR custom-follower list in §2.2 does exactly this by hand.

---

## 4. Edge cases

1. **NPC in several categories (guard and Nord, Forsworn vampire, farmer who is also a follower).** Race, hold, gender, alignment, Follower, Spouse and Unique are **overlay tags**, so "Whiterun guard" plus "Nord" is never a conflict. For real conflicts between primary groups (e.g. `ForswornFaction` + `VampireFaction`), the two-stage score picks one primary, sets a "mixed" badge, and lists the second group as a secondary category. The SPID generator can include the NPC in either category's lines (user setting: "secondary categories receive distributions: yes/no").

2. **Guards that change sides.** City guards exist as parallel Imperial and Stormcloak base records (`GuardWhiterunImperial*` / `GuardWhiterunSons*`, `GuardRiftenImperialBarracksPost` / `GuardRiftenSonsBarracksPost`), and the civil war enables one set or the other. Both are classified as **Guards › <Hold>** with alignment tags. Both are in `CWImperialFaction` or `CWSonsFaction`, so faction alone would make them soldiers. The `IsGuardFaction` penalty on Soldiers (§3.3) prevents that.

3. **Templated actors that inherit the class (or not).**
   - With **Use Stats** set, the class comes from the template. If the template is an LVLN, the class is a distribution (e.g. `EncClassBanditMelee` 0.6 / `EncClassBanditMissile` 0.2 / `EncClassBanditWizard` 0.2 for `LvlBanditMeleeAny`-style mixed lists, verify the shares). The role is then reported as "Mixed" and the NPC goes to the group's most likely role with conf_role < 0.75, so it becomes a suggestion. Better: add a **"Mixed/Any"** role or display the role as "varies".
   - **Silver Hand** (`LvlSilverhandMissile`) templates `LCharBanditMissile` but has its own `SilverHandFaction`. If "Use Factions" is on, the bandit faction leaks in, and the Silver Hand faction would then come from a different mechanism (verify in xEdit). The `SilverHandFaction` penalty on Bandits handles both cases.
   - **Partial inheritance:** a mod record may have "Use Traits" on (race and voice from an LVLN) but its own factions. Evaluate each data group by its own flag (§3.2). Never assume all-or-nothing.
   - **Template cycles or missing masters:** stop at depth 8, flag "unresolved template", and classify from the record's own data with r × 0.7.

4. **Children.** Detect children by child race (decisive) or class `Child` or child voice. SPID's own rule is `IsChild()` or race EditorID contains `RaceChild`. Children are a primary category (D1/D2). They are **excluded from all generated outfit/armor/weapon distributions by default**: every generated line gets `-C`, as in the community configs (`-U/-C`). Vampire child `BretonRaceChildVampire` (Babette) goes to Children with a Vampire tag, not to Vampires. Modded child races (e.g. RS Children) are caught by the `RaceChild` substring and by the "race has the child flag" check (verify the RACE data flag), plus the voice type.

5. **Followers.** `PotentialFollowerFaction` 0005C84D is the static marker. `CurrentFollowerFaction` 0005C84E is CK-assigned at rank −1 (not hired) and changes at runtime. `PlayerFollowerFaction` 00084D1B and `DismissedFollowerFaction` 0005C84C are runtime state. An offline tool reads only base records, so **"currently following"** must not be a category. If needed, SPID's `T` (teammate) trait can target it at runtime. Hirelings (`PotentialHireling` 000BCC9A + `Hireling*CrimeFaction`) and housecarls (`PlayerHousecarlFaction` 000A2C8D) are follower subtypes. Modded followers often lack vanilla factions (see Example 3 and the RTR custom list), so allow EditorID lists.

6. **Spouse candidates.** `PotentialMarriageFaction` 00019809 is an overlay tag (O4), excluded by `MarriageExcludedFaction` 00047A01. Lydia is in `PotentialFollowerFaction`, `PotentialMarriageFaction`, `PlayerHousecarlFaction` and `HousecarlWhiterunCrimeFaction` (UESP), so she gets primary = Followers › Housecarls and tags Spouse, Follower, Unique, Hold = Whiterun. Spouse-only shopkeepers keep their job leaf. After marriage, vanilla spouses join `ServicesSpouse<City><Role>` factions at runtime, so ignore those for static classification.

7. **Dawnguard factions.** Volkihar is `Dawnguard.esm|003376 DLC1VampireFaction`, not vanilla `VampireFaction`. The Dawnguard are `…014217 DLC1DawnguardFaction` (plus `…010EC1 DLC1DawnguardExteriorGuardFaction`, which should **not** be classified as hold guards). Radiant disguised vampires (`DLC1RadiantDisguisedVampireFaction{Bard,Merchant,Pilgrim,Advisor}`) look like townsfolk: Vampire signals plus the Townsfolk-looking record give a "mixed" badge, and the primary should be Vampires. Snow Elves (`Dawnguard.esm|00377D SnowElfRace`) and Serana (`…0183A5 DLC1SeranaFaction`) are Unique with a Follower tag.

8. **Dragonborn factions.** Reavers use separate `DLC2LChar*` lists and `DLC2EncBandit*` NPCs. Treat them as Bandits (G5, or G1–G4 with a Solstheim tag). Miraak cultists use `DLC2CultistFaction`. Skaal, Raven Rock, Tel Mithryn and Thirsk use the N leaves. Rieklings (`DLC2RieklingRace`) are not `ActorTypeNPC`, so they are hidden by default. Raven Rock guards use their own guard and crime factions (E11).

9. **CC/AE content — general.** CC plugins are `.esm`/`.esl` (ESL-flagged, 12-bit local IDs), so always key by plugin + local ID. NND's config shows which CC files carry NPCs: `ccasvsse001-almsivi.esm`, `ccBGSSSE001-Fish.esm`, `cctwbsse001-puzzledungeon.esm`, `ccbgssse067-daedinv.esm`, `ccBGSSSE025-AdvDSGS.esm`, `cceejsse005-cave.esm`. Ship a small built-in override table for known CC NPCs and update it as content is verified.

10. **Saints & Seducers (`ccbgssse025-advdsgs.esm`).** It adds "Saints" and "Seducers" bandit camps (bandit-leader journals, cage keys), named NPCs Kinthal, Svarig and Staada, summonable Golden Saints and Dark Seducers, and Elytra pets ([UESP](https://en.uesp.net/wiki/Skyrim:Saints_%26_Seducers)). Handling:
    - Its bandits should land in Bandits if they template vanilla `LChar Bandit*` lists or carry `BanditFaction`. If they use CC-specific factions/LVLNs (verify in xEdit), rely on EditorID/name tokens and add built-in overrides.
    - Summoned Saints and Seducers are Summonable, so they go to Q3 and are excluded (SPID trait `-S`).
    - Kinthal and Svarig go to Unique (P1/P2), or to Bandits › Chiefs if they are camp leaders (verify).
    - Elytra are creatures, so they are hidden.

11. **Fishing (`ccBGSSSE001-Fish.esm`).** Viriya (`ccBGSSSE001-Fish.esm|0008F6`) is Essential, class Citizen, and in `JobMerchantFaction`, `PotentialFollowerFaction`, `RiftenFisheryFaction`, `CrimeFactionRift` and `TownRiftenFaction` (UESP). Primary = Townsfolk › Fishers (fishery faction plus the CC role, via the built-in rule "`RiftenFisheryFaction` → Fishers" ranked above `JobMerchantFaction`). Tags: Follower, Essential, Hold = Rift. Swims-In-Deep-Water also goes to Fishers. Fish/creature records added by the CC (NND lists names such as Fangtusk and Snippy) are not `ActorTypeNPC`, so they are hidden.

12. **Innkeepers without the job faction.** Hulda has no `JobInnkeeperFaction` and class Pawnbroker, but does have `ServicesWhiterunBanneredMare`. Treat "faction with vendor data whose EditorID contains `Inn`" (e.g. `Services*Inn*`, `*BanneredMare`) as Innkeeper evidence at 0.6. This is why `Services*` factions should be parsed for vendor flags, not only matched by name.

13. **`FavorJobs*` factions are about what an NPC *pays for*, not what they *do*.** Hulda is in `FavorJobsChopWoodFaction` because she buys firewood. Keep these at secondary weight (0.45), and for Chop Wood lower still (0.2).

14. **Named generic NPCs and the Unique flag.** NND's config documents that many named NPCs lack the Unique flag and some uniques have generic names. P1/P2 therefore also use evidence "has a proper name that doesn't match any generic-name token list" (≈0.3), and Unique stays an overlay rather than a primary category.

15. **Placed-reference dependency.** Hold and location for NPCs without crime factions (Winterhold/Morthal townsfolk, modded NPCs) can be derived by scanning persistent REFRs (cell → location → hold). This is optional and expensive; when it is skipped, hold = "unknown". SPID's own `Location` form filter checks `GetEditorLocation`, which matches this approach.

16. **Mods that edit vanilla NPCs.** Classify the **winning override** in the load order (the record the game uses), but keep the override key on the **master** record (`Skyrim.esm|0136B8`), so a user's correction survives switching an NPC-overhaul mod on and off.

17. **Generated-line safety defaults.** Every category-to-SPID line generated by the tool should default to `ActorTypeNPC` plus `-C` (children), `-S` (summonable) and, for outfits on generic categories, `-U` (uniques), as popular configs do. The user can opt specific uniques back in by name.
