# Telemetry correctness candidate (based on v3.20.21)

This is a candidate for integration and hardware QA, not a released/signed build. No data has been read from the owner’s Windows computer and no changes were deployed there.

## What readings mean

- A numeric zero from a supported sensor (e.g. zero-RPM fan, idle GPU utilization, a zero-ms loopback ping) is not an unavailable value. Missing, invalid, nonfinite, ambiguous or stale readings are rendered as a dash; failed load/network counters do not trigger conditional power actions. The overlay's timer expires live numbers when updates stop.
- The GPU telemetry is for the selected vendor adapter, not necessarily every GPU involved in the game. AMD total-board PMLog 73 takes priority over ASIC/chip PMLog 23, while explicit same-card LHM board channels can fill a missing board value. Unverified generic package labels are not treated as total board power. AMD/NVIDIA readings are labelled board, chip, or driver. Windows fallback GPU usage and VRAM use belong to the same adapter; a multi-GPU machine with ambiguous identity remains unavailable instead of borrowing another adapter's counter.
- CPU package wattage is measured only from the verified Windows meter or named LHM CPU package. A missing package is not 0 W. When the main window requests watts but the overlay isn't active, the background sampler still supplies supported CPU/GPU channels without starting FPS tracing.
- System watts are input meter watts **only where a real, scoped and fresh meter is available**. The pre-existing load/component estimate remains explicitly marked estimated with an explanation. Missing/invalid model inputs do not turn into idle watts. The displayed system estimate cannot be validated against wall consumption without an external calibrated meter; CPU and GPU readings have their own reporting scopes and precision.
- FPS comes from application presents, not measured display scanouts. It cannot reliably separate native, generated or dropped frames (AFMF/FSR/DLSS). The 1% low is calculated as the reciprocal of the average frame time in the slowest 1% of the recent frame interval sample; requires at least 100 valid intervals. Desktop/other-program presents are not substituted for the selected game or foreground app. FPS history doesn't draw unknown samples as zero or bridge gaps/different process names.
- Ping measures the configured test host, not necessarily the actual game server. Session averages don't store unavailable CPU/GPU/RAM/net samples as zero.

## Automated checks

- Entire Windows app and xUnit project compile using .NET SDK 10.0.405 with `-p:EnableWindowsTargeting=true` on Linux.
- Portable harness invoked the actual compiled Shabpa.dll, not a copy of the calculation logic, with the telemetry, power, frame pacing, ping fixture, and game log tests. 46 passed after excluding Windows GPU-provider probe and physical ICMP loopback test. The loopback test was tried but no reply arrived in the restricted Linux environment; this is not evidence that Windows ping is broken. Linux lacks WPF/WindowsDesktop runtime, Windows performance counters and the owner's actual AMD/NVIDIA sensors, so neither the complete Windows suite nor physical sensor accuracy was verified.
- New regression fixtures: unknown/valid zero, malformed readings, stale/future timestamp, exact adapter VRAM, CPU reset, power scopes/source captions, measured meter override, unknown-load power estimates and conditional actions, FPS duplicate/out-of-order/short sample, game session statistics excluding missing readings.

## Required Windows QA before a public release (when the user is not rendering or playing)

Run the candidate from a separate test folder with normal user settings isolated; do not install new sensor drivers without approval. Use known-good reference telemetry already present on test machines.

| Scenario | Expected check |
| --- | --- |
| Windows 10 and 11, FA and EN, all six overlay layouts | Metrics remain in their selected slots; no clipping/overlap when 0, missing, source-specific GPU watt suffix, or 4-digit figures appear. Verify overlay drag/click-through still works. |
| AMD RX 6000+ where available, NVIDIA, optional Intel/hybrid | Compare selected card core temperature, hotspot, VRAM temperature, clock, load, fan %, RPM, VRAM use/size, volt and watts to the same *named* sensor in the reference tool over at least 10 readings idle and under an ordinary game. Record time-aligned samples and mismatch, never compare ASIC power to total board power. |
| Zero-RPM idle and unsupported sensors | Supported zero stays zero; unsupported or invalid sensor categories remain unavailable. For Intel/AMD hybrid, remove an external screen only after user permission and confirm missing/changed adapter data never becomes the other card's VRAM/load. |
| CPU counters and optional board module | CPU load idle and loaded, processor frequency, package temperature, package W, fan and board channels. Disable optional board sensors; unsupported readings should be unavailable; re-enable and confirm recovery. A stopped provider must not leave the old value as live. |
| System energy card and lower-right sidebar | With a verified input meter, both display the exact same measured total. Without one, both say estimate or unavailable if required inputs are absent; measured CPU/GPU components still show separately. Check history gaps are not recorded as zero; compare to calibrated wall meter only if one is available. |
| FPS | Observe known capped 60/120 fps game, compare time-aligned app presents to reference trace for the same process, switch focus to a browser and back; no unrelated process appears as the game's FPS. Verify idle short samples leave 1% low blank. Do not equate FPS to frame-generated/displayed output. |
| RAM, ping, network and game report | Compare physical RAM use, confirm 0 ms loopback when available and failure/changed target shows dash, verify download/upload unit conversion, play a short session while one sensor is unavailable (its stat must have no fake zeros). |
| Conditional shutdown rules | Use `--dry-run` only. Invalid counters should wait, not trigger shutdown. Valid below-threshold measurements should still count. |
| Performance | Compare idle/game CPU and memory overhead and responsiveness, including AMD driver load and Windows 10 with VPN tools. Review overlay graph and safe mode in the integrated candidate. |

Physical precision or a claim that every sensor is accurate requires these Windows checks; the cloud fixture results alone are insufficient.
