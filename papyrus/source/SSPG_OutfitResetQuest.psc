ScriptName SSPG_OutfitResetQuest extends Quest
{Skyrim SPID Patch Generator - outfit reset tool.

Refreshes the outfits of NPCs that wear clothes distributed by the generated
SPID patch. For every eligible actor in the loaded area it:
  1. removes loose armour that came from a managed outfit plugin (never quest
     items, never everything - RemoveAllItems is deliberately not used),
  2. calls SetOutfit(EmptyOutfit) and then SetOutfit(<the actor's own outfit>)
     so the engine and SPID re-equip the distributed outfit,
  3. remembers the actor in ProcessedActors so the reset runs only once,
  4. writes every step to the user log "SSPG_OutfitReset".

Passes run when the quest starts, when a cell finishes loading (powerofthree's
Papyrus Extender event) and when the player casts the "Refresh outfits nearby"
lesser power.

Requires SKSE64 and powerofthree's Papyrus Extender.}

; ---------------------------------------------------------------------------
; Configuration. The app fills these through the quest's script properties.
; ---------------------------------------------------------------------------

FormList Property ManagedOutfits Auto
{Outfits created by the generated patch. Actors whose own outfit is in this
list are always treated as managed.}

FormList Property ManagedArmor Auto
{Armour pieces that belong to the managed outfits. Loose copies of these are
removed before the outfit is re-applied.}

String[] Property ManagedPluginNames Auto
{File names of the outfit plugins the patch distributes from (for example
"MyOutfits.esp"). Loose armour whose form comes from one of these plugins is
removed before the outfit is re-applied.}

FormList Property ProcessedActors Auto
{Runtime list of actors that were already reset. Makes the reset idempotent.
Leave it empty in the plugin; the script fills it.}

FormList Property RaceInvalidArmor Auto
{Armour/race combinations the app found to have no model. Each entry is a
FormList whose first form is the armour and whose other forms are the races
it cannot be seen on. Only used by the post-run report.}

Outfit Property EmptyOutfit Auto
{An outfit with no items. Setting it first forces the engine to re-equip the
real outfit afterwards.}

Faction Property CurrentFollowerFaction Auto
{Skyrim.esm CurrentFollowerFaction (0x0005C84E). Used to recognise followers.}

Spell Property RefreshPower Auto
{The "Refresh outfits nearby" lesser power. Given to the player when the
quest starts if GivePowerToPlayer is True.}

Bool Property GivePowerToPlayer = True Auto
{When True (default) the player learns the lesser power when the quest starts.}

Bool Property IncludeFollowers = False Auto
{When False (default) the player's followers are never touched.}

Bool Property IncludeEssential = False Auto
{When False (default) essential and protected NPCs are skipped.}

Bool Property IncludeUnique = True Auto
{When False, unique (named) NPCs are skipped.}

Bool Property OnlyManagedActors = True Auto
{When True (default) an actor is only reset if it carries managed armour or
its own outfit is a managed outfit. Vanilla-dressed NPCs are left alone.}

Bool Property DryRun = False Auto
{When True nothing is changed; the log lists what would have been done.}

Bool Property ResetOnCellLoad = True Auto
{When True a pass runs every time a cell finishes loading.}

Bool Property WriteReport = True Auto
{When True the post-run report (empty or invisible body slots) is written
after each pass that changed at least one actor.}

Float Property SettleDelay = 0.5 Auto
{Seconds to wait after the reset before the report reads the worn items.}

String Property LogName = "SSPG_OutfitReset" AutoReadOnly
Int Property FormTypeArmor = 26 AutoReadOnly
Int Property ProcessingLevelHigh = 0 AutoReadOnly

; ---------------------------------------------------------------------------
; Runtime state.
; ---------------------------------------------------------------------------

Bool busy = False
Bool pending = False
Bool pendingForce = False
String pendingReason = ""

; ---------------------------------------------------------------------------
; Events.
; ---------------------------------------------------------------------------

Event OnInit()
	; Runs when the quest starts (new game, first load with the mod, or
	; "stopquest" followed by "startquest" in the console).
	PO3_Events_Form.RegisterForCellFullyLoaded(Self)
	If GivePowerToPlayer && RefreshPower && !Game.GetPlayer().HasSpell(RefreshPower)
		Game.GetPlayer().AddSpell(RefreshPower, False)
	EndIf
	SSPG_OutfitReport.Log(LogName, "Outfit reset quest started. DryRun=" + DryRun + ", IncludeFollowers=" + IncludeFollowers + ", IncludeEssential=" + IncludeEssential + ", IncludeUnique=" + IncludeUnique)
	RequestPass(False, "quest start")
EndEvent

Event OnCellFullyLoaded(Cell akCell)
	; powerofthree's Papyrus Extender event. Actors in the new cell are now
	; loaded, so they can be reset.
	If ResetOnCellLoad
		RequestPass(False, "cell loaded")
	EndIf
EndEvent

Event OnUpdate()
	Bool force = pendingForce
	String reason = pendingReason
	pendingForce = False
	pendingReason = ""
	RunPass(force, reason)
EndEvent

; ---------------------------------------------------------------------------
; Public API.
; ---------------------------------------------------------------------------

Function RequestPass(Bool abForce, String asReason)
	{Schedules a pass shortly after this call, so callers such as the magic
	effect return at once. abForce=True also resets actors that were already
	processed.}
	If abForce
		pendingForce = True
	EndIf
	If pendingReason == ""
		pendingReason = asReason
	EndIf
	RegisterForSingleUpdate(0.1)
EndFunction

Function ForgetProcessedActors()
	{Clears the processed list so every actor can be reset again.}
	If ProcessedActors
		ProcessedActors.Revert()
	EndIf
	SSPG_OutfitReport.Log(LogName, "Processed-actor list cleared.")
EndFunction

Function RunPass(Bool abForce, String asReason)
	{Runs one reset pass now. If a pass is already running the request is
	queued and runs right after it.}
	If busy
		pending = True
		If abForce
			pendingForce = True
		EndIf
		SSPG_OutfitReport.Log(LogName, "Pass requested (" + asReason + ") while another pass is running; it will run next.")
		Return
	EndIf
	busy = True
	RunPassNow(abForce, asReason)
	While pending
		Bool force = pendingForce
		pending = False
		pendingForce = False
		RunPassNow(force, "queued request")
	EndWhile
	busy = False
EndFunction

; ---------------------------------------------------------------------------
; Pass implementation.
; ---------------------------------------------------------------------------

Function RunPassNow(Bool abForce, String asReason)
	Actor[] actors = PO3_SKSEFunctions.GetActorsByProcessingLevel(ProcessingLevelHigh)
	If actors == None || actors.Length == 0
		SSPG_OutfitReport.Log(LogName, "Pass (" + asReason + "): no loaded actors.")
		Return
	EndIf

	Actor[] followers = PO3_SKSEFunctions.GetPlayerFollowers()
	Bool[] changed = Utility.CreateBoolArray(actors.Length, False)
	Int resetCount = 0
	Int skippedCount = 0
	Int i = 0

	SSPG_OutfitReport.Log(LogName, "Pass (" + asReason + ") started: " + actors.Length + " loaded actors, force=" + abForce + ", dryRun=" + DryRun + ".")

	While i < actors.Length
		Actor target = actors[i]
		String skipReason = GetSkipReason(target, followers, abForce)
		If skipReason != ""
			skippedCount += 1
			; "already processed" is the common case; keep the log readable.
			If skipReason != "already processed" && skipReason != "player"
				SSPG_OutfitReport.Log(LogName, "Skip " + SSPG_OutfitReport.Describe(target) + ": " + skipReason + ".")
			EndIf
		ElseIf ResetActor(target)
			changed[i] = True
			resetCount += 1
		Else
			skippedCount += 1
		EndIf
		i += 1
	EndWhile

	SSPG_OutfitReport.Log(LogName, "Pass (" + asReason + ") finished: " + resetCount + " reset, " + skippedCount + " skipped.")

	If WriteReport && resetCount > 0
		Utility.Wait(SettleDelay)
		SSPG_OutfitReport.ReportActors(actors, changed, RaceInvalidArmor, LogName)
	EndIf
EndFunction

String Function GetSkipReason(Actor akActor, Actor[] akFollowers, Bool abForce)
	{Returns "" when the actor may be reset, otherwise a short reason.}
	If akActor == None
		Return "no actor"
	EndIf
	If akActor == Game.GetPlayer()
		Return "player"
	EndIf
	If akActor.IsDead()
		Return "dead"
	EndIf
	If akActor.IsChild()
		Return "child"
	EndIf
	If akActor.IsDisabled() || !akActor.Is3DLoaded()
		Return "not loaded"
	EndIf
	If akActor.IsCommandedActor() || PO3_SKSEFunctions.GetCommandingActor(akActor) != None
		Return "summoned or commanded"
	EndIf
	If !IncludeFollowers && IsFollower(akActor, akFollowers)
		Return "follower"
	EndIf
	Alias[] aliases = PO3_SKSEFunctions.GetRefAliases(akActor)
	If aliases != None && aliases.Length > 0
		Return "used by a quest (alias)"
	EndIf
	ActorBase base = akActor.GetLeveledActorBase()
	If base == None
		Return "no base"
	EndIf
	If !IncludeEssential && (akActor.IsEssential() || base.IsProtected())
		Return "essential or protected"
	EndIf
	If !IncludeUnique && base.IsUnique()
		Return "unique"
	EndIf
	If akActor.IsOnMount()
		Return "mounted"
	EndIf
	If !abForce && ProcessedActors && ProcessedActors.HasForm(akActor)
		Return "already processed"
	EndIf
	Return ""
EndFunction

Bool Function IsFollower(Actor akActor, Actor[] akFollowers)
	If akActor.IsPlayerTeammate()
		Return True
	EndIf
	If CurrentFollowerFaction && akActor.GetFactionRank(CurrentFollowerFaction) >= 0
		Return True
	EndIf
	If akFollowers != None && akFollowers.Find(akActor) >= 0
		Return True
	EndIf
	Return False
EndFunction

Bool Function IsManagedArmor(Form akItem)
	{True when the armour belongs to a managed outfit or a managed plugin.}
	If akItem == None
		Return False
	EndIf
	If ManagedArmor && ManagedArmor.HasForm(akItem)
		Return True
	EndIf
	If ManagedPluginNames == None || ManagedPluginNames.Length == 0
		Return False
	EndIf
	String plugin = PO3_SKSEFunctions.GetFormModName(akItem, False)
	If plugin == ""
		Return False
	EndIf
	; Papyrus string comparison ignores case, which matches plugin names.
	Return ManagedPluginNames.Find(plugin) >= 0
EndFunction

Bool Function ResetActor(Actor akActor)
	{Resets one actor. Returns True when the actor was changed.}
	ActorBase base = akActor.GetLeveledActorBase()
	; SPID keeps the plugin-defined outfit on the base and applies its own
	; outfit on top. Setting the base outfit again resumes SPID's outfit.
	Outfit targetOutfit = base.GetOutfit(False)
	If targetOutfit == None
		SSPG_OutfitReport.Log(LogName, "Skip " + SSPG_OutfitReport.Describe(akActor) + ": the NPC has no default outfit.")
		Return False
	EndIf
	If EmptyOutfit == None
		SSPG_OutfitReport.Log(LogName, "Cannot reset " + SSPG_OutfitReport.Describe(akActor) + ": the EmptyOutfit property is not set.")
		Return False
	EndIf

	; Loose armour only: equipped and unequipped, but never quest items
	; (abNoQuestItem = True) and never anything outside the managed plugins.
	Form[] armour = PO3_SKSEFunctions.AddItemsOfTypeToArray(akActor, FormTypeArmor, False, False, True)
	Int armourCount = 0
	If armour != None
		armourCount = armour.Length
	EndIf
	Bool[] removable = Utility.CreateBoolArray(armourCount + 1, False)
	Int managedCount = 0
	Int j = 0
	While j < armourCount
		If IsManagedArmor(armour[j])
			removable[j] = True
			managedCount += 1
		EndIf
		j += 1
	EndWhile

	If OnlyManagedActors && managedCount == 0 && !(ManagedOutfits && ManagedOutfits.HasForm(targetOutfit))
		; Nothing of ours on this NPC. Leave it as it is.
		Return False
	EndIf

	Int removed = 0
	Int k = 0
	While k < armourCount
		If removable[k]
			Int count = akActor.GetItemCount(armour[k])
			If count > 0
				If DryRun
					SSPG_OutfitReport.Log(LogName, "[dry run] Would remove " + count + " x " + SSPG_OutfitReport.Describe(armour[k]) + " from " + SSPG_OutfitReport.Describe(akActor) + ".")
				Else
					akActor.RemoveItem(armour[k], count, True, None)
				EndIf
				removed += count
			EndIf
		EndIf
		k += 1
	EndWhile

	If DryRun
		SSPG_OutfitReport.Log(LogName, "[dry run] Would re-apply outfit " + SSPG_OutfitReport.Describe(targetOutfit) + " to " + SSPG_OutfitReport.Describe(akActor) + ".")
		Return False
	EndIf

	; Two calls on purpose: setting the outfit the actor already has can be a
	; no-op or leave the actor naked. The empty outfit forces a real change.
	akActor.SetOutfit(EmptyOutfit, False)
	akActor.SetOutfit(targetOutfit, False)

	If ProcessedActors
		ProcessedActors.AddForm(akActor)
	EndIf
	SSPG_OutfitReport.Log(LogName, "Reset " + SSPG_OutfitReport.Describe(akActor) + ": removed " + removed + " managed armour item(s), re-applied " + SSPG_OutfitReport.Describe(targetOutfit) + ".")
	Return True
EndFunction
