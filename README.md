# Webcam Brightness

Control the real backlight of an external HDMI monitor with a hand gesture captured by your laptop webcam.

Webcam Brightness is a small, tray-first Windows 11 app written in C# on .NET 10. It runs in your user session (no Windows service), performs hand tracking locally with ONNX Runtime, and talks to the monitor through the Windows DDC/CI APIs.

## How the gesture works

1. Hold your hand in front of the camera, palm toward the lens.
2. Close your hand into a **fist**. That grabs the current brightness.
3. While holding the fist, move it **up to brighten** or **down to dim**.
4. **Open your hand** to let go. Brightness stays at the last value.

The gesture is relative: closing the fist does not itself change brightness. The app records the current monitor brightness and palm height when the grab starts. Moving the fist by 10% of the camera-frame height changes brightness by 15 percentage points with the default sensitivity of 1.5.

The fist detector looks at the four non-thumb fingers. A closed fist has all four curled. Pointing, victory, and open-hand poses are not treated as grabs. While adjusting, one stray extended finger is tolerated; two extended fingers for two frames release the grab.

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
4. Click **Enable gesture control** (or press **Ctrl+Alt+B**, or use the same command in the tray menu). The webcam LED comes on while gesture control is enabled.
5. Make the grab-and-move gesture described above.
6. Click **Stop gesture control**, press **Ctrl+Alt+B** again, or use the tray command. The camera is released and its LED goes off.

Closing the control window with the X button only hides it to the notification area. Right-click the tray icon and choose **Exit** to quit completely. If gesture control is armed when you hide the window, it keeps running and the webcam LED stays on; stop gesture control first (or press **Ctrl+Alt+B**) if you want the camera released.

### Options

- **Start with Windows in the tray** adds a per-user entry under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. It starts without a window and **with gesture control off**; the camera is never armed automatically at sign-in. Toggle it off and on again if you move the app folder.
- **Show brightness overlay while adjusting** shows a small, non-activating brightness indicator near the bottom of the monitor containing the mouse pointer. It appears only for gesture-driven changes.
- **Camera number** selects the webcam index. Try 0 first, then 1 or 2 if the notebook exposes another camera first. The selector is disabled while gesture control is on.

The manual slider, monitor selector, and camera selector are disabled while gesture control owns brightness, so the two inputs cannot fight each other.

## Requirements and safety

- Windows 11 x64.
- A webcam (the Legion's built-in camera works).
- An external monitor connected through HDMI, or another connection that passes DDC/CI. Some docks, HDMI switches, and adapters do not pass DDC/CI; a direct HDMI cable is the most reliable setup.
- No administrator rights are required.

The app only controls the monitor's DDC/CI luminance. It tries the direct low-level **VCP 0x10** `GetVCPFeatureAndVCPFeatureReply` / `SetVCPFeature` path first, because many external monitors do not implement Windows' high-level brightness API correctly. If low-level reads are unsupported, it falls back to `GetMonitorBrightness` / `SetMonitorBrightness`. Both are in `dxva2.dll`; no vendor utility is needed. It does **not** use the laptop panel's WMI brightness, software gamma, or a dark overlay. Only monitors with a readable/controllable brightness range are listed.

Brightness is limited to **10–100%** for both the slider and the gesture. This floor keeps a recognition glitch or a wild hand movement from leaving the monitor black. The DDC/CI writer coalesces requests and sends at most one write per 120 ms.

### Why a tray app instead of a Windows service?

Windows services run in non-interactive Session 0, isolated from the logged-in desktop. DDC/CI physical-monitor handles come from the interactive desktop, and camera access is also session- and privacy-bound. A service in Session 0 therefore cannot reliably own either half of this app.

This app uses the correct boundary: a normal per-user tray app, started at sign-in when requested, owns the webcam, gesture engine, and DDC/CI writer. See Microsoft's [interactive services / Session 0 documentation](https://learn.microsoft.com/en-us/windows/win32/services/interactive-services).

## Privacy and resource use

- **Local only.** There is no runtime network code, telemetry, cloud inference, or upload. Camera frames are processed in memory and discarded. Frames are never saved or displayed in the main window.
- **Camera on demand.** No camera device or hand model is opened until gesture control is enabled. Stopping or exiting disposes the capture and inference session.
- **Camera LED is honest.** The LED stays on for as long as gesture control is armed, because the worker must keep reading frames to notice the next fist.
- **Efficient inference.** Capture is requested at 640×480. Frames are processed at most 15 times per second. Once a palm is found, the landmark model reuses that crop for two more processed frames before running full-frame palm detection again. A low-presence or missing hand forces immediate re-detection.
- **CPU inference.** ONNX Runtime uses the CPU execution provider with two inference threads; no GPU or DirectML runtime is required.
- **Slow I/O stays off the UI.** DDC/CI reads/writes run on a dedicated worker; camera and inference run on a separate worker. The tray/UI thread only handles messages and paints state.
- **Diagnostics are local too.** The optional diagnostics log contains monitor names, device IDs, raw brightness values, and Win32 error codes. It never receives camera frames or gesture imagery.

The gesture detector, DDC writer, and camera worker are all created lazily or owned by the tray app. With gesture control off, no camera capture or inference worker is running.

## Settings file

Settings live at:

```text
%LOCALAPPDATA%\WebcamBrightness\settings.json
```

The app writes this file itself. To tune sensitivity or CPU use, **exit the app first**, edit the file, then start it again:

```json
{
  "targetMonitorId": "...",
  "cameraIndex": 0,
  "gestureGain": 1.5,
  "targetFps": 15,
  "showOsd": true
}
```

- `gestureGain` (0.5–3.0): brightness percentage points per full frame-height of fist movement. Lower is slower/more precise; higher needs less hand travel.
- `targetFps` (5–30): upper bound on processed frames per second. Lower values save CPU battery; 15 is the default.
- `cameraIndex` (0–20): same as the camera selector.
- `targetMonitorId`: managed by the app when you choose a monitor.
- `showOsd`: same as the overlay checkbox.

Out-of-range values are clamped, and a missing or corrupt file falls back to defaults. The app never writes camera frames to disk.

## Troubleshooting

### "No DDC/CI-capable monitor responded"

- Turn DDC/CI **on** in the monitor's own menu. Some monitors have a separate "DDC/CI luminance" or similar option.
- Reconnect the HDMI cable directly, wake the monitor, and click **Refresh**. The app also re-enumerates automatically after Windows reports a display change.
- Try another HDMI port or cable. Cheap HDMI splitters, capture boxes, KVM switches, and some docks do not forward DDC/CI.
- The laptop's internal display normally does not expose brightness through DDC/CI; it is expected not to appear in this list.
- The monitor must answer the brightness read before it is listed. If the monitor is asleep or on a different input, wake it or switch to the PC input and refresh.
- If it still does not appear, right-click the tray icon and choose **Open diagnostics log**. The file is at `%LOCALAPPDATA%\WebcamBrightness\diagnostics.log` and is reset on each app launch. It records each display found, physical-monitor handle acquisition, and the result of both low-level VCP 0x10 and high-level brightness calls, which is enough to tell whether Windows sees the monitor at all and which DDC/CI path answered.
- Version 1.1.0 fixes both known causes of an empty list: the first build discarded dxva2's valid physical-monitor handle **0** (the handle Windows returns for the first physical monitor in a process), and it relied only on the high-level brightness API. This build accepts handle 0, retries physical-handle acquisition, tries low-level VCP 0x10 first, and records both paths in the diagnostics log.

### Camera problems

- The message names the camera number that failed. Close Camera, Teams, Zoom, or other apps using the webcam, then try the next camera number (1, 2, …).
- In **Settings → Privacy & security → Camera**, turn on camera access and **Let desktop apps access your camera**.
- If startup briefly shows "Starting the camera…" and then an error, wait for the worker to finish stopping, then click **Enable gesture control** again.

### The fist is not recognized

- Keep the whole hand in frame, at roughly arm's length, with the palm facing the camera.
- Use reasonably even, front lighting. Low light or strong backlight reduces hand-landmark confidence.
- Close all four fingers. The app deliberately does not treat pointing, victory, or an open hand as a grab.
- Hold the closed fist for about two processed frames (usually under 0.2 s at 15 fps). Open two or more fingers for two frames to release.
- A single missed frame is tolerated. If the hand is lost for more than three processed frames, the grab ends and brightness stops changing.

### The monitor stops responding

- Click **Refresh**. If a DDC/CI write fails, the app stops gesture control and clears the DDC device handle rather than repeatedly writing to a dead handle.
- A display reconnect triggers a debounced re-enumeration. While the monitor is unavailable, gesture control cannot be started.

### Startup entry

The "Start with Windows" option writes only to the current user's registry hive. If Windows rejects the entry, the checkbox reverts and the app shows a message. The app may be moved; toggle the option off and on after moving it so the stored exe path is refreshed.

## Repository layout

```text
src/WebcamBrightness.Core/
  Vision/          BlazePalm detector, 21-point landmarker, pipeline, tracker
  Gestures/        fist grab-and-drag state machine
  Display/         DDC/CI enumeration, device handles, coalescing brightness worker
  Configuration/   validated per-user JSON settings
  Models/          embedded MediaPipe Hands ONNX models
src/WebcamBrightness.App/
  Forms/           main control window and brightness overlay
  Services/        gesture worker, controller, startup registration, hotkey window
  TrayApplicationContext.cs
  Program.cs
tests/WebcamBrightness.Tests/
  Assets/          sample gesture photographs
  *.cs             dependency-free console test runner
.github/workflows/build.yml
licenses/          third-party license texts
THIRD-PARTY-NOTICES.md
```

### How the vision pipeline works

The app uses the two stages of Google's MediaPipe Hands, exported to ONNX Runtime by the [yakhyo/mediapipe-hand-landmark-onnx](https://github.com/yakhyo/mediapipe-hand-landmark-onnx) project:

1. **BlazePalm** letterboxes the 640×480 frame to 192×192, decodes 2,016 SSD anchors, and applies MediaPipe's weighted NMS. The palm box and its wrist→middle-MCP direction become a square rotated ROI (2.6× the palm width, shifted half a palm toward the fingers).
2. **Hand landmark** warps that ROI directly to 224×224, runs the 21-landmark network, maps the points back into full-frame pixels through the inverse affine, and supplies presence confidence and handedness.

The fist test is geometric and scale-independent: for the index, middle, ring, and pinky fingers, it compares fingertip-to-wrist distance with PIP-joint-to-wrist distance. Open fingers have a ratio around 1.2–1.4; closed fingers are around 0.5–0.8. The gesture state machine does the rest without any additional model.

The tracker reuses the most recent palm ROI for two frames and then re-detects. A low-presence or missing hand immediately forces fresh full-frame detection. The current implementation handles the best-scoring hand in the frame, which is sufficient for one-handed control.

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
- DDC percentage↔raw-range math;
- settings validation, atomic JSON round-trips, and corrupt-file fallback;
- the real ONNX pipeline on bundled sample images, including a real closed-fist image;
- rejecting a blank frame as having no hand;
- the palm-tracking path over consecutive frames.

### What CI cannot verify

GitHub's cloud runner has no Legion webcam and no HDMI DDC/CI monitor. Tests therefore validate the model pipeline and gesture logic, but real camera capture and real DDC/CI reads/writes must be checked on the notebook. This is why the app keeps DDC/CI device access isolated in `WebcamBrightness.Core.Display` and shows monitor/camera errors instead of failing silently.

## Third-party components

See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). In short:

- MediaPipe Hands models/topology and sample photos — Apache-2.0.
- ONNX Runtime — MIT.
- OpenCvSharp and OpenCV — Apache-2.0; OpenCV's bundled FFmpeg video I/O plugin is LGPL-2.1.
- `tests/WebcamBrightness.Tests/Assets/fist.jpg` — CC0, a resized copy of a photo by Wilfredo Rodríguez.

No license has been selected yet for this repository's original source code. The third-party components retain their own licenses as described above.
