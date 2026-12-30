using System.Runtime.InteropServices;

namespace SumiMic;

// Check the same adapter as OrtSessionOptionsAppendExecutionProvider_DML(..., 0).
// The inference worker still verifies which operators actually run on DirectML.
internal static unsafe partial class GpuSupport
{
    private static readonly Lazy<bool> Available = new(Probe);
    internal static bool IsAvailable => Available.Value;

    [LibraryImport("dxgi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CreateDXGIFactory1(in Guid iid, out nint factory);

    [LibraryImport("d3d12.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int D3D12CreateDevice(nint adapter, uint minimumFeatureLevel, in Guid iid, out nint device);

    [StructLayout(LayoutKind.Sequential)]
    private struct AdapterDescription
    {
        public fixed char Description[128];
        public uint Vendor, Device, Subsystem, Revision;
        public nuint VideoMemory, SystemMemory, SharedMemory;
        public long Luid;
        public uint Flags;
    }

    private static bool Probe()
    {
        if (!OperatingSystem.IsWindows()) return false;
        string root = AppContext.BaseDirectory;
        string gpu = Path.Combine(root, "gpu");
        if (!File.Exists(Path.Combine(gpu, "onnxruntime.dll")) ||
            !File.Exists(Path.Combine(gpu, "sumigpu.dll")) ||
            !File.Exists(Path.Combine(root, "models", "voice_gpu.onnx")) ||
            !File.Exists(Path.Combine(root, "models", "multi_voice_gpu.onnx"))) return false;

        nint factory = 0, adapter = 0, device = 0, library = 0, dml = 0;
        try
        {
            Guid factoryId = new("770aae78-f26f-4dba-a829-253c83d1b387");
            if (CreateDXGIFactory1(in factoryId, out factory) < 0 || factory == 0) return false;

            // IDXGIFactory1::EnumAdapters1 and IDXGIAdapter1::GetDesc1 (dxgi.h).
            var enumerate = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)(*(nint**)factory)[12];
            if (enumerate(factory, 0, &adapter) < 0 || adapter == 0) return false;
            var describe = (delegate* unmanaged[Stdcall]<nint, AdapterDescription*, int>)(*(nint**)adapter)[10];
            AdapterDescription desc = default;
            const uint software = 2; // DXGI_ADAPTER_FLAG_SOFTWARE
            if (describe(adapter, &desc) < 0 || (desc.Flags & software) != 0) return false;

            Guid deviceId = new("189819f1-1db6-4b57-be54-1821339b85f7");
            const uint level11 = 0xb000; // D3D_FEATURE_LEVEL_11_0
            if (D3D12CreateDevice(adapter, level11, in deviceId, out device) < 0 || device == 0) return false;
            if (!NativeLibrary.TryLoad(Path.Combine(gpu, "DirectML.dll"), out library) ||
                !NativeLibrary.TryGetExport(library, "DMLCreateDevice", out nint address)) return false;
            Guid dmlId = new("6dbd6437-96fd-423f-a98c-ae5e7c2a573f");
            var create = (delegate* unmanaged[Stdcall]<nint, uint, Guid*, nint*, int>)address;
            return create(device, 0, &dmlId, &dml) >= 0 && dml != 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException
            or BadImageFormatException or COMException or PlatformNotSupportedException)
        {
            return false;
        }
        finally
        {
            if (dml != 0) Marshal.Release(dml);
            if (library != 0) NativeLibrary.Free(library);
            if (device != 0) Marshal.Release(device);
            if (adapter != 0) Marshal.Release(adapter);
            if (factory != 0) Marshal.Release(factory);
        }
    }
}
