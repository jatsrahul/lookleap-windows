#!/usr/bin/env python3
"""Turn tf2onnx's output for the landmark network into the file LookLeap ships.

Two things are done, neither of which changes what the network computes:

1. Names are made canonical. tf2onnx invents names with running numbers
   (const_fold_opt__1357, unk__1994) that differ from one run to the next, so
   two conversions of the same model are never byte-identical. Here every
   tensor and node is renamed after its position in the graph, and weights are
   stored in the order they are first used. After this step two independent
   conversions give the same bytes, which is what lets the SHA-256 in
   ModelStore.cs be reproduced from the official download.

2. Weights are stored as 16-bit floats again. The official .tflite holds its
   weights as float16 and widens them to float32 when it runs; tf2onnx writes
   them out as float32, which doubles the file. Every one of those float32
   values is exactly a float16 value, so each weight tensor goes back into
   float16 with a Cast-to-float32 node in front of its use. ONNX Runtime folds
   those casts away when it loads the model, so the network that runs is the
   same float32 network, bit for bit. The script refuses to touch a tensor
   that would lose anything.

Usage: python3 finish_landmarks_onnx.py face_landmarks_tf2onnx.onnx face_landmarks.onnx
Needs: pip install onnx numpy
"""
import sys

import numpy as np
import onnx
from onnx import TensorProto, helper, numpy_helper


def main(src, dst):
    model = onnx.load(src)
    graph = model.graph
    keep = {v.name for v in graph.input} | {v.name for v in graph.output}
    initializers = {i.name: i for i in graph.initializer}
    assert not graph.sparse_initializer and not any(a.g.node or a.graphs for n in graph.node for a in n.attribute)

    # 1. Canonical names, in graph order.
    rename = {}
    for node in graph.node:
        for name in node.input:
            if name in initializers and name not in rename:
                rename[name] = "w%03d" % sum(1 for v in rename.values() if v.startswith("w"))
        for name in node.output:
            if name and name not in keep:
                rename[name] = "t%03d" % sum(1 for v in rename.values() if v.startswith("t"))
    assert set(initializers) <= set(rename), "an initializer is not used by any node"
    for index, node in enumerate(graph.node):
        node.name = "%s_%03d" % (node.op_type, index)
        node.doc_string = ""
        for k, name in enumerate(node.input):
            node.input[k] = rename.get(name, name)
        for k, name in enumerate(node.output):
            node.output[k] = rename.get(name, name)
    ordered = sorted(initializers.values(), key=lambda i: rename[i.name])
    for init in ordered:
        init.name = rename[init.name]
    del graph.value_info[:]
    for value in list(graph.input) + list(graph.output):
        dim = value.type.tensor_type.shape.dim[0]
        if dim.dim_param:
            dim.dim_param = "batch"
    graph.name = "face_landmarks"
    graph.doc_string = ""
    model.doc_string = ""

    # 2. Weights back to float16, widened by a Cast where they are used.
    casts = []
    stored = []
    for init in ordered:
        if init.data_type != TensorProto.FLOAT:
            stored.append(init)
            continue
        values = numpy_helper.to_array(init)
        half = values.astype(np.float16)
        if not np.array_equal(half.astype(np.float32), values):
            raise SystemExit("not exactly representable in float16: " + init.name)
        stored.append(numpy_helper.from_array(half, init.name + "_f16"))
        casts.append(helper.make_node("Cast", [init.name + "_f16"], [init.name], to=TensorProto.FLOAT, name="Widen_" + init.name))
    del graph.initializer[:]
    graph.initializer.extend(stored)
    nodes = casts + list(graph.node)
    del graph.node[:]
    graph.node.extend(nodes)

    onnx.checker.check_model(model)
    with open(dst, "wb") as f:
        f.write(model.SerializeToString(deterministic=True))
    print("renamed %d tensors, packed %d weight tensors" % (len(rename), len(casts)))


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
