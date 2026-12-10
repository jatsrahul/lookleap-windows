#!/bin/sh
# Rebuilds, from the official downloads, the model files that LookLeap.Vision
# carries as embedded resources. Every step is checked against a SHA-256, so the
# script either reproduces the shipped files bit for bit or stops.
#
# Usage: sh build_models.sh [output directory]      (default: ../src/LookLeap.Vision/Models)
# Needs: Python 3.9 to 3.11 with venv, curl, unzip, sha256sum, split; about 1.5 GB of
#        disk for TensorFlow, which is only used to read the .tflite file.
set -eu

here=$(cd "$(dirname "$0")" && pwd)
out=${1:-"$here/../src/LookLeap.Vision/Models"}
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
cd "$work"

# 1. The originals.
curl -sSL -o face_landmarker.task \
  https://storage.googleapis.com/mediapipe-models/face_landmarker/face_landmarker/float16/1/face_landmarker.task
curl -sSL -o face_detection_yunet_2023mar.onnx \
  https://github.com/opencv/opencv_zoo/raw/main/models/face_detection_yunet/face_detection_yunet_2023mar.onnx
sha256sum -c - <<'EOF'
64184e229b263107bc2b804c6625db1341ff2bb731874b0bcc2fe6544e0bc9ff  face_landmarker.task
8f2383e4dd3cfbb4553ea8718107fc0423210dc964f9f4280604804ed2552fa4  face_detection_yunet_2023mar.onnx
EOF
unzip -o -q face_landmarker.task face_landmarks_detector.tflite
sha256sum -c - <<'EOF'
c7d54204ce0448474c7f3fa9af494787c0965cbdd6f20fc72867e43046bd43d5  face_landmarks_detector.tflite
EOF

# 2. The tools, at the versions the shipped files were made with.
python3 -m venv venv
./venv/bin/pip install -q --upgrade pip
./venv/bin/pip install -q "tensorflow-cpu==2.15.1" "tf2onnx==1.16.1" "onnx==1.17.0" "numpy==1.26.4"

# 3. Landmark network: TensorFlow Lite -> ONNX, then canonical names and float16 weights.
./venv/bin/python -m tf2onnx.convert --tflite face_landmarks_detector.tflite \
  --output face_landmarks_tf2onnx.onnx --opset 13
./venv/bin/python "$here/finish_landmarks_onnx.py" face_landmarks_tf2onnx.onnx face_landmarks.onnx

# 4. Face detector: the same network, with its input size declared as variable.
./venv/bin/python "$here/make_yunet_dynamic.py" face_detection_yunet_2023mar.onnx \
  face_detection_yunet_2023mar_dynamic.onnx

# 5. These are the SHA-256 values in src/LookLeap.Vision/ModelStore.cs.
sha256sum -c - <<'EOF'
6ae18e373f00d3950f4bac6dfc530a3e7e04905921ce00b9f833e8542be5cbb8  face_landmarks.onnx
21642bd2e3f563a5ff4245f72ff8411c590e764ed8a301b9a9f8111ef551348d  face_detection_yunet_2023mar_dynamic.onnx
EOF

# 6. Into the project: the landmark network in parts of at most 600 KB.
mkdir -p "$out"
rm -f "$out"/face_landmarks.onnx.part*
split -b 600000 -d -a 2 face_landmarks.onnx "$out/face_landmarks.onnx.part"
cp face_detection_yunet_2023mar_dynamic.onnx "$out/"
ls -l "$out"
