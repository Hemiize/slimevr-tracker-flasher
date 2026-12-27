using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Ports;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace TrackerFlasher
{
    /// <summary>An error whose text is meant for the user.</summary>
    public class FlashException : Exception
    {
        public FlashException(string message) : base(message) { }
    }

    /// <summary>A checked tracker firmware file.</summary>
    public class Firmware
    {
        // The application's flash area. A bootloader update would lie outside.
        const uint AreaStart = 0x1000, AreaEnd = 0x6D000;

        public string Path;
        public byte[] Bytes;
        public string Commit;
        public string Sha;

        public const string Board = "nekonya_tracker_uf2";

        public static Firmware Load(string path)
        {
            byte[] d;
            try { d = File.ReadAllBytes(path); }
            catch (Exception e)
            {
                if (e is IOException || e is UnauthorizedAccessException)
                    throw new FlashException("The firmware file can't be read. Is it still there?");
                throw;
            }
            return Parse(d, path);
        }

        public static Firmware Parse(byte[] d, string path)
        {
            if (d.Length == 0 || d.Length % 512 != 0) throw new FlashException("This file is incomplete or not a UF2 file.");
            int count = d.Length / 512;
            byte[] image = new byte[AreaEnd - AreaStart];
            bool[] seen = new bool[(AreaEnd - AreaStart) / 256];
            for (int i = 0; i < count; i++)
            {
                int o = i * 512;
                if (U32(d, o) != 0x0A324655 || U32(d, o + 4) != 0x9E5D5157 || U32(d, o + 508) != 0x0AB16F30)
                    throw new FlashException("This file is damaged or not a UF2 file.");
                uint family = U32(d, o + 28), address = U32(d, o + 12);
                if ((U32(d, o + 8) & 0x2000) == 0 || (family != 0x621E937A && family != 0x239A00D8))
                    throw new FlashException("This file is for a different chip.");
                if (U32(d, o + 16) != 256 || U32(d, o + 20) != i || U32(d, o + 24) != count)
                    throw new FlashException("This file is incomplete.");
                if (address < AreaStart || address > AreaEnd - 256 || address % 256 != 0)
                    throw new FlashException("This file would write outside the firmware area.");
                int page = (int)(address - AreaStart) / 256;
                if (seen[page]) throw new FlashException("This file is damaged: it writes one place twice.");
                seen[page] = true;
                Buffer.BlockCopy(d, o + 32, image, page * 256, 256);
            }
            string kind = ImageKind(image);
            if (kind == "receiver") throw new FlashException("This is the receiver's firmware, not a tracker's.");
            if (kind != "tracker") throw new FlashException("This is not firmware for these trackers.");
            uint reset = U32(image, 4) & ~1u;
            if (!seen[0] || (U32(image, 0) >> 20) != 0x200 || reset < AreaStart || reset >= AreaEnd)
                throw new FlashException("This firmware has no valid start and would not run.");
            string commit = FindCommit(image);
            if (commit == null) throw new FlashException("This firmware doesn't say which version it is, so the result could not be checked.");
            Firmware f = new Firmware();
            f.Path = path;
            f.Bytes = d;
            f.Commit = commit;
            using (SHA256 sha = SHA256.Create())
                f.Sha = BitConverter.ToString(sha.ComputeHash(d)).Replace("-", "").ToLowerInvariant();
            return f;
        }

        /// <summary>The payload of any UF2 data, for a look at what a drive holds.</summary>
        public static byte[] Payload(byte[] d)
        {
            MemoryStream m = new MemoryStream();
            for (int o = 0; o + 512 <= d.Length; o += 512)
                if (U32(d, o) == 0x0A324655 && U32(d, o + 16) <= 476) m.Write(d, o + 32, (int)U32(d, o + 16));
            return m.ToArray();
        }

        public static string ImageKind(byte[] image)
        {
            string s = Encoding.GetEncoding(28591).GetString(image);
            if (s.Contains("SlimeVR-Tracker-nRF-Receiver")) return "receiver";
            return s.Contains("SlimeVR-Tracker-nRF") && s.Contains(Board) ? "tracker" : "unknown";
        }

        public static string FindCommit(byte[] image)
        {
            Match m = Regex.Match(Encoding.GetEncoding(28591).GetString(image), @"\(Commit ([0-9a-f]{12})");
            return m.Success ? m.Groups[1].Value : null;
        }

        static uint U32(byte[] d, int o) { return BitConverter.ToUInt32(d, o); }
    }

    public enum Mode { Running, Flash }

    /// <summary>One USB port with a tracker in it. The port stays the same when the tracker restarts.</summary>
    public class Device
    {
        public string Location;
        public Mode Mode;
        public string Port;  // COM port while it runs, null until Windows has made it
        public string Drive; // "D:\" in flash mode, null until Windows has mounted it
    }

    public class Details
    {
        public string Commit, Address, Id;
        public string Refusal; // why this must not be flashed, null = fine
    }

    public interface IHardware
    {
        List<Device> Scan();
        Details InspectDrive(string drive);
        string Console(string port, string command, int milliseconds);
        Stream OpenTarget(string drive);
        void Sleep(int milliseconds);
    }

    public class Engine
    {
        readonly IHardware hw;
        public int SwitchSeconds = 25, RestartSeconds = 40, InfoSeconds = 15;
        public Engine(IHardware hardware) { hw = hardware; }

        public Details Describe(Device d)
        {
            if (d.Mode == Mode.Flash) return hw.InspectDrive(d.Drive);
            return ParseInfo(hw.Console(d.Port, "info", 1200));
        }

        public static Details ParseInfo(string text)
        {
            Details r = new Details();
            r.Commit = Group(text, @"\(Commit ([0-9a-f]{12})");
            r.Address = Group(text, @"Device address: ([0-9A-F]{12})");
            r.Id = Group(text, @"Tracker ID: (\d+)");
            // Every SlimeNRF tracker has the same USB numbers. Only its board tells which one it is.
            string board = Group(text, @"Board: (\S+)");
            if (board != null && board != Firmware.Board) r.Refusal = "This is a different kind of tracker (" + board + ").";
            return r;
        }

        static string Group(string text, string pattern)
        {
            Match m = Regex.Match(text ?? "", pattern);
            return m.Success ? m.Groups[1].Value : null;
        }

        Device Find(string location)
        {
            List<Device> all;
            try { all = hw.Scan(); }
            catch (IOException) { return null; } // the list is just changing
            catch (UnauthorizedAccessException) { return null; }
            return all.Find(delegate(Device x) { return x.Location == location; });
        }

        Device WaitFor(string location, Mode mode, int seconds)
        {
            for (int i = 0; i < seconds * 2; i++)
            {
                Device d = Find(location);
                if (d != null && d.Mode == mode && (mode == Mode.Flash ? d.Drive : d.Port) != null) return d;
                hw.Sleep(500);
            }
            return null;
        }

        /// <summary>Flashes the tracker in this port. Returns only when the tracker itself reported the new version.</summary>
        public Details Flash(string location, Firmware fw, Action<string, double> report)
        {
            report("Looking at the tracker", 0);
            Device d = Find(location);
            if (d == null) throw new FlashException("The tracker is no longer there. Plug it in again.");
            if (d.Mode == Mode.Running)
            {
                report("Switching to flash mode", 0);
                d = WaitFor(location, Mode.Running, 5);
                if (d == null) throw new FlashException("Windows gave the tracker no serial port. Unplug it, plug it in again and retry.");
                Details running = ParseInfo(hw.Console(d.Port, "info", 1200));
                if (running.Refusal != null) throw new FlashException(running.Refusal);
                hw.Console(d.Port, "dfu", 300);
            }
            d = WaitFor(location, Mode.Flash, SwitchSeconds);
            if (d == null) throw new FlashException("It did not go into flash mode. Press its button 4 times quickly and retry.");

            report("Checking the drive", 0);
            Details before = hw.InspectDrive(d.Drive);
            if (before.Refusal != null) throw new FlashException(before.Refusal);

            // The tracker restarts on the last block, so Windows reports an error
            // for a copy that worked. What counts is what the tracker says afterwards.
            int written = 0;
            Exception error = null;
            Stream target = null;
            try
            {
                target = hw.OpenTarget(d.Drive);
                while (written < fw.Bytes.Length)
                {
                    int n = Math.Min(4096, fw.Bytes.Length - written);
                    target.Write(fw.Bytes, written, n);
                    written += n;
                    report("Writing", (double)written / fw.Bytes.Length);
                }
                target.Flush();
            }
            catch (IOException e) { error = e; }
            catch (UnauthorizedAccessException e) { error = e; }
            finally
            {
                if (target != null)
                    try { target.Dispose(); }
                    catch (IOException e) { error = error ?? e; }
                    catch (UnauthorizedAccessException e) { error = error ?? e; }
            }

            // Only the very end may fail because of the restart. Anything earlier is a broken copy.
            bool broken = error != null && written < fw.Bytes.Length - 65536;
            if (broken) report("The copy broke off", (double)written / fw.Bytes.Length);
            else report("Restarting", 1);
            d = WaitFor(location, Mode.Running, broken ? 4 : RestartSeconds);
            if (d == null)
            {
                Device now = Find(location);
                int percent = (int)(100L * written / fw.Bytes.Length);
                if (now != null && now.Mode == Mode.Flash)
                    throw new FlashException("Only " + percent + " % arrived. It is still in flash mode, so just flash it again.");
                throw new FlashException("It did not come back after writing. Unplug it, plug it in again and look at its version.");
            }

            report("Checking the version", 1);
            Details after = null;
            string blocked = null;
            for (int i = 0; i < InfoSeconds; i++)
            {
                try
                {
                    after = ParseInfo(hw.Console(d.Port, "info", 1000));
                    if (after.Commit != null) break;
                }
                catch (FlashException e) { blocked = e.Message; }
                hw.Sleep(500);
                d = Find(location) ?? d;
            }
            if (after == null || after.Commit == null)
                throw new FlashException("It restarted, but its version could not be read. " + (blocked ?? "It did not answer."));
            if (after.Commit != fw.Commit)
                throw new FlashException("It still runs " + after.Commit + " instead of " + fw.Commit + ". Flash it again.");
            return after;
        }
    }

    /// <summary>The real trackers.</summary>
    public class UsbHardware : IHardware
    {
        const string Running = @"USB\VID_1209&PID_7692", Boot = @"USB\VID_239A&PID_00D8";

        public void Sleep(int milliseconds) { Thread.Sleep(milliseconds); }

        public List<Device> Scan()
        {
            Dictionary<string, Device> found = new Dictionary<string, Device>(StringComparer.OrdinalIgnoreCase);
            List<string> usb = Ids("USB");
            foreach (string id in usb)
            {
                bool running = id.StartsWith(Running + "\\", StringComparison.OrdinalIgnoreCase);
                if (!running && !id.StartsWith(Boot + "\\", StringComparison.OrdinalIgnoreCase)) continue;
                string location = Location(id);
                if (location == null) continue;
                Device d = new Device();
                d.Location = location;
                d.Mode = running ? Mode.Running : Mode.Flash;
                found[id] = d;
            }
            foreach (string id in usb)
            {
                Device d;
                if (!id.StartsWith(Running + "&MI_00\\", StringComparison.OrdinalIgnoreCase)) continue;
                string parent = Parent(id);
                if (parent != null && found.TryGetValue(parent, out d))
                    d.Port = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Enum\" + id + @"\Device Parameters", "PortName", null) as string;
            }
            Dictionary<int, string> letters = null;
            foreach (string id in Ids("USBSTOR"))
            {
                if (id.IndexOf("PROD_NRF_UF2", StringComparison.OrdinalIgnoreCase) < 0) continue;
                string parent = Parent(id);
                if (parent != null) parent = Parent(parent);
                Device d;
                if (parent == null || !found.TryGetValue(parent, out d)) continue;
                if (letters == null) letters = Letters();
                int disk = DiskNumber(@"\\?\" + id.Replace('\\', '#') + "#{53f56307-b6bf-11d0-94f2-00a0c91efb8b}");
                string letter;
                if (disk >= 0 && letters.TryGetValue(disk, out letter)) d.Drive = letter;
            }
            List<Device> list = new List<Device>(found.Values);
            list.Sort(delegate(Device a, Device b) { return CompareLocations(a.Location, b.Location); });
            return list;
        }

        public static int CompareLocations(string a, string b)
        {
            return string.CompareOrdinal(Pad(a), Pad(b));
        }

        static string Pad(string s) { return Regex.Replace(s, @"\d+", delegate(Match m) { return m.Value.PadLeft(6, '0'); }); }

        public Details InspectDrive(string drive)
        {
            Details r = new Details();
            try
            {
                string info = File.ReadAllText(Path.Combine(drive, "INFO_UF2.TXT"));
                if (!Regex.IsMatch(info, @"Board-ID:\s*HLM-SLIMEVR\s*(\r|\n|$)"))
                {
                    r.Refusal = "This drive belongs to a different device.";
                    return r;
                }
                byte[] image = Firmware.Payload(File.ReadAllBytes(Path.Combine(drive, "CURRENT.UF2")));
                string kind = Firmware.ImageKind(image);
                if (kind == "receiver") r.Refusal = "This is the receiver, not a tracker.";
                else if (kind == "tracker") r.Commit = Firmware.FindCommit(image);
                else if (new DriveInfo(drive).VolumeLabel != "Tk_Boot") r.Refusal = "This does not look like one of the trackers.";
            }
            catch (IOException e) { throw new FlashException("The drive can't be read: " + e.Message); }
            catch (UnauthorizedAccessException e) { throw new FlashException("The drive can't be read: " + e.Message); }
            return r;
        }

        public Stream OpenTarget(string drive)
        {
            return new FileStream(Path.Combine(drive, "FIRMWARE.UF2"), FileMode.Create, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough);
        }

        public string Console(string port, string command, int milliseconds)
        {
            try
            {
                using (SerialPort p = new SerialPort(port, 115200))
                {
                    p.DtrEnable = true;
                    p.Encoding = Encoding.UTF8;
                    p.ReadBufferSize = 1 << 16;
                    p.WriteTimeout = 2000;
                    p.Open();
                    Thread.Sleep(300);
                    p.ReadExisting();
                    p.Write(command + "\r");
                    Thread.Sleep(milliseconds);
                    try { return p.ReadExisting(); }
                    catch (InvalidOperationException) { return ""; } // it restarted
                    catch (IOException) { return ""; }
                }
            }
            catch (UnauthorizedAccessException) { throw new FlashException("Another program is using " + port + ". Close SlimeVR and any serial console, then retry."); }
            catch (InvalidOperationException) { throw new FlashException("The connection on " + port + " broke off."); }
            catch (ArgumentException) { throw new FlashException("There is no usable port " + port + "."); }
            catch (TimeoutException) { throw new FlashException("The tracker on " + port + " does not answer."); }
            catch (IOException e) { throw new FlashException("No connection on " + port + ": " + e.Message.Trim()); }
        }

        // ---- Windows device tree ----

        static List<string> Ids(string enumerator)
        {
            for (int attempt = 0; attempt < 3; attempt++) // the list may grow in between
            {
                int size;
                if (CM_Get_Device_ID_List_Size(out size, enumerator, 0x101) != 0 || size < 2) break;
                char[] buffer = new char[size + 256];
                if (CM_Get_Device_ID_List(enumerator, buffer, buffer.Length, 0x101) != 0) continue;
                return new List<string>(new string(buffer).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries));
            }
            return new List<string>();
        }

        static string Parent(string id)
        {
            uint node, parent;
            StringBuilder b = new StringBuilder(400);
            if (CM_Locate_DevNode(out node, id, 0) != 0 || CM_Get_Parent(out parent, node, 0) != 0 || CM_Get_Device_ID(parent, b, b.Capacity, 0) != 0) return null;
            return b.ToString();
        }

        static string Location(string id)
        {
            uint node, type;
            byte[] data = new byte[4096];
            int size = data.Length;
            PropertyKey key = new PropertyKey();
            key.Category = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"); // DEVPKEY_Device_LocationPaths
            key.Id = 37;
            if (CM_Locate_DevNode(out node, id, 0) != 0 || CM_Get_DevNode_Property(node, ref key, out type, data, ref size, 0) != 0) return null;
            string s = Encoding.Unicode.GetString(data, 0, size);
            int end = s.IndexOf('\0');
            return end > 0 ? s.Substring(0, end) : null;
        }

        static Dictionary<int, string> Letters()
        {
            Dictionary<int, string> r = new Dictionary<int, string>();
            foreach (DriveInfo d in DriveInfo.GetDrives())
            {
                if (d.DriveType != DriveType.Removable) continue;
                int n = DiskNumber(@"\\.\" + d.Name.Substring(0, 2));
                if (n >= 0) r[n] = d.Name;
            }
            return r;
        }

        static int DiskNumber(string path)
        {
            using (SafeFileHandle h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                int[] n = new int[3];
                int got;
                return !h.IsInvalid && DeviceIoControl(h, 0x2D1080, IntPtr.Zero, 0, n, 12, out got, IntPtr.Zero) ? n[1] : -1;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct PropertyKey { public Guid Category; public uint Id; }
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_ID_List_SizeW")]
        static extern int CM_Get_Device_ID_List_Size(out int size, string filter, int flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_ID_ListW")]
        static extern int CM_Get_Device_ID_List(string filter, [Out] char[] buffer, int size, int flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Locate_DevNodeW")]
        static extern int CM_Locate_DevNode(out uint node, string id, int flags);
        [DllImport("cfgmgr32.dll")]
        static extern int CM_Get_Parent(out uint parent, uint node, int flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_IDW")]
        static extern int CM_Get_Device_ID(uint node, StringBuilder id, int size, int flags);
        [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_PropertyW")]
        static extern int CM_Get_DevNode_Property(uint node, ref PropertyKey key, out uint type, byte[] data, ref int size, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
        static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr input, int inputSize, int[] output, int outputSize, out int got, IntPtr overlapped);
    }
}
