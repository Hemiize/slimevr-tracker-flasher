using System;
using System.Collections.Generic;
using System.IO;

namespace TrackerFlasher
{
    static class Tests
    {
        static int failed, passed;
        static void Check(string name, bool ok, string got)
        {
            if (ok) passed++; else failed++;
            Console.WriteLine((ok ? "ok    " : "FAIL  ") + name + (got == null ? "" : "  ->  " + got));
        }

        static string LoadError(string path) { try { Firmware.Load(path); return null; } catch (FlashException e) { return e.Message; } }

        static string Mutated(byte[] good, Action<byte[]> change, int length)
        {
            string p = Path.GetTempFileName();
            byte[] d = new byte[length];
            Array.Copy(good, d, length);
            change(d);
            File.WriteAllBytes(p, d);
            try { return LoadError(p); } finally { File.Delete(p); }
        }

        static void Flow(string name, Firmware fw, Mode mode, Action<SimHardware.Tracker> setup, string expect)
        {
            SimHardware hw = new SimHardware();
            hw.File = fw;
            SimHardware.Tracker t = new SimHardware.Tracker();
            t.Location = "A#USB(1)"; t.Commit = "111111111111"; t.Mode = mode;
            setup(t);
            hw.Trackers.Add(t);
            string got = null;
            double last = -1;
            bool backwards = false, claimed = false;
            try { new Engine(hw).Flash(t.Location, fw, delegate(string s, double p) { if (p < last) backwards = true; last = p; if (s == "Restarting") claimed = true; }); }
            catch (FlashException e) { got = e.Message; }
            bool ok = expect == null ? got == null && t.Got.Length == fw.Bytes.Length : got != null && got.Contains(expect);
            if (expect == null)
            {
                byte[] w = t.Got.ToArray();
                for (int i = 0; i < w.Length; i++) if (w[i] != fw.Bytes[i]) { ok = false; break; }
            }
            if (t.Refusal != null && t.Got.Length != 0) ok = false;
            if (t.FailAfter >= 0 && claimed) ok = false; // a broken copy is not a restart
            foreach (string sent in hw.Log) if (t.Board != Firmware.Board && sent != "info") ok = false; // left alone
            Check("flow: " + name, ok && !backwards, got ?? "done");
        }

        static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--list")
            {
                UsbHardware hw = new UsbHardware();
                Engine e = new Engine(hw);
                System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
                List<Device> all = hw.Scan();
                Console.WriteLine(all.Count + " trackers with a data connection, found in " + w.ElapsedMilliseconds + " ms");
                foreach (Device d in all)
                {
                    Console.Write(d.Location.Substring(d.Location.IndexOf("USBROOT")) + "  " + d.Mode + "  " + (d.Port ?? d.Drive ?? "-"));
                    try { Details x = e.Describe(d); Console.WriteLine("  commit " + x.Commit + "  id " + x.Id + "  refusal: " + (x.Refusal ?? "none")); }
                    catch (FlashException x) { Console.WriteLine("  " + x.Message); }
                }
                return 0;
            }
            // Real firmware files, if a folder is given. Those with "tracker" in the name must be accepted, all others refused.
            if (args.Length > 0)
                foreach (string f in Directory.GetFiles(args[0], "*.uf2", SearchOption.AllDirectories))
                {
                    string error = LoadError(f);
                    bool tracker = Path.GetFileName(f).Contains("tracker");
                    Check("file " + Path.GetFileName(f), tracker == (error == null), error ?? "tracker, commit " + Firmware.Load(f).Commit);
                }
            Firmware fw = SimHardware.MakeFirmware("222222222222", false);
            byte[] g = fw.Bytes, receiver = SimHardware.MakeFile("333333333333", true);
            Action<byte[]> none = delegate { };
            foreach (KeyValuePair<string, string> k in new Dictionary<string, string> {
                { "empty", Mutated(g, none, 0) },
                { "half a block missing", Mutated(g, none, g.Length - 256) },
                { "last block missing", Mutated(g, none, g.Length - 512) },
                { "broken magic", Mutated(g, delegate(byte[] d) { d[5120] ^= 1; }, g.Length) },
                { "other chip", Mutated(g, delegate(byte[] d) { d[28] ^= 1; }, g.Length) },
                { "bootloader address", Mutated(g, delegate(byte[] d) { d[14] = 0x0F; }, g.Length) },
                { "address 0", Mutated(g, delegate(byte[] d) { d[13] = 0; }, g.Length) },
                { "same place twice", Mutated(g, delegate(byte[] d) { Array.Copy(d, 12, d, 512 + 12, 4); }, g.Length) },
                { "invalid start", Mutated(g, delegate(byte[] d) { d[32 + 7] = 0x55; }, g.Length) },
                { "the receiver's firmware", Mutated(receiver, none, receiver.Length) },
                { "missing file", LoadError(@"C:\does-not-exist\nope.uf2") } })
                Check("rejects " + k.Key, k.Value != null, k.Value);

            Action<SimHardware.Tracker> plain = delegate { };
            Flow("in flash mode, Windows error at the end", fw, Mode.Flash, plain, null);
            Flow("in flash mode, no error at the end", fw, Mode.Flash, delegate(SimHardware.Tracker t) { t.ErrorAtEnd = false; }, null);
            Flow("running, switched by the program", fw, Mode.Running, plain, null);
            Flow("already this version", fw, Mode.Flash, delegate(SimHardware.Tracker t) { t.Commit = fw.Commit; }, null);
            Flow("Windows is busy with its device list", fw, Mode.Running, delegate(SimHardware.Tracker t) { t.ScanErrors = 3; }, null);
            Flow("ignores the switch", fw, Mode.Running, delegate(SimHardware.Tracker t) { t.IgnoresDfu = true; }, "did not go into flash mode");
            Flow("port in use", fw, Mode.Running, delegate(SimHardware.Tracker t) { t.PortBusy = true; }, "Another program");
            Flow("running, a different kind of tracker", fw, Mode.Running, delegate(SimHardware.Tracker t) { t.Board = "other_board"; }, "different kind of tracker");
            Flow("is the receiver", fw, Mode.Flash, delegate(SimHardware.Tracker t) { t.Refusal = "This is the receiver, not a tracker."; }, "receiver");
            Flow("cable pulled at 40 %", fw, Mode.Flash, delegate(SimHardware.Tracker t) { t.FailAfter = g.Length * 2 / 5; }, "still in flash mode");
            Flow("does not come back", fw, Mode.Flash, delegate(SimHardware.Tracker t) { t.StaysAway = true; }, "did not come back");
            Flow("comes back with the old version", fw, Mode.Flash, delegate(SimHardware.Tracker t) { t.KeepsOld = true; }, "still runs 111111111111");
            Flow("version unreadable afterwards", fw, Mode.Flash, delegate(SimHardware.Tracker t) { t.PortBusy = true; }, "version could not be read");

            foreach (string port in new[] { "COM250", "nonsense" })
            {
                string got = null;
                try { new UsbHardware().Console(port, "info", 1); } catch (FlashException e) { got = e.Message; }
                Check("port that is gone: " + port, got != null, got);
            }
            string gone = null;
            try { new UsbHardware().InspectDrive(@"C:\does-not-exist"); } catch (FlashException e) { gone = e.Message; }
            Check("drive that is gone", gone != null, gone);

            // The real drive class on a folder that looks like a tracker's drive.
            string dir = Path.Combine(Path.GetTempPath(), "flasher-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                UsbHardware hw = new UsbHardware();
                File.WriteAllText(Path.Combine(dir, "INFO_UF2.TXT"), "UF2 Bootloader\r\nBoard-ID: HLM-SLIMEVR\r\nDate: x\r\n");
                File.WriteAllBytes(Path.Combine(dir, "CURRENT.UF2"), g);
                Check("drive with a tracker", hw.InspectDrive(dir).Refusal == null && hw.InspectDrive(dir).Commit == fw.Commit, hw.InspectDrive(dir).Commit);
                File.WriteAllBytes(Path.Combine(dir, "CURRENT.UF2"), receiver);
                Check("drive with the receiver is refused", hw.InspectDrive(dir).Refusal != null, hw.InspectDrive(dir).Refusal);
                File.WriteAllText(Path.Combine(dir, "INFO_UF2.TXT"), "Board-ID: OTHER\r\n");
                Check("drive of another board is refused", hw.InspectDrive(dir).Refusal != null, hw.InspectDrive(dir).Refusal);
                using (Stream s = hw.OpenTarget(dir)) for (int i = 0; i < g.Length; i += 4096) s.Write(g, i, Math.Min(4096, g.Length - i));
                Check("written file is identical", Convert.ToBase64String(File.ReadAllBytes(Path.Combine(dir, "FIRMWARE.UF2"))) == Convert.ToBase64String(g), null);
            }
            finally { Directory.Delete(dir, true); }
            Console.WriteLine(passed + " passed, " + failed + " failed");
            return failed == 0 ? 0 : 1;
        }
    }
}
