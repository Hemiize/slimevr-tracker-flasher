using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TrackerFlasher
{
    /// <summary>Takes the pictures for the readme from the real window with made-up trackers.</summary>
    static class Shots
    {
        const double Scale = 2;

        [STAThread]
        static void Main(string[] args)
        {
            string folder = args[0];
            Directory.CreateDirectory(folder);
            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            app.Startup += async delegate
            {
                await Film(folder);
                await Problems(folder);
                app.Shutdown();
            };
            app.Run();
        }

        static MainWindow Open(SimHardware sim, double width, double height)
        {
            MainWindow m = new MainWindow(sim, sim.File);
            m.Window.ShowInTaskbar = false;
            m.Window.ShowActivated = false;
            m.Window.WindowStartupLocation = WindowStartupLocation.Manual;
            m.Window.Left = m.Window.Top = -5000;
            m.Window.Width = width;
            m.Window.Height = height;
            TextOptions.SetTextFormattingMode(m.Window, TextFormattingMode.Ideal); // sharp at this scale
            m.Window.Show();
            return m;
        }

        static async Task Film(string folder)
        {
            SimHardware sim = new SimHardware();
            sim.RealTime = true;
            sim.File = SimHardware.MakeFirmware("5f1c9a2e7b40", false);
            for (int i = 0; i < 6; i++)
            {
                SimHardware.Tracker t = new SimHardware.Tracker();
                t.Location = "X#USB(9)#USB(" + (i + 1) + ")";
                t.Id = i.ToString();
                t.Mode = Mode.Running;
                t.Commit = "c03d718e64af";
                t.BlockTime = 16 + i * 5 % 6 * 3;
                sim.Trackers.Add(t);
            }
            MainWindow m = Open(sim, 660, 826);
            await Task.Delay(3500);
            DateTime start = DateTime.UtcNow;
            List<string> times = new List<string>();
            bool pressed = false;
            DateTime end = DateTime.MaxValue;
            while (DateTime.UtcNow < end)
            {
                double ms = (DateTime.UtcNow - start).TotalMilliseconds;
                Save(m.Window, Path.Combine(folder, "film-" + times.Count.ToString("000") + ".png"));
                times.Add(((int)ms).ToString());
                if (!pressed && ms > 400) { m.Press(); pressed = true; }
                if (pressed && m.Busy() == 0 && end == DateTime.MaxValue) end = DateTime.UtcNow.AddMilliseconds(300);
                await Task.Delay(40);
            }
            File.WriteAllLines(Path.Combine(folder, "film.txt"), times.ToArray());
            m.Window.Close();
        }

        static async Task Problems(string folder)
        {
            MainWindow m = Open(Program.Demo(), 660, 985);
            await Task.Delay(3500);
            Save(m.Window, Path.Combine(folder, "found.png"));
            m.Press();
            await Task.Delay(1000);
            while (m.Busy() > 0) await Task.Delay(200);
            await Task.Delay(300);
            Save(m.Window, Path.Combine(folder, "problems.png"));
            m.Window.Close();
        }

        static void Save(Window w, string file)
        {
            FrameworkElement e = (FrameworkElement)w.Content;
            w.UpdateLayout();
            double width = e.ActualWidth + e.Margin.Left + e.Margin.Right, height = e.ActualHeight + e.Margin.Top + e.Margin.Bottom;
            DrawingVisual v = new DrawingVisual();
            using (DrawingContext c = v.RenderOpen())
            {
                c.DrawRectangle(w.Background, null, new Rect(0, 0, width, height));
                c.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(e.Margin.Left, e.Margin.Top, e.ActualWidth, e.ActualHeight));
            }
            RenderTargetBitmap b = new RenderTargetBitmap((int)(width * Scale), (int)(height * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
            b.Render(v);
            PngBitmapEncoder p = new PngBitmapEncoder();
            p.Frames.Add(BitmapFrame.Create(b));
            using (FileStream s = File.Create(file)) p.Save(s);
        }
    }
}
