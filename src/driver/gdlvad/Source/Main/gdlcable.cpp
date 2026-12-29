/*++
GDL Audio Studio – virtuelle Kabel im Treiber (siehe gdlcable.h).
--*/
#include "gdlcable.h"
#include "gdl_cables.h"

#define GDL_CABLE_TAG       'baCG'
#define GDL_CABLE_CHANNELS  2
#define GDL_CABLE_FRAMES    9600   // 200 ms bei 48 kHz: Obergrenze der Latenz zwischen Einspeisung und Aufnahme

typedef struct _GDL_CABLE
{
    KSPIN_LOCK  Lock;
    LONG*       Samples;     // GDL_CABLE_FRAMES * GDL_CABLE_CHANNELS, links ausgerichtetes 32-Bit-PCM
    ULONG       ReadFrame;
    ULONG       Fill;        // Frames im Puffer
} GDL_CABLE;

static GDL_CABLE g_Cables[GDL_CABLE_COUNT];

NTSTATUS GdlCableInitialize()
{
    for (ULONG i = 0; i < GDL_CABLE_COUNT; ++i)
    {
        KeInitializeSpinLock(&g_Cables[i].Lock);
        g_Cables[i].Samples = (LONG*)ExAllocatePool2(POOL_FLAG_NON_PAGED,
            sizeof(LONG) * GDL_CABLE_FRAMES * GDL_CABLE_CHANNELS, GDL_CABLE_TAG);  // ExAllocatePool2 nullt den Speicher
        if (g_Cables[i].Samples == NULL)
        {
            GdlCableCleanup();
            return STATUS_INSUFFICIENT_RESOURCES;
        }
        g_Cables[i].ReadFrame = 0;
        g_Cables[i].Fill = 0;
    }
    return STATUS_SUCCESS;
}

VOID GdlCableCleanup()
{
    for (ULONG i = 0; i < GDL_CABLE_COUNT; ++i)
    {
        if (g_Cables[i].Samples != NULL)
        {
            ExFreePoolWithTag(g_Cables[i].Samples, GDL_CABLE_TAG);
            g_Cables[i].Samples = NULL;
        }
    }
}

LONG GdlCableLookup(_In_opt_ PCWSTR WaveName, _Out_ GDL_CABLE_ROLE* Role)
{
    *Role = GdlCableNone;
    if (WaveName == NULL) return -1;
    UNICODE_STRING name;
    RtlInitUnicodeString(&name, WaveName);
    for (ULONG i = 0; i < GDL_CABLE_COUNT; ++i)
    {
        UNICODE_STRING feed, cap;
        RtlInitUnicodeString(&feed, g_GdlCableFeeds[i]);
        RtlInitUnicodeString(&cap, g_GdlCableCaptures[i]);
        if (RtlEqualUnicodeString(&name, &feed, FALSE)) { *Role = GdlCableFeed; return (LONG)i; }
        if (RtlEqualUnicodeString(&name, &cap, FALSE)) { *Role = GdlCableCapture; return (LONG)i; }
    }
    return -1;
}

VOID GdlCableReset(_In_ LONG Cable)
{
    if (Cable < 0 || Cable >= GDL_CABLE_COUNT) return;
    GDL_CABLE* c = &g_Cables[Cable];
    KIRQL irql;
    KeAcquireSpinLock(&c->Lock, &irql);
    c->ReadFrame = 0;
    c->Fill = 0;
    KeReleaseSpinLock(&c->Lock, irql);
}

VOID GdlCableWritePcm16(_In_ LONG Cable, _In_reads_bytes_(Bytes) const UCHAR* Data, _In_ ULONG Bytes)
{
    if (Cable < 0 || Cable >= GDL_CABLE_COUNT || Data == NULL) return;
    GDL_CABLE* c = &g_Cables[Cable];
    if (c->Samples == NULL) return;
    const SHORT* in = (const SHORT*)Data;
    ULONG frames = Bytes / (sizeof(SHORT) * GDL_CABLE_CHANNELS);
    KIRQL irql;
    KeAcquireSpinLock(&c->Lock, &irql);
    for (ULONG f = 0; f < frames; ++f)
    {
        if (c->Fill == GDL_CABLE_FRAMES)
        {
            // Voll: ältesten Frame verwerfen, damit die Latenz begrenzt bleibt.
            c->ReadFrame = (c->ReadFrame + 1) % GDL_CABLE_FRAMES;
            --c->Fill;
        }
        ULONG w = (c->ReadFrame + c->Fill) % GDL_CABLE_FRAMES;
        c->Samples[w * 2]     = (LONG)in[f * 2] * 65536;
        c->Samples[w * 2 + 1] = (LONG)in[f * 2 + 1] * 65536;
        ++c->Fill;
    }
    KeReleaseSpinLock(&c->Lock, irql);
}

VOID GdlCableReadPcm32(_In_ LONG Cable, _Out_writes_bytes_(Bytes) UCHAR* Data, _In_ ULONG Bytes)
{
    if (Data == NULL) return;
    if (Cable < 0 || Cable >= GDL_CABLE_COUNT || g_Cables[Cable].Samples == NULL)
    {
        RtlZeroMemory(Data, Bytes);
        return;
    }
    GDL_CABLE* c = &g_Cables[Cable];
    LONG* out = (LONG*)Data;
    ULONG frames = Bytes / (sizeof(LONG) * GDL_CABLE_CHANNELS);
    KIRQL irql;
    KeAcquireSpinLock(&c->Lock, &irql);
    ULONG avail = min(frames, c->Fill);
    for (ULONG f = 0; f < avail; ++f)
    {
        out[f * 2]     = c->Samples[c->ReadFrame * 2];
        out[f * 2 + 1] = c->Samples[c->ReadFrame * 2 + 1];
        c->ReadFrame = (c->ReadFrame + 1) % GDL_CABLE_FRAMES;
    }
    c->Fill -= avail;
    KeReleaseSpinLock(&c->Lock, irql);
    if (avail < frames) RtlZeroMemory(out + avail * 2, (frames - avail) * sizeof(LONG) * GDL_CABLE_CHANNELS);
    // Rest-Bytes (kein ganzer Frame) ebenfalls nullen
    ULONG tail = Bytes - frames * sizeof(LONG) * GDL_CABLE_CHANNELS;
    if (tail) RtlZeroMemory(Data + (Bytes - tail), tail);
}
