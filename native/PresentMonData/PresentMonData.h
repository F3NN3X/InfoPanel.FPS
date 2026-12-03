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

        /*
         * Extended PresentMon metrics. These mirror every useful field in
         * pmon::util::metrics::FrameMetrics for the enabled provider set.
         */
        uint64_t time_in_seconds;
        double present_start_ms;
        double cpu_start_ms;
        uint64_t cpu_start_qpc;

        double ms_until_render_start;
        double ms_until_render_complete;
        double ms_ready_time_to_display_latency;
        double ms_gpu_duration;
        double ms_video_duration;
        double ms_video_busy;

        double ms_since_input;
        double ms_all_input_photon_latency;
        double ms_instrumented_input_time;

        double ms_instrumented_latency;
        double ms_instrumented_render_latency;
        double ms_instrumented_sleep;
        double ms_instrumented_gpu_latency;
        double ms_between_sim_starts;

        double ms_animation_time;
        double ms_flip_delay;

        uint64_t pso_compile_count;
        double ms_pso_compile_time;
        double pso_compile_busy_percent;

        uint64_t present_id;
        uint64_t vidpn_source_id;
        uint32_t vidpn_layer_index;
        uint32_t thread_id;
        uint32_t app_frame_id;
        uint32_t pcl_frame_id;
    } ipm_frame_metrics;

    /* Enables or disables the Intel-PresentMon frame-type provider before tracking. */
    IPM_API int ipm_set_frame_type_enabled(int enabled);

    /*
     * Enables advanced metric providers (input, GPU video and D3D12 shader compiles).
     * Call before ipm_initialize. Core present/display/GPU analysis is always enabled.
     */
    IPM_API int ipm_set_advanced_mode(int enabled);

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
        int32_t gpu_available;

        /* Extended telemetry, gated by each vendor provider's capabilities. */
        double gpu_card_power_w;
        double gpu_power_limit_w;
        double gpu_voltage_v;
        double gpu_effective_clock_mhz;
        double gpu_vr_temperature_c;
        double gpu_fan_percent;
        double gpu_render_compute_utilization_percent;
        double gpu_media_utilization_percent;

        double gpu_memory_power_w;
        double gpu_memory_voltage_v;
        double gpu_memory_clock_mhz;
        double gpu_memory_effective_clock_mhz;
        double gpu_memory_effective_bandwidth_gbps;
        double gpu_memory_temperature_c;
        double gpu_memory_utilization_percent;
        double gpu_memory_max_bandwidth_bps;
        double gpu_memory_write_bandwidth_bps;
        double gpu_memory_read_bandwidth_bps;

        double gpu_overvoltage_percent;
        double gpu_temperature_percent;
        double gpu_power_percent;

        int32_t gpu_power_limited;
        int32_t gpu_temperature_limited;
        int32_t gpu_current_limited;
        int32_t gpu_voltage_limited;
        int32_t gpu_utilization_limited;
        int32_t gpu_memory_power_limited;
        int32_t gpu_memory_temperature_limited;
        int32_t gpu_memory_current_limited;
        int32_t gpu_memory_voltage_limited;
        int32_t gpu_memory_utilization_limited;
    } ipm_telemetry;

    /* Copies the latest telemetry snapshot. Non-blocking. */
    IPM_API int ipm_poll_telemetry(ipm_telemetry* out);

    /* ABI check helpers: return sizeof the corresponding public struct. */
    IPM_API uint32_t ipm_frame_metrics_size(void);
    IPM_API uint32_t ipm_telemetry_size(void);

    /* Which optional provider set was last enabled: full, core+extended or core. */
    IPM_API const char* ipm_provider_mode(void);

#ifdef __cplusplus
}
#endif

