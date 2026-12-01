# VI Adaptive Engine v0.6.1 — preview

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
This version changes the native Windows launcher, not the underlying GPU/streaming algorithms. Existing memory safeguards and shader cache behavior remain upstream. Use controlled A/B tests: same save, route, driver, settings and warm-cache state; compare native frame-time p95/p99, stalls over 50/100 ms, memory and exit status. Test one variable per run. Do not equate generated frames with native FPS.
Planned: frame-time ingestion and benchmark comparison, explicit memory budget instrumentation in Rust, and adaptive texture prefetch/LOD only where the engine supports it. No hot graphics setting changes or automatic game-process termination are introduced by this version.
