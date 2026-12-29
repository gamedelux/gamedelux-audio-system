/*++
GDL Audio Studio – virtuelle Kabel im Treiber.

Was GDL Studio auf einer Einspeisung abspielt ("GDL Stream Feed", Wiedergabe, 16 Bit Stereo 48 kHz),
liefert das zugehörige Aufnahmegerät ("GDL Stream", 32 Bit Stereo 48 kHz) an Programme wie OBS
oder Discord aus. Zwischen beiden liegt je ein Ringpuffer (200 ms, Ganzzahl, kein Fließkomma im
Kernel). Läuft die Einspeisung nicht, liefert das Aufnahmegerät Stille.
Aufrufbar bis DISPATCH_LEVEL (Positions-Timer der WaveRT-Streams).
--*/
#ifndef _GDLVAD_GDLCABLE_H_
#define _GDLVAD_GDLCABLE_H_

#include <ntddk.h>

// Rolle eines Wave-Streams im Kabel.
typedef enum _GDL_CABLE_ROLE { GdlCableNone = 0, GdlCableFeed, GdlCableCapture } GDL_CABLE_ROLE;

NTSTATUS GdlCableInitialize();   // DriverEntry (PASSIVE_LEVEL)
VOID     GdlCableCleanup();      // DriverUnload (PASSIVE_LEVEL)

// Ordnet einen Wave-Filter (Name aus ENDPOINT_MINIPAIR::WaveName) einem Kabel zu; -1 = kein Kabel.
LONG GdlCableLookup(_In_opt_ PCWSTR WaveName, _Out_ GDL_CABLE_ROLE* Role);

// Einspeisung: Bytes aus dem DMA-Puffer der Wiedergabe (PCM16 Stereo) übernehmen.
VOID GdlCableWritePcm16(_In_ LONG Cable, _In_reads_bytes_(Bytes) const UCHAR* Data, _In_ ULONG Bytes);

// Aufnahme: Bytes in den DMA-Puffer der Aufnahme schreiben (PCM32 Stereo); fehlende Daten → Stille.
VOID GdlCableReadPcm32(_In_ LONG Cable, _Out_writes_bytes_(Bytes) UCHAR* Data, _In_ ULONG Bytes);

// Einspeisung beginnt/endet: Puffer leeren, damit keine alten Reste ausgeliefert werden.
VOID GdlCableReset(_In_ LONG Cable);

#endif
