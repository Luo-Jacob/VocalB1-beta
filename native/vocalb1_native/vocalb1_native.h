#ifndef VOCALB1_NATIVE_H
#define VOCALB1_NATIVE_H

#include <stddef.h>
#include <stdint.h>
#include <wchar.h>

#ifdef __cplusplus
extern "C" {
#endif

#ifdef _WIN32
#  ifdef VOCALB1_NATIVE_EXPORTS
#    define VB1_API __declspec(dllexport)
#  else
#    define VB1_API __declspec(dllimport)
#  endif
#  define VB1_CALL __cdecl
#else
#  define VB1_API
#  define VB1_CALL
#endif

typedef struct Vb1SegmentInput {
    const wchar_t* wav_path;
    double beat_start;
    double beat_end;
    double src_pitch_semitone;
    double dst_pitch_semitone;
    double breath_gain;
    double formant_shift;
    double transition_beats;
    int32_t is_unvoiced;
    double oto_offset_ms;
    double oto_consonant_ms;
    double oto_cutoff_ms;
    double growl;
    int32_t is_legato;
} Vb1SegmentInput;

typedef void (VB1_CALL* vb1_progress_cb)(double progress, const char* message, void* user_data);

VB1_API int VB1_CALL vb1_get_version(char* out_buf, int buf_len);

VB1_API void VB1_CALL vb1_clear_wav_cache(void);

VB1_API int VB1_CALL vb1_get_wav_cache_hits(void);

VB1_API int VB1_CALL vb1_analyze_wav_file(
    const wchar_t* wav_path,
    double* out_f0_hz,
    double* out_aperiodicity,
    double* out_formants_7);

VB1_API int VB1_CALL vb1_mix_stereo_buffers(
    const double* const* inputs_l,
    const double* const* inputs_r,
    const int* input_lengths,
    const double* input_ratios,
    int track_count,
    double* out_l,
    double* out_r,
    int out_frames);

VB1_API int VB1_CALL vb1_compute_spectrum_bars(
    const double* mono_samples,
    int sample_count,
    int sample_rate,
    int bar_count,
    double* out_bars);

VB1_API int VB1_CALL vb1_render_singer(
    int sample_rate,
    double bpm,
    double frame_period,
    int frame_count,
    int total_samples,
    double mix_gain,
    const Vb1SegmentInput* segments,
    int segment_count,
    const double* frame_pitch_semitone,
    const double* frame_formants_hz,
    const double* frame_breath_gain,
    const double* spatial_pan,
    const double* spatial_gain,
    const double* spatial_cutoff_hz,
    int has_spatial,
    double* out_left,
    double* out_right,
    vb1_progress_cb progress_cb,
    void* user_data);

VB1_API int VB1_CALL vb1_write_wav_stereo(
    const wchar_t* output_path,
    const double* left,
    const double* right,
    int frames,
    int sample_rate,
    int bit_depth);

VB1_API int VB1_CALL vb1_process_vocal_bus(
    double* left,
    double* right,
    int frames,
    int sample_rate,
    double deesser_amount,
    double comp_amount,
    double reverb_wet);

VB1_API int VB1_CALL vb1_extract_pitch_track(
    const wchar_t* wav_path,
    double frame_period_sec,
    double* out_f0_hz,
    double* out_rms,
    int max_frames,
    int* out_frame_count);

VB1_API int VB1_CALL vb1_synth_preview_note(
    double pitch_semitone,
    double duration_sec,
    int sample_rate,
    double* out_mono,
    int max_samples);

#ifdef __cplusplus
}
#endif

#endif
