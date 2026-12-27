using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace TrackerFlasher
{
    /// <summary>Made-up trackers for the tests and for --demo. Nothing here touches USB.</summary>
    public class SimHardware : IHardware
    {
        public class Tracker
        {
            public string Location, Commit, Id = "0", Address = "C0FFEE000001", Board = Firmware.Board, Refusal;
            public Mode Mode;
            public bool IgnoresDfu, PortBusy, KeepsOld, StaysAway, ErrorAtEnd = true;
            public int FailAfter = -1; // bytes
            public int BlockTime = 12; // ms for 4 KB when it runs in real time
            public int ScanErrors;     // so many looks fail while it restarts
            public int BusyUntil;      // ticks of the simulated clock
            public MemoryStream Got = new MemoryStream();
        }

        public readonly List<Tracker> Trackers = new List<Tracker>();
        public readonly List<string> Log = new List<string>();
        public Firmware File; // what a complete copy becomes
        public bool RealTime;
        int clock;

        public void Sleep(int milliseconds)
        {
            Interlocked.Add(ref clock, milliseconds);
            if (RealTime) Thread.Sleep(milliseconds);
        }

        /// <summary>A UF2 file with the marks of real firmware and nothing that would run.</summary>
        public static Firmware MakeFirmware(string commit, bool receiver)
        {
            byte[] d = MakeFile(commit, receiver);
            return Firmware.Parse(d, "tracker.uf2");
        }

        public static byte[] MakeFile(string commit, bool receiver)
        {
            const int count = 1440;
            byte[] image = new byte[count * 256];
            for (int i = 0; i < image.Length; i++) image[i] = (byte)(i * 7 + i / 256);
            BitConverter.GetBytes(0x20020000u).CopyTo(image, 0); // stack
            BitConverter.GetBytes(0x00002001u).CopyTo(image, 4); // start address
            string name = receiver ? "SlimeVR-Tracker-nRF-Receiver" : "SlimeVR-Tracker-nRF";
            Encoding.ASCII.GetBytes("\0" + name + " 0.0.0 (Commit " + commit + ", Build x)\0" + Firmware.Board + "\0").CopyTo(image, 4096);
            byte[] d = new byte[count * 512];
            for (int i = 0; i < count; i++)
            {
                uint[] head = { 0x0A324655, 0x9E5D5157, 0x2000, 0x1000 + (uint)i * 256, 256, (uint)i, count, 0x621E937A };
                Buffer.BlockCopy(head, 0, d, i * 512, 32);
                Buffer.BlockCopy(image, i * 256, d, i * 512 + 32, 256);
                BitConverter.GetBytes(0x0AB16F30u).CopyTo(d, i * 512 + 508);
            }
            return d;
        }

        string Name(Tracker t) { return "COM" + (11 + Trackers.IndexOf(t)); }

        public List<Device> Scan()
        {
            List<Device> r = new List<Device>();
            foreach (Tracker t in Trackers)
            {
                if (t.ScanErrors > 0 && t.Got.Length > 0) { t.ScanErrors--; throw new IOException("changing"); }
                if (clock < t.BusyUntil) continue;
                Device d = new Device();
                d.Location = t.Location;
                d.Mode = t.Mode;
                if (t.Mode == Mode.Running) d.Port = Name(t); else d.Drive = Name(t);
                r.Add(d);
            }
            return r;
        }

        Tracker Get(string name) { return Trackers[int.Parse(name.Substring(3)) - 11]; }

        public Details InspectDrive(string drive)
        {
            Details r = new Details();
            r.Refusal = Get(drive).Refusal;
            r.Commit = r.Refusal == null ? Get(drive).Commit : null;
            return r;
        }

        public string Console(string port, string command, int milliseconds)
        {
            Tracker t = Get(port);
            lock (Log) Log.Add(command);
            if (t.PortBusy) throw new FlashException("Another program is using " + port + ". Close SlimeVR and any serial console, then retry.");
            if (command == "dfu")
            {
                if (!t.IgnoresDfu) { t.Mode = Mode.Flash; t.BusyUntil = clock + 1500; }
                return "";
            }
            return "SlimeVR-Tracker-nRF 0.0.0 (Commit " + t.Commit + ", Build x)\nDevice address: " + t.Address + "\nTracker ID: " + t.Id + "\nBoard: " + t.Board + "\n";
        }

        public Stream OpenTarget(string drive) { return new Target(this, Get(drive)); }

        class Target : Stream
        {
            readonly SimHardware hw;
            readonly Tracker t;
            readonly System.Diagnostics.Stopwatch time = System.Diagnostics.Stopwatch.StartNew();
            public Target(SimHardware h, Tracker tracker) { hw = h; t = tracker; t.Got.SetLength(0); }
            public override void Write(byte[] b, int o, int n)
            {
                if (t.FailAfter >= 0 && t.Got.Length + n > t.FailAfter) throw new IOException("The device is not ready.");
                t.Got.Write(b, o, n);
                if (hw.RealTime)
                {
                    long wait = t.Got.Length / 4096 * t.BlockTime - time.ElapsedMilliseconds;
                    if (wait > 0) Thread.Sleep((int)wait);
                }
                if (t.Got.Length < hw.File.Bytes.Length) return;
                if (!t.KeepsOld) t.Commit = hw.File.Commit;
                t.Mode = Mode.Running;
                t.BusyUntil = t.StaysAway ? int.MaxValue : hw.clock + 2500;
                if (t.ErrorAtEnd) throw new IOException("0x80070022");
            }
            public override void Flush() { }
            protected override void Dispose(bool disposing) { if (t.ErrorAtEnd && t.Got.Length == hw.File.Bytes.Length) throw new IOException("gone"); }
            public override bool CanRead { get { return false; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return true; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override int Read(byte[] b, int o, int n) { throw new NotSupportedException(); }
            public override long Seek(long o, SeekOrigin s) { throw new NotSupportedException(); }
            public override void SetLength(long v) { throw new NotSupportedException(); }
        }
    }
}
