ScriptName Form Hidden
; STUB, NOT THE OFFICIAL SOURCE. Written for the Skyrim SPID Patch Generator from
; the public API signatures. It declares only what the SSPG_ scripts call, so they
; can be syntax-checked on any platform. Never compile release .pex files against
; these stubs: use the real Creation Kit, SKSE64 and PO3 Papyrus Extender sources.

Int Function GetFormID() native
String Function GetName() native
Function RegisterForSingleUpdate(Float afInterval) native

Event OnInit()
EndEvent

Event OnUpdate()
EndEvent
