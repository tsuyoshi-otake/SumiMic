using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime;

namespace SumiMic.Core;

// Only the inference worker owns these objects. Load the DirectML build via
// an absolute path: the main ORT build must keep serving enrollment and CPU.
internal sealed unsafe class GpuSession : IDisposable
{
    private sealed class Library
    {
        internal readonly delegate* unmanaged<nuint> Size;
        internal readonly delegate* unmanaged<void*, nint, nint, char*, int, int> Open;
        internal readonly delegate* unmanaged<void*, void> Close;
        internal readonly delegate* unmanaged<void*, float*, nuint, long*, nuint, nint*, int> Tensor;
        internal readonly delegate* unmanaged<void*, nint, void> Release;
        internal readonly delegate* unmanaged<void*, nint*, int, int> Run;
        internal readonly nint Api, Append;

        internal Library()
        {
            string dir = Path.Combine(AppContext.BaseDirectory, "gpu");
            NativeLibrary.Load(Path.Combine(dir, "DirectML.dll"));
            nint ort = NativeLibrary.Load(Path.Combine(dir, "onnxruntime.dll"));
            Api = ((delegate* unmanaged<nint>)NativeLibrary.GetExport(ort, "OrtGetApiBase"))();
            Append = NativeLibrary.GetExport(ort, "OrtSessionOptionsAppendExecutionProvider_DML");
            nint bridge = NativeLibrary.Load(Path.Combine(dir, "sumigpu.dll"));
            nint Get(string name) => NativeLibrary.GetExport(bridge, name);
            Size = (delegate* unmanaged<nuint>)Get("sg_size");
            Open = (delegate* unmanaged<void*, nint, nint, char*, int, int>)Get("sg_open_device");
            Close = (delegate* unmanaged<void*, void>)Get("sg_close");
            Tensor = (delegate* unmanaged<void*, float*, nuint, long*, nuint, nint*, int>)Get("sg_tensor");
            Release = (delegate* unmanaged<void*, nint, void>)Get("sg_release");
            Run = (delegate* unmanaged<void*, nint*, int, int>)Get("sg_run_bound");
        }
    }

    private static readonly Lazy<Library> Native = new(() => new Library());
    private readonly Library _lib;
    private void* _handle;

    internal GpuSession(string model, int adapter)
    {
        if (adapter < 0 || !OperatingSystem.IsWindows() || !File.Exists(model)) throw new PlatformNotSupportedException();
        _lib = Native.Value;
        _handle = NativeMemory.AllocZeroed(_lib.Size());
        fixed (char* path = model)
        {
            if (_lib.Open(_handle, _lib.Api, _lib.Append, path, adapter) != 0) return;
        }
        Dispose();
        throw new InvalidOperationException(Tr("DmlStart"));
    }

    internal sealed class Binding : IDisposable
    {
        private readonly GpuSession _device;
        private readonly nint[] _tensors;
        private readonly OrtValue[] _outputs;

        internal Binding(GpuSession device, OrtValue[] inputs, OrtValue[] outputs)
        {
            if ((inputs.Length, outputs.Length) is not ((6, 3) or (2, 2))) throw new ArgumentException();
            _tensors = new nint[inputs.Length + outputs.Length];
            _device = device;
            _outputs = outputs;
            try
            {
                // CPU OrtValues own the pinned or unmanaged storage. Release
                // the aliases before either the device or the owners go away.
                for (int i = 0; i < _tensors.Length; i++)
                {
                    var value = i < inputs.Length ? inputs[i] : outputs[i - inputs.Length];
                    var data = value.GetTensorMutableDataAsSpan<float>();
                    var shape = value.GetTensorTypeAndShape().Shape;
                    fixed (float* p = data)
                    fixed (long* dims = shape)
                    fixed (nint* slot = &_tensors[i])
                        if (device._lib.Tensor(device._handle, p, (nuint)data.Length * sizeof(float),
                                dims, (nuint)shape.Length, slot) == 0)
                            throw new InvalidOperationException(Tr("DmlIo"));
                }
            }
            catch { Dispose(); throw; }
        }

        internal bool Run()
        {
            fixed (nint* p = _tensors)
                if (_device._lib.Run(_device._handle, p, _tensors.Length) == 0) return false;
            foreach (var output in _outputs)
                if (output.GetTensorDataAsSpan<float>().ContainsAnyExceptInRange(float.MinValue, float.MaxValue))
                    return false;
            return true;
        }

        public void Dispose()
        {
            foreach (nint tensor in _tensors)
                if (tensor != 0) _device._lib.Release(_device._handle, tensor);
            Array.Clear(_tensors);
        }
    }

    public void Dispose()
    {
        if (_handle == null) return;
        _lib.Close(_handle);
        NativeMemory.Free(_handle);
        _handle = null;
    }
}
