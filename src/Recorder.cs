// core.txt. Recorder.cs — короткие сцены окна в кадры PNG для GIF в README (ключ --record папка [--scene имя]).
// Данные только выдуманные, как у --demo: те же состояния приложений, что в снимках; каталог — встроенный в exe, а не
// сохранённый из сети, чтобы запись не зависела от того, что лежит у человека. Окно на экран не выходит: всё стоит в
// одном окне далеко за краем экрана, которое не берёт фокус и не попадает в Alt+Tab и на панель задач. Движение
// настоящее: идут те же анимации карточек, страниц и разделов, что на экране, а курсор выдуманный. Кнопки карточек
// только подсвечиваются и нажимаются (их действия — установка и сеть — не вызываются), состояние меняется по сцене;
// разделы слева переключаются тем же путём, что щелчком. Кадр снимается RenderTargetBitmap 25 раз в секунду по часам:
// если снимок кадра не успел, следующий номер повторяет его. Хаб, сеть, реестр, Windhawk и диск (кроме папки с
// кадрами) не трогаются.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace DevTxt.Core
{
    // Сцена: что в кадре, его размер, сколько длится и что происходит в момент t (мс от начала)
    class RecScene
    {
        public Grid Root;
        public double W, H, Scale = 1;
        public int Ms;
        public Action<long> Step;
        public readonly RecPointer Pointer = new RecPointer();
        readonly List<KeyValuePair<long, Action>> events = new List<KeyValuePair<long, Action>>();
        int fired;

        // То, что подсвечивается под выдуманным курсором (кнопки, разделы слева), и что под ним сейчас
        public readonly List<FrameworkElement> Hot = new List<FrameworkElement>();
        FrameworkElement hovered;

        // Разовое событие: нажатие, смена состояния. События идут по времени, каждое — один раз.
        public void At(long ms, Action a)
        {
            int i = events.Count;
            while (i > 0 && events[i - 1].Key > ms) i--;
            events.Insert(i, new KeyValuePair<long, Action>(ms, a));
        }

        public void Run(long t)
        {
            while (fired < events.Count && events[fired].Key <= t) events[fired++].Value();
            if (Step != null) Step(t);
        }

        // Курсор — поверх всего кадра
        public void AddPointer()
        {
            Panel.SetZIndex(Pointer.Root, 1000);
            Root.Children.Add(Pointer.Root);
        }

        // Середина элемента в кадре
        public Point Centre(FrameworkElement e)
        {
            if (e == null || !e.IsVisible) return new Point(W / 2, H / 2);
            return e.TranslatePoint(new Point(e.ActualWidth / 2, e.ActualHeight / 2), Root);
        }

        // Курсор пришёл в точку: элемент под ним получает MouseEnter, прежний — MouseLeave, как от настоящей мыши
        public void MoveTo(Point p)
        {
            Pointer.Move(p);
            FrameworkElement now = null;
            foreach (FrameworkElement e in Hot)
            {
                if (!e.IsVisible || !e.IsHitTestVisible) continue;
                Point o = e.TranslatePoint(new Point(0, 0), Root);
                if (new Rect(o, new Size(e.ActualWidth, e.ActualHeight)).Contains(p)) now = e;
            }
            if (now == hovered) return;
            if (hovered != null) Raise(hovered, Mouse.MouseLeaveEvent);
            hovered = now;
            if (hovered != null) Raise(hovered, Mouse.MouseEnterEvent);
        }

        // Забыть, что под курсором (элемент сменил вид сам — например, кнопка стала «Обновление…»)
        public void Unhover() { hovered = null; }

        public static void Raise(UIElement e, RoutedEvent ev)
        {
            if (ev == Mouse.MouseEnterEvent || ev == Mouse.MouseLeaveEvent) e.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = ev });
            else e.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = ev });
        }
    }

    // Нарисованный курсор: обычная стрелка Windows, при нажатии чуть сжимается (как в dock.txt)
    class RecPointer
    {
        public readonly Canvas Root = new Canvas { IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Width = 0, Height = 0 };
        readonly TranslateTransform at = new TranslateTransform();
        readonly ScaleTransform press = new ScaleTransform(1, 1);

        public RecPointer()
        {
            var arrow = new Path
            {
                Data = Geometry.Parse("M0,0 L0,17 L4.1,13.1 L7,19.6 L9.8,18.4 L6.9,12 L12.4,12 Z"), Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 1.1,
                StrokeLineJoin = PenLineJoin.Round, RenderTransform = press,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 1.5, Direction = 270, Opacity = 0.45, Color = Colors.Black }
            };
            Root.Children.Add(arrow);
            Root.RenderTransform = at;
        }

        public void Move(Point p) { at.X = p.X; at.Y = p.Y; }
        public void Press(bool down) { press.ScaleX = press.ScaleY = down ? 0.86 : 1; }
        public bool Visible { set { Root.Visibility = value ? Visibility.Visible : Visibility.Hidden; } }
    }

    // Общий вид выдуманного во всей семье dev.txt — обои под снимками и записью те же, что в dock.txt
    // (src/Recorder.cs там): гифки всех приложений в одном стиле
    static class DemoLook
    {
        // Выдуманные обои: тёмная основа, по ней сине-фиолетовый градиент и розоватое свечение снизу справа
        public static Grid Wallpaper()
        {
            var g = new Grid { Background = new SolidColorBrush(Tokens.Dark.Surface), IsHitTestVisible = false };
            g.Children.Add(new Border { Background = new LinearGradientBrush(Ui.Alpha(Tokens.Palette.Blue, 0.62), Ui.Alpha(Tokens.Palette.Purple, 0.62), 20) });
            var glow = new RadialGradientBrush(Ui.Alpha(Tokens.Palette.Pink, 0.38), Ui.Alpha(Tokens.Palette.Pink, 0)) { Center = new Point(0.82, 1.05), GradientOrigin = new Point(0.82, 1.05), RadiusX = 0.55, RadiusY = 0.9 };
            g.Children.Add(new Border { Background = glow });
            return g;
        }
    }

    static class Recorder
    {
        // hero — главная (docs/hero.gif), setup — первый запуск ставит приложения (docs/setup.gif),
        // settings — разделы настроек (docs/settings.gif), menu — меню значка в трее, один кадр (docs/menu.png)
        public static readonly string[] Scenes = { "hero", "setup", "settings", "menu", "shot" };
        public const int FrameMs = 40;   // 25 кадров в секунду

        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int index, int value);

        // Имя сцены из --scene: без него — hero; незнакомое — null
        public static string SceneName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "hero";
            return Array.IndexOf(Scenes, name) >= 0 ? name : null;
        }

        // Плавный разгон и торможение между опорными точками
        public static double Smooth(double u)
        {
            u = Math.Max(0, Math.Min(1, u));
            return u * u * (3 - 2 * u);
        }

        // Записывает сцену в папку: 0001.png, 0002.png… Код выхода 0 — всё записано; 2 — незнакомая сцена; 1 — не вышло.
        public static int Run(string folder, string name)
        {
            string scene = SceneName(name);
            if (scene == null) { Console.Error.WriteLine("no such scene: " + name + " (known: " + string.Join(", ", Scenes) + ")"); return 2; }
            Directory.CreateDirectory(folder);
            // Прежние кадры этой папки (только 0001.png и т. п.) убираются, чтобы короткая запись не смешалась с длинной
            foreach (string f in Directory.GetFiles(folder, "*.png"))
                if (Regex.IsMatch(System.IO.Path.GetFileName(f), @"^\d{4}\.png$")) File.Delete(f);

            // Снимки отдельных состояний (CORE_DEMO_*) запись не берёт: сцена всегда одна и та же
            foreach (System.Collections.DictionaryEntry v in Environment.GetEnvironmentVariables())
            {
                string key = v.Key as string;
                if (key != null && key.StartsWith("CORE_DEMO_", StringComparison.OrdinalIgnoreCase)) Environment.SetEnvironmentVariable(key, null);
            }

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Ui.Styles(app.Resources);
            Program.UiContext();
            State.Frozen = true;   // как демо: в настройки ничего не пишется
            Catalog.Apps = Catalog.Read(Catalog.Embedded());
            var w = new MainWindow(true, 0, null, false);

            RecScene s = w.Record(scene);
            TextElement.SetFontFamily(s.Root, Ui.TextFont);
            TextOptions.SetTextFormattingMode(s.Root, TextFormattingMode.Ideal);
            s.Root.UseLayoutRounding = true;
            s.AddPointer();

            // Окно записи: далеко за краем любого монитора, без фокуса, без Alt+Tab и панели задач
            var host = new Window
            {
                Title = "core.txt — запись", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000, Width = s.W, Height = s.H, Background = Ui.Bg, Content = s.Root,
                FontFamily = Ui.TextFont
            };
            host.SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(host).Handle;
                SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80 | 0x08000000);   // GWL_EXSTYLE: WS_EX_TOOLWINDOW, WS_EX_NOACTIVATE
            };

            int pw = (int)Math.Round(s.W * s.Scale), ph = (int)Math.Round(s.H * s.Scale), total = Math.Max(1, s.Ms / FrameMs), written = 0;
            var rtb = new RenderTargetBitmap(pw, ph, 96 * s.Scale, 96 * s.Scale, PixelFormats.Pbgra32);
            // Сжатие в PNG — в фоне, в несколько потоков: снимок кадра на главном потоке не ждёт диска
            var queue = new BlockingCollection<KeyValuePair<byte[], int[]>>(24);
            var workers = new List<Thread>();
            Exception failure = null;
            for (int i = 0; i < Math.Max(2, Math.Min(4, Environment.ProcessorCount - 1)); i++)
            {
                var th = new Thread(delegate()
                {
                    foreach (var job in queue.GetConsumingEnumerable())
                    {
                        try
                        {
                            BitmapSource bmp = BitmapSource.Create(pw, ph, 96 * s.Scale, 96 * s.Scale, PixelFormats.Pbgra32, null, job.Key, pw * 4);
                            var enc = new PngBitmapEncoder();
                            enc.Frames.Add(BitmapFrame.Create(bmp));
                            byte[] png;
                            using (var ms = new MemoryStream()) { enc.Save(ms); png = ms.ToArray(); }
                            foreach (int n in job.Value) File.WriteAllBytes(System.IO.Path.Combine(folder, n.ToString("0000") + ".png"), png);
                        }
                        catch (Exception e) { failure = e; }
                    }
                });
                th.IsBackground = true;
                th.Start();
                workers.Add(th);
            }

            var clock = Stopwatch.StartNew();
            long start = -1;
            bool done = false;
            EventHandler frame = null;
            Action finish = delegate
            {
                if (done) return;
                done = true;
                CompositionTarget.Rendering -= frame;
                queue.CompleteAdding();
                foreach (Thread th in workers) th.Join();
                if (failure != null) Console.Error.WriteLine(failure);
                try { host.Close(); } catch { }
                app.Shutdown();
            };
            frame = delegate
            {
                if (done) return;
                if (start < 0) start = clock.ElapsedMilliseconds;
                long t = clock.ElapsedMilliseconds - start;
                s.Run(t);
                int due = Math.Min(total, (int)(t / FrameMs) + 1);
                if (due <= written) return;
                s.Root.UpdateLayout();
                rtb.Clear();
                rtb.Render(s.Root);
                var px = new byte[pw * ph * 4];
                rtb.CopyPixels(px, pw * 4, 0);
                var numbers = new int[due - written];
                for (int i = 0; i < numbers.Length; i++) numbers[i] = written + 1 + i;
                written = due;
                queue.Add(new KeyValuePair<byte[], int[]>(px, numbers));
                if (written >= total) finish();
            };
            app.DispatcherUnhandledException += delegate(object o, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
            {
                Console.Error.WriteLine(e.Exception);
                e.Handled = true;
                failure = e.Exception;
                finish();
            };
            host.ContentRendered += delegate { CompositionTarget.Rendering += frame; };
            // Что-то пошло не так и кадры не идут — не висим вечно
            var guard = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(s.Ms + 30000) };
            guard.Tick += delegate { guard.Stop(); Console.Error.WriteLine("recording did not finish in time"); failure = new TimeoutException(); finish(); };
            guard.Start();
            host.Show();
            app.Run();
            return failure == null && written >= total ? 0 : 1;
        }
    }

    // ───────── Сцены окна ─────────
    partial class MainWindow
    {
        const double RecW = 1040, RecH = 660, RecSetupH = 540, RecPad = 28;   // окно в кадре и поле обоев вокруг: GIF шириной 720; у установки внизу пусто — окно ниже

        // Кадр: окно core.txt на выдуманных обоях — со скруглёнными углами, тонкой обводкой и тенью, как окно Windows 11.
        // Mica в кадр не попадает (окна core.txt на экране нет), поэтому фон окна — свой непрозрачный, как у --shot.
        Grid RecordRoot(double winH)
        {
            var body = (FrameworkElement)Content;
            Content = null;
            var root = new Grid { Width = RecW + 2 * RecPad, Height = winH + 2 * RecPad, ClipToBounds = true };
            root.Children.Add(DemoLook.Wallpaper());
            var radius = new CornerRadius(8);
            root.Children.Add(new Border
            {
                Margin = new Thickness(RecPad), CornerRadius = radius, Background = Ui.Bg, IsHitTestVisible = false,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 28, ShadowDepth = 6, Direction = 270, Opacity = 0.5, Color = Colors.Black }
            });
            var window = new Grid { Margin = new Thickness(RecPad), Width = RecW, Height = winH, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            window.Clip = new RectangleGeometry(new Rect(0, 0, RecW, winH), 8, 8);
            window.Children.Add(body);
            root.Children.Add(window);
            root.Children.Add(new Border { Margin = new Thickness(RecPad), CornerRadius = radius, BorderBrush = Ui.Rim, BorderThickness = new Thickness(1), IsHitTestVisible = false });
            return root;
        }

        internal RecScene Record(string scene)
        {
            if (scene == "menu") return RecordMenu();
            // Эталон вида семьи (docs/screenshot.png, на него ссылаются другие репозитории): окно в покое, без курсора, в 1,5 раза крупнее
            if (scene == "shot")
            {
                var still = new RecScene { W = RecW + 2 * RecPad, H = RecH + 2 * RecPad, Scale = 1.5, Ms = 1200 };
                still.Root = RecordRoot(RecH);
                still.Pointer.Root.Visibility = Visibility.Collapsed;
                return still;
            }
            double winH = scene == "setup" ? RecSetupH : RecH;
            var sc = new RecScene { W = RecW + 2 * RecPad, H = winH + 2 * RecPad };
            sc.Root = RecordRoot(winH);
            if (scene == "setup") return RecordSetup(sc);
            if (scene == "settings") return RecordSettings(sc);
            return RecordHero(sc);
        }

        // Путь курсора: в момент times[i] — в точке points[i]() (точки считаются на ходу: к тому времени окно разложено)
        static Point RecTrack(double t, double[] times, Func<Point>[] points)
        {
            if (t <= times[0]) return points[0]();
            for (int i = 0; i + 1 < times.Length; i++)
            {
                if (t > times[i + 1]) continue;
                double u = Recorder.Smooth((t - times[i]) / Math.Max(1, times[i + 1] - times[i]));
                Point a = points[i](), b = points[i + 1]();
                return new Point(a.X + (b.X - a.X) * u, a.Y + (b.Y - a.Y) * u);
            }
            return points[points.Length - 1]();
        }

        // Скачивание карточки по сцене: от from до to мс — с 0 до 100 %, потом установка до ready, потом готово
        static void RecDownload(Card c, long t, long from, long to, long ready, long size, Action installed, ref bool changed)
        {
            if (t < from) return;
            if (t < to)
            {
                double p = Math.Round(Recorder.Smooth((t - from) / (double)(to - from)) * 50) / 50;   // шаг 2 %: МБ считаются, а не мелькают
                if (c.S.Phase != Phase.Downloading || c.S.Progress != p) { c.S.Phase = Phase.Downloading; c.S.Progress = p; c.S.Total = size; c.S.Done = (long)(size * p); changed = true; }
            }
            else if (t < ready) { if (c.S.Phase != Phase.Installing) { c.S.Phase = Phase.Installing; changed = true; } }
            else if (c.S.Phase != Phase.Idle) { c.S.Phase = Phase.Idle; installed(); changed = true; }
        }

        // Нажатие кнопки карточки выдуманным курсором: кнопка подсвечена и нажата, но её действие (установка, сеть)
        // не вызывается — что «началось», ставит сама сцена
        static void RecClick(RecScene sc, Btn b, long at)
        {
            sc.At(at, delegate { sc.Pointer.Press(true); RecScene.Raise(b.Root, UIElement.MouseLeftButtonDownEvent); });
            sc.At(at + 120, delegate { sc.Pointer.Press(false); RecScene.Raise(b.Root, Mouse.MouseLeaveEvent); sc.Unhover(); });
        }

        // Герой: список приложений; у kapsula.txt есть обновление — щелчок «Обновить», полоса считает мегабайты, карточка
        // встаёт на новую версию; тем временем щелчок «Установить» у arkada.txt — она скачивается и ставится
        RecScene RecordHero(RecScene sc)
        {
            sc.Ms = 6400;
            Card kapsula = Find("kapsula"), arkada = Find("arkada");
            sc.Hot.Add(kapsula.Main.Root); sc.Hot.Add(kapsula.Second.Root); sc.Hot.Add(arkada.Main.Root);
            Func<Point> start = delegate { return new Point(sc.W * 0.62, sc.H * 0.62); };
            Func<Point> update = delegate { return sc.Centre(kapsula.Main.Root); };
            Func<Point> install = delegate { return sc.Centre(arkada.Main.Root); };
            Func<Point> rest = delegate { return new Point(sc.W * 0.55, sc.H * 0.86); };
            Point updateAt = new Point(), installAt = new Point();
            bool updateKnown = false, installKnown = false;
            // Кнопки после щелчка меняют надпись и ширину — курсор остаётся там, где нажал
            Func<Point> updateFixed = delegate { if (!updateKnown) { updateAt = update(); updateKnown = true; } return updateAt; };
            Func<Point> installFixed = delegate { if (!installKnown) { installAt = install(); installKnown = true; } return installAt; };
            double[] times = { 0, 900, 1500, 2300, 3000, 4200 };
            Func<Point>[] points = { start, updateFixed, updateFixed, installFixed, installFixed, rest };
            RecClick(sc, kapsula.Main, 1000);
            RecClick(sc, arkada.Main, 2420);
            sc.Step = delegate(long t)
            {
                sc.MoveTo(RecTrack(t, times, points));
                bool changed = false;
                RecDownload(kapsula, t, 1120, 3000, 3500, 41L * 1024 * 1024, delegate { kapsula.S.Version = kapsula.S.Latest.Version; }, ref changed);
                RecDownload(arkada, t, 2540, 4400, 4900, 3L * 1024 * 1024 + 300 * 1024, delegate { arkada.S.Path = "demo"; arkada.S.Version = new Version(0, 3, 0); }, ref changed);
                if (changed) RenderAll();
            };
            return sc;
        }

        // Первый запуск, шаг «Установка»: значок слева дышит, приложения скачиваются и ставятся по очереди, в конце — «Готово»
        RecScene RecordSetup(RecScene sc)
        {
            sc.Ms = 6000;
            sc.Pointer.Visible = false;   // нажимать нечего: установка идёт сама
            // Третье — metla.txt, как в демо установщика: dock.txt закрыт на доработку, и установщик его не ставит
            Card kapsula = Find("kapsula"), aura = Find("aura"), metla = Find("metla");
            foreach (Card c in new[] { kapsula, aura, metla }) { c.S.Path = null; c.S.Version = null; c.S.Running = false; c.S.Latest = null; }
            welcome.ShowProgress(new List<string> { "kapsula", "aura", "metla" }, true, false);
            ShowPage(PWelcome);
            sc.Step = delegate(long t)
            {
                bool changed = false;
                RecDownload(kapsula, t, 300, 1700, 2100, 9L * 1024 * 1024 + 400 * 1024, delegate { kapsula.S.Path = "demo"; kapsula.S.Version = new Version(0, 7, 6); }, ref changed);
                RecDownload(aura, t, 2100, 3700, 4100, 151L * 1024 * 1024, delegate { aura.S.Path = "demo"; aura.S.Version = new Version(0, 26, 2); }, ref changed);
                RecDownload(metla, t, 4100, 4700, 5000, 260L * 1024, delegate { metla.S.Path = "demo"; metla.S.Version = new Version(0, 6, 0); }, ref changed);
                if (changed) RenderAll();
            };
            return sc;
        }

        // Раздел слева по подписи — та строка, по которой щёлкают
        FrameworkElement RecNav(string label)
        {
            TextBlock text = Seek<TextBlock>(shell.Root, delegate(TextBlock x) { return x.Text == label && x.FontSize == Tokens.Size.Body; });
            DependencyObject p = text;
            while (p != null && !(p is Border && ((Border)p).Height == 38)) p = VisualTreeHelper.GetParent(p);
            return p as FrameworkElement;
        }

        // Настройки: щелчки по разделам слева — «Общие», «Игры», «Оформление Windows»; страница входит снизу, полоска
        // выбранного раздела переезжает. Разделы переключаются тем же путём, что настоящим щелчком (NavShell.Pick)
        RecScene RecordSettings(RecScene sc)
        {
            sc.Ms = 6000;
            // Строки разделов ищутся на первом кадре: до показа окна у списка разделов ещё нет шаблона и визуального дерева
            string[] labels = { "Общие", "Игры", "Оформление Windows" };
            var targets = new FrameworkElement[labels.Length];
            bool found = false;
            Func<int, Func<Point>> at = delegate(int i) { return delegate { return sc.Centre(targets[i]); }; };
            Func<Point> start = delegate { return new Point(sc.W * 0.6, sc.H * 0.5); };
            Func<Point> rest = delegate { Point p = sc.Centre(targets[2]); return new Point(p.X + 150, p.Y + 40); };
            double[] times = { 0, 700, 2100, 2500, 3900, 4300, 5200 };
            Func<Point>[] points = { start, at(0), at(0), at(1), at(1), at(2), rest };
            long[] clicks = { 800, 2600, 4400 };
            for (int i = 0; i < clicks.Length; i++)
            {
                int n = i;
                sc.At(clicks[i], delegate { if (targets[n] == null) return; sc.Pointer.Press(true); RecScene.Raise(targets[n], UIElement.MouseLeftButtonDownEvent); });
                sc.At(clicks[i] + 120, delegate { if (targets[n] == null) return; sc.Pointer.Press(false); RecScene.Raise(targets[n], UIElement.MouseLeftButtonUpEvent); });
            }
            sc.Step = delegate(long t)
            {
                if (!found)
                {
                    found = true;
                    for (int i = 0; i < labels.Length; i++)
                    {
                        targets[i] = RecNav(labels[i]);
                        if (targets[i] == null) throw new InvalidOperationException("record: no section " + labels[i]);
                        sc.Hot.Add(targets[i]);
                    }
                }
                sc.MoveTo(RecTrack(t, times, points));
            };
            return sc;
        }

        // Меню значка в трее — один кадр: те же пункты, что по правому щелчку, на выдуманных обоях
        RecScene RecordMenu()
        {
            var menu = new PopMenu();
            FillTrayMenu(menu);
            var box = (FrameworkElement)menu.Content;
            menu.Content = null;
            box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            const double pad = 14;   // у меню своё поле под тень (18) — к нему ещё немного обоев
            var sc = new RecScene { Ms = Recorder.FrameMs, Scale = 1.5, W = Math.Ceiling(box.DesiredSize.Width + 2 * pad), H = Math.Ceiling(box.DesiredSize.Height + 2 * pad) };
            sc.Root = new Grid { Width = sc.W, Height = sc.H, ClipToBounds = true };
            sc.Root.Children.Add(DemoLook.Wallpaper());
            box.Margin = new Thickness(box.Margin.Left + pad, box.Margin.Top + pad, box.Margin.Right + pad, box.Margin.Bottom + pad);
            box.HorizontalAlignment = HorizontalAlignment.Left; box.VerticalAlignment = VerticalAlignment.Top;
            sc.Root.Children.Add(box);
            sc.Pointer.Visible = false;
            return sc;
        }
    }
}
