ScriptName PO3_SKSEFunctions Hidden
; STUB, NOT THE OFFICIAL SOURCE. Written for the Skyrim SPID Patch Generator from
; the public API signatures. It declares only what the SSPG_ scripts call, so they
; can be syntax-checked on any platform. Never compile release .pex files against
; these stubs: use the real Creation Kit, SKSE64 and PO3 Papyrus Extender sources.

Actor[] Function GetActorsByProcessingLevel(Int aiLevel) global native
Actor[] Function GetPlayerFollowers() global native
Actor Function GetCommandingActor(Actor akActor) global native
Alias[] Function GetRefAliases(ObjectReference akRef) global native
Form[] Function AddItemsOfTypeToArray(ObjectReference akRef, Int aiFormType, Bool abNoEquipped = True, Bool abNoFavorited = False, Bool abNoQuestItem = False) global native
String Function GetFormModName(Form akForm, Bool abLastModified) global native
String Function GetFormEditorID(Form akForm) global native
String Function IntToString(Int aiValue, Bool abHex) global native
