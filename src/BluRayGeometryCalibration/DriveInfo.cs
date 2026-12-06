using System.Security.Cryptography;
using System.Text;

namespace BluRayGeometryCalibration;

/// <summary>
/// Read-only reconnaissance of what a stock drive exposes: INQUIRY, VPD pages, GET CONFIGURATION,
/// READ DISC STRUCTURE, MODE SENSE and an ATA SMART attempt. Most of this carries LBA/media
/// identity only, not radii; it is collected to fingerprint media and to close the question.
/// </summary>
public static class DriveInfo
{
    public sealed record Structure(string Name, int Length, string Sha256, string HeadHex);
    public sealed record Info(
        string Vendor, string Product, string Revision, string Serial,
        uint TotalSectors, bool SupportsFua, ushort CurrentProfile,
        IReadOnlyList<Structure> Structures, bool SmartSupported, string SmartStatus);

    public static Info Read(SptiDrive drive, Action<string>? log = null)
    {
        var inquiry = new byte[96];
        bool inqOk = drive.ScsiIn(new byte[] { 0x12, 0, 0, 0, 36, 0 }, 6, inquiry);
        string vendor = inqOk ? Ascii(inquiry, 8, 8) : "";
        string product = inqOk ? Ascii(inquiry, 16, 16) : "";
        string revision = inqOk ? Ascii(inquiry, 32, 4) : "";

        var vpd = new byte[256];
        bool serialOk = drive.ScsiIn(new byte[] { 0x12, 1, 0x80, 0, 0, 0, 0, 64 }, 8, vpd);
        string serial = serialOk ? Ascii(vpd, 4, Math.Max(0, (vpd[3] << 8 | vpd[2]) - 4)) : "";
        log?.Invoke($"INQUIRY {vendor.Trim()} {product.Trim()} rev {revision.Trim()} serial {serial.Trim()}");

        var config = new byte[1024];
        bool configOk = drive.ScsiIn(new byte[] { 0x46, 0, 0, 0, 0, 0, 0, 0, 0x04, 0x00 }, 10, config);
        ushort profile = 0;
        if (configOk)
        {
            int length = config[0] << 24 | config[1] << 16 | config[2] << 8 | config[3];
            if (length >= 8) profile = (ushort)(config[6] << 8 | config[7]);
        }
        log?.Invoke($"GET CONFIGURATION current profile 0x{profile:X4}");

        var structures = new List<Structure>();
        void AddStructure(string name, byte[] data)
        {
            if (data.Length == 0) return;
            string hex = Convert.ToHexString(data.AsSpan(0, Math.Min(64, data.Length)));
            structures.Add(new Structure(name, data.Length, Hash(data), hex));
        }
        if (configOk) AddStructure("configuration", Trim(config));
        foreach (byte format in new byte[] { 0x00, 0x08, 0x80 })
        {
            var disc = new byte[2048];
            var cdb = new byte[12];
            cdb[0] = 0xAD; // READ DISC STRUCTURE
            cdb[6] = format;
            cdb[7] = (byte)(disc.Length >> 8);
            cdb[8] = (byte)disc.Length;
            if (drive.ScsiIn(cdb, 12, disc)) AddStructure($"disc-structure-{format:X2}", Trim(disc));
        }
        var mode = new byte[4096];
        if (drive.ScsiIn(new byte[] { 0x5A, 0, 0x3F, 0, 0, 0, 0, 0x10, 0x00, 0 }, 10, mode))
            AddStructure("mode-sense-3F", Trim(mode));

        bool smart = SmartRead(drive, out string smartStatus, out byte[] smartData);
        if (smart) AddStructure("ata-smart", Trim(smartData));
        log?.Invoke($"SMART: {(smart ? "available" : "unavailable")} {smartStatus}");
        return new Info(vendor.Trim(), product.Trim(), revision.Trim(), serial.Trim(),
            drive.Capacity, drive.SupportsFua, profile, structures, smart, smartStatus);
    }

    private static bool SmartRead(SptiDrive drive, out string status, out byte[] data)
    {
        data = new byte[512];
        var cdb = new byte[16];
        cdb[0] = 0x85;  // ATA PASS-THROUGH(16)
        cdb[1] = 0x06;  // PIO data-in
        cdb[2] = 0x2E;
        cdb[4] = 0xD0;  // SMART READ DATA
        cdb[6] = 0x01;
        cdb[11] = 0x4F;
        cdb[13] = 0xC2;
        cdb[14] = 0xB0;
        bool ok = drive.ScsiIn(cdb, 16, data);
        status = ok ? "ok" : $"status=0x{drive.LastStatus:X2} (bridge/firmware may block ATA passthrough)";
        return ok;
    }

    private static byte[] Trim(byte[] data)
    {
        if (data.Length >= 4)
        {
            int declared = data[0] << 24 | data[1] << 16 | data[2] << 8 | data[3];
            if (declared > 0 && declared <= data.Length) return data[..declared];
        }
        return data;
    }

    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private static string Ascii(byte[] data, int offset, int count)
    {
        if (offset >= data.Length) return "";
        count = Math.Min(count, data.Length - offset);
        return Encoding.ASCII.GetString(data, offset, count).TrimEnd('\0', ' ');
    }
}
