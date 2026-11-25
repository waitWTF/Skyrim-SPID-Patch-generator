ScriptName SSPG_OutfitReport Hidden
{Skyrim SPID Patch Generator - post-run outfit report and shared log helpers.

After a reset pass this checks what each processed actor is really wearing:
  - body slot (32, mask 0x4) empty: the NPC is naked,
  - worn armour without a third-person model for the actor's sex: invisible,
  - worn armour listed in the app's race-invalid list for the actor's race:
    invisible (Papyrus cannot read an armour addon's primary race, so the
    app supplies this result from its own static analysis),
  - hands (33, mask 0x8) and feet (37, mask 0x80) empty: informational.

Problem lines start with "REPORT" so the app can import them from the log.
All functions are global; this script is never attached to a form.}

Int Function SlotBody() global
	Return 0x00000004
EndFunction

Int Function SlotHands() global
	Return 0x00000008
EndFunction

Int Function SlotFeet() global
	Return 0x00000080
EndFunction

; ---------------------------------------------------------------------------
; Logging.
; ---------------------------------------------------------------------------

Function Log(String asLogName, String asMessage) global
	{Writes one line to the user log Logs/Script/User/<asLogName>.0.log and
	falls back to the main Papyrus log when the user log cannot be opened.}
	If !Debug.TraceUser(asLogName, asMessage)
		Debug.OpenUserLog(asLogName)
		If !Debug.TraceUser(asLogName, asMessage)
			Debug.Trace("[" + asLogName + "] " + asMessage)
		EndIf
	EndIf
EndFunction

String Function Describe(Form akForm) global
	{Readable name for the log: display name, editor ID when available, and
	the hexadecimal form ID.}
	If akForm == None
		Return "<none>"
	EndIf
	String text = akForm.GetName()
	ObjectReference ref = akForm as ObjectReference
	If ref
		text = ref.GetDisplayName()
	EndIf
	String editorId = PO3_SKSEFunctions.GetFormEditorID(akForm)
	If editorId != ""
		text = text + " (" + editorId + ")"
	EndIf
	Return text + " [" + PO3_SKSEFunctions.IntToString(akForm.GetFormID(), True) + "]"
EndFunction

; ---------------------------------------------------------------------------
; Report.
; ---------------------------------------------------------------------------

Int Function ReportActors(Actor[] akActors, Bool[] abInclude, FormList akRaceInvalid, String asLogName) global
	{Checks every actor whose matching abInclude entry is True and returns the
	number of problems found.}
	If akActors == None
		Return 0
	EndIf
	Int problems = 0
	Int checkedCount = 0
	Int i = 0
	While i < akActors.Length
		If abInclude != None && i < abInclude.Length && abInclude[i]
			problems += CheckActor(akActors[i], akRaceInvalid, asLogName)
			checkedCount += 1
		EndIf
		i += 1
	EndWhile
	Log(asLogName, "REPORT summary: " + checkedCount + " actor(s) checked, " + problems + " problem(s).")
	Return problems
EndFunction

Int Function CheckActor(Actor akActor, FormList akRaceInvalid, String asLogName) global
	{Checks one actor and returns the number of problems found.}
	If akActor == None || !akActor.Is3DLoaded()
		Return 0
	EndIf
	Bool female = akActor.GetLeveledActorBase().GetSex() == 1
	Race actorRace = akActor.GetRace()
	Int problems = 0

	Armor body = akActor.GetWornForm(SlotBody()) as Armor
	If body == None
		Log(asLogName, "REPORT naked: " + Describe(akActor) + " has nothing in the body slot (32).")
		problems += 1
	Else
		problems += CheckWornArmor(akActor, body, SlotBody(), "body (32)", female, actorRace, akRaceInvalid, asLogName)
	EndIf

	Armor hands = akActor.GetWornForm(SlotHands()) as Armor
	If hands == None
		Log(asLogName, "REPORT note: " + Describe(akActor) + " has nothing in the hands slot (33).")
	Else
		problems += CheckWornArmor(akActor, hands, SlotHands(), "hands (33)", female, actorRace, akRaceInvalid, asLogName)
	EndIf

	Armor feet = akActor.GetWornForm(SlotFeet()) as Armor
	If feet == None
		Log(asLogName, "REPORT note: " + Describe(akActor) + " has nothing in the feet slot (37).")
	Else
		problems += CheckWornArmor(akActor, feet, SlotFeet(), "feet (37)", female, actorRace, akRaceInvalid, asLogName)
	EndIf

	Return problems
EndFunction

Int Function CheckWornArmor(Actor akActor, Armor akArmor, Int aiSlotMask, String asSlotName, Bool abFemale, Race akRace, FormList akRaceInvalid, String asLogName) global
	If !HasModelFor(akArmor, aiSlotMask, abFemale)
		Log(asLogName, "REPORT invisible: " + Describe(akActor) + " wears " + Describe(akArmor) + " in the " + asSlotName + " slot, but it has no model for this sex.")
		Return 1
	EndIf
	If IsRaceInvalid(akArmor, akRace, akRaceInvalid)
		Log(asLogName, "REPORT invisible: " + Describe(akActor) + " wears " + Describe(akArmor) + " in the " + asSlotName + " slot, but it has no model for race " + Describe(akRace) + ".")
		Return 1
	EndIf
	Return 0
EndFunction

Bool Function HasModelFor(Armor akArmor, Int aiSlotMask, Bool abFemale) global
	{True when at least one armour addon covering the slot has a third-person
	model for the given sex.}
	Int count = akArmor.GetNumArmorAddons()
	Int i = 0
	While i < count
		ArmorAddon addon = akArmor.GetNthArmorAddon(i)
		If addon && Math.LogicalAnd(addon.GetSlotMask(), aiSlotMask) != 0
			If addon.GetModelPath(False, abFemale) != ""
				Return True
			EndIf
		EndIf
		i += 1
	EndWhile
	Return False
EndFunction

Bool Function IsRaceInvalid(Armor akArmor, Race akRace, FormList akRaceInvalid) global
	{Looks the armour up in the app's race-invalid list. Each entry is a
	FormList: first the armour, then the races it has no model for.}
	If akRaceInvalid == None || akRace == None
		Return False
	EndIf
	Int count = akRaceInvalid.GetSize()
	Int i = 0
	While i < count
		FormList entry = akRaceInvalid.GetAt(i) as FormList
		If entry && entry.GetAt(0) == akArmor && entry.HasForm(akRace)
			Return True
		EndIf
		i += 1
	EndWhile
	Return False
EndFunction
