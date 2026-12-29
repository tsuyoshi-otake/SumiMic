"""Build-time layout pass for the pinned VoxLock v2 and Multi-talker models."""
from pathlib import Path

from models import verify


def time_major(source: Path, output: Path):
    """Keep time first through six pairs of time and frequency LSTMs."""
    import onnx
    from onnx import helper

    if source.name not in ("chunk_int8.onnx", "multi_chunk_int8.onnx"):
        raise ValueError("Expected the pinned VoxLock chunk model")
    verify(source)
    model = onnx.load(source)
    graph = model.graph
    nodes = list(graph.node)
    by_name = {node.name: i for i, node in enumerate(nodes)}

    # This pass only supports the two SHA-256-verified exports. Keep all
    # reduction axes and all rows inside the reductions in their original
    # order. Only independent rows of the projections change position.
    first = by_name["/norm/Transpose"]
    last = by_name["/Reshape_43"]
    body = nodes[first:last + 1]
    states = [node for node in body if node.op_type == "Concat"]
    layers = [node for node in body if node.op_type != "Concat"]
    if len(layers) != 6 * 34 or len(states) != 2:
        raise ValueError("Unexpected VoxLock graph")

    def transpose(node, x, axes):
        return helper.make_node("Transpose", [x], [node.output[0]], name=node.name, perm=axes)

    # [band, channel, time] -> [time, band, channel]
    result = [transpose(layers[0], layers[0].input[0], [2, 0, 1])]
    residual = result[0].output[0]
    for index in range(6):
        block = layers[index * 34:(index + 1) * 34]
        if [block[i].op_type for i in (1, 3, 11, 16, 21, 30)] != [
                "LayerNormalization", "DynamicQuantizeLSTM", "Add",
                "InstanceNormalization", "DynamicQuantizeLSTM", "Add"]:
            raise ValueError(f"Unexpected VoxLock layer {index}")

        # Normalize each 128-element row. The time LSTM already consumes
        # [time, band, channel], and GEMM uses all time*band rows unchanged.
        block[1].input[0] = residual
        block[3].input[0] = block[1].output[0]
        block[6].input[0] = block[4].output[0]
        block[9].input[1] = block[28].input[1]  # [-1, 32, 128]
        block[11].input[:] = [residual, block[9].output[0]]
        result.extend(block[i] for i in (1, 3, 4, 6, 7, 8, 9, 11))

        # InstanceNormalization must still see [time, channel, band].
        # The two directions leave the band LSTM as [band, 2, time, 256].
        # Put them side by side in a single permutation before projection.
        residual = block[11].output[0]
        result.append(transpose(block[14], residual, [0, 2, 1]))
        result.extend(block[15:22])
        result.append(transpose(block[22], block[21].output[0], [2, 0, 1, 3]))
        block[25].input[0] = block[22].output[0]
        block[30].input[:] = [residual, block[28].output[0]]
        result.extend(block[i] for i in (25, 26, 27, 28, 30))
        residual = block[30].output[0]

    # Keep the final Reshape. Removing it lets ORT move the transpose
    # across ReduceMean, changing the order of floating-point additions.
    result.append(transpose(nodes[last - 1], residual, [1, 2, 0]))
    result.append(nodes[last])
    result.extend(states)
    mask = by_name["/MatMul_11"]
    result.extend(nodes[last + 1:mask])
    result.extend(mask_projections(graph, nodes[mask:mask + 6]))
    del graph.node[:]
    graph.node.extend(nodes[:first] + result + nodes[mask + 6:])
    # Old intermediate shape annotations no longer describe the same layout.
    del graph.value_info[:]
    used = {name for node in graph.node for name in node.input}
    for i in reversed(range(len(graph.initializer))):
        if graph.initializer[i].name not in used:
            del graph.initializer[i]
    onnx.checker.check_model(model)
    onnx.save(model, output)
    print(f"{source.name} layout verified: {len(nodes)} -> {len(graph.node)} operators")


def mask_projections(graph, layers):
    """Project all 32 bands with two grouped pointwise convolutions."""
    from onnx import TensorProto, helper

    if [node.op_type for node in layers] != ["MatMul", "Add", "Tanh"] * 2:
        raise ValueError("Unexpected VoxLock mask projections")
    weights = {w.name: w for w in graph.initializer}
    for name, shape in (("mask_in_shape", [1, 32 * 128, 1, -1]), ("mask_out_shape", [32, 512, -1])):
        graph.initializer.append(helper.make_tensor(name, TensorProto.INT64, [len(shape)], shape))

    # Each band has its own weights. Grouping folds [band, channel] into
    # channels and keeps time dynamic, including the shorter first block.
    # The coefficients stay in their original order. ORT can apply bias
    # and Tanh without writing two large intermediate tensors per layer.
    x = "mask_in"
    yield helper.make_node("Reshape", [layers[0].input[1], "mask_in_shape"], [x])
    for start, width in ((0, 128), (3, 512)):
        product, add, activation = layers[start:start + 3]
        w, b = weights[product.input[0]], weights[add.input[1]]
        if (list(w.dims) != [32, 512, width] or list(b.dims) != [32, 512, 1] or
                product.output[0] != add.input[0] or add.output[0] != activation.input[0] or
                (start and product.input[1] != layers[start - 1].output[0])):
            raise ValueError("Unexpected VoxLock mask layout")
        w.dims[:] = [32 * 512, width, 1, 1]
        b.dims[:] = [32 * 512]
        y = f"mask_linear_{start}"
        yield helper.make_node("Conv", [x, w.name, b.name], [y], group=32, kernel_shape=[1, 1],
                               name=f"mask_project_{start}")
        x = f"mask_tanh_{start}"
        yield helper.make_node("Tanh", [y], [x], name=activation.name)
    yield helper.make_node("Reshape", [x, "mask_out_shape"], [layers[-1].output[0]])
