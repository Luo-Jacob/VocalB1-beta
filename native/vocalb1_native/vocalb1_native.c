#define VOCALB1_NATIVE_EXPORTS

#include "vocalb1_native.h"

#ifdef _WIN32
#  ifndef WIN32_LEAN_AND_MEAN
#    define WIN32_LEAN_AND_MEAN
#  endif
#  include <windows.h>
#endif

#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#ifndef M_PI
#  define M_PI 3.14159265358979323846
#endif

static const double kDefaultFormantsHz[7] = {
    550.0, 1550.0, 2650.0, 3550.0, 4550.0, 5550.0, 6550.0
};

#define VB1_HANN_LUT_SIZE 1024
static double g_hann_lut[VB1_HANN_LUT_SIZE];
static volatile long g_hann_ready = 0;

static void ensure_hann_lut(void) {
    if (g_hann_ready) return;
    for (int i = 0; i < VB1_HANN_LUT_SIZE; ++i) {
        g_hann_lut[i] = 0.5 * (1.0 - cos((2.0 * M_PI * (double)i) / (double)(VB1_HANN_LUT_SIZE - 1)));
    }
    g_hann_ready = 1;
}

static double hann_lut_eval(double t) {
    if (t <= 0.0 || t >= 1.0) return 0.0;
    double pos = t * (double)(VB1_HANN_LUT_SIZE - 1);
    int idx = (int)pos;
    if (idx >= VB1_HANN_LUT_SIZE - 1) return g_hann_lut[VB1_HANN_LUT_SIZE - 1];
    double frac = pos - (double)idx;
    return g_hann_lut[idx] + (g_hann_lut[idx + 1] - g_hann_lut[idx]) * frac;
}

#define VB1_WAV_CACHE_CAP 64

typedef struct Vb1WavCacheEntry {
    int in_use;
    wchar_t path[520];
    int sample_rate;
    uint64_t stamp;
    double* mono;
    int frames;
    int active_start;
    int active_end;
} Vb1WavCacheEntry;

static Vb1WavCacheEntry g_wav_cache[VB1_WAV_CACHE_CAP];
static volatile LONG64 g_wav_cache_clock = 0;
static volatile long g_wav_cache_hits = 0;
#ifdef _WIN32
static SRWLOCK g_wav_cache_lock = SRWLOCK_INIT;
#endif

VB1_API void VB1_CALL vb1_clear_wav_cache(void) {
#ifdef _WIN32
    AcquireSRWLockExclusive(&g_wav_cache_lock);
#endif
    for (int i = 0; i < VB1_WAV_CACHE_CAP; ++i) {
        if (g_wav_cache[i].in_use && g_wav_cache[i].mono) {
            free(g_wav_cache[i].mono);
        }
        memset(&g_wav_cache[i], 0, sizeof(g_wav_cache[i]));
    }
    g_wav_cache_clock = 0;
    g_wav_cache_hits = 0;
#ifdef _WIN32
    ReleaseSRWLockExclusive(&g_wav_cache_lock);
#endif
}

VB1_API int VB1_CALL vb1_get_wav_cache_hits(void) {
    return (int)g_wav_cache_hits;
}

static FILE* vb1_open_file(const wchar_t* path, const wchar_t* mode) {
    if (!path || !mode) return NULL;
#ifdef _WIN32
    FILE* fp = NULL;
    if (_wfopen_s(&fp, path, mode) != 0) return NULL;
    return fp;
#else
    (void)mode;
    return NULL;
#endif
}

static uint16_t read_u16_le(const uint8_t* p) {
    return (uint16_t)((uint16_t)p[0] | ((uint16_t)p[1] << 8));
}

static uint32_t read_u32_le(const uint8_t* p) {
    return (uint32_t)p[0]
        | ((uint32_t)p[1] << 8)
        | ((uint32_t)p[2] << 16)
        | ((uint32_t)p[3] << 24);
}

static int32_t read_i24_le(const uint8_t* p) {
    int32_t v = (int32_t)p[0] | ((int32_t)p[1] << 8) | ((int32_t)p[2] << 16);
    if (v & 0x00800000) v |= (int32_t)0xFF000000;
    return v;
}

static int32_t read_i32_le(const uint8_t* p) {
    return (int32_t)read_u32_le(p);
}

static double clamp_d(double v, double lo, double hi) {
    if (v < lo) return lo;
    if (v > hi) return hi;
    return v;
}

static int cmp_double(const void* a, const void* b) {
    const double da = *(const double*)a;
    const double db = *(const double*)b;
    if (da < db) return -1;
    if (da > db) return 1;
    return 0;
}

static int vb1_load_wav_mono(const wchar_t* wav_path, double** out_mono, int* out_frames, int* out_sample_rate) {
    if (!wav_path || !out_mono || !out_frames || !out_sample_rate) return -1;
    *out_mono = NULL;
    *out_frames = 0;
    *out_sample_rate = 0;

    FILE* fp = vb1_open_file(wav_path, L"rb");
    if (!fp) return -2;

    if (fseek(fp, 0, SEEK_END) != 0) { fclose(fp); return -3; }
    long file_size = ftell(fp);
    if (file_size < 44 || fseek(fp, 0, SEEK_SET) != 0) { fclose(fp); return -3; }

    uint8_t* raw = (uint8_t*)malloc((size_t)file_size);
    if (!raw) { fclose(fp); return -4; }
    size_t got = fread(raw, 1, (size_t)file_size, fp);
    fclose(fp);
    if (got < 44) { free(raw); return -3; }

    if (memcmp(raw, "RIFF", 4) != 0 || memcmp(raw + 8, "WAVE", 4) != 0) {
        free(raw);
        return -5;
    }

    int audio_fmt = 0;
    int channels = 0;
    int sample_rate = 0;
    int bits_per_sample = 0;
    const uint8_t* data_ptr = NULL;
    uint32_t data_size = 0;

    size_t pos = 12;
    while (pos + 8 <= got) {
        const uint8_t* ch = raw + pos;
        uint32_t ch_size = read_u32_le(ch + 4);
        size_t payload = pos + 8;
        if (payload > got) break;
        size_t avail = got - payload;
        uint32_t clamped_size = ch_size <= avail ? ch_size : (uint32_t)avail;

        if (memcmp(ch, "fmt ", 4) == 0 && clamped_size >= 16) {
            audio_fmt = (int)read_u16_le(raw + payload);
            channels = (int)read_u16_le(raw + payload + 2);
            sample_rate = (int)read_u32_le(raw + payload + 4);
            bits_per_sample = (int)read_u16_le(raw + payload + 14);
            if (audio_fmt == 0xFFFE && clamped_size >= 40) {
                audio_fmt = (int)read_u16_le(raw + payload + 24);
            }
        } else if (memcmp(ch, "data", 4) == 0) {
            data_ptr = raw + payload;
            data_size = clamped_size;
        }

        size_t step = 8 + (size_t)ch_size + ((size_t)ch_size & 1u);
        if (step == 0 || pos + step <= pos) break;
        pos += step;
    }

    if (!data_ptr || channels <= 0 || sample_rate <= 0 || bits_per_sample <= 0) {
        free(raw);
        return -6;
    }
    int bytes_per_sample = bits_per_sample / 8;
    int bytes_per_frame = bytes_per_sample * channels;
    if (bytes_per_sample <= 0 || bytes_per_frame <= 0) {
        free(raw);
        return -6;
    }

    int frames = (int)(data_size / (uint32_t)bytes_per_frame);
    if (frames <= 0) {
        free(raw);
        return -7;
    }

    double* mono = (double*)calloc((size_t)frames, sizeof(double));
    if (!mono) {
        free(raw);
        return -4;
    }

    for (int f = 0; f < frames; ++f) {
        double sum = 0.0;
        const uint8_t* frame_p = data_ptr + (size_t)f * (size_t)bytes_per_frame;
        for (int c = 0; c < channels; ++c) {
            const uint8_t* sp = frame_p + (size_t)c * (size_t)bytes_per_sample;
            double v = 0.0;
            if (audio_fmt == 1) {
                if (bits_per_sample == 8) {
                    v = ((double)sp[0] - 128.0) / 128.0;
                } else if (bits_per_sample == 16) {
                    int16_t s16 = (int16_t)read_u16_le(sp);
                    v = (double)s16 / 32768.0;
                } else if (bits_per_sample == 24) {
                    v = (double)read_i24_le(sp) / 8388608.0;
                } else if (bits_per_sample == 32) {
                    v = (double)read_i32_le(sp) / 2147483648.0;
                }
            } else if (audio_fmt == 3) {
                if (bits_per_sample == 32) {
                    float f32 = 0.0f;
                    memcpy(&f32, sp, 4);
                    v = (double)f32;
                } else if (bits_per_sample == 64) {
                    double f64 = 0.0;
                    memcpy(&f64, sp, 8);
                    v = f64;
                }
            }
            sum += v;
        }
        mono[f] = clamp_d(sum / (double)channels, -1.0, 1.0);
    }

    free(raw);
    *out_mono = mono;
    *out_frames = frames;
    *out_sample_rate = sample_rate;
    return 0;
}

static int vb1_resample_mono(const double* src, int src_frames, int src_sr, int dst_sr, double** out_dst, int* out_frames) {
    if (!src || src_frames <= 0 || src_sr <= 0 || dst_sr <= 0) return -1;
    if (src_sr == dst_sr) {
        double* copy = (double*)malloc((size_t)src_frames * sizeof(double));
        if (!copy) return -4;
        memcpy(copy, src, (size_t)src_frames * sizeof(double));
        *out_dst = copy;
        *out_frames = src_frames;
        return 0;
    }

    double ratio = (double)src_sr / (double)dst_sr;
    int dst_frames = (int)ceil((double)src_frames / ratio);
    if (dst_frames < 1) dst_frames = 1;
    double* dst = (double*)calloc((size_t)dst_frames, sizeof(double));
    if (!dst) return -4;

    for (int i = 0; i < dst_frames; ++i) {
        double pos = (double)i * ratio;
        int i0 = (int)floor(pos);
        if (i0 >= src_frames - 1) {
            dst[i] = src[src_frames - 1];
        } else {
            double frac = pos - (double)i0;
            dst[i] = src[i0] + (src[i0 + 1] - src[i0]) * frac;
        }
    }

    *out_dst = dst;
    *out_frames = dst_frames;
    return 0;
}

static void estimate_f0_and_ap(const double* mono, int frames, int sr, double* out_f0, double* out_ap) {
    *out_f0 = 0.0;
    *out_ap = 0.35;
    if (!mono || frames < 128 || sr < 4000) return;

    int win = (int)(sr * 0.040);
    if (win < 256) win = 256;
    if (win > frames) win = frames;

    int max_tau = (int)(sr / 65.0);
    int min_tau = (int)(sr / 1100.0);
    if (min_tau < 2) min_tau = 2;
    if (max_tau >= win / 2) max_tau = win / 2 - 1;
    if (max_tau <= min_tau + 2) return;

    double* diff = (double*)calloc((size_t)(max_tau + 2), sizeof(double));
    double* cmndf = (double*)calloc((size_t)(max_tau + 2), sizeof(double));
    if (!diff || !cmndf) {
        free(diff);
        free(cmndf);
        return;
    }

    const int max_checks = 48;
    double f0_list[48];
    int f0_count = 0;
    double ap_sum = 0.0;
    int ap_count = 0;

    int usable = frames - win;
    if (usable < 1) usable = 1;
    int hop = usable / max_checks;
    if (hop < 1) hop = 1;

    for (int start = 0; start <= usable && f0_count < max_checks; start += hop) {
        double energy = 0.0;
        for (int j = 0; j < win; ++j) {
            double v = mono[start + j];
            energy += v * v;
        }
        double rms = sqrt(energy / (double)win);
        if (rms < 0.008) continue;

        int half = win / 2;
        for (int tau = 1; tau <= max_tau; ++tau) {
            double sum = 0.0;
            for (int j = 0; j < half; ++j) {
                double d = mono[start + j] - mono[start + j + tau];
                sum += d * d;
            }
            diff[tau] = sum;
        }

        cmndf[0] = 1.0;
        double running = 0.0;
        for (int tau = 1; tau <= max_tau; ++tau) {
            running += diff[tau];
            cmndf[tau] = (running > 1e-18) ? (diff[tau] * (double)tau / running) : 1.0;
        }

        int chosen = -1;
        double best_val = 10.0;
        for (int tau = min_tau; tau <= max_tau; ++tau) {
            if (cmndf[tau] < 0.22) {
                while (tau + 1 <= max_tau && cmndf[tau + 1] < cmndf[tau]) {
                    tau++;
                }
                chosen = tau;
                best_val = cmndf[tau];
                break;
            }
            if (cmndf[tau] < best_val) {
                best_val = cmndf[tau];
                chosen = tau;
            }
        }

        if (chosen >= min_tau && best_val < 0.45) {
            double better_tau = (double)chosen;
            if (chosen > min_tau && chosen < max_tau) {
                double s0 = cmndf[chosen - 1];
                double s1 = cmndf[chosen];
                double s2 = cmndf[chosen + 1];
                double denom = 2.0 * (2.0 * s1 - s2 - s0);
                if (fabs(denom) > 1e-12) {
                    double delta = (s2 - s0) / denom;
                    if (fabs(delta) < 1.0) better_tau += delta;
                }
            }
            double f0 = (double)sr / better_tau;
            if (f0 >= 65.0 && f0 <= 1100.0) {
                f0_list[f0_count++] = f0;
                ap_sum += clamp_d(best_val * 1.6, 0.02, 0.95);
                ap_count++;
            }
        }
    }

    if (f0_count > 0) {
        qsort(f0_list, (size_t)f0_count, sizeof(double), cmp_double);
        *out_f0 = f0_list[f0_count / 2];
        *out_ap = clamp_d(ap_sum / (double)ap_count, 0.02, 0.95);
    }

    free(diff);
    free(cmndf);
}

static void estimate_formants_7(const double* mono, int frames, int sr, double out_formants[7]) {
    for (int i = 0; i < 7; ++i) out_formants[i] = kDefaultFormantsHz[i];
    if (!mono || frames < 256 || sr < 8000) return;

    int win = (int)(sr * 0.030);
    if (win < 256) win = 256;
    if (win > frames) win = frames;

    // Pick loudest frame around middle for stable formant peak measurement
    int best_start = (frames - win) / 2;
    double best_e = -1.0;
    int step = frames / 16;
    if (step < 64) step = 64;
    for (int s = 0; s <= frames - win; s += step) {
        double e = 0.0;
        for (int j = 0; j < win; j += 2) e += mono[s + j] * mono[s + j];
        if (e > best_e) {
            best_e = e;
            best_start = s;
        }
    }

    const int order = 16;
    double* x = (double*)calloc((size_t)win, sizeof(double));
    if (!x) return;

    for (int i = 0; i < win; ++i) {
        double w = 0.54 - 0.46 * cos((2.0 * M_PI * (double)i) / (double)(win - 1));
        double cur = mono[best_start + i];
        double prev = (i > 0) ? mono[best_start + i - 1] : 0.0;
        x[i] = (cur - 0.97 * prev) * w;
    }

    double r[17];
    for (int k = 0; k <= order; ++k) {
        double sum = 0.0;
        for (int i = 0; i < win - k; ++i) sum += x[i] * x[i + k];
        r[k] = sum;
    }
    free(x);

    if (r[0] <= 1e-15) return;

    // Levinson-Durbin recursion
    double a[17];
    double a_prev[17];
    memset(a, 0, sizeof(a));
    memset(a_prev, 0, sizeof(a_prev));
    double err = r[0];

    for (int m = 1; m <= order; ++m) {
        double acc = r[m];
        for (int k = 1; k < m; ++k) acc += a_prev[k] * r[m - k];
        double k_ref = -acc / (err + 1e-18);
        a[m] = k_ref;
        for (int k = 1; k < m; ++k) a[k] = a_prev[k] + k_ref * a_prev[m - k];
        err *= (1.0 - k_ref * k_ref);
        if (err <= 1e-18) break;
        memcpy(a_prev, a, sizeof(a));
    }

    const int bins = 256;
    double max_hz = fmin((double)sr * 0.46, 7500.0);
    double mag[256];
    for (int b = 0; b < bins; ++b) {
        double hz = 120.0 + ((double)b / (double)(bins - 1)) * (max_hz - 120.0);
        double omega = (2.0 * M_PI * hz) / (double)sr;
        double re = 1.0;
        double im = 0.0;
        for (int k = 1; k <= order; ++k) {
            re += a[k] * cos(omega * (double)k);
            im -= a[k] * sin(omega * (double)k);
        }
        double denom = re * re + im * im;
        mag[b] = 1.0 / sqrt(denom + 1e-18);
    }

    double peaks[16];
    int peak_count = 0;
    for (int b = 1; b < bins - 1 && peak_count < 16; ++b) {
        if (mag[b] > mag[b - 1] && mag[b] >= mag[b + 1]) {
            double hz = 120.0 + ((double)b / (double)(bins - 1)) * (max_hz - 120.0);
            if (hz >= 200.0 && (peak_count == 0 || hz - peaks[peak_count - 1] >= 250.0)) {
                peaks[peak_count++] = hz;
            }
        }
    }

    for (int i = 0; i < 7 && i < peak_count; ++i) {
        out_formants[i] = peaks[i];
    }
    for (int i = 1; i < 7; ++i) {
        if (out_formants[i] <= out_formants[i - 1] + 220.0) {
            out_formants[i] = out_formants[i - 1] + 650.0;
        }
    }
}

VB1_API int VB1_CALL vb1_get_version(char* out_buf, int buf_len) {
    if (!out_buf || buf_len <= 0) return -1;
    const char* ver = "vocalb1_native 1.1 (C11/AVX2)";
    int n = snprintf(out_buf, (size_t)buf_len, "%s", ver);
    return (n > 0) ? 0 : -1;
}

VB1_API int VB1_CALL vb1_analyze_wav_file(
    const wchar_t* wav_path,
    double* out_f0_hz,
    double* out_aperiodicity,
    double* out_formants_7) {
    if (!wav_path || !out_f0_hz || !out_aperiodicity || !out_formants_7) return -1;

    double* mono = NULL;
    int frames = 0;
    int sr = 0;
    int rc = vb1_load_wav_mono(wav_path, &mono, &frames, &sr);
    if (rc != 0) return rc;

    estimate_f0_and_ap(mono, frames, sr, out_f0_hz, out_aperiodicity);
    estimate_formants_7(mono, frames, sr, out_formants_7);
    free(mono);
    return 0;
}

VB1_API int VB1_CALL vb1_mix_stereo_buffers(
    const double* const* inputs_l,
    const double* const* inputs_r,
    const int* input_lengths,
    const double* input_ratios,
    int track_count,
    double* out_l,
    double* out_r,
    int out_frames) {
    if (!inputs_l || !inputs_r || !input_lengths || !input_ratios || !out_l || !out_r || track_count <= 0 || out_frames <= 0) {
        return -1;
    }

    for (int f = 0; f < out_frames; ++f) {
        double sum_l = 0.0;
        double sum_r = 0.0;
        for (int k = 0; k < track_count; ++k) {
            int len = input_lengths[k];
            if (len <= 0 || !inputs_l[k] || !inputs_r[k]) continue;
            double pos = (double)f * input_ratios[k];
            if (pos >= (double)len) continue;
            int idx0 = (int)floor(pos);
            if (idx0 >= len - 1) {
                sum_l += inputs_l[k][len - 1];
                sum_r += inputs_r[k][len - 1];
            } else {
                double frac = pos - (double)idx0;
                sum_l += inputs_l[k][idx0] + (inputs_l[k][idx0 + 1] - inputs_l[k][idx0]) * frac;
                sum_r += inputs_r[k][idx0] + (inputs_r[k][idx0 + 1] - inputs_r[k][idx0]) * frac;
            }
        }
        // Soft limiter above 0.96
        if (fabs(sum_l) > 0.96) sum_l = tanh(sum_l);
        if (fabs(sum_r) > 0.96) sum_r = tanh(sum_r);
        out_l[f] = clamp_d(sum_l, -1.0, 1.0);
        out_r[f] = clamp_d(sum_r, -1.0, 1.0);
    }

    return 0;
}

static void fft_radix2(double* re, double* im, int n) {
    int j = 0;
    for (int i = 0; i < n; ++i) {
        if (i < j) {
            double tr = re[i]; re[i] = re[j]; re[j] = tr;
            double ti = im[i]; im[i] = im[j]; im[j] = ti;
        }
        int m = n >> 1;
        while (m >= 1 && j >= m) {
            j -= m;
            m >>= 1;
        }
        j += m;
    }

    for (int len = 2; len <= n; len <<= 1) {
        double ang = -2.0 * M_PI / (double)len;
        double wlen_re = cos(ang);
        double wlen_im = sin(ang);
        int half = len >> 1;
        for (int i = 0; i < n; i += len) {
            double w_re = 1.0;
            double w_im = 0.0;
            for (int k = 0; k < half; ++k) {
                double u_re = re[i + k];
                double u_im = im[i + k];
                double v_re = re[i + k + half] * w_re - im[i + k + half] * w_im;
                double v_im = re[i + k + half] * w_im + im[i + k + half] * w_re;
                re[i + k] = u_re + v_re;
                im[i + k] = u_im + v_im;
                re[i + k + half] = u_re - v_re;
                im[i + k + half] = u_im - v_im;
                double next_re = w_re * wlen_re - w_im * wlen_im;
                w_im = w_re * wlen_im + w_im * wlen_re;
                w_re = next_re;
            }
        }
    }
}

VB1_API int VB1_CALL vb1_compute_spectrum_bars(
    const double* mono_samples,
    int sample_count,
    int sample_rate,
    int bar_count,
    double* out_bars) {
    if (!mono_samples || !out_bars || sample_count <= 0 || sample_rate <= 0 || bar_count <= 0) return -1;

    int n = 512;
    if (sample_count >= 1024) n = 1024;
    double* re = (double*)malloc((size_t)n * sizeof(double));
    double* im = (double*)malloc((size_t)n * sizeof(double));
    double* mag = (double*)malloc((size_t)(n / 2 + 1) * sizeof(double));
    if (!re || !im || !mag) {
        free(re);
        free(im);
        free(mag);
        return -4;
    }

    int copy_n = sample_count < n ? sample_count : n;
    for (int i = 0; i < n; ++i) {
        double s = (i < copy_n) ? mono_samples[i] : 0.0;
        double w = 0.5 * (1.0 - cos((2.0 * M_PI * (double)i) / (double)(n - 1)));
        re[i] = s * w;
        im[i] = 0.0;
    }

    fft_radix2(re, im, n);
    int half = n / 2;
    for (int k = 0; k <= half; ++k) {
        mag[k] = sqrt(re[k] * re[k] + im[k] * im[k]) / (double)(n / 2);
    }

    double f_min = 60.0;
    double f_max = fmin(12000.0, (double)sample_rate * 0.48);
    if (f_max <= f_min * 1.5) f_max = (double)sample_rate * 0.48;

    for (int b = 0; b < bar_count; ++b) {
        double t0 = (double)b / (double)bar_count;
        double t1 = (double)(b + 1) / (double)bar_count;
        double hz0 = f_min * pow(f_max / f_min, t0);
        double hz1 = f_min * pow(f_max / f_min, t1);
        int k0 = (int)floor(hz0 * (double)n / (double)sample_rate);
        int k1 = (int)ceil(hz1 * (double)n / (double)sample_rate);
        if (k0 < 1) k0 = 1;
        if (k1 <= k0) k1 = k0 + 1;
        if (k1 > half) k1 = half;

        double peak = 0.0;
        for (int k = k0; k <= k1; ++k) {
            if (mag[k] > peak) peak = mag[k];
        }
        double db = 20.0 * log10(peak + 1e-9);
        out_bars[b] = clamp_d((db + 58.0) / 56.0, 0.0, 1.0);
    }

    free(re);
    free(im);
    free(mag);
    return 0;
}

static uint32_t xorshift32(uint32_t* state) {
    uint32_t x = *state;
    x ^= x << 13;
    x ^= x >> 17;
    x ^= x << 5;
    *state = x;
    return x;
}

static int vb1_get_or_load_cached_wav(
    const wchar_t* wav_path,
    int sample_rate,
    double** out_mono_copy,
    int* out_frames,
    int* out_active_start,
    int* out_active_end) {
    if (!wav_path || !out_mono_copy || !out_frames || !out_active_start || !out_active_end) return -1;

#ifdef _WIN32
    AcquireSRWLockShared(&g_wav_cache_lock);
    for (int i = 0; i < VB1_WAV_CACHE_CAP; ++i) {
        if (g_wav_cache[i].in_use
            && g_wav_cache[i].sample_rate == sample_rate
            && wcscmp(g_wav_cache[i].path, wav_path) == 0) {
            int f = g_wav_cache[i].frames;
            double* copy = (double*)malloc((size_t)f * sizeof(double));
            if (copy) {
                memcpy(copy, g_wav_cache[i].mono, (size_t)f * sizeof(double));
                *out_mono_copy = copy;
                *out_frames = f;
                *out_active_start = g_wav_cache[i].active_start;
                *out_active_end = g_wav_cache[i].active_end;
                g_wav_cache[i].stamp = (uint64_t)InterlockedIncrement64(&g_wav_cache_clock);
                InterlockedIncrement(&g_wav_cache_hits);
                ReleaseSRWLockShared(&g_wav_cache_lock);
                return 0;
            }
            break;
        }
    }
    ReleaseSRWLockShared(&g_wav_cache_lock);
#endif

    double* raw_mono = NULL;
    int raw_frames = 0;
    int raw_sr = 0;
    if (vb1_load_wav_mono(wav_path, &raw_mono, &raw_frames, &raw_sr) != 0) {
        return -2;
    }

    double* src_mono = NULL;
    int src_frames = 0;
    int rs_rc = vb1_resample_mono(raw_mono, raw_frames, raw_sr, sample_rate, &src_mono, &src_frames);
    free(raw_mono);
    if (rs_rc != 0 || !src_mono || src_frames < 16) {
        free(src_mono);
        return -3;
    }

    double peak = 0.0;
    for (int i = 0; i < src_frames; ++i) {
        double a = fabs(src_mono[i]);
        if (a > peak) peak = a;
    }
    int active_start = 0;
    int active_end = src_frames;
    if (peak > 1e-6) {
        double thresh = peak * 0.025;
        while (active_start < src_frames - 1 && fabs(src_mono[active_start]) < thresh) active_start++;
        while (active_end > active_start + 16 && fabs(src_mono[active_end - 1]) < thresh) active_end--;
    }
    if (active_end - active_start < (int)(sample_rate * 0.03)) {
        active_start = 0;
        active_end = src_frames;
    }

#ifdef _WIN32
    size_t path_len = wcslen(wav_path);
    if (path_len < 519) {
        AcquireSRWLockExclusive(&g_wav_cache_lock);
        int victim = -1;
        uint64_t oldest = UINT64_MAX;
        for (int i = 0; i < VB1_WAV_CACHE_CAP; ++i) {
            if (!g_wav_cache[i].in_use) {
                victim = i;
                break;
            }
            if (g_wav_cache[i].sample_rate == sample_rate && wcscmp(g_wav_cache[i].path, wav_path) == 0) {
                victim = i;
                break;
            }
            if (g_wav_cache[i].stamp < oldest) {
                oldest = g_wav_cache[i].stamp;
                victim = i;
            }
        }
        if (victim >= 0) {
            double* cached_copy = (double*)malloc((size_t)src_frames * sizeof(double));
            if (cached_copy) {
                memcpy(cached_copy, src_mono, (size_t)src_frames * sizeof(double));
                free(g_wav_cache[victim].mono);
                g_wav_cache[victim].in_use = 1;
                wcscpy_s(g_wav_cache[victim].path, 520, wav_path);
                g_wav_cache[victim].sample_rate = sample_rate;
                g_wav_cache[victim].stamp = (uint64_t)InterlockedIncrement64(&g_wav_cache_clock);
                g_wav_cache[victim].mono = cached_copy;
                g_wav_cache[victim].frames = src_frames;
                g_wav_cache[victim].active_start = active_start;
                g_wav_cache[victim].active_end = active_end;
            }
        }
        ReleaseSRWLockExclusive(&g_wav_cache_lock);
    }
#endif

    *out_mono_copy = src_mono;
    *out_frames = src_frames;
    *out_active_start = active_start;
    *out_active_end = active_end;
    return 0;
}

typedef struct Vb1Biquad {
    double b0, b1, b2, a1, a2;
    double z1, z2;
} Vb1Biquad;

static void biquad_set_peaking(Vb1Biquad* q, double freq_hz, double sample_rate, double Q, double gain_db) {
    double fc = clamp_d(freq_hz, 80.0, 0.45 * sample_rate);
    double w0 = 2.0 * M_PI * fc / sample_rate;
    double cos_w0 = cos(w0);
    double sin_w0 = sin(w0);
    double A = pow(10.0, gain_db / 40.0);
    double alpha = sin_w0 / (2.0 * Q);

    double a0 = 1.0 + alpha / A;
    double inv_a0 = 1.0 / a0;
    q->b0 = (1.0 + alpha * A) * inv_a0;
    q->b1 = (-2.0 * cos_w0) * inv_a0;
    q->b2 = (1.0 - alpha * A) * inv_a0;
    q->a1 = (-2.0 * cos_w0) * inv_a0;
    q->a2 = (1.0 - alpha / A) * inv_a0;
}

static inline double biquad_tick(Vb1Biquad* q, double x) {
    double y = q->b0 * x + q->z1;
    q->z1 = q->b1 * x - q->a1 * y + q->z2;
    q->z2 = q->b2 * x - q->a2 * y;
    return y;
}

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
    void* user_data) {
    if (!out_left || !out_right || sample_rate <= 0 || bpm <= 0.0 || total_samples <= 0) {
        return -1;
    }

    ensure_hann_lut();
    memset(out_left, 0, (size_t)total_samples * sizeof(double));
    memset(out_right, 0, (size_t)total_samples * sizeof(double));
    if (!segments || segment_count <= 0) return 0;

    const double sec_per_beat = 60.0 / bpm;
    uint32_t rng = 0x12345678u;

    for (int s_idx = 0; s_idx < segment_count; ++s_idx) {
        const Vb1SegmentInput* seg = &segments[s_idx];
        if (!seg->wav_path || seg->beat_end <= seg->beat_start) continue;

        double* src_mono = NULL;
        int src_frames = 0;
        int active_start = 0;
        int active_end = 0;
        if (vb1_get_or_load_cached_wav(seg->wav_path, sample_rate, &src_mono, &src_frames, &active_start, &active_end) != 0) {
            continue;
        }

        int dst_start = (int)llround(fmax(0.0, seg->beat_start - 1.0) * sec_per_beat * (double)sample_rate);
        int dst_end = (int)llround(fmax(0.0, seg->beat_end - 1.0) * sec_per_beat * (double)sample_rate);
        if (dst_start < 0) dst_start = 0;
        if (dst_end > total_samples) dst_end = total_samples;
        int out_len = dst_end - dst_start;
        if (out_len <= 16) {
            free(src_mono);
            continue;
        }

        int active_len = active_end - active_start;

        double* seg_buf = (double*)calloc((size_t)out_len, sizeof(double));
        double* win_sum = (double*)calloc((size_t)out_len, sizeof(double));
        if (!seg_buf || !win_sum) {
            free(seg_buf);
            free(win_sum);
            free(src_mono);
            return -4;
        }

        double src_f0 = 440.0 * pow(2.0, (seg->src_pitch_semitone - 9.0) / 12.0);
        if (src_f0 < 55.0) src_f0 = 55.0;
        if (src_f0 > 1200.0) src_f0 = 1200.0;

        int src_period = (int)llround((double)sample_rate / src_f0);
        if (src_period < 20) src_period = 20;

        // Sustain loop window inside active sample
        int loop_start = active_start + active_len / 5;
        int loop_end = active_end - active_len / 10;
        if (loop_end - loop_start < src_period * 4) {
            loop_start = active_start;
            loop_end = active_end;
        }
        int loop_len = loop_end - loop_start;
        if (loop_len < 32) loop_len = active_len;

        // Overlap-add PSOLA synthesis cursor across out_len
        int attack_keep = (int)(sample_rate * 0.045);
        if (attack_keep > active_len / 3) attack_keep = active_len / 3;
        if (attack_keep > out_len / 3) attack_keep = out_len / 3;

        int syn_pos = 0;
        while (syn_pos < out_len) {
            int global_sample = dst_start + syn_pos;
            double target_semi = seg->dst_pitch_semitone;
            if (frame_pitch_semitone && frame_count > 0 && frame_period > 0.0) {
                int f_idx = (int)floor(((double)global_sample / (double)sample_rate) / frame_period);
                if (f_idx < 0) f_idx = 0;
                if (f_idx >= frame_count) f_idx = frame_count - 1;
                target_semi = frame_pitch_semitone[f_idx];
            }

            double target_f0 = 440.0 * pow(2.0, (target_semi - 9.0) / 12.0);
            if (target_f0 < 55.0) target_f0 = 55.0;
            if (target_f0 > 1400.0) target_f0 = 1400.0;
            if (seg->is_unvoiced) target_f0 = src_f0;

            int syn_period = (int)llround((double)sample_rate / target_f0);
            if (syn_period < 18) syn_period = 18;
            if (syn_period > sample_rate / 40) syn_period = sample_rate / 40;

            int grain_half = syn_period;
            int min_grain = (int)(sample_rate * 0.006);
            if (grain_half < min_grain) grain_half = min_grain;
            int grain_len = grain_half * 2 + 1;

            int ana_center;
            if (syn_pos < attack_keep) {
                ana_center = active_start + syn_pos;
            } else {
                double sustain_progress = (double)(syn_pos - attack_keep) / (double)(out_len - attack_keep + 1);
                double ping_pong = fmod(sustain_progress * (double)(out_len) / (double)loop_len, 2.0);
                double offset_ratio = (ping_pong <= 1.0) ? ping_pong : (2.0 - ping_pong);
                ana_center = loop_start + (int)llround(offset_ratio * (double)(loop_len - 1));
            }
            // Snap analysis center near a local positive peak for cleaner phase coherence
            int search_r = src_period / 2;
            int best_c = ana_center;
            double best_pk = -1.0;
            for (int k = -search_r; k <= search_r; ++k) {
                int p = ana_center + k;
                if (p >= active_start && p < active_end) {
                    double v = src_mono[p];
                    if (v > best_pk) {
                        best_pk = v;
                        best_c = p;
                    }
                }
            }
            ana_center = best_c;

            const double inv_grain = 1.0 / (double)(grain_len - 1);
            for (int g = 0; g < grain_len; ++g) {
                int out_i = syn_pos - grain_half + g;
                if (out_i < 0 || out_i >= out_len) continue;
                int in_i = ana_center - grain_half + g;
                if (in_i < active_start) in_i = active_start;
                if (in_i >= active_end) in_i = active_end - 1;
                double w = hann_lut_eval((double)g * inv_grain);
                seg_buf[out_i] += src_mono[in_i] * w;
                win_sum[out_i] += w;
            }

            syn_pos += syn_period;
        }

        double lp_breath = 0.0;
        double hp_prev = 0.0;
        double env_follow = 0.0;
        double spatial_lp = 0.0;
        double formant_scale = pow(2.0, clamp_d(seg->formant_shift, -12.0, 12.0) / 12.0);
        Vb1Biquad formant_eq[7];
        memset(formant_eq, 0, sizeof(formant_eq));
        static const double kFormantGainsDb[7] = { 4.2, 4.0, 3.5, 2.4, 1.8, 1.4, 1.0 };
        static const double kFormantQs[7] = { 4.2, 4.8, 5.2, 5.5, 6.0, 6.0, 6.0 };
        for (int b = 0; b < 7; ++b) {
            biquad_set_peaking(&formant_eq[b], kDefaultFormantsHz[b] * formant_scale, (double)sample_rate, kFormantQs[b], kFormantGainsDb[b]);
        }
        int last_f_idx = -1;

        int fade_len = (int)(sample_rate * 0.015);
        if (fade_len > out_len / 5) fade_len = out_len / 5;

        for (int i = 0; i < out_len; ++i) {
            double dry = (win_sum[i] > 1e-6) ? (seg_buf[i] / win_sum[i]) : 0.0;

            int global_sample = dst_start + i;
            int f_idx = 0;
            if (frame_count > 0 && frame_period > 0.0) {
                f_idx = (int)floor(((double)global_sample / (double)sample_rate) / frame_period);
                if (f_idx < 0) f_idx = 0;
                if (f_idx >= frame_count) f_idx = frame_count - 1;
            }

            if (frame_formants_hz && frame_count > 0 && f_idx != last_f_idx) {
                const double* ff = &frame_formants_hz[f_idx * 7];
                for (int b = 0; b < 7; ++b) {
                    double target_hz = (ff[b] > 80.0) ? (ff[b] * formant_scale) : (kDefaultFormantsHz[b] * formant_scale);
                    biquad_set_peaking(&formant_eq[b], target_hz, (double)sample_rate, kFormantQs[b], kFormantGainsDb[b]);
                }
                last_f_idx = f_idx;
            }

            double val = dry;
            if (frame_formants_hz && frame_count > 0) {
                double shaped = dry;
                for (int b = 0; b < 7; ++b) {
                    shaped = biquad_tick(&formant_eq[b], shaped);
                }
                // Blend shaped vocal-tract resonance smoothly with dry PSOLA signal
                val = 0.55 * dry + 0.45 * clamp_d(shaped, -2.5, 2.5);
            }

            // Airy breathiness controlled by frame_breath_gain (2.5-7 kHz air band)
            env_follow += 0.01 * (fabs(dry) - env_follow);
            double b_gain = seg->breath_gain;
            if (frame_breath_gain && frame_count > 0) b_gain = frame_breath_gain[f_idx];
            if (b_gain > 0.05) {
                double noise = ((double)(xorshift32(&rng) & 0xFFFFu) / 32768.0) - 1.0;
                lp_breath += 0.42 * (noise - lp_breath);
                double air = lp_breath - hp_prev;
                hp_prev += 0.22 * (lp_breath - hp_prev);
                double amp = env_follow * 0.075 * clamp_d(b_gain, 0.0, 3.0);
                val += air * amp;
            }

            double env = 1.0;
            if (fade_len > 0) {
                if (i < fade_len) env *= (double)i / (double)fade_len;
                if (out_len - 1 - i < fade_len) env *= (double)(out_len - 1 - i) / (double)fade_len;
            }
            val *= env * mix_gain;

            double pan = 0.0;
            double s_gain = 1.0;
            if (has_spatial && spatial_pan && spatial_gain && frame_count > 0) {
                pan = clamp_d(spatial_pan[f_idx], -1.0, 1.0);
                s_gain = clamp_d(spatial_gain[f_idx], 0.0, 2.0);
                if (spatial_cutoff_hz && spatial_cutoff_hz[f_idx] > 200.0 && spatial_cutoff_hz[f_idx] < 19500.0) {
                    double alpha = clamp_d((2.0 * M_PI * spatial_cutoff_hz[f_idx]) / (double)sample_rate, 0.02, 0.98);
                    spatial_lp += alpha * (val - spatial_lp);
                    val = spatial_lp;
                } else {
                    spatial_lp = val;
                }
            }
            double angle = (pan + 1.0) * 0.25 * M_PI;
            out_left[global_sample] += val * s_gain * cos(angle);
            out_right[global_sample] += val * s_gain * sin(angle);
        }

        free(seg_buf);
        free(win_sum);
        free(src_mono);

        if (progress_cb) {
            double pct = (double)(s_idx + 1) / (double)segment_count;
            progress_cb(pct, "native-c: segment synthesized", user_data);
        }
    }

    // Soft-limit final stereo mix
    for (int i = 0; i < total_samples; ++i) {
        if (fabs(out_left[i]) > 0.96) out_left[i] = tanh(out_left[i]);
        if (fabs(out_right[i]) > 0.96) out_right[i] = tanh(out_right[i]);
    }

    return 0;
}

VB1_API int VB1_CALL vb1_write_wav_stereo(
    const wchar_t* output_path,
    const double* left,
    const double* right,
    int frames,
    int sample_rate,
    int bit_depth) {
    if (!output_path || !left || !right || frames < 0 || sample_rate <= 0) return -1;
    if (bit_depth != 16 && bit_depth != 24) bit_depth = 16;

    FILE* fp = vb1_open_file(output_path, L"wb");
    if (!fp) return -2;

    uint16_t channels = 2;
    uint16_t bytes_per_sample = (uint16_t)(bit_depth / 8);
    uint16_t block_align = (uint16_t)(channels * bytes_per_sample);
    uint32_t data_bytes = (uint32_t)frames * (uint32_t)block_align;
    uint32_t riff_size = 36u + data_bytes;
    uint32_t byte_rate = (uint32_t)sample_rate * (uint32_t)block_align;

    uint8_t header[44];
    memcpy(header + 0, "RIFF", 4);
    header[4] = (uint8_t)(riff_size & 0xFF);
    header[5] = (uint8_t)((riff_size >> 8) & 0xFF);
    header[6] = (uint8_t)((riff_size >> 16) & 0xFF);
    header[7] = (uint8_t)((riff_size >> 24) & 0xFF);
    memcpy(header + 8, "WAVE", 4);
    memcpy(header + 12, "fmt ", 4);
    header[16] = 16; header[17] = 0; header[18] = 0; header[19] = 0;
    header[20] = 1; header[21] = 0;
    header[22] = 2; header[23] = 0;
    header[24] = (uint8_t)(sample_rate & 0xFF);
    header[25] = (uint8_t)((sample_rate >> 8) & 0xFF);
    header[26] = (uint8_t)((sample_rate >> 16) & 0xFF);
    header[27] = (uint8_t)((sample_rate >> 24) & 0xFF);
    header[28] = (uint8_t)(byte_rate & 0xFF);
    header[29] = (uint8_t)((byte_rate >> 8) & 0xFF);
    header[30] = (uint8_t)((byte_rate >> 16) & 0xFF);
    header[31] = (uint8_t)((byte_rate >> 24) & 0xFF);
    header[32] = (uint8_t)(block_align & 0xFF);
    header[33] = (uint8_t)((block_align >> 8) & 0xFF);
    header[34] = (uint8_t)(bit_depth & 0xFF);
    header[35] = 0;
    memcpy(header + 36, "data", 4);
    header[40] = (uint8_t)(data_bytes & 0xFF);
    header[41] = (uint8_t)((data_bytes >> 8) & 0xFF);
    header[42] = (uint8_t)((data_bytes >> 16) & 0xFF);
    header[43] = (uint8_t)((data_bytes >> 24) & 0xFF);

    if (fwrite(header, 1, 44, fp) != 44) { fclose(fp); return -3; }

    uint8_t chunk[1024 * 6];
    int cursor = 0;
    while (cursor < frames) {
        int n = frames - cursor;
        if (n > 1024) n = 1024;
        for (int i = 0; i < n; ++i) {
            double vals[2];
            vals[0] = clamp_d(left[cursor + i], -1.0, 1.0);
            vals[1] = clamp_d(right[cursor + i], -1.0, 1.0);
            int off = i * (int)block_align;
            for (int c = 0; c < 2; ++c) {
                uint8_t* p = chunk + off + c * (int)bytes_per_sample;
                if (bit_depth == 16) {
                    int32_t s = (int32_t)llround(vals[c] * 32767.0);
                    if (s > 32767) s = 32767;
                    if (s < -32768) s = -32768;
                    p[0] = (uint8_t)(s & 0xFF);
                    p[1] = (uint8_t)((s >> 8) & 0xFF);
                } else {
                    int32_t s = (int32_t)llround(vals[c] * 8388607.0);
                    if (s > 8388607) s = 8388607;
                    if (s < -8388608) s = -8388608;
                    p[0] = (uint8_t)(s & 0xFF);
                    p[1] = (uint8_t)((s >> 8) & 0xFF);
                    p[2] = (uint8_t)((s >> 16) & 0xFF);
                }
            }
        }
        if (fwrite(chunk, 1, (size_t)n * (size_t)block_align, fp) != (size_t)n * (size_t)block_align) {
            fclose(fp);
            return -3;
        }
        cursor += n;
    }

    fclose(fp);
    return 0;
}
