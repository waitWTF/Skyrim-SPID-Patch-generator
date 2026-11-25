# 05 – UX patterns for a novice-first SPID outfit tool

**Status:** research, 2026-11-24. Read-only web study. Nexus Mods pages return HTTP 403 to automated
fetches, so the Nexus descriptions below come from search-result snippets and community posts,
not from reading the full page. Every claim about a Nexus tool should be re-checked by hand before
it goes into PLAN.md. Screenshot URLs marked ✅ were checked and return HTTP 200 (checked 2026-11-24).

**Who we design for:** someone who has installed mods with a mod manager. They have never opened
xEdit and don't know what a FormID, keyword or `_DISTR.ini` is. Their goal fits in one sentence:
*"give the farmers and hunters these outfits, and bandit archers sometimes get this one."*

---

## 1. Source-by-source study

### 1.1 EasyNPC (NPC appearance merger)

- Nexus: https://www.nexusmods.com/skyrimspecialedition/mods/52313
- Source and wiki: https://github.com/focustense/easymod and https://github.com/focustense/easymod/wiki
- Screenshots ✅:
  - Profile: https://raw.githubusercontent.com/wiki/focustense/easymod/images/easynpc/screenshots/profile-general.png
  - NPC grid: https://raw.githubusercontent.com/wiki/focustense/easymod/images/easynpc/screenshots/profile-npc-grid.png
  - Filters: https://raw.githubusercontent.com/wiki/focustense/easymod/images/easynpc/screenshots/profile-filters.png
  - Annotated Build page: https://raw.githubusercontent.com/wiki/focustense/easymod/images/easynpc/screenshots/build-annotated.png
  - Post-build checker: https://raw.githubusercontent.com/wiki/focustense/easymod/images/easynpc/screenshots/post-build.png

**What it does:** this is the closest analogue to our app. There is a **Profile** screen with three parts. On the left is an NPC grid, with a filter box under every column header; the filters stack. In the middle is a **"mugshot lineup"**, one face-preview tile per mod that edits the selected NPC, and a green check marks the chosen tile. Next to it is a **plugin list** that shows the same choice in technical form, and the two stay in sync. A separate **Build** page shows "build health" *before* anything is written. It has a nav panel, summary groups (NPCs / Plugins / Alerts / Output), a **stability indicator**, and a Build button that is **disabled when there are critical issues**. The alerts are tiered: Critical issues (they block the build), NPC conflicts, Missing assets, Other issues ("generally safe to ignore") and **Suppressed warnings** (ones the user chose to ignore permanently). A **Post-Build Checker** checks the live load order before you play, and it "will not change any records, or write any files unless you tell it to".

**Good for novices**
- **Visual-first choice:** you pick a *face*, not a plugin. The technical list sits beside it for experts. For us that means picking an *outfit picture/name*, with the EditorID/FormID available but secondary.
- **Warnings sit on the thing they're about.** Text such as "Mod not installed", "Mod disabled" or "Plugin not loaded" appears under the affected tile, and hovering a status icon always explains it.
- **Plain-language reframing of jargon.** The wiki says *"the best way to understand 'default plugin' is 'everything but the visual appearance'"* and says "face plugin" is better thought of as "appearance plugin". We should rename things the same way.
- **A pre-flight page with severity tiers**, and the action stays disabled only for truly blocking issues. "Suspicious masters" is presented as *"merely a suggestion"*, so it doesn't sound like an accusation.
- **Autosave plus explicit export.** Every change is saved, and Export/Import exist *for backups and sharing* only.
- **Filters for "show me only the interesting ones"**, such as Modded, Missing Mods and Conflicts, plus a "Show non-conflicting overrides" toggle.

**Bad for novices**
- It still assumes you know about base records vs overrides ("take the time to learn the difference"). The wiki even has a callout box telling novices to go learn it.
- The grid's columns are *Base Plugin*, *Editor ID* and *Form ID*, which is an expert's mental model. Some warnings only make sense once you know the mugshot folder naming rules.
- The filter named "Conflicts" changed meaning between versions. Labels must stay stable.

### 1.2 Synthesis (Mutagen patcher runner)

- Docs: https://mutagen-modding.github.io/Synthesis/ · Typical usage: https://mutagen-modding.github.io/Synthesis/Typical-Usage
- Auto-generated settings UI: https://mutagen-modding.github.io/Synthesis/devs/User-Input
- Screenshots ✅: https://mutagen-modding.github.io/Synthesis/images/showcase.gif · https://mutagen-modding.github.io/Synthesis/images/patcher-settings.png · also `patcher-browser.png` and `running-pipeline.gif` in the same folder.

**What it does:** you add patchers from a **Browse** list or a git URL, put them into **groups** (one output plugin per group), and run a pipeline. Click a patcher to see its details or errors. Each patcher's settings appear in a form generated by reflection, or in JSON files. There is per-profile output configuration.

**Good:** the **browse-and-add catalogue** of ready-made patchers. **Groups that map 1:1 to output files** (a good model for our "builds"). Each step has its own status and **errors attached to the step that produced them**. The generated settings forms mean every patcher looks consistent.

**Bad:** generated forms expose raw types (FormKey pickers, lists of strings) with little explanation. The UI is full of developer terms ("versioning", "Mutagen version", "nuget"). Settings live in two places (in-app or JSON) depending on the patcher, and resetting means "delete the settings folder". The novice has no preview of *what* a patcher will change.

### 1.3 xEdit (SSEEdit) conflict views

- Docs, conflict detection chapter: https://tes5edit.github.io/docs/5-conflict-detection-and-resolution.html
- Screenshots ✅: e.g. https://tes5edit.github.io/docs/img/image062.jpg (others are `image054.jpg` to `image114.jpg` in the same folder)

**What it does:** the navigation tree is on the left, and the plugin names change colour after "Apply Filter". The record view is on the right, with **one column per plugin and the winner in the rightmost column**. Messages appear at the bottom. Colours encode state on two axes: background = conflict state, text = override state. For example, yellow bg + green text = override without conflict, red bg + red text = conflict loser, and grey text = identical to master. A **Legend** button explains the colours.

**Good (for experts):** the side-by-side columns, **"winner on the right"** ordering, and an explicit legend. The idea of "identical to master" (greyed out, i.e. "this change does nothing") is valuable. We can grey out rules that end up doing nothing.

**Bad (for novices):** two colour axes at once (bg and text) is hard to decode and not colour-blind safe. Nothing is in plain words. Editing a record in place is dangerous, and saving is a modal checklist of plugins. **Lesson:** keep the *columns-side-by-side* idea for comparisons, but use words and icons, never colour alone.

### 1.4 Wrye Bash

- General readme: https://wrye-bash.github.io/docs/Wrye%20Bash%20General%20Readme.html
- Advanced readme (Bashed Patch, Bash Tags, Installers tab): https://felesnoctis.github.io/wrye-bash-docedit/Mopy/Docs/Wrye%20Bash%20Advanced%20Readme.html

**What it does:** tabs for Installers (BAIN), Mods, Saves, INI edits and more. The **Bashed Patch** dialog is a list of patchers with checkboxes, and each patcher has sub-lists of sources. Bash Tags on plugins drive merging automatically. Installer rows carry colour and icon markers for state (v307 made the marker colours customisable).

**Good:** *"Tick what you want merged"* is very approachable: a checkbox per feature, with a description pane for whichever item is selected. Tags (automatic metadata) replace manual decisions. That maps to us auto-detecting outfits/NPC groups so the user doesn't have to classify them.

**Bad:** a very dense UI full of icons with unclear meaning. The readmes are huge HTML documents. The checkbox wall gives no preview of the result. Some menus hide important actions on right-click. **Lesson:** never put core actions behind right-click only.

### 1.5 Mod Organizer 2: left/right panes and conflict tabs

- Wiki: https://github.com/ModOrganizer2/modorganizer/wiki · "What's new" (conflict icons moved to their own column in 2.4.0): https://github-wiki-see.page/m/ModOrganizer2/modorganizer/wiki/What's-new
- STEP guide: https://stepmodifications.org/wiki/Guide:Mod_Organizer · Third-party walkthrough of the Conflicts tab: https://tkrrptd.github.io/dusty-roads/mo2/

**What it does:** the left pane is the **mod list** (priority order, drag to reorder), with a Flags/Conflicts column showing lightning-bolt icons for winning, losing or mixed. The right pane has tabs: Plugins (load order), Archives, **Data** (the merged virtual file tree, showing which mod provides each file), Saves and Downloads. When you select a mod, the others are **highlighted** as the ones it overwrites or is overwritten by, in different colours. The mod's Information window has a **Conflicts** tab split into *Winning file conflicts / Losing file conflicts / Non-conflicting files*.

**Good:** the **two panes linked by selection**: pick a mod on the left and the related items on the right highlight. The plain "Winning / Losing / Not in conflict" grouping. The **Data tab answers "who wins for *this* file?"** from the result's point of view, which is exactly the question a novice asks ("what will *this* NPC wear?").

**Bad:** the flag icons are cryptic, and false positives such as two mods each shipping `readme.txt` cause alarm. Highlight colours only appear on selection and aren't explained. Conflict details are two clicks deep in a modal. **Lesson:** our "who wins" answer for an NPC must be visible in the NPC detail sidebar without a modal: "Wears: *Farm Clothes 03*, because of rule *Farmers – everyday*".

### 1.6 Existing SPID helpers and outfit managers

| Tool | Link | What it shows us |
|---|---|---|
| SPID itself (powerof3) | https://github.com/powerof3/Spell-Perk-Item-Distributor · Community reference: https://www.nexusmods.com/skyrimspecialedition/articles/6617 · STEP wiki: https://stepmodifications.org/wiki/SkyrimSE:Spell_Perk_Item_Distributor | You write `_DISTR.ini` lines by hand with positional `\|`-separated fields. Easy to get wrong, with no feedback until you're in game. |
| SPID GUI extension for *INI Writer* | https://www.nexusmods.com/skyrimspecialedition/mods/90427 · host app: https://arcturusforge.itch.io/ini-writer | A form-based line editor that "writes SPID files without needing to remember all of the special rules". User complaints: it is limited and **can't "sniff out the necessary data from your load order"**, and a "+" button bug left an empty split pane. **Lesson:** the editor must read the load order, so the user picks real NPCs and outfits instead of typing IDs. |
| SPID/KID/BOS Writer suite | https://www.nexusmods.com/skyrimspecialedition/mods/92043 | A separate writer for each framework, still organised around *file syntax*, not around user goals. |
| SPIDER (SPID Easy Resource) | https://www.nexusmods.com/skyrimspecialedition/mods/98177 (tutorial videos under `?tab=videos`) | Scans the mod folder for **existing** SPID content, checks and sorts it, and has a dedicated **Chance widget**. **Lesson:** show what other mods already distribute to the same NPCs (an MO2-style "who else touches this group"). |
| SPID outfit framework (keyword-based) | https://www.nexusmods.com/skyrimspecialedition/mods/70572 | A framework that makes SPID outfit files easier to write. It isn't a GUI, but it shows that people want **named presets for groups of NPCs**. |
| Outfit Manager (MCM) | https://www.nexusmods.com/skyrimspecialedition/mods/67159 | Changes an NPC's default and sleep outfit in game through the MCM. The author warns about conflicts with similar mods and about load-order-dependent MCM failures. |
| Simple NPC Outfit Manager | https://www.nexusmods.com/skyrimspecialedition/mods/15211 | Dialogue-driven, per NPC, and "does not edit vanilla records". Its successor adds **"reset to original"**, a feature users asked for. **Lesson:** every assignment needs a one-click "back to how it was". |
| Skyrim Outfit System SE Revived | https://www.nexusmods.com/skyrimspecialedition/mods/42162 | Per-NPC visual outfit swap. **Its page lists Dynamic Armor Variants as incompatible ("will crash")**, a known trap our warnings can mention. |
| Dynamic Armor Variants (Parapets) / DAV Extended | https://www.nexusmods.com/skyrimspecialedition/mods/65963 · https://www.nexusmods.com/skyrimspecialedition/mods/175181 | A framework for runtime armor-addon variants, not an assignment UI. It matters to us as a compatibility fact and as a source of "variants" that novices may confuse with outfits. |
| Quick Armor Rebalance compatibility notes | https://www.nexusmods.com/skyrimspecialedition/articles/7624 | Collects the DAV/outfit-system crash facts above. |

**SPID semantics our UI must hide** (confirm in the SPID research doc): chance is rolled *per line*, and when an outfit line applies, later outfit lines for that NPC are skipped. A Nexus community post found by search gives the consequence. The exact post wasn't readable because Nexus blocks fetches; the general reference is https://www.nexusmods.com/skyrimspecialedition/articles/6617. In short: listing three outfits at 30% each does **not** produce 30/30/30. A novice's "pick one of these with shares 50/30/20" therefore has to be **compiled** into a chain of per-line chances. Line *i* gets `share_i / (sum of shares from i to the end)`, so 50/30/20 becomes 50%, 60%, 100%. The user only ever sees the shares.

### 1.7 RimWorld: apparel policies and the Assign tab

- Assign tab: https://rimworldwiki.com/wiki/Assign (images on the page: `/images/thumb/f/ff/Mainmenu_assign.png`, `/images/thumb/5/57/Apparel_Policies.png`. rimworldwiki returns 403 to scripted requests, so open them in a browser.)
- Community tips: https://steamcommunity.com/app/294100/discussions/0/5756210821501047188

**What it does:** the **Assign** tab is a table with one row per colonist. Each policy type (apparel, food, drugs, reading, medicine, hostility response) is a column holding a **dropdown of named policies**. Defaults are named *Anything / Nudist / Worker / Soldier*. **Manage...** opens a policy editor: a list of policies on the left, and on the right a category tree of apparel with checkboxes plus hit-point and quality range sliders. Items the player put on by hand become **"forced"**, and a **Clear forced** button releases them. There is a Copy action for policies.

**Good — this is our core model:**
- **Separate the "what" (a named outfit policy) from the "who" (an assignment column).** Our "Outfits view" (the policies) and the "NPCs view / wizard" (the assignments) map onto it directly.
- **Named, copyable presets with sensible defaults.** Novices start from "Worker" and tweak it, never from a blank page.
- **A category tree with tri-state checkboxes** for choosing what's included.
- **Manual override is visible ("forced") and easy to undo ("Clear forced").** Our version: when a single NPC is set by hand, show "set by hand" and offer "follow group rules again".

**Bad:** the dropdowns only show policy names, so you can't see *what* "Worker" contains without opening Manage. There is no preview of "who would wear what" until the colonists go and change. Policy edits apply everywhere instantly with no undo.

### 1.8 The Sims (Create-a-Sim outfits)

- Overview (fan wiki, blocks scripts, open in a browser): https://sims.fandom.com/wiki/Create_a_Sim_(The_Sims_4)

**What it does:** each Sim has **outfit categories** (Everyday, Formal, Athletic, Sleep, Party, Swimwear, Hot/Cold Weather), each with several numbered slots. The game picks the category from context, and you edit a slot by clicking a big visual thumbnail of the Sim wearing it.

**Good:** **outfits are understood by occasion**, and the slots are visual with a live preview. That maps directly onto SPID-adjacent concepts (default outfit vs sleep outfit) and gives us the novice wording: "everyday clothes" / "sleepwear". The **random/shuffle button** shows that "sometimes" can be playful rather than mathematical.

**Bad:** no bulk assignment: you dress one Sim at a time, and that is the very pain we're removing.

### 1.9 Game loot-table editors (weighted drop tables)

- misode's Minecraft loot-table generator: https://misode.github.io/loot-table/
- Other builders that show live percentages: https://www.minecraftmaps.com/tools/loot-table-builder · https://wikily.gg/minecraft/tools/loot-table-builder · https://www.summerengine.com/free-tools/loot-table
- Weighted-loot write-up (Unity): https://rottencone83.itch.io/endless-encounters-dynamic-mission-loot-generator/devlog/982325/how-to-build-a-professional-weighted-loot-system-in-unity

**What they do:** each entry has an integer **weight**. The tool shows the **resulting percentage next to every entry** (weight ÷ total), and an **"empty" entry** represents "nothing drops". Some add a **roll simulator** ("roll 100 times") to show what really happens.

**Good:** *show the computed percent next to the raw input*. **"Nothing" is an explicit, visible entry**, which for us becomes "keeps their normal clothes". A simulator makes probability concrete.

**Bad:** raw weights (7, 13, 2) mean nothing to novices; the percent is the real signal. misode's generator mirrors the JSON tree one to one (pools → entries → functions → conditions), which is great for experts and impenetrable for novices. **Lesson:** let the novice edit *shares*, and hide the weights.

### 1.10 Email filter rule builders (Gmail, Outlook)

- Gmail: https://support.google.com/mail/answer/6579
- Outlook (classic and new): https://support.microsoft.com/topic/c24f5dea-9465-4df4-ad17-a50704d66c59 · Rules Wizard walkthrough (PDF): https://www.hunter.cuny.edu/it/it-services/repository/files/outlook-exchange-documents/Outlook%20-%20Creating%20Rules%20and%20Alerts.pdf/at_download/file

**What they do.** **Gmail:** you start from a *search*, see the matching mail behind the dialog, then choose "Create filter" and tick actions. The final checkbox, *"Also apply filter to N matching conversations"*, comes **with a count**. **Outlook Rules Wizard:** Step 1 is to tick conditions, then actions, then exceptions. Step 2, *"Edit the rule description"*, shows the rule as a **sentence with underlined blue blanks** ("Apply this rule after the message arrives from **people or public group** move it to the **specified** folder"). You click a blank to fill it in.

**Good — very relevant:**
- **The rule as a readable sentence with clickable blanks.** Our wizard summary: "**Farmers** and **Hunters** always get **Farm Clothes**; **Bandit archers** sometimes get **Hide Armor** (1 in 4)".
- **Who → what → except.** "Except" maps onto SPID exclusion filters ("…but not **Followers**").
- **A count before you commit** ("N matching"). Our equivalent: "This rule affects **214 NPCs**".
- **Start from a search, then turn it into a rule.** In our NPCs view, "Select these NPCs → Give them an outfit…" opens the wizard pre-filled.

**Bad:** Outlook's long checkbox list of 30+ conditions and its double-step dialog are overwhelming. Gmail's search operators (`from:`, `has:`) are jargon. Neither shows the *exact* list of matched items inside the rule dialog itself.

### 1.11 Zapier and IFTTT (if→then builders)

- Zapier filters and paths: https://help.zapier.com/hc/en-us/articles/8495925071757 · rule syntax: https://help.zapier.com/hc/en-us/articles/8496180919949
- IFTTT: https://ifttt.com/explore/new_to_ifttt (the create flow is at https://ifttt.com/create)

**What they do.** **IFTTT** shows one huge sentence, "**If This** then **That**", where each word is a big button. Then you pick a service and fill in its fields. **Zapier** is a vertical stack of step cards (Trigger → Action...). A *Filter* step says "Only continue if {field} {condition} {value}" with AND/OR groups. *Paths* split into branches. Each step has a **"Test step"** that shows the real sample data passing through.

**Good:** **a vertical stack of numbered steps, each collapsed into a one-line summary once done**, which suits our 4-step wizard. **Test with real data at every step** becomes, for us, "show 5 example NPCs who match". IFTTT's **giant two-blank sentence** is the friendliest possible entry point. Zapier separates "stop unless" (filter) from "branch" (paths), and we can reuse that: "Always gets" is unconditional, "Sometimes gets" is the branch.

**Bad:** Zapier's AND/OR group logic confuses people. Its help docs explain that "if any condition is negative, all line items must pass", which is a sign of how subtle it gets. **Lesson:** inside a single "Who?" step, use OR *within* a category (Farmers OR Hunters) and AND *across* categories (… AND female) by default, and say so in words.

### 1.12 Permission and role matrices (GitHub, Notion, Google Drive)

- GitHub repository roles: https://docs.github.com/en/organizations/managing-user-access-to-your-organizations-repositories/managing-repository-roles/repository-roles-for-an-organization
- Notion sharing: https://www.notion.com/help/sharing-and-permissions
- Google Drive sharing: https://support.google.com/drive/answer/2494822

**What they do.** **GitHub:** five named roles (Read / Triage / Write / Maintain / Admin) with a **role × capability matrix** in the docs, and you assign a role per person or team. **Notion:** a Share dialog listing people and groups, each with a **dropdown of access levels**, plus "inherited from parent page" hints. **Drive:** "People with access" (a person and a role dropdown) plus "General access" (Restricted / Anyone with link), with a **plain sentence underneath explaining the current state**.

**Good:**
- **Groups get a level, and individuals can override it, with the inheritance shown.** Our version: an NPC can be in "Farmers" (which gets Farm Clothes) *and* "Whiterun citizens" (which gets Whiterun Outfit). Show "inherited from: Farmers" and say which one wins.
- **A matrix view** (rows = NPC groups, columns = builds or slots such as everyday/sleep, cells = outfit) gives an at-a-glance overview, like RimWorld's Assign tab.
- **A plain sentence under the picker** ("Anyone on the internet with the link can view") becomes, for us, "214 NPCs will wear this unless another rule says otherwise".

**Bad:** inheritance that is hard to discover (Notion page trees), and role names whose meaning you must look up (Triage vs Maintain).

### 1.13 Diff and merge preview UIs (VS Code, GitHub Desktop)

- VS Code source control and diff: https://code.visualstudio.com/docs/sourcecontrol/overview · Merge editor: https://code.visualstudio.com/docs/sourcecontrol/merge-conflicts
- GitHub Desktop, reviewing changes: https://docs.github.com/en/desktop/making-changes-in-a-branch/committing-and-reviewing-changes-to-your-project-in-github-desktop

**What they do.** **VS Code** shows a side-by-side or inline diff with green and red line highlights and gutter markers. The 3-way merge editor has "Incoming / Current / Result" panes and **"Accept Current / Accept Incoming / Accept Both"** CodeLens buttons. **GitHub Desktop** has a **file list with checkboxes on the left** (choose what to include), the diff on the right, and a commit box at the bottom, all on one screen.

**Good:** the **file list with change badges (Added / Modified / Deleted)** and include checkboxes, with the diff beside it. **Accept-X buttons right next to a conflict** resolve it in one click.

**Bad:** a line diff of an INI file is still jargon to a novice. **Lesson:** use a **two-layer preview**. Layer 1 is the *people* diff: "**+38** NPCs get new clothes · **12** NPCs change outfit · **0** go back to vanilla", with examples. Layer 2, behind "Show file changes", is the GitHub Desktop-style file list plus the INI text diff for curious or expert users.

---

## 2. Patterns we adopt and why

| # | Pattern | Where it's from | Where it goes in our app | Why it helps a novice |
|---|---|---|---|---|
| 1 | Pick by picture and name; the technical list is secondary | EasyNPC mugshot lineup vs plugin list | Outfits view grid; outfit picker in "Always gets" / "Sometimes gets" | People recognise clothes, not EditorIDs |
| 2 | The rule shown as a sentence with clickable blanks | Outlook Rules Wizard Step 2; IFTTT "If This then That" | Wizard header and the "Check & save" summary; rule cards in the builds list | Reads like what they would have said; every blank is an obvious edit point |
| 3 | Who → what → except | Outlook conditions/actions/exceptions; Gmail | "Who?" step with an "…but not" row (followers, unique NPCs, children) | Exclusions are natural ("but not my followers") and map onto SPID's exclusion filters |
| 4 | A live count plus example matches while building the filter | Gmail "N matching conversations"; Zapier "Test step" | "Who?" step: "214 NPCs match · e.g. Lars, Sven, Hilde…" with a link to the full list | Proves the filter does what they meant before they go on |
| 5 | Vertical numbered steps that collapse into one-line summaries | Zapier editor | Wizard: Who? → Always gets → Sometimes gets → Check & save | Never lost; earlier answers stay visible and editable |
| 6 | Named, copyable presets with sensible defaults | RimWorld apparel policies (Anything/Worker/Soldier) | Starter rules ("Working folk", "Bandits", "Guards"); "Duplicate" on rules and builds | No blank-page paralysis |
| 7 | Separate "what" (outfit set) from "who" (assignment) | RimWorld Assign tab vs Manage editor | Outfits view (sets) vs NPCs view and wizard (assignment) | One outfit set can be reused for several groups and edited in one place |
| 8 | Assignment matrix: rows = groups, columns = slots, cells = dropdowns | RimWorld Assign tab; GitHub role matrix | Optional "Overview" tab on a build: groups × (Everyday / Sleep) | One-glance answer to "who wears what" |
| 9 | Category tree with tri-state checkboxes | RimWorld apparel filter; Wrye Bash patch list | NPCs view left tree ("Jobs › Farmers", "Bandits › Archers") and the "Who?" step | Bulk-select a whole family of NPCs without knowing about factions or keywords |
| 10 | Two panes linked by selection with highlighted relations | MO2 mod list ↔ Data/Plugins; xEdit tree ↔ record view | Selecting a rule highlights the affected NPCs; selecting an NPC highlights the rules that touch them | Makes cause and effect visible |
| 11 | A "who wins for this item" answer from the result's point of view | MO2 Data tab; xEdit "winner on the right" | NPC detail sidebar: "Wears **Farm Clothes 03** · from rule *Farmers – everyday* · overridden: *Whiterun citizens*" | Answers the real question ("why is Hilde wearing that?") without the jargon of conflicts |
| 12 | Status shown next to the object, with hover text | EasyNPC mugshot warnings and status icons | Warning chips on NPC rows, outfit cards and rule cards | Problems appear where they can be fixed |
| 13 | Tiered pre-flight check with a stability verdict; only blockers disable Save | EasyNPC Build page | "Check & save" step: Blocking / Should fix / FYI / Ignored | Stops real breakage without nagging; novices know what's safe to skip |
| 14 | Permanent "don't warn me about this again" with a visible count | EasyNPC suppressed warnings | Warning chip menu: "Ignore for this outfit"; a "3 ignored" link in the check step | Respects informed choices and keeps them reversible |
| 15 | Computed percent shown next to every chance input, and "nothing" as an explicit entry | Loot-table builders; Minecraft empty entries | "Sometimes gets": a "Keeps normal clothes" row is always present | Probability made concrete; avoids "why do some archers have nothing new?" |
| 16 | "Out of 100…" natural-frequency framing plus a roll simulator | Loot-table drop simulators | Weighted-chance bar and a "Roll a random camp" preview | Frequencies are easier to grasp than percentages |
| 17 | Visible manual override with one-click revert | RimWorld "forced" plus "Clear forced"; Simple Outfit System "reset to original" | NPC sidebar: "Set by hand" badge with "Follow group rules again" | Experimentation is safe |
| 18 | Inheritance hint: "from group X" | Notion and Drive sharing ("inherited") | NPC detail: each outfit line shows its source group | Explains surprising results |
| 19 | Plain-sentence consequence under a control | Google Drive general-access line | Under every chance and filter: "About 25 of 100 bandit archers will wear this" | Translates settings into outcomes |
| 20 | People diff first, file diff second, with checkbox include | GitHub Desktop file list; VS Code diff | "Check & save": NPC-level changes summary; "Show file changes" expands the INI diff | Novices see consequences; experts can still audit the text |
| 21 | One-click resolution buttons next to a conflict | VS Code merge "Accept Current/Incoming" | Overlapping-rule warning: [Keep Farmers rule] [Keep Citizens rule] [Mix: pick one at random] | Fixing becomes a choice, not a research task |
| 22 | Autosave plus explicit export for backups and sharing | EasyNPC profile export/import | Builds autosave; "Export build…" / "Import build…" | Nothing is lost; sharing is deliberate |
| 23 | Groups ↔ output files, one-to-one | Synthesis groups | One build = one distribution file (filename hidden; shown in Advanced) | Easy mental model: "a build is one thing I can turn on or off" |
| 24 | Browse and add from a catalogue | Synthesis patcher browser | "Add outfits from your mods" scan list grouped by mod, with thumbnails or icons | Discovery without typing IDs |
| 25 | Read-only post-check of the live setup | EasyNPC Post-Build Checker | "Check my game" button: rescans the load order and flags missing outfit mods or other SPID files touching the same groups (SPIDER-like) | Catches breakage after the user changes mods later |

---

## 3. Anti-patterns to avoid

1. **Typing IDs or raw syntax.** This is the main complaint about INI Writer's SPID extension: it "can't sniff out the data from your load order". Always pick from scanned data.
2. **Colour as the only signal.** xEdit's two-axis colours and MO2's lightning-bolt colours both do this. Always pair colour with an icon and a word, and make it colour-blind safe.
3. **Mirroring the file format in the UI.** misode's JSON-shaped tree and SPID writers that show one field per `|` segment both make this mistake. Model the UI on the user's sentence, not the file.
4. **Raw weights without a resulting percent.** Loot tables do this. Never show "weight 7"; show "about 1 in 4".
5. **Silent auto-rebalancing that rewrites choices the user made on purpose.** A chained-slider write-up reports it "inadvertently changing the allocations": https://blog.iseesystems.com/stella-ithink/a-better-chained-slider/. Locks, and an indication of what moved, are mandatory.
6. **Warnings without a fix.** "Mod not installed" with no next step. Every warning needs an action button or a "Why?" link.
7. **Blocking on fuzzy guesses.** EasyNPC deliberately *doesn't* block on "suspicious masters". Only block when the output would be invalid. Gender and body coverage guesses ("3 female farmers would be invisible") are *Should fix* with a [Fix for me] button, not blockers.
8. **Core actions on right-click only, or in dense icon toolbars.** Wrye Bash and xEdit do this.
9. **Two places for the same settings** (Synthesis: in-app vs JSON) and **"delete a folder to reset"**.
10. **Long checkbox walls of conditions** (Outlook step 1). Offer the five most common "who" categories first, with "More ways to choose…" behind a disclosure.
11. **Implicit AND/OR logic.** Zapier needs help docs to explain negative conditions. State the logic in words in the UI.
12. **Labels that change meaning between versions** (EasyNPC's "Conflicts" filter).
13. **Edits that apply everywhere instantly with no undo** (RimWorld policy edits). Use undo/redo and show the "this rule is used by 3 groups" impact before editing a shared outfit set.
14. **Writing to disk without a preview**, or overwriting existing files silently. Always diff first, and always back up.
15. **A first screen that only works if you already know the jargon** (EasyNPC's base record vs override callout). Teach through doing, and keep the terms in tooltips.

---

## 4. Copy guidance

### 4.1 Glossary: jargon → novice words

| Jargon (SPID / Creation Kit) | What we say in the UI | Notes |
|---|---|---|
| FormID / FormKey | *(hidden)*; in Advanced: "Game ID" | Shown only in the detail sidebar under "Technical details" |
| EditorID | "Internal name" | Shown in grey under the display name |
| Plugin / ESP / ESM / ESL | "Mod" (or "from *ModName*") | "Plugin file" only in Advanced |
| Load order | "Mod order" | Rarely needed |
| Keyword (on an NPC or an outfit) | "Tag" | e.g. "NPCs tagged *Hunter*" |
| Faction | "Group" (e.g. "Bandits group", "Whiterun guards group") | Show the faction's friendly name |
| Class (NPC class) | "Job" / "Fighting style" | "Bandit archers" = Bandit group + Archer style |
| Race | "Race" (Nord, Khajiit…) | Already familiar to players |
| Sex filter `M`/`F` | "Men" / "Women" | |
| Unique flag | "Named characters" | e.g. "…but not named characters" |
| Child / `C` | "Children" | |
| Level range | "Only at level X–Y" | Advanced |
| Outfit (OTFT) | "Outfit" | Already clear |
| Armor (ARMO) | "Clothing piece" / "Armor piece" | |
| ArmorAddon / ARMA | "Body model" | Only appears in warnings ("has no model for women") |
| LeveledItem (LVLI) | "Random pick list" | "This outfit has a random pick list inside it" |
| Default outfit | "Everyday clothes" | Sims-style occasion wording |
| Sleep outfit | "Sleepwear" | |
| Chance (`\|50`) | "Sometimes" / "About 1 in 2" | Never show a bare "50"; always "50 of 100" or "half" |
| Weighted outfit set | "Pick one at random" with shares | |
| Independent chances | "Each one on its own chance" | |
| Distribution / SPID rule line | "Rule" | |
| `_DISTR.ini` | "Distribution file", mostly hidden | The filename shows only in the save dialog and Advanced |
| Override / conflict | "Another rule also dresses these NPCs" | "Who wins" wording |
| Winner / loser | "Used" / "Not used (overridden by…)" | |
| Master / dependency | "Needs mod *X*" | |
| SPID | "Spell Perk Item Distributor (SPID)" on first mention, then "SPID" | Name it once in onboarding: "the mod that applies your rules in game" |
| Build / profile | "Build" (a saved set of rules = one distribution file) | Keep one term |
| Patch / output | "Save to game" / "Your distribution file" | |

### 4.2 Ten helper texts and empty states

1. **NPCs view, nothing selected:** "Pick a group on the left, like *Farmers* or *Bandits*, to see who's in it and what they wear."
2. **Outfits view, no mods scanned yet:** "We haven't looked at your mods yet. **Scan my mods** finds every outfit you have installed. Nothing is changed."
3. **Wizard, "Who?" with nothing chosen:** "Who should get new clothes? Tick one or more groups. You'll see how many people match before you go on."
4. **"Who?" with zero matches:** "No one matches all of these. Try removing *Women* or *Level 30+*, or choose 'any of these' instead of 'all of these'."
5. **"Always gets", empty:** "Optional. Pick an outfit everyone in this group will wear. Leave it empty if you only want 'sometimes' outfits."
6. **"Sometimes gets", helper under the mode switch:** "**Pick one at random**: each person gets exactly one of these, or keeps their normal clothes. **Each on its own chance**: every outfit is rolled separately (useful for extra items like hoods)."
7. **Safety warning (gender coverage):** "3 women in *Farmers* would be invisible in this outfit, because it only has a model for men. [Leave women out of this rule] [Pick another outfit for women] [Why?]"
8. **Overlap warning:** "*Hunters* also match your rule *Whiterun citizens*. Only one outfit can apply to each person. [Use Hunters rule] [Use Citizens rule] [Mix them randomly]"
9. **Check & save, all clear:** "Looks good. 214 people will get new clothes. Nothing else in your game changes. You can undo this any time by turning off this build."
10. **First launch, no builds yet:** "Dress up Skyrim in three steps: choose **who**, choose **what they wear**, then **check and save**. Start with an example: *Farmers wear farm clothes*."

Bonus: **Saved:** "Saved as a distribution file inside *SPID Outfits – My Build*. Turn this mod on in your mod manager, then start the game. Changes apply to people you haven't met yet. People you've already met keep their current clothes." (Confirm this save-baking behaviour in the SPID research doc. A community post says outfit distribution is baked into saves.)

---

## 5. Weighted-chance visualisation ("pick one at random")

### 5.1 The display: a stacked 100% bar plus a natural-frequency caption

```
Out of 100 bandit archers…
[■■■■■■■■■■■■■■■■■■■■■■■■■|■■■■■■■■■■■■■■■|■■■■■■■■■■|░░░░░░░░░░░░░░░░░░░░░░░░░]
 Hide Armor  50               Fur Armor  30     Studded 20  Keep normal clothes  0
```

- One horizontal bar, 100 units wide. Each segment shows the outfit's colour swatch (or thumbnail), its name, and an **integer count out of 100**.
- The caption reads "Out of 100 bandit archers…", using the *real* group noun from the "Who?" step. Below the bar: "≈ 107 of your 214 bandit archers will wear Hide Armor" (scale to the real match count, with an ≈ sign).
- **"Keep normal clothes" is always the last segment**, hatched or grey. It can be 0 but is never hidden (loot-table "empty entry" pattern).
- Optional strip of **100 figure icons** (an icon array, 10×10) as an alternative view for the very literal-minded. Icon arrays are a known way to explain risk to lay readers, and the toggle costs little.
- **"Roll a camp" button**: shows 12 random archers with the outfits they'd get. It makes randomness concrete (loot simulator pattern).
- Display integers that always sum to exactly 100 (largest-remainder rounding). Never show 33.3 + 33.3 + 33.3.
- What reaches the file is the compiled chained chance (see 1.6). In Advanced: "Written as: 50%, then 60%, then 100% (SPID rolls these in order)".

### 5.2 Interaction options compared

| Option | How it works | Pros | Cons | Verdict |
|---|---|---|---|---|
| **A. Draggable dividers on the bar** | Drag the boundary between two segments; only those two neighbours trade share (allocation-slider pattern, e.g. https://21st.dev/@dhxwhy/components/allocation-slider) | Always 100%; very direct; one gesture; no surprise changes elsewhere | Hard to move share between *non-adjacent* segments; tiny segments are hard to grab; weak for keyboard and screen-reader users on its own | **Primary for 2–4 outfits**, paired with C |
| **B. Independent sliders + "remaining" meter** | Each outfit has its own 0–100 slider; a meter shows "Total 120 of 100 – reduce by 20"; Save is blocked until the total is 100 | Fully predictable, nothing moves by itself | Pushes the arithmetic onto the novice; a blocked state is frustrating | Avoid as the default; acceptable in an "exact numbers" mode |
| **C. Linked sliders with proportional auto-rebalance plus locks** | Raising one slider takes the difference from all *unlocked* others in proportion to their size; 🔒 per row freezes a value; locked rows are skipped; if everything else is locked the slider stops at its max (clamped) | Always 100%; supports many outfits; precise and accessible (arrow keys, number entry) | Other values move without being touched, which can surprise (see the iSee chained-slider post: https://blog.iseesystems.com/stella-ithink/a-better-chained-slider/); needs clear feedback | **Primary list control**, with movement feedback (below) |
| **D. Round-robin or neighbour-only rebalance on a list** | Takes the change from the next row, or cycles through rows (Angular linked-slider example: https://www.bennadel.com/blog/3739-creating-linked-slider-inputs-constrained-to-a-given-total-in-angular-9-0-0-rc-5.htm) | Simple to implement | Arbitrary from the user's point of view ("why did the *next* one shrink?") | Avoid |
| **E. "Keep normal clothes" as the absorber** | Changing any outfit takes from or gives to the "Keep normal clothes" share first; only when that's 0 does it fall back to proportional C | Matches intent: "add a bit more Fur Armor" usually means "fewer unchanged archers"; outfits the user tuned stay put | When the absorber is 0 you need a fallback; if the user wants 0% unchanged the absorber does nothing | **Adopt as the first rule inside C** |
| **F. Integer weights ("tickets")** | The user types weights 1–10; percentages are computed | No sum constraint at all; easy to implement; the loot-table convention | Novices don't think in weights; changing one weight changes every displayed percent | Advanced or "expert numbers" mode only |
| **G. Presets** | Buttons: "Even split", "Mostly the first", "Rare extra" | Zero arithmetic | Coarse | **Adopt as shortcuts** above the bar |

### 5.3 Recommended behaviour

1. **Layout:** the stacked bar (display plus draggable dividers, option A) sits on top. Below it is a list with one row per outfit: a swatch, the name, a slider, a number field showing "out of 100", and a 🔒 toggle (option C). Last comes the "Keep normal clothes" row.
2. **Rebalance order when the user raises outfit X by Δ:**
   1. Take from **"Keep normal clothes"** first, unless it's locked (option E).
   2. Take the remainder **proportionally** from the other *unlocked* outfits (option C).
   3. If everything else is locked or at 0, **clamp** X and show "Unlock another outfit to give this one more".
   Lowering X gives the freed share to "Keep normal clothes" (the reverse of step 1), so lowering never inflates another outfit unexpectedly.
3. **Implicit locking:** when the user *types* an exact number, auto-lock that row and show the lock icon. Typing is a statement of intent. Dragging doesn't auto-lock.
4. **Movement feedback:** rows that changed as a side effect flash briefly and show a "−5" delta chip for about 2 s. An "Undo" toast appears after big automatic moves (≥10 points). This addresses the "inadvertent change" problem.
5. **Adding an outfit:** it starts with an even share taken from "Keep normal clothes" if possible, otherwise proportionally. **Removing** one returns its share to "Keep normal clothes".
6. **Keyboard and accessibility:** each slider is a real `role="slider"` with arrow keys in steps of 1 and Page Up/Down in steps of 10. Dividers are focusable too. The screen-reader text reads "Hide Armor, 50 out of 100 bandit archers".
7. **Presets row:** [Even split] [Mostly first] [Rare extra (10%)] [Reset].
8. **Independent-chances mode** ("each on its own chance") does **not** use the stacked bar, because the shares don't need to sum to 100. Use one small horizontal bar per outfit ("about 30 of 100 get a hood") plus a computed line: "About 9 of 100 get both". This avoids the classic misreading that independent chances add up.

### 5.4 Why this combination

- It keeps the invariant (always 100) without making the novice do arithmetic (it beats B and F).
- What moves on its own is predictable and explainable. "Keep normal clothes" absorbs changes first, which matches how people phrase the change, and locks protect deliberate numbers (it beats D).
- The bar gives the gestalt, and the list gives precision and accessibility. Neither one alone covers both.
- "Out of 100 <real group name>" plus "≈107 of your 214" ties the abstraction back to *their* game.
