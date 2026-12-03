#pragma once

#include <stdint.h>

#if defined(_WIN32) && defined(IPM_BUILD)
#define IPM_API __declspec(dllexport)
#elif defined(_WIN32)
#define IPM_API __declspec(dllimport)
#else
#define IPM_API
#endif

#ifdef __cplusplus
extern "C" {
#endif

    /*
     * Per-frame metrics produced by PresentMon's PresentData analysis.
     * All times are milliseconds. NaN means "not available for this frame".
     */
    typedef struct ipm_frame_metrics
    {
        uint32_t process_id;
        uint32_t frame_id;

        double ms_between_presents;
        double ms_in_present_api;
        double ms_cpu_busy;
        double ms_cpu_wait;
        double ms_cpu_time;

        double ms_gpu_latency;
        double ms_gpu_busy;
        double ms_gpu_wait;
        double ms_gpu_time;

        double ms_display_latency;
        double ms_until_displayed;
        double ms_displayed_time;
        double ms_between_display_change;

        double ms_animation_error;
        double ms_pc_latency;
        double ms_click_to_photon_latency;

        int32_t present_mode;
        int32_t frame_type;
        int32_t sync_interval;
        uint32_t present_flags;
        int32_t runtime;
        int32_t allows_tearing;

        uint64_t swap_chain_address;
        uint64_t present_qpc;
        uint64_t display_qpc;

        int32_t is_displayed;
        int32_t is_dropped;
    } ipm_frame_metrics;

    /* Returns 0 on success. The session is created here and kept alive. */
    IPM_API int ipm_initialize(const wchar_t* session_name);

    /* Enables PresentMon providers for the given process. */
    IPM_API int ipm_start_tracking(uint32_t process_id);

    /* Disables providers and clears per-process state. The session stays alive. */
    IPM_API int ipm_stop_tracking(uint32_t process_id);

    /*
     * Polls up to max_frames new frame metrics. Returns 0 on success and writes the
     * number of frames to out_count. The session must be initialized.
     */
    IPM_API int ipm_poll(ipm_frame_metrics* frames, uint32_t max_frames, uint32_t* out_count);

    /* Stops the session and releases all resources. */
    IPM_API void ipm_shutdown(void);

    /* Last error message (UTF-8); valid until the next API call. */
    IPM_API const char* ipm_last_error(void);

    /*
     * Latest hardware telemetry snapshot. Values are zero when unavailable.
     * Memory values are in MB, clocks in MHz, power in W, temperature in C.
     */
    typedef struct ipm_telemetry
    {
        double gpu_power_w;
        double gpu_temperature_c;
        double gpu_clock_mhz;
        double gpu_memory_used_mb;
        double gpu_memory_size_mb;
        double gpu_utilization_percent;
        double gpu_fan_rpm;
        double cpu_utilization_percent;
        double cpu_frequency_mhz;
        double cpu_power_w;
        double cpu_temperature_c;
        int32_t gpu_available;
        int32_t cpu_available;
    } ipm_telemetry;

    /* Copies the latest telemetry snapshot. Non-blocking. */
    IPM_API int ipm_poll_telemetry(ipm_telemetry* out);

#ifdef __cplusplus
}
#endif

