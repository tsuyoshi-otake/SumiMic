using System.Runtime.InteropServices;

namespace SumiMic;

// Persist the device path, not the boot-specific LUID or DXGI enumeration index.
// Re-resolve that LUID just before opening a session, including after standby.
internal sealed record GpuAdapter(string Id, string Name, long Luid, int Index);
internal sealed record GpuOptions(bool Enabled, string? Preferred, GpuAdapter[] Adapters)
{
    internal GpuAdapter? Selected => Preferred == null ? Adapters.FirstOrDefault()
        : Adapters.FirstOrDefault(a => a.Id == Preferred);
}

internal static unsafe partial class GpuSupport
{
    [LibraryImport("dxgi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CreateDXGIFactory1(in Guid iid, out nint factory);

    [LibraryImport("d3d12.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int D3D12CreateDevice(nint adapter, uint minimumFeatureLevel, in Guid iid, out nint device);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int DisplayConfigGetDeviceInfo(AdapterName* request);

    [StructLayout(LayoutKind.Sequential)]
    private struct AdapterDescription
    {
        public fixed char Description[128];
        public uint Vendor, Device, Subsystem, Revision;
        public nuint VideoMemory, SystemMemory, SharedMemory;
        public long Luid;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct AdapterName
    {
        public uint Type, Size;
        public long Luid;
        public uint Id;
        public fixed char Path[128];
    }

    private static string HardwareId(AdapterDescription desc)
    {
        AdapterName name = new() { Type = 4, Size = (uint)sizeof(AdapterName), Luid = desc.Luid };
        if (DisplayConfigGetDeviceInfo(&name) == 0 && name.Path[0] != 0)
            return new string(name.Path, 0, 128).TrimEnd('\0').ToUpperInvariant();
        // Some compute-only adapters have no display path.
        return $"{desc.Vendor:X8}-{desc.Device:X8}-{desc.Subsystem:X8}-{desc.Revision:X8}";
    }

    internal static GpuAdapter[] Scan()
    {
        if (!OperatingSystem.IsWindows()) return [];
        string root = AppContext.BaseDirectory;
        string gpu = Path.Combine(root, "gpu");
        if (!File.Exists(Path.Combine(gpu, "onnxruntime.dll")) ||
            !File.Exists(Path.Combine(gpu, "sumigpu.dll")) ||
            !File.Exists(Path.Combine(root, "models", "voice_gpu.onnx")) ||
            !File.Exists(Path.Combine(root, "models", "multi_voice_gpu.onnx")) ||
            !File.Exists(Path.Combine(root, "models", "noise_gpu.onnx"))) return [];

        nint library = 0;
        try
        {
            if (!NativeLibrary.TryLoad(Path.Combine(gpu, "DirectML.dll"), out library) ||
                !NativeLibrary.TryGetExport(library, "DMLCreateDevice", out nint address)) return [];
            var adapters = new List<GpuAdapter>();
            Enumerate((index, adapter, desc) =>
            {
                if (SupportsDml(adapter, address))
                {
                    string name = new string(desc.Description, 0, 128).TrimEnd('\0', ' ');
                    adapters.Add(new(HardwareId(desc), name, desc.Luid, index));
                }
                return false;
            });
            // If no persistent path distinguishes two identical cards, prefer
            // a new selection after reboot to silently choosing the other card.
            return adapters.Select(a => adapters.Count(b => b.Id == a.Id) > 1
                ? a with { Id = $"{a.Id}-{a.Luid:X16}" } : a).ToArray();
        }
        catch (Exception ex) when (Unavailable(ex)) { return []; }
        finally { if (library != 0) NativeLibrary.Free(library); }
    }

    internal static int ResolveIndex(GpuAdapter? selected)
    {
        if (selected == null || !OperatingSystem.IsWindows()) return -1;
        try { return Enumerate((_, _, desc) => desc.Luid == selected.Luid); }
        catch (Exception ex) when (Unavailable(ex)) { return -1; }
    }

    private static bool Unavailable(Exception ex) => ex is DllNotFoundException or EntryPointNotFoundException
        or BadImageFormatException or COMException or PlatformNotSupportedException;

    private static int Enumerate(Func<int, nint, AdapterDescription, bool> visit)
    {
        nint factory = 0;
        try
        {
            Guid iid = new("770aae78-f26f-4dba-a829-253c83d1b387");
            if (CreateDXGIFactory1(in iid, out factory) < 0 || factory == 0) return -1;
            // Keep the original DXGI index even when earlier adapters are skipped.
            var enumerate = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)(*(nint**)factory)[12];
            for (int index = 0; ; ++index)
            {
                nint adapter = 0;
                try
                {
                    if (enumerate(factory, (uint)index, &adapter) < 0 || adapter == 0) return -1;
                    var describe = (delegate* unmanaged[Stdcall]<nint, AdapterDescription*, int>)(*(nint**)adapter)[10];
                    AdapterDescription desc = default;
                    const uint software = 2;
                    if (describe(adapter, &desc) >= 0 && (desc.Flags & software) == 0 &&
                        visit(index, adapter, desc)) return index;
                }
                finally { if (adapter != 0) Marshal.Release(adapter); }
            }
        }
        finally { if (factory != 0) Marshal.Release(factory); }
    }

    private static bool SupportsDml(nint adapter, nint address)
    {
        nint device = 0, dml = 0;
        try
        {
            Guid deviceId = new("189819f1-1db6-4b57-be54-1821339b85f7");
            const uint level11 = 0xb000;
            if (D3D12CreateDevice(adapter, level11, in deviceId, out device) < 0 || device == 0) return false;
            Guid dmlId = new("6dbd6437-96fd-423f-a98c-ae5e7c2a573f");
            var create = (delegate* unmanaged[Stdcall]<nint, uint, Guid*, nint*, int>)address;
            return create(device, 0, &dmlId, &dml) >= 0 && dml != 0;
        }
        finally
        {
            if (dml != 0) Marshal.Release(dml);
            if (device != 0) Marshal.Release(device);
        }
    }
}
