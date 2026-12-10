#!/usr/bin/env python3
"""Prove that the ONNX landmark network answers like the original TensorFlow Lite one.

Both models are run on the same inputs: the three test pictures, cropped the
way the library crops them (once from the detector's box, once from the
landmarks, as when tracking). The largest absolute difference of the outputs
is printed. Landmarks are in pixels of the 256-pixel input, so "well under one
pixel" means well under 1.0 here.

With --dumps DIR the script also takes the input tensors and outputs written by
the C# test suite (LOOKLEAP_VISION_DUMP=DIR dotnet test ...), feeds those very
inputs to the TensorFlow Lite model, and compares with what the C# library got
from ONNX Runtime.

Usage:
  python3 verify_landmarks_onnx.py --tflite face_landmarks_detector.tflite \
      [--models ../src/LookLeap.Vision/Models] [--fixtures ../tests/LookLeap.Vision.Tests/Fixtures] [--dumps DIR]
Needs: pip install "numpy<2" tflite-runtime onnxruntime pillow
"""
import argparse
import glob
import math
import os

import numpy as np
import onnxruntime as ort
from PIL import Image
from tflite_runtime.interpreter import Interpreter

NAMES = ["face-image-left", "face-centre", "face-image-right"]
HERE = os.path.dirname(os.path.abspath(__file__))


def detect(yunet, rgb):
    """YuNet on a copy with the longest side reduced to 320; returns the largest face."""
    h, w, _ = rgb.shape
    s = min(1.0, 320 / max(w, h))
    cw, ch = round(w * s), round(h * s)
    nw, nh = (cw + 31) // 32 * 32, (ch + 31) // 32 * 32
    small = np.zeros((nh, nw, 3), np.float32)
    for y in range(ch):
        y0, y1 = y * h // ch, (y + 1) * h // ch
        for x in range(cw):
            x0, x1 = x * w // cw, (x + 1) * w // cw
            small[y, x] = rgb[y0:y1, x0:x1].reshape(-1, 3).mean(0)
    blob = small[:, :, ::-1].transpose(2, 0, 1)[None].copy()
    outs = dict(zip([o.name for o in yunet.get_outputs()], yunet.run(None, {"input": blob})))
    faces = []
    for stride in (8, 16, 32):
        cols = nw // stride
        cls, obj = outs["cls_%d" % stride][0, :, 0], outs["obj_%d" % stride][0, :, 0]
        box, kps = outs["bbox_%d" % stride][0], outs["kps_%d" % stride][0]
        score = np.sqrt(np.clip(cls, 0, 1) * np.clip(obj, 0, 1))
        for i in np.nonzero(score >= 0.7)[0]:
            r, c = divmod(int(i), cols)
            bw, bh = math.exp(box[i, 2]) * stride * w / cw, math.exp(box[i, 3]) * stride * h / ch
            faces.append(dict(score=float(score[i]), w=bw, h=bh,
                              cx=(c + box[i, 0]) * stride * w / cw, cy=(r + box[i, 1]) * stride * h / ch,
                              eyes=[((kps[i, 2 * n] + c) * stride * w / cw, (kps[i, 2 * n + 1] + r) * stride * h / ch) for n in (0, 1)]))
    # Non-maximum suppression (overlap above 0.3 is the same face), then the largest face.
    kept = []
    for f in sorted(faces, key=lambda f: -f["score"]):
        for k in kept:
            iw = min(f["cx"] + f["w"] / 2, k["cx"] + k["w"] / 2) - max(f["cx"] - f["w"] / 2, k["cx"] - k["w"] / 2)
            ih = min(f["cy"] + f["h"] / 2, k["cy"] + k["h"] / 2) - max(f["cy"] - f["h"] / 2, k["cy"] - k["h"] / 2)
            if iw > 0 and ih > 0 and iw * ih / (f["w"] * f["h"] + k["w"] * k["h"] - iw * ih) > 0.3:
                break
        else:
            kept.append(f)
    return max(kept, key=lambda f: f["w"] * f["h"])


def crop(rgb, cx, cy, side, angle):
    """The turned square patch, bilinear, edge repeated, RGB 0..1 (as FaceLandmarker.Resample)."""
    h, w, _ = rgb.shape
    j, i = np.meshgrid(np.arange(256), np.arange(256), indexing="ij")
    u, v = ((i + 0.5) / 256 - 0.5) * side, ((j + 0.5) / 256 - 0.5) * side
    ca, sa = math.cos(angle), math.sin(angle)
    fx = np.clip(cx + ca * u - sa * v - 0.5, 0, w - 1)
    fy = np.clip(cy + sa * u + ca * v - 0.5, 0, h - 1)
    x0, y0 = np.floor(fx).astype(int), np.floor(fy).astype(int)
    x1, y1 = np.minimum(x0 + 1, w - 1), np.minimum(y0 + 1, h - 1)
    ax, ay = (fx - x0)[..., None], (fy - y0)[..., None]
    p = rgb.astype(np.float32)
    out = (p[y0, x0] * (1 - ax) + p[y0, x1] * ax) * (1 - ay) + (p[y1, x0] * (1 - ax) + p[y1, x1] * ax) * ay
    return (out / 255.0).astype(np.float32)


def patch_from_landmarks(points, patch):
    cx, cy, side, angle = patch
    ca, sa = math.cos(angle), math.sin(angle)
    u, v = (points[:468, 0] / 256 - 0.5) * side, (points[:468, 1] / 256 - 0.5) * side
    x, y = cx + ca * u - sa * v, cy + sa * u + ca * v
    angle = math.atan2(y[263] - y[33], x[263] - x[33])
    ca, sa = math.cos(angle), math.sin(angle)
    u, v = x * ca + y * sa, y * ca - x * sa
    uc, vc = (u.min() + u.max()) / 2, (v.min() + v.max()) / 2
    return uc * ca - vc * sa, uc * sa + vc * ca, 1.5 * max(u.max() - u.min(), v.max() - v.min()), angle


def run_tflite(interpreter, tensor):
    interpreter.set_tensor(interpreter.get_input_details()[0]["index"], tensor[None])
    interpreter.invoke()
    return {o["name"]: interpreter.get_tensor(o["index"]).ravel().copy() for o in interpreter.get_output_details()}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--tflite", required=True)
    ap.add_argument("--models", default=os.path.join(HERE, "..", "src", "LookLeap.Vision", "Models"))
    ap.add_argument("--fixtures", default=os.path.join(HERE, "..", "tests", "LookLeap.Vision.Tests", "Fixtures"))
    ap.add_argument("--dumps")
    args = ap.parse_args()

    parts = sorted(glob.glob(os.path.join(args.models, "face_landmarks.onnx.part*")))
    model = b"".join(open(p, "rb").read() for p in parts)
    cpu = ["CPUExecutionProvider"]
    onnx_net = ort.InferenceSession(model, providers=cpu)
    yunet = ort.InferenceSession(os.path.join(args.models, "face_detection_yunet_2023mar_dynamic.onnx"), providers=cpu)
    tfl = Interpreter(args.tflite)
    tfl.allocate_tensors()
    names = [o.name for o in onnx_net.get_outputs()]
    print("onnxruntime %s, %d parts, %d bytes" % (ort.__version__, len(parts), len(model)))

    worst = dict(landmarks=0.0, presence=0.0)
    for name in NAMES:
        rgb = np.asarray(Image.open(os.path.join(args.fixtures, name + ".jpg")).convert("RGB"))
        face = detect(yunet, rgb)
        (rx, ry), (lx, ly) = face["eyes"]
        patch = (face["cx"], face["cy"], 1.5 * max(face["w"], face["h"]), math.atan2(ly - ry, lx - rx))
        for kind in ("crop from the detector's box", "crop from the landmarks"):
            tensor = crop(rgb, *patch)
            a = dict(zip(names, [o.ravel() for o in onnx_net.run(None, {"input_12": tensor[None]})]))
            b = run_tflite(tfl, tensor)
            d_points = float(np.abs(a["Identity"] - b["Identity"]).max())
            d_presence = float(np.abs(a["Identity_1"] - b["Identity_1"]).max())
            worst["landmarks"] = max(worst["landmarks"], d_points)
            worst["presence"] = max(worst["presence"], d_presence)
            print("%-17s %-29s landmarks max|tflite-onnx| = %.6f px, presence logit |diff| = %.6f (logit %.2f)"
                  % (name, kind, d_points, d_presence, a["Identity_1"][0]))
            patch = patch_from_landmarks(a["Identity"].reshape(478, 3), patch)
    print("LARGEST DIFFERENCE over the three pictures: landmarks %.6f px of 256, presence logit %.6f"
          % (worst["landmarks"], worst["presence"]))

    if args.dumps:
        worst = dict(landmarks=0.0, presence=0.0)
        for name in NAMES:
            tensor = np.fromfile(os.path.join(args.dumps, name + ".input.f32"), "<f4").reshape(256, 256, 3)
            points = np.fromfile(os.path.join(args.dumps, name + ".points.f32"), "<f4")
            presence = np.fromfile(os.path.join(args.dumps, name + ".presence.f32"), "<f4")
            b = run_tflite(tfl, tensor)
            d_points = float(np.abs(points - b["Identity"]).max())
            d_presence = float(np.abs(presence - b["Identity_1"]).max())
            worst["landmarks"] = max(worst["landmarks"], d_points)
            worst["presence"] = max(worst["presence"], d_presence)
            print("%-17s C# library's own input        landmarks max|tflite-C#| = %.6f px, presence logit |diff| = %.6f"
                  % (name, d_points, d_presence))
        print("LARGEST DIFFERENCE, C# library (ONNX Runtime) against tflite on the library's own inputs: "
              "landmarks %.6f px of 256, presence logit %.6f" % (worst["landmarks"], worst["presence"]))


if __name__ == "__main__":
    main()
