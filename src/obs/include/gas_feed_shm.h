/* Gemeinsamer Speicher zwischen gdl-host (schreibt) und dem GAS-OBS-Plugin bzw. der App (lesen).
 *
 * Je öffentlichem Ausgang (Stream, VOD, Recording, Chat Mic, AUX 1–5) legt der Host einen Bereich
 * "Local\GameDeLuxAudio.Feed.<name>" an. Darin liegt ein Ringpuffer mit Stereo-Samples (float,
 * verschränkt L/R, 48 kHz). Der Host schreibt die Samples und setzt danach write_pos (Anzahl aller je
 * geschriebenen Frames). Leser merken sich ihre eigene Position und holen ab, was dazwischen liegt.
 *
 * Kein Treiber, keine Sperren: ein Schreiber, beliebig viele Leser. Liegt ein Leser mehr als einen
 * halben Ring zurück, springt er nach vorn (die alten Daten sind dann schon überschrieben).
 * Gilt für C (OBS-Plugin) und C++ (Host). */
#ifndef GAS_FEED_SHM_H
#define GAS_FEED_SHM_H

#include <stdint.h>

#define GAS_SHM_MAGIC 0x46534147u /* "GASF" */
#define GAS_SHM_VERSION 1u
#define GAS_SHM_CHANNELS 2u
#define GAS_SHM_FRAMES 32768u /* Zweierpotenz, rund 0,68 s bei 48 kHz */
#define GAS_SHM_PREFIX L"Local\\GameDeLuxAudio.Feed."

typedef struct gas_feed_shm {
    uint32_t magic;       /* GAS_SHM_MAGIC, zuletzt gesetzt: erst dann ist der Bereich gültig */
    uint32_t version;     /* GAS_SHM_VERSION */
    uint32_t sample_rate; /* Hz */
    uint32_t channels;    /* GAS_SHM_CHANNELS */
    uint32_t capacity;    /* GAS_SHM_FRAMES */
    uint32_t reserved0;
    /* Je auf 64 Byte ausgerichtet, damit Schreiber und Leser sich keine Cache-Zeile teilen. */
    uint8_t pad0[40];
    volatile int64_t write_pos;    /* Frames insgesamt, nach den Daten gesetzt (Interlocked) */
    volatile int64_t host_tick_ms; /* GetTickCount64() beim letzten Schreiben: Host lebt */
    uint8_t pad1[48];
    volatile int64_t reader_tick_ms; /* GetTickCount64() des letzten Lesers: OBS liest gerade */
    uint8_t pad2[56];
    float data[GAS_SHM_FRAMES * GAS_SHM_CHANNELS];
} gas_feed_shm;

/* Kein Host-Lebenszeichen seit so vielen Millisekunden: Leser geben Stille aus. */
#define GAS_SHM_HOST_TIMEOUT_MS 1000
/* Leser gilt nach so vielen Millisekunden ohne Lebenszeichen als weg. */
#define GAS_SHM_READER_TIMEOUT_MS 2000

#endif
