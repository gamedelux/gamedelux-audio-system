/* GAS-OBS-Plugin: holt die Ausgänge des GameDeLux Audio System (Stream, VOD, Recording, Chat Mic,
 * AUX 1–5) als Audioquelle in OBS – ohne virtuellen Audiotreiber.
 *
 * gdl-host schreibt jeden Ausgang in einen gemeinsamen Speicherbereich (gas_feed_shm.h). Diese Quelle
 * liest ihn in einem eigenen Thread und reicht die Samples mit Zeitstempel an OBS weiter.
 *
 * Die libobs-Funktionen werden zur Laufzeit aus der bereits geladenen obs.dll geholt. Dadurch braucht
 * das Plugin keine Import-Bibliothek einer bestimmten OBS-Version und läuft mit OBS 30 und neuer.
 *
 * SPDX-License-Identifier: GPL-3.0-or-later */

#include <obs-module.h>

#include <windows.h>

#include <stddef.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <wchar.h>

#include "gas_feed_shm.h"

/* Nur die stabile, seit OBS 30 unveränderte API; Version, mit der OBS das Plugin akzeptiert. */
#define GAS_OBS_MIN_API MAKE_SEMANTIC_VERSION(30, 0, 0)
#define GAS_OBS_SOURCE_ID "gas_audio_source"

/* --- Modul ------------------------------------------------------------------------------------ */

static obs_module_t *gas_module;
MODULE_EXPORT void obs_module_set_pointer(obs_module_t *module);
void obs_module_set_pointer(obs_module_t *module) { gas_module = module; }
obs_module_t *obs_current_module(void) { return gas_module; }
MODULE_EXPORT uint32_t obs_module_ver(void);
uint32_t obs_module_ver(void) { return GAS_OBS_MIN_API; }

/* --- libobs zur Laufzeit ---------------------------------------------------------------------- */

typedef void (*fn_register_source_s)(const struct obs_source_info *, size_t);
typedef void (*fn_output_audio)(obs_source_t *, const struct obs_source_audio *);
typedef const char *(*fn_data_get_string)(obs_data_t *, const char *);
typedef void (*fn_data_set_default_string)(obs_data_t *, const char *, const char *);
typedef obs_properties_t *(*fn_properties_create)(void);
typedef obs_property_t *(*fn_properties_add_list)(obs_properties_t *, const char *, const char *, enum obs_combo_type,
						    enum obs_combo_format);
typedef size_t (*fn_property_list_add_string)(obs_property_t *, const char *, const char *);
typedef obs_property_t *(*fn_properties_add_text)(obs_properties_t *, const char *, const char *, enum obs_text_type);
typedef uint64_t (*fn_gettime_ns)(void);
typedef void (*fn_blog)(int, const char *, ...);

static struct {
	fn_register_source_s register_source_s;
	fn_output_audio output_audio;
	fn_data_get_string data_get_string;
	fn_data_set_default_string data_set_default_string;
	fn_properties_create properties_create;
	fn_properties_add_list properties_add_list;
	fn_property_list_add_string property_list_add_string;
	fn_properties_add_text properties_add_text;
	fn_gettime_ns gettime_ns;
	fn_blog blog;
} obs;

static bool load_obs_api(void)
{
	HMODULE m = GetModuleHandleW(L"obs.dll");
	if (!m)
		return false;
#define GAS_LOAD(field, name)                                            \
	obs.field = (void *)GetProcAddress(m, name);                     \
	if (!obs.field)                                                  \
		return false;
	GAS_LOAD(register_source_s, "obs_register_source_s")
	GAS_LOAD(output_audio, "obs_source_output_audio")
	GAS_LOAD(data_get_string, "obs_data_get_string")
	GAS_LOAD(data_set_default_string, "obs_data_set_default_string")
	GAS_LOAD(properties_create, "obs_properties_create")
	GAS_LOAD(properties_add_list, "obs_properties_add_list")
	GAS_LOAD(property_list_add_string, "obs_property_list_add_string")
	GAS_LOAD(properties_add_text, "obs_properties_add_text")
	GAS_LOAD(gettime_ns, "os_gettime_ns")
	GAS_LOAD(blog, "blog")
#undef GAS_LOAD
	return true;
}

/* --- Ausgänge --------------------------------------------------------------------------------- */

static const struct {
	const char *id;
	const char *label;
} gas_feeds[] = {
	{"stream", "Stream (Mischung für den Livestream)"},
	{"vod", "VOD (Stream ohne Musik)"},
	{"recording", "Recording"},
	{"chatmic", "Chat Mic"},
	{"auxout1", "AUX 1 OUT"},
	{"auxout2", "AUX 2 OUT"},
	{"auxout3", "AUX 3 OUT"},
	{"auxout4", "AUX 4 OUT"},
	{"auxout5", "AUX 5 OUT"},
};

static bool known_feed(const char *id)
{
	if (strcmp(id, "selftest") == 0) /* nur für tests/obs (läuft neben einem echten GAS-Host) */
		return true;
	for (size_t i = 0; i < sizeof(gas_feeds) / sizeof(gas_feeds[0]); ++i)
		if (strcmp(gas_feeds[i].id, id) == 0)
			return true;
	return false;
}

/* --- Quelle ----------------------------------------------------------------------------------- */

#define GAS_CHUNK 480          /* 10 ms je Übergabe an OBS */
#define GAS_LATENCY_FRAMES 960 /* Start 20 ms hinter dem Host: Puffer gegen Taktschwankungen */

struct gas_source {
	obs_source_t *source;
	HANDLE thread;
	HANDLE stop;
	CRITICAL_SECTION lock; /* schützt wanted */
	char wanted[32];       /* gewählter Ausgang (Thread liest unter lock) */
	/* nur Lese-Thread */
	char current[32];
	HANDLE map;
	gas_feed_shm *shm;
	int64_t read_pos;
	bool synced;
	ULONGLONG next_try;
	float left[GAS_CHUNK], right[GAS_CHUNK];
};

static void close_feed(struct gas_source *s)
{
	if (s->shm) {
		UnmapViewOfFile(s->shm);
		s->shm = NULL;
	}
	if (s->map) {
		CloseHandle(s->map);
		s->map = NULL;
	}
	s->synced = false;
}

static bool open_feed(struct gas_source *s)
{
	wchar_t name[96];
	_snwprintf(name, sizeof(name) / sizeof(name[0]), L"%ls%hs", GAS_SHM_PREFIX, s->current);
	name[sizeof(name) / sizeof(name[0]) - 1] = 0;
	HANDLE map = OpenFileMappingW(FILE_MAP_READ | FILE_MAP_WRITE, FALSE, name);
	if (!map)
		return false; /* GAS läuft (noch) nicht */
	gas_feed_shm *p = (gas_feed_shm *)MapViewOfFile(map, FILE_MAP_READ | FILE_MAP_WRITE, 0, 0, sizeof(gas_feed_shm));
	if (!p) {
		CloseHandle(map);
		return false;
	}
	if (p->magic != GAS_SHM_MAGIC || p->version != GAS_SHM_VERSION || p->capacity != GAS_SHM_FRAMES ||
	    p->channels != GAS_SHM_CHANNELS || p->sample_rate == 0) {
		UnmapViewOfFile(p);
		CloseHandle(map);
		return false;
	}
	s->map = map;
	s->shm = p;
	s->synced = false;
	obs.blog(LOG_INFO, "[gas-obs] Verbunden mit GAS-Ausgang '%s' (%u Hz)", s->current, p->sample_rate);
	return true;
}

static void pump(struct gas_source *s)
{
	gas_feed_shm *p = s->shm;
	const ULONGLONG now = GetTickCount64();
	InterlockedExchange64(&p->reader_tick_ms, (LONG64)now);

	const int64_t host_tick = InterlockedCompareExchange64(&p->host_tick_ms, 0, 0);
	if (host_tick == 0 || now - (ULONGLONG)host_tick > GAS_SHM_HOST_TIMEOUT_MS) {
		s->synced = false; /* Host steht oder ist beendet: nichts ausgeben, OBS zeigt Stille */
		return;
	}
	const int64_t write_pos = InterlockedCompareExchange64(&p->write_pos, 0, 0);
	if (!s->synced || write_pos < s->read_pos || write_pos - s->read_pos > (int64_t)(GAS_SHM_FRAMES / 2)) {
		s->read_pos = write_pos > GAS_LATENCY_FRAMES ? write_pos - GAS_LATENCY_FRAMES : 0;
		s->synced = true;
	}
	const uint32_t rate = p->sample_rate;
	while (write_pos - s->read_pos >= GAS_CHUNK) {
		const uint64_t mask = GAS_SHM_FRAMES - 1;
		for (uint32_t i = 0; i < GAS_CHUNK; ++i) {
			const size_t at = (size_t)(((uint64_t)s->read_pos + i) & mask) * 2;
			s->left[i] = p->data[at];
			s->right[i] = p->data[at + 1];
		}
		/* Zeitstempel: so weit in der Vergangenheit, wie der Chunk hinter dem Host liegt */
		const uint64_t behind = (uint64_t)(write_pos - s->read_pos);
		struct obs_source_audio a;
		memset(&a, 0, sizeof(a));
		a.data[0] = (const uint8_t *)s->left;
		a.data[1] = (const uint8_t *)s->right;
		a.frames = GAS_CHUNK;
		a.speakers = SPEAKERS_STEREO;
		a.format = AUDIO_FORMAT_FLOAT_PLANAR;
		a.samples_per_sec = rate;
		a.timestamp = obs.gettime_ns() - behind * 1000000000ull / rate;
		obs.output_audio(s->source, &a);
		s->read_pos += GAS_CHUNK;
	}
}

static DWORD WINAPI reader_thread(LPVOID param)
{
	struct gas_source *s = param;
	while (WaitForSingleObject(s->stop, 5) == WAIT_TIMEOUT) {
		char wanted[32];
		EnterCriticalSection(&s->lock);
		memcpy(wanted, s->wanted, sizeof(wanted));
		LeaveCriticalSection(&s->lock);
		if (strcmp(wanted, s->current) != 0) {
			close_feed(s);
			memcpy(s->current, wanted, sizeof(s->current));
			s->next_try = 0;
		}
		if (!s->shm) {
			const ULONGLONG now = GetTickCount64();
			if (now < s->next_try || !open_feed(s)) {
				if (now >= s->next_try)
					s->next_try = now + 500;
				continue;
			}
		}
		pump(s);
	}
	close_feed(s);
	return 0;
}

static const char *gas_get_name(void *unused)
{
	(void)unused;
	return "GAS Audio (GameDeLux Audio System)";
}

static void gas_update(void *data, obs_data_t *settings)
{
	struct gas_source *s = data;
	const char *id = obs.data_get_string(settings, "feed");
	if (!id || !known_feed(id))
		id = "stream";
	EnterCriticalSection(&s->lock);
	strncpy(s->wanted, id, sizeof(s->wanted) - 1);
	s->wanted[sizeof(s->wanted) - 1] = 0;
	LeaveCriticalSection(&s->lock);
}

static void *gas_create(obs_data_t *settings, obs_source_t *source)
{
	struct gas_source *s = calloc(1, sizeof(*s));
	if (!s)
		return NULL;
	s->source = source;
	InitializeCriticalSection(&s->lock);
	strcpy(s->wanted, "stream");
	gas_update(s, settings);
	s->stop = CreateEventW(NULL, TRUE, FALSE, NULL);
	s->thread = s->stop ? CreateThread(NULL, 0, reader_thread, s, 0, NULL) : NULL;
	if (!s->thread) {
		obs.blog(LOG_ERROR, "[gas-obs] Lese-Thread konnte nicht starten");
		if (s->stop)
			CloseHandle(s->stop);
		DeleteCriticalSection(&s->lock);
		free(s);
		return NULL;
	}
	return s;
}

static void gas_destroy(void *data)
{
	struct gas_source *s = data;
	SetEvent(s->stop);
	WaitForSingleObject(s->thread, INFINITE);
	CloseHandle(s->thread);
	CloseHandle(s->stop);
	DeleteCriticalSection(&s->lock);
	free(s);
}

static void gas_defaults(obs_data_t *settings)
{
	obs.data_set_default_string(settings, "feed", "stream");
}

static obs_properties_t *gas_properties(void *unused)
{
	(void)unused;
	obs_properties_t *props = obs.properties_create();
	obs_property_t *list =
		obs.properties_add_list(props, "feed", "GAS-Ausgang", OBS_COMBO_TYPE_LIST, OBS_COMBO_FORMAT_STRING);
	for (size_t i = 0; i < sizeof(gas_feeds) / sizeof(gas_feeds[0]); ++i)
		obs.property_list_add_string(list, gas_feeds[i].label, gas_feeds[i].id);
	obs.properties_add_text(props, "hint",
				"Holt den gewählten Ausgang direkt aus GAS, ohne virtuelles Audiogerät. "
				"Was dort ankommt, legst du in GAS mit den Schnellknöpfen (STR, VOD, A1 …) fest. "
				"GAS muss laufen; startet es später, verbindet sich die Quelle von selbst.",
				OBS_TEXT_INFO);
	return props;
}

MODULE_EXPORT const char *obs_module_name(void);
const char *obs_module_name(void) { return "GAS Audio"; }
MODULE_EXPORT const char *obs_module_description(void);
const char *obs_module_description(void)
{
	return "Ausgänge des GameDeLux Audio System als Audioquelle, ohne Treiber";
}

bool obs_module_load(void)
{
	if (!load_obs_api())
		return false;
	struct obs_source_info info;
	memset(&info, 0, sizeof(info));
	info.id = GAS_OBS_SOURCE_ID;
	info.type = OBS_SOURCE_TYPE_INPUT;
	info.output_flags = OBS_SOURCE_AUDIO;
	info.get_name = gas_get_name;
	info.create = gas_create;
	info.destroy = gas_destroy;
	info.get_defaults = gas_defaults;
	info.get_properties = gas_properties;
	info.update = gas_update;
	/* Nur bis "update" übergeben: diese Felder gibt es in jeder OBS-Version ab 30 an derselben Stelle. */
	obs.register_source_s(&info, offsetof(struct obs_source_info, update) + sizeof(info.update));
	obs.blog(LOG_INFO, "[gas-obs] GAS-Audioquelle geladen");
	return true;
}
