# Where the two neural networks come from

LookLeap for Windows finds the face and its landmarks with two small neural
networks. Both travel inside `LookLeap.Vision.dll` as embedded resources. At
start-up the library joins the parts, checks the SHA-256 of each model against
constants in `src/LookLeap.Vision/ModelStore.cs`, and refuses to run on a
mismatch. No model file is read from disk and nothing is downloaded at run time.

Only model files are used. The MediaPipe runtime library is not used.

## What ships

| File in `src/LookLeap.Vision/Models/` | Bytes | SHA-256 |
|---|---:|---|
| `face_landmarks.onnx.part00` … `part04`, joined in order | 2,435,292 | `6ae18e373f00d3950f4bac6dfc530a3e7e04905921ce00b9f833e8542be5cbb8` |
| `face_detection_yunet_2023mar_dynamic.onnx` | 229,746 | `21642bd2e3f563a5ff4245f72ff8411c590e764ed8a301b9a9f8111ef551348d` |

The landmark network is stored in parts of at most 600,000 bytes because the
repository cannot take larger files:

| Part | Bytes | SHA-256 |
|---|---:|---|
| `face_landmarks.onnx.part00` | 600,000 | `97289b7b7e227887450f4bef8357701d37ce0dd9df5a2a7f9aa2e2f46eef3eba` |
| `face_landmarks.onnx.part01` | 600,000 | `b063bc6a8a90c298f7bedaea2433beaaf90be5afebf3c6f67f8efaa6580c19bb` |
| `face_landmarks.onnx.part02` | 600,000 | `9fc158bf84aa935e4b76e336c5efd95748a79e92a9cf34babda9ffa0a51e6951` |
| `face_landmarks.onnx.part03` | 600,000 | `006a727e7f7612e1ecb6763c77dcf335d48fec40efc45a36e721dbe0431fc6ec` |
| `face_landmarks.onnx.part04` | 35,292 | `5b3fbb8f19101e709803bae908ec642c2e5372b6c97bbdffe7ac9672a6e00b82` |

## The originals

| Model | Source | Licence | Bytes | SHA-256 |
|---|---|---|---:|---|
| MediaPipe Face Landmarker bundle `face_landmarker.task` (float16, version 1) | https://storage.googleapis.com/mediapipe-models/face_landmarker/face_landmarker/float16/1/face_landmarker.task | Apache-2.0 (Google) | 3,758,596 | `64184e229b263107bc2b804c6625db1341ff2bb731874b0bcc2fe6544e0bc9ff` |
| … of which `face_landmarks_detector.tflite` (FaceMesh V2) is used | inside the bundle, which is a zip | Apache-2.0 | 2,553,590 | `c7d54204ce0448474c7f3fa9af494787c0965cbdd6f20fc72867e43046bd43d5` |
| YuNet `face_detection_yunet_2023mar.onnx` | https://github.com/opencv/opencv_zoo/raw/main/models/face_detection_yunet/face_detection_yunet_2023mar.onnx | MIT (Shiqi Yu) | 232,589 | `8f2383e4dd3cfbb4553ea8718107fc0423210dc964f9f4280604804ed2552fa4` |

The licence texts are next to this file: `LICENSE-mediapipe-Apache-2.0.txt` and
`LICENSE-yunet-MIT.txt`. The other files in the MediaPipe bundle (its own face
detector, the blendshape network, the geometry metadata) are not used and not
shipped.

## How the shipped files are made

`sh build_models.sh` does everything below, checks every checksum on the way,
and writes the files into `src/LookLeap.Vision/Models/`. It was run from
scratch (new download, new Python environment) and reproduced the shipped files
bit for bit. The steps:

```sh
# the originals
curl -sSL -o face_landmarker.task https://storage.googleapis.com/mediapipe-models/face_landmarker/face_landmarker/float16/1/face_landmarker.task
curl -sSL -o face_detection_yunet_2023mar.onnx https://github.com/opencv/opencv_zoo/raw/main/models/face_detection_yunet/face_detection_yunet_2023mar.onnx
unzip face_landmarker.task face_landmarks_detector.tflite

# the tools (Python 3.9; TensorFlow is only needed to read the .tflite file)
python3 -m venv venv
./venv/bin/pip install "tensorflow-cpu==2.15.1" "tf2onnx==1.16.1" "onnx==1.17.0" "numpy==1.26.4"

# landmark network: TensorFlow Lite -> ONNX (our own conversion), then tidied
./venv/bin/python -m tf2onnx.convert --tflite face_landmarks_detector.tflite --output face_landmarks_tf2onnx.onnx --opset 13
./venv/bin/python finish_landmarks_onnx.py face_landmarks_tf2onnx.onnx face_landmarks.onnx

# face detector: declared input size made variable
./venv/bin/python make_yunet_dynamic.py face_detection_yunet_2023mar.onnx face_detection_yunet_2023mar_dynamic.onnx

# the landmark network in parts of at most 600 KB
split -b 600000 -d -a 2 face_landmarks.onnx ../src/LookLeap.Vision/Models/face_landmarks.onnx.part
```

### Landmark network

The ONNX file is our own conversion of the official `.tflite` with tf2onnx
1.16.1 (opset 13, TensorFlow 2.15.1). `finish_landmarks_onnx.py` then does two
things that do not change what the network computes:

1. **Canonical names.** tf2onnx invents names with running numbers that differ
   from run to run, so two conversions are never byte-identical. The script
   renames every tensor and node after its position in the graph. Three
   independent conversions then gave the same SHA-256, and so did the run from
   scratch with `build_models.sh`.
2. **Weights back in 16-bit floats.** The official model stores its weights as
   float16 and widens them when it runs; tf2onnx writes them as float32, which
   doubles the file (4.9 MB). Every value is exactly a float16 value (the script
   checks each tensor and stops otherwise), so they are stored as float16 with a
   `Cast` to float32 in front. ONNX Runtime folds the casts when it loads the
   model: the optimised graph is the same as for the float32 file (106 Conv,
   69 PRelu, no Cast), it runs at the same speed, and its outputs are identical
   bit for bit to those of the plain tf2onnx file.

Inputs and outputs are unchanged: `input_12` is 1 × 256 × 256 × 3, red-green-blue,
0 to 1. `Identity` holds 478 landmarks as x, y, z in pixels of the 256-pixel
input (468 on the face, 10 on the irises). `Identity_1` is the face-presence
score before the sigmoid; the library applies the sigmoid. `Identity_2` is not
used.

### Face detector

OpenCV Zoo's file declares a fixed 1 × 3 × 640 × 640 input, and ONNX Runtime
rejects any other size. The network itself is fully convolutional, so
`make_yunet_dynamic.py` rewrites only the declared shapes (input height and
width, the number of cells in the outputs) and drops the recorded intermediate
shapes. No node and no weight is touched (the script asserts it). At 640 × 640
the edited file's twelve outputs are identical to the original's (largest
difference 0.0 on a random input). The library runs it on a reduced copy of the
frame, 320 × 256 for a 640 × 480 camera.

## Proof that the ONNX landmark network answers like the original

`verify_landmarks_onnx.py` runs the original `.tflite` (pip package
`tflite-runtime` 2.14.0) and the shipped ONNX file (`onnxruntime`) on the same
inputs: the three test pictures, cropped the way the library crops them, once
from the detector's box and once from the landmarks as when tracking.

```sh
python3 -m pip install "numpy<2" tflite-runtime==2.14.0 onnxruntime pillow
python3 verify_landmarks_onnx.py --tflite face_landmarks_detector.tflite
```

Measured here (Python 3.9, onnxruntime 1.19.2, Linux x64):

| Picture | Crop | Largest landmark difference | Presence difference (before sigmoid) |
|---|---|---:|---:|
| face-image-left | from the detector's box | 0.000198 px | 0.000013 |
| face-image-left | from the landmarks | 0.000183 px | 0.000008 |
| face-centre | from the detector's box | 0.000183 px | 0.000010 |
| face-centre | from the landmarks | 0.000153 px | 0.000008 |
| face-image-right | from the detector's box | 0.000198 px | 0.000007 |
| face-image-right | from the landmarks | 0.000183 px | 0.000002 |

**Largest absolute difference in the landmark outputs: 0.000198 pixels of the
256-pixel input** (about one five-thousandth of a pixel; landmark values are of
the order of 100, so this is the last bits of a 32-bit float).

The same check was made on the shipped library itself. The test suite writes
the exact tensor the C# code feeds the network, and what it got back from ONNX
Runtime 1.26.0, when asked to; the script feeds those tensors to the `.tflite`
model:

```sh
LOOKLEAP_VISION_DUMP=/tmp/dumps dotnet test tests/LookLeap.Vision.Tests
python3 verify_landmarks_onnx.py --tflite face_landmarks_detector.tflite --dumps /tmp/dumps
```

Largest difference, C# library against the `.tflite` model on the library's own
inputs: 0.000198 px for the landmarks, 0.000019 for the presence value.

## The inference runtime: pinned to ONNX Runtime 1.26.0, on purpose

The library uses the NuGet package `Microsoft.ML.OnnxRuntime` (MIT), CPU only,
pinned to exactly 1.26.0. Read this before changing the version.

**Newer official binaries send telemetry.** From 1.29.0 on, the official ONNX
Runtime binaries for Linux and macOS contain Microsoft's 1DS telemetry client.
This was not only read in the files, it was seen at work: test runs with 1.32.0
on Linux created `~/.cache/Microsoft/DeveloperTools/.onnxruntime/` with a
persistent device identifier and a database of queued events (process start
with the path of the executable and the operating system, session creation,
model load, run-time performance), addressed to
`https://mobile.events.data.microsoft.com/OneCollector/1.0`. ONNX Runtime's own
`docs/Privacy.md` describes this and says it is on by default in official
builds. That is the very thing LookLeap promises not to do.

Checked by searching every native binary of the package for the client's
upload address and switches:

| Package version | linux-x64, linux-arm64, osx-arm64 | win-x64, win-arm64 |
|---|---|---|
| 1.19.2, 1.22.0, 1.26.0, 1.27.1, 1.28.0 | no uploader | no uploader; Windows event tracing provider (see below) |
| 1.29.0, 1.30.0, 1.31.1, 1.32.0 | 1DS uploader present | no uploader found; Windows event tracing provider |

**Windows.** Every official Windows build, 1.26.0 included, registers an event
tracing (ETW TraceLogging) provider named `Microsoft.ML.ONNXRuntime` and writes
usage events to it; Windows itself decides, by the user's diagnostic-data
setting, whether such events go to Microsoft. `FaceAnalyzer` switches these
events off with `OrtEnv.DisableTelemetryEvents()` before it creates a session.
According to ONNX Runtime's documentation one initialisation event may already
have been written by then. Removing the provider altogether needs a private
build of ONNX Runtime with `--no_telemetry`; that is a decision for the app's
packaging, not something this library can do.

**1.26.0 is also the fastest.** One run of the landmark network on one thread,
on the build machine (Intel Xeon 2.5 GHz, 2 virtual cores, shared with other
work, so the best of several rounds of 20 runs is given):

| ONNX Runtime | Milliseconds |
|---|---:|
| 1.22.0 | 14.3 |
| 1.26.0 | 14.1 |
| 1.27.1 | 25.2 |
| 1.28.0 | 24.9 |
| 1.32.0 | 21.5 |

**The guard.** The test `TheInferenceRuntimeCannotUploadTelemetry` searches
every native ONNX Runtime binary in the test output, for all platforms, for the
uploader's marks and fails if it finds one. Before moving to a newer version:
run that test, and look for a new `.onnxruntime` directory under the user's
cache directory after a test run.

## Choices in the pipeline that were measured

* **Patch for a tracked face: landmark bounds × 1.5** (a quarter of their size
  added on every side), which is MediaPipe's own setting. It is the only scale
  at which looking again at the same picture gives the same answer; at × 1.25
  the values drift from frame to frame (yaw by 0.02, eyeX by 0.03 on the turned
  pictures), and above × 1.65 the presence score starts to fall.
* **A patch that came from the detector is looked at twice.** YuNet's boxes are
  looser than the landmarks', and the first answer differs from the tracked
  answer by up to 0.08 on the turned pictures. Re-centring on the landmarks
  and looking once more brings that down to 0.03 or less, so values hardly
  jump when the face is found again.
* **Head angles from four points** (outer eye corners 33 and 263, forehead 10,
  chin 152). A weighted rigid fit of MediaPipe's canonical face model (its 33
  Procrustes points, and all 468) was tried as well: it gave the same yaw within
  0.01 rad and the same jitter under disturbed crops (0.005 rad for the frontal
  picture, 0.013 rad for the turned ones, for both methods), so the simpler
  method stayed.
* **Detector threshold 0.7.** On the test pictures, also shrunk to a fifth,
  darkened to a quarter and tilted by 40 degrees, faces scored 0.85 to 0.94 and
  everything else at most 0.25.
