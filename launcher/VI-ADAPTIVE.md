# VI Adaptive Engine v0.9 — preview

Independent, unofficial fork of Foxhound. Original procedural sunset artwork; no game art or assets are included. GPL-3.0-or-later. Keep the executable, engine and accompanying files together.

## Installation
1. Download the Windows artifact from Actions after the build succeeds, and unzip both archive layers if present.
2. Open VI-Adaptive-Engine.exe. Import your legally obtained compatible Xbox executable (or the folder containing it) and matching complete resource folder once. After a successful local copy the launcher remembers the resolved executable, so the original download location is no longer needed. Click the banner to choose a local image; right-click to restore original artwork. No image is uploaded. The engine requires the executable beside the resources: with consent the launcher copies only the executable into that folder, never overwriting a different file.
3. For DLSS, obtain the Streamline SDK from the official NVIDIA repository and select its folder. It is not redistributed here.
4. Choose Recommended settings. Start at the native 30 fps target with Frame Generation disabled; use a Windows-managed page file and sufficient free SSD space. These are conservative starting points, not measured FPS guarantees.
5. Press JOUER. Existing Foxhound shader translation and pipeline warm-up remain intact. On the first visit to a scene, some pipelines may still compile during gameplay.

## Diagnostics
Logs remain on this PC in %LOCALAPPDATA%\foxhound\logs. The native engine log retains its existing detailed output and frame-time messages when full logging is enabled. Keep Log = Full for testing.
- session.txt: UTC markers, build sizes and engine metadata, exit code (decimal and hexadecimal), elapsed time, memory-pressure summary, suggested next test.
- telemetry.csv: every 2 seconds, available system RAM, total RAM, memory commit and limit, process working set/private bytes, normalized process CPU, threads and handles.
- gpu.csv: approximately every 5 seconds on NVIDIA if nvidia-smi is installed in a standard system location. Adapter-wide GPU utilization, VRAM and temperature, not per-process VRAM. A timeout prevents an unresponsive tool from blocking the game.
- prepare.log: shader and pipeline preparation.
- launcher-errors.log: launcher exceptions if any.
Export logs builds a local ZIP of the latest session and relevant preparation logs. Review before sharing: raw engine logs can contain local paths. Never publish proprietary content, dumps, captures, shader caches or game files to GitHub. Nothing is sent automatically.
A power loss or hard PC freeze may prevent an END marker; earlier flushed samples remain best-effort. The launcher cannot guarantee recovery from a GPU driver hang.

## Development
This version also changes the engine's speculative 64 KiB buffer refill: when the existing host memory pressure/critical commit guard is active, it suspends optional new allocations and resumes after recovery; if speculative allocation fails it backs off rather than busy-looping. Existing buffers remain available and no live resources are removed. Shader/pipeline preparation worker counts are capped using current available physical and commit memory (up to 8 shader threads and 4 pipeline processes on a 32 GiB host); empty shader caches and non-skipped preparation failures trigger a check instead of proceeding silently. This is not a measured improvement in gameplay FPS. Use controlled A/B tests: same save, route, driver, settings and warm-cache state; compare native frame-time p95/p99, stalls over 50/100 ms, memory and exit status. Test one variable per run. Do not equate generated frames with native FPS.
Planned: frame-time ingestion and benchmark comparison, explicit memory budget instrumentation in Rust, and adaptive texture prefetch/LOD only where the engine supports it. No hot graphics setting changes or automatic game-process termination are introduced by this version.

## v0.7 Live Studio and adaptive streaming
- Use **Preparer les shaders sans lancer le jeu** to translate available shaders and warm known pipelines without starting the title. No new scene's exact PSO combinations can be promised before the engine encounters them. The pipeline book remains local; upstream warm-up already prioritizes previously used pipelines.
- F1 opens Live Studio over the game using the existing launcher window/key protocol. The game keeps running. It displays the latest render FPS, CPU submission time, GPU wait time, DXGI process local VRAM budget/usage, queued texture slots, draws, p95/p99 and stall counts plus RAM/commit and selected error alerts. These are measurements from the layer, not a generated-FPS guarantee.
- Select an area manually (dense city, road, countryside, water, interior, cutscene); the engine does not expose a verified player position. Mark a visual or stutter defect to associate a timestamp and area. The per-session zones.csv is included in diagnostic ZIPs. Local zone-history-v1.tsv stores cumulative numeric observations across runs (mixed profiles; not an A/B benchmark). No game assets or coordinates are stored in the repository.
- Experimental Streaming adaptatif (off by default; restart required) observes actual mean frame time, submission time and texture time each measurement window. Three busy samples (>38 ms frame, >24 ms submission, >3 ms texture) enable a 6 ms soft ceiling on optional texture passes when the due queue is below 1024 and catch-up is inactive. Five calm samples restore the normal cap. Required work and the existing memory protection are retained. The change can delay some textures, and may not increase FPS; test against the unchanged mode on the same route.
- Automatic geography recognition, zone-specific shader prediction, LOD changes and a complete first-visit pipeline cache are not implemented. Do not copy caches between incompatible driver/engine versions or publish them.

## v0.8 Anti-stutter preview
- Pipeline wait telemetry records cumulative and maximum wait microseconds, count and unfinished waits per sample window, plus outstanding compilation count. The F1 studio displays queue depth, maximum wait and unfinished waits. Total wait is across threads, not a single-frame duration.
- Experimental anti-stutter streaming mode defers only not-yet-started early speculative pipeline jobs during host memory pressure. Requested pipelines and screen passes retain priority and existing wait budgets; running compilers are not interrupted. The queue checks recovery every 250 ms if deferred. Slow-job concurrency follows the actual worker count.
- Bounded local first-use history (up to 32,768 opaque pipeline keys) prioritizes previously requested pipelines in the order observed in the last session, then older keys. Offline preparation uses that order; this is not prediction of an unseen geographical area. No shader bytecode or coordinates are stored in the repository.
- Compare reference and experimental mode with the same save/route/driver and warmed-cache condition; inspect p95/p99, stalls over 50/100 ms, pipeline waits, textures and VRAM. Keep native 30 fps as the initial target. Automatic location recognition, full predictive scene loading, dynamic LOD, runtime graphics resolution adaptation and changes to frame clock timing remain unimplemented; no FPS gain or crash elimination is claimed.

## v0.9 Dashboard and controllers
- Five-page game dashboard: home, library, performance, controllers and diagnostics. Persistent launch button and status; original local artwork or user-selected banner. Existing configuration and engine logic are retained.
- Controller page tests connected XInput pads (first available slot, raw sticks, triggers and button mask) while visible. Native PlayStation HID is supported by the upstream GameInput bridge; the launcher XInput test does not detect raw HID devices. Windows joy.cpl is available for additional testing. This is not a new gamepad driver or full controller navigation of the launcher. In-game support and vibration must be verified with physical hardware.
- No game art, game files or proprietary SDKs are bundled. This UI has not yet been visually tested on a physical Windows PC.
