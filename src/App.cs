using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

[assembly: AssemblyTitle("Tracker Flasher")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace TrackerFlasher
{
    public enum Phase { Reading, Ready, Refused, Unreadable, Busy, Done, Failed }

    public class Row : INotifyPropertyChanged
    {
        static readonly Brush Soft = Make("#A3A0A0"), Good = Make("#7FCB92"), Bad = Make("#F0A35E"), Work = Make("#F1EFEC"), Red = Make("#C9313D");
        static Brush Make(string c) { Brush b = (Brush)new BrushConverter().ConvertFromString(c); b.Freeze(); return b; }

        public Device Device;
        public Phase Phase = Phase.Reading;
        public string Name, Commit, Id, Message;
        bool chosen;
        double progress;

        public event PropertyChangedEventHandler PropertyChanged;
        public event Action ChosenChanged;
        public void Refresh() { if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(null)); }

        public string Title { get { return Name + (Id != null ? "  ·  Tracker " + Id : ""); } }
        public string Version { get { return Commit ?? ""; } }
        public string Status { get { return Message; } }
        public bool CanChoose { get { return Phase != Phase.Busy && Phase != Phase.Reading && Phase != Phase.Refused; } }
        public bool Chosen
        {
            get { return chosen && CanChoose; }
            set { chosen = value; if (ChosenChanged != null) ChosenChanged(); }
        }
        public double Progress { get { return progress; } set { progress = value; } }
        public Brush StatusBrush { get { return Phase == Phase.Done ? Good : Phase == Phase.Failed || Phase == Phase.Refused || Phase == Phase.Unreadable ? Bad : Phase == Phase.Busy ? Work : Soft; } }
        public Brush BarBrush { get { return Phase == Phase.Done ? Good : Phase == Phase.Failed ? Bad : Red; } }
        public Visibility BarVisibility { get { return Phase == Phase.Busy || Phase == Phase.Done || Phase == Phase.Failed ? Visibility.Visible : Visibility.Collapsed; } }
    }

    public class MainWindow
    {
        public readonly Window Window;
        readonly IHardware hw;
        readonly Engine engine;
        readonly ObservableCollection<Row> rows = new ObservableCollection<Row>();
        readonly TextBlock fileTitle, fileNote, listTitle, footer;
        readonly Button go, choose;
        readonly Border empty;
        Firmware firmware;
        bool scanning;

        T Get<T>(string name) where T : class { return (T)Window.FindName(name); }

        public MainWindow(IHardware hardware, Firmware file)
        {
            hw = hardware;
            engine = new Engine(hw);
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Window.xaml")) Window = (Window)XamlReader.Load(s);
            fileTitle = Get<TextBlock>("FileTitle"); fileNote = Get<TextBlock>("FileNote");
            listTitle = Get<TextBlock>("ListTitle"); footer = Get<TextBlock>("Footer");
            go = Get<Button>("Go"); choose = Get<Button>("Choose"); empty = Get<Border>("Empty");
            Get<ItemsControl>("List").ItemsSource = rows;
            go.Click += delegate { Start(); };
            choose.Click += delegate { Pick(); };
            Window.Closing += delegate(object o, CancelEventArgs e)
            {
                if (Busy() == 0) return;
                MessageBox.Show(Window, "Trackers are still being flashed. Please wait until they are done.", "Tracker Flasher", MessageBoxButton.OK, MessageBoxImage.Information);
                e.Cancel = true;
            };
            Window.Height = Math.Min(Window.Height, SystemParameters.WorkArea.Height - 40);
            Window.AllowDrop = true;
            Window.DragOver += delegate(object o, DragEventArgs e) { e.Effects = Dropped(e) != null ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            Window.Drop += delegate(object o, DragEventArgs e) { string f = Dropped(e); if (f != null) Load(f); };
            Use(file, "Choose the tracker firmware", "A .uf2 file. You can also drop it onto this window.");
            DispatcherTimer t = new DispatcherTimer();
            t.Interval = TimeSpan.FromSeconds(1);
            t.Tick += delegate { Scan(); };
            t.Start();
            Window.Loaded += delegate { Scan(); };
        }

        public int Busy() { int n = 0; foreach (Row r in rows) if (r.Phase == Phase.Busy) n++; return n; }
        int Count(Phase p) { int n = 0; foreach (Row r in rows) if (r.Phase == p) n++; return n; }

        void Pick()
        {
            Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog();
            d.Filter = "Tracker firmware (*.uf2)|*.uf2";
            if (firmware != null && File.Exists(firmware.Path)) d.InitialDirectory = Path.GetDirectoryName(firmware.Path);
            if (d.ShowDialog(Window) == true) Load(d.FileName);
        }

        public void Load(string path)
        {
            try { Use(Firmware.Load(path), null, null); }
            catch (FlashException e) { Use(null, "No usable firmware", Path.GetFileName(path) + ": " + e.Message); }
        }

        void Use(Firmware f, string title, string note)
        {
            firmware = f;
            if (f != null)
            {
                title = "Version " + f.Commit;
                note = Path.GetFileName(f.Path) + (File.Exists(f.Path) ? ", " + File.GetLastWriteTime(f.Path).ToString("d MMM yyyy, HH:mm", System.Globalization.CultureInfo.InvariantCulture) : "")
                    + ". Checked: complete and made for these trackers. The receiver needs a matching version.";
            }
            fileTitle.Text = title;
            fileNote.Text = note;
            choose.Content = f == null ? "Choose file" : "Other file";
            foreach (Row r in rows) if (r.Phase == Phase.Ready) Judge(r);
            Update();
        }

        /// <summary>The file that is being dragged over the window, null if it is no use right now.</summary>
        string Dropped(DragEventArgs e)
        {
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            return Busy() == 0 && files != null && files.Length == 1 && files[0].EndsWith(".uf2", StringComparison.OrdinalIgnoreCase) ? files[0] : null;
        }

        /// <summary>The way to a port: every hub on it, then the port itself.</summary>
        static List<string> Way(Row r)
        {
            List<string> way = new List<string>();
            foreach (Match m in Regex.Matches(r.Device.Location, @"#USB\((\d+)\)")) way.Add(m.Groups[1].Value);
            return way;
        }

        /// <summary>Usually the port number is enough. Two hubs both have a port 1, though: then the name says which hub, too.</summary>
        void NameRows()
        {
            List<List<string>> ways = new List<List<string>>();
            foreach (Row r in rows) ways.Add(Way(r));
            HashSet<string> last = new HashSet<string>();
            bool twice = false;
            foreach (List<string> w in ways) if (w.Count > 0 && !last.Add(w[w.Count - 1])) twice = true;
            int skip = 0; // what they all have in common says nothing
            while (twice && ways.TrueForAll(w => w.Count > skip + 1 && w[skip] == ways[0][skip])) skip++;
            for (int i = 0; i < rows.Count; i++)
            {
                List<string> w = ways[i];
                int from = twice ? skip : w.Count - 1;
                string name = w.Count == 0 ? "USB" : (w.Count == 1 ? "USB port " : "Hub port ") + string.Join("-", w.GetRange(from, w.Count - from).ToArray());
                if (rows[i].Name != name) { rows[i].Name = name; rows[i].Refresh(); }
            }
        }

        /// <summary>Null when Windows is just changing its list. The next look is a second away.</summary>
        List<Device> TryScan()
        {
            try { return hw.Scan(); }
            catch (Exception) { return null; }
        }

        async void Scan()
        {
            if (scanning) return;
            scanning = true;
            try
            {
                List<Device> now = await Task.Run(() => TryScan());
                if (now == null) return;
                for (int i = rows.Count - 1; i >= 0; i--)
                    if (rows[i].Phase != Phase.Busy && !now.Exists(d => d.Location == rows[i].Device.Location)) rows.RemoveAt(i);
                foreach (Device d in now)
                {
                    int at = 0;
                    Row row = null;
                    foreach (Row r in rows)
                    {
                        if (r.Device.Location == d.Location) row = r;
                        if (UsbHardware.CompareLocations(r.Device.Location, d.Location) < 0) at++;
                    }
                    if (row != null && row.Phase == Phase.Busy) continue;
                    if (row != null && row.Device.Mode == d.Mode && row.Device.Port == d.Port && row.Device.Drive == d.Drive) continue;
                    if (row == null)
                    {
                        row = new Row();
                        row.ChosenChanged += Update;
                        rows.Insert(at, row);
                    }
                    row.Device = d;
                    row.Phase = Phase.Reading;
                    row.Commit = row.Id = null;
                    row.Message = "Reading its version";
                    row.Refresh();
                    if ((d.Mode == Mode.Flash ? d.Drive : d.Port) != null) Describe(row, d);
                }
                NameRows();
                Update();
            }
            finally { scanning = false; }
        }

        async void Describe(Row row, Device d)
        {
            Details x = null;
            string problem = null;
            try { x = await Task.Run(() => engine.Describe(d)); }
            catch (Exception e) { problem = e is FlashException ? e.Message : "Can't be read: " + e.Message; }
            if (row.Device != d || row.Phase != Phase.Reading) return;
            if (x != null && x.Refusal != null) { row.Phase = Phase.Refused; row.Message = x.Refusal; row.Chosen = false; }
            else if (x == null) { row.Phase = Phase.Unreadable; row.Message = problem; row.Chosen = false; }
            else
            {
                row.Commit = x.Commit;
                row.Id = x.Id;
                row.Phase = Phase.Ready;
                Judge(row);
            }
            row.Refresh();
            Update();
        }

        void Judge(Row r)
        {
            bool same = firmware != null && r.Commit == firmware.Commit, waiting = r.Device.Mode == Mode.Flash;
            r.Message = same ? (waiting ? "Has this version, waiting in flash mode. Flashing restarts it." : "Up to date")
                : r.Commit == null ? "Version unknown" : "Has a different version";
            r.Chosen = !same || waiting; // one in flash mode does not track until it was flashed
            r.Refresh();
        }

        void Update()
        {
            int chosen = 0, busy = Busy(), done = Count(Phase.Done), failed = Count(Phase.Failed);
            foreach (Row r in rows) if (r.Chosen) chosen++;
            empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            listTitle.Text = rows.Count == 0 ? "" : rows.Count == 1 ? "1 tracker on USB" : rows.Count + " trackers on USB";
            go.Content = busy > 0 ? "Flashing " + busy : chosen == 0 ? "Flash" : chosen == 1 ? "Flash 1 tracker" : "Flash " + chosen + " trackers";
            go.IsEnabled = busy == 0 && chosen > 0 && firmware != null;
            choose.IsEnabled = busy == 0;
            footer.Text = busy > 0 ? "Leave them plugged in until every one is done."
                : failed > 0 ? failed + " not finished. The reason is shown at the tracker."
                : done > 0 && chosen == 0 ? "Done. Lay flashed trackers flat and still for a minute."
                : "Pairing and calibration stay on the tracker.";
        }

        void Start()
        {
            Firmware fw = firmware;
            foreach (Row r in new List<Row>(rows)) if (r.Chosen) Flash(r, fw);
            Update();
        }

        async void Flash(Row row, Firmware fw)
        {
            string location = row.Device.Location;
            row.Phase = Phase.Busy;
            row.Progress = 0;
            row.Message = "Starting";
            row.Refresh();
            DateTime shown = DateTime.MinValue;
            Action<string, double> report = delegate(string text, double part)
            {
                bool writing = text == "Writing" && part < 1;
                if (writing && (DateTime.UtcNow - shown).TotalMilliseconds < 80) return;
                shown = DateTime.UtcNow;
                Window.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (row.Phase != Phase.Busy) return;
                    row.Progress = part;
                    row.Message = text == "Writing" ? "Writing, " + (int)(part * 100) + " %" : text;
                    row.Refresh();
                }));
            };
            try
            {
                Details x = await Task.Run(() => engine.Flash(location, fw, report));
                row.Commit = x.Commit;
                row.Id = x.Id;
                row.Progress = 1;
                row.Message = "Done. The tracker runs the new version.";
                row.Phase = Phase.Done;
            }
            catch (Exception e)
            {
                row.Message = e is FlashException ? e.Message : "Unexpected error: " + e.Message;
                row.Phase = Phase.Failed;
            }
            // Remember what is there now, otherwise the next look takes it for a new one.
            List<Device> all = await Task.Run(() => TryScan());
            Device now = all == null ? null : all.Find(d => d.Location == location);
            if (now != null) row.Device = now;
            row.Chosen = row.Phase == Phase.Failed;
            row.Refresh();
            Update();
        }

        public void Press() { Start(); }
    }

    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            bool demo = args.Length > 0 && args[0] == "--demo";
            bool first;
            using (Mutex one = new Mutex(true, "TrackerFlasher-one-window", out first))
            {
                if (!demo && !first)
                {
                    MessageBox.Show("Tracker Flasher is already open.", "Tracker Flasher");
                    return;
                }
                Application app = new Application();
                MainWindow m;
                if (demo)
                {
                    SimHardware sim = Demo();
                    m = new MainWindow(sim, sim.File);
                    m.Window.Title = "Tracker Flasher (demo, made-up trackers)";
                }
                else
                {
                    m = new MainWindow(new UsbHardware(), null);
                    string path = args.Length > 0 ? args[0] : Newest(AppDomain.CurrentDomain.BaseDirectory);
                    if (path != null) m.Load(path);
                }
                app.Run(m.Window);
            }
        }

        /// <summary>The newest usable tracker firmware in the program's own folder, or null.</summary>
        static string Newest(string folder)
        {
            string best = null;
            foreach (string f in Directory.GetFiles(folder, "*.uf2"))
            {
                try { Firmware.Load(f); }
                catch (FlashException) { continue; }
                if (best == null || File.GetLastWriteTimeUtc(f) > File.GetLastWriteTimeUtc(best)) best = f;
            }
            return best;
        }

        public static SimHardware Demo()
        {
            SimHardware s = new SimHardware();
            s.RealTime = true;
            s.File = SimHardware.MakeFirmware("5f1c9a2e7b40", false);
            for (int i = 1; i <= 8; i++)
            {
                SimHardware.Tracker t = new SimHardware.Tracker();
                t.Location = "X#USB(9)#USB(" + (i > 3 ? "4)#USB(" + (i - 3) : i.ToString()) + ")";
                t.Id = (i - 1).ToString();
                t.Mode = i <= 3 ? Mode.Flash : Mode.Running;
                t.Commit = i == 1 || i == 6 ? s.File.Commit : "c03d718e64af";
                t.BlockTime = 11 + i * 5 % 7;
                if (i == 3) t.FailAfter = 330000;
                if (i == 5) { t.PortBusy = true; }
                s.Trackers.Add(t);
            }
            return s;
        }
    }
}
