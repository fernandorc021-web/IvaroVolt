using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace IvaroVolt.Native;

/// <summary>Una colección HID tal como la ve Windows (una interfaz física puede tener varias).</summary>
public sealed record HidInfo(
    string Path,
    ushort Vid,
    ushort Pid,
    ushort UsagePage,
    ushort Usage,
    int InputLength,
    int OutputLength,
    int FeatureLength,
    string Manufacturer,
    string Product)
{
    public override string ToString() =>
        $"{Vid:X4}:{Pid:X4}  página {UsagePage:X4}:{Usage:X4}  in={InputLength} out={OutputLength} feat={FeatureLength}  \"{$"{Manufacturer} {Product}".Trim()}\"  {Path}";
}

public static class Hid
{
    public static List<HidInfo> Enumerate()
    {
        var list = new List<HidInfo>();
        Win32.HidD_GetHidGuid(out var guid);
        IntPtr set = Win32.SetupDiGetClassDevs(ref guid, null, IntPtr.Zero, Win32.DIGCF_PRESENT | Win32.DIGCF_DEVICEINTERFACE);
        if (set == Win32.INVALID_HANDLE_VALUE) return list;
        try
        {
            var data = new Win32.SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<Win32.SP_DEVICE_INTERFACE_DATA>() };
            for (int i = 0; Win32.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref data); i++)
            {
                string? path = GetInterfacePath(set, ref data);
                if (path is null) continue;
                var info = Describe(path);
                if (info is not null) list.Add(info);
            }
        }
        finally
        {
            Win32.SetupDiDestroyDeviceInfoList(set);
        }
        return list;
    }

    static string? GetInterfacePath(IntPtr set, ref Win32.SP_DEVICE_INTERFACE_DATA data)
    {
        Win32.SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out int size, IntPtr.Zero);
        if (size <= 0) return null;
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            // cbSize de SP_DEVICE_INTERFACE_DETAIL_DATA_W: 8 en 64 bits
            Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
            if (!Win32.SetupDiGetDeviceInterfaceDetail(set, ref data, buffer, size, out _, IntPtr.Zero)) return null;
            return Marshal.PtrToStringUni(buffer + 4);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    static HidInfo? Describe(string path)
    {
        // Acceso 0: permite leer atributos incluso de teclados y ratones que Windows tiene abiertos en exclusiva.
        using var h = Win32.CreateFile(path, 0, Win32.FILE_SHARE_READ | Win32.FILE_SHARE_WRITE, IntPtr.Zero, Win32.OPEN_EXISTING, 0, IntPtr.Zero);
        if (h.IsInvalid) return null;

        var attributes = new Win32.HIDD_ATTRIBUTES { Size = Marshal.SizeOf<Win32.HIDD_ATTRIBUTES>() };
        if (!Win32.HidD_GetAttributes(h, ref attributes)) return null;

        Win32.HIDP_CAPS caps = default;
        if (Win32.HidD_GetPreparsedData(h, out IntPtr preparsed))
        {
            try { Win32.HidP_GetCaps(preparsed, out caps); }
            finally { Win32.HidD_FreePreparsedData(preparsed); }
        }

        return new HidInfo(path, attributes.VendorID, attributes.ProductID, caps.UsagePage, caps.Usage,
            caps.InputReportByteLength, caps.OutputReportByteLength, caps.FeatureReportByteLength,
            ReadString(h, Win32.HidD_GetManufacturerString), ReadString(h, Win32.HidD_GetProductString));
    }

    delegate bool StringGetter(SafeFileHandle h, byte[] buffer, int length);

    static string ReadString(SafeFileHandle h, StringGetter getter)
    {
        var buffer = new byte[256];
        if (!getter(h, buffer, buffer.Length)) return "";
        var text = Encoding.Unicode.GetString(buffer);
        int end = text.IndexOf('\0');
        return (end >= 0 ? text[..end] : text).Trim();
    }
}

/// <summary>Operación de E/S superpuesta con memoria nativa fija hasta que termina o se cancela.</summary>
internal sealed unsafe class PendingIo : IDisposable
{
    readonly SafeFileHandle _handle;
    readonly ManualResetEvent _event = new(false);
    public readonly NativeOverlapped* Overlapped;
    public readonly byte* Buffer;
    public readonly int Length;
    bool _finished;

    public PendingIo(SafeFileHandle handle, int length)
    {
        _handle = handle;
        Length = Math.Max(length, 1);
        Overlapped = (NativeOverlapped*)NativeMemory.AllocZeroed((nuint)sizeof(NativeOverlapped));
        Overlapped->EventHandle = _event.SafeWaitHandle.DangerousGetHandle();
        Buffer = (byte*)NativeMemory.AllocZeroed((nuint)Length);
    }

    public bool Failed { get; private set; }

    /// <summary>Se señala cuando la operación termina (para esperar varias a la vez).</summary>
    public WaitHandle Handle => _event;

    public void MarkFailed()
    {
        Failed = true;
        _finished = true;
    }

    /// <summary>Espera a que termine. Devuelve los bytes transferidos o -1 si no terminó o falló.</summary>
    public int Wait(int timeoutMs)
    {
        if (Failed) return -1;
        if (!_event.WaitOne(Math.Max(timeoutMs, 0))) return -1;
        _finished = true;
        return Win32.GetOverlappedResult(_handle, Overlapped, out int transferred, false) ? transferred : -1;
    }

    public byte[] ToArray(int count) => new ReadOnlySpan<byte>(Buffer, Math.Min(count, Length)).ToArray();

    public void Dispose()
    {
        if (!_finished)
        {
            Win32.CancelIoEx(_handle, Overlapped);
            Win32.GetOverlappedResult(_handle, Overlapped, out _, true);
        }
        NativeMemory.Free(Overlapped);
        NativeMemory.Free(Buffer);
        _event.Dispose();
    }
}

/// <summary>Canal de lectura/escritura sobre una colección HID concreta.</summary>
public sealed unsafe class HidChannel : IDisposable
{
    readonly SafeFileHandle _handle;
    public HidInfo Info { get; }

    HidChannel(HidInfo info, SafeFileHandle handle)
    {
        Info = info;
        _handle = handle;
    }

    public static HidChannel? Open(HidInfo info)
    {
        var h = Win32.CreateFile(info.Path, Win32.GENERIC_READ | Win32.GENERIC_WRITE,
            Win32.FILE_SHARE_READ | Win32.FILE_SHARE_WRITE, IntPtr.Zero, Win32.OPEN_EXISTING, Win32.FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (h.IsInvalid)
        {
            Log.Debug($"No se pudo abrir {info.Vid:X4}:{info.Pid:X4} {info.UsagePage:X4}:{info.Usage:X4} (error {Marshal.GetLastWin32Error()})");
            h.Dispose();
            return null;
        }
        return new HidChannel(info, h);
    }

    internal PendingIo BeginRead()
    {
        var io = new PendingIo(_handle, Info.InputLength);
        if (!Win32.ReadFile(_handle, io.Buffer, io.Length, IntPtr.Zero, io.Overlapped)
            && Marshal.GetLastWin32Error() != Win32.ERROR_IO_PENDING)
        {
            io.MarkFailed();
        }
        return io;
    }

    /// <summary>Espera el informe de entrada y libera la operación. Null si no llegó a tiempo.</summary>
    internal static byte[]? EndRead(PendingIo io, int timeoutMs)
    {
        using (io)
        {
            int n = io.Wait(timeoutMs);
            return n > 0 ? io.ToArray(n) : null;
        }
    }

    public byte[]? Read(int timeoutMs) => EndRead(BeginRead(), timeoutMs);

    /// <summary>Error de Windows de la última escritura fallida (1460 = tiempo agotado), para el diagnóstico.</summary>
    public int LastWriteError { get; private set; }

    /// <summary>Envía un informe de salida (el primer byte es el ID de informe).</summary>
    public bool Write(byte[] report, int timeoutMs)
    {
        using var io = new PendingIo(_handle, report.Length);
        report.AsSpan().CopyTo(new Span<byte>(io.Buffer, io.Length));
        if (!Win32.WriteFile(_handle, io.Buffer, report.Length, IntPtr.Zero, io.Overlapped))
        {
            int error = Marshal.GetLastWin32Error();
            if (error != Win32.ERROR_IO_PENDING)
            {
                LastWriteError = error;
                io.MarkFailed();
                return false;
            }
        }
        if (io.Wait(timeoutMs) > 0) return true;
        LastWriteError = 1460;
        return false;
    }

    /// <summary>Envía un informe de salida por la vía de control (HidD_SetOutputReport) en vez de la de interrupción.</summary>
    public bool SetOutputReport(byte[] report)
    {
        if (Win32.HidD_SetOutputReport(_handle, report, report.Length)) return true;
        LastWriteError = Marshal.GetLastWin32Error();
        return false;
    }

    public bool SetFeature(byte[] report) => Win32.HidD_SetFeature(_handle, report, report.Length);

    public byte[]? GetFeature(byte reportId)
    {
        var buffer = new byte[Info.FeatureLength];
        buffer[0] = reportId;
        return Win32.HidD_GetFeature(_handle, buffer, buffer.Length) ? buffer : null;
    }

    public void Dispose() => _handle.Dispose();
}
