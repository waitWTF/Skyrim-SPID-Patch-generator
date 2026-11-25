ScriptName Debug Hidden
; STUB, NOT THE OFFICIAL SOURCE. Written for the Skyrim SPID Patch Generator from
; the public API signatures. It declares only what the SSPG_ scripts call, so they
; can be syntax-checked on any platform. Never compile release .pex files against
; these stubs: use the real Creation Kit, SKSE64 and PO3 Papyrus Extender sources.

Function Trace(String asTextToPrint, Int aiSeverity = 0) global native
Bool Function OpenUserLog(String asLogName) global native
Bool Function TraceUser(String asUserLog, String asTextToPrint, Int aiSeverity = 0) global native
Function Notification(String asNotificationText) global native
