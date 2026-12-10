#!/usr/bin/env python3
"""Make the declared input size of OpenCV Zoo's YuNet symbolic.

face_detection_yunet_2023mar.onnx declares a fixed 1x3x640x640 input, and
ONNX Runtime refuses any other size. The network itself is fully
convolutional (its Reshape nodes use -1 and its Resize nodes use scales), so
only the declared shapes need to change. This script rewrites the shape
declarations and nothing else: every node and every weight is kept as is.

Usage: python3 make_yunet_dynamic.py face_detection_yunet_2023mar.onnx yunet_2023mar_dynamic.onnx
Needs: pip install onnx
"""
import sys

import onnx


def main(src, dst):
    model = onnx.load(src)
    graph = model.graph
    before = (len(graph.node), [i.raw_data for i in graph.initializer])

    dims = graph.input[0].type.tensor_type.shape.dim
    dims[2].ClearField("dim_value")
    dims[2].dim_param = "height"
    dims[3].ClearField("dim_value")
    dims[3].dim_param = "width"
    for out in graph.output:
        d = out.type.tensor_type.shape.dim[1]
        d.ClearField("dim_value")
        d.dim_param = "cells_" + out.name.split("_")[-1]
    # Intermediate shape annotations were recorded for 640x640; drop them so
    # the runtime infers the real ones.
    del graph.value_info[:]

    assert before == (len(graph.node), [i.raw_data for i in graph.initializer])
    onnx.checker.check_model(model)
    with open(dst, "wb") as f:
        f.write(model.SerializeToString(deterministic=True))


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
