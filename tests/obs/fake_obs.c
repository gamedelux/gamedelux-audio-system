/* Attrappe von obs.dll für den Plugin-Test: zeichnet Registrierung und Audio auf. */
#include <obs-module.h>
#include <windows.h>
#include <stdarg.h>
#include <stdio.h>
#include <string.h>

__declspec(dllexport) struct obs_source_info g_info;
__declspec(dllexport) size_t g_info_size;
__declspec(dllexport) float g_left[48000 * 4];
__declspec(dllexport) volatile LONG g_frames;
__declspec(dllexport) uint64_t g_first_ts, g_last_ts;
__declspec(dllexport) char g_feed[32] = "stream";

__declspec(dllexport) void obs_register_source_s(const struct obs_source_info *info, size_t size)
{
	memset(&g_info, 0, sizeof(g_info));
	memcpy(&g_info, info, size);
	g_info_size = size;
}
__declspec(dllexport) void obs_source_output_audio(obs_source_t *s, const struct obs_source_audio *a)
{
	(void)s;
	if (a->format != AUDIO_FORMAT_FLOAT_PLANAR || a->speakers != SPEAKERS_STEREO) return;
	if (g_frames == 0) g_first_ts = a->timestamp;
	g_last_ts = a->timestamp;
	const float *l = (const float *)a->data[0];
	for (uint32_t i = 0; i < a->frames && g_frames < 48000 * 4; ++i) g_left[g_frames++] = l[i];
}
__declspec(dllexport) const char *obs_data_get_string(obs_data_t *d, const char *n) { (void)d; (void)n; return g_feed; }
__declspec(dllexport) void obs_data_set_default_string(obs_data_t *d, const char *n, const char *v) { (void)d; (void)n; (void)v; }
__declspec(dllexport) obs_properties_t *obs_properties_create(void) { return (obs_properties_t *)1; }
__declspec(dllexport) obs_property_t *obs_properties_add_list(obs_properties_t *p, const char *a, const char *b, enum obs_combo_type t, enum obs_combo_format f) { (void)p;(void)a;(void)b;(void)t;(void)f; return (obs_property_t *)1; }
__declspec(dllexport) size_t obs_property_list_add_string(obs_property_t *p, const char *a, const char *b) { (void)p;(void)a;(void)b; return 0; }
__declspec(dllexport) obs_property_t *obs_properties_add_text(obs_properties_t *p, const char *a, const char *b, enum obs_text_type t) { (void)p;(void)a;(void)b;(void)t; return (obs_property_t *)1; }
__declspec(dllexport) uint64_t os_gettime_ns(void) { LARGE_INTEGER c, f; QueryPerformanceCounter(&c); QueryPerformanceFrequency(&f); return (uint64_t)((double)c.QuadPart * 1e9 / (double)f.QuadPart); }
__declspec(dllexport) void blog(int lvl, const char *fmt, ...) { va_list a; va_start(a, fmt); printf("[blog %d] ", lvl); vprintf(fmt, a); printf("\n"); va_end(a); }
