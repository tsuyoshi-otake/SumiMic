"""Export the verified time-major VoxLock models using standard ONNX operators."""
from pathlib import Path


def export_voice(source: Path, output: Path):
    import numpy as np
    import onnx
    from onnx import numpy_helper

    model = onnx.load(source)
    graph = model.graph
    weights = {t.name: t for t in graph.initializer}
    count = 0
    for node in graph.node:
        if (node.domain, node.op_type) != ("com.microsoft", "DynamicQuantizeLSTM"):
            continue
        # The CPU kernel stores transposed INT8 W and R, with one scale and
        # zero point per direction. Keep the original gate order and biases.
        if len(node.input) != 12:
            raise ValueError("Unexpected quantized LSTM inputs")
        for index, offset in ((1, 8), (2, 10)):
            weight = weights[node.input[index]]
            q, scale, zero = (numpy_helper.to_array(weights[node.input[i]])
                              for i in (index, offset, offset + 1))
            if (q.dtype != np.int8 or q.ndim != 3 or q.shape[2] != 1024 or
                    scale.shape != (q.shape[0],) or scale.shape != zero.shape):
                raise ValueError("Unexpected VoxLock INT8 layout")
            w = (q.astype(np.float32) - zero[:, None, None]) * scale[:, None, None]
            weight.CopyFrom(numpy_helper.from_array(w.transpose(0, 2, 1), weight.name))
        del node.input[8:]
        node.domain, node.op_type = "", "LSTM"
        count += 1
    if count != 12 or any(n.domain for n in graph.node):
        raise ValueError("Expected twelve LSTMs and standard operators only")
    used = {name for n in graph.node for name in n.input}
    for i in reversed(range(len(graph.initializer))):
        if graph.initializer[i].name not in used:
            del graph.initializer[i]
    for i in reversed(range(len(model.opset_import))):
        if model.opset_import[i].domain:
            del model.opset_import[i]
    onnx.checker.check_model(model)
    onnx.save(model, output)
    print(f"Exported {output.name} with {count} standard FP32 LSTMs")
