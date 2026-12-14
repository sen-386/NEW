// Veyra translate — Veyra's own translation layer.
//
// It reads the picture Veyra is showing (Veyra's own window, on this PC only),
// recognises the English text with Windows' OCR, translates it with the local
// EN→AR model that travels with Veyra (translate/model, CTranslate2 through the
// bundled Python), and draws the Arabic back over the English: the spoken line
// at the bottom, and the menus where their words were.
//
// Nothing leaves this PC. No other application is used or needed.
// Control panel: http://127.0.0.1:9232/state | /cmd (Veyra's «ترجمة» tab).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Media = System.Windows.Media;

namespace VeyraTranslate
{
    static class Native
    {
        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TRANSPARENT = 0x20;
        public const int WS_EX_TOOLWINDOW = 0x80;
        public const int WS_EX_NOACTIVATE = 0x08000000;
        public const int WM_MOUSEACTIVATE = 0x0021;
        public const int MA_NOACTIVATE = 3;
        public const uint SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_NOZORDER = 0x04;
        public const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);

        public struct RECT { public int Left, Top, Right, Bottom; }
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);

        public static RECT Bounds(IntPtr h)
        {
            RECT r;
            if (DwmGetWindowAttribute(h, DWMWA_EXTENDED_FRAME_BOUNDS, out r, Marshal.SizeOf(typeof(RECT))) == 0 &&
                (r.Right - r.Left) > 0 && (r.Bottom - r.Top) > 0) return r;
            GetWindowRect(h, out r);
            return r;
        }
    }

    sealed class Item
    {
        public double X, Y, W, H;      // normalized to the captured window
        public string En, Ar;
        public Drawing.Color Bg;
        public bool Caption;
        public double Fx;              // font size, fraction of the window height
    }

    sealed class RenderState
    {
        public readonly List<Item> Items = new List<Item>();
        public string CaptionAr = "";
        public double Size = 1.0;
        public string Color = "#FFFFFF";
        public double Opacity = 0.5;
        public bool Show = true, Menus = true;
        public int Seen;
        public string Signature = "";
    }

    sealed class Layer : FrameworkElement
    {
        public RenderState State;
        static readonly CultureInfo Ar = CultureInfo.GetCultureInfo("ar");

        protected override void OnRender(DrawingContext dc)
        {
            var st = State;
            if (st == null || !st.Show) return;
            double W = RenderSize.Width, H = RenderSize.Height;
            if (W < 40 || H < 40) return;

            var family = Fonts.Resolve("cairo");

            foreach (var it in st.Items)
            {
                if (it.Caption || string.IsNullOrWhiteSpace(it.Ar)) continue;
                if (!st.Menus) continue;
                double x = it.X * W, y = it.Y * H, w = it.W * W, h = it.H * H;
                if (w < 6 || h < 5) continue;

                var bg = Media.Color.FromArgb(255, it.Bg.R, it.Bg.G, it.Bg.B);
                var bgBrush = new SolidColorBrush(bg);
                bgBrush.Freeze();
                dc.DrawRectangle(bgBrush, null, new Rect(x, y, w, h));

                double px = Math.Max(7, h * 0.74);
                var tf = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                var fill = new SolidColorBrush(Media.Color.FromRgb(255, 255, 255));
                fill.Freeze();
                var ft = new FormattedText(it.Ar, Ar, FlowDirection.RightToLeft, tf, px, fill, 1.0);
                if (ft.WidthIncludingTrailingWhitespace > w - 2)
                {
                    px = Math.Max(6, px * ((w - 2) / ft.WidthIncludingTrailingWhitespace));
                    ft = new FormattedText(it.Ar, Ar, FlowDirection.RightToLeft, tf, px, fill, 1.0);
                }
                ft.MaxTextWidth = Math.Max(2, w - 2);
                ft.MaxLineCount = 1;
                ft.Trimming = TextTrimming.CharacterEllipsis;
                ft.TextAlignment = TextAlignment.Center;
                var geo = ft.BuildGeometry(new System.Windows.Point(x + 1, y + Math.Max(0, (h - ft.Height) / 2.0)));
                dc.DrawGeometry(fill, null, geo);
            }

            if (string.IsNullOrWhiteSpace(st.CaptionAr)) return;

            // The spoken line: SARD-sized text over the picture, user style applied.
            double capPx = Math.Max(14, 26 * st.Size * (H / 1080.0) * 1.20);
            var ctf = new Typeface(family, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            var cf = new SolidColorBrush(ParseColor(st.Color));
            cf.Freeze();
            double maxW = W * 0.86;
            var probe = new FormattedText(st.CaptionAr, Ar, FlowDirection.RightToLeft, ctf, capPx, cf, 1.0);
            bool wraps = probe.WidthIncludingTrailingWhitespace > maxW;
            var fmt = new FormattedText(st.CaptionAr, Ar, FlowDirection.RightToLeft, ctf, capPx, cf, 1.0);
            if (wraps)
            {
                fmt.MaxTextWidth = maxW;
                fmt.TextAlignment = TextAlignment.Center;
            }
            double tw = wraps ? maxW : fmt.WidthIncludingTrailingWhitespace;
            double th = fmt.Height;
            double pad = Math.Max(8, capPx * 0.36);
            double bw = Math.Min(W * 0.92, tw + pad * 2);
            double bh = th + pad * 1.05;
            double bx = (W - bw) / 2.0;
            double by = H * 0.885 - bh / 2.0;

            var bgc = Media.Color.FromArgb((byte)Math.Round(Math.Max(0, Math.Min(1, st.Opacity)) * 255), 7, 7, 8);
            if (bgc.A > 0)
            {
                var brush = new SolidColorBrush(bgc);
                brush.Freeze();
                dc.DrawRoundedRectangle(brush, null, new Rect(bx, by, bw, bh), Math.Max(6, capPx * 0.4), Math.Max(6, capPx * 0.4));
            }
            double ox = bx + (bw + (wraps ? maxW : tw)) / 2.0;
            var geo2 = fmt.BuildGeometry(new System.Windows.Point(ox, by + (bh - th) / 2.0));
            dc.DrawGeometry(cf, null, geo2);
            var pen = new Media.Pen(new SolidColorBrush(Media.Color.FromArgb(235, 0, 0, 0)), Math.Max(1.2, capPx * 0.055))
            {
                LineJoin = PenLineJoin.Round,
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            pen.Freeze();
            dc.DrawGeometry(null, pen, geo2);
        }

        static Media.Color ParseColor(string hex)
        {
            byte r = 255, g = 255, b = 255;
            try
            {
                if (!string.IsNullOrEmpty(hex))
                {
                    var s = hex.TrimStart('#');
                    if (s.Length >= 6)
                    {
                        r = Convert.ToByte(s.Substring(0, 2), 16);
                        g = Convert.ToByte(s.Substring(2, 2), 16);
                        b = Convert.ToByte(s.Substring(4, 2), 16);
                    }
                }
            }
            catch { }
            return Media.Color.FromRgb(r, g, b);
        }
    }

    static class Fonts
    {
        static Dictionary<string, Media.FontFamily> _map;
        public static FontFamily Resolve(string name)
        {
            if (_map == null) Load();
            FontFamily f;
            if (name != null && _map.TryGetValue(name.ToLowerInvariant(), out f)) return f;
            if (_map.TryGetValue("cairo", out f)) return f;
            return new Media.FontFamily("Segoe UI");
        }
        static void Load()
        {
            _map = new Dictionary<string, Media.FontFamily>();
            try
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fonts");
                if (!Directory.Exists(dir)) dir = AppDomain.CurrentDomain.BaseDirectory;
                var uri = new Uri(dir.TrimEnd('\\') + "\\");
                foreach (var fam in Media.Fonts.GetFontFamilies(uri))
                {
                    var key = fam.Source.ToLowerInvariant();
                    if (!_map.ContainsKey(key)) _map[key] = fam;
                }
            }
            catch { }
        }
    }

    /* A tiny child process that speaks one JSON line per request. */
    sealed class Worker
    {
        readonly Process _p;
        readonly string _name;
        readonly object _errorLock = new object();
        readonly StringBuilder _stderr = new StringBuilder();
        public bool Ready;

        public Worker(string name, string exe, string args)
        {
            _name = name;
            var psi = new ProcessStartInfo(exe, args)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            _p = Process.Start(psi);
            _p.ErrorDataReceived += (s, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data))
                {
                    lock (_errorLock)
                    {
                        _stderr.AppendLine(e.Data);
                        if (_stderr.Length > 4096) _stderr.Remove(0, _stderr.Length - 4096);
                    }
                }
            };
            _p.BeginErrorReadLine();
        }

        public string Error
        {
            get { lock (_errorLock) return _stderr.ToString().Trim(); }
        }

        public string Call(string line)
        {
            if (_p == null) return null;
            try
            {
                if (_p.HasExited)
                {
                    _p.WaitForExit(250);
                    if (string.IsNullOrWhiteSpace(Error))
                        RecordError(_name + " process exited with code " + _p.ExitCode + ".");
                    return null;
                }
            }
            catch (Exception e) { RecordError(e.Message); return null; }
            try
            {
                _p.StandardInput.WriteLine(line);
                _p.StandardInput.Flush();
                var answer = _p.StandardOutput.ReadLine();
                if (answer == null)
                {
                    _p.WaitForExit(250);
                    if (string.IsNullOrWhiteSpace(Error))
                        RecordError(_name + " process exited with code " + _p.ExitCode + ".");
                }
                return answer;
            }
            catch (Exception e) { RecordError(e.Message); return null; }
        }

        void RecordError(string message)
        {
            lock (_errorLock)
            {
                _stderr.AppendLine(message);
                if (_stderr.Length > 4096) _stderr.Remove(0, _stderr.Length - 4096);
            }
        }

        public void Kill()
        {
            try { if (_p != null && !_p.HasExited) _p.Kill(); } catch { }
        }

        public string Name { get { return _name; } }
    }

    sealed class OverlayWindow : Window
    {
        public readonly Layer View;
        IntPtr _hwnd;
        bool _shown;

        public OverlayWindow()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Media.Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            ShowActivated = false;
            Focusable = false;
            IsHitTestVisible = false;
            Width = 400; Height = 200; Left = -20000; Top = -20000;
            Title = "Veyra translate";
            View = new Layer { IsHitTestVisible = false };
            Content = View;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _hwnd = new WindowInteropHelper(this).Handle;
            int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
            Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE,
                ex | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            var src = HwndSource.FromHwnd(_hwnd);
            if (src != null) src.AddHook(WndProc);
        }

        IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Native.WM_MOUSEACTIVATE) { handled = true; return new IntPtr(Native.MA_NOACTIVATE); }
            return IntPtr.Zero;
        }

        public void HideLayer()
        {
            if (_shown) { try { Hide(); } catch { } _shown = false; }
        }

        public void ShowOver(IntPtr target)
        {
            var r = Native.Bounds(target);
            ShowAt(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        }

        public void ShowAt(int left, int top, int w, int h)
        {
            if (w < 50 || h < 50) { HideLayer(); return; }
            if (!_shown) { try { Show(); } catch { } _shown = true; }
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, left, top, w, h,
                Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
        }
    }

    sealed class Engine
    {
        const string ModelDownloadUrl =
            "https://github.com/sen-386/NEW/releases/download/v2.1.9-translation-r2/opus-mt-en-ar-int8-v1.zip";
        const string ModelArchiveSha256 = "f9856c9e98b980ed603cf5cdbb4c0db75e44be6a6f62b091cd42097da3e11e1b";
        const string ModelWeightsSha256 = "990411b123076f5706de0b55a5ba1609322a18306c0e525043a86ab87634ae36";
        const long ModelArchiveSize = 67282620L;
        const long ModelWeightsSize = 78424155L;
        const string ModelFolderName = "opus-mt-en-ar-int8-v1";

        public readonly object Sync = new object();
        public RenderState State = new RenderState();
        public volatile bool Running = true, Show = true, Menus = true;
        public double Size = 1.0, Opacity = 0.5;
        public string Color = "#FFFFFF";
        public string Game = "GTA VI";
        public volatile int Beams = 4;   // 1 = fast/greedy, 4-5 = weigh several readings (better meaning)
        public int Frames, Items;
        public string CaptionEn = "", CaptionAr = "";
        public volatile bool OcrReady, MtReady, ModelAvailable, ModelDownloading, ModelLoading;
        public string Note = "";

        volatile Worker _ocr, _mt;
        readonly Dictionary<string, string> _cache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, double> _stable = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        readonly object _modelDownloadLock = new object();
        readonly string _frame;
        readonly string _dir;
        readonly string _python;
        readonly string _translatorScript;
        readonly string _modelDirectory;
        long _modelDownloadedBytes;
        long _modelTotalBytes = ModelArchiveSize;
        OverlayWindow _win;
        Dispatcher _dispatcher;
        IntPtr _target;
        long _lastTarget;

        public Engine(OverlayWindow win)
        {
            _win = win;
            _dir = AppDomain.CurrentDomain.BaseDirectory;
            _frame = Path.Combine(Path.GetTempPath(), "veyra-translate-" + Process.GetCurrentProcess().Id + ".jpg");
            _python = Path.Combine(_dir, "python", "python.exe");
            _translatorScript = Path.Combine(_dir, "quick.py");
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            _modelDirectory = Path.Combine(appData, "Veyra", "Translation", ModelFolderName);
            StartWorkers();
        }

        public void ReportFatal(string message)
        {
            Note = message;
            if (_dispatcher == null) return;
            try
            {
                _dispatcher.BeginInvoke(new Action(() =>
                    MessageBox.Show(message, "Veyra — ترجمة", MessageBoxButton.OK, MessageBoxImage.Error)));
            }
            catch (Exception e) { Note = message + " | " + e.Message; }
        }

        void StartWorkers()
        {
            string bundledModel = Path.Combine(_dir, "model");
            string ps = Path.Combine(_dir, "ocr.ps1");
            if (HasModel(bundledModel))
            {
                ModelAvailable = true;
                StartTranslator(bundledModel);
            }
            else if (HasModel(_modelDirectory))
            {
                ModelAvailable = true;
                StartTranslator(_modelDirectory);
            }
            else
                AddNote("نموذج الترجمة الخفيف غير محمّل. حمّله من لوحة الترجمة (حوالي 64 MiB).");

            if (File.Exists(ps))
            {
                try
                {
                    _ocr = new Worker("ocr", "powershell.exe",
                        "-NoProfile -ExecutionPolicy Bypass -File \"" + ps + "\"");
                    var first = _ocr.Call("");
                    OcrReady = first != null && first.Contains("\"ready\"");
                    if (!OcrReady) AddNote(WorkerDiagnostic(_ocr, first, "قارئ النص OCR"));
                }
                catch (Exception e) { AddNote("تعذر تشغيل قارئ النص OCR: " + e.Message); }
            }
            else AddNote("ملف قارئ النص غير موجود: translate\\ocr.ps1.");
        }

        static bool HasModel(string directory)
        {
            return !string.IsNullOrEmpty(directory)
                && File.Exists(Path.Combine(directory, "config.json"))
                && File.Exists(Path.Combine(directory, "model.bin"))
                && File.Exists(Path.Combine(directory, "source.spm"))
                && File.Exists(Path.Combine(directory, "target.spm"));
        }

        void StartTranslator(string modelDirectory)
        {
            if (MtReady) return;
            if (!File.Exists(_python) || !File.Exists(_translatorScript))
            {
                AddNote("ملفات تشغيل الترجمة غير موجودة داخل مجلد translate.");
                return;
            }

            ModelLoading = true;
            try
            {
                var worker = new Worker("mt", _python,
                    "-I -u \"" + _translatorScript + "\" \"" + modelDirectory + "\"");
                _mt = worker;
                var ready = worker.Call("");
                MtReady = ready != null && ready.Contains("\"ready\"");
                if (!MtReady)
                {
                    worker.Kill();
                    AddNote(WorkerDiagnostic(worker, ready, "محرك الترجمة"));
                }
                else if (OcrReady)
                    Note = "";
            }
            catch (Exception e)
            {
                AddNote("تعذر تشغيل محرك الترجمة: " + e.Message);
            }
            finally { ModelLoading = false; }
        }

        public void DownloadModel()
        {
            lock (_modelDownloadLock)
            {
                if (ModelAvailable || ModelDownloading || ModelLoading) return;
                if (!File.Exists(_python) || !File.Exists(_translatorScript))
                {
                    Note = "ملفات تشغيل الترجمة غير موجودة داخل مجلد translate.";
                    return;
                }
                ModelDownloading = true;
                Interlocked.Exchange(ref _modelDownloadedBytes, 0);
                Interlocked.Exchange(ref _modelTotalBytes, ModelArchiveSize);
                Note = "";
            }

            Task.Run((Action)DownloadAndStartModel);
        }

        void DownloadAndStartModel()
        {
            string root = Path.GetDirectoryName(_modelDirectory);
            string archivePath = Path.Combine(root, ModelFolderName + ".zip.part");
            string staging = _modelDirectory + ".installing";
            try
            {
                Directory.CreateDirectory(root);
                if (File.Exists(archivePath)) File.Delete(archivePath);

                using (var client = new WebClient())
                {
                    client.Headers[HttpRequestHeader.UserAgent] = "Veyra-Translation/1.0";
                    client.DownloadProgressChanged += (sender, args) =>
                    {
                        Interlocked.Exchange(ref _modelDownloadedBytes, args.BytesReceived);
                        if (args.TotalBytesToReceive > 0)
                            Interlocked.Exchange(ref _modelTotalBytes, args.TotalBytesToReceive);
                    };
                    client.DownloadFileTaskAsync(new Uri(ModelDownloadUrl), archivePath)
                        .GetAwaiter().GetResult();
                }

                Interlocked.Exchange(ref _modelDownloadedBytes, new FileInfo(archivePath).Length);
                Interlocked.Exchange(ref _modelTotalBytes, ModelArchiveSize);
                string archiveHash = Sha256(archivePath);
                if (!string.Equals(archiveHash, ModelArchiveSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("لم تتطابق بصمة ملف النموذج؛ أُوقف التثبيت لحماية الملفات.");
                if (new FileInfo(archivePath).Length != ModelArchiveSize)
                    throw new InvalidDataException("حجم حزمة النموذج غير متوقع.");

                InstallModelArchive(archivePath, staging, root);
                if (File.Exists(archivePath)) File.Delete(archivePath);
                ModelAvailable = true;
                ModelLoading = true;
                Note = "اكتمل التنزيل؛ جارٍ تشغيل نموذج الترجمة محلياً…";
                StartTranslator(_modelDirectory);
                if (!MtReady && string.IsNullOrWhiteSpace(Note))
                    Note = "تم تثبيت النموذج لكن تعذر تشغيله. " + WorkerDiagnostic(_mt, null, "محرك الترجمة");
            }
            catch (Exception e)
            {
                Note = "تعذر تنزيل أو تثبيت نموذج الترجمة: " + e.Message;
                try
                {
                    if (File.Exists(archivePath)) File.Delete(archivePath);
                    if (Directory.Exists(staging)) Directory.Delete(staging, true);
                }
                catch (Exception cleanupError)
                {
                    Note += " تعذر تنظيف الملفات المؤقتة: " + cleanupError.Message;
                }
                ModelAvailable = HasModel(_modelDirectory);
            }
            finally
            {
                ModelDownloading = false;
                ModelLoading = false;
            }
        }

        void InstallModelArchive(string archivePath, string staging, string root)
        {
            var modelFiles = new HashSet<string>(StringComparer.Ordinal)
            {
                "config.json", "model.bin", "shared_vocabulary.json", "source.spm", "target.spm"
            };
            var metadataFiles = new HashSet<string>(StringComparer.Ordinal)
            {
                "LICENSE.txt", "MODEL-CARD.md"
            };
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            Directory.CreateDirectory(staging);

            using (var stream = File.OpenRead(archivePath))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                var found = new HashSet<string>(StringComparer.Ordinal);
                foreach (var entry in archive.Entries)
                {
                    string name = entry.FullName;
                    if (!modelFiles.Contains(name) && !metadataFiles.Contains(name))
                        throw new InvalidDataException("تحتوي حزمة النموذج على ملف غير متوقع.");
                    if (!found.Add(name)) throw new InvalidDataException("يوجد ملف مكرر في حزمة النموذج.");

                    string destination = modelFiles.Contains(name)
                        ? Path.Combine(staging, name)
                        : Path.Combine(root, name);
                    using (var input = entry.Open())
                    using (var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None))
                        input.CopyTo(output);
                }

                foreach (string name in modelFiles)
                    if (!found.Contains(name))
                        throw new InvalidDataException("حزمة النموذج ناقصة: " + name);
                foreach (string name in metadataFiles)
                    if (!found.Contains(name))
                        throw new InvalidDataException("حزمة النموذج ناقصة ملف الترخيص أو بطاقة النموذج.");
            }

            string weights = Path.Combine(staging, "model.bin");
            if (new FileInfo(weights).Length != ModelWeightsSize
                || !string.Equals(Sha256(weights), ModelWeightsSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("لم تتطابق بصمة أوزان النموذج.");

            if (Directory.Exists(_modelDirectory)) Directory.Delete(_modelDirectory, true);
            Directory.Move(staging, _modelDirectory);
        }

        static string Sha256(string path)
        {
            using (var algorithm = SHA256.Create())
            using (var stream = File.OpenRead(path))
            {
                var hash = algorithm.ComputeHash(stream);
                var result = new StringBuilder(hash.Length * 2);
                foreach (byte value in hash) result.Append(value.ToString("x2", CultureInfo.InvariantCulture));
                return result.ToString();
            }
        }

        void AddNote(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            Note = string.IsNullOrWhiteSpace(Note) ? message : Note + " | " + message;
        }

        static string WorkerDiagnostic(Worker worker, string response, string name)
        {
            if (!string.IsNullOrWhiteSpace(response))
            {
                try
                {
                    var doc = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(response);
                    object error, blocked, code;
                    if (doc != null && doc.TryGetValue("error", out error) && error != null)
                        return name + ": " + Convert.ToString(error, CultureInfo.InvariantCulture);
                    if (doc != null && doc.TryGetValue("blocked", out blocked) && blocked != null)
                    {
                        doc.TryGetValue("winerror", out code);
                        return name + ": تعذر تحميل الملف " +
                            Convert.ToString(blocked, CultureInfo.InvariantCulture) +
                            (code == null ? "." : " (Windows " + Convert.ToString(code, CultureInfo.InvariantCulture) + ").");
                    }
                }
                catch (Exception) { }
            }

            var detail = worker == null ? "" : worker.Error;
            if (!string.IsNullOrWhiteSpace(detail))
            {
                var lines = detail.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                detail = lines.Length == 0 ? detail : lines[lines.Length - 1].Trim();
                if (detail.Length > 500) detail = detail.Substring(0, 500);
                return name + ": " + detail;
            }
            return name + " لم يرسل استجابة الجاهزية. تحقق من ملفات التشغيل المطلوبة.";
        }

        public void Start(Dispatcher d)
        {
            _dispatcher = d;
            var t = new Thread(Loop) { IsBackground = true, Name = "translate" };
            t.Start();
        }

        IntPtr FindVeyra()
        {
            foreach (var p in Process.GetProcessesByName("veyra_qml_ui"))
            {
                var h = p.MainWindowHandle;
                try { p.Dispose(); } catch { }
                if (h != IntPtr.Zero && Native.IsWindowVisible(h)) return h;
            }
            return IntPtr.Zero;
        }

        void Loop()
        {
            while (Running)
            {
                try { Tick(); }
                catch (Exception e) { Note = "تعذر التقاط النص أو ترجمته: " + e.Message; }
                Thread.Sleep(260);
            }
            try { if (_ocr != null) _ocr.Call("quit"); } catch { }
            try { if (_ocr != null) _ocr.Kill(); } catch { }
            try { if (_mt != null) _mt.Kill(); } catch { }
            try { File.Delete(_frame); } catch { }
        }

        void Tick()
        {
            if (!Show) { Dispatch(new RenderState { Show = false, Menus = Menus, Size = Size, Opacity = Opacity, Color = Color }); DispatcherHide(); return; }
            if ((DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond) - _lastTarget > 1500 || _target == IntPtr.Zero)
            {
                _target = FindVeyra();
                _lastTarget = DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond;
            }
            if (_target == IntPtr.Zero) { DispatcherHide(); return; }

            var r = Native.Bounds(_target);
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            if (w < 100 || h < 100) { DispatcherHide(); return; }

            // Capture the picture Veyra is showing (this PC's screen, nothing else).
            Drawing.Bitmap bmp = null;
            try
            {
                bmp = new Drawing.Bitmap(w, h, Drawing.Imaging.PixelFormat.Format24bppRgb);
                using (var g = Drawing.Graphics.FromImage(bmp))
                    g.CopyFromScreen(r.Left, r.Top, 0, 0, new Drawing.Size(w, h), Drawing.CopyPixelOperation.SourceCopy);
            }
            catch (Exception e)
            {
                Note = "تعذر التقاط صورة نافذة فيورا: " + e.Message;
                DispatcherHide();
                return;
            }

            // OCR works best a little smaller; rectangles are mapped back.
            int ow = w, oh = h;
            Drawing.Bitmap small = bmp;
            double scale = 1.0;
            if (w > 1600)
            {
                scale = 1600.0 / w;
                small = new Drawing.Bitmap(1600, (int)(h * scale), Drawing.Imaging.PixelFormat.Format24bppRgb);
                using (var g = Drawing.Graphics.FromImage(small))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                    g.DrawImage(bmp, 0, 0, small.Width, small.Height);
                }
            }
            try { small.Save(_frame, Drawing.Imaging.ImageFormat.Jpeg); }
            catch (Exception e) { Note = "تعذر حفظ صورة OCR المؤقتة: " + e.Message; }
            if (small != bmp) small.Dispose();
            Frames++;

            string answer = _ocr != null ? _ocr.Call(_frame) : null;
            List<Item> items = new List<Item>();
            if (!string.IsNullOrEmpty(answer) && answer.IndexOf("\"lines\"", StringComparison.Ordinal) > 0)
            {
                try
                {
                    var doc = _json.Deserialize<Dictionary<string, object>>(answer);
                    object linesObj;
                    if (doc.TryGetValue("lines", out linesObj) && linesObj is System.Collections.IEnumerable)
                    {
                        foreach (var o in (System.Collections.IEnumerable)linesObj)
                        {
                            var d = o as IDictionary<string, object>;
                            if (d == null) continue;
                            string t = S(d, "t");
                            if (string.IsNullOrWhiteSpace(t)) continue;
                            double x = N(d, "x") / scale, y = N(d, "y") / scale;
                            double ww = N(d, "w") / scale, hh = N(d, "h") / scale;
                            if (ww < 8 || hh < 6) continue;
                            if (!Worth(t)) continue;
                            var it = new Item { X = x / w, Y = y / h, W = ww / w, H = hh / h, En = t.Trim() };
                            it.Bg = Sample(bmp, x, y, ww, hh);
                            items.Add(it);
                        }
                    }
                }
                catch (Exception e) { Note = "تعذر قراءة نتيجة OCR: " + e.Message; }
            }
            else if (!string.IsNullOrWhiteSpace(answer) && answer.IndexOf("\"error\"", StringComparison.Ordinal) >= 0)
                Note = WorkerDiagnostic(_ocr, answer, "قارئ النص OCR");
            else if (!string.IsNullOrWhiteSpace(_ocr == null ? "" : _ocr.Error))
                Note = WorkerDiagnostic(_ocr, answer, "قارئ النص OCR");

            // The spoken line lives at the bottom of the picture; everything else is a menu.
            Item caption = null;
            double best = 0;
            foreach (var it in items)
            {
                if (it.Y + it.H < 0.72) continue;
                if (it.W < 0.10) continue;
                if (it.W > best) { best = it.W; caption = it; }
            }
            foreach (var it in items) if (it == caption) it.Caption = true;

            // Menus: only text that sat still for two frames, so HUD numbers never flicker in.
            var keep = new List<Item>();
            var alive = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var it in items)
            {
                if (it.Caption) continue;
                alive.Add(it.En);
                double n;
                _stable.TryGetValue(it.En, out n);
                _stable[it.En] = Math.Min(3, n + 1);
                if (n + 1 >= 2) keep.Add(it);
            }
            foreach (var k in new List<string>(_stable.Keys)) if (!alive.Contains(k)) _stable[k] = Math.Max(0, _stable[k] - 1);
            if (caption != null) keep.Add(caption);

            Translate(keep);

            var st = new RenderState
            {
                Size = Size, Opacity = Opacity, Color = Color, Show = Show, Menus = Menus, Seen = Frames
            };
            foreach (var it in keep) st.Items.Add(it);
            if (caption != null) { st.CaptionAr = caption.Ar ?? ""; CaptionEn = caption.En; CaptionAr = caption.Ar ?? ""; }
            else { CaptionEn = ""; CaptionAr = ""; }
            st.CaptionAr = CaptionAr;
            Items = st.Items.Count;
            Dispatch(st);
            bmp.Dispose();
        }

        void Translate(List<Item> items)
        {
            if (_mt == null || !MtReady) return;
            int id = 0;
            foreach (var it in items)
            {
                string key = Beams + "|" + it.En;
                string ar;
                if (_cache.TryGetValue(key, out ar)) { it.Ar = ar; continue; }
                if (it.En.Length < 3 || it.En.Length > 220) continue;
                id++;
                string req = "{\"id\":" + id + ",\"text\":" + Json(it.En) + ",\"beams\":" + Beams + "}";
                var answer = _mt.Call(req);
                if (string.IsNullOrEmpty(answer))
                {
                    Note = WorkerDiagnostic(_mt, answer, "محرك الترجمة");
                    continue;
                }
                try
                {
                    var d = _json.Deserialize<Dictionary<string, object>>(answer);
                    object v;
                    if (d != null && d.TryGetValue("ar", out v) && v != null)
                    {
                        var text = Convert.ToString(v, CultureInfo.InvariantCulture);
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            it.Ar = text;
                            Note = "";
                            if (_cache.Count < 4000) _cache[key] = text;
                        }
                    }
                    else
                        Note = WorkerDiagnostic(_mt, answer, "فشل ترجمة النص");
                }
                catch (Exception e) { Note = "تعذر قراءة نتيجة الترجمة: " + e.Message; }
            }
        }

        static bool Worth(string t)
        {
            int letters = 0;
            foreach (var c in t) if (char.IsLetter(c)) letters++;
            if (letters < 2) return false;
            if (letters * 2 < t.Length) return false;
            // Pure numbers, timers and counters are HUD, not language.
            bool anySpace = t.IndexOf(' ') >= 0;
            if (!anySpace && t.Length <= 4) return false;
            return true;
        }

        static Drawing.Color Sample(Drawing.Bitmap bmp, double x, double y, double w, double h)
        {
            try
            {
                int x0 = Math.Max(0, (int)x), y0 = Math.Max(0, (int)y);
                int x1 = Math.Min(bmp.Width - 1, (int)(x + w)), y1 = Math.Min(bmp.Height - 1, (int)(y + h));
                long r = 0, g = 0, b = 0, n = 0;
                for (int yy = y0; yy <= y1; yy += 2)
                    for (int xx = x0; xx <= x1; xx += 2)
                    {
                        var c = bmp.GetPixel(xx, yy);
                        r += c.R; g += c.G; b += c.B; n++;
                    }
                if (n == 0) return Drawing.Color.FromArgb(0, 0, 0);
                return Drawing.Color.FromArgb((int)(r / n), (int)(g / n), (int)(b / n));
            }
            catch { return Drawing.Color.FromArgb(0, 0, 0); }
        }

        static double N(IDictionary<string, object> d, string k)
        {
            object v;
            if (d.TryGetValue(k, out v) && v != null)
            {
                try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { }
            }
            return 0;
        }

        static string S(IDictionary<string, object> d, string k)
        {
            object v;
            if (d.TryGetValue(k, out v) && v != null) return Convert.ToString(v, CultureInfo.InvariantCulture);
            return null;
        }

        static string Json(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (var c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\n' || c == '\r') sb.Append(' ');
                else if (c < 32) sb.Append(' ');
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }

        void Dispatch(RenderState st)
        {
            try
            {
                _dispatcher.BeginInvoke(new Action(() =>
                {
                    _win.View.State = st;
                    _win.View.InvalidateVisual();
                    if (st.Show && (st.Items.Count > 0 || !string.IsNullOrWhiteSpace(st.CaptionAr))) _win.ShowOver(_target);
                    else _win.HideLayer();
                }));
            }
            catch { }
        }

        void DispatcherHide()
        {
            try { _dispatcher.BeginInvoke(new Action(() => _win.HideLayer())); } catch { }
        }

        public string StateJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\"up\":true,\"run\":").Append(Running ? "true" : "false");
            sb.Append(",\"show\":").Append(Show ? "true" : "false");
            sb.Append(",\"menus\":").Append(Menus ? "true" : "false");
            sb.Append(",\"size\":").Append(Size.ToString("0.##", CultureInfo.InvariantCulture));
            sb.Append(",\"opacity\":").Append(Opacity.ToString("0.##", CultureInfo.InvariantCulture));
            sb.Append(",\"color\":\"").Append(Color).Append('"');
            sb.Append(",\"game\":").Append(Json(Game));
            sb.Append(",\"beams\":").Append(Beams);
            sb.Append(",\"a\":").Append(Json(CaptionAr ?? ""));
            sb.Append(",\"e\":").Append(Json(CaptionEn ?? ""));
            sb.Append(",\"items\":").Append(Items);
            sb.Append(",\"frames\":").Append(Frames);
            sb.Append(",\"ocr\":").Append(OcrReady ? "true" : "false");
            sb.Append(",\"mt\":").Append(MtReady ? "true" : "false");
            sb.Append(",\"modelAvailable\":").Append(ModelAvailable ? "true" : "false");
            sb.Append(",\"modelDownloading\":").Append(ModelDownloading ? "true" : "false");
            sb.Append(",\"modelLoading\":").Append(ModelLoading ? "true" : "false");
            sb.Append(",\"modelBytes\":").Append(Interlocked.Read(ref _modelDownloadedBytes));
            sb.Append(",\"modelTotalBytes\":").Append(Interlocked.Read(ref _modelTotalBytes));
            sb.Append(",\"note\":").Append(Json(Note ?? ""));
            sb.Append('}');
            return sb.ToString();
        }
    }

    static class Program
    {
        static Engine _engine;
        static string _singleName = "VeyraTranslate_Local";
        static bool _demo;

        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length >= 2 && args[0] == "--image") { SelfTest.Image(args[1]); return; }
            _demo = Array.IndexOf(args, "--demo") >= 0;

            bool created;
            using (var mutex = new Mutex(true, _singleName, out created))
            {
                if (!created) return;   // already running from Veyra's panel
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Startup += (s, e) =>
                {
                    var win = new OverlayWindow();
                    app.MainWindow = win;
                    win.Show();
                    win.Hide();
                    if (_demo) { SelfTest.Demo(win); return; }
                    _engine = new Engine(win);
                    _engine.Start(app.Dispatcher);
                    Bridge.Start(_engine);
                };
                app.Run();
            }
        }
    }

    /* Diagnostics from the command line: --image <png|jpg> reads a picture and
       prints what it recognised and translated; --demo paints sample boxes. */
    static class SelfTest
    {
        public static void Image(string path)
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            var ocr = new Worker("ocr", "powershell.exe",
                "-NoProfile -ExecutionPolicy Bypass -File \"" + Path.Combine(dir, "ocr.ps1") + "\"");
            var mt = new Worker("mt", Path.Combine(dir, "python", "python.exe"),
                "-I -u \"" + Path.Combine(dir, "quick.py") + "\" \"" + Path.Combine(dir, "model") + "\"");
            Console.WriteLine(ocr.Call("") ?? "ocr: no answer");
            Console.WriteLine(mt.Call("") ?? "mt: no answer");
            var answer = ocr.Call(path);
            Console.WriteLine(answer ?? "ocr: no answer");
            if (answer != null)
            {
                var json = new JavaScriptSerializer();
                var doc = json.Deserialize<Dictionary<string, object>>(answer);
                object linesObj;
                if (doc.TryGetValue("lines", out linesObj) && linesObj is System.Collections.IEnumerable)
                {
                    int id = 0;
                    foreach (var o in (System.Collections.IEnumerable)linesObj)
                    {
                        var d = o as IDictionary<string, object>;
                        if (d == null) continue;
                        object tv;
                        if (!d.TryGetValue("t", out tv) || tv == null) continue;
                        string t = Convert.ToString(tv, CultureInfo.InvariantCulture);
                        var req = "{\"id\":" + (++id) + ",\"text\":" + Json(t) + "}";
                        var res = mt.Call(req);
                        Console.WriteLine("EN: " + t);
                        Console.WriteLine("AR: " + (res ?? ""));
                    }
                }
            }
            ocr.Call("quit");
            ocr.Kill();
            mt.Kill();
        }

        public static void Demo(OverlayWindow win)
        {
            var st = new RenderState { Show = true, Menus = true, Size = 1, Opacity = 0.5, Color = "#FFFFFF" };
            st.Items.Add(new Item
            {
                X = 0.36, Y = 0.22, W = 0.28, H = 0.05,
                Bg = Drawing.Color.FromArgb(45, 46, 71), Ar = "الإعدادات"
            });
            st.Items.Add(new Item
            {
                X = 0.38, Y = 0.30, W = 0.24, H = 0.045,
                Bg = Drawing.Color.FromArgb(27, 26, 45), Ar = "الصوت"
            });
            st.Items.Add(new Item
            {
                X = 0.38, Y = 0.37, W = 0.24, H = 0.045,
                Bg = Drawing.Color.FromArgb(27, 26, 45), Ar = "العرض"
            });
            st.CaptionAr = "هذه ترجمة فيورا نفسها، بلا أي برنامج آخر";
            win.View.State = st;
            win.View.InvalidateVisual();
            win.ShowAt(0, 0, 1280, 720);
        }

        static string Json(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (var c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\n' || c == '\r') sb.Append(' ');
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }
    }

    static class Bridge
    {
        public static void Start(Engine engine)
        {
            var t = new Thread(() =>
            {
                var listener = new HttpListener();
                try
                {
                    listener.Prefixes.Add("http://127.0.0.1:9232/");
                    listener.Start();
                }
                catch (Exception e)
                {
                    engine.ReportFatal("تعذر بدء خدمة الترجمة المحلية على 127.0.0.1:9232: " + e.Message);
                    return;
                }

                while (true)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); } catch { return; }
                    try
                    {
                        var path = (ctx.Request.Url.AbsolutePath ?? "/").ToLowerInvariant();
                        if (path == "/state")
                        {
                            var bytes = Encoding.UTF8.GetBytes(engine.StateJson());
                            ctx.Response.ContentType = "application/json; charset=utf-8";
                            ctx.Response.Headers["Access-Control-Allow-Origin"] = "*";
                            ctx.Response.Headers["Cache-Control"] = "no-store";
                            ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                        }
                        else if (path == "/cmd")
                        {
                            string body;
                            using (var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8)) body = sr.ReadToEnd();
                            Apply(engine, (body ?? "").Trim());
                            var ok = Encoding.UTF8.GetBytes("ok");
                            ctx.Response.ContentType = "text/plain; charset=utf-8";
                            ctx.Response.Headers["Access-Control-Allow-Origin"] = "*";
                            ctx.Response.OutputStream.Write(ok, 0, ok.Length);
                        }
                        else
                        {
                            ctx.Response.StatusCode = 404;
                        }
                    }
                    catch { }
                    finally { try { ctx.Response.Close(); } catch { } }
                }
            }) { IsBackground = true, Name = "bridge" };
            t.Start();
        }

        static double D(string s, double fallback)
        {
            double v;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : fallback;
        }

        static void Apply(Engine e, string body)
        {
            if (body.Length == 0) return;
            if (body[0] == '{')
            {
                try
                {
                    var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(body);
                    object v;
                    if (d.TryGetValue("size", out v) && v != null)
                        e.Size = Math.Max(0.4, Math.Min(3, Convert.ToDouble(v, CultureInfo.InvariantCulture)));
                    if (d.TryGetValue("opacity", out v) && v != null)
                        e.Opacity = Math.Max(0, Math.Min(1, Convert.ToDouble(v, CultureInfo.InvariantCulture)));
                    if (d.TryGetValue("color", out v) && v != null)
                        e.Color = Convert.ToString(v, CultureInfo.InvariantCulture);
                    if (d.TryGetValue("show", out v) && v != null)
                        e.Show = Convert.ToBoolean(v, CultureInfo.InvariantCulture);
                    if (d.TryGetValue("menus", out v) && v != null)
                        e.Menus = Convert.ToBoolean(v, CultureInfo.InvariantCulture);
                    if (d.TryGetValue("game", out v) && v != null)
                        e.Game = Convert.ToString(v, CultureInfo.InvariantCulture);
                    if (d.TryGetValue("beams", out v) && v != null)
                        e.Beams = Math.Max(1, Math.Min(5, Convert.ToInt32(v, CultureInfo.InvariantCulture)));
                    if (d.TryGetValue("downloadModel", out v) && v != null
                        && Convert.ToBoolean(v, CultureInfo.InvariantCulture))
                        e.DownloadModel();
                }
                catch { }
                return;
            }
            if (body == "stop") e.Show = false;
            else if (body == "start") e.Show = true;
            else if (body == "show") e.Show = !e.Show;
            else if (body == "menus") e.Menus = !e.Menus;
            else if (body == "size") e.Size = e.Size >= 2 ? 0.6 : e.Size + 0.2;
            else if (body == "quit") { try { Process.GetCurrentProcess().Kill(); } catch { } }
        }
    }
}
