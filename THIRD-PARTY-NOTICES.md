# Third-party notices

Webcam Brightness includes and redistributes the following third-party works. The license texts are in the [`licenses`](licenses) folder.

## MediaPipe Hands models and sample photos

The two ONNX models embedded in `WebcamBrightness.Core` are:

- `palm_detection_full_Nx3x192x192.onnx`
- `hand_landmark_full_Nx3x224x224.onnx`

They are downloaded from the **weights** release of [yakhyo/mediapipe-hand-landmark-onnx](https://github.com/yakhyo/mediapipe-hand-landmark-onnx), which also documents their provenance:

- Copyright 2026 Yakhyokhuja Valikhujaev and contributors.
- Based on Google's MediaPipe Hands models and topology (Apache-2.0).
- Weights sourced through PINTO0309's ONNX conversions in [PINTO_model_zoo](https://github.com/PINTO0309/PINTO_model_zoo).
- Licensed under Apache-2.0. See [`licenses/Apache-2.0.txt`](licenses/Apache-2.0.txt).

The following test photographs under `tests/WebcamBrightness.Tests/Assets/` come from the same project's `assets/test_images/` folder and are MediaPipe test assets under Apache-2.0:

- `victory.jpg`
- `pointing_up.jpg`
- `woman_hands.jpg`

`tests/WebcamBrightness.Tests/Assets/fist.jpg` is a resized copy of [Baby's closed fist.jpg](https://commons.wikimedia.org/wiki/File:Baby%27s_closed_fist.jpg) by Wilfredo Rodríguez (Wilfredor), dedicated to the public domain under [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/). It was resized for the test suite; the original is available at Wikimedia Commons.

## ONNX Runtime

- **Microsoft.ML.OnnxRuntime** 1.32.0 and its managed/native runtime components.
- Copyright (c) Microsoft Corporation.
- MIT License. See [`licenses/ONNX-Runtime-LICENSE.txt`](licenses/ONNX-Runtime-LICENSE.txt).
- Additional third-party notices are in [`licenses/ONNX-Runtime-ThirdPartyNotices.txt`](licenses/ONNX-Runtime-ThirdPartyNotices.txt).
- Project: https://github.com/microsoft/onnxruntime

## OpenCvSharp and OpenCV

- **OpenCvSharp4** and **OpenCvSharp4.runtime.win** 4.14.0.20261127.
- Copyright 2008-2026 shimat and contributors.
- Apache-2.0. See [`licenses/OpenCvSharp-LICENSE.txt`](licenses/OpenCvSharp-LICENSE.txt) and [`licenses/Apache-2.0.txt`](licenses/Apache-2.0.txt).
- Project: https://github.com/shimat/opencvsharp

The OpenCvSharp runtime package includes OpenCV and an FFmpeg video I/O plugin (`opencv_videoio_ffmpeg4140_64.dll`). OpenCV is distributed under Apache-2.0. The bundled FFmpeg build is distributed under LGPL-2.1; see [`licenses/LGPL-2.1.txt`](licenses/LGPL-2.1.txt), https://ffmpeg.org/legal.html, and https://opencv.org/license/ for source and license details.

## Other runtime components

The self-contained publish artifact also contains Microsoft's .NET runtime and Windows Desktop runtime. Those components are covered by their own licenses and third-party notices, available from https://github.com/dotnet/runtime and in the published output.

No third-party code is modified in this repository.
