# Webcam Brightness

Control the real backlight of an external HDMI monitor with your laptop webcam—either by a hand gesture, or automatically from ambient light.

Webcam Brightness is a small, tray-first Windows 11 app written in C# on .NET 10. It runs in your user session (no Windows service), processes everything locally, and talks to the monitor through DDC/CI.

## Two control modes

Only one mode runs at a time. Enabling one stops the other. While a mode owns brightness, the manual slider and monitor selector are disabled so the inputs cannot fight.

### Grab-and-drag gesture

1. Hold your hand in front of the camera, palm toward the lens.
2. Close your hand into a **fist**. That grabs the current brightness.
3. While holding the fist, move it **up to brighten** or **down to dim**.
4. **Open your hand** to let go. Brightness stays at the last value.

The gesture is relative: closing the fist does not itself change brightness. The app records the current monitor brightness and palm height when the grab starts. Moving the fist by 10% of the camera-frame height changes brightness by 15 percentage points with the default `gestureGain` of 1.5.

The fist detector looks at the four non-thumb fingers. A closed fist has all four curled. Pointing, victory, and open-hand poses are not treated as grabs. While adjusting, one stray extended finger is tolerated; two extended fingers for two frames release the grab.

### Ambient auto brightness

1. Set the monitor to a comfortable brightness in the current room, using the manual slider. (This becomes the starting anchor.)
2. Optionally set **Interval (seconds)** and **Light sensitivity** in the Ambient auto brightness section.
3. Click **Enable ambient auto**. The first valid webcam check calibrates to the current ambient light and current brightness; it does not change brightness on that first check.
4. At every interval the app briefly opens the webcam, measures ambient light, closes the webcam, and—if the light changed enough—applies a bounded brightness step. The camera is released between checks with **automatic exposure turned back on**.
5. Click **Stop ambient auto** to stop and release everything.

Auto mode follows changes relative to where it was enabled. With the default sensitivity of 12, ambient light getting twice as bright raises the target by 12 percentage points; half as bright lowers it by 12. It is not trying to guess an absolute "nice" brightness.

The control loop is intentionally conservative:

- Repeated checks must point the same way before the first adjustment.
- Each check changes brightness by at most 10 points.
- A 4-point deadband ignores small fluctuations.
- A smoothed (EMA) light reading and the median of five frames resist passing clouds, a person walking by, and sensor noise.
- Auto brightness is clamped to 20–100% by default. The manual controls and gesture use a 10–100% floor.
- If every sampled frame is black (for example a covered lens, closed lid, or privacy shutter), the check is discarded and does not lower brightness.
- If the camera is busy or unavailable, auto mode stays enabled, shows why, and retries at the next interval.

The auto curve uses an **anchor** rather than an absolute calibration. The first valid reading records `(ambient luminance, current brightness)`. Later targets are:

```text
target = anchorBrightness
       + autoSensitivity × log2(smoothedLuminance / anchorLuminance)
       + autoBiasPercent
```

With the defaults, a 2× ambient-light increase adds 12 points. The anchor is deliberately not persisted: every time you enable ambient auto it recalibrates to the room and brightness at that moment. If your idea of comfortable changes, simply stop auto, set a new brightness, and enable it again. `autoBiasPercent` and `autoMinimumPercent` in the settings file let you bias the curve without stopping.

Fixed exposure is used only for the app's own measurement frames. Before releasing the webcam—after every check, on Stop, and during normal shutdown—ambient auto switches DirectShow automatic exposure back on so other camera apps are not left with a dark, fixed-exposure feed. This cleanup was added in **v1.2.1**; v1.2.0 could leave the camera in fixed-exposure mode.

## Download and run

No build tools are needed on the notebook. GitHub Actions builds and tests the app and uploads a self-contained Windows x64 folder.

1. Open [the build workflow](https://github.com/xadcoh/wecam-brightness/actions/workflows/build.yml).
2. Pick the newest successful run on `main`.
3. Download the **WebcamBrightness-win-x64** artifact from the run's **Artifacts** section.
4. Extract the zip to a normal folder, for example `C:\Tools\WebcamBrightness\`. Keep all files in that folder together.
5. Run `WebcamBrightness.exe`.

The build is self-contained: the .NET runtime and all native libraries are in the folder, so installing .NET is not required.

The executable is unsigned. Windows SmartScreen may show a warning on first launch. Use **More info → Run anyway** only for the artifact produced by this repository's own workflow. If you prefer to avoid that, build from source and sign it with a certificate you trust.

## Using the app

1. Connect the external monitor over HDMI and enable **DDC/CI** in its on-screen menu.
2. Start Webcam Brightness. **Monitor (DDC/CI)** lists only monitors that answer the DDC/CI brightness query. If more than one is listed, choose the external monitor. Use **Refresh** after plugging in a monitor or changing inputs.
3. Use the **Monitor backlight** slider to confirm that DDC/CI works. DDC/CI writes can take a moment to appear.
4. Enable either **Ambient auto brightness** or **gesture control** as described above. The tray menu mirrors both commands. **Ctrl+Alt+B** toggles gesture control; there is no global hotkey for auto mode.
5. Stop the active mode to get the camera back and re-enable the manual slider. The gesture camera is held continuously while armed; the auto camera is opened only for short checks and is otherwise released.

Closing the control window with the X button only hides it to the notification area. Right-click the tray icon and choose **Exit** to quit completely. An active mode keeps running while the window is hidden (gesture keeps the camera LED on; ambient auto keeps making periodic checks). Stop it from the tray or the window first if you want the camera released.

### Options

- **Start with Windows in the tray** adds a per-user entry under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. It starts without a window and **with both control modes off**; the camera is never armed automatically at sign-in. Toggle it off and on again if you move the app folder.
- **Show brightness overlay while adjusting** shows a small, non-activating brightness indicator near the bottom of the monitor containing the mouse pointer. It appears for gesture-driven changes; automatic changes do not pop it up at every interval.
- **Camera number** selects the webcam index. Try 0 first, then 1 or 2 if the notebook exposes another camera first. The selector is disabled while either mode is on.
- **Interval (seconds)** (5–3600, default 20) and **Light sensitivity** (2–24, default 12) apply to ambient auto. They are disabled while auto is on; stop auto, change them, and enable it again to recalibrate with the new values.

## Requirements and safety

- Windows 11 x64.
- A webcam (the Legion's built-in camera works).
- An external monitor connected through HDMI, or another connection that passes DDC/CI. Some docks, HDMI switches, and adapters do not pass DDC/CI; a direct HDMI cable is the most reliable setup.
- No administrator rights are required.

The app only controls the monitor's DDC/CI luminance. It tries the direct low-level **VCP 0x10** `GetVCPFeatureAndVCPFeatureReply` / `SetVCPFeature` path first, because many external monitors do not implement Windows' high-level brightness API correctly. If low-level reads are unsupported, it falls back to `GetMonitorBrightness` / `SetMonitorBrightness`. Both are in `dxva2.dll`; no vendor utility is needed. It does **not** use the laptop panel's WMI brightness, software gamma, or a dark overlay. Only monitors with a readable/controllable brightness range are listed.

Manual and gesture brightness are limited to **10–100%**. Ambient auto is limited to its own configurable range (default **20–100%**). These floors keep a recognition glitch, a wild hand movement, or a stray dark camera reading from leaving the monitor unusable. The DDC/CI writer coalesces requests and sends at most one write per 120 ms.

### Why a tray app instead of a Windows service?

Windows services run in non-interactive Session 0, isolated from the logged-in desktop. DDC/CI physical-monitor handles come from the interactive desktop, and camera access is also session- and privacy-bound. A service in Session 0 therefore cannot reliably own either half of this app.

This app uses the correct boundary: a normal per-user tray app, started at sign-in when requested, owns the webcam, the gesture/ambient workers, and the DDC/CI writer. See Microsoft's [interactive services / Session 0 documentation](https://learn.microsoft.com/en-us/windows/win32/services/interactive-services).

## Privacy and resource use

- **Local only.** There is no runtime network code, telemetry, cloud inference, or upload. Camera frames are processed in memory and discarded. Frames are never saved or displayed in the main window.
- **Camera on demand.** No camera device or hand model is opened until gesture control is enabled. Ambient auto opens the webcam only for a short check at each interval and releases it afterward. Stopping either mode or exiting disposes the corresponding worker.
- **Camera LED is honest.** Gesture mode keeps the LED on because it reads continuously while armed. Auto mode's LED comes on briefly during each check and goes off when the camera is released. The automatic first calibration takes a few extra frames. Automatic exposure is restored before the camera is released after every check.
- **Efficient inference.** Gesture capture is requested at 640×480. Frames are processed at most 15 times per second. Once a palm is found, the landmark model reuses that crop for two more processed frames before running full-frame palm detection again. A low-presence or missing hand forces immediate re-detection.
- **Cheap ambient analysis.** Auto mode requests 320×240 and processes only the upper 35% of the view with a grayscale histogram/median—no neural network. Only about five frames per interval are analyzed.
- **CPU inference.** ONNX Runtime uses the CPU execution provider with two inference threads; no GPU or DirectML runtime is required. Auto mode does not involve ONNX Runtime.
- **Slow I/O stays off the UI.** DDC/CI reads/writes run on a dedicated worker; camera and inference run on separate workers. The tray/UI thread only handles messages and paints state.
- **Diagnostics are local too.** The diagnostics log contains monitor names, device IDs, raw brightness values, Win32 error codes, and ambient statistics such as luminance, clipped-pixel fraction, and exposure settings. It never receives camera frames or gesture imagery.

No gesture worker exists unless gesture control is enabled. No ambient worker exists unless ambient auto is enabled. Both are background workers owned by the tray app.

## Settings file

Settings live at:

```text
%LOCALAPPDATA%\WebcamBrightness\settings.json
```

The app writes this file itself. To tune values not exposed in the UI, **exit the app first**, edit the file, then start it again:

```json
{
  "targetMonitorId": "...",
  "cameraIndex": 0,
  "gestureGain": 1.5,
  "targetFps": 15,
  "showOsd": true,
  "autoIntervalSeconds": 20,
  "autoSensitivity": 12.0,
  "autoMinimumPercent": 20,
  "autoMaximumPercent": 100,
  "autoBiasPercent": 0.0,
  "autoDeadbandPercent": 4.0,
  "autoMaxStepPercent": 10.0,
  "autoExposure": -5.0,
  "autoRoiTopFraction": 0.35
}
```

Gesture and camera settings:

- `gestureGain` (0.5–3.0): brightness percentage points per full frame-height of fist movement. Lower is slower/more precise; higher needs less hand travel.
- `targetFps` (5–30): upper bound on processed gesture frames per second. Lower values save CPU battery; 15 is the default.
- `cameraIndex` (0–20): same as the camera selector.
- `targetMonitorId`: managed by the app when you choose a monitor.
- `showOsd`: same as the overlay checkbox.

Ambient auto settings:

- `autoIntervalSeconds` (5–3600, default 20): time between checks. Each check briefly opens the camera; shorter intervals react faster but wake the camera more often and spend more time sampling.
- `autoSensitivity` (2–24, default 12): target brightness points per doubling/halving of ambient light. Higher reacts more strongly.
- `autoMinimumPercent` (10–90, default 20) and `autoMaximumPercent` (20–100, default 100): auto-target limits. They must satisfy min < max; invalid pairs are normalized.
- `autoBiasPercent` (-30–30, default 0): shifts every auto target; positive is brighter.
- `autoDeadbandPercent` (1–15, default 4): targets within this many points of current brightness are ignored.
- `autoMaxStepPercent` (1–30, default 10): maximum change applied by one confirmed check.
- `autoExposure` (-10 to -1, default -5): fixed DirectShow exposure in log2 seconds for the app's measurement frames only (for example, -5 ≈ 1/32 s). Make it more negative if ambient readings are always clipped/near white; make it less negative if they are always near black. Exposure is locked during the short check so the camera does not auto-compensate the very light changes being measured, then automatic exposure is restored before release.
- `autoRoiTopFraction` (0.15–0.60, default 0.35): top portion of the camera frame used for the light reading. Keeping the upper region avoids most of the user's clothing and body.

Out-of-range values are clamped, and a missing or corrupt file falls back to defaults. The app never writes camera frames to disk. The auto anchor is not stored; each enable recalibrates.

## Troubleshooting

### "No DDC/CI-capable monitor responded"

- Turn DDC/CI **on** in the monitor's own menu. Some monitors have a separate "DDC/CI luminance" or similar option.
- Reconnect the HDMI cable directly, wake the monitor, and click **Refresh**. The app also re-enumerates automatically after Windows reports a display change.
- Try another HDMI port or cable. Cheap HDMI splitters, capture boxes, KVM switches, and some docks do not forward DDC/CI.
- The laptop's internal display normally does not expose brightness through DDC/CI; it is expected not to appear in this list.
- The monitor must answer the brightness read before it is listed. If the monitor is asleep or on a different input, wake it or switch to the PC input and refresh.
- If it still does not appear, right-click the tray icon and choose **Open diagnostics log**. The file is at `%LOCALAPPDATA%\WebcamBrightness\diagnostics.log` and is reset on each app launch. It records each display found, physical-monitor handle acquisition, and the result of both low-level VCP 0x10 and high-level brightness calls.
- Version 1.1.0 fixed both known causes of an empty list: dxva2's valid physical-monitor handle **0** (returned for the first physical monitor in a process) was being discarded, and the app relied only on the high-level brightness API. The app now accepts handle 0, retries physical-handle acquisition, tries low-level VCP 0x10 first, and records both paths.

### Ambient auto does not change brightness

- **The first check only calibrates.** With default settings, the first actual adjustment requires two checks pointing the same way, so allow about two intervals (roughly 40 s by default) after enabling. If light is unchanged, holding the same brightness is correct.
- **It follows relative changes.** Auto mode anchors to the ambient light and brightness at the moment it was enabled. Light must get brighter or darker from there to move the target. For a new baseline, stop auto, set brightness manually, then enable auto again.
- **Camera busy or unavailable.** Auto mode shows a message and retries at every interval. Close Camera, Teams, Zoom, or other apps using the webcam; check **Settings → Privacy & security → Camera → Let desktop apps access your camera**. Try another camera number.
- **Aim matters.** The analyzer reads the upper 35% of the camera view. Point it so that region sees the room (ceiling/wall), not just a dark corner or a bright lamp/window. Avoid having the monitor's own reflection dominate the upper crop; screen light on your face creates a small self-feedback loop.
- **Too sensitive or too sluggish.** Stop auto, adjust **Light sensitivity**, then enable auto again. Lower values make smaller brightness changes; higher values react more strongly. Strength of the response also depends on the fixed exposure.
- **Always dark, always clipped, or mismapped.** Check the diagnostics log (`Open diagnostics log` in the tray menu) for lines beginning `[AmbientAuto]`. They include raw light median, clipped-pixel percentage, current/anchor/desired brightness, and the camera's exposure readback. If `clipped` is almost always high, make `autoExposure` more negative; if light values are near 0–2 in a visibly lit room, make it less negative. If the camera driver refuses manual exposure, the log says so and readings will be less responsive; try another camera index.
- **Camera LED blinks every interval.** That is expected: auto mode opens the camera, discards warm-up frames, samples five frames, then releases it. The LED should be off between checks unless another app is using the camera. A solid LED while auto is on means a check may be in progress or the driver/camera is busy.

### Webcam feed is very dark after stopping ambient auto

Version 1.2.0 set the webcam to manual exposure (`autoExposure`, default -5) for its measurements but did not switch automatic exposure back on when releasing the camera. Some camera drivers retain that setting, so Windows Camera, Teams, and other apps then look very dark.

**Use v1.2.1 or newer.** It always restores automatic exposure before releasing the webcam after every check. To recover a camera already left dark:

1. Exit Webcam Brightness completely from the tray and close other camera apps.
2. Download and extract the v1.2.1 build.
3. Run the reset once from the Run dialog or a terminal:

   ```powershell
   .\WebcamBrightness.exe --reset-camera
   ```

   If the camera is not number 0, pass the index: `.\WebcamBrightness.exe --reset-camera 1`. The reset opens that camera through DirectShow, turns automatic exposure back on, releases it, writes an `exposure reset:` line to the diagnostics log, and shows a confirmation message. It exits without starting the tray app.

If the reset cannot open the camera, close every app using it and try again. As an alternative that does not depend on this app, disable and re-enable the webcam under **Device Manager → Cameras** (or restart Windows) to reload the driver defaults. If the feed is still dark after a successful reset, check the laptop's camera privacy shutter/switch and give automatic exposure a few seconds in a normally lit room.

### Camera problems

- The message names the camera number that failed. Close Camera, Teams, Zoom, or other apps using the webcam, then try the next camera number (1, 2, …).
- In **Settings → Privacy & security → Camera**, turn on camera access and **Let desktop apps access your camera**.
- If startup briefly shows "Starting the camera…" and then an error, wait for the worker to finish stopping, then click the mode's enable button again.

### The fist is not recognized

- Keep the whole hand in frame, at roughly arm's length, with the palm facing the camera.
- Use reasonably even, front lighting. Low light or strong backlight reduces hand-landmark confidence.
- Close all four fingers. The app deliberately does not treat pointing, victory, or an open hand as a grab.
- Hold the closed fist for about two processed frames (usually under 0.2 s at 15 fps). Open two or more fingers for two frames to release.
- A single missed frame is tolerated. If the hand is lost for more than three processed frames, the grab ends and brightness stops changing.

### The monitor stops responding

- Click **Refresh**. If a DDC/CI write fails, the app stops gesture control and ambient auto and clears the DDC device handle rather than repeatedly writing to a dead handle.
- A display reconnect triggers a debounced re-enumeration. While the monitor is unavailable, neither automatic mode can be started.
- Changing the output monitor, camera number, auto interval, or sensitivity stops ambient auto; enable it again to recalibrate.

### Startup entry

The "Start with Windows" option writes only to the current user's registry hive. If Windows rejects the entry, the checkbox reverts and the app shows a message. The app may be moved; toggle the option off and on after moving it so the stored exe path is refreshed.

## Repository layout

```text
src/WebcamBrightness.Core/
  Vision/          BlazePalm detector, 21-point landmarker, pipeline, tracker
  Gestures/        fist grab-and-drag state machine
  Lighting/        upper-ROI grayscale analyzer and anchor-based auto policy
  Display/         DDC/CI enumeration, device handles, coalescing brightness worker
  Configuration/   validated per-user JSON settings
  Models/          embedded MediaPipe Hands ONNX models
src/WebcamBrightness.App/
  Forms/           main control window and brightness overlay
  Services/        gesture worker, ambient auto worker, controller, startup, hotkey window
  TrayApplicationContext.cs
  Program.cs
tests/WebcamBrightness.Tests/
  Assets/          sample gesture photographs
  *.cs             dependency-free console test runner
.github/workflows/build.yml
licenses/          third-party license texts
THIRD-PARTY-NOTICES.md
```

### How the gesture vision pipeline works

The app uses the two stages of Google's MediaPipe Hands, exported to ONNX Runtime by the [yakhyo/mediapipe-hand-landmark-onnx](https://github.com/yakhyo/mediapipe-hand-landmark-onnx) project:

1. **BlazePalm** letterboxes the 640×480 frame to 192×192, decodes 2,016 SSD anchors, and applies MediaPipe's weighted NMS. The palm box and its wrist→middle-MCP direction become a square rotated ROI (2.6× the palm width, shifted half a palm toward the fingers).
2. **Hand landmark** warps that ROI directly to 224×224, runs the 21-landmark network, maps the points back into full-frame pixels through the inverse affine, and supplies presence confidence and handedness.

The fist test is geometric and scale-independent: for the index, middle, ring, and pinky fingers, it compares fingertip-to-wrist distance with PIP-joint-to-wrist distance. Open fingers have a ratio around 1.2–1.4; closed fingers are around 0.5–0.8. The gesture state machine does the rest without any additional model.

The tracker reuses the most recent palm ROI for two frames and then re-detects. A low-presence or missing hand immediately forces fresh full-frame detection. The current implementation handles the best-scoring hand in the frame, which is sufficient for one-handed control.

### How ambient light measurement works

Auto mode is a small, separate worker with no ONNX involvement:

1. Open the camera (DirectShow first, then Media Foundation) with the selected camera index and request 320×240.
2. On DirectShow, switch off auto exposure and set the fixed `autoExposure` value. Discard six warm-up frames so stale auto-exposed frames cannot spoof the reading.
3. Sample five frames. For each, crop the top `autoRoiTopFraction` of the view, convert to grayscale, and take the median. The median resists small bright hotspots such as a lamp; clipping (gray ≥ 250) is counted and logged.
4. Take the median luminance across the five frames. Before releasing the camera—including on failure or cancellation—set DirectShow automatic exposure back on (`AutoExposure = 0.75`), then release it and process/report the reading.
5. Feed that luminance and the current DDC brightness to `AmbientBrightnessPolicy`: EMA smoother → anchor-based log2 curve → deadband → two-sample direction confirmation → bounded step → rate-limited DDC/CI write.

If no usable frame arrives, nothing is written and the worker retries at the next interval.

## Building

### GitHub Actions (no local tools)

[`.github/workflows/build.yml`](.github/workflows/build.yml) runs on `windows-latest`:

1. installs the .NET 10 SDK;
2. restores and builds the solution;
3. runs the console test suite;
4. publishes a self-contained `win-x64` app with no debug symbols;
5. checks that `WebcamBrightness.exe`, `OpenCvSharpExtern.dll`, and `onnxruntime.dll` are present;
6. uploads the folder as the **WebcamBrightness-win-x64** artifact.

The workflow runs on pushes to `main`, pull requests, and manual dispatches. The repository is public, so standard GitHub-hosted runners are free; the build uses only the included allowance.

### Locally (optional)

Install the .NET 10 SDK, then from the repository root:

```powershell
dotnet run --project tests/WebcamBrightness.Tests/WebcamBrightness.Tests.csproj -c Release

dotnet publish src/WebcamBrightness.App/WebcamBrightness.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:DebugType=None -p:DebugSymbols=false `
  -o artifacts/WebcamBrightness-win-x64
```

Visual Studio or the full Windows SDK is not needed. The projects target .NET 10 and restore only NuGet packages.

The tests cover:

- grab entry timing, vertical brightness mapping, clamping, release hysteresis, lost-hand grace, and dead zones;
- rejection of pointing/victory/open poses as grabs;
- ambient upper-ROI median, clipped-hotspot fraction, black-frame rejection, and ignoring the bright lower region outside the ROI;
- auto calibration, log2 sensitivity, deadband, two-sample confirmation, bounded stepping, direction-change resets, target clamping, bias, and EMA smoothing;
- settings validation and auto-setting normalization, atomic JSON round-trips, and corrupt-file fallback;
- the real ONNX pipeline on bundled sample images, including a real closed-fist image;
- rejecting a blank frame as having no hand;
- the palm-tracking path over consecutive frames.

### What CI cannot verify

GitHub's cloud runner has no Legion webcam and no HDMI DDC/CI monitor. Tests validate the model pipeline, ambient math/policy, and gesture logic; actual camera capture, locked exposure on the specific webcam, and real DDC/CI writes must be checked on the notebook. The app keeps those paths isolated and reports monitor/camera errors instead of failing silently.

## Third-party components

See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). In short:

- MediaPipe Hands models/topology and sample photos — Apache-2.0.
- ONNX Runtime — MIT.
- OpenCvSharp and OpenCV — Apache-2.0; OpenCV's bundled FFmpeg video I/O plugin is LGPL-2.1.
- `tests/WebcamBrightness.Tests/Assets/fist.jpg` — CC0, a resized copy of a photo by Wilfredo Rodríguez.

No license has been selected yet for this repository's original source code. The third-party components retain their own licenses as described above.
