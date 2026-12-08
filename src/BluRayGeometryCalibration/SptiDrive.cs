using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace BluRayGeometryCalibration;

/// <summary>Windows SPTI timed reads (READ(10) + FUA). Requires an elevated process.</summary>
public sealed class SptiDrive : ITimedReadDrive, IDisposable
{
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x1;
    private const uint FileShareWrite = 0x2;
    private const uint OpenExisting = 3;
    private const uint IoctlScsiPassThroughDirect = 0x4D014;

    private readonly SafeFileHandle _handle;
    private bool _fua;

    public uint Capacity { get; }
    public bool SupportsFua => _fua;
    public void SetFua(bool value) => _fua = value;

    private SptiDrive(SafeFileHandle handle, uint capacity, bool fua)
    {
        _handle = handle;
        Capacity = capacity;
        _fua = fua;
    }

    public static SptiDrive Open(string drive)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("SPTI is Windows-only.");
        string device = @"\\.\" + (drive.EndsWith(":", StringComparison.Ordinal) ? drive : drive + ":");
        var handle = CreateFileW(device, GenericRead | GenericWrite, FileShareRead | FileShareWrite,
            IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
            handle = CreateFileW(device, GenericRead, FileShareRead | FileShareWrite,
                IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
            throw new IOException($"Cannot open {device} (win32 {Marshal.GetLastWin32Error()}). Run elevated.");
        if (!ReadCapacity(handle, out uint lastLba, out _))
            throw new IOException("No readable media.");
        var probe = new byte[2048];
        bool fua = ReadSectors(handle, 0x1000, 1, true, probe, out _, out _);
        return new SptiDrive(handle, lastLba + 1, fua);
    }

    public bool TryRead(uint lba, out double completionNs, out string error)
    {
        var buffer = new byte[2048];
        bool ok = ReadSectors(_handle, lba, 1, _fua, buffer, out completionNs, out byte status);
        LastStatus = status;
        error = ok ? "" : "read failed";
        return ok;
    }

    public byte LastStatus { get; private set; }
    public static int TimeoutSeconds { get; set; } = 30;

    public bool TryReadBlocks(uint lba, ushort blocks, byte[] buffer, out double completionNs)
    {
        bool ok = ReadSectors(_handle, lba, blocks, _fua, buffer, out completionNs, out byte status);
        LastStatus = status;
        return ok;
    }

    public bool SetSpeed(ushort kbps)
    {
        var cdb = new byte[12];
        cdb[0] = 0xBB; // SET CD SPEED
        cdb[2] = (byte)(kbps >> 8);
        cdb[3] = (byte)kbps;
        bool ok = Send(_handle, cdb, 12, Array.Empty<byte>(), false, out _, out byte status);
        LastStatus = status;
        return ok;
    }

    public bool ScsiIn(byte[] cdb, int cdbLength, byte[] data)
    {
        bool ok = Send(_handle, cdb, cdbLength, data, true, out _, out byte status);
        LastStatus = status;
        return ok;
    }

    public void Dispose() => _handle.Dispose();

    [StructLayout(LayoutKind.Sequential)]
    private struct SptDirect
    {
        public ushort Length;
        public byte ScsiStatus;
        public byte PathId;
        public byte TargetId;
        public byte Lun;
        public byte CdbLength;
        public byte SenseInfoLength;
        public byte DataIn;
        public uint DataTransferLength;
        public uint TimeOutValue;
        public IntPtr DataBuffer;
        public uint SenseInfoOffset;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] Cdb;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share,
        IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, IntPtr inBuffer,
        uint inSize, IntPtr outBuffer, uint outSize, out uint returned, IntPtr overlapped);

    private static bool ReadCapacity(SafeFileHandle handle, out uint lastLba, out uint blockSize)
    {
        lastLba = 0;
        blockSize = 0;
        var data = new byte[8];
        var cdb = new byte[16];
        cdb[0] = 0x25; // READ CAPACITY(10)
        if (!Send(handle, cdb, 10, data, true, out _, out _)) return false;
        lastLba = (uint)(data[0] << 24 | data[1] << 16 | data[2] << 8 | data[3]);
        blockSize = (uint)(data[4] << 24 | data[5] << 16 | data[6] << 8 | data[7]);
        return true;
    }

    private static bool ReadSectors(SafeFileHandle handle, uint lba, ushort blocks, bool fua,
        byte[] buffer, out double completionNs, out byte status)
    {
        var cdb = new byte[16];
        cdb[0] = 0x28; // READ(10)
        cdb[1] = (byte)(fua ? 0x08 : 0);
        cdb[2] = (byte)(lba >> 24);
        cdb[3] = (byte)(lba >> 16);
        cdb[4] = (byte)(lba >> 8);
        cdb[5] = (byte)lba;
        cdb[7] = (byte)(blocks >> 8);
        cdb[8] = (byte)blocks;
        return Send(handle, cdb, 10, buffer, true, out completionNs, out status);
    }

    private static byte[] PadCdb(byte[] cdb)
    {
        var padded = new byte[16];
        Array.Copy(cdb, padded, Math.Min(cdb.Length, 16));
        return padded;
    }

    private static bool Send(SafeFileHandle handle, byte[] cdb, int cdbLength, byte[] data,
        bool dataIn, out double completionNs, out byte status)
    {
        const int senseLength = 32;
        int structSize = Marshal.SizeOf<SptDirect>();
        var buffer = new byte[structSize + senseLength];
        var pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
        var pinnedBuffer = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            var spt = new SptDirect
            {
                Length = (ushort)structSize,
                CdbLength = (byte)cdbLength,
                SenseInfoLength = senseLength,
                DataIn = (byte)(dataIn ? 1 : 0),
                DataTransferLength = (uint)data.Length,
                TimeOutValue = (uint)Math.Clamp(TimeoutSeconds, 1, 120),
                DataBuffer = pinned.AddrOfPinnedObject(),
                SenseInfoOffset = (uint)structSize,
                Cdb = PadCdb(cdb),
            };
            IntPtr pointer = pinnedBuffer.AddrOfPinnedObject();
            Marshal.StructureToPtr(spt, pointer, false);
            bool ok = DeviceIoControl(handle, IoctlScsiPassThroughDirect, pointer, (uint)buffer.Length,
                pointer, (uint)buffer.Length, out _, IntPtr.Zero);
            // Timestamp immediately after the ioctl returns, before any marshalling work.
            completionNs = Stopwatch.GetTimestamp() * 1e9 / Stopwatch.Frequency;
            if (!ok) { status = 0xFF; return false; }
            status = Marshal.PtrToStructure<SptDirect>(pointer).ScsiStatus;
            return status == 0;
        }
        finally
        {
            pinnedBuffer.Free();
            pinned.Free();
        }
    }
}
