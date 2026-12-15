// core.txt — лаунчер dev.txt: одно окно для всех приложений: поставить, обновить, запустить.
// Ключи для проверки:
//   --demo              выдуманные состояния приложений; сеть и диск не трогаются
//   --shot файл.png     нарисовать окно в файл и выйти (обычно вместе с --demo)
//   --motion папка      вместе с --demo: показать окно, проиграть все действия и сложить кадры движения в папку
//   --record папка [--scene hero|setup|settings|menu]   сам включает --demo: пишет сцену кадрами 0001.png, 0002.png…
//                       по 25 в секунду для гифок README, ничего не показывая на экране (окно далеко за краем, без
//                       фокуса); сеть, хаб, реестр и настройки не трогаются. menu — один кадр
//   --page имя          открыть сразу страницу: scenarios, settings, welcome или раздел настроек — general, games, keys,
//                       replace, windows, app:<приложение>; --scroll N — прокрутить её (для снимков)
//   --menu              вместе с --demo --shot: нарисовать меню значка в трее вместо окна
//   --tray              запуститься без окна, только значок в трее и хаб
//   --windhawk install папка ключ | --windhawk restore ключ   (запускает сам core.txt с повышением) поставить или обновить моды
//                       dev.txt в Windhawk из проверенных файлов в папке или вернуть как было; без окна, итог — кодом выхода
//   --selftest          проверить разбор каталога, ответа GitHub и замену файла; код выхода 0 — всё в порядке.
//                       Настоящие настройки core.txt (%APPDATA%\dev.txt\core) не трогает: работает во временной папке
//   --hub порт          запустить только хаб на этом порту, без окна (для проверок из kit.txt)
//   --uninstall имя     удалить приложение без окна; настройки остаются
//   --install имя       поставить или обновить приложение из каталога без окна и напечатать, чем кончилось
//   --latest            спросить у GitHub последние версии приложений из каталога и напечатать их
//   --bench             замерить, сколько стоит проверка приложений (диск и процессы) на этом компьютере
//   --fetch адрес сумма размер   скачать файл с проверкой размера и SHA-256 (для проверки на своём компьютере)
//   --range адрес начало длина   скачать кусок файла запросом Range и напечатать его SHA-256
//   --patch адрес сумма размер файл   собрать файл релиза по картам блоков: «прежний» — испорченная копия файла,
//                       недостающее — запросами Range (карты строятся на месте; настоящих настроек и запаса не трогает)
using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace DevTxt.Core
{
    static class Program
    {
        static volatile bool sessionEnding;   // Windows завершает сеанс: Проводник при выходе не запускаем

        // Просить ли Windows подождать с завершением сеанса: идёт действие с модами, возврат Проводника после прошлого
        // запуска ждёт помощника, который, может быть, как раз пишет моды (helperWait — Windhawk.RecoveringHelper), или
        // Проводник, остановленный нами, так и не вернулся (shellDown — Windhawk.ShellStillDown). Последнее — потому что
        // WPF закрывает core.txt сразу на WM_QUERYENDSESSION: отменят выход потом (передумали, другая программа попросила
        // подождать) — не останется ни Проводника, ни core.txt, который его вернёт. Выйти это не мешает: Windows всё
        // равно предлагает «Всё равно выйти», а после входа поднимет Проводник сама
        internal static bool EndingRefused(bool windhawkBusy, bool helperWait, bool shellDown) { return windhawkBusy || helperWait || shellDown; }

        public static string VersionText
        {
            get { Version v = typeof(Program).Assembly.GetName().Version; return v.Major + "." + v.Minor + "." + v.Build; }
        }

        [STAThread]
        static int Main(string[] args)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;   // TLS 1.2: без него GitHub не отвечает
            // Повышенный запуск для Windhawk: «--windhawk restore ключ» или «--windhawk install папка ключ» и ничего больше —
            // иначе выходим, а не открываем окно с правами администратора
            if (Array.IndexOf(args, "--windhawk") >= 0) return Windhawk.Elevated(args);
            bool demo = Array.IndexOf(args, "--demo") >= 0;
            string shot = null;
            for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--shot") shot = args[i + 1];
            if (Array.IndexOf(args, "--selftest") >= 0) return SelfTest.Run();
            if (Array.IndexOf(args, "--latest") >= 0) return SelfTest.Latest();
            if (Array.IndexOf(args, "--bench") >= 0) return Bench.Run();
            for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--install") return SelfTest.InstallNow(args[i + 1]);
            for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--uninstall") return SelfTest.UninstallNow(args[i + 1]);
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == "--hub")
                {
                    // Только хаб, без окна и без самого core.txt в списке приложений — для проверок протокола
                    var only = new HubServer(new Hub(null, false) { Version = VersionText });
                    if (!only.Start(int.Parse(args[i + 1]))) return 1;
                    Thread.Sleep(Timeout.Infinite);
                }
            if (args.Length == 4 && args[0] == "--fetch") return SelfTest.Fetch(args[1], args[2], args[3]);
            if (args.Length == 4 && args[0] == "--range") return SelfTest.RangeNow(args[1], args[2], args[3]);
            if (args.Length == 5 && args[0] == "--patch") return SelfTest.PatchNow(args[1], args[2], args[3], args[4]);
            // Запись сцен для README: только выдуманные данные, окно вне экрана; без мьютекса — рядом с работающим core.txt
            string record = null, scene = null;
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] == "--record") record = args[i + 1];
                if (args[i] == "--scene") scene = args[i + 1];
            }
            if (record != null) return Recorder.Run(record, scene);

            int page = 0;
            string section = null;   // раздел настроек
            double scroll = 0;
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] == "--page")
                {
                    string p = args[i + 1];
                    if (p == "scenarios") page = 1;
                    else if (p == "settings") page = 2;
                    else if (p == "welcome") page = 3;
                    else if (p == "general" || p == "games" || p == "keys" || p == "replace" || p == "windows" || CoreFamily.ShowPage(Hub.Msg("page", p)) == p && p.StartsWith("app:")) { page = 2; section = p; }
                }
                if (args[i] == "--scroll") double.TryParse(args[i + 1], out scroll);
            }

            bool created = true;
            Mutex mutex = null;
            string motion = null;
            for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--motion" && demo) motion = args[i + 1];
            if (shot == null && motion == null) mutex = new Mutex(true, "devtxt_core_single_instance", out created);
            bool handover = Array.IndexOf(args, "--after-update") >= 0 || Array.IndexOf(args, "--after-install") >= 0;
            if (!created && handover)
            {
                // Нас запустила прежняя копия (обновление или установка) и сейчас закроется — ждём её
                try { created = mutex.WaitOne(15000); } catch (AbandonedMutexException) { created = true; }
            }
            if (!created)
            {
                // Уже запущен (возможно, сидит в трее): просим показать окно и выходим. Нас запустил человек — значит,
                // нам Windows разрешает вывести окно вперёд; делимся этим с той копией, иначе окно останется позади
                MainWindow.LetForeground();
                try { EventWaitHandle.OpenExisting("devtxt_core_show").Set(); } catch { }
                return 0;
            }

            // Настоящий core.txt (обычный запуск и --tray), а не демо и не снимки: журнал и страховка Проводника
            bool live = !demo && shot == null && motion == null;
            if (live)
            {
                bool tray = Array.IndexOf(args, "--tray") >= 0;
                Journal.Write("core.txt " + VersionText + " запущен" + (tray ? " в трее" : "") + (Array.IndexOf(args, "--after-update") >= 0 ? " после обновления" : ""));
                // Прошлый запуск остановил Проводник ради модов Windhawk и не вернул его (закрыли силой, пропало питание).
                // Здесь мы уже единственный core.txt в сеансе (мьютекс), так что отметка точно не от идущего действия.
                // В фоне: окно не ждёт ни помощника прошлого запуска, ни оболочки
                Windhawk.RecoverShell();
                // Ошибка вне окна (в фоновом потоке) роняет процесс: пишем её и, если Проводник остановлен нами, запускаем его.
                // Помощнику, которому уже сказали «пиши», даём дописать (до CrashHelperMs): Проводник поверх недописанных
                // модов хуже, чем на несколько секунд позже
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
                {
                    Journal.Write("необработанная ошибка" + (e.IsTerminating ? ", core.txt закрывается: " : ": ") + e.ExceptionObject);
                    if (e.IsTerminating) Windhawk.ShellBack("core.txt падает", Windhawk.CrashHelperMs);
                };
                // Ошибка в забытой задаче процесс не роняет, но её стоит видеть в журнале
                TaskScheduler.UnobservedTaskException += delegate(object s, UnobservedTaskExceptionEventArgs e)
                {
                    Journal.Write("ошибка в фоновой задаче: " + e.Exception);
                    e.SetObserved();
                };
                // Процесс завершается, а Проводник ещё остановлен нами (окно не закрывается, пока идёт действие с модами, —
                // это последняя страховка). При завершении сеанса не нужно: после входа Windows поднимет его сама,
                // а отметку уберёт следующий запуск. Обработчикам выхода .NET даёт пару секунд — помощника ждём секунду
                AppDomain.CurrentDomain.ProcessExit += delegate { if (!sessionEnding) Windhawk.ShellBack("core.txt закрывается", Windhawk.ExitHelperMs); };
                // Настройки пишет фоновый поток, а процесс его не ждёт: последний снимок — сейчас. После Проводника
                // (обработчики идут в порядке подписки): он важнее. При падении — тоже, ProcessExit тогда не бывает
                AppDomain.CurrentDomain.ProcessExit += delegate { State.Flush(); };
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) { if (e.IsTerminating) State.Flush(); };
            }

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Ui.Styles(app.Resources);   // тёмные подсказки и тонкие полосы прокрутки, как во всех приложениях dev.txt
            UiContext();
            if (!demo) { State.Load(); SelfUpdate.Cleanup(); }
            else State.Frozen = true;   // демо и снимки ничего не записывают в настройки
            Catalog.Load();
            var w = new MainWindow(demo, page, section, Array.IndexOf(args, "--after-install") >= 0);
            if (shot != null)
            {
                if (Array.IndexOf(args, "--menu") >= 0) w.MenuShot(shot); else w.Shot(shot, scroll);
                return 0;
            }
            if (motion != null)
            {
                int code = 0;
                app.DispatcherUnhandledException += delegate(object s, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e) { Console.Error.WriteLine(e.Exception); code = 1; e.Handled = true; app.Shutdown(); };
                w.MotionTest(motion, delegate { app.Shutdown(); });
                app.Run();
                return code;
            }

            if (live)
            {
                // core.txt весь день держит хаб, значок и сценарии: ошибка в окне не должна его ронять (и оставлять без
                // Проводника) — пишем её в журнал и говорим в нижней строке, где подробности. Одна и та же ошибка подряд —
                // полностью один раз, дальше только счёт (Journal.Repeats)
                var repeats = new Journal.Repeats(delegate { return DateTime.Now; });
                app.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e)
                {
                    e.Handled = true;
                    string line = repeats.Next(e.Exception);
                    if (line != null) Journal.Write("ошибка в окне" + line);
                    w.Failed(e.Exception);
                };
                // Windows завершает сеанс. Идёт действие с модами, помощник прошлого запуска, может быть, ещё пишет, или
                // Проводник, остановленный нами, не вернулся — просим подождать (e.Cancel, EndingRefused): иначе сеанс
                // закончится посреди записи модов или core.txt уйдёт, не вернув Проводник. Иначе — выходим, и тогда окно не
                // прячется в трей, а Проводник при выходе не запускается (это решение одно, здесь)
                app.SessionEnding += delegate(object s, SessionEndingCancelEventArgs e)
                {
                    if (EndingRefused(w.WindhawkBusy, Windhawk.RecoveringHelper, Windhawk.ShellStillDown()))
                    {
                        e.Cancel = true;
                        Journal.Write("Windows завершает сеанс — попросил подождать: идёт действие с модами Windhawk, помощник прошлого запуска ещё работает или Проводник, остановленный ради модов, не вернулся");
                        return;
                    }
                    sessionEnding = true;
                    w.SessionEnds();
                    State.Flush();   // сеанс может кончиться раньше, чем закроется окно; само закрытие допишет остальное
                    Journal.Write("Windows завершает сеанс");
                };
            }

            var show = new EventWaitHandle(false, EventResetMode.AutoReset, "devtxt_core_show");
            new Thread(delegate() { while (true) { show.WaitOne(); w.Dispatcher.BeginInvoke(new Action(w.ShowWindow)); } }) { IsBackground = true }.Start();
            w.Closed += delegate { app.Shutdown(); };   // окно закрыли совсем, а не спрятали в трей
            if (Array.IndexOf(args, "--tray") < 0) w.Show();   // --tray — запуск вместе с Windows: тихо, без окна
            app.Run();
            // Последний снимок настроек — на диск, пока мьютекс ещё наш: копия после обновления или переезда, которая
            // его ждёт, прочитает state.json сразу после нас
            State.Flush();
            GC.KeepAlive(mutex);
            return 0;
        }

        // Контекст WPF для потока окна — ещё до app.Run(), который ставит его только на время своей работы. Окно
        // строится раньше, и async-методы, начатые в его конструкторе (проверка обновлений при запуске, установка
        // выбранного на первом запуске), без этого продолжались бы в пуле потоков и роняли core.txt на первом же
        // обращении к окну (InvalidOperationException из Dispatcher.VerifyAccess в CheckAll).
        internal static void UiContext()
        {
            if (!(SynchronizationContext.Current is DispatcherSynchronizationContext))
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        }
    }

    static class SelfTest
    {
        static int failed;
        static void Check(bool ok, string what) { if (!ok) { failed++; Console.Error.WriteLine("FAIL  " + what); } }

        // Проверки пишут State (пути, найденные версии, настройки) и сохраняют его: State.Save(). Всё это — только
        // во временную папку. Раньше проверка писала в настоящий state.json, и работающий core.txt после перезапуска
        // открылся бы как в первый раз.
        public static int Run()
        {
            string real = State.FilePath, before = ReadText(real);
            string temp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "core.txt-state-" + System.Diagnostics.Process.GetCurrentProcess().Id);
            State.DirOverride = temp;
            try { Checks(); }
            finally { State.Flush(); State.DirOverride = null; }   // недописанное — тоже во временную папку, до её удаления
            // Настоящий файл мог поменять только работающий core.txt — но не эта проверка (её следы — пути «selftest-…»)
            string after = ReadText(real);
            Check(after == before || after == null || after.IndexOf("selftest-", StringComparison.Ordinal) < 0, "the self-test leaves the real state.json of core.txt alone");
            try { System.IO.Directory.Delete(temp, true); } catch { }
            Console.WriteLine(failed == 0 ? "all passed" : failed + " failed");
            return failed == 0 ? 0 : 1;
        }

        static string ReadText(string path)
        {
            try { return System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path) : null; } catch { return null; }
        }

        // Сохранить и дописать сейчас: State.Save пишет в фоне, а проверке нужен файл на диске сразу
        static void SaveNow() { State.Save(); State.Flush(); }

        // Продолжение после await — в каком потоке оно случилось
        static async void AfterAwait(Action<int> done)
        {
            await Task.Delay(20);   // как Task.Run в CheckAll: к await задача ещё не готова
            done(Thread.CurrentThread.ManagedThreadId);
        }

        // Maska: подключение к Discord — только на поддельных папках во временной директории. Настоящие %APPDATA%\Vencord
        // и Discord не трогаются: папки подменяются переменными CORE_TEST_*, а запущенный Discord на них не смотрится
        static void DiscordChecks()
        {
            var cat = Catalog.Read(@"{ ""apps"": [
                { ""id"": ""m"", ""name"": ""M"", ""kind"": ""integration"", ""marker"": ""%APPDATA%\\Vencord\\dist\\kapsula.txt"", ""connector"": ""discord"" },
                { ""id"": ""f"", ""name"": ""F"", ""kind"": ""integration"", ""marker"": ""%APPDATA%\\x.txt"", ""connector"": ""telegram"", ""via"": ""kapsula"", ""connect"": ""x.connect"" },
                { ""id"": ""p"", ""name"": ""P"", ""kind"": ""portable"", ""repo"": ""cxxperman/p"", ""asset"": ""P.exe"", ""exe"": ""P.exe"", ""connector"": ""discord"" }
            ] }");
            Check(cat.Count == 3 && cat[0].IsConnector && cat[0].Connector == "discord" && cat[0].Via == null, "an integration with a known connector needs no via");
            Check(cat.Count == 3 && !cat[1].IsConnector && cat[1].Connector == null && cat[1].IsIntegration && cat[1].Via == "kapsula" && cat[1].Connect == "x.connect", "an unknown connector is ignored, the entry stays an ordinary integration");
            Check(cat.Count == 3 && !cat[2].IsConnector, "only an integration can be a connector");
            AppEntry maska = Catalog.Apps.Find(delegate(AppEntry a) { return a.Id == "maska"; });
            Check(maska != null && maska.IsConnector && maska.Via == null && maska.Connect == null && maska.Marker == "%APPDATA%\\Vencord\\dist\\kapsula.txt", "the built-in catalogue connects Maska from core.txt, with the old marker");

            string pid = System.Diagnostics.Process.GetCurrentProcess().Id.ToString();
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "core.txt-discord-" + pid);
            string roam = System.IO.Path.Combine(tmp, "Roaming"), loc = System.IO.Path.Combine(tmp, "Local"), build = System.IO.Path.Combine(tmp, "build");
            string res = System.IO.Path.Combine(loc, "Discord", "app-1.0.9268", "resources"), older = System.IO.Path.Combine(loc, "Discord", "app-1.0.9100", "resources");
            string dist = System.IO.Path.Combine(roam, "Vencord", "dist"), bak = System.IO.Path.Combine(roam, "Vencord", "dist-before-kapsula");
            string[] files = { "patcher.js", "preload.js", "renderer.js", "renderer.css" };
            Func<string, string> read = delegate(string p) { return System.IO.File.Exists(p) ? System.IO.File.ReadAllText(p).Trim() : null; };
            Action<string, string> fill = delegate(string dir, string text)
            {
                System.IO.Directory.CreateDirectory(dir);
                foreach (string f in files) System.IO.File.WriteAllText(System.IO.Path.Combine(dir, f), text);
            };
            Func<bool> discordAsWas = delegate { return read(System.IO.Path.Combine(res, "app.asar")) == "discord" && !System.IO.File.Exists(System.IO.Path.Combine(res, "_app.asar")); };
            // Ответ GitHub о релизе devbuild для этих байтов: размер, SHA-256 и адрес каждого файла; noDigest — файл без суммы.
            // Суммы считаются здесь, а не DiscordInstall: проверка не должна сверять код сам с собой
            Func<Func<string, byte[]>, string, string> devbuild = delegate(Func<string, byte[]> bytes, string noDigest)
            {
                var assets = new System.Collections.Generic.List<string>();
                using (var sha = System.Security.Cryptography.SHA256.Create())
                    foreach (string f in files)
                    {
                        byte[] b = bytes(f);
                        string hex = BitConverter.ToString(sha.ComputeHash(b)).Replace("-", "").ToLowerInvariant();
                        assets.Add("{\"name\":\"" + f + "\",\"size\":" + b.Length + (f == noDigest ? "" : ",\"digest\":\"sha256:" + hex + "\"")
                            + ",\"browser_download_url\":\"https://github.com/" + DiscordInstall.Repo + "/releases/download/devbuild/" + f + "\"}");
                    }
                return "{\"tag_name\":\"devbuild\",\"assets\":[" + string.Join(",", assets.ToArray()) + "]}";
            };
            Func<string, byte[]> fromBuild = delegate(string f) { return System.IO.File.ReadAllBytes(System.IO.Path.Combine(build, f)); };
            // Релиз, каким его видит подключение в проверках: release.json рядом с файлами сборки
            Action<string> publish = delegate(string noDigest) { System.IO.File.WriteAllText(System.IO.Path.Combine(build, "release.json"), devbuild(fromBuild, noDigest)); };
            var entry = new AppEntry { Id = "maska", Name = "Maska", Kind = "integration", Marker = "x", Connector = "discord" };
            int retryPause = DiscordInstall.RetryPauseMs;
            DiscordInstall.RetryPauseMs = 0;   // повторы подключения — без пауз
            try
            {
                System.IO.Directory.CreateDirectory(res); System.IO.Directory.CreateDirectory(older);
                string ourBuild = "// \"Maska\" build" + new string(' ', 120);
                fill(build, ourBuild);
                publish(null);
                System.IO.File.WriteAllText(System.IO.Path.Combine(res, "app.asar"), "discord");
                Environment.SetEnvironmentVariable(DiscordInstall.TestRoaming, roam);
                Environment.SetEnvironmentVariable(DiscordInstall.TestLocal, loc);
                Environment.SetEnvironmentVariable(DiscordInstall.TestBuild, build);
                Check(DiscordInstall.Marker.StartsWith(tmp, StringComparison.OrdinalIgnoreCase), "discord: the checks work in fake folders only");
                Check(!DiscordInstall.Running(), "discord: on fake folders the real Discord does not count");

                // «Наша ли сборка»: по строке "Maska" или, у сборок kapsula.txt, "Kapsula"
                string b1 = System.IO.Path.Combine(tmp, "b1"), b2 = System.IO.Path.Combine(tmp, "b2"), b3 = System.IO.Path.Combine(tmp, "b3");
                fill(b1, "x \"Maska\" y"); fill(b2, "x \"Kapsula\" y"); fill(b3, "x Maska Kapsula y");
                Check(DiscordInstall.OurBuild(b1) && DiscordInstall.OurBuild(b2) && !DiscordInstall.OurBuild(b3) && !DiscordInstall.OurBuild(System.IO.Path.Combine(tmp, "none")), "discord: our build is told by \"Maska\" or \"Kapsula\" in quotes");

                // 0) Сборка сверяется с релизом devbuild: размер и SHA-256 каждого из четырёх файлов, адрес — из этого релиза
                string answer = devbuild(fromBuild, null);
                var want = DiscordInstall.Expected(answer);
                Check(want != null && want.Count == 4 && want["renderer.js"].Size == fromBuild("renderer.js").Length && want["renderer.js"].Sha.Length == 64
                    && want["patcher.js"].Url == "https://github.com/" + DiscordInstall.Repo + "/releases/download/devbuild/patcher.js", "discord: the devbuild release gives size and SHA-256 of all four files");
                Check(DiscordInstall.Matches(fromBuild("renderer.js"), want["renderer.js"]) && !DiscordInstall.Matches(System.Text.Encoding.UTF8.GetBytes(ourBuild + " "), want["renderer.js"])
                    && !DiscordInstall.Matches(System.Text.Encoding.UTF8.GetBytes(ourBuild.Replace("Maska", "Mask4")), want["renderer.js"]) && !DiscordInstall.Matches(null, want["renderer.js"]), "discord: bytes match the release only with the same size and SHA-256");
                Check(DiscordInstall.Expected(devbuild(fromBuild, "renderer.css")) == null, "discord: a file without a digest — no build");
                Check(DiscordInstall.Expected(answer.Replace("/" + DiscordInstall.Repo + "/releases/download/devbuild/patcher.js", "/someone/else/releases/download/devbuild/patcher.js")) == null
                    && DiscordInstall.Expected(answer.Replace("\"name\":\"preload.js\"", "\"name\":\"other.js\"")) == null, "discord: a file from elsewhere or a missing file — no build");
                Check(DiscordInstall.Expected("not json") == null && DiscordInstall.Expected("[1,2]") == null && DiscordInstall.Expected(null) == null, "discord: a broken answer — no build");
                // CI перевыложил сборку, пока качали (после первого файла на сервере уже другая версия): релиз спрошен ещё
                // раз, и сборка скачана заново — целиком из новой версии
                Func<string, byte[]> v1 = delegate(string f) { return System.Text.Encoding.UTF8.GetBytes("// \"Maska\" v1 " + f + new string(' ', 120)); };
                Func<string, byte[]> v2 = delegate(string f) { return System.Text.Encoding.UTF8.GetBytes("// \"Maska\" v2 " + f + new string(' ', 120)); };
                var fetched = new System.Collections.Generic.Dictionary<string, byte[]>();
                int asked = 0, got = 0;
                bool moved = false;
                string said = DiscordInstall.Fetch(delegate { asked++; return devbuild(moved ? v2 : v1, null); },
                    delegate(Release r) { got++; byte[] b = (moved ? v2 : v1)(r.Name); moved = true; return b; }, fetched);
                Check(said == null && asked == 4 && got == 6 && fetched.Count == 4
                    && Array.TrueForAll(files, delegate(string f) { return System.Text.Encoding.UTF8.GetString(fetched[f]).Contains(" v2 "); }), "discord: a build re-uploaded while downloading is fetched again, all of it from the new version");
                // CI выкладывает всё время — после последней попытки «сборка обновляется», и ничего не скачано
                int calls = 0;
                said = DiscordInstall.Fetch(delegate { calls++; return devbuild(calls % 2 == 1 ? v1 : v2, null); },
                    delegate(Release r) { return (calls % 2 == 1 ? v1 : v2)(r.Name); }, fetched);
                Check(said == DiscordInstall.Updating && calls == 2 * DiscordInstall.Rounds && fetched.Count == 0, "discord: a build re-uploaded all the time is refused after the last try as being updated, got " + said);
                // Файл не скачался (связь, диск), а релиз тот же — отказ без повторов, и сказано почему, а не «скачалась с ошибкой»
                calls = 0;
                said = DiscordInstall.Fetch(delegate { calls++; return devbuild(v1, null); },
                    delegate(Release r) { if (r.Name == "renderer.js") throw new Exception("Файл скачался не целиком"); return v1(r.Name); }, fetched);
                Check(said == "не удалось скачать сборку (файл скачался не целиком)" && calls == 2 && fetched.Count == 0, "discord: a broken download of an unchanged release is refused at once with its reason, got " + said);
                calls = 0;
                said = DiscordInstall.Fetch(delegate { calls++; return devbuild(v1, null); },
                    delegate(Release r) { if (r.Name == "preload.js") throw new Exception(DiscordInstall.DownloadOffline); return v1(r.Name); }, fetched);
                Check(said == "не удалось скачать сборку (нет связи с GitHub — проверьте интернет)" && calls == 2 && fetched.Count == 0, "discord: a file cut off from GitHub while the API answers — «no connection», not «broken build», got " + said);
                said = DiscordInstall.Fetch(delegate { return devbuild(v1, null); }, delegate(Release r) { throw new WebException("timed out"); }, fetched);
                Check(said == "не удалось скачать сборку (нет связи с GitHub — проверьте интернет)" && fetched.Count == 0, "discord: a download timeout says «no connection», got " + said);
                // Байты пришли и не сошлись с тем же релизом — вот это «сборка скачалась с ошибкой»; несовпавшая сумма у
                // настоящей загрузки — тоже исключение, но о байтах, а не о связи
                calls = 0;
                said = DiscordInstall.Fetch(delegate { calls++; return devbuild(v1, null); }, delegate(Release r) { return r.Name == "renderer.css" ? v2(r.Name) : v1(r.Name); }, fetched);
                Check(said == DiscordInstall.BadBuild && calls == 2 && fetched.Count == 0, "discord: bytes that do not match an unchanged release — a broken build, at once");
                calls = 0;
                said = DiscordInstall.Fetch(delegate { calls++; return devbuild(v1, null); },
                    delegate(Release r) { if (r.Name == "patcher.js") throw new Exception("Контрольная сумма файла не совпала с релизом"); return v1(r.Name); }, fetched);
                Check(said == DiscordInstall.BadBuild && calls == 2 && fetched.Count == 0, "discord: a checksum refused by the download is a broken build, not a lost connection");
                // CI перевыкладывает: в релизе пока нет файла — пауза и заново, а не отказ с первого ответа
                Func<string> partial = delegate { return devbuild(v1, null).Replace("\"name\":\"renderer.js\"", "\"name\":\"renderer.js.uploading\""); };
                calls = 0;
                said = DiscordInstall.Fetch(delegate { calls++; return calls <= 2 ? partial() : devbuild(v1, null); }, delegate(Release r) { return v1(r.Name); }, fetched);
                Check(said == null && calls == 4 && fetched.Count == 4, "discord: a release missing a file while CI uploads is asked again until the file is there, got " + said);
                // …файл пропал из релиза, пока качали — тоже пауза и заново
                calls = 0;
                said = DiscordInstall.Fetch(delegate { calls++; return calls == 2 ? partial() : devbuild(v1, null); }, delegate(Release r) { return v1(r.Name); }, fetched);
                Check(said == null && calls == 4 && fetched.Count == 4, "discord: a file gone from the release while downloading — asked again, got " + said);
                // …перед новым вопросом — пауза (у настоящего core.txt несколько секунд, CI успевает дозалить)
                int pause = DiscordInstall.RetryPauseMs;
                DiscordInstall.RetryPauseMs = 100;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                calls = 0;
                said = DiscordInstall.Fetch(delegate { calls++; return calls <= 2 ? partial() : devbuild(v1, null); }, delegate(Release r) { return v1(r.Name); }, fetched);
                watch.Stop();
                DiscordInstall.RetryPauseMs = pause;
                Check(said == null && watch.ElapsedMilliseconds >= 150, "discord: a missing file is waited for, not asked again at once (" + watch.ElapsedMilliseconds + " ms)");
                Check(DiscordInstall.Rounds >= 4 && DiscordInstall.Rounds <= 5, "discord: four or five tries in all");
                // …так и не доложил за все попытки — «сборка сейчас обновляется», а не «скачалась с ошибкой»
                calls = 0;
                said = DiscordInstall.Fetch(delegate { calls++; return partial(); }, delegate(Release r) { return v1(r.Name); }, fetched);
                Check(said == DiscordInstall.Updating && said == "сборка сейчас обновляется — попробуйте через минуту" && calls == DiscordInstall.Rounds && fetched.Count == 0, "discord: a release that stays incomplete says the build is being updated, got " + said);
                // Нет связи или лимит GitHub — так и сказано, GitHub с заглавной
                calls = 0;
                said = DiscordInstall.Fetch(delegate { if (++calls > 1) throw new WebException("offline"); return devbuild(v1, null); }, delegate(Release r) { return v1(r.Name); }, fetched);
                Check(said == "не удалось скачать сборку (нет связи с GitHub — проверьте интернет)" && fetched.Count == 0, "discord: no connection on the second look — nothing is kept, got " + said);
                said = DiscordInstall.Fetch(delegate { throw new GitHubLimit(DateTime.UtcNow); }, delegate(Release r) { return v1(r.Name); }, fetched);
                Check(said != null && said.StartsWith("не удалось скачать сборку (GitHub временно"), "discord: the GitHub limit keeps its capital letter, got " + said);

                // 1) Vencord не было: core.txt встраивает сам — исходный app.asar → _app.asar, на его месте заглушка
                Check(DiscordInstall.Install() == null, "discord: connect without Vencord");
                Check(read(System.IO.Path.Combine(dist, "renderer.js")) == ourBuild.Trim(), "discord: the build is in place");
                Check(read(System.IO.Path.Combine(res, "_app.asar")) == "discord", "discord: the original app.asar is kept as _app.asar");
                byte[] stub = System.IO.File.ReadAllBytes(System.IO.Path.Combine(res, "app.asar"));
                Check(stub.Length > 16 && BitConverter.ToUInt32(stub, 0) == 4 && DiscordInstall.IsStub(System.IO.Path.Combine(res, "app.asar")) && System.Text.Encoding.UTF8.GetString(stub).Contains("Vencord\\\\dist\\\\patcher.js"), "discord: app.asar is the Vencord stub that loads patcher.js");
                Check(!System.IO.File.Exists(System.IO.Path.Combine(older, "_app.asar")), "discord: an older Discord version is left alone");
                string[] mark = System.IO.File.ReadAllLines(DiscordInstall.Marker);
                Check(mark.Length >= 2 && mark[0].StartsWith("core.txt · ") && mark[1] == "vencord=kapsula" && Array.IndexOf(mark, "injected=" + res) > 0, "discord: the marker keeps the kapsula.txt format, vencord=kapsula");
                var st = new AppStatus();
                AppOps.Refresh(entry, st);
                Check(st.Installed && !st.Lost && !st.Running, "discord: the card sees it connected");
                Check(DiscordInstall.Uninstall() == null, "discord: disconnect");
                Check(discordAsWas() && !System.IO.File.Exists(System.IO.Path.Combine(dist, "renderer.js")) && !DiscordInstall.Installed && !System.IO.Directory.Exists(bak), "discord: after disconnect Discord is as it was and our build is gone");
                AppOps.Refresh(entry, st);
                Check(!st.Installed && !st.Lost, "discord: the card sees it disconnected");

                // 2) Чужой Vencord уже стоит: меняются только его файлы, прежние — в резерв и обратно
                System.IO.File.Move(System.IO.Path.Combine(res, "app.asar"), System.IO.Path.Combine(res, "_app.asar"));
                System.IO.File.WriteAllText(System.IO.Path.Combine(res, "app.asar"), "vencord stub");
                fill(dist, "official vencord");
                Check(DiscordInstall.Install() == null, "discord: connect over Vencord");
                Check(read(System.IO.Path.Combine(res, "app.asar")) == "vencord stub", "discord: Discord itself is not touched");
                Check(read(System.IO.Path.Combine(bak, "renderer.js")) == "official vencord", "discord: the previous Vencord is in dist-before-kapsula");
                Check(System.IO.File.ReadAllText(DiscordInstall.Marker).Contains("vencord=before"), "discord: the marker says vencord=before");
                // Vencord переустановили — плагин пропал, карточка это видит; «Подключить заново» резерв не портит
                System.IO.File.WriteAllText(System.IO.Path.Combine(dist, "renderer.js"), "official vencord again");
                AppOps.Refresh(entry, st);
                Check(st.Installed && st.Lost, "discord: a plugin gone from the build is noticed");
                Check(DiscordInstall.Install() == null && DiscordInstall.PluginInBuild, "discord: connect again");
                Check(read(System.IO.Path.Combine(bak, "renderer.js")) == "official vencord", "discord: connecting again keeps the backup");
                Check(DiscordInstall.Uninstall() == null, "discord: disconnect from Vencord");
                Check(read(System.IO.Path.Combine(dist, "renderer.js")) == "official vencord" && !System.IO.Directory.Exists(bak) && !DiscordInstall.Installed && read(System.IO.Path.Combine(res, "app.asar")) == "vencord stub", "discord: the official Vencord is back");

                // 3) Подключала kapsula.txt (отметка без подписи core.txt): узнаётся и снимается
                System.IO.Directory.Delete(System.IO.Path.Combine(roam, "Vencord"), true);
                System.IO.File.Delete(System.IO.Path.Combine(res, "app.asar"));
                fill(dist, "// kapsula build \"Kapsula\"" + new string(' ', 120));
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(res, "app.asar"), stub);
                System.IO.File.WriteAllText(DiscordInstall.Marker, "Kapsula · 2026-05-01T10:00:00\r\nvencord=kapsula\r\ninjected=" + res + "\r\n");
                AppOps.Refresh(entry, st);
                Check(st.Installed && !st.Lost, "discord: a connection made by kapsula.txt counts as connected");
                Check(DiscordInstall.Uninstall() == null && discordAsWas() && !System.IO.File.Exists(System.IO.Path.Combine(dist, "renderer.js")) && !DiscordInstall.Installed, "discord: a connection made by kapsula.txt is undone");
                // …и поверх чужого Vencord, с отметкой самых первых версий (одно слово в первой строке)
                System.IO.File.Move(System.IO.Path.Combine(res, "app.asar"), System.IO.Path.Combine(res, "_app.asar"));
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(res, "app.asar"), stub);
                fill(bak, "official vencord");
                fill(dist, "// kapsula build \"Kapsula\"" + new string(' ', 120));
                System.IO.File.WriteAllText(DiscordInstall.Marker, "Kapsula\r\nvencord=before\r\ninjected=" + res + "\r\n");
                Check(DiscordInstall.Uninstall() == null && discordAsWas() && read(System.IO.Path.Combine(dist, "renderer.js")) == "official vencord" && !System.IO.Directory.Exists(bak) && !DiscordInstall.Installed, "discord: kapsula.txt over Vencord — the previous Vencord comes back");
                System.IO.Directory.Delete(System.IO.Path.Combine(roam, "Vencord"), true);

                // 4) Discord держит app.asar: не вышло — после попытки ничего не осталось
                using (var lk = new System.IO.FileStream(System.IO.Path.Combine(res, "app.asar"), System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.Read))
                    Check(DiscordInstall.Install() == DiscordInstall.NeedClose, "discord: a busy Discord asks to be closed");
                Check(!System.IO.Directory.Exists(System.IO.Path.Combine(roam, "Vencord")) && discordAsWas(), "discord: after a failed attempt nothing is left");

                // 4а) Сборка не сошлась с релизом — в dist ничего не попало, Discord не тронут: файл с другим SHA-256 того же
                //     размера, файл без суммы в релизе
                System.IO.File.WriteAllText(System.IO.Path.Combine(build, "renderer.js"), ourBuild.Replace("Maska", "Mask4"));
                Check(DiscordInstall.Install() == DiscordInstall.BadBuild && !System.IO.Directory.Exists(System.IO.Path.Combine(roam, "Vencord")) && discordAsWas(), "discord: a build file with another SHA-256 is refused, nothing is touched");
                System.IO.File.WriteAllText(System.IO.Path.Combine(build, "renderer.js"), ourBuild);
                publish("preload.js");
                Check(DiscordInstall.Install() == DiscordInstall.Updating && !System.IO.Directory.Exists(System.IO.Path.Combine(roam, "Vencord")) && discordAsWas(), "discord: a build file without a digest in the release is refused (CI is still uploading it), nothing is touched");
                publish(null);

                // 5) BetterDiscord — отказ, ничего не меняется; Discord не найден — тоже
                System.IO.Directory.CreateDirectory(System.IO.Path.Combine(roam, "BetterDiscord"));
                Check(DiscordInstall.Install() == "у вас стоит BetterDiscord — вместе с Vencord он не уживается", "discord: refuses next to BetterDiscord");
                Check(!System.IO.Directory.Exists(System.IO.Path.Combine(roam, "Vencord")) && discordAsWas(), "discord: next to BetterDiscord nothing is touched");
                System.IO.Directory.Delete(System.IO.Path.Combine(roam, "BetterDiscord"));
                Environment.SetEnvironmentVariable(DiscordInstall.TestLocal, System.IO.Path.Combine(tmp, "nowhere"));
                Check(DiscordInstall.Install() == "Discord не найден", "discord: no Discord — says so");
                Check(DiscordInstall.Uninstall() == null, "discord: disconnecting what is not connected does nothing");
            }
            finally
            {
                DiscordInstall.RetryPauseMs = retryPause;
                Environment.SetEnvironmentVariable(DiscordInstall.TestRoaming, null);
                Environment.SetEnvironmentVariable(DiscordInstall.TestLocal, null);
                Environment.SetEnvironmentVariable(DiscordInstall.TestBuild, null);
                try { System.IO.Directory.Delete(tmp, true); } catch { }
            }
        }

        // Моды dev.txt в Windhawk — только на подмене: свой корень реестра под HKCU\Software\dev.txt-test\<pid>, папка Windhawk
        // с windhawk.ini, папка данных Windhawk (dll и исходники модов), %ProgramData% и «скачанные» файлы — во временной папке,
        // свой манифест. Проводник — тоже подмена: «работает ли», «остановить», «запустить» и повышенный запуск — поля-делегаты.
        // Настоящий Windhawk, HKLM и explorer.exe не трогаются.
        static void WindhawkChecks()
        {
            string pid = System.Diagnostics.Process.GetCurrentProcess().Id.ToString();
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "core.txt-windhawk-" + pid);
            string inst = System.IO.Path.Combine(tmp, "Windhawk"), data = System.IO.Path.Combine(tmp, "ProgramData");
            string whData = System.IO.Path.Combine(tmp, "WindhawkData"), dl = System.IO.Path.Combine(tmp, "Download");
            string testRoot = @"Software\dev.txt-test\" + pid, regPath = testRoot + @"\Windhawk", modsPath = regPath + @"\Engine\Mods";
            string ini = "[Storage]\r\nPortable=0\r\nCompilerPath=Compiler\r\nEnginePath=Engine\\1.7.3\r\nUIPath=UI\r\nAppDataPath=" + whData + "\r\nRegistryKey=HKLM\\SOFTWARE\\Windhawk\r\n";
            string style = Windhawk.StyleId, apps = Windhawk.AppsId, smena = "local@devtxt-smena-alt-tab";
            string taskbar = "windows-11-taskbar-styler", start = "windows-11-start-menu-styler", notif = "windows-11-notification-center-styler";
            string explorerStyler = "windows-11-file-explorer-styler", volume = "taskbar-volume-control", dark = "dark-menus", sizes = "explorer-details-better-file-sizes";
            var hkcu = Microsoft.Win32.Registry.CurrentUser;
            const Microsoft.Win32.RegistryValueKind DW = Microsoft.Win32.RegistryValueKind.DWord;
            string here = System.IO.Path.GetDirectoryName(typeof(Windhawk).Assembly.Location);

            // Вшитые темы и манифест разбираются и совпадают с файлами в windhawk\
            foreach (string[] m in Windhawk.Ours)
            {
                string text = Windhawk.ThemeText(m[3]);
                System.Collections.Generic.List<Windhawk.RegVal> vals = null;
                try { vals = Windhawk.ThemeValues(text); } catch { }
                Check(vals != null && vals.Count > 0, "windhawk: the embedded settings " + m[3] + " parse");
                string file = System.IO.Path.Combine(here, "windhawk", "themes", m[3]);
                Check(System.IO.File.Exists(file) && text != null && Json.Write(Json.Parse(System.IO.File.ReadAllText(file, System.Text.Encoding.UTF8))) == Json.Write(Json.Parse(text)), "windhawk: the embedded " + m[3] + " is the file in windhawk\\themes");
            }
            string relText = Windhawk.ThemeText("release.json"), relFile = System.IO.Path.Combine(here, "windhawk", "mods", "release.json");
            Windhawk.ModsRelease embedded = null;
            try { embedded = Windhawk.ParseManifest(relText); } catch { }
            Check(embedded != null && embedded.Of(style) != null && embedded.Of(apps) != null, "windhawk: the embedded release.json parses and has both mods");
            Check(System.IO.File.Exists(relFile) && relText != null && Json.Write(Json.Parse(System.IO.File.ReadAllText(relFile, System.Text.Encoding.UTF8))) == Json.Write(Json.Parse(relText)), "windhawk: the embedded release.json is windhawk\\mods\\release.json");
            Check(embedded != null && embedded.Of(style) != null && embedded.Of(style).Dlls.ContainsKey("64") && embedded.Of(apps).Dlls.ContainsKey("32") && embedded.Of(apps).Dlls.ContainsKey("64"), "windhawk: devtxt-style ships x64, devtxt-apps x86 and x64");
            Check(embedded != null && embedded.Tag.StartsWith("windhawk-mods-") && Windhawk.AssetUrl(embedded.Tag, "a.dll") == "https://github.com/cxxperman/core.txt/releases/download/" + embedded.Tag + "/a.dll", "windhawk: files come from the core.txt release of the manifest tag");
            string goodMod = "{\"id\":\"local@devtxt-apps\",\"version\":\"1.0.0\",\"name\":\"n\",\"include\":\"*\",\"exclude\":\"\",\"architecture\":\"\",\"source\":{\"asset\":\"a.wh.cpp\",\"sha256\":\"" + new string('a', 64) + "\",\"size\":1},\"dll\":{\"64\":{\"asset\":\"a.dll\",\"sha256\":\"" + new string('b', 64) + "\",\"size\":2}}}";
            Check(Windhawk.ParseManifest("{\"tag\":\"windhawk-mods-1\",\"mods\":[" + goodMod + "]}").Mods.Count == 1, "windhawk: a well-formed manifest parses");
            foreach (string bad in new string[] { goodMod.Replace("local@devtxt-apps", "dark-menus"), goodMod.Replace("\"a.dll\"", "\"..\\\\a.dll\""), goodMod.Replace("\"a.dll\"", "\"x/a.dll\""), goodMod.Replace(new string('b', 64), new string('B', 64)), goodMod.Replace("\"64\":", "\"arm64\":"), goodMod.Replace("\"size\":2", "\"size\":0"), goodMod.Replace("\"1.0.0\"", "\"1\"") })
            {
                bool threw = false;
                try { Windhawk.ParseManifest("{\"tag\":\"windhawk-mods-1\",\"mods\":[" + bad + "]}"); } catch { threw = true; }
                Check(threw, "windhawk: an odd manifest is refused: " + bad.Substring(0, Math.Min(60, bad.Length)));
            }
            bool badTag = false;
            try { Windhawk.ParseManifest("{\"tag\":\"v1.0.0\",\"mods\":[" + goodMod + "]}"); } catch { badTag = true; }
            Check(badTag, "windhawk: a manifest tag must be windhawk-mods-…");

            var kinds = Windhawk.ThemeValues("{\"a\":true,\"b\":false,\"c\":7,\"d\":\"x\"}");
            Check(kinds.Count == 4 && kinds[0].Type == 4 && BitConverter.ToInt32(kinds[0].Data, 0) == 1 && BitConverter.ToInt32(kinds[1].Data, 0) == 0 && BitConverter.ToInt32(kinds[2].Data, 0) == 7 && kinds[3].Type == 1, "windhawk: true/false and numbers are DWORD 1/0/n");
            foreach (string bad in new string[] { "{\"a\":1.5}", "{\"a\":null}", "{\"a\":{}}", "{\"a\":[1]}", "{\"a\":-1}" })
            {
                bool threw = false;
                try { Windhawk.ThemeValues(bad); } catch { threw = true; }
                Check(threw, "windhawk: a theme with an odd value is refused: " + bad);
            }

            // windhawk.ini: только установленный Windhawk 1.7 с настройками в HKLM\SOFTWARE\Windhawk
            string engine;
            Check(Windhawk.Check(ini) == Windhawk.Done && Windhawk.CheckEngine(ini, out engine) == Windhawk.Done && engine == "1.7.3", "windhawk: the usual installed Windhawk 1.7 is accepted");
            Check(Windhawk.Check(ini.Replace("Portable=0", "Portable=1")) == Windhawk.Portable, "windhawk: a portable Windhawk is refused");
            Check(Windhawk.Check(ini.Replace("HKLM\\SOFTWARE\\Windhawk", "HKCU\\Software\\Elsewhere")) == Windhawk.OtherKey, "windhawk: another registry key in windhawk.ini is refused");
            Check(Windhawk.Check("[Storage]\r\nPortable=0\r\n") == Windhawk.OtherKey && Windhawk.Check("[Other]\r\nPortable=0\r\nRegistryKey=HKLM\\SOFTWARE\\Windhawk\r\n") == Windhawk.Portable, "windhawk: the key must be stated in [Storage]");
            Check(Windhawk.Check(ini.Replace("HKLM\\SOFTWARE\\Windhawk", "hklm\\software\\windhawk")) == Windhawk.Done, "windhawk: the key is compared without case");
            Check(Windhawk.CheckEngine(ini.Replace("1.7.3", "2.0.1"), out engine) == Windhawk.OtherEngine && engine == "2.0.1", "windhawk: Windhawk 2 is not supported yet");
            Check(Windhawk.CheckEngine(ini.Replace("1.7.3", "1.6.0"), out engine) == Windhawk.OtherEngine && Windhawk.CheckEngine("[Storage]\r\nPortable=0\r\n", out engine) == Windhawk.OtherEngine && engine == null, "windhawk: an older or unknown engine is not supported");

            // Время смены настроек растёт всегда
            Check(Windhawk.NextTime(null, 100) == 100 && Windhawk.NextTime(500, 100) == 501 && Windhawk.NextTime(99, 100) == 100 && Windhawk.NextTime(100, 100) == 101, "windhawk: SettingsChangeTime grows");
            Check(Windhawk.NextTime(null, 0x80000005L) == 5, "windhawk: SettingsChangeTime is the unix time masked to 31 bits");
            Check(Windhawk.Elevated(new string[] { "--windhawk", "bogus" }) == Windhawk.BadArgs && Windhawk.Elevated(new string[] { "--windhawk", "install" }) == Windhawk.BadArgs
                && Windhawk.Elevated(new string[] { "--windhawk", "restore", "x" }) == Windhawk.BadArgs && Windhawk.Elevated(new string[] { "--windhawk", "install", "relative" }) == Windhawk.BadArgs
                && Windhawk.Elevated(new string[] { "x", "--windhawk", "restore" }) == Windhawk.BadArgs && Windhawk.Run("bogus", null) == Windhawk.BadArgs, "windhawk: an unknown action does nothing");
            // Помощник принимает только ключ действия от core.txt: Guid ровно как core.txt его пишет, и только когда события
            // с этим ключом уже есть (их создаёт core.txt). Прежние «--windhawk restore» и «install папка» — отказ
            {
                string key = Guid.NewGuid().ToString("N");
                Check(Windhawk.Key(key) == key && Windhawk.Key(key.ToUpperInvariant()) == null && Windhawk.Key(new Guid(key).ToString("D")) == null && Windhawk.Key("{" + key + "}") == null
                    && Windhawk.Key(key + " ") == null && Windhawk.Key("") == null && Windhawk.Key(null) == null, "windhawk: the action key is exactly 32 lower-case hex digits");
                Check(Windhawk.Elevated(new string[] { "--windhawk", "restore" }) == Windhawk.BadArgs && Windhawk.Elevated(new string[] { "--windhawk", "install", System.IO.Path.GetTempPath() }) == Windhawk.BadArgs
                    && Windhawk.Elevated(new string[] { "--windhawk", "restore", key.ToUpperInvariant() }) == Windhawk.BadArgs && Windhawk.Elevated(new string[] { "--windhawk", "restore", key, "x" }) == Windhawk.BadArgs,
                    "windhawk: the helper refuses the old arguments and a key in another form");
                Check(Windhawk.Elevated(new string[] { "--windhawk", "restore", key }) == Windhawk.BadArgs && Windhawk.Elevated(new string[] { "--windhawk", "install", System.IO.Path.GetTempPath(), key }) == Windhawk.BadArgs,
                    "windhawk: a well-formed key without core.txt's handshake events — refused before anything is read");
                // Настоящее рукопожатие в одном процессе: core.txt создаёт события, помощник открывает их по ключу
                int keepWaitMs = Windhawk.ExplorerWaitMs;
                var made = new System.Collections.Generic.List<EventWaitHandle>();
                try
                {
                    Windhawk.ExplorerWaitMs = 2000;
                    Func<string, EventWaitHandle[]> core = delegate(string k)
                    {
                        var e = new EventWaitHandle[] { Windhawk.Signal(k, "ready", true), Windhawk.Signal(k, "go", true), Windhawk.Signal(k, "cancel", true) };
                        made.AddRange(e);
                        return e;
                    };
                    var ev = core(key);
                    bool taken = false;
                    try { made.Add(Windhawk.Signal(key, "ready", true)); } catch { taken = true; }
                    Check(taken, "windhawk: core.txt refuses a handshake name that already exists");
                    ev[1].Set();
                    using (var hs = Windhawk.Handshake.Open(key))
                        Check(hs != null && hs.Ready() && ev[0].WaitOne(0), "windhawk: the helper says ready and hears go");
                    string key2 = Guid.NewGuid().ToString("N");
                    var ev2 = core(key2);
                    ev2[1].Set(); ev2[2].Set();
                    using (var hs = Windhawk.Handshake.Open(key2))
                        Check(hs != null && !hs.Ready(), "windhawk: cancel wins over go");
                    string key3 = Guid.NewGuid().ToString("N");
                    core(key3);
                    Windhawk.ExplorerWaitMs = 50;
                    var quiet = System.Diagnostics.Stopwatch.StartNew();
                    using (var hs = Windhawk.Handshake.Open(key3))
                        Check(hs != null && !hs.Ready() && quiet.ElapsedMilliseconds >= 40, "windhawk: no answer from core.txt — the helper gives up (nothing is written)");
                }
                finally
                {
                    Windhawk.ExplorerWaitMs = keepWaitMs;
                    foreach (var e in made) e.Close();
                }
            }

            Func<System.Collections.Generic.List<Windhawk.RegVal>, System.Collections.Generic.List<Windhawk.RegVal>, bool> sameRaw = delegate(System.Collections.Generic.List<Windhawk.RegVal> a, System.Collections.Generic.List<Windhawk.RegVal> b)
            {
                if (a == null || b == null || a.Count != b.Count) return false;
                foreach (var x in a)
                {
                    var y = b.Find(delegate(Windhawk.RegVal v) { return v.Name == x.Name; });
                    if (y == null || y.Type != x.Type || Convert.ToBase64String(y.Data) != Convert.ToBase64String(x.Data)) return false;
                }
                return true;
            };
            Func<string, Microsoft.Win32.RegistryKey> mod = delegate(string id) { return hkcu.OpenSubKey(modsPath + @"\" + id, true); };
            Func<string, System.Collections.Generic.List<Windhawk.RegVal>> settingsOf = delegate(string id)
            {
                using (var k = hkcu.OpenSubKey(modsPath + @"\" + id + @"\Settings")) return k == null ? null : Windhawk.ReadAll(k);
            };
            Func<string, string, object> valueOf = delegate(string id, string name) { using (var k = mod(id)) return k == null ? null : k.GetValue(name); };
            Func<string, string, object> setting = delegate(string id, string name) { using (var k = hkcu.OpenSubKey(modsPath + @"\" + id + @"\Settings")) return k == null ? null : k.GetValue(name); };
            // Весь ключ с подключами — строкой, байт в байт
            Func<string, string> dump = null;
            dump = delegate(string path)
            {
                using (var k = hkcu.OpenSubKey(path))
                {
                    if (k == null) return "-";
                    var sb = new System.Text.StringBuilder();
                    var vals = Windhawk.ReadAll(k);
                    vals.Sort(delegate(Windhawk.RegVal a, Windhawk.RegVal b) { return string.CompareOrdinal(a.Name, b.Name); });
                    foreach (var v in vals) sb.Append(v.Name).Append(':').Append(v.Type).Append(':').Append(Convert.ToBase64String(v.Data)).Append(';');
                    var subs = k.GetSubKeyNames();
                    Array.Sort(subs, StringComparer.Ordinal);
                    foreach (string s in subs) sb.Append('[').Append(s).Append(']').Append(dump(path + @"\" + s));
                    return sb.ToString();
                }
            };
            // Все файлы папки данных Windhawk с их суммами
            Func<string> files = delegate
            {
                if (!System.IO.Directory.Exists(whData)) return "";
                var list = new System.Collections.Generic.List<string>();
                foreach (string f in System.IO.Directory.GetFiles(whData, "*", System.IO.SearchOption.AllDirectories))
                    list.Add(f.Substring(whData.Length) + "=" + Windhawk.Sha(System.IO.File.ReadAllBytes(f)));
                list.Sort(StringComparer.Ordinal);
                return string.Join("\n", list.ToArray());
            };
            Func<int, int, byte[]> blob = delegate(int seed, int n) { var b = new byte[n]; new Random(seed).NextBytes(b); return b; };
            // «Релиз»: файлы в папке загрузки и манифест к ним; у «оформления» версия и содержимое dll — свои
            Func<string, int, string> release = delegate(string styleVersion, int seed)
            {
                System.IO.Directory.CreateDirectory(dl);
                Func<string, byte[], string> asset = delegate(string name, byte[] b)
                {
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dl, name), b);
                    return "{\"asset\":\"" + name + "\",\"sha256\":\"" + Windhawk.Sha(b) + "\",\"size\":" + b.Length + "}";
                };
                return "{\"tag\":\"windhawk-mods-test\",\"mods\":["
                    + "{\"id\":\"" + style + "\",\"version\":\"" + styleVersion + "\",\"name\":\"dev.txt — оформление\",\"include\":\"explorer.exe|SndVol.exe\",\"exclude\":\"\",\"architecture\":\"x86-64\","
                    + "\"source\":" + asset("devtxt-style-" + styleVersion + ".wh.cpp", System.Text.Encoding.UTF8.GetBytes("// style " + styleVersion)) + ","
                    + "\"dll\":{\"64\":" + asset("devtxt-style-" + styleVersion + "-x64.dll", blob(seed, 3000)) + "}},"
                    + "{\"id\":\"" + apps + "\",\"version\":\"1.0.0\",\"name\":\"dev.txt — программы\",\"include\":\"*\",\"exclude\":\"conhost.exe|*\\\\UI\\\\VSCodium.exe\",\"architecture\":\"\","
                    + "\"source\":" + asset("devtxt-apps-1.0.0.wh.cpp", System.Text.Encoding.UTF8.GetBytes("// apps")) + ","
                    + "\"dll\":{\"32\":" + asset("devtxt-apps-1.0.0-x86.dll", blob(102, 1900)) + ",\"64\":" + asset("devtxt-apps-1.0.0-x64.dll", blob(101, 2000)) + "}}]}";
            };
            Func<string, string, string> dllPath = delegate(string arch, string name) { return System.IO.Path.Combine(whData, "Engine", "Mods", arch, name); };
            Func<string, string> sourcePath = delegate(string id) { return System.IO.Path.Combine(whData, "ModsSource", id + ".wh.cpp"); };
            Func<string, string> libOf = delegate(string id) { return valueOf(id, "LibraryFileName") as string; };
            Func<string, OurMod> our = delegate(string id) { return Windhawk.Read().Ours.Find(delegate(OurMod m) { return m.Id == id; }); };
            Func<string, bool> disabled = delegate(string id) { object v = valueOf(id, "Disabled"); return v is int && (int)v != 0; };
            // В журнале записей: номер первой и последней записи, касающейся мода id
            Func<System.Collections.Generic.List<string>, string, int> firstOf = delegate(System.Collections.Generic.List<string> tr, string id) { return tr.FindIndex(delegate(string s) { return s.EndsWith(" " + id) || s.Contains(" " + id + " "); }); };
            Func<System.Collections.Generic.List<string>, string, int> lastOf = delegate(System.Collections.Generic.List<string> tr, string id) { return tr.FindLastIndex(delegate(string s) { return s.EndsWith(" " + id) || s.Contains(" " + id + " "); }); };

            var keepFetch = Windhawk.Fetch; var keepStop = Windhawk.StopExplorer; var keepElevate = Windhawk.Elevate; var keepStart = Windhawk.StartExplorer; var keepUp = Windhawk.ExplorerRunning;
            var keepShellUp = Windhawk.ShellUp; var keepLaunched = Windhawk.LaunchedAlive;
            int keepWait = Windhawk.ExplorerWaitMs, keepQuiet = Windhawk.ExplorerQuietMs, keepPoll = Windhawk.ExplorerPollMs;
            int keepReady = Windhawk.ReadyMs, keepHelper = Windhawk.HelperMs, keepCancel = Windhawk.CancelMs, keepRise = Windhawk.ShellRiseMs, keepLogin = Windhawk.ShellLoginMs, keepShellPoll = Windhawk.ShellPollMs;
            int keepGiveUp = Windhawk.ShellGiveUpMs;
            var fakeRelease = new ManualResetEvent(false);   // отпускает подменного помощника, который молчит или завис
            System.IO.FileStream busy = null;
            try
            {
                // Помощник не ждёт ухода Проводника: подменный ExplorerRunning отвечает сразу (ожидание проверяется отдельно)
                Windhawk.ExplorerWaitMs = 0; Windhawk.ExplorerQuietMs = 0;
                Windhawk.InstallOverride = inst;
                Windhawk.DataOverride = data;
                Windhawk.RegOverride = regPath;
                bool explorerUp = false;
                Windhawk.ExplorerRunning = delegate { return explorerUp; };
                Windhawk.ManifestOverride = release("1.1.1", 1);
                Check(Windhawk.BackupFile.StartsWith(tmp, StringComparison.OrdinalIgnoreCase), "windhawk: the checks keep the backup in a temp folder");

                // Нет Windhawk
                Check(!Windhawk.Read().Found && Windhawk.Install(dl) == Windhawk.NoWindhawk && Windhawk.Restore() == Windhawk.NoWindhawk, "windhawk: no Windhawk — says so and writes nothing");
                System.IO.Directory.CreateDirectory(inst);
                // Переносной, с другим ключом и Windhawk 2: отказ ещё до реестра
                System.IO.File.WriteAllText(System.IO.Path.Combine(inst, "windhawk.ini"), ini.Replace("Portable=0", "Portable=1"));
                var portable = Windhawk.Read();
                Check(portable.Found && portable.Problem == Windhawk.PortableText && !portable.Usable && Windhawk.Install(dl) == Windhawk.Portable && Windhawk.Restore() == Windhawk.Portable, "windhawk: a portable Windhawk is not supported yet");
                System.IO.File.WriteAllText(System.IO.Path.Combine(inst, "windhawk.ini"), ini.Replace("HKLM\\SOFTWARE\\Windhawk", "HKCU\\Software\\Elsewhere"));
                Check(Windhawk.Install(dl) == Windhawk.OtherKey && Windhawk.Restore() == Windhawk.OtherKey && Windhawk.Read().Problem == Windhawk.OtherKeyText, "windhawk: another registry key — refused");
                System.IO.File.WriteAllText(System.IO.Path.Combine(inst, "windhawk.ini"), ini.Replace("1.7.3", "2.0.1"));
                Check(Windhawk.Install(dl) == Windhawk.OtherEngine && Windhawk.Read().Problem == Windhawk.EngineText("2.0.1"), "windhawk: Windhawk 2 — refused, the section says so");
                Check(hkcu.OpenSubKey(regPath) == null && !System.IO.Directory.Exists(data) && !System.IO.Directory.Exists(whData), "windhawk: a refusal touches neither the registry nor any folder");
                System.IO.File.WriteAllText(System.IO.Path.Combine(inst, "windhawk.ini"), ini);

                // Как у человека до установки: оригиналы включены и со своими настройками, «Пуск» уже выключен, центра
                // уведомлений нет, у размеров файлов нет даже Disabled; чужой мод smena со своей dll
                Action<string, int?> original = delegate(string id, int? off)
                {
                    using (var k = hkcu.CreateSubKey(modsPath + @"\" + id))
                    {
                        if (off.HasValue) k.SetValue("Disabled", off.Value, DW);
                        k.SetValue("LibraryFileName", id + "_1.0_123456.dll");
                        k.SetValue("SettingsChangeTime", 0x60000000, DW);
                    }
                };
                original(taskbar, 0); original(start, 1); original(explorerStyler, 0); original(volume, 0); original(dark, 0); original(sizes, null);
                using (var s = hkcu.CreateSubKey(modsPath + @"\" + taskbar + @"\Settings")) { s.SetValue("theme", "Mine"); s.SetValue("controlStyles[0].target", "x"); }
                using (var s = hkcu.CreateSubKey(modsPath + @"\" + start + @"\Settings")) s.SetValue("theme", "TranslucentStartMenu");
                using (var s = hkcu.CreateSubKey(modsPath + @"\" + volume + @"\Settings")) { s.SetValue("volumeChangeStep", 5, DW); s.SetValue("scrollArea", "notificationArea"); }
                using (var s = hkcu.CreateSubKey(modsPath + @"\" + dark + @"\Settings")) { s.SetValue("AppMode", "ForceDark"); s.SetValue("TranslucentFlyoutsFix", 0, DW); }
                using (var s = hkcu.CreateSubKey(modsPath + @"\" + sizes + @"\Settings")) { s.SetValue("disableKbOnlySizes", "1"); s.SetValue("useIecTerms", 1, DW); }
                using (var k = hkcu.CreateSubKey(modsPath + @"\" + smena))
                {
                    k.SetValue("Disabled", 0, DW);
                    k.SetValue("LibraryFileName", smena + "_1.0.0_111138.dll");
                    using (var s = k.CreateSubKey("Settings")) s.SetValue("mode", "list");
                }
                foreach (string arch in new string[] { "32", "64" })
                {
                    System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dllPath(arch, "x")));
                    System.IO.File.WriteAllBytes(dllPath(arch, smena + "_1.0.0_111138.dll"), blob(7, 100));
                    System.IO.File.WriteAllBytes(dllPath(arch, "windhawk-mod-shim.dll"), blob(8, 100));
                }
                string before = dump(modsPath), filesBefore = files(), smenaBefore = dump(modsPath + @"\" + smena);

                var fresh = Windhawk.Read();
                Check(fresh.Usable && fresh.Ours.Count == 2 && fresh.Ours.TrueForAll(delegate(OurMod m) { return m.Look == OurLook.Missing && m.Latest != null; }) && fresh.CanInstall && !fresh.AnyInstalled && !fresh.Backup, "windhawk: before installing — both mods are missing");
                Check(fresh.OriginalsOn.Count == 5 && fresh.OriginalsOn.Contains("Dark mode context menus") && !fresh.OriginalsOn.Contains("Windows 11 Start Menu Styler"), "windhawk: the enabled originals are listed (no Disabled means enabled)");

                // Глобальные правила движка (Engine\Settings): читаются, но никогда не пишутся
                Check(!fresh.ShellOnly && fresh.Missing.Count == 0, "windhawk: no Engine\\Settings — not shell-only, nothing missing");
                string engPath = regPath + @"\Engine\Settings";
                Action<string, string> setEngine = delegate(string include, string exclude)
                {
                    using (var k = hkcu.CreateSubKey(engPath))
                    {
                        if (include != null) k.SetValue("Include", include); else k.DeleteValue("Include", false);
                        if (exclude != null) k.SetValue("Exclude", exclude); else k.DeleteValue("Exclude", false);
                    }
                };
                setEngine(null, "");
                Check(!Windhawk.Read().ShellOnly, "windhawk: an empty global Exclude — not shell-only");
                setEngine("explorer.exe", " Foo.exe | * ");
                var shell = Windhawk.Read();
                Check(shell.ShellOnly && shell.Missing.Count == 1 && shell.Missing[0] == "SndVol.exe", "windhawk: '*' among other global Exclude items — shell-only; the process missing from Include is named");
                setEngine("EXPLORER.exe|sndvol.EXE", "*");
                shell = Windhawk.Read();
                Check(shell.ShellOnly && shell.Missing.Count == 0, "windhawk: Include covers the style mod's processes (any case) — nothing missing");
                setEngine("explorer.exe", "foo.exe|*");
                var shellFoo = Windhawk.Read();
                Check(shellFoo.ShellOnly && shellFoo.Sig() != shell.Sig(), "windhawk: 'foo.exe|*' — shell-only, and the section signature sees the change");
                setEngine("explorer.exe|SndVol.exe", "*");
                string engineBefore = dump(engPath);

                // Отказы без единой записи — ещё до «готов» (ready не зовётся, Проводник никто не тронет): файл подменён
                // или пропал, манифест испорчен, возвращать нечего
                int readyAsked = 0;
                Func<bool> goNow = delegate { readyAsked++; return true; };
                string x86 = System.IO.Path.Combine(dl, "devtxt-apps-1.0.0-x86.dll");
                byte[] good = System.IO.File.ReadAllBytes(x86), forged = (byte[])good.Clone();
                forged[10] ^= 1;
                System.IO.File.WriteAllBytes(x86, forged);
                Check(Windhawk.Install(dl, goNow) == Windhawk.BadFile, "windhawk: a file with another SHA-256 is refused");
                System.IO.File.Delete(x86);
                Check(Windhawk.Install(dl, goNow) == Windhawk.BadFile, "windhawk: a missing file is refused");
                System.IO.File.WriteAllBytes(x86, good);
                string manifest = Windhawk.ManifestOverride;
                Windhawk.ManifestOverride = "{}";
                Check(Windhawk.Install(dl, goNow) == Windhawk.BadManifest, "windhawk: a broken manifest is refused");
                Windhawk.ManifestOverride = manifest;
                Check(Windhawk.Restore(goNow) == Windhawk.NoBackup, "windhawk: nothing to restore — refused");
                Check(readyAsked == 0 && dump(modsPath) == before && files() == filesBefore && !System.IO.File.Exists(Windhawk.BackupFile) && !System.IO.Directory.Exists(data), "windhawk: a refused install changes nothing at all and never says ready (Explorer is left alone)");
                // Всё проверено и сказано «готов», а core.txt ответил «отмена» (Проводник не остановился) или после «пиши»
                // Проводник снова на месте (страховка): ни одной записи — разве что пустая запертая папка резерва
                Check(Windhawk.Install(dl, delegate { readyAsked++; return false; }) == Windhawk.ExplorerUp && readyAsked == 1, "windhawk: ready, then cancel — nothing is installed");
                explorerUp = true;
                Check(Windhawk.Install(dl) == Windhawk.ExplorerUp, "windhawk: go, but Explorer is up again — nothing is installed");
                explorerUp = false;
                Check(dump(modsPath) == before && files() == filesBefore && !System.IO.File.Exists(Windhawk.BackupFile) && System.IO.Directory.GetFileSystemEntries(Windhawk.DataDir).Length == 0, "windhawk: ready without a go changes nothing");

                // Установка с нуля
                Windhawk.Trace = new System.Collections.Generic.List<string>();
                Check(Windhawk.Install(dl) == Windhawk.Done, "windhawk: install");
                var tr = Windhawk.Trace;
                Windhawk.Trace = null;
                Check(disabled(taskbar) && disabled(start) && disabled(explorerStyler) && disabled(volume) && disabled(dark) && disabled(sizes) && hkcu.OpenSubKey(modsPath + @"\" + notif) == null, "windhawk: every original present is disabled, the missing one is not created");
                Check(dump(modsPath + @"\" + smena) == smenaBefore && System.IO.File.Exists(dllPath("64", smena + "_1.0.0_111138.dll")) && System.IO.File.Exists(dllPath("32", "windhawk-mod-shim.dll")), "windhawk: a foreign mod and its files are untouched");
                string styleLib = libOf(style), appsLib = libOf(apps);
                Check(styleLib != null && System.Text.RegularExpressions.Regex.IsMatch(styleLib, @"^local@devtxt-style_1\.1\.1_\d{6}\.dll$") && appsLib != null && System.Text.RegularExpressions.Regex.IsMatch(appsLib, @"^local@devtxt-apps_1\.0\.0_\d{6}\.dll$"), "windhawk: dll names are <id>_<version>_<6 digits>.dll, like Windhawk's");
                Check(styleLib != null && Windhawk.Sha(System.IO.File.ReadAllBytes(dllPath("64", styleLib))) == Windhawk.Sha(blob(1, 3000)) && !System.IO.File.Exists(dllPath("32", styleLib)), "windhawk: devtxt-style is written to Mods\\64 only, byte for byte");
                Check(appsLib != null && Windhawk.Sha(System.IO.File.ReadAllBytes(dllPath("64", appsLib))) == Windhawk.Sha(blob(101, 2000)) && Windhawk.Sha(System.IO.File.ReadAllBytes(dllPath("32", appsLib))) == Windhawk.Sha(blob(102, 1900)), "windhawk: devtxt-apps is written to Mods\\32 and Mods\\64 under one name");
                Check(System.IO.File.ReadAllText(sourcePath(style)) == "// style 1.1.1" && System.IO.File.ReadAllText(sourcePath(apps)) == "// apps", "windhawk: the sources go to ModsSource\\<id>.wh.cpp");
                bool inherited = styleLib != null;
                if (inherited)
                {
                    var acl = new System.IO.FileInfo(dllPath("64", styleLib)).GetAccessControl();
                    if (acl.AreAccessRulesProtected) inherited = false;
                    foreach (System.Security.AccessControl.FileSystemAccessRule r in acl.GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier))) if (!r.IsInherited) inherited = false;
                }
                Check(inherited, "windhawk: a new dll inherits the folder's permissions");
                Check((string)valueOf(style, "Version") == "1.1.1" && (string)valueOf(style, "Include") == "explorer.exe|SndVol.exe" && (string)valueOf(style, "Exclude") == "" && (string)valueOf(style, "Architecture") == "x86-64"
                    && (string)valueOf(apps, "Exclude") == "conhost.exe|*\\UI\\VSCodium.exe" && (string)valueOf(apps, "Architecture") == "" && (string)valueOf(apps, "Include") == "*", "windhawk: Version, Include, Exclude and Architecture are the manifest's");
                Check(!disabled(style) && !disabled(apps) && valueOf(style, "SettingsChangeTime") is int && valueOf(apps, "SettingsChangeTime") is int, "windhawk: both mods are enabled and have a SettingsChangeTime");
                var expectStyle = Windhawk.Theme("devtxt-style.json");
                expectStyle.Add(new Windhawk.RegVal { Name = "volume.volumeChangeStep", Type = 4, Data = BitConverter.GetBytes(5) });
                expectStyle.Add(new Windhawk.RegVal { Name = "volume.scrollArea", Type = 1, Data = System.Text.Encoding.Unicode.GetBytes("notificationArea\0") });
                Check(sameRaw(settingsOf(style), expectStyle), "windhawk: devtxt-style gets the theme plus the volume settings moved from taskbar-volume-control");
                var appsSet = settingsOf(apps);
                Check((string)setting(apps, "darkMenus.AppMode") == "ForceDark" && setting(apps, "darkMenus.TranslucentFlyoutsFix") is int && (string)setting(apps, "fileSizes.disableKbOnlySizes") == "1" && (int)setting(apps, "fileSizes.useIecTerms") == 1,
                    "windhawk: devtxt-apps gets the dark-menus and file-sizes settings with prefixes and types");
                Check(appsSet != null && Windhawk.Theme("devtxt-apps.json").TrueForAll(delegate(Windhawk.RegVal d) { return appsSet.Exists(delegate(Windhawk.RegVal v) { return v.Name == d.Name; }); }) && setting(apps, "darkMenus.enabled") is int, "windhawk: devtxt-apps has every default setting");
                int backupAt = tr.IndexOf("backup");
                Check(backupAt >= 0 && backupAt < tr.FindIndex(delegate(string s) { return s.StartsWith("off "); }), "windhawk: the backup is written before the registry");
                int lastOriginalOff = tr.FindLastIndex(delegate(string s) { return s.StartsWith("off ") && !s.Contains("devtxt"); });
                foreach (string id in new string[] { style, apps })
                {
                    int on = tr.IndexOf("on " + id), set = tr.FindLastIndex(delegate(string s) { return s.StartsWith("set " + id + " "); });
                    Check(on >= 0 && on == lastOf(tr, id) && tr.IndexOf("time " + id) > set && on > tr.IndexOf("time " + id), "windhawk: settings, then SettingsChangeTime, then Disabled=0 last for " + id);
                    Check(tr.IndexOf("off " + id) == firstOf(tr, id) && tr.IndexOf("off " + id) > lastOriginalOff, "windhawk: " + id + " is written disabled, after the originals are off");
                }
                Check(tr.Contains("off " + taskbar) && !tr.Contains("off " + start), "windhawk: an original already off is not rewritten");
                string backupText = System.IO.File.ReadAllText(Windhawk.BackupFile);
                var saved = Windhawk.ParseBackup(backupText);
                Check(!Windhawk.IsLegacy(backupText) && saved.Originals.Count == 7 && saved.Ours.Count == 2 && !saved.Originals[notif].Present && saved.Originals[taskbar].Present && !saved.Ours[style].Present && !saved.Ours[apps].Present, "windhawk: the backup knows all seven originals and both mods");
                Check(saved.Originals[taskbar].HadSettings && saved.Originals[taskbar].Settings.Count == 2 && saved.Originals[taskbar].Values.Exists(delegate(Windhawk.RegVal v) { return v.Name == "Disabled" && BitConverter.ToInt32(v.Data, 0) == 0; }), "windhawk: the backup keeps an original's Disabled and settings");
                Check(Windhawk.IsLocked(Windhawk.DataDir) && Windhawk.IsLocked(System.IO.Path.GetDirectoryName(Windhawk.DataDir)), "windhawk: the backup folder is writable only by administrators and the system");
                var installed = Windhawk.Read();
                Check(installed.Ours.TrueForAll(delegate(OurMod m) { return m.Look == OurLook.Current; }) && installed.OriginalsOn.Count == 0 && installed.Backup && !installed.Legacy && !installed.CanInstall && Windhawk.LookText(installed.Ours[0]) == "версия 1.1.1", "windhawk: after installing — both current, nothing to do");

                Check(dump(engPath) == engineBefore && installed.ShellOnly && installed.Missing.Count == 0, "windhawk: installing leaves Engine\\Settings as it was");

                // Повторная установка той же версии: ни одной записи
                string afterInstall = dump(modsPath), filesAfter = files();
                Windhawk.Trace = new System.Collections.Generic.List<string>();
                readyAsked = 0;
                Check(Windhawk.Install(dl, goNow) == Windhawk.Done && readyAsked == 0 && Windhawk.Trace.Count == 0 && dump(modsPath) == afterInstall && files() == filesAfter && System.IO.File.ReadAllText(Windhawk.BackupFile) == backupText, "windhawk: installing the same version again changes nothing and never says ready (Explorer is left alone)");
                Windhawk.Trace = null;

                // Человек поменял своё: тему (её часть вернётся), свою часть и громкость (останутся), настройку «программ»
                using (var s = hkcu.OpenSubKey(modsPath + @"\" + style + @"\Settings", true))
                {
                    s.SetValue("taskbar.styleConstants[0]", "dtBg=#000000");
                    s.SetValue("taskbar.styleConstants[99]", "tail");
                    s.SetValue("explorer.mine", "keep");
                    s.SetValue("volume.volumeChangeStep", 7, DW);
                }
                using (var s = hkcu.OpenSubKey(modsPath + @"\" + apps + @"\Settings", true)) s.SetValue("darkMenus.AppMode", "AllowDark2");
                Check(our(style).Look == OurLook.Newer && Windhawk.LookText(our(style)) == "есть новое оформление" && Windhawk.Read().CanInstall, "windhawk: a theme that differs from core.txt's offers an update");

                // Обновление: новая dll «оформления», прежнюю держит процесс; ещё более старая не занята
                Windhawk.ManifestOverride = release("1.1.2", 2);
                var newer = our(style);
                Check(newer.Look == OurLook.Newer && Windhawk.LookText(newer) == "есть версия 1.1.2" && our(apps).Look == OurLook.Current, "windhawk: a newer version in the manifest is offered");
                busy = new System.IO.FileStream(dllPath("64", styleLib), System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.Read);
                System.IO.File.WriteAllBytes(dllPath("64", style + "_1.0.0_123456.dll"), blob(9, 10));
                Windhawk.Trace = new System.Collections.Generic.List<string>();
                Check(Windhawk.Install(dl) == Windhawk.Done, "windhawk: update");
                tr = Windhawk.Trace;
                Windhawk.Trace = null;
                string styleLib2 = libOf(style);
                Check(styleLib2 != null && styleLib2 != styleLib && styleLib2.Contains("_1.1.2_") && Windhawk.Sha(System.IO.File.ReadAllBytes(dllPath("64", styleLib2))) == Windhawk.Sha(blob(2, 3000)) && (string)valueOf(style, "Version") == "1.1.2", "windhawk: the update writes a new dll under a new name");
                Check(System.IO.File.Exists(dllPath("64", styleLib)) && !System.IO.File.Exists(dllPath("64", style + "_1.0.0_123456.dll")), "windhawk: the busy old dll stays, an unused one is removed");
                Check(System.IO.File.ReadAllText(sourcePath(style)) == "// style 1.1.2", "windhawk: the source is updated");
                Check((string)setting(style, "taskbar.styleConstants[0]") == "dtBg=#202020" && setting(style, "taskbar.styleConstants[99]") == null && (string)setting(style, "explorer.mine") == "keep" && (int)setting(style, "volume.volumeChangeStep") == 7, "windhawk: the update brings the theme back and keeps everything else");
                Check((string)setting(apps, "darkMenus.AppMode") == "AllowDark2" && libOf(apps) == appsLib && firstOf(tr, apps) < 0, "windhawk: devtxt-apps is left alone, settings kept");
                Check(tr.IndexOf("off " + style) >= 0 && tr.IndexOf("off " + style) < tr.FindIndex(delegate(string s) { return s.StartsWith("dll " + style); }) && tr.IndexOf("on " + style) == lastOf(tr, style), "windhawk: the mod is off while its dll changes and on last");
                Check(System.IO.File.ReadAllText(Windhawk.BackupFile) == backupText, "windhawk: the update leaves the backup alone");
                busy.Dispose(); busy = null;

                // Оригинал включили снова: установка только выключает его
                using (var k = mod(dark)) k.SetValue("Disabled", 0, DW);
                var again = Windhawk.Read();
                Check(again.CanInstall && again.OriginalsOn.Count == 1 && again.Ours.TrueForAll(delegate(OurMod m) { return m.Look == OurLook.Current; }), "windhawk: an original enabled again asks for an install");
                Windhawk.Trace = new System.Collections.Generic.List<string>();
                Check(Windhawk.Install(dl) == Windhawk.Done && Windhawk.Trace.Count >= 1 && Windhawk.Trace[0] == "off " + dark && !Windhawk.Trace.Exists(delegate(string s) { return s.Contains("devtxt-style") && !s.StartsWith("busy") && !s.StartsWith("removed"); }), "windhawk: only the original is switched off");
                Windhawk.Trace = null;

                // Вернуть как было: при работающем Проводнике — нет; потом всё байт в байт, наши файлы убраны
                string modsNow = dump(modsPath);
                explorerUp = true;
                Check(Windhawk.Restore() == Windhawk.ExplorerUp && System.IO.File.Exists(Windhawk.BackupFile), "windhawk: no restore with Explorer running");
                explorerUp = false;
                Check(Windhawk.Restore(delegate { return false; }) == Windhawk.ExplorerUp && System.IO.File.Exists(Windhawk.BackupFile) && dump(modsPath) == modsNow, "windhawk: restore cancelled after ready changes nothing");
                Check(Windhawk.Restore() == Windhawk.Done, "windhawk: restore");
                Check(dump(modsPath) == before, "windhawk: restore brings the registry back byte for byte");
                Check(files() == filesBefore, "windhawk: restore removes our dll and sources, other files stay");
                Check(!System.IO.File.Exists(Windhawk.BackupFile) && !Windhawk.Read().Backup && Windhawk.Restore() == Windhawk.NoBackup, "windhawk: after restoring the backup is gone");

                // Резерв 0.10: «Вернуть как было» возвращает настройки трёх оформителей, как в 0.10
                Func<string, System.Collections.Generic.List<Windhawk.RegVal>> raw = delegate(string text) { return new System.Collections.Generic.List<Windhawk.RegVal> { new Windhawk.RegVal { Name = "theme", Type = 1, Data = System.Text.Encoding.Unicode.GetBytes(text + "\0") } }; };
                Action writeLegacy = delegate
                {
                    var legacy = new System.Collections.Generic.Dictionary<string, Windhawk.ModBackup>();
                    legacy[taskbar] = new Windhawk.ModBackup { HadSettings = true, ChangeTime = 5, Values = raw("BeforeDevTxt") };
                    legacy[start] = new Windhawk.ModBackup { HadSettings = false };
                    System.IO.Directory.CreateDirectory(Windhawk.DataDir);
                    System.IO.File.WriteAllText(Windhawk.BackupFile, Windhawk.LegacyJson(legacy));
                };
                writeLegacy();
                var legacyState = Windhawk.Read();
                Check(legacyState.Backup && legacyState.Legacy, "windhawk: a 0.10 backup is recognised");
                Check(Windhawk.Restore() == Windhawk.Done && sameRaw(settingsOf(taskbar), raw("BeforeDevTxt")) && settingsOf(start) == null && !System.IO.File.Exists(Windhawk.BackupFile), "windhawk: a 0.10 backup restores the three stylers as 0.10 did");
                Check(hkcu.OpenSubKey(modsPath + @"\" + style) == null && hkcu.OpenSubKey(modsPath + @"\" + apps) == null, "windhawk: a 0.10 restore does not create our mods");

                // Резерв 0.10 и наш мод, поставленный вручную: установка переносит 0.10 в новый резерв, «как было» —
                // настройки до 0.10, а наш прежний ключ остаётся, только выключенный
                using (var s = hkcu.CreateSubKey(modsPath + @"\" + taskbar + @"\Settings")) s.SetValue("theme", "DevTxtFrom010");
                writeLegacy();
                using (var k = hkcu.CreateSubKey(modsPath + @"\" + style))
                {
                    k.SetValue("Disabled", 0, DW);
                    k.SetValue("LibraryFileName", style + "_1.1.0_222222.dll");
                    k.SetValue("Version", "1.1.0");
                    using (var s = k.CreateSubKey("Settings")) s.SetValue("volume.volumeChangeStep", 3, DW);
                }
                System.IO.File.WriteAllBytes(dllPath("64", style + "_1.1.0_222222.dll"), blob(11, 50));
                Check(our(style).Look == OurLook.Newer && our(apps).Look == OurLook.Missing, "windhawk: a hand-installed older mod is seen");
                Windhawk.ManifestOverride = release("1.1.1", 1);
                Check(Windhawk.Install(dl) == Windhawk.Done, "windhawk: install over a 0.10 backup");
                string converted = System.IO.File.ReadAllText(Windhawk.BackupFile);
                var conv = Windhawk.ParseBackup(converted);
                Check(!Windhawk.IsLegacy(converted) && sameRaw(conv.Originals[taskbar].Settings, raw("BeforeDevTxt")) && conv.Ours[style].Present && !conv.Ours[apps].Present, "windhawk: the 0.10 backup becomes the new one, with the settings from before 0.10");
                Check((int)setting(style, "volume.volumeChangeStep") == 3 && libOf(style) != style + "_1.1.0_222222.dll" && !System.IO.File.Exists(dllPath("64", style + "_1.1.0_222222.dll")), "windhawk: a hand-installed mod is updated, its settings kept, its old dll removed");
                string kept = libOf(style), appsNow = libOf(apps);
                Check(Windhawk.Restore() == Windhawk.Done, "windhawk: restore after a 0.10 backup");
                Check(sameRaw(settingsOf(taskbar), raw("BeforeDevTxt")) && valueOf(taskbar, "SettingsChangeTime") is int && (int)valueOf(taskbar, "SettingsChangeTime") > 0x60000000, "windhawk: the stylers get the settings from before 0.10 with a new SettingsChangeTime");
                Check(hkcu.OpenSubKey(modsPath + @"\" + style) != null && disabled(style) && libOf(style) == kept && System.IO.File.Exists(dllPath("64", kept)), "windhawk: our mod that was there before stays, switched off, with its dll");
                Check(hkcu.OpenSubKey(modsPath + @"\" + apps) == null && !System.IO.File.Exists(sourcePath(apps)) && appsNow != null && !System.IO.File.Exists(dllPath("64", appsNow)) && !System.IO.File.Exists(dllPath("32", appsNow)), "windhawk: our mod that was not there before is removed with its files");
                Check(!disabled(taskbar) && disabled(start) && valueOf(sizes, "Disabled") == null && dump(modsPath + @"\" + smena) == smenaBefore, "windhawk: originals get their Disabled back, smena is untouched");

                // Помощник после «пиши»: Проводник уже остановлен, страховка — его не должно быть ни разу за ExplorerQuietMs
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    int look = 0;
                    Windhawk.ExplorerQuietMs = 150; Windhawk.ExplorerPollMs = 10;
                    Windhawk.ExplorerRunning = delegate { look++; return false; };
                    bool gone = Windhawk.ExplorerGone();
                    Check(gone && look >= 2 && clock.ElapsedMilliseconds >= 150 && clock.ElapsedMilliseconds < 3000, "windhawk: after go the helper writes only once Explorer has stayed away for the quiet time");
                    look = 0;
                    Windhawk.ExplorerRunning = delegate { look++; return look >= 3; };   // мелькнул на третьем взгляде
                    Check(!Windhawk.ExplorerGone() && look == 3, "windhawk: Explorer seen even once after go — the helper writes nothing (ExplorerUp)");
                    Windhawk.ExplorerQuietMs = 0; Windhawk.ExplorerPollMs = keepPoll;
                    Windhawk.ExplorerRunning = delegate { return explorerUp; };
                }

                // Обычный core.txt: скачать → запрос Windows → помощник всё проверил и сказал «готов» → остановить Проводник →
                // «пиши» → итог помощника → запустить Проводник, что бы ни случилось. Отказали, помощник не запустился или
                // отказал сам до «готов» — Проводник не тронут. Помощник подменный: те же события, а вместо процесса — поток
                var calls = new System.Collections.Generic.List<string>();
                Action<string> heard = delegate(string s) { lock (calls) calls.Add(s); };
                Func<string> said = delegate { lock (calls) return string.Join(",", calls.ToArray()); };
                // script: refuse — отказ до «готов» с кодом helper; go — «готов», потом «пиши» → wrote и код helper,
                // «отмена» → cancelled и ExplorerUp; silent — молчит и не выходит, пока не отпустят; hang — после «пиши»
                // не выходит, пока не отпустят; slow — то же, но, отпущенный, говорит finished; leave — «готов» и выход
                // с кодом helper, как только отпустит leaveNow (не дождавшись ни «пиши», ни «отмены»)
                string script = "go";
                int helper = Windhawk.Done, notStarted = 0;   // notStarted — помощник не запустился, и это его код
                bool stops = true, stopThrows = false, fetchFails = false, startFails = false, shellComes = true, leaveWhileStopping = false, markedWhileStopping = false;
                bool launchedAlive = false;   // запущенный «нами» explorer.exe ещё жив
                string markText = null;
                Windhawk.Helper lastHelper = null;
                var leaveNow = new ManualResetEvent(false);
                var wroteSeen = new ManualResetEvent(false);   // подменный помощник уже сказал «wrote»
                Windhawk.ReadyMs = 5000; Windhawk.HelperMs = 5000; Windhawk.CancelMs = 5000; Windhawk.ShellRiseMs = 50; Windhawk.ShellPollMs = 5;
                Windhawk.LaunchedAlive = delegate { return launchedAlive; };
                Windhawk.Fetch = delegate { heard("fetch"); if (fetchFails) throw new Exception("Не удалось скачать: нет связи с GitHub"); return dl; };
                Windhawk.StopExplorer = delegate
                {
                    heard("stop");
                    markedWhileStopping = Windhawk.ShellStopped && System.IO.File.Exists(Windhawk.ShellMarker);
                    try { markText = System.IO.File.ReadAllText(Windhawk.ShellMarker); } catch { markText = null; }
                    if (stopThrows) throw new Exception("boom");
                    if (leaveWhileStopping) Windhawk.Leaving = true;   // выход процесса пришёлся на остановку
                    return stops;
                };
                Windhawk.Elevate = delegate(string a)
                {
                    heard("elevate " + a);
                    if (notStarted != 0) return new Windhawk.Helper { Code = notStarted };
                    var exited = new ManualResetEvent(false);
                    int exit = Windhawk.Failed;
                    var h = new Windhawk.Helper
                    {
                        Id = 4242, Exited = exited, ExitCode = delegate { return exit; },
                        Ready = new EventWaitHandle(false, EventResetMode.ManualReset), Go = new EventWaitHandle(false, EventResetMode.ManualReset), Cancel = new EventWaitHandle(false, EventResetMode.ManualReset)
                    };
                    string mode = script;
                    int code = helper;
                    EventWaitHandle ready = h.Ready, go = h.Go, cancel = h.Cancel;
                    new Thread(delegate()
                    {
                        try
                        {
                            if (mode == "refuse") { exit = code; return; }
                            if (mode == "silent") { fakeRelease.WaitOne(); return; }
                            ready.Set();
                            if (mode == "leave") { leaveNow.WaitOne(5000); exit = code; return; }
                            if (WaitHandle.WaitAny(new WaitHandle[] { cancel, go }, 10000) != 1) { heard("cancelled"); exit = Windhawk.ExplorerUp; return; }
                            heard("wrote");
                            wroteSeen.Set();
                            if (mode == "hang" || mode == "slow") fakeRelease.WaitOne();
                            if (mode == "slow") heard("finished");
                            exit = code;
                        }
                        catch { }
                        finally { try { exited.Set(); } catch { } }
                    }) { IsBackground = true }.Start();
                    lastHelper = h;
                    return h;
                };
                Windhawk.StartExplorer = delegate { heard("start"); if (startFails) throw new Exception("explorer.exe не запустился"); };
                Windhawk.ShellUp = delegate { return shellComes; };
                Func<bool> unmarked = delegate { return !Windhawk.ShellStopped && !System.IO.File.Exists(Windhawk.ShellMarker); };
                // Помощник прошлого действия вышел, и его отпустили
                Func<bool> settled = delegate
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    while (Windhawk.HelperBusy && sw.ElapsedMilliseconds < 5000) Thread.Sleep(10);
                    return !Windhawk.HelperBusy;
                };
                string installed2 = "fetch,elevate --windhawk install \"" + dl + "\"";
                Check(Windhawk.ShellMarker.StartsWith(System.IO.Path.GetTempPath(), StringComparison.OrdinalIgnoreCase) && System.IO.Path.GetFileName(Windhawk.ShellMarker) == "explorer-stopped", "windhawk: the checks keep the Explorer marker in a temp folder");
                var stages = new System.Collections.Generic.List<string>();
                Check(Windhawk.Run("install", delegate(string s) { stages.Add(s); }) == Windhawk.Done && said() == installed2 + ",stop,wrote,start"
                    && string.Join("|", stages.ToArray()) == "Скачиваю моды…|Жду разрешения Windows…|Останавливаю Проводник…|Ставлю моды…|Запускаю Проводник…", "windhawk: install downloads, asks Windows, waits for the helper's ready, and only then stops Explorer, says go and starts Explorer");
                Check(markedWhileStopping && markText != null && markText.Contains(" helper 4242") && unmarked() && !Windhawk.ShellStillDown(), "windhawk: Explorer is marked stopped (flag and file with the helper's pid) before it is stopped and unmarked once the shell is up");
                {
                    // Время, которое пишет MarkStopped, читается обратно как «сейчас» в UTC, в каком бы поясе ни были часы
                    double off = (Windhawk.MarkTime(markText) - DateTime.UtcNow).TotalSeconds;
                    Check(markText != null && Windhawk.MarkTime(markText).Kind == DateTimeKind.Utc && off <= 1 && off > -120, "windhawk: the marker's own time reads back as now in UTC, got " + off + " s off");
                }
                bool okSaid;
                calls.Clear(); notStarted = Windhawk.Cancelled;
                Check(Windhawk.Run("install", null) == Windhawk.Cancelled && said() == installed2 && unmarked() && Windhawk.Said(Windhawk.Cancelled, "install", out okSaid) == "Вы отменили — ничего не изменилось" && !okSaid, "windhawk: a cancelled UAC leaves Explorer alone");
                calls.Clear(); notStarted = Windhawk.NotStarted;
                Check(Windhawk.Run("restore", null) == Windhawk.NotStarted && said() == "elevate --windhawk restore" && unmarked(), "windhawk: a helper that did not start leaves Explorer alone; restore downloads nothing");
                notStarted = 0;
                calls.Clear(); helper = Windhawk.BadFile; script = "refuse";
                Check(Windhawk.Run("install", null) == Windhawk.BadFile && said() == installed2 && unmarked(), "windhawk: a helper that refuses before ready (files did not match) — Explorer is not touched at all");
                // Менять нечего: помощник вышел с Done до «готов» — Проводник не тронут, и итог не говорит, что его перезапустили
                calls.Clear(); helper = Windhawk.Done;
                Check(Windhawk.Run("install", null) == Windhawk.AlreadyDone && said() == installed2 && unmarked(), "windhawk: nothing to change (Done before ready) — AlreadyDone, Explorer is not touched");
                Check(Windhawk.Said(Windhawk.AlreadyDone, "install", out okSaid) == "Готово — всё уже на месте" && okSaid
                    && Windhawk.Said(Windhawk.AlreadyDone, "restore", out okSaid) == "Готово — всё уже как было" && okSaid, "windhawk: nothing to change is a success that does not mention restarting Explorer");
                script = "go";
                calls.Clear(); helper = Windhawk.Failed;
                Check(Windhawk.Run("restore", null) == Windhawk.Failed && said() == "elevate --windhawk restore,stop,wrote,start" && unmarked(), "windhawk: a failed helper still starts Explorer");
                calls.Clear(); helper = Windhawk.Done; stopThrows = true;
                Check(Windhawk.Run("install", null) == Windhawk.Failed && said() == installed2 + ",stop,cancelled,start" && unmarked(), "windhawk: an error while stopping Explorer — the helper is cancelled, Explorer is started");
                stopThrows = false;
                calls.Clear(); stops = false;
                Check(Windhawk.Run("install", null) == Windhawk.ExplorerStuck && said() == installed2 + ",stop,cancelled,start" && unmarked(), "windhawk: Explorer that will not stop — the helper is cancelled and has exited before Explorer is started");
                stops = true;
                calls.Clear(); fetchFails = true;
                Check(Windhawk.Run("install", null) == Windhawk.NoDownload && said() == "fetch" && Windhawk.Said(Windhawk.NoDownload, "install", out okSaid).StartsWith("Не удалось скачать"), "windhawk: a failed download does not touch Explorer");
                fetchFails = false;
                Check(Windhawk.Said(Windhawk.Done, "install", out okSaid) == "Готово — Проводник перезапущен" && okSaid, "windhawk: success says Explorer was restarted");

                // Помощник не сказал «готов» вовремя: «отмена», Проводник не тронут; пока помощник жив, новое действие не начинается
                Windhawk.ReadyMs = 100; Windhawk.CancelMs = 100;
                calls.Clear(); script = "silent";
                Check(Windhawk.Run("restore", null) == Windhawk.TooSlow && said() == "elevate --windhawk restore" && unmarked() && Windhawk.HelperBusy, "windhawk: no ready in time — the helper is cancelled, Explorer is untouched");
                Check(Windhawk.Said(Windhawk.TooSlow, "restore", out okSaid) == "Помощник с правами администратора не ответил вовремя — Проводник не тронут, попробуйте ещё раз" && !okSaid,
                    "windhawk: no ready in time says so, not «Windows did not let the mods be written»");
                calls.Clear(); script = "go";
                Check(Windhawk.Run("restore", null) == Windhawk.StillRunning && calls.Count == 0 && Windhawk.Said(Windhawk.StillRunning, "restore", out okSaid) == "Прошлое действие с модами ещё не закончилось — попробуйте через минуту" && !okSaid, "windhawk: while the last helper is alive a new action does not start");
                fakeRelease.Set();
                Check(settled(), "windhawk: the late helper is let go once it exits");
                fakeRelease.Reset();
                Windhawk.ReadyMs = 5000; Windhawk.CancelMs = 5000;

                // Итога нет вовремя (помощник завис после «пиши»): Проводник всё равно запускается, помощника помним.
                // Запуск Проводника ждёт, пока подменный помощник скажет «wrote»: порядок в журнале вызовов не должен
                // зависеть от того, успел ли его поток проснуться за HelperMs
                Windhawk.HelperMs = 100;
                calls.Clear(); script = "hang"; wroteSeen.Reset();
                Windhawk.StartExplorer = delegate { wroteSeen.WaitOne(5000); heard("start"); };
                Check(Windhawk.Run("restore", null) == Windhawk.Failed && said() == "elevate --windhawk restore,stop,wrote,start" && unmarked() && Windhawk.HelperBusy, "windhawk: no result in time — Explorer is started anyway, the helper is kept track of, got " + said());
                Windhawk.StartExplorer = delegate { heard("start"); if (startFails) throw new Exception("explorer.exe не запустился"); };
                fakeRelease.Set();
                Check(settled(), "windhawk: a helper that hung after go is let go once it exits");
                fakeRelease.Reset();
                Windhawk.HelperMs = 5000; script = "go";

                // Помощник сказал «готов» и вышел, не дождавшись «пиши» (здесь — ровно когда core.txt собрался останавливать
                // Проводник): его код, Проводник не останавливается и не запускается, отметки нет
                {
                    calls.Clear(); script = "leave"; helper = Windhawk.ExplorerUp; leaveNow.Reset();
                    var seen = new System.Collections.Generic.List<string>();
                    int code = Windhawk.Run("restore", delegate(string s)
                    {
                        seen.Add(s);
                        if (s == "Останавливаю Проводник…") { leaveNow.Set(); lastHelper.Gone(5000); }
                    });
                    Check(code == Windhawk.ExplorerUp && said() == "elevate --windhawk restore" && unmarked() && string.Join("|", seen.ToArray()) == "Жду разрешения Windows…|Останавливаю Проводник…",
                        "windhawk: a helper that exits between ready and go — its code, Explorer is neither stopped nor started, got " + code + " " + said());
                    calls.Clear(); helper = Windhawk.Done; leaveNow.Reset();
                    code = Windhawk.Run("restore", delegate(string s) { if (s == "Останавливаю Проводник…") { leaveNow.Set(); lastHelper.Gone(5000); } });
                    Check(code == Windhawk.AlreadyDone && said() == "elevate --windhawk restore" && unmarked(), "windhawk: Done between ready and go is AlreadyDone, Explorer untouched");
                    script = "go";
                }

                // core.txt уже завершается: Проводник не останавливается, помощнику — «отмена», «пиши» не звучит
                calls.Clear(); Windhawk.Leaving = true;
                Check(Windhawk.Run("restore", null) == Windhawk.ExplorerStuck && said() == "elevate --windhawk restore,cancelled" && unmarked(), "windhawk: while core.txt is leaving Explorer is not stopped and the helper is cancelled");
                Windhawk.Leaving = false;
                calls.Clear(); leaveWhileStopping = true;
                Check(Windhawk.Run("restore", null) == Windhawk.ExplorerStuck && said() == "elevate --windhawk restore,stop,cancelled,start" && unmarked(), "windhawk: core.txt starts leaving while Explorer stops — the helper is never told to write");
                leaveWhileStopping = false; Windhawk.Leaving = false;

                // Оболочка не поднялась после действия: две попытки, флаг и отметка остаются, итог — ShellDown; кнопка
                // «Запустить Проводник» (StartAgain) пробует снова
                calls.Clear(); startFails = true;
                Check(Windhawk.Run("restore", null) == Windhawk.ShellDown && said() == "elevate --windhawk restore,stop,wrote,start,start" && Windhawk.ShellStopped && System.IO.File.Exists(Windhawk.ShellMarker), "windhawk: explorer.exe that does not start — two tries, the flag and the marker stay, the action says so");
                Check(Windhawk.Said(Windhawk.ShellDown, "restore", out okSaid) == "Проводник не запустился — запустите его кнопкой «Запустить Проводник»" && !okSaid, "windhawk: the shell that did not come back is not a success");
                startFails = false; shellComes = false; calls.Clear();
                // После действия окно решает по ShellStillDown (SettingsPage.ShowIfShellDown): Проводник лежит — окно
                // показывается на разделе с кнопкой; вернулся — нет
                Check(Windhawk.ShellStillDown(), "windhawk: an action that ended without Explorer leaves it down — the window shows itself on «Оформление Windows»");
                Check(!Windhawk.StartAgain() && said() == "start,start" && Windhawk.ShellStopped && System.IO.File.Exists(Windhawk.ShellMarker), "windhawk: explorer.exe without a shell does not count as started");
                shellComes = true; calls.Clear();
                Check(Windhawk.StartAgain() && said() == "start" && unmarked() && !Windhawk.ShellStillDown(), "windhawk: the shell is up — the flag and the marker go, and the window is not shown for it");
                calls.Clear();
                Check(Windhawk.StartAgain() && calls.Count == 0, "windhawk: Explorer not stopped by us is not started again");
                // Кнопка «Запустить Проводник» просит сам человек (force): это доходит до запуска explorer.exe; действие и
                // выход процесса — нет. Оболочка подтвердилась — дескриптор запущенного нами explorer.exe освобождается
                {
                    var forces = new System.Collections.Generic.List<bool>();
                    Windhawk.StartExplorer = delegate(bool force) { forces.Add(force); };
                    Windhawk.MarkStopped(0); Windhawk.Track(System.Diagnostics.Process.GetCurrentProcess());
                    bool forcedUp = Windhawk.StartAgain(true);
                    bool released = !Windhawk.Tracking;
                    Windhawk.MarkStopped(0);
                    bool plainUp = Windhawk.StartAgain();
                    Check(forcedUp && plainUp && unmarked() && released && forces.Count == 2 && forces[0] && !forces[1],
                        "windhawk: the button asks with force, the action and the exit without; once the shell is confirmed our explorer.exe handle is released");
                    Windhawk.StartExplorer = delegate { heard("start"); if (startFails) throw new Exception("explorer.exe не запустился"); };
                }
                // Проводник лежит (флаг поднят, оболочки нет) — «Вернуть как было» и установка не заперты: действие идёт
                // как обычно, останавливает то, что осталось от Проводника, и запускает его заново
                {
                    Windhawk.MarkStopped(0); shellComes = false; calls.Clear(); helper = Windhawk.Done; script = "go";
                    bool downBefore = Windhawk.ShellStillDown();
                    Windhawk.StartExplorer = delegate { heard("start"); shellComes = true; };
                    int code = Windhawk.Run("restore", null);
                    Check(downBefore && code == Windhawk.Done && said() == "elevate --windhawk restore,stop,wrote,start" && unmarked(),
                        "windhawk: while Explorer is down «Вернуть как было» still runs and brings Explorer back, got " + code + " " + said());
                    Windhawk.StartExplorer = delegate { heard("start"); if (startFails) throw new Exception("explorer.exe не запустился"); };
                    shellComes = true;
                }
                // Что делает запуск Проводника (StartShell) — чистое решение. Шелл, которого попросили выйти, ждут, а потом
                // завершают — его окна не принимаются за оболочку. Наш зависший explorer.exe заменяется только по просьбе
                // человека и только когда он живёт без оболочки дольше ShellGiveUpMs
                {
                    int give = Windhawk.ShellGiveUpMs;
                    Check(Windhawk.NextStart(true, 0, true, -1, false, false, 0) == Windhawk.StartStep.WaitPosted && Windhawk.NextStart(true, 7999, true, 5, true, true, 0) == Windhawk.StartStep.WaitPosted,
                        "explorer start: the shell asked to exit is waited for first, its windows do not count as a shell");
                    Check(Windhawk.NextStart(true, 8000, true, -1, false, false, 0) == Windhawk.StartStep.KillPosted && Windhawk.NextStart(true, 20000, false, give * 2, true, true, 0) == Windhawk.StartStep.KillPosted,
                        "explorer start: the shell asked to exit that has not exited in 8 s is ended before anything else");
                    Check(Windhawk.NextStart(false, 0, true, give * 2, true, true, 0) == Windhawk.StartStep.Up && Windhawk.NextStart(false, 0, true, -1, false, false, 0) == Windhawk.StartStep.Up,
                        "explorer start: a shell is there — nothing is started or ended");
                    Check(Windhawk.NextStart(false, 0, false, 0, false, false, 0) == Windhawk.StartStep.WaitOwn && Windhawk.NextStart(false, 0, false, give * 2, false, true, 0) == Windhawk.StartStep.WaitOwn
                        && Windhawk.NextStart(false, 0, false, give - 1, true, false, 0) == Windhawk.StartStep.WaitOwn,
                        "explorer start: our explorer.exe is alive — no second one; without force, or when it is young, it is waited for");
                    Check(Windhawk.NextStart(false, 0, false, give, true, false, 0) == Windhawk.StartStep.KillOwn && Windhawk.NextStart(false, 0, false, give * 10, true, true, 0) == Windhawk.StartStep.KillOwn,
                        "explorer start: the person asks (force) and our explorer.exe has lived without a shell for ShellGiveUpMs — it is ended and a new one started");
                    Check(Windhawk.NextStart(false, 0, false, -1, true, true, 0) == Windhawk.StartStep.WaitOther && Windhawk.NextStart(false, 0, false, -1, false, true, 2999) == Windhawk.StartStep.WaitOther
                        && Windhawk.NextStart(false, 0, false, -1, false, true, 3000) == Windhawk.StartStep.Run,
                        "explorer start: someone else's explorer.exe without a shell is given 3 s to bring one, then ours is started");
                    Check(Windhawk.NextStart(false, 0, false, -1, false, false, 0) == Windhawk.StartStep.Run && Windhawk.NextStart(false, 0, false, -1, true, false, 0) == Windhawk.StartStep.Run,
                        "explorer start: no shell and no explorer.exe at all — ours is started");
                }

                // Второй explorer.exe — только когда первый вышел. Запущенный нами жив, а оболочки нет — ждём её дальше
                // ShellRiseMs, всего до ShellGiveUpMs, и сдаёмся, не запустив второй; поднял оболочку позже — дождались
                {
                    Windhawk.MarkStopped(0); shellComes = false; launchedAlive = true; Windhawk.ShellGiveUpMs = 200; calls.Clear();
                    var waited = System.Diagnostics.Stopwatch.StartNew();
                    bool up = Windhawk.StartAgain();
                    long took = waited.ElapsedMilliseconds;
                    Check(!up && said() == "start" && took >= 200 && took < 5000 && Windhawk.ShellStopped && System.IO.File.Exists(Windhawk.ShellMarker),
                        "windhawk: our explorer.exe is alive without a shell — no second explorer.exe, the wait is bounded, the flag and the marker stay, took " + took + " ms, got " + said());
                    Windhawk.ShellGiveUpMs = 3000; calls.Clear();
                    var rise = System.Diagnostics.Stopwatch.StartNew();
                    Windhawk.ShellUp = delegate { return rise.ElapsedMilliseconds >= 150; };   // позже ShellRiseMs (50)
                    Check(Windhawk.StartAgain() && said() == "start" && unmarked(), "windhawk: our explorer.exe brings the shell after ShellRiseMs — it is waited for, no second explorer.exe");
                    Windhawk.ShellUp = delegate { return shellComes; };
                    launchedAlive = false; shellComes = true; Windhawk.ShellGiveUpMs = 200;
                }

                // Проводник вернули другим путём (диспетчер задач, Windows). Пока оболочки нет — он «не вернулся»: сеанс
                // просит подождать, папка не открывается, а флаг не трогается. Оболочка на месте — уже не в счёт, ещё до
                // того, как таймер окна опустит флаг; а таймер (ShellCameBack) опускает его и убирает отметку — один раз
                {
                    Func<string> journalTail = delegate
                    {
                        string[] lines = System.IO.File.Exists(Journal.File) ? System.IO.File.ReadAllLines(Journal.File) : new string[0];
                        return lines.Length > 0 ? lines[lines.Length - 1] : "";
                    };
                    int asked = 0;
                    Windhawk.ShellUp = delegate { asked++; return shellComes; };
                    Check(!Windhawk.ShellStillDown() && !Windhawk.ShellCameBack() && asked == 0, "windhawk: Explorer not stopped by us is never down, and the shell is not even asked");
                    Windhawk.MarkStopped(0); shellComes = false;
                    Check(Windhawk.ShellStillDown() && !Windhawk.ShellCameBack() && Windhawk.ShellStopped && System.IO.File.Exists(Windhawk.ShellMarker),
                        "windhawk: stopped by us and no shell — still down, nothing is cleared");
                    // И сеанс просим подождать: WPF закрывает core.txt сразу, и отмени потом выход — не осталось бы ни Проводника,
                    // ни core.txt (Windows всё равно даёт «Всё равно выйти»)
                    Check(Program.EndingRefused(false, Windhawk.RecoveringHelper, Windhawk.ShellStillDown()) && MainWindow.FolderBlocked(null, false, Windhawk.ShellStillDown()) == MainWindow.ShellDownText,
                        "windhawk: while Explorer is still down the folder does not open, and Windows is asked to wait with signing out");
                    shellComes = true;
                    Check(!Windhawk.ShellStillDown() && MainWindow.FolderBlocked(null, false, Windhawk.ShellStillDown()) == null && !Program.EndingRefused(false, false, Windhawk.ShellStillDown()) && Windhawk.ShellStopped,
                        "windhawk: Explorer brought back by someone else no longer counts as down, even before the flag is cleared");
                    Windhawk.Track(System.Diagnostics.Process.GetCurrentProcess());
                    Check(Windhawk.ShellCameBack() && unmarked() && !Windhawk.Tracking && journalTail().Contains("Проводник вернулся без core.txt"), "windhawk: the window's timer clears the flag and the marker once the shell is back (and lets our explorer.exe handle go), and the journal says so, got: " + journalTail());
                    Check(!Windhawk.ShellCameBack(), "windhawk: …and only once");
                    // Замок занят: Проводник как раз запускают (StartAgain) — поток окна не ждёт, а флаг опустит StartAgain
                    Windhawk.MarkStopped(0);
                    var inside = new ManualResetEvent(false);
                    var letOut = new ManualResetEvent(false);
                    Windhawk.StartExplorer = delegate { heard("start"); inside.Set(); letOut.WaitOne(5000); };
                    bool startedAgain = false;
                    var starter = new Thread(delegate() { startedAgain = Windhawk.StartAgain(); }) { IsBackground = true };
                    starter.Start();
                    inside.WaitOne(5000);
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    bool cleared = Windhawk.ShellCameBack();
                    long took = clock.ElapsedMilliseconds;
                    letOut.Set();
                    starter.Join(5000);
                    Check(!cleared && took < 1000 && startedAgain && unmarked(), "windhawk: while Explorer is being started the timer does not wait for it, got " + took + " ms");
                    Windhawk.StartExplorer = delegate { heard("start"); if (startFails) throw new Exception("explorer.exe не запустился"); };
                    Windhawk.ShellUp = delegate { return shellComes; };
                }

                // Выход процесса: Проводник остановлен нами — запускаем; не нами — не трогаем. После этого его никто не остановит
                Check(Windhawk.MarkStopped(0), "windhawk: a stop is marked while core.txt is not leaving");
                calls.Clear();
                Windhawk.ShellBack("selftest", 100);
                Check(said() == "start" && unmarked() && Windhawk.Leaving, "windhawk: on exit Explorer stopped by us is started and the marker is removed");
                Check(!Windhawk.MarkStopped(0) && unmarked(), "windhawk: once core.txt is leaving nothing marks Explorer stopped again");
                Windhawk.Leaving = false; calls.Clear();
                Windhawk.ShellBack("selftest", 100);
                Check(calls.Count == 0 && Windhawk.Leaving, "windhawk: on exit Explorer not stopped by us is left alone");
                Windhawk.Leaving = false;
                // Выход посреди записи: помощнику — «отмена», ждём его недолго и запускаем Проводник — один раз
                {
                    calls.Clear(); script = "hang"; Windhawk.HelperMs = 10000;
                    int code = int.MinValue;
                    var run = new Thread(delegate() { code = Windhawk.Run("restore", null); }) { IsBackground = true };
                    run.Start();
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    while (!said().EndsWith("wrote") && sw.ElapsedMilliseconds < 5000) Thread.Sleep(5);
                    Windhawk.ShellBack("selftest", 100);
                    bool startedOnExit = said() == "elevate --windhawk restore,stop,wrote,start" && unmarked();
                    fakeRelease.Set();
                    bool joined = run.Join(5000);
                    Check(startedOnExit && joined && code == Windhawk.Done && said() == "elevate --windhawk restore,stop,wrote,start", "windhawk: exit in the middle of an action starts Explorer once, without waiting long for the helper");
                    fakeRelease.Reset(); script = "go"; Windhawk.HelperMs = 5000; Windhawk.Leaving = false;
                }
                // Падение посреди записи: помощника ждём до CrashHelperMs — дописал за секунды, и Проводник запускается
                // уже после него, один раз. Обычному выходу .NET даёт пару секунд — там ждём недолго
                {
                    Check(Windhawk.CrashHelperMs >= 30000 && Windhawk.ExitHelperMs <= 1000, "windhawk: a crash waits up to 30 s for the helper, an ordinary exit only a second");
                    calls.Clear(); script = "slow"; Windhawk.HelperMs = 10000;
                    int code = int.MinValue;
                    var run = new Thread(delegate() { code = Windhawk.Run("restore", null); }) { IsBackground = true };
                    run.Start();
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    while (!said().EndsWith("wrote") && sw.ElapsedMilliseconds < 5000) Thread.Sleep(5);
                    new Thread(delegate() { Thread.Sleep(300); fakeRelease.Set(); }) { IsBackground = true }.Start();   // дописывает за 0,3 с
                    var crash = System.Diagnostics.Stopwatch.StartNew();
                    Windhawk.ShellBack("selftest", Windhawk.CrashHelperMs);
                    long took = crash.ElapsedMilliseconds;
                    bool joined = run.Join(5000);
                    Check(said() == "elevate --windhawk restore,stop,wrote,finished,start" && unmarked() && joined && code == Windhawk.Done && took >= 250 && took < 5000,
                        "windhawk: a crash while the helper writes waits for it to finish, then starts Explorer once, got " + said() + " in " + took + " ms");
                    fakeRelease.Reset(); script = "go"; Windhawk.HelperMs = 5000; Windhawk.Leaving = false;
                }

                // Следующий запуск после обрыва: решение — чистая функция, ожидание — подменными часами
                Check(Windhawk.OnLaunch(false, false, false, false, 0) == Windhawk.AfterMark.Nothing && Windhawk.OnLaunch(false, true, true, true, 0) == Windhawk.AfterMark.Nothing, "explorer on launch: no marker — nothing to do");
                Check(Windhawk.OnLaunch(true, true, true, true, 0) == Windhawk.AfterMark.WaitHelper && Windhawk.OnLaunch(true, true, false, false, 0) == Windhawk.AfterMark.WaitHelper, "explorer on launch: the helper of the last run still works — wait for it first");
                Check(Windhawk.OnLaunch(true, false, true, true, 0) == Windhawk.AfterMark.Forget && Windhawk.OnLaunch(true, false, true, false, 0) == Windhawk.AfterMark.Forget, "explorer on launch: a marker and a living shell — the marker is only removed");
                Check(Windhawk.OnLaunch(true, false, false, true, 0) == Windhawk.AfterMark.WaitShell && Windhawk.OnLaunch(true, false, false, true, Windhawk.ShellLoginMs) == Windhawk.AfterMark.GiveUp,
                    "explorer on launch: a living explorer.exe without a shell yet (signing in) — wait for the shell; a second explorer.exe is never started, after the wait we give up");
                Check(Windhawk.OnLaunch(true, false, false, false, 0) == Windhawk.AfterMark.Start && Windhawk.OnLaunch(true, false, false, false, Windhawk.ShellLoginMs) == Windhawk.AfterMark.Start, "explorer on launch: a marker and no explorer.exe at all — explorer.exe is started");
                Check(Windhawk.MarkHelper("2026-12-15T10:00:00 core.txt 1 helper 4242") == 4242 && Windhawk.MarkHelper("2026-12-15T10:00:00 core.txt 1") == 0 && Windhawk.MarkHelper(null) == 0, "explorer on launch: the helper's pid is read from the marker");
                {
                    // Подменный мир: есть ли explorer.exe и с какой паузы есть оболочка. brings — что приносит запуск
                    // explorer.exe: shell — процесс и оболочку через одну паузу; process — живой процесс без оболочки;
                    // nothing — ничего (вышел сразу)
                    // explorerAt — когда запущен explorer.exe, который есть в сеансе: отметка в 10:00 по местному времени,
                    // свежий — позже. Сравнивается всё в UTC (MarkTime)
                    int launched = 0, slept = 0, helperLeft = 0, askedPid = 0, shellAfter = -1, helperSleeps = 0;
                    bool explorerThere = false, launchFails = false;
                    string brings = "shell";
                    var markAt = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Local).ToUniversalTime();
                    DateTime afterMark = markAt.AddMinutes(5), explorerAt = afterMark, askedSince = DateTime.MinValue;
                    Windhawk.ShellLoginMs = 50;
                    Action launch = delegate
                    {
                        launched++;
                        if (launchFails) throw new Exception("нет explorer.exe");
                        if (brings != "nothing") { explorerThere = true; explorerAt = afterMark; }
                        if (brings == "shell") shellAfter = slept + 1;
                    };
                    Func<bool> up = delegate { return shellAfter >= 0 && slept >= shellAfter; };
                    Func<DateTime, bool> exp = delegate(DateTime since) { askedSince = since; return explorerThere && Windhawk.StartedSince(explorerAt, since); };
                    Func<int, bool> alive = delegate(int p) { askedPid = p; return helperLeft-- > 0; };
                    Action<int> sleep = delegate(int ms) { slept++; if (Windhawk.RecoveringHelper) helperSleeps++; };
                    Action<string> mark = delegate(string text)
                    {
                        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Windhawk.ShellMarker));
                        System.IO.File.WriteAllText(Windhawk.ShellMarker, text);
                        explorerThere = false; explorerAt = afterMark; shellAfter = -1; helperLeft = 0; brings = "shell"; launchFails = false;
                        Windhawk.ShellStopped = false;
                    };
                    Func<bool> marked = delegate { return System.IO.File.Exists(Windhawk.ShellMarker); };
                    Func<string> tail = delegate
                    {
                        string[] lines = System.IO.File.Exists(Journal.File) ? System.IO.File.ReadAllLines(Journal.File) : new string[0];
                        return lines.Length > 0 ? lines[lines.Length - 1] : "";
                    };
                    Action recover = delegate { slept = 0; launched = 0; Windhawk.RecoverShell(up, exp, alive, launch, sleep); };
                    const string plain = "2026-12-15T10:00:00 core.txt 1", withHelper = "2026-12-15T10:00:00 core.txt 1 helper 4242";
                    System.IO.File.Delete(Windhawk.ShellMarker);
                    recover();
                    Check(launched == 0 && slept == 0, "explorer on launch: no marker — explorer.exe is not started");
                    mark(plain); shellAfter = 0;
                    Windhawk.Track(System.Diagnostics.Process.GetCurrentProcess());
                    recover();
                    Check(launched == 0 && !marked() && !Windhawk.ShellStopped && !Windhawk.Tracking, "explorer on launch: a shell is there — the marker goes, explorer.exe is not started, our explorer.exe handle is let go");
                    mark(withHelper); helperLeft = 3; helperSleeps = 0;
                    recover();
                    Check(askedPid == 4242 && launched == 1 && slept == 4 && !marked(), "explorer on launch: the last helper still works — its exit is waited for, then explorer.exe is started and the marker goes once the shell is up, slept " + slept);
                    // Пока ждём помощника — сеанс просят подождать; ждём оболочку — уже нет
                    Check(helperSleeps == 3 && !Windhawk.RecoveringHelper && !Windhawk.Recovering, "explorer on launch: only the wait for the last helper holds the session end, got " + helperSleeps);
                    mark(plain); explorerThere = true; shellAfter = 2;
                    recover();
                    Check(slept == 2 && launched == 0 && !marked() && askedSince == markAt, "explorer on launch: explorer.exe brings the shell while we wait — no second explorer.exe; only explorer.exe started after the marker's time counts");
                    mark(plain); explorerThere = true;
                    recover();
                    Check(slept == 50 / 5 && launched == 0 && marked() && tail().Contains("второй не запускаю"), "explorer on launch: a living explorer.exe that never brings a shell — no second explorer.exe, the marker stays, got: " + tail());
                    // Не дождались — флаг поднимается, как после действия без Проводника: кнопка «Запустить Проводник», окно
                    // не прячется и не закрывается, а вернётся Проводник другим путём — флаг опустит таймер окна
                    Check(Windhawk.ShellStopped && !Windhawk.Recovering, "explorer on launch: giving up raises the flag — the window offers «Запустить Проводник» and does not close");
                    mark(plain); brings = "process";
                    recover();
                    Check(launched == 1 && slept == 50 / 5 && marked() && Windhawk.ShellStopped, "explorer on launch: our explorer.exe lives but brings no shell — no second one, the marker stays, the flag is raised");
                    mark(plain); brings = "nothing";
                    recover();
                    Check(launched == 2 && marked() && Windhawk.ShellStopped && tail().Contains("дважды вышел"), "explorer on launch: explorer.exe that exits at once is started again only once, then the marker stays and the flag is raised, got: " + tail());
                    mark(plain); launchFails = true;
                    recover();
                    Check(launched == 1 && marked() && Windhawk.ShellStopped, "explorer on launch: explorer.exe that did not start keeps the marker and raises the flag");
                    // Сдались, а оболочка появилась ровно тогда — флаг не нужен: её видно уже на первом взгляде после решения
                    {
                        mark(plain); explorerThere = true;
                        int looks = 0, decide = Windhawk.ShellLoginMs / Math.Max(1, Windhawk.ShellPollMs) + 1;
                        Windhawk.RecoverShell(delegate { return ++looks > decide; }, exp, alive, launch, sleep);
                        Check(looks == decide + 1 && marked() && !Windhawk.ShellStopped, "explorer on launch: the shell that shows up just as we give up does not raise the flag, looked " + looks);
                    }
                    // Окна папок в отдельных процессах пережили остановку Проводника — они старше отметки и оболочку не
                    // поднимут: их не ждём, а сразу запускаем свой explorer.exe
                    mark(plain); explorerThere = true; explorerAt = markAt.AddMinutes(-30);
                    recover();
                    Check(launched == 1 && slept == 1 && !marked() && !Windhawk.ShellStopped, "explorer on launch: folder windows that outlived the stop do not count as a shell coming up — explorer.exe is started at once");
                    Check(Windhawk.MarkTime(plain) == markAt && Windhawk.MarkTime(plain).Kind == DateTimeKind.Utc && Windhawk.MarkTime("2026-12-15T10:00:00") == markAt
                        && Windhawk.MarkTime("вчера core.txt 1") == DateTime.MinValue && Windhawk.MarkTime(null) == DateTime.MinValue,
                        "explorer on launch: the marker's local time (old format) is read back as UTC; a marker without it counts every explorer.exe as fresh");
                    {
                        var utc = new DateTime(2026, 12, 15, 7, 0, 0, DateTimeKind.Utc);
                        DateTime full = Windhawk.MarkTime("2026-12-15T07:00:00.0000000Z core.txt 1 helper 4242"), whole = Windhawk.MarkTime("2026-12-15T07:00:00Z core.txt 1");
                        Check(full == utc && full.Kind == DateTimeKind.Utc && whole == utc && whole.Kind == DateTimeKind.Utc
                            && Windhawk.MarkTime("2026-12-15T07:00:00.0000000Z") == utc && Windhawk.MarkTime("2026-12-15T07:00Z core.txt 1") == DateTime.MinValue,
                            "explorer on launch: a UTC marker time (with Z, with or without fractions) is read as it is, not shifted by the time zone");
                        // Местное первое поле в час перевода часов неоднозначно — поле utc в конце важнее его; битое поле utc не мешает
                        Check(Windhawk.MarkTime("2026-10-25T02:30:00 core.txt 1 helper 4242 utc 2026-12-15T07:00:00.0000000Z") == utc
                            && Windhawk.MarkTime("2026-12-15T10:00:00 core.txt 1 helper 4242 utc вчера") == markAt
                            && Windhawk.MarkTime("2026-12-15T10:00:00 core.txt 1 helper utc") == markAt,
                            "explorer on launch: the marker's trailing utc field wins over the local first field; a broken utc field falls back to it");
                    }
                    Check(Windhawk.StartedSince(markAt.AddMilliseconds(500), markAt) && Windhawk.StartedSince(markAt, markAt) && Windhawk.StartedSince(markAt.AddSeconds(-1), markAt),
                        "explorer on launch: the marker keeps whole seconds — explorer.exe of the same second counts as fresh");
                    Check(Windhawk.MarkSlack == TimeSpan.FromMinutes(2) && Windhawk.StartedSince(markAt.AddSeconds(-119), markAt) && Windhawk.StartedSince(markAt - Windhawk.MarkSlack, markAt)
                        && !Windhawk.StartedSince(markAt.AddMinutes(-3), markAt) && Windhawk.StartedSince(DateTime.MinValue, DateTime.MinValue) && Windhawk.StartedSince(markAt.AddYears(-1), new DateTime(1, 1, 1, 0, 1, 0)),
                        "explorer on launch: clocks set back by up to 2 minutes still count explorer.exe as fresh; a marker without a time never throws");
                    // Часы перевели назад: свежий explorer.exe «старше» отметки на минуту — его ждут, второй не запускается
                    mark(plain); explorerThere = true; explorerAt = markAt.AddMinutes(-1); shellAfter = 2;
                    recover();
                    Check(slept == 2 && launched == 0 && !marked(), "explorer on launch: explorer.exe a minute «older» than the marker (clock set back) is waited for — no second explorer.exe");
                    mark(plain); Windhawk.ShellStopped = true;
                    recover();
                    Check(launched == 0 && marked(), "explorer on launch: an action of this run owns the marker — it is left alone");
                    Windhawk.ShellStopped = false;
                    recover();
                    Check(launched == 1 && slept == 1 && !marked(), "explorer on launch: no explorer.exe — one is started, and the marker goes once the shell is confirmed");
                    mark(withHelper); helperLeft = int.MaxValue;
                    recover();
                    Check(launched == 1 && !marked() && slept == (Windhawk.ExplorerWaitMs + 30000) / 5 + 1, "explorer on launch: a helper that never exits is waited for only so long");
                }

                // Демо-состояния для снимков
                Check(!Windhawk.Demo("none").Found && Windhawk.Demo("portable").Problem != null && Windhawk.Demo("engine2").Problem != null && Windhawk.Demo("").CanInstall && Windhawk.Demo("").Backup
                    && Windhawk.Demo("fresh").CanInstall && !Windhawk.Demo("fresh").AnyInstalled && !Windhawk.Demo("done").CanInstall && Windhawk.Demo("legacy").Legacy && Windhawk.Demo("off").CanInstall, "windhawk: demo states");
            }
            finally
            {
                if (busy != null) busy.Dispose();
                Windhawk.InstallOverride = null; Windhawk.DataOverride = null; Windhawk.RegOverride = null; Windhawk.ManifestOverride = null; Windhawk.Trace = null;
                fakeRelease.Set();   // подменные помощники выходят; само событие не закрываем — его ещё могут ждать их потоки
                Windhawk.Fetch = keepFetch; Windhawk.StopExplorer = keepStop; Windhawk.Elevate = keepElevate; Windhawk.StartExplorer = keepStart; Windhawk.ExplorerRunning = keepUp;
                Windhawk.ShellUp = keepShellUp; Windhawk.LaunchedAlive = keepLaunched;
                Windhawk.ExplorerWaitMs = keepWait; Windhawk.ExplorerQuietMs = keepQuiet; Windhawk.ExplorerPollMs = keepPoll;
                Windhawk.ReadyMs = keepReady; Windhawk.HelperMs = keepHelper; Windhawk.CancelMs = keepCancel; Windhawk.ShellRiseMs = keepRise; Windhawk.ShellLoginMs = keepLogin; Windhawk.ShellPollMs = keepShellPoll;
                Windhawk.ShellGiveUpMs = keepGiveUp;
                Windhawk.ShellStopped = false; Windhawk.Leaving = false;
                Windhawk.Track(null);   // подставной «запущенный explorer.exe» проверок не остаётся
                if (State.DirOverride != null) try { System.IO.File.Delete(Windhawk.ShellMarker); } catch { }
                try { hkcu.DeleteSubKeyTree(testRoot, false); } catch { }
                try
                {
                    using (var k = hkcu.OpenSubKey(@"Software\dev.txt-test"))
                        if (k != null && k.SubKeyCount == 0 && k.ValueCount == 0) { k.Close(); hkcu.DeleteSubKey(@"Software\dev.txt-test", false); }
                }
                catch { }
                try { System.IO.Directory.Delete(tmp, true); } catch { }
            }
            Check(hkcu.OpenSubKey(testRoot) == null && !System.IO.Directory.Exists(tmp), "windhawk: the checks leave nothing behind");
        }

        // Разбор и правка JSON с сохранением текста: всё, кроме изменённого, остаётся байт в байт
        // Журнал core.log: строка — время и текст; больше предела — файл уходит в core.old.log, прежний стирается;
        // пишут несколько потоков сразу; ошибка записи ничего не роняет. Всё — во временной папке
        static void JournalChecks()
        {
            Check(Journal.File.StartsWith(System.IO.Path.GetTempPath(), StringComparison.OrdinalIgnoreCase) && System.IO.Path.GetFileName(Journal.File) == "core.log", "journal: core.log lives next to the settings (a temp folder for the checks)");
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "core.txt-journal-" + System.Diagnostics.Process.GetCurrentProcess().Id);
            string log = System.IO.Path.Combine(dir, "core.log"), old = System.IO.Path.Combine(dir, "core.old.log");
            try
            {
                Check(Journal.OldFile(log) == old, "journal: the old log is core.old.log");
                Journal.Write(log, "first", 200);
                string[] lines = System.IO.File.ReadAllLines(log);
                Check(lines.Length == 1 && System.Text.RegularExpressions.Regex.IsMatch(lines[0], @"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d first$"), "journal: a line is the time (ISO) and the text; the folder is created");
                // Строка — около 69 байт: третья переходит за 200, четвёртая уже начинает журнал заново
                for (int i = 0; i < 10; i++) Journal.Write(log, "line " + i + " " + new string('x', 40), 200);
                string now = System.IO.File.ReadAllText(log), was = System.IO.File.Exists(old) ? System.IO.File.ReadAllText(old) : "";
                Check(now.Contains("line 9 ") && !now.Contains("line 8 ") && was.Contains("line 6 ") && was.Contains("line 8 ") && !was.Contains("first") && !was.Contains("line 5 "), "journal: past the limit the log moves to core.old.log and starts again; the previous old log is dropped");
                Check(System.IO.Directory.GetFiles(dir).Length == 2 && new System.IO.FileInfo(log).Length < 200 + 100, "journal: no more than two files, each about the limit");

                // Несколько потоков сразу: ни одна строка не потерялась и не склеилась с другой
                System.IO.File.Delete(log); System.IO.File.Delete(old);
                var threads = new System.Collections.Generic.List<Thread>();
                for (int t = 0; t < 4; t++)
                {
                    int n = t;
                    var th = new Thread(delegate() { for (int i = 0; i < 50; i++) Journal.Write(log, "thread " + n + " line " + i, Journal.Limit); });
                    threads.Add(th);
                    th.Start();
                }
                foreach (var th in threads) th.Join();
                lines = System.IO.File.ReadAllLines(log);
                Check(lines.Length == 200 && Array.TrueForAll(lines, delegate(string l) { return System.Text.RegularExpressions.Regex.IsMatch(l, @"^\S+ thread \d line \d+$"); }), "journal: writes from several threads at once all land, one per line");

                // Записать некуда (на месте папки — файл): журнал молчит, а не бросает
                bool threw = false;
                try { Journal.Write(System.IO.Path.Combine(log, "inside", "x.log"), "x", 200); } catch { threw = true; }
                Check(!threw, "journal: a write that fails throws nothing");

                // Ротация не удалась (core.old.log держит другая программа, не давая его стереть): строка всё равно в журнале
                System.IO.File.Delete(log);
                System.IO.File.WriteAllText(old, "held");
                System.IO.File.WriteAllText(log, new string('y', 300) + "\r\n");
                using (new System.IO.FileStream(old, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.Read))
                    Journal.Write(log, "kept despite rotation", 200);
                Check(System.IO.File.ReadAllText(log).Contains("kept despite rotation") && System.IO.File.ReadAllText(old) == "held", "journal: a rotation that fails does not lose the line");

                // Одна и та же ошибка окна: полностью один раз, потом — счёт не чаще раза в минуту; другая — снова полностью
                {
                    DateTime clock = new DateTime(2026, 12, 15, 10, 0, 0);
                    var rep = new Journal.Repeats(delegate { return clock; });
                    Exception same = null, other = null;
                    try { throw new InvalidOperationException("same"); } catch (Exception e) { same = e; }
                    try { throw new ArgumentException("other"); } catch (Exception e) { other = e; }
                    string first = rep.Next(same);
                    clock = clock.AddSeconds(10);
                    string second = rep.Next(same), third = rep.Next(same);
                    clock = clock.AddSeconds(55);
                    string summary = rep.Next(same);
                    clock = clock.AddSeconds(5);
                    string quiet = rep.Next(same), fresh = rep.Next(other);
                    Check(first != null && first.Contains("InvalidOperationException") && first.Contains("same") && second == null && third == null && quiet == null, "journal: a repeated window error is written in full only once");
                    Check(summary == " повторилась, ещё 3 — InvalidOperationException: same" && fresh != null && fresh.Contains("ArgumentException"), "journal: repeats are counted at most once a minute; another error is written in full");
                }

                // Демо и снимки в журнал не пишут
                int before = System.IO.File.Exists(Journal.File) ? System.IO.File.ReadAllLines(Journal.File).Length : 0;
                State.Frozen = true;
                Journal.Write("demo");
                State.Frozen = false;
                Check((System.IO.File.Exists(Journal.File) ? System.IO.File.ReadAllLines(Journal.File).Length : 0) == before, "journal: the demo writes nothing");
            }
            finally { State.Frozen = false; try { System.IO.Directory.Delete(dir, true); } catch { } }
        }

        static void JsonDocChecks()
        {
            string sample = "{\r\n  \"Подложка окна\": \"Размытие\",\r\n  \"n\": [1, 1.0, -0.5, 1e5, 2E-3, 12345678901234567890123],\r\n  \"esc\": \"\\u0041\\n\\\"\\\\\\/\",\r\n  \"z\": {}, \"e\": [],\r\n  \"b\": [true, false, null]\r\n}";
            JsonDoc doc = null;
            try { doc = JsonDoc.Parse(sample); } catch { }
            Check(doc != null && doc.Result() == sample, "json: an unchanged document is written back byte for byte");
            Check(doc != null && doc.Root.Keys.Count == 6 && doc.Root.Keys[0] == "Подложка окна" && doc.Root.Keys[5] == "b", "json: keys keep their order and Cyrillic");
            Check(doc != null && doc.Get(doc.Root, "esc").Text == "A\n\"\\/", "json: escapes are read");
            Check(doc != null && doc.Raw(doc.Get(doc.Root, "n").Items[1]) == "1.0" && doc.Raw(doc.Get(doc.Root, "n").Items[5]) == "12345678901234567890123", "json: numbers keep their exact text");
            if (doc != null)
            {
                doc.Replace(doc.Get(doc.Root, "Подложка окна"), JsonDoc.Quote("Акрил \"x\""));
                Check(doc.Result() == sample.Replace("\"Размытие\"", "\"Акрил \\\"x\\\"\""), "json: a replaced value changes only that value");
            }
            Check(JsonDoc.Quote("Тема\t\"a\"\\\n\u0001") == "\"Тема\\t\\\"a\\\"\\\\\\n\\u0001\"", "json: quoting escapes only what it must and keeps Cyrillic");
            foreach (string bad in new string[] { "{", "{\"a\":}", "[1,]", "{\"a\":1} x", "01", "\"a\u0001\"", "{'a':1}", "{\"a\" 1}", "[1.]", "\"\\x\"", "", "tru" })
            {
                bool threw = false;
                try { JsonDoc.Parse(bad); } catch { threw = true; }
                Check(threw, "json: broken input is refused: " + bad);
            }
            // Новый ключ в объект с отступами — тем же отступом; в пустой — развёрнуто
            var d2 = JsonDoc.Parse("{\n    \"a\": {},\n    \"b\": 1\n}");
            d2.Add(d2.Root, "c", delegate(string ind) { return d2.ArrayText(new System.Collections.Generic.List<string> { "\"x\"" }, ind); });
            d2.Add(d2.Get(d2.Root, "a"), "k", delegate(string ind) { return "2"; });
            Check(d2.Result() == "{\n    \"a\": {\n        \"k\": 2\n    },\n    \"b\": 1,\n    \"c\": [\n        \"x\"\n    ]\n}", "json: added keys follow the document's indentation");
        }

        // Набор для Steam (Arkada) в один щелчок — только на поддельной папке Steam во временной директории: путь Steam
        // подменяется CORE_TEST_STEAM, и настоящий Steam при этом не «запущен», не закрывается и не запускается
        static void SteamChecks()
        {
            var utf = new System.Text.UTF8Encoding(false);
            Check(BundleNames.FromManifest("{\"activeTheme\":\"../evil\",\"enablePlugin\":\"a b\",\"replaces\":[\"ok-1\",\"..\",\"x\\\\y\",5,\"arkada\",\"" + new string('a', 41) + "\"],\"installTo\":\"C:\\\\Windows\"}", "arkada").Theme == "arkada", "manifest: a theme name with a path is refused");
            BundleNames bn = BundleNames.FromManifest("{\"activeTheme\":\"../evil\",\"enablePlugin\":\"a b\",\"replaces\":[\"ok-1\",\"..\",\"x\\\\y\",5,\"arkada\",\"" + new string('a', 41) + "\"]}", "arkada");
            Check(bn.Plugin == "arkada" && bn.Replaces.Count == 1 && bn.Replaces[0] == "ok-1", "manifest: only safe names are taken, our own plugin is never «replaced»");
            BundleNames bd = BundleNames.FromManifest("not json", "arkada");
            Check(bd.Theme == "arkada" && bd.Plugin == "arkada" && bd.Replaces.Count == 0, "manifest: a broken manifest means the defaults");
            BundleNames bg = BundleNames.FromManifest("{\"activeTheme\":\"Arkada.v2\",\"enablePlugin\":\"arkada_p\",\"replaces\":[\"size-on-disk\"]}", "arkada");
            Check(bg.Theme == "Arkada.v2" && bg.Plugin == "arkada_p" && bg.Replaces[0] == "size-on-disk", "manifest: good names are taken");

            AppEntry ark = Catalog.Apps.Find(delegate(AppEntry a) { return a.Id == "arkada"; });
            Check(ark != null && ark.IsBundle, "steam: the built-in catalogue has the Arkada bundle");
            if (ark == null) return;
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "core.txt-steam-" + System.Diagnostics.Process.GetCurrentProcess().Id);
            string steam = System.IO.Path.Combine(tmp, "Steam"), mil = System.IO.Path.Combine(steam, "millennium");
            string cfgDir = System.IO.Path.Combine(mil, "config"), cfg = System.IO.Path.Combine(cfgDir, "config.json"), backup = cfg + ".before-arkada";
            string plug = System.IO.Path.Combine(mil, "plugins", "arkada"), theme = System.IO.Path.Combine(mil, "themes", "arkada");
            string zip = System.IO.Path.Combine(tmp, "arkada.zip");
            // Как настоящий config.json Millennium: CRLF, два пробела, русские ключи и значения, числа
            Func<string, string, string> config = delegate(string active, string plugins)
            {
                return "{\r\n  \"general\": {\r\n    \"accentColor\": \"DEFAULT_ACCENT_COLOR\",\r\n    \"onMillenniumUpdate\": 2,\r\n    \"ratio\": 1.0,\r\n    \"big\": 12345678901234567890,\r\n    \"one\": 1\r\n  },\r\n"
                    + "  \"plugins\": {\r\n    \"enabledPlugins\": " + plugins + "\r\n  },\r\n"
                    + "  \"themes\": {\r\n    \"activeTheme\": \"" + active + "\",\r\n    \"allowedScripts\": true,\r\n    \"conditions\": {\r\n      \"arkada\": {\r\n        \"Подложка окна\": \"Размытие\",\r\n        \"«Что нового» на главной\": \"Показывать\"\r\n      },\r\n      \"Zehn\": {\r\n        \"Waifu Scale\": \"100\"\r\n      }\r\n    }\r\n  }\r\n}";
            };
            Func<string[], string> list = delegate(string[] names)
            {
                if (names.Length == 0) return "[]";
                return "[\r\n      \"" + string.Join("\",\r\n      \"", names) + "\"\r\n    ]";
            };
            string original = config("Zehn", list(new string[] { "dotastats", "size-on-disk", "steam-share" }));
            Action<string> makeZip = delegate(string manifest)
            {
                if (System.IO.File.Exists(zip)) System.IO.File.Delete(zip);
                using (var fs = System.IO.File.Create(zip))
                using (var z = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Create))
                {
                    var files = new System.Collections.Generic.Dictionary<string, string> { { "plugin/plugin.json", "{\"name\":\"arkada\",\"version\":\"0.3.0\"}" }, { "plugin/backend/main.lua", "x" }, { "theme/skin.json", "{}" } };
                    if (manifest != null) files["manifest.json"] = manifest;
                    foreach (var f in files) using (var w = new System.IO.StreamWriter(z.CreateEntry(f.Key).Open(), utf)) w.Write(f.Value);
                }
            };
            Func<string, string> read = delegate(string p) { return System.IO.File.Exists(p) ? System.IO.File.ReadAllText(p, utf) : null; };
            Func<string, byte[]> bytes = delegate(string p) { return System.IO.File.Exists(p) ? System.IO.File.ReadAllBytes(p) : null; };
            Func<byte[], byte[], bool> same = delegate(byte[] a, byte[] b) { return a != null && b != null && System.Linq.Enumerable.SequenceEqual(a, b); };
            var release = new Release { Version = new Version(0, 3, 0) };
            const string manifestOk = "{\"activeTheme\":\"arkada\",\"enablePlugin\":\"arkada\",\"replaces\":[\"size-on-disk\",\"steam-share\",\"not-there\"],\"installTo\":\"C:\\\\Windows\\\\x\",\"keepFolders\":[\"..\"]}";
            int starts = Steam.FakeStarts;
            try
            {
                foreach (string d in new string[] { cfgDir, System.IO.Path.Combine(mil, "plugins", "dotastats"), System.IO.Path.Combine(mil, "plugins", "size-on-disk"), System.IO.Path.Combine(mil, "plugins", "steam-share"), System.IO.Path.Combine(mil, "themes", "Zehn") })
                    System.IO.Directory.CreateDirectory(d);
                System.IO.File.WriteAllText(cfg, original, utf);
                Environment.SetEnvironmentVariable(Steam.TestDir, steam);
                Environment.SetEnvironmentVariable(Steam.TestRunning, null);
                Check(Steam.Dir() == steam && AppOps.Expand(ark.Marker).StartsWith(tmp, StringComparison.OrdinalIgnoreCase), "steam: the checks work in a fake Steam folder only");
                Check(!Steam.Running() && !Steam.Running(ProcSnap.Take(new string[] { "steam" })), "steam: on a fake folder the real Steam does not count");

                // 1) Установка: файлы на месте, тема и плагин включены, заменённые плагины отключены, остальное — байт в байт.
                //    Резерв config.json пишется через временный файл (оборванная копия осталась бы «резервом» навсегда):
                //    временный, брошенный прошлой оборванной попыткой, используется заново и не остаётся
                System.IO.File.WriteAllText(backup + ".core-tmp", "stale", utf);
                makeZip(manifestOk);
                var st = new AppStatus { Latest = release };
                System.Collections.Generic.List<string> off = null;
                try { off = AppOps.InstallBundle(ark, st, zip); } catch (Exception e) { Check(false, "steam: install threw " + e.Message + (e.InnerException != null ? " / " + e.InnerException.Message : "")); }
                Check(System.IO.File.Exists(System.IO.Path.Combine(plug, "plugin.json")) && System.IO.File.Exists(System.IO.Path.Combine(plug, "backend", "main.lua")) && System.IO.File.Exists(System.IO.Path.Combine(theme, "skin.json")), "steam: bundle files are in place");
                Check(!System.IO.File.Exists(System.IO.Path.Combine(plug, "manifest.json")) && !System.IO.Directory.Exists(System.IO.Path.Combine(tmp, "Windows")), "steam: the manifest decides no folders");
                string installed = config("arkada", list(new string[] { "dotastats", "arkada" }));
                Check(read(cfg) == installed, "steam: config.json — only the active theme and the plugin list changed");
                Check(bytes(cfg) != null && bytes(cfg)[0] == (byte)'{', "steam: config.json is written without BOM");
                Check(off != null && off.Count == 2 && off[0] == "size-on-disk" && off[1] == "steam-share", "steam: only the replaced plugins that were enabled are reported");
                Check(read(backup) == original, "steam: the backup of config.json is the original");
                Check(same(bytes(backup), utf.GetBytes(original)) && !System.IO.File.Exists(backup + ".core-tmp"), "steam: the backup is written through a temporary file, byte for byte, none is left");
                Check(!System.IO.File.Exists(System.IO.Path.Combine(plug, Millennium.MemoryFile + ".core-tmp")), "steam: what was before is written through a temporary file, none is left");
                var mem = Millennium.ReadMemory(plug);
                Check(mem.Found && mem.Before == "Zehn" && mem.Plugin == "arkada" && mem.Theme == "arkada" && mem.Disabled.Count == 2, "steam: what was before is remembered");
                var look = new AppStatus();
                AppOps.Refresh(ark, look);
                Check(look.Installed && look.Version == new Version(0, 3, 0) && !look.Running && !look.NoHost, "steam: the card sees it installed, Steam closed");
                Check(!System.IO.File.Exists(cfg + ".core-tmp"), "steam: no temporary file is left");

                // 2) Повторная установка (обновление): ничего не портит, резерв и «как было» не трогает, файл не переписывает.
                //    «Как было» переписывается при каждом обновлении — через временный файл: брошенный прошлой оборванной
                //    записью используется заново и не остаётся
                System.IO.File.WriteAllText(backup, "backup", utf);
                System.IO.File.WriteAllText(System.IO.Path.Combine(plug, Millennium.MemoryFile + ".core-tmp"), "stale", utf);
                DateTime written = System.IO.File.GetLastWriteTimeUtc(cfg);
                System.IO.File.SetLastWriteTimeUtc(cfg, written.AddMinutes(-5));
                written = System.IO.File.GetLastWriteTimeUtc(cfg);
                makeZip(manifestOk);
                off = AppOps.InstallBundle(ark, st, zip);
                Check(read(cfg) == installed && System.IO.File.GetLastWriteTimeUtc(cfg) == written, "steam: installing again leaves a correct config.json alone");
                Check(read(backup) == "backup" && off.Count == 0, "steam: installing again keeps the backup");
                mem = Millennium.ReadMemory(plug);
                Check(mem.Before == "Zehn" && mem.Disabled.Count == 2, "steam: installing again keeps what was before");
                Check(!System.IO.File.Exists(System.IO.Path.Combine(plug, Millennium.MemoryFile + ".core-tmp")) && read(System.IO.Path.Combine(plug, Millennium.MemoryFile)).Contains("before=Zehn"),
                    "steam: installing again rewrites what was before through a temporary file, none is left");

                // 3) Версия: нет .core-version — из plugin.json
                System.IO.File.Delete(System.IO.Path.Combine(plug, ".core-version"));
                System.IO.File.WriteAllText(System.IO.Path.Combine(plug, "plugin.json"), "{\"name\":\"arkada\",\"version\":\"0.2.5\"}", utf);
                AppOps.Refresh(ark, look);
                Check(look.Installed && look.Version == new Version(0, 2, 5), "steam: without .core-version the version comes from plugin.json");

                // 4) Удаление: прежняя тема и отключённые плагины вернулись, папок набора нет — config.json как до установки
                System.IO.File.WriteAllText(backup, original, utf);
                AppOps.Uninstall(ark, new AppStatus { Path = AppOps.Expand(ark.Marker) }, false);
                Check(read(cfg) == original, "steam: removal brings back the previous theme and plugins, the rest byte for byte");
                Check(!System.IO.Directory.Exists(plug) && !System.IO.Directory.Exists(theme), "steam: removal takes the bundle folders away");
                Check(System.IO.File.Exists(backup), "steam: the backup stays after removal");

                // 5) Steam открыт, а закрыть не просили — не трогаем ничего
                Environment.SetEnvironmentVariable(Steam.TestRunning, "1");
                makeZip(manifestOk);
                bool open = false;
                try { AppOps.InstallBundle(ark, st, zip); } catch (SteamOpen) { open = true; }
                Check(open && read(cfg) == original && !System.IO.Directory.Exists(plug), "steam: with Steam open and no permission to close it nothing changes");
                AppOps.Refresh(ark, look);
                Check(look.Running, "steam: the card sees Steam running (for «Закрыть Steam и …»)");
                // …закрыть попросили: закрыли, сделали, запустили снова — даже если работа не удалась
                bool ran = false, started = false;
                try { started = Steam.Around(true, null, delegate { ran = !Steam.Running(); throw new Exception("work failed"); }); } catch { }
                Check(ran && Steam.FakeStarts == starts + 1 && Steam.Running(), "steam: closed by us — started again even after a failure");
                started = Steam.Around(false, null, delegate { });
                Check(!started && Steam.FakeStarts == starts + 1, "steam: not asked to close — not closed, not started");
                // …Steam не закрылся — понятная ошибка, работа не начиналась
                Environment.SetEnvironmentVariable(Steam.TestRunning, "stuck");
                ran = false;
                string err = null;
                try { Steam.Around(true, null, delegate { ran = true; }); } catch (Exception e) { err = e.Message; }
                Check(!ran && err == Steam.NotClosed && Steam.FakeStarts == starts + 1, "steam: a Steam that does not close stops everything");
                Environment.SetEnvironmentVariable(Steam.TestRunning, null);
                // Закрыли и поставили «как по кнопке»
                Environment.SetEnvironmentVariable(Steam.TestRunning, "1");
                makeZip(manifestOk);
                started = Steam.Around(true, null, delegate { AppOps.InstallBundle(ark, st, zip); });
                Check(started && read(cfg) == installed && Steam.Running(), "steam: «close Steam and install» installs and starts Steam again");
                Environment.SetEnvironmentVariable(Steam.TestRunning, null);
                AppOps.Uninstall(ark, new AppStatus { Path = AppOps.Expand(ark.Marker) }, false);
                Check(read(cfg) == original, "steam: removed again");

                // 6) Нет config.json / битый config.json: файлы стоят, настройки не тронуты, ошибка понятная
                System.IO.File.Delete(cfg);
                System.IO.File.Delete(backup);
                makeZip(manifestOk);
                err = null;
                try { AppOps.InstallBundle(ark, st, zip); } catch (Exception e) { err = e.Message; }
                Check(err == Millennium.EnableFailed && System.IO.File.Exists(System.IO.Path.Combine(plug, "plugin.json")) && !System.IO.File.Exists(cfg) && !System.IO.File.Exists(backup), "steam: no config.json — files in place, says so");
                AppOps.Uninstall(ark, new AppStatus { Path = AppOps.Expand(ark.Marker) }, false);
                Check(!System.IO.Directory.Exists(plug) && !System.IO.File.Exists(cfg), "steam: removal without config.json works");
                byte[] broken = utf.GetBytes("{ \"themes\": { \"activeTheme\": \"Zehn\", }");
                System.IO.File.WriteAllBytes(cfg, broken);
                makeZip(manifestOk);
                err = null;
                try { AppOps.InstallBundle(ark, st, zip); } catch (Exception e) { err = e.Message; }
                Check(err == Millennium.EnableFailed && System.IO.File.Exists(System.IO.Path.Combine(theme, "skin.json")) && same(bytes(cfg), broken) && !System.IO.File.Exists(backup), "steam: a broken config.json — files in place, the file untouched");
                err = null;
                try { AppOps.Uninstall(ark, new AppStatus { Path = AppOps.Expand(ark.Marker) }, false); } catch (Exception e) { err = e.Message; }
                Check(err == Millennium.RestoreFailed && !System.IO.Directory.Exists(plug) && same(bytes(cfg), broken), "steam: removal with a broken config.json removes the folders and says the settings were not restored");
                System.IO.File.WriteAllBytes(cfg, new byte[] { 0xEF, 0xBB, 0xBF, 0x7B, 0x22, 0xFF, 0x22, 0x7D });   // не UTF-8
                makeZip(manifestOk);
                err = null;
                try { AppOps.InstallBundle(ark, st, zip); } catch (Exception e) { err = e.Message; }
                Check(err == Millennium.EnableFailed && System.IO.File.ReadAllBytes(cfg).Length == 8, "steam: a config.json that is not UTF-8 is not touched");
                try { AppOps.Uninstall(ark, new AppStatus { Path = AppOps.Expand(ark.Marker) }, false); } catch { }
                Check(System.IO.File.ReadAllBytes(cfg).Length == 8 && !System.IO.Directory.Exists(plug), "steam: removal leaves a config.json that is not UTF-8 alone");

                // 7) Без манифеста — имена по id; набор поставлен руками (тема уже наша, «как было» не запомнено) — удаление ставит «default»
                System.IO.File.WriteAllText(cfg, "\uFEFF" + config("arkada", list(new string[] { "arkada", "size-on-disk" })), utf);   // с меткой BOM
                System.IO.File.Delete(backup);
                makeZip(null);
                off = AppOps.InstallBundle(ark, st, zip);
                Check(off.Count == 0 && read(cfg) == config("arkada", list(new string[] { "arkada", "size-on-disk" })) && bytes(cfg)[0] == (byte)'{', "steam: no manifest — nothing is replaced; a BOM is dropped");
                Check(Millennium.ReadMemory(plug).Before == null, "steam: our own theme is not remembered as the previous one");
                AppOps.Uninstall(ark, new AppStatus { Path = AppOps.Expand(ark.Marker) }, false);
                Check(read(cfg) == config("default", list(new string[] { "size-on-disk" })), "steam: removal without a remembered theme sets «default»");

                // 8) В config.json нет нужных разделов — добавляются в конец тем же отступом; прежняя тема удалена — «default»
                System.IO.File.WriteAllText(cfg, "{\r\n  \"general\": {\r\n    \"one\": 1\r\n  }\r\n}", utf);
                makeZip(manifestOk);
                AppOps.InstallBundle(ark, st, zip);
                Check(read(cfg) == "{\r\n  \"general\": {\r\n    \"one\": 1\r\n  },\r\n  \"themes\": {\r\n    \"activeTheme\": \"arkada\"\r\n  },\r\n  \"plugins\": {\r\n    \"enabledPlugins\": [\r\n      \"arkada\"\r\n    ]\r\n  }\r\n}", "steam: missing sections are added with the same indentation");
                AppOps.Uninstall(ark, new AppStatus { Path = AppOps.Expand(ark.Marker) }, false);
                Check(read(cfg) == "{\r\n  \"general\": {\r\n    \"one\": 1\r\n  },\r\n  \"themes\": {\r\n    \"activeTheme\": \"default\"\r\n  },\r\n  \"plugins\": {\r\n    \"enabledPlugins\": []\r\n  }\r\n}", "steam: an empty plugin list is written as []");
                System.IO.File.WriteAllText(cfg, original, utf);
                makeZip(manifestOk);
                AppOps.InstallBundle(ark, st, zip);
                System.IO.Directory.Delete(System.IO.Path.Combine(mil, "themes", "Zehn"), true);
                System.IO.Directory.Delete(System.IO.Path.Combine(mil, "plugins", "steam-share"), true);
                AppOps.Uninstall(ark, new AppStatus { Path = AppOps.Expand(ark.Marker) }, false);
                Check(read(cfg) == config("default", list(new string[] { "dotastats", "size-on-disk" })), "steam: a previous theme or plugin that is gone is not brought back");

                // 9) Нет Millennium — карточка это знает (кнопка steambrew.app), ставить отказывается как раньше
                System.IO.Directory.Delete(mil, true);
                AppOps.Refresh(ark, look);
                Check(look.NoHost && !look.Installed, "steam: without Millennium the card knows it");
                makeZip(manifestOk);
                err = null;
                try { AppOps.InstallBundle(ark, st, zip); } catch (Exception e) { err = e.Message; }
                Check(err == ark.RequiresHint, "steam: without Millennium the install says what is needed");
            }
            finally
            {
                Environment.SetEnvironmentVariable(Steam.TestDir, null);
                Environment.SetEnvironmentVariable(Steam.TestRunning, null);
                try { System.IO.Directory.Delete(tmp, true); } catch { }
            }
        }

        static byte[] Gzip(byte[] data)
        {
            var ms = new System.IO.MemoryStream();
            using (var z = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionMode.Compress)) z.Write(data, 0, data.Length);
            return ms.ToArray();
        }

        // Карта в формате electron-builder для данных data: блоки заданной длины с offset; сумма блока — SHA-256 в base64
        // (какие суммы у electron-builder, неважно: core.txt их только сравнивает)
        internal static string MapJson(byte[] data, long offset, long[] sizes)
        {
            var sums = new System.Collections.Generic.List<object>();
            var lens = new System.Collections.Generic.List<object>();
            long pos = offset;
            using (var sha = System.Security.Cryptography.SHA256.Create())
                foreach (long n in sizes) { sums.Add(Convert.ToBase64String(sha.ComputeHash(data, (int)pos, (int)n))); lens.Add(n); pos += n; }
            var file = new System.Collections.Generic.Dictionary<string, object> { { "name", "file" }, { "offset", offset }, { "checksums", sums }, { "sizes", lens } };
            return Json.Write(new System.Collections.Generic.Dictionary<string, object> { { "version", "2" }, { "files", new object[] { file } } });
        }

        // Блоки по block байт подряд, последний — сколько осталось
        internal static long[] Even(long length, long block)
        {
            var list = new System.Collections.Generic.List<long>();
            for (long at = 0; at < length; at += block) list.Add(Math.Min(block, length - at));
            return list.ToArray();
        }

        static string Sha(byte[] data)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
        }

        // Обновление по карте блоков: разбор карты, план, сборка, запас — всё без сети
        static void BlockMapChecks()
        {
            var utf = System.Text.Encoding.UTF8;
            var rnd = new Random(7);
            var old = new byte[800];
            rnd.NextBytes(old);
            Func<int, byte[]> block = delegate(int i) { var b = new byte[100]; Array.Copy(old, i * 100, b, 0, 100); return b; };
            var fresh = new byte[100]; rnd.NextBytes(fresh);
            var other = new byte[100]; rnd.NextBytes(other);
            var head = new byte[10]; rnd.NextBytes(head);
            var tail = new byte[5]; rnd.NextBytes(tail);
            // Новый файл: заголовок вне карты, блоки 0,1 как были, новый, 3,4 как были, 6 и 5 поменялись местами, новый, хвост вне карты
            var parts = new byte[][] { head, block(0), block(1), fresh, block(3), block(4), block(6), block(5), other, tail };
            var ms = new System.IO.MemoryStream();
            foreach (byte[] p in parts) ms.Write(p, 0, p.Length);
            byte[] neu = ms.ToArray();
            string oldJson = MapJson(old, 0, Even(800, 100)), newJson = MapJson(neu, 10, Even(800, 100));

            // Разбор: gzip, сырой deflate и просто JSON — одно и то же; мусор и пустота — «карты нет»
            BlockMap om = BlockMap.Parse(Gzip(utf.GetBytes(oldJson)));
            Check(om != null && om.Offset == 0 && om.Sizes.Length == 8 && om.Sizes[7] == 100 && om.End == 800 && om.Sums[0] == Convert.ToBase64String(System.Security.Cryptography.SHA256.Create().ComputeHash(block(0))),"a gzip block map is read");
            var deflated = new System.IO.MemoryStream();
            using (var z = new System.IO.Compression.DeflateStream(deflated, System.IO.Compression.CompressionMode.Compress)) { byte[] b = utf.GetBytes(newJson); z.Write(b, 0, b.Length); }
            BlockMap nm = BlockMap.Parse(deflated.ToArray());
            Check(nm != null && nm.Offset == 10 && nm.End == 810, "a raw deflate block map is read");
            BlockMap plain = BlockMap.Parse(utf.GetBytes(newJson));
            Check(plain != null && plain.Offset == 10 && plain.Sums[2] == nm.Sums[2], "a plain JSON block map is read");
            var junk = new byte[300]; rnd.NextBytes(junk);
            Check(BlockMap.Parse(junk) == null && BlockMap.Parse(new byte[0]) == null && BlockMap.Parse(null) == null && BlockMap.Parse(Gzip(junk)) == null, "junk or an empty file is no block map");
            Check(BlockMap.Parse(utf.GetBytes("{\"version\":\"2\",\"files\":[{\"name\":\"file\",\"offset\":0,\"checksums\":[\"a\",\"b\"],\"sizes\":[5]}]}")) == null
                && BlockMap.Parse(utf.GetBytes("{\"version\":\"2\",\"files\":[{\"name\":\"file\",\"offset\":0,\"checksums\":[\"a\"],\"sizes\":[0]}]}")) == null
                && BlockMap.Parse(utf.GetBytes("{\"version\":\"2\",\"files\":[]}")) == null && BlockMap.Parse(utf.GetBytes("[1,2]")) == null, "a block map that does not add up is no block map");

            // План: что берётся из прежнего файла и откуда, что качается
            Func<PatchPlan, string> show = delegate(PatchPlan p)
            {
                if (p == null) return "full";
                var sb = new System.Text.StringBuilder();
                foreach (Piece x in p.Pieces) sb.Append(x.Local ? "L" + x.At + "-" + (x.At + x.Length) + "@" + x.From + " " : "R" + x.At + "-" + (x.At + x.Length) + " ");
                return sb.ToString().Trim();
            };
            PatchPlan plan = Patch.Make(om, 800, nm, neu.Length, 0, 100, 0.7);
            Check(show(plan) == "R0-10 L10-210@0 R210-310 L310-510@300 L510-610@600 L610-710@500 R710-815", "the plan reuses unchanged blocks and fetches the rest, got " + show(plan));
            Check(plan != null && plan.Requests == 3 && plan.Download == 10 + 100 + 105, "the plan counts what goes over the network");
            PatchPlan close = Patch.Make(om, 800, nm, neu.Length, 200, 100, 0.7);
            Check(show(close) == "R0-310 L310-510@300 L510-610@600 L610-710@500 R710-815" && close.Requests == 2 && close.Download == 415, "ranges with a small gap between them become one request, got " + show(close));
            Check(Patch.Make(om, 800, nm, neu.Length, 200, 100, 0.4) == null, "too much to fetch — the whole file instead");
            Check(Patch.Make(om, 800, nm, neu.Length, 0, 2, 0.7) == null, "too many requests — the whole file instead");
            Check(Patch.Make(om, 800, nm, neu.Length) == null, "a tiny file with the default gap is fetched whole");
            Check(Patch.Make(om, 799, nm, neu.Length, 0, 100, 0.7) == null && Patch.Make(om, 800, nm, 809, 0, 100, 0.7) == null && Patch.Make(null, 800, nm, neu.Length, 0, 100, 0.7) == null,
                "a map larger than its file means no partial download");
            PatchPlan same = Patch.Make(om, 800, om, 800, 0, 100, 0.7);
            Check(show(same) == "L0-800@0" && same.Requests == 0 && same.Download == 0, "the same file needs nothing from the network");

            // Сборка: из прежнего файла и подставного «сервера» выходит ровно новый файл
            int asked = 0;
            Func<long, long, System.IO.Stream> server = delegate(long at, long length) { asked++; return new System.IO.MemoryStream(neu, (int)at, (int)length, false); };
            var built = new System.IO.MemoryStream();
            long got = 0;
            string hash = Patch.Assemble(plan, new System.IO.MemoryStream(old, false), server, built, delegate(long n) { got = n; });
            Check(Convert.ToBase64String(built.ToArray()) == Convert.ToBase64String(neu) && hash == Sha(neu), "the assembled file equals the new one byte for byte");
            Check(asked == plan.Requests && got == plan.Download, "assembly asks only the planned ranges and counts them, got " + asked + " requests, " + got + " bytes");
            built = new System.IO.MemoryStream();
            Check(Patch.Assemble(close, new System.IO.MemoryStream(old, false), server, built, null) == Sha(neu), "merged ranges assemble the same file");
            // Прежний файл испорчен — сумма не сходится, и такой файл не ставится
            var broken = (byte[])old.Clone();
            broken[350] ^= 0xFF;
            Check(Patch.Assemble(plan, new System.IO.MemoryStream(broken, false), server, new System.IO.MemoryStream(), null) != Sha(neu), "a damaged old file gives a different checksum");
            Func<Func<long, long, System.IO.Stream>, bool> fails = delegate(Func<long, long, System.IO.Stream> f)
            {
                try { Patch.Assemble(plan, new System.IO.MemoryStream(old, false), f, new System.IO.MemoryStream(), null); return false; }
                catch { return true; }
            };
            Check(fails(delegate(long at, long length) { return new System.IO.MemoryStream(neu, (int)at, (int)length - 1, false); }), "a range shorter than asked is refused");
            Check(fails(delegate(long at, long length) { return new System.IO.MemoryStream(neu, (int)at, (int)Math.Min(length + 1, neu.Length - at), false); }), "a range longer than asked is refused");
            Check(fails(delegate(long at, long length) { throw new System.Net.WebException("no network"); }), "a network failure stops the assembly");

            // Релиз помнит адрес карты; чужая карта и карта под другим именем не считаются; старые записи читаются
            var app = new AppEntry { Repo = "cxxperman/two", Asset = "Two-Setup-*.exe" };
            string sha = new string('b', 64), dl = "https://github.com/cxxperman/two/releases/download/";
            Release r = Releases.Pick(app, @"[
                { ""tag_name"": ""v2.0.0"", ""assets"": [
                    { ""name"": ""Two-Setup-2.0.0.exe.blockmap"", ""size"": 3, ""browser_download_url"": """ + dl + @"v2.0.0/Two-Setup-2.0.0.exe.blockmap"" },
                    { ""name"": ""Two-Setup-2.0.0.exe"", ""size"": 9, ""browser_download_url"": """ + dl + @"v2.0.0/Two-Setup-2.0.0.exe"", ""digest"": ""sha256:" + sha + @""" } ] },
                { ""tag_name"": ""v1.0.0"", ""assets"": [
                    { ""name"": ""Two-Setup-1.0.0.exe"", ""size"": 9, ""browser_download_url"": """ + dl + @"v1.0.0/Two-Setup-1.0.0.exe"", ""digest"": ""sha256:" + sha + @""" } ] }
            ]");
            Check(r != null && r.Version == new Version(2, 0, 0) && r.Name == "Two-Setup-2.0.0.exe" && r.MapUrl == dl + "v2.0.0/Two-Setup-2.0.0.exe.blockmap", "the block map next to the file is found");
            Release back = r == null ? null : Release.From(Json.Parse(Json.Write(r.ToDict())));
            Check(back != null && back.MapUrl == r.MapUrl && back.Url == r.Url && back.Sha == r.Sha, "a release with a block map survives saving and loading");
            Release foreign = Releases.Pick(app, @"[ { ""tag_name"": ""v2.0.0"", ""assets"": [
                    { ""name"": ""Two-Setup-2.0.0.exe"", ""size"": 9, ""browser_download_url"": """ + dl + @"v2.0.0/Two-Setup-2.0.0.exe"", ""digest"": ""sha256:" + sha + @""" },
                    { ""name"": ""Two-Setup-2.0.0.exe.blockmap"", ""size"": 3, ""browser_download_url"": ""https://github.com/someone/else/releases/download/v2.0.0/Two-Setup-2.0.0.exe.blockmap"" },
                    { ""name"": ""Two-Setup-1.9.0.exe.blockmap"", ""size"": 3, ""browser_download_url"": """ + dl + @"v2.0.0/Two-Setup-1.9.0.exe.blockmap"" } ] } ]");
            Check(foreign != null && foreign.MapUrl == null, "a block map from another repository or for another file is ignored");
            Release legacy = Release.From(Json.Parse("{\"version\":\"1.0.0\",\"url\":\"" + dl + "v1.0.0/Two-Setup-1.0.0.exe\",\"sha\":\"" + sha + "\",\"name\":\"Two-Setup-1.0.0.exe\",\"size\":\"9\"}"));
            Check(legacy != null && legacy.MapUrl == null && legacy.Size == 9, "a release saved before block maps loads without one");
            Release none = Release.From(Json.Parse(Json.Write(legacy.ToDict())));
            Check(none != null && none.MapUrl == null, "a release without a block map stays without one after saving");

            // Запас: кладётся переносом, заменяет прежний, стирается; файл из запаса установка не уносит
            Check(Stash.Root.StartsWith(System.IO.Path.GetTempPath(), StringComparison.OrdinalIgnoreCase), "the self-test keeps its stash in a temporary folder");
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "core.txt-stash-" + System.Diagnostics.Process.GetCurrentProcess().Id);
            System.IO.Directory.CreateDirectory(tmp);
            try
            {
                string f1 = System.IO.Path.Combine(tmp, "Two-Setup-1.0.0.exe"), f2 = System.IO.Path.Combine(tmp, "Two-Setup-2.0.0.exe");
                System.IO.File.WriteAllBytes(f1, old);
                string in1 = Stash.Put("selftest-two", f1, utf.GetBytes(oldJson));
                string file; byte[] map;
                Check(in1 != f1 && !System.IO.File.Exists(f1) && System.IO.File.Exists(in1) && Stash.Holds(in1) && !Stash.Holds(f2), "a downloaded file moves into the stash, no second copy");
                Check(Stash.Find("selftest-two", out file, out map) && file == in1 && BlockMap.Parse(map) != null, "the stash gives back the file and its map");
                System.IO.File.WriteAllBytes(f2, neu);
                string in2 = Stash.Put("selftest-two", f2, utf.GetBytes(newJson));
                Check(System.IO.File.Exists(in2) && !System.IO.File.Exists(in1) && System.IO.Directory.GetFiles(System.IO.Path.GetDirectoryName(in2)).Length == 2, "a new file replaces the previous one: one file and one map");
                Check(Stash.Find("selftest-two", out file, out map) && file == in2 && BlockMap.Parse(map).Offset == 10, "the stash holds the newest file");
                Check(Stash.Put("..", f2, utf.GetBytes(newJson)) == f2 && Stash.Put("selftest-two", f2, null) == f2, "no stash without a map or for a strange id");

                // Переносное приложение из запаса — копией: запас остаётся для следующего обновления
                AppOps.HomeOverride = System.IO.Path.Combine(tmp, "home");
                string target = System.IO.Path.Combine(AppOps.HomeOverride, "Two", "Two.exe");
                AppOps.Install(new AppEntry { Id = "selftest-two", Name = "Two", Kind = "portable", Exe = "Two.exe", Process = "CoreTxtNoSuchProcess" }, new AppStatus { Path = target }, in2);
                Check(System.IO.File.Exists(target) && System.IO.File.Exists(in2), "installing from the stash copies the file and keeps the stash");

                Stash.Clear("selftest-two");
                Check(!Stash.Find("selftest-two", out file, out map) && !System.IO.Directory.Exists(System.IO.Path.GetDirectoryName(in2)), "the stash of an app is wiped");
            }
            finally { AppOps.HomeOverride = null; try { System.IO.Directory.Delete(tmp, true); } catch { } }
        }

        // Движение без окна (как на снимке): бегущая полоса стоит отрезком, а не залита целиком; бесконечное движение
        // помнит, что должно идти, но не идёт, и смена «Меньше движения» его не запускает. С окном — в --motion.
        static void MotionChecks()
        {
            var bar = new Progress(System.Windows.Media.Colors.Orange);
            bar.Root.Measure(new Size(300, 3));
            bar.Root.Arrange(new Rect(0, 0, 300, 3));
            bar.Busy = true;
            var fill = (System.Windows.Controls.Border)((System.Windows.Controls.Grid)bar.Root.Child).Children[1];
            Check(fill.Width > 0 && fill.Width < 150, "a busy bar that cannot move is a segment, not a full bar (width " + fill.Width + ")");
            Check(Motion.Wants(bar.Root) && !Motion.Looping(bar.Root), "a busy bar off screen wants to run but does not");
            Ui.ForceReducedMotion = true;
            Ui.ForceReducedMotion = false;
            Check(Motion.Wants(bar.Root) && !Motion.Looping(bar.Root), "switching reduced motion does not start a loop off screen");
            bar.Busy = false;
            Check(!Motion.Wants(bar.Root) && fill.Width == 0, "an idle bar is empty again");
            var dot = new System.Windows.Shapes.Ellipse();
            Motion.Blink(dot, true);
            Check(Motion.Wants(dot) && !Motion.Looping(dot) && dot.Opacity == 1, "a blink off screen stays still");
            Motion.Blink(dot, false);
            Check(!Motion.Wants(dot), "a blink switched off is forgotten");
        }

        static void Checks()
        {
            Check(State.FilePath.StartsWith(System.IO.Path.GetTempPath(), StringComparison.OrdinalIgnoreCase), "the self-test keeps its state in a temporary folder");
            MotionChecks();
            Check(Recorder.SceneName(null) == "hero" && Recorder.SceneName("menu") == "menu" && Recorder.SceneName("nope") == null, "--record knows its scenes and starts with hero by default");
            var apps = Catalog.Read(@"{ ""apps"": [
                { ""id"": ""one"", ""name"": ""One"", ""kind"": ""portable"", ""repo"": ""cxxperman/one"", ""asset"": ""One.exe"", ""exe"": ""One.exe"", ""process"": ""One"", ""color"": ""#F08A4B"" },
                { ""id"": ""two"", ""name"": ""Two"", ""kind"": ""installer"", ""repo"": ""cxxperman/two"", ""asset"": ""Two-Setup-*.exe"", ""installed"": ""%TEMP%\\two.exe"" },
                { ""id"": ""evil"", ""name"": ""Evil"", ""kind"": ""portable"", ""repo"": ""someone/else"", ""asset"": ""x.exe"", ""exe"": ""x.exe"" },
                { ""id"": ""path"", ""name"": ""Path"", ""kind"": ""portable"", ""repo"": ""cxxperman/p"", ""asset"": ""x.exe"", ""exe"": ""..\\x.exe"" },
                { ""id"": ""new"", ""name"": ""New"", ""kind"": ""something-from-the-future"" },
                { ""id"": ""one"", ""name"": ""Twice"", ""kind"": ""integration"", ""marker"": ""x"" },
                { ""id"": ""link"", ""name"": ""Link"", ""kind"": ""integration"", ""marker"": ""%TEMP%\\m.txt"", ""via"": ""one"" }
            ] }");
            Check(apps.Count == 3, "catalog keeps the three valid entries, got " + apps.Count);
            Check(apps.Count > 0 && apps[0].Color == System.Windows.Media.Color.FromRgb(0xF0, 0x8A, 0x4B), "colour is read");
            Check(Catalog.Apps.Count == 0 || true, "");
            Catalog.Load();
            Check(Catalog.Apps.Count >= 4, "built-in catalog loads");

            Check(Releases.AssetMatches("Aura-Setup-*.exe", "Aura-Setup-0.26.2.exe"), "asset pattern matches");
            Check(!Releases.AssetMatches("Aura-Setup-*.exe", "Aura-Setup-0.26.2.exe.blockmap"), "asset pattern is anchored");
            Check(!Releases.AssetMatches("Kapsula.exe", "Kapsula.exe.sha256"), "exact asset name is exact");

            var app = new AppEntry { Repo = "cxxperman/one", Asset = "One.exe" };
            string sha = new string('a', 64);
            string feed = @"[
                { ""tag_name"": ""v9.0.0"", ""draft"": true, ""assets"": [ { ""name"": ""One.exe"", ""size"": 5, ""browser_download_url"": ""https://github.com/cxxperman/one/releases/download/v9.0.0/One.exe"", ""digest"": ""sha256:" + sha + @""" } ] },
                { ""tag_name"": ""v3.0.0"", ""assets"": [ { ""name"": ""One.exe"", ""size"": 5, ""browser_download_url"": ""https://example.com/One.exe"" } ] },
                { ""tag_name"": ""nightly"", ""assets"": [ { ""name"": ""One.exe"", ""size"": 5, ""browser_download_url"": ""https://github.com/cxxperman/one/releases/download/nightly/One.exe"" } ] },
                { ""tag_name"": ""v1.2.0"", ""assets"": [ { ""name"": ""One.exe"", ""size"": 7, ""browser_download_url"": ""https://github.com/cxxperman/one/releases/download/v1.2.0/One.exe"", ""digest"": ""sha256:" + sha + @""" } ] },
                { ""tag_name"": ""v1.10.0"", ""prerelease"": true, ""assets"": [ { ""name"": ""One.exe"", ""size"": 9, ""browser_download_url"": ""https://github.com/cxxperman/one/releases/download/v1.10.0/One.exe"", ""digest"": ""sha256:" + sha + @""" } ] },
                { ""tag_name"": ""v2.0.0"", ""assets"": [ { ""name"": ""Other.exe"", ""size"": 5, ""browser_download_url"": ""https://github.com/cxxperman/one/releases/download/v2.0.0/Other.exe"" } ] }
            ]";
            Release r = Releases.Pick(app, feed);
            Check(r != null && r.Version == new Version(1, 10, 0), "newest usable release is 1.10.0, got " + (r == null ? "none" : r.Version.ToString()));
            Check(r != null && r.Size == 9 && r.Sha == sha, "size and checksum are read");
            Release back = r == null ? null : Release.From(Json.Parse(Json.Write(r.ToDict())));
            Check(back != null && back.Version == r.Version && back.Url == r.Url && back.Sha == r.Sha && back.Size == r.Size, "release survives saving and loading");
            Check(Releases.Pick(app, "[]") == null, "no releases — nothing to install");

            var s = new AppStatus { Path = "x", Version = new Version(1, 9, 0), Latest = r };
            Check(s.UpdateAvailable, "1.10.0 is newer than 1.9.0");
            s.Version = new Version(1, 10, 0);
            Check(!s.UpdateAvailable, "same version is not an update");

            // Одна папка на всё: переносная программа переезжает в общий дом, лишняя копия снаружи убирается
            {
                string home = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "core.txt-home-" + System.Diagnostics.Process.GetCurrentProcess().Id);
                string away = System.IO.Path.Combine(home, "elsewhere");
                System.IO.Directory.CreateDirectory(away);
                AppOps.HomeOverride = System.IO.Path.Combine(home, "dev.txt");
                try
                {
                    var one = new AppEntry { Id = "selftest-home", Name = "One", Kind = "portable", Exe = "One.exe", Process = "CoreTxtNoSuchProcess" };
                    string outside = System.IO.Path.Combine(away, "One.exe"), inside = System.IO.Path.Combine(AppOps.HomeOverride, "One", "One.exe");
                    System.IO.File.WriteAllText(outside, "app");
                    var st = new AppStatus { Path = outside };
                    Check(AppOps.Outside(one, st), "a program outside the home folder is noticed");
                    string moved = AppOps.Gather(one, st);
                    Check(System.IO.File.Exists(inside) && !System.IO.File.Exists(outside) && !System.IO.Directory.Exists(away), "it moves into the home folder and the empty old folder goes away");
                    Check(moved == inside && !State.Paths.ContainsKey("selftest-home"), "a move returns the new path and leaves State to the window");
                    Check(!AppOps.Outside(one, new AppStatus { Path = inside }), "inside the home folder there is nothing to move");
                    Check(AppOps.Gather(one, new AppStatus { Path = inside }) == null, "nothing to move — no path to remember");
                    System.IO.Directory.CreateDirectory(away);
                    System.IO.File.WriteAllText(outside, "copy");
                    AppOps.Gather(one, new AppStatus { Path = outside });
                    Check(!System.IO.File.Exists(outside) && System.IO.File.ReadAllText(inside) == "app", "a second copy outside is removed, the one at home is kept");
                    Check(!AppOps.Outside(new AppEntry { Kind = "installer", Installed = "x" }, new AppStatus { Path = outside }), "what an installer placed is never moved");
                }
                finally { AppOps.HomeOverride = null; try { System.IO.Directory.Delete(home, true); } catch { } }
                Check(AppOps.PathFromCommand("\"C:\\A b\\Kapsula.exe\" --wait") == "C:\\A b\\Kapsula.exe" && AppOps.PathFromCommand("C:\\X\\Dock.exe --tray") == "C:\\X\\Dock.exe" && AppOps.PathFromCommand("") == null, "the program path is read from an autostart entry");
                Check(AppOps.ReplacePath("\"c:\\old\\Kapsula.exe\" --wait", "C:\\Old\\Kapsula.exe", "D:\\new\\Kapsula.exe") == "\"D:\\new\\Kapsula.exe\" --wait", "an autostart entry follows the program to its new place");
            }

            // Временная папка: пробная сборка оттуда — не установленное приложение, core.txt её не запоминает и не запускает
            {
                AppOps.TempOverride = @"C:\Fake\Temp\";
                try
                {
                    Check(AppOps.InTemp(@"C:\Fake\Temp\a\Smena.exe"), "a file inside the temporary folder is noticed");
                    Check(!AppOps.InTemp(@"C:\Fake\Temp2\Smena.exe"), "a sibling folder with the same prefix is not the temporary folder");
                    Check(!AppOps.InTemp(@"C:\Fake\Programs\Smena.exe"), "a file elsewhere is not in the temporary folder");
                    Check(!AppOps.InTemp(null) && !AppOps.InTemp(""), "an empty path is not in the temporary folder");
                }
                finally { AppOps.TempOverride = null; }

                string pid = System.Diagnostics.Process.GetCurrentProcess().Id.ToString();
                string tdir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "core.txt-temp-" + pid);
                string thome = tdir + "-home";
                try
                {
                    System.IO.Directory.CreateDirectory(tdir);
                    string texe = System.IO.Path.Combine(tdir, "One.exe");
                    System.IO.File.WriteAllText(texe, "app");
                    var one = new AppEntry { Id = "selftest-temp", Name = "One", Kind = "portable", Exe = "One.exe", Process = "CoreTxtNoSuchProcess" };
                    State.Paths["selftest-temp"] = texe;
                    AppOps.HomeOverride = System.IO.Path.Combine(thome, "dev.txt");
                    var st = new AppStatus();
                    AppOps.Refresh(one, st);
                    Check(st.Path == null, "a program remembered inside the temporary folder is not taken as installed");
                    Check(!State.Paths.ContainsKey("selftest-temp"), "the remembered path in the temporary folder is dropped");
                    bool launched = false;
                    try { AppOps.Launch(texe); launched = true; } catch { }
                    Check(!launched, "a program from the temporary folder is not launched");
                }
                finally
                {
                    AppOps.HomeOverride = null;
                    State.Paths.Remove("selftest-temp");
                    try { System.IO.Directory.Delete(tdir, true); } catch { }
                    try { System.IO.Directory.Delete(thome, true); } catch { }
                }
            }

            // Проверка карточек: один снимок процессов вместо обхода на каждое имя, версия файла запоминается,
            // а окно перерисовывается, только если что-то поменялось
            {
                var none = ProcSnap.Take(new string[] { "CoreTxtNoSuchProcess" });
                Check(!none.Has("CoreTxtNoSuchProcess") && none.Paths("CoreTxtNoSuchProcess").Count == 0 && System.Diagnostics.Process.GetProcessesByName("CoreTxtNoSuchProcess").Length == 0, "the process snapshot agrees with the old lookup for a missing process");
                using (var me = System.Diagnostics.Process.GetCurrentProcess())
                {
                    var mine = ProcSnap.Take(new string[] { me.ProcessName });
                    string path = me.MainModule.FileName;
                    Check(mine.Has(me.ProcessName.ToUpperInvariant()) && new System.Collections.Generic.List<string>(mine.Paths(me.ProcessName)).Exists(delegate(string p) { return string.Equals(p, path, StringComparison.OrdinalIgnoreCase); }), "the process snapshot finds a running process and its file, like MainModule");
                }
                Check(!ProcSnap.Take(new string[0]).Has("Core") && !DiscordInstall.Running(null), "an empty snapshot has nothing running");

                string vdir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "core.txt-version-" + System.Diagnostics.Process.GetCurrentProcess().Id);
                try
                {
                    System.IO.Directory.CreateDirectory(vdir);
                    string exe = System.IO.Path.Combine(vdir, "Copy.exe"), self = typeof(Program).Assembly.Location;
                    Version mine = typeof(Program).Assembly.GetName().Version;
                    mine = new Version(mine.Major, mine.Minor, mine.Build);
                    System.IO.File.Copy(self, exe);
                    Check(AppOps.FileVersion(exe) == mine && AppOps.FileVersion(exe) == mine, "the file version is read, and read again from memory");
                    System.IO.File.WriteAllText(exe, "not a program any more");
                    Check(AppOps.FileVersion(exe) == new Version(0, 0, 0), "a changed file is read anew, not taken from memory");
                    System.IO.File.Copy(self, exe, true);
                    Check(AppOps.FileVersion(exe) == mine, "the version comes back with the program");
                    Check(AppOps.FileVersion(System.IO.Path.Combine(vdir, "none.exe")) == null, "a missing file has no version");

                    // Состояние: то же самое второй раз окно не перерисовывает
                    var seen = new AppEntry { Id = "selftest-seen", Name = "One", Kind = "portable", Exe = "Copy.exe", Process = "CoreTxtNoSuchProcess" };
                    AppOps.HomeOverride = vdir;   // папка проверки во временной папке — но это «дом», значит, путь годится
                    State.Paths["selftest-seen"] = exe;
                    var st = new AppStatus();
                    var procs = ProcSnap.Take(AppOps.ProcessNames(new AppEntry[] { seen }));
                    Check(AppOps.Apply(seen, st, AppOps.Look(seen, AppOps.SavedPath(seen), procs)) && st.Path == exe && st.Version == mine && !st.Running, "the first check changes the card");
                    int checks = st.Checks;
                    Check(!AppOps.Apply(seen, st, AppOps.Look(seen, AppOps.SavedPath(seen), procs)) && st.Checks == checks + 1, "the same answer again changes nothing, but counts as a check");
                    st.Running = true;
                    Check(!AppOps.Apply(seen, st, AppOps.Look(seen, AppOps.SavedPath(seen), null)) && st.Running, "a check without processes leaves «running» as it was");
                    Check(AppOps.Apply(seen, st, AppOps.Look(seen, AppOps.SavedPath(seen), procs)) && !st.Running, "a process that is gone is a change");
                    var r1 = new Release { Version = new Version(1, 2, 3), Url = "u" };
                    var a1 = new AppStatus { Path = "x", Version = new Version(1, 0, 0), Latest = r1 };
                    var a2 = new AppStatus { Path = "X", Version = new Version(1, 0, 0), Latest = new Release { Version = new Version(1, 2, 3), Url = "u" } };
                    Check(Seen.Of(a1).Same(Seen.Of(a2)), "the same state compares equal");
                    a2.Lost = true;
                    Check(!Seen.Of(a1).Same(Seen.Of(a2)), "a lost plugin is a change");
                    a2.Lost = false; a2.Latest = new Release { Version = new Version(1, 3, 0), Url = "u" };
                    Check(!Seen.Of(a1).Same(Seen.Of(a2)), "a new release is a change");
                    a2.Latest = r1; a2.Path = null;
                    Check(!Seen.Of(a1).Same(Seen.Of(a2)), "an app that disappeared is a change");
                }
                finally
                {
                    AppOps.HomeOverride = null;
                    State.Paths.Remove("selftest-seen");
                    try { System.IO.Directory.Delete(vdir, true); } catch { }
                }
            }

            // Удаление: программа уходит вместе с пустой папкой; настройки — только по просьбе и только из профиля
            {
                string home = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "core.txt-remove-" + System.Diagnostics.Process.GetCurrentProcess().Id);
                AppOps.HomeOverride = System.IO.Path.Combine(home, "dev.txt");
                try
                {
                    string exe = System.IO.Path.Combine(AppOps.HomeOverride, "One", "One.exe"), data = System.IO.Path.Combine(home, "data");
                    var one = new AppEntry { Id = "selftest-remove", Name = "One", Kind = "portable", Exe = "One.exe", Process = "CoreTxtNoSuchProcess", Data = data };
                    Action seed = delegate
                    {
                        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(exe)); System.IO.File.WriteAllText(exe, "app");
                        System.IO.Directory.CreateDirectory(System.IO.Path.Combine(data, "deep")); System.IO.File.WriteAllText(System.IO.Path.Combine(data, "deep", "settings.txt"), "x");
                    };
                    seed();
                    State.Paths["selftest-remove"] = exe;
                    bool forget = AppOps.Uninstall(one, new AppStatus { Path = exe }, false);
                    Check(!System.IO.File.Exists(exe) && !System.IO.Directory.Exists(System.IO.Path.GetDirectoryName(exe)), "the program and its empty folder are removed");
                    Check(forget && State.Paths.ContainsKey("selftest-remove"), "removal says the path is to be forgotten and leaves State to the window");
                    State.Paths.Remove("selftest-remove");
                    Check(System.IO.File.Exists(System.IO.Path.Combine(data, "deep", "settings.txt")), "settings stay unless asked");
                    seed();
                    AppOps.Uninstall(one, new AppStatus { Path = exe }, true);
                    Check(!System.IO.Directory.Exists(data), "settings are erased when asked");
                    Check(!AppOps.Uninstall(one, new AppStatus(), true), "not installed — nothing is done, nothing to forget");
                    seed();
                    bool left = false;
                    // Папка вне профиля — её стирать нельзя; и её нет, так что даже ошибка проверки ничего бы не стёрла
                    try { AppOps.Uninstall(new AppEntry { Id = "selftest-remove", Name = "One", Kind = "portable", Exe = "One.exe", Process = "CoreTxtNoSuchProcess", Data = "C:\\core.txt-selftest-no-such-folder" }, new AppStatus { Path = exe }, true); }
                    catch (DataLeft) { left = true; }
                    Check(left && !System.IO.File.Exists(exe), "the program is gone but its settings are not safe to erase — DataLeft, so the window still forgets the path");
                }
                finally { AppOps.HomeOverride = null; try { System.IO.Directory.Delete(home, true); } catch { } }

                string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                Check(AppOps.SafeDataDir(System.IO.Path.Combine(roaming, "Kapsula")) && !AppOps.SafeDataDir(roaming) && !AppOps.SafeDataDir(roaming + "\\") && !AppOps.SafeDataDir("C:\\") && !AppOps.SafeDataDir("C:\\Windows\\Temp") && !AppOps.SafeDataDir(System.IO.Path.Combine(roaming, "..", "..", "Documents")) && !AppOps.SafeDataDir(""), "only a folder inside the user's profile may be erased as settings");
                var withData = Catalog.Read(@"{ ""apps"": [
                    { ""id"": ""a"", ""name"": ""A"", ""kind"": ""portable"", ""repo"": ""cxxperman/a"", ""asset"": ""A.exe"", ""exe"": ""A.exe"", ""data"": ""%APPDATA%\\dev.txt\\a"" },
                    { ""id"": ""b"", ""name"": ""B"", ""kind"": ""portable"", ""repo"": ""cxxperman/b"", ""asset"": ""B.exe"", ""exe"": ""B.exe"", ""data"": ""%APPDATA%"" },
                    { ""id"": ""c"", ""name"": ""C"", ""kind"": ""portable"", ""repo"": ""cxxperman/c"", ""asset"": ""C.exe"", ""exe"": ""C.exe"", ""data"": ""%USERPROFILE%\\Documents"" },
                    { ""id"": ""d"", ""name"": ""D"", ""kind"": ""portable"", ""repo"": ""cxxperman/d"", ""asset"": ""D.exe"", ""exe"": ""D.exe"", ""data"": ""%APPDATA%\\..\\x"" }
                ] }");
                Check(withData.Count == 4 && withData[0].Data != null && withData[1].Data == null && withData[2].Data == null && withData[3].Data == null, "the catalogue may name a settings folder only inside the profile");
                string ux, ua;
                Check(AppOps.SplitCommand("\"C:\\P\\Uninstall Aura.exe\" /currentuser /S", out ux, out ua) && ux == "C:\\P\\Uninstall Aura.exe" && ua == "/currentuser /S", "an uninstall command is split into the program and its arguments");
            }

            DiscordChecks();
            JsonDocChecks();
            SteamChecks();
            WindhawkChecks();
            JournalChecks();
            BlockMapChecks();

            // Набор (тема и плагин для Steam): принимается только в папку Steam и раскладывается строго по своим местам
            {
                var bundles = Catalog.Read(@"{ ""apps"": [
                    { ""id"": ""ok"", ""name"": ""Ok"", ""kind"": ""bundle"", ""repo"": ""cxxperman/x"", ""asset"": ""x.zip"", ""marker"": ""{steam}\\millennium\\plugins\\x\\plugin.json"", ""requires"": ""{steam}\\millennium"",
                      ""targets"": [ { ""from"": ""plugin/"", ""to"": ""{steam}\\millennium\\plugins\\x"" }, { ""from"": ""theme/"", ""to"": [ ""{steam}\\millennium\\themes\\x"", ""{steam}\\steamui\\skins\\x"" ] } ] },
                    { ""id"": ""out"", ""name"": ""Out"", ""kind"": ""bundle"", ""repo"": ""cxxperman/x"", ""asset"": ""x.zip"", ""marker"": ""{steam}\\a\\m.json"", ""targets"": [ { ""from"": ""plugin/"", ""to"": ""C:\\Windows\\x"" } ] },
                    { ""id"": ""up"", ""name"": ""Up"", ""kind"": ""bundle"", ""repo"": ""cxxperman/x"", ""asset"": ""x.zip"", ""marker"": ""{steam}\\a\\m.json"", ""targets"": [ { ""from"": ""plugin/"", ""to"": ""{steam}\\..\\x"" } ] },
                    { ""id"": ""exe"", ""name"": ""Exe"", ""kind"": ""bundle"", ""repo"": ""cxxperman/x"", ""asset"": ""x.exe"", ""marker"": ""{steam}\\a\\m.json"", ""targets"": [ { ""from"": ""plugin/"", ""to"": ""{steam}\\a"" } ] }
                ] }");
                Check(bundles.Count == 1 && bundles[0].Id == "ok" && bundles[0].Targets.Count == 2 && bundles[0].Targets[1].To.Count == 2, "a bundle may only target the Steam folder, got " + bundles.Count);

                string bdir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "core.txt-bundle-" + System.Diagnostics.Process.GetCurrentProcess().Id);
                System.IO.Directory.CreateDirectory(bdir);
                try
                {
                    string zipPath = System.IO.Path.Combine(bdir, "b.zip");
                    Action<string, string[]> make = delegate(string path, string[] names)
                    {
                        if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
                        using (var fs = System.IO.File.Create(path))
                        using (var z = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Create))
                            foreach (string n in names) using (var w = new System.IO.StreamWriter(z.CreateEntry(n).Open())) w.Write(n);
                    };
                    make(zipPath, new string[] { "plugin/plugin.json", "plugin/.millennium/Dist/index.js", "theme\\skin.json", "readme.txt" });
                    string p1 = System.IO.Path.Combine(bdir, "plugins", "x"), p2 = System.IO.Path.Combine(bdir, "themes", "x");
                    var parts = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, string>> {
                        new System.Collections.Generic.KeyValuePair<string, string>("plugin/", p1), new System.Collections.Generic.KeyValuePair<string, string>("theme/", p2) };
                    AppOps.ExtractBundle(zipPath, parts);
                    Check(System.IO.File.Exists(System.IO.Path.Combine(p1, "plugin.json")) && System.IO.File.Exists(System.IO.Path.Combine(p1, ".millennium", "Dist", "index.js")) && System.IO.File.Exists(System.IO.Path.Combine(p2, "skin.json")), "bundle parts land in their folders");
                    Check(System.IO.Directory.GetFiles(bdir, "readme.txt", System.IO.SearchOption.AllDirectories).Length == 0, "files outside the listed folders are not extracted");
                    make(zipPath, new string[] { "plugin/../../evil.txt" });
                    bool refused = false;
                    try { AppOps.ExtractBundle(zipPath, parts); } catch { refused = true; }
                    Check(refused && !System.IO.File.Exists(System.IO.Path.Combine(bdir, "evil.txt")), "a path that climbs out of the folder is refused");
                    make(zipPath, new string[] { "other/a.txt" });
                    refused = false;
                    try { AppOps.ExtractBundle(zipPath, parts); } catch { refused = true; }
                    Check(refused, "an archive without the expected folder is refused");
                }
                finally { try { System.IO.Directory.Delete(bdir, true); } catch { } }
            }

            // Сценарии: пока условие верно, настройка держится; потом возвращается как было
            {
                var states = new System.Collections.Generic.Dictionary<string, object>();
                var sent = new System.Collections.Generic.List<string>();
                var on = new System.Collections.Generic.HashSet<string> { "call-aura-on" };
                Func<bool, object> aura = delegate(bool power) { return Json.Parse("{\"groups\":[{\"items\":[{\"key\":\"power\",\"type\":\"switch\",\"value\":" + (power ? "true" : "false") + "}]}]}"); };
                var sc = new Scenarios(
                    delegate(string topic) { object v; return states.TryGetValue(topic, out v) ? v : null; },
                    delegate(string target, string key, object value) { sent.Add(target + "." + key + "=" + value); states["aura.settings"] = aura(value is bool && (bool)value); },
                    delegate(string id) { return on.Contains(id); });
                states["maska.voice"] = Json.Parse("{\"inCall\":true}");
                sc.Update();
                Check(sent.Count == 0 && !sc.IsActive("call-aura-on"), "scenario waits until the target app is connected");
                states["aura.settings"] = aura(false);
                sc.Update();
                Check(sent.Count == 1 && sent[0] == "aura.power=True" && sc.IsActive("call-aura-on"), "call starts — Aura is switched on");
                sc.Update();
                Check(sent.Count == 1, "nothing is sent twice");
                states["maska.voice"] = Json.Parse("{\"inCall\":false}");
                sc.Update();
                Check(sent.Count == 2 && sent[1] == "aura.power=False" && !sc.IsActive("call-aura-on"), "call ends — Aura goes back to off");

                sent.Clear();
                states["aura.settings"] = aura(true);   // была включена ещё до звонка
                states["maska.voice"] = Json.Parse("{\"inCall\":true}");
                sc.Update();
                states.Remove("maska.voice");   // Discord закрыли посреди звонка
                sc.Update();
                Check(sent.Count == 0, "what was already on is left alone, before and after");

                states["aura.settings"] = aura(false);
                states["maska.voice"] = Json.Parse("{\"inCall\":true}");
                sc.Update();
                on.Clear();   // сценарий выключили посреди звонка
                sc.Update();
                Check(sent.Count == 2 && sent[1] == "aura.power=False", "switching a running scenario off restores the setting");

                sent.Clear();
                on.Add("call-aura-on");
                states["maska.voice"] = Json.Parse("{\"inCall\":true}");
                sc.Update();
                states["aura.settings"] = aura(false);   // человек сам выключил Aura во время звонка
                states["maska.voice"] = Json.Parse("{\"inCall\":false}");
                sc.Update();
                Check(sent.Count == 1, "a setting changed by hand meanwhile is not overwritten");
                Check(!Scenarios.Truthy(null, null) && Scenarios.Truthy(Json.Parse("{}"), null) && !Scenarios.Truthy(Json.Parse("{\"mute\":0}"), "mute"), "conditions read the state correctly");
            }

            // Мелочи вида и поведения: подписи, раскладка, порядок карточек, место окна
            {
                const long mb = 1024 * 1024;
                Check(Releases.Megabytes(34 * mb + 700000, 151 * mb) == "34 из 151 МБ", "download progress is shown in megabytes, got " + Releases.Megabytes(34 * mb + 700000, 151 * mb));
                Check(Releases.Megabytes(450000, 2 * mb + 100000) == "0,4 из 2,1 МБ", "a small file is counted in tenths, got " + Releases.Megabytes(450000, 2 * mb + 100000));
                Check(Releases.Megabytes(5, 0) == "" && Releases.Megabytes(999 * mb, 20 * mb) == "20 из 20 МБ", "progress never runs past the total");

                Check(Errors.Short(new WebException("The remote name could not be resolved")) == Errors.Offline, "no network is said in Russian");
                var resetUtc = GitHubLimit.Until("1795134000", DateTime.UtcNow);
                Check(resetUtc == new DateTime(2026, 11, 20, 0, 20, 0, DateTimeKind.Utc) && GitHubLimit.Until("x", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)) == new DateTime(2026, 1, 1, 1, 0, 0, DateTimeKind.Utc), "GitHub limit reset time is read from the header, an hour if missing");
                Check(Errors.Short(new GitHubLimit(resetUtc)) == Errors.Limit(resetUtc.ToLocalTime()) && Errors.Limit(new DateTime(2026, 1, 1, 18, 37, 0)) == "GitHub временно ограничил проверки — попробуйте после 18:37", "a GitHub request limit is not called a network problem");
                Check(Errors.Short(new System.IO.IOException("The process cannot access the file", unchecked((int)0x80070020))) == Errors.Busy, "a locked file asks to close the app");
                Check(Errors.Short(new System.IO.IOException("read failed", new System.Net.Sockets.SocketException(10054))) == Errors.Offline, "a dropped download is a network problem");
                Check(Errors.Short(new UnauthorizedAccessException("Access to the path is denied.")) == Errors.Denied, "no access to the folder is said in Russian");
                Check(Errors.Short(new Exception("Контрольная сумма файла не совпала с релизом")) == Errors.Checksum, "a checksum mismatch has a short phrase");
                var foreign = new InvalidOperationException("Something odd happened");
                Check(Errors.Short(foreign) == Errors.Unknown && Errors.Detail(foreign) == "Something odd happened", "an unknown error keeps its text only for the tooltip");
                var own = new Exception("Установщик не закончил работу за десять минут");
                Check(Errors.Short(own) == own.Message && Errors.Detail(own) == null, "our own messages are shown as they are");
                var st = new AppStatus();
                st.Fail("Не удалось запустить", new UnauthorizedAccessException("denied"));
                Check(st.Error == "Не удалось запустить: нет доступа к папке" && st.ErrorDetail == "denied", "an error after a colon continues in lower case, got " + st.Error);
                st.Clear();
                Check(st.Error == null && st.ErrorDetail == null, "clearing an error clears its details");
                Check(!st.Launching, "nothing is launching by default");
                st.LaunchUntil = DateTime.UtcNow.AddSeconds(6);
                Check(st.Launching, "an app is launching until it is seen running");
                st.Running = true;
                Check(!st.Launching, "a running app is no longer launching");

                double x = 5000, y = -300, w = 3000, h = 200;
                State.Fit(ref x, ref y, ref w, ref h, 0, 0, 1920, 1040, 1000, 600);
                Check(w == 1920 && h == 600 && x == 0 && y == 0, "a window is brought back onto the screen, got " + x + "," + y + " " + w + "x" + h);
                x = 300; y = 200; w = 1200; h = 700;
                State.Fit(ref x, ref y, ref w, ref h, 0, 0, 1920, 1040, 1000, 600);
                Check(x == 300 && y == 200 && w == 1200 && h == 700, "a window that fits stays where it was");
                x = -1900; y = 500; w = 1120; h = 720;
                State.Fit(ref x, ref y, ref w, ref h, -1920, 0, 1920, 1040, 1000, 600);
                Check(x == -1900 && y == 320, "a window on the left monitor stays there, got " + x + "," + y);

                Check(MainWindow.Columns(640) == 1 && MainWindow.Columns(860) == 2 && MainWindow.Columns(1239) == 2 && MainWindow.Columns(1600) == 3, "card columns follow the width");
                Check(MainWindow.AllLost(5, 5) && !MainWindow.AllLost(5, 4) && !MainWindow.AllLost(0, 0), "no connection is reported only when every request failed");
                // Выход, закрытие окна и самообновление ждут работу, которую нельзя оборвать (AnyBusy — это Waiting), и
                // Проводник, остановленный нами и не вернувшийся: уйди core.txt, его некому было бы вернуть
                var idle = new Phase[] { Phase.Idle, Phase.Idle };
                Check(MainWindow.Waiting(null, false, false, false, idle) == null && MainWindow.Waiting(null, false, false, false, new Phase[0]) == null, "exit: nothing running — nothing to wait for");
                Check(MainWindow.Waiting("Останавливаю Проводник…", false, false, false, idle) == "Дождитесь: останавливаю Проводник…" && MainWindow.Waiting("", false, false, false, idle) == "Дождитесь: меняю оформление Windows…", "exit: a Windhawk action is busy (AnyBusy) and says what it is doing");
                Check(MainWindow.Waiting("Запускаю Проводник…", true, true, true, new Phase[] { Phase.Installing }) == "Дождитесь: запускаю Проводник…", "exit: a Windhawk action is named first");
                Check(MainWindow.Waiting(null, false, false, true, idle) == "Дождитесь конца переноса в общую папку", "exit: gathering into one folder is busy");
                Check(MainWindow.Waiting(null, false, false, false, new Phase[] { Phase.Removing, Phase.Downloading }) == "Дождитесь конца установки" && MainWindow.Waiting(null, false, false, false, new Phase[] { Phase.Idle, Phase.Installing }) == "Дождитесь конца установки", "exit: a download or an install is busy");
                Check(MainWindow.Waiting(null, false, false, false, new Phase[] { Phase.Idle, Phase.Removing }) == "Дождитесь конца удаления", "exit: a removal is busy");
                Check(MainWindow.Waiting(null, false, true, false, idle) == "Проводник ещё не запущен — запустите его в разделе «Оформление Windows»" && MainWindow.ShellDownText == MainWindow.Waiting(null, false, true, false, idle),
                    "exit: Explorer stopped by us and not back — the window does not close (nor does «Выход»), the bottom line says where to start it");
                Check(MainWindow.Waiting(null, false, true, true, new Phase[] { Phase.Installing }) == MainWindow.ShellDownText, "exit: Explorer that is not back is named before installs and gathering");
                // Проводник возвращается после прошлого запуска (RecoverShell): его фоновый поток умер бы вместе с процессом
                Check(MainWindow.Waiting(null, true, false, false, idle) == "Дождитесь: возвращаю Проводник после прошлого запуска…" && MainWindow.RecoveringText == MainWindow.Waiting(null, true, true, true, new Phase[] { Phase.Installing }),
                    "exit: while Explorer left stopped by the last run is being brought back the window waits for it, and says so first");
                Check(MainWindow.Waiting("Ставлю моды…", true, false, false, idle) == "Дождитесь: ставлю моды…", "exit: a Windhawk action is named even before bringing Explorer back");
                // Окно папки — тоже explorer.exe: пока идёт действие с модами, Проводник возвращается или остановлен нами, его не открываем
                Check(MainWindow.FolderBlocked(null, false, false) == null, "folder: nothing going on — the folder opens");
                Check(MainWindow.FolderBlocked("Ставлю моды…", false, false) == "Дождитесь: ставлю моды…" && MainWindow.FolderBlocked("Запускаю Проводник…", true, true) == "Дождитесь: запускаю Проводник…", "folder: during a Windhawk action — «Дождитесь: …» instead of a folder window");
                Check(MainWindow.FolderBlocked(null, false, true) == "Проводник ещё не запущен — запустите его в разделе «Оформление Windows»", "folder: Explorer stopped by us and not back — says where to start it, as the window does on closing");
                Check(MainWindow.FolderBlocked(null, true, false) == MainWindow.RecoveringText, "folder: while Explorer is being brought back after the last run the folder does not open");
                // Строка про Проводник, сказанная при попытке открыть папку, уходит сама, когда он вернулся
                Check(MainWindow.ShellNoticeStale(MainWindow.ShellDownText, false, false) && !MainWindow.ShellNoticeStale(MainWindow.ShellDownText, true, false)
                    && MainWindow.ShellNoticeStale(MainWindow.RecoveringText, false, false) && !MainWindow.ShellNoticeStale(MainWindow.RecoveringText, false, true)
                    && !MainWindow.ShellNoticeStale("Не удалось сохранить настройки", false, false) && !MainWindow.ShellNoticeStale(null, false, false),
                    "bottom line: «Проводник ещё не запущен» and «возвращаю Проводник» go away by themselves once Explorer is back; other lines stay");
                // Итог «не запустился» в разделе устаревает, когда Проводник вернули другим путём
                bool okNote;
                Check(SettingsPage.ShellNoteStale(Windhawk.Said(Windhawk.ShellDown, "restore", out okNote)) && SettingsPage.ShellNoteStale(SettingsPage.ShellAgainFailed)
                    && !SettingsPage.ShellNoteStale("Проводник запущен") && !SettingsPage.ShellNoteStale(Windhawk.Said(Windhawk.Done, "install", out okNote)) && !SettingsPage.ShellNoteStale(null),
                    "windows section: «Проводник не запустился» goes once Explorer is back without us; other results stay");
                // Крестик: в трей — только когда ничего не идёт. Во время действия с модами и возврата Проводника после
                // прошлого запуска (Closing передаёт их вместе) окно не прячется: они могут кончиться без Проводника, а с ним
                // пропал бы и трей
                Check(MainWindow.HideToTray(false, false, false, true, true) && !MainWindow.HideToTray(false, true, false, true, true) && !MainWindow.HideToTray(false, false, true, true, true)
                    && !MainWindow.HideToTray(true, false, false, true, true) && !MainWindow.HideToTray(false, false, false, false, true) && !MainWindow.HideToTray(false, false, false, true, false),
                    "closing: hidden to the tray only when no Windhawk action runs, Explorer is not being brought back and is not down");
                // Возврат Проводника после прошлого запуска кончился, а Проводник лежит — окно показывается на разделе с
                // кнопкой «Запустить Проводник». Возврат ещё идёт, кончился удачно или его не было — не показывается
                Check(MainWindow.ShowAfterRecovery(true, false, true) && !MainWindow.ShowAfterRecovery(true, false, false) && !MainWindow.ShowAfterRecovery(true, true, true)
                    && !MainWindow.ShowAfterRecovery(false, true, true) && !MainWindow.ShowAfterRecovery(false, false, true) && !MainWindow.ShowAfterRecovery(false, false, false),
                    "explorer on launch: the window shows itself only when bringing Explorer back has just ended and Explorer is still down");
                // Перенос самого core.txt (он после этого закрывается) ждёт и Проводник: иначе закрыться не дали бы, а копия
                // прождала бы зря
                Check(MainWindow.MayMoveSelf(false, false, null, false, false) && !MainWindow.MayMoveSelf(true, false, null, false, false) && !MainWindow.MayMoveSelf(false, true, null, false, false)
                    && !MainWindow.MayMoveSelf(false, false, "", false, false) && !MainWindow.MayMoveSelf(false, false, null, true, false) && !MainWindow.MayMoveSelf(false, false, null, false, true),
                    "gather: core.txt moves itself only when nothing runs and Explorer is neither down nor being brought back");
                // Первый запуск: нижней строки нет, но «Дождитесь…» в ней видно, пока работа идёт
                Check(MainWindow.WelcomeBottom("Дождитесь конца установки", "Дождитесь конца установки") && !MainWindow.WelcomeBottom(null, null) && !MainWindow.WelcomeBottom(null, "Не удалось сохранить настройки") && !MainWindow.WelcomeBottom("Дождитесь конца установки", "другое"), "welcome: the bottom line shows only while it says «Дождитесь…»");
                // Завершение сеанса: при действии с модами, пока возврат Проводника ждёт помощника прошлого запуска или пока
                // Проводник, остановленный нами, не вернулся, просим Windows подождать
                Check(!Program.EndingRefused(false, false, false) && Program.EndingRefused(true, false, false) && Program.EndingRefused(false, true, false) && Program.EndingRefused(false, false, true),
                    "session end: refused during a Windhawk action, while the last run's helper may still write, or while Explorer stopped by us is not back");
                Check(MainWindow.AccentOf(null) == Tokens.Palette.Brand && MainWindow.AccentOf("") == Tokens.Palette.Brand && MainWindow.AccentOf("nonsense") == Tokens.Palette.Brand
                    && MainWindow.AccentOf("#0A84FF") == System.Windows.Media.Color.FromRgb(0x0A, 0x84, 0xFF), "the accent falls back to the brand colour");
                var order = MainWindow.MergeOrder(new string[] { "new", "aura", "dock" }, new string[] { "aura", "gone-busy", "gone-idle", "dock" }, delegate(string id) { return id == "gone-busy" || id == "aura"; });
                Check(string.Join(",", order.ToArray()) == "new,aura,dock,gone-busy", "a catalogue update keeps a card that is still working, got " + string.Join(",", order.ToArray()));

                Status.Kind kind;
                Check(ScenariosPage.Note(true, false, new string[] { "arkada.txt" }, out kind) == "не работает: нет arkada.txt" && kind == Status.Kind.Warn, "an enabled scenario without its apps says it does not work");
                Check(ScenariosPage.Note(true, true, new string[0], out kind) == "действует сейчас" && kind == Status.Kind.Ok, "an active scenario says so");
                Check(ScenariosPage.Note(false, false, new string[] { "maska.txt", "aura.txt" }, out kind) == "не подключены: maska.txt, aura.txt" && kind == Status.Kind.None, "a disabled scenario only names what is missing");
                Check(ScenariosPage.Note(true, false, new string[0], out kind) == null && ScenariosPage.Note(false, false, null, out kind) == null, "a scenario that simply waits says nothing");

                Check(!SettingsPage.UseChips(new string[] { "Обычный", "Жёсткий" }) && !SettingsPage.UseChips(new string[] { "Не выравнивать", "−18 LUFS", "−16 LUFS", "−14 LUFS" }), "short choices sit in a row");
                Check(SettingsPage.UseChips(new string[] { "dock.txt", "Компактная панель Windows", "dock.txt и панель Windows" }) && SettingsPage.UseChips(new string[] { "1", "2", "3", "4", "5" }), "long or many choices become chips");
                var item = Json.Parse("{\"key\":\"bar\",\"type\":\"choice\",\"label\":\"Внизу\",\"hint\":\"a\",\"value\":\"dock\",\"options\":[{\"value\":\"dock\",\"label\":\"dock.txt\"},{\"value\":\"both\",\"label\":\"Оба\"}]}");
                string sig = SettingsPage.ItemSig(item);
                item["value"] = "both"; item["hint"] = "b";
                Check(SettingsPage.ItemSig(item) == sig, "a new value or hint does not rebuild the settings row");
                item["label"] = "Вверху";
                Check(SettingsPage.ItemSig(item) != sig, "a new label does rebuild it");
                // «Замены Windows»: закрытое на доработку и не установленное — без «Установить» (у dock.txt релизы есть,
                // кнопка поставила бы убранную версию); уже стоит — как у всех
                var soonApp = new AppEntry { Id = "dock", Name = "Dock", Kind = "portable", Soon = true };
                var plainApp = new AppEntry { Id = "smena", Name = "Smena", Kind = "portable" };
                Check(SettingsPage.ReplaceKindOf(soonApp, new AppStatus(), false) == "soon" && SettingsPage.ReplaceKindOf(soonApp, new AppStatus(), true) == "soon", "replacements: an app in development that is not installed offers no install button");
                Check(SettingsPage.ReplaceKindOf(soonApp, new AppStatus { Path = "x" }, false) == "open" && SettingsPage.ReplaceKindOf(soonApp, new AppStatus { Path = "x" }, true) == "item", "replacements: an app in development that is installed works as usual");
                Check(SettingsPage.ReplaceKindOf(plainApp, new AppStatus(), false) == "install" && SettingsPage.ReplaceKindOf(plainApp, new AppStatus { Path = "x" }, false) == "open" && SettingsPage.ReplaceKindOf(plainApp, new AppStatus { Path = "x" }, true) == "item", "replacements: a released app — install, open or its setting");
                // dock.txt 0.8 ничего не заменяет: его строка — вид родной панели задач (настройка taskbar) со своими словами,
                // а прежних настроек bar и winKey у него больше нет
                string[] taskbarRow = null, smenaRow = null;
                bool stale = false;
                foreach (string[] row in SettingsPage.Replaced)
                {
                    if ((row[1] == "dock" && (row[2] == "bar" || row[2] == "winKey")) || row[0].Contains("Пуск")) stale = true;
                    if (row[1] == "dock" && row[2] == "taskbar") taskbarRow = row;
                    if (row[1] == "smena") smenaRow = row;
                }
                Check(!stale, "replacements: no row points to the old dock settings bar and winKey, and there is no Start button row");
                Check(taskbarRow != null && taskbarRow[0] == "Панель задач"
                    && SettingsPage.ReplaceHint(taskbarRow, "install", "dock.txt") == "Компактной или обычной её переключает dock.txt"
                    && SettingsPage.ReplaceHint(taskbarRow, "open", "dock.txt") == "dock.txt не запущен — откройте его, чтобы сменить вид панели задач. Выбранный вид остаётся и без него"
                    && SettingsPage.ReplaceHint(taskbarRow, "soon", "dock.txt") == "Это будет делать dock.txt. Пока приложение в разработке, работает то, что в Windows",
                    "replacements: the taskbar row points to dock «taskbar» and has its own install and open texts; «soon» stays generic");
                Check(smenaRow != null && smenaRow[0] == "Переключение окон Alt+Tab" && smenaRow[2] == "replace"
                    && SettingsPage.ReplaceHint(smenaRow, "install", "smena.txt") == "Заменяет smena.txt. Пока его нет, работает то, что в Windows"
                    && SettingsPage.ReplaceHint(smenaRow, "open", "smena.txt") == "smena.txt не запущен — пока он закрыт, работает то, что в Windows"
                    && SettingsPage.ReplaceHint(smenaRow, "item", "smena.txt") == null, "replacements: the Alt+Tab row keeps the generic texts");
                // Первый запуск: выбранное, которое каталог потом закрыл на доработку, не ставится и строкой «ждёт очереди»
                // на третьем шаге не висит — его нет в списке, а если всё же дошло до установки, строка говорит почему
                Check(MainWindow.HeldBack(soonApp, new AppStatus()) == "В разработке — пока не ставится" && MainWindow.HeldBack(soonApp, new AppStatus { Path = "x" }) == null
                    && MainWindow.HeldBack(plainApp, new AppStatus()) == null, "install: an app in development that is not installed is refused with a reason; installed or released — not");
                var pendingIds = MainWindow.WithoutHeld(new string[] { "kapsula", "dock", "metla", "gone" }, delegate(string id) { return id == "dock"; });
                Check(string.Join(",", pendingIds.ToArray()) == "kapsula,metla,gone", "first run: an app closed for development after it was chosen drops out of the queue, the rest keep their order");
            }

            // Семья: core.family и «Не беспокоить»
            {
                long now = 1800000000000L;
                Check(CoreFamily.FocusExpired(true, now - 1, now) && CoreFamily.FocusExpired(true, now, now), "«do not disturb» whose end has come turns off");
                Check(!CoreFamily.FocusExpired(true, 0, now) && !CoreFamily.FocusExpired(true, now + 60000, now) && !CoreFamily.FocusExpired(false, now - 1, now), "until switched off, or still ahead, or off — nothing to do");
                Check(CoreFamily.FocusUntil(60, now) == now + 3600000 && CoreFamily.FocusUntil(0, now) == 0 && CoreFamily.FocusUntil(-5, now) == 0 && CoreFamily.FocusUntil(double.NaN, now) == 0, "minutes become an end time; none — until switched off");
                Check(CoreFamily.FocusUntil(1e12, now) == now + CoreFamily.MaxFocusMinutes * 60000, "a huge time is capped at a week");
                Check(CoreFamily.Minutes(30) == 30 && CoreFamily.Minutes("15") == 15 && CoreFamily.Minutes(null) == 0 && CoreFamily.Minutes(true) == 0 && CoreFamily.Minutes("x") == 0, "minutes are read from the command");

                var fam = CoreFamily.Make(true, true, true, now + 60000, true, "cs2");
                var data = fam.ToData();
                var fields = new System.Collections.Generic.List<string>(data.Keys);
                fields.Sort(StringComparer.Ordinal);
                Check(string.Join(",", fields.ToArray()) == "focus,focusUntil,game,gameApp,tray", "core.family has exactly the protocol fields, got " + string.Join(",", fields.ToArray()));
                var trip = FamilyState.From(Json.Parse(Json.Write(data)));
                Check(trip != null && trip.Tray && trip.Focus && trip.FocusUntil == now + 60000 && trip.Game && trip.GameApp == "cs2", "core.family survives the trip through the hub");
                Check(Json.Write(CoreFamily.Make(true, true, false, 0, false, null).ToData()) == "{\"tray\":true,\"focus\":false,\"focusUntil\":0,\"game\":false,\"gameApp\":\"\"}", "core.family looks exactly as in PROTOCOL.md");
                Check(!CoreFamily.Make(true, false, false, 0, false, null).Tray && !CoreFamily.Make(false, true, false, 0, false, null).Tray, "one tray icon only when the setting is on and core.txt really has its icon");
                var off = CoreFamily.Make(true, true, false, now + 5, false, "cs2");
                Check(off.FocusUntil == 0 && off.GameApp == "", "focus off has no end time; no game has no game name");

                var t = new DateTime(2026, 11, 19, 14, 0, 0, DateTimeKind.Local);
                Check(CoreFamily.Until(t.AddMinutes(90), t) == "15:30" && CoreFamily.Until(t.AddHours(19), t) == "завтра, 09:00" && CoreFamily.Until(new DateTime(2026, 11, 25, 9, 0, 0, DateTimeKind.Local), t) == "25 ноября, 09:00",
                    "the end is said as a time, «tomorrow» or a date, got " + CoreFamily.Until(new DateTime(2026, 11, 25, 9, 0, 0, DateTimeKind.Local), t));
                long until = (long)(t.AddMinutes(90).ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
                Check(CoreFamily.FocusLabel(CoreFamily.Make(true, true, true, until, false, null), t) == "Не беспокоить до 15:30", "the tray item says until when, got " + CoreFamily.FocusLabel(CoreFamily.Make(true, true, true, until, false, null), t));
                Check(CoreFamily.FocusLabel(CoreFamily.Make(true, true, true, 0, false, null), t) == "Не беспокоить" && CoreFamily.FocusLabel(CoreFamily.Make(true, true, false, until, false, null), t) == "Не беспокоить" && CoreFamily.FocusLabel(null, t) == "Не беспокоить", "without an end time the item is plain");
                Check(CoreFamily.Cut("  metla.txt ", 60) == "metla.txt" && CoreFamily.Cut(new string('а', 250), 200).Length == 200 && CoreFamily.Cut(null, 5) == "", "island notices are trimmed to the protocol limits");

                // Команда show: какую страницу открыть
                Func<object, string> show = delegate(object p) { return CoreFamily.ShowPage(p == null ? new System.Collections.Generic.Dictionary<string, object>() : Hub.Msg("page", p)); };
                Check(show("games") == "games" && show("keys") == "keys" && show(" General ") == "general" && show("app:kapsula") == "app:kapsula" && show("replace") == "replace", "known pages are opened");
                Check(show(null) == null && show("nonsense") == null && show("app:") == null && show("app:../x") == null && show("app:Kap sula") == null && show(5) == null && CoreFamily.ShowPage(null) == null, "an unknown page just shows the window");

                // Команда focus.set: on обязательно, minutes — по желанию
                bool fon;
                double fmin;
                Check(CoreFamily.FocusArgs(Hub.Msg("on", true, "minutes", 30), out fon, out fmin) == null && fon && fmin == 30, "focus.set with minutes is understood");
                Check(CoreFamily.FocusArgs(Hub.Msg("on", false), out fon, out fmin) == null && !fon && fmin == 0, "focus.set off is understood");
                Check(CoreFamily.FocusArgs(Hub.Msg("on", "yes"), out fon, out fmin) != null && CoreFamily.FocusArgs(new System.Collections.Generic.Dictionary<string, object>(), out fon, out fmin) != null && CoreFamily.FocusArgs(null, out fon, out fmin) != null, "focus.set without a clear on is refused");

                // Через настоящий хаб (без сети): core.family ждёт тех, кто подпишется позже, focus.set доходит до core.txt
                var hub = new Hub(null, false);
                var toCore = new System.Collections.Generic.List<System.Collections.Generic.Dictionary<string, object>>();
                var toApp = new System.Collections.Generic.List<System.Collections.Generic.Dictionary<string, object>>();
                var coreClient = hub.Open(delegate(System.Collections.Generic.Dictionary<string, object> m) { toCore.Add(m); }, null);
                hub.Receive(coreClient, MainWindow.Hello());
                hub.Receive(coreClient, Hub.Msg("type", "state", "topic", CoreFamily.Topic, "data", CoreFamily.Make(true, true, true, 0, false, null).ToData()));
                var appClient = hub.Open(delegate(System.Collections.Generic.Dictionary<string, object> m) { toApp.Add(m); }, null);
                hub.Receive(appClient, Hub.Msg("type", "hello", "v", 1, "app", "smena", "name", "smena.txt", "version", "0.5.0", "commands", new object[] { "tray.run" }));
                hub.Receive(appClient, Hub.Msg("type", "subscribe", "topics", new object[] { CoreFamily.Topic, "hub.apps" }));
                FamilyState heard = null;
                object appsNow = null;
                foreach (var m in toApp)
                {
                    if (Json.Str(m, "type") != "state") continue;
                    if (Json.Str(m, "topic") == CoreFamily.Topic && Json.Str(m, "from") == "core") heard = FamilyState.From(m["data"]);
                    if (Json.Str(m, "topic") == "hub.apps") appsNow = m["data"];
                }
                Check(heard != null && heard.Tray && heard.Focus && !heard.Game, "an app that connects later still hears core.family");
                Check(CoreFamily.Has(appsNow, "core", "show") && CoreFamily.Has(appsNow, "core", Family.FocusSet), "core.txt says it understands show and focus.set");
                hub.Receive(appClient, Hub.Msg("type", "command", "id", "smena-1", "to", "core", "name", Family.FocusSet, "args", Hub.Msg("on", true)));
                Check(toCore.Exists(delegate(System.Collections.Generic.Dictionary<string, object> m) { return Json.Str(m, "type") == "command" && Json.Str(m, "name") == Family.FocusSet && Json.Str(m, "from") == "smena"; }), "focus.set from an app reaches core.txt");
            }

            // Семья: пункты с полем section, общее меню в трее, кто что умеет и горячие клавиши
            {
                var st = Json.Parse("{\"groups\":[{\"title\":\"Клавиши\",\"items\":[{\"key\":\"replace\",\"type\":\"switch\"},{\"key\":\"games\",\"type\":\"switch\",\"section\":\"games\"}]},{\"title\":\"Запуск\",\"items\":[{\"key\":\"autostart\",\"type\":\"switch\",\"section\":\"startup\"},{\"key\":\"share\",\"type\":\"switch\",\"section\":\"family\"}]},{\"title\":\"Другое\",\"items\":[{\"key\":\"odd\",\"type\":\"switch\",\"section\":\"somewhere\"}]}]}");
                var own = CoreFamily.OwnGroups(st);
                Check(own.Count == 2 && own[0].Key == "Клавиши" && own[0].Value.Count == 1 && Json.Str(own[0].Value[0], "key") == "replace" && own[1].Key == "Другое", "the app page keeps its own items; a group that moved away entirely disappears");
                Check(CoreFamily.ItemsIn(st, "games").Count == 1 && Json.Str(CoreFamily.ItemsIn(st, "startup")[0], "key") == "autostart" && CoreFamily.ItemsIn(st, "family").Count == 1 && CoreFamily.ItemsIn(null, "games").Count == 0, "items with a section go to the shared pages");
                Check(string.Join(",", CoreFamily.MovedTo(st).ToArray()) == "games,startup,family" && CoreFamily.MovedTo(Json.Parse("{\"groups\":[]}")).Count == 0, "where the items went is known");
                Check(CoreFamily.SectionOf(Json.Parse("{\"section\":\"somewhere\"}")) == null && CoreFamily.SectionOf(Json.Parse("{\"section\":\"games\"}")) == "games", "an unknown section stays on the app page");
                Check(CoreFamily.MovedHint(new System.Collections.Generic.List<string> { "games" }) == "Поведение в играх — в разделе «Игры»"
                    && CoreFamily.MovedHint(CoreFamily.MovedTo(st)) == "Запуск и обновления, связь с другими приложениями — в разделе «Общие»; поведение в играх — в разделе «Игры»"
                    && CoreFamily.MovedHint(new System.Collections.Generic.List<string>()) == null, "the app page says what moved and where, got " + CoreFamily.MovedHint(CoreFamily.MovedTo(st)));

                var catalog = new System.Collections.Generic.List<AppEntry> { new AppEntry { Id = "kapsula", Name = "Kapsula", Sprite = new string[] { "#E" } }, new AppEntry { Id = "aura", Name = "Aura" }, new AppEntry { Id = "smena", Name = "Smena" }, new AppEntry { Id = "dock", Name = "Dock" } };
                var states = new System.Collections.Generic.Dictionary<string, object>();
                Func<string, object> get = delegate(string topic) { object v; return states.TryGetValue(topic, out v) ? v : null; };
                states["smena.tray"] = Json.Parse("{\"items\":[{\"key\":\"show\",\"label\":\"Открыть\"},{\"key\":\"pause\",\"label\":\"Приостановить\",\"check\":true}]}");
                states["kapsula.tray"] = Json.Parse("{\"items\":[{\"key\":\"a\",\"label\":\"1\"},{\"key\":\"b\",\"label\":\"2\",\"enabled\":false},{\"label\":\"без ключа\"},{\"key\":\"c\",\"label\":\"3\"},{\"key\":\"d\",\"label\":\"4\"},{\"key\":\"e\",\"label\":\"5\"}]}");
                states["aura.tray"] = Json.Parse("{\"items\":[]}");
                states["dock.tray"] = Json.Parse("{\"items\":[{\"key\":\"x\",\"label\":\"Автоскрытие\",\"check\":false}]}");
                states["newapp.tray"] = Json.Parse("{\"items\":[{\"key\":\"show\",\"label\":\"Открыть\"}]}");
                var connected = new System.Collections.Generic.HashSet<string> { "smena", "kapsula", "aura", "newapp", "core" };
                var byApp = CoreFamily.ByApp(catalog, delegate(string id) { return id == "smena" || id == "aura" ? st : null; }, CoreFamily.Startup);
                Check(byApp.Count == 2 && byApp[0].Key.Id == "aura" && byApp[1].Key.Id == "smena" && byApp[1].Value.Count == 1 && Json.Str(byApp[1].Value[0], "key") == "autostart"
                    && CoreFamily.ByApp(catalog, get, CoreFamily.Games).Count == 0, "shared pages group items by app, in catalogue order");
                var groups = CoreFamily.TrayGroups(catalog, connected, get);
                Check(groups.Count == 3 && groups[0].App == "kapsula" && groups[1].App == "smena" && groups[2].App == "newapp", "tray groups follow the catalogue; empty and disconnected apps are left out, unknown ones come last");
                Check(groups.Count == 3 && groups[0].Items.Count == 4 && !groups[0].Items[1].Enabled && groups[0].Items[2].Key == "c" && groups[0].Name == "kapsula.txt" && groups[0].Sprite != null, "at most four items; a disabled one stays visible");
                Check(groups.Count == 3 && groups[1].Items[1].Check == true && groups[1].Items[0].Check == null && groups[2].Name == "newapp.txt" && groups[2].Sprite == null, "check marks are read; an app outside the catalogue still has a name");

                var hubApps = Json.ParseAny("[{\"app\":\"kapsula\",\"commands\":[\"show\",\"notify\"]},{\"app\":\"aura\",\"commands\":[\"show\"]}]");
                Check(CoreFamily.Has(hubApps, "kapsula", "notify") && !CoreFamily.Has(hubApps, "aura", "notify") && !CoreFamily.Has(hubApps, "metla", "show") && !CoreFamily.Has(null, "kapsula", "notify"), "notices go to the island only when it says it can take them");

                states["kapsula.keys"] = Json.Parse("{\"keys\":[{\"id\":\"dictate\",\"label\":\"Диктовка\",\"keys\":\"Ctrl+Alt+D\",\"on\":true},{\"id\":\"rec\",\"label\":\"Запись экрана\",\"keys\":\"Ctrl+Alt+R\",\"on\":false},{\"id\":\"area\",\"label\":\"Снимок\",\"keys\":\"Ctrl+Alt+S\",\"on\":true},{\"id\":\"copy\",\"label\":\"Копия\",\"keys\":\"ctrl + alt + s\",\"on\":true}]}");
                states["aura.keys"] = Json.Parse("{\"keys\":[{\"id\":\"mute\",\"label\":\"Заглушить микрофон\",\"keys\":\"alt+ctrl+d\",\"on\":true},{\"id\":\"rec\",\"label\":\"Запись\",\"keys\":\"Ctrl+Alt+R\",\"on\":true},{\"id\":\"none\",\"label\":\"Пусто\",\"keys\":\"\",\"on\":true}]}");
                states["dock.keys"] = Json.Parse("{\"keys\":[{\"id\":\"menu\",\"label\":\"Меню\",\"keys\":\"Ctrl+Alt+D\",\"on\":true}]}");   // dock не подключён
                var rows = CoreFamily.KeyRows(catalog, connected, get);
                int clashes = CoreFamily.FindClashes(rows);
                Check(rows.Count == 7 && rows[0].App == "kapsula" && rows[4].App == "aura" && clashes == 2, "keys of connected apps in catalogue order, two clashes, got " + rows.Count + " rows, " + clashes + " clashes");
                Check(rows.Count == 7 && CoreFamily.ClashText(rows[0]) == "то же сочетание: «Заглушить микрофон» в aura.txt" && CoreFamily.ClashText(rows[4]) == "то же сочетание: «Диктовка» в kapsula.txt", "a clash between apps names the other app and action");
                Check(rows.Count == 7 && CoreFamily.ClashText(rows[2]) == "то же сочетание: «Копия» в этом же приложении", "a clash inside one app is found too");
                Check(rows.Count == 7 && rows[1].Clash.Count == 0 && rows[5].Clash.Count == 0 && rows[6].Clash.Count == 0 && CoreFamily.ClashText(rows[1]) == null, "a switched-off or empty key clashes with nothing");
                Check(string.Join(" ", CoreFamily.Caps("alt+ctrl+space").ToArray()) == "Ctrl Alt Пробел" && string.Join(" ", CoreFamily.Caps("Win").ToArray()) == "Win" && CoreFamily.Caps("").Count == 0, "keys are shown one by one, as on the keyboard");
            }

            // Замена файла программы: новая версия ложится на место старой, лишнего рядом не остаётся
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "core.txt-test-" + System.Diagnostics.Process.GetCurrentProcess().Id);
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                string target = System.IO.Path.Combine(dir, "app", "One.exe"), fresh = System.IO.Path.Combine(dir, "download.exe");
                AppOps.HomeOverride = dir;   // проверка не должна оставлять ярлыков в настоящем меню «Пуск»
                var one = new AppEntry { Id = "selftest-one", Name = "One", Kind = "portable", Exe = "One.exe", Process = "CoreTxtNoSuchProcess" };
                System.IO.File.WriteAllText(fresh, "new");
                string kept = AppOps.Install(one, new AppStatus { Path = target }, fresh);
                Check(System.IO.File.Exists(target) && System.IO.File.ReadAllText(target) == "new", "first install puts the file in place");
                Check(kept == target && !State.Paths.ContainsKey("selftest-one"), "install returns the path to remember and leaves State to the window");
                System.IO.File.WriteAllText(fresh, "newer");
                AppOps.Install(one, new AppStatus { Path = target }, fresh);
                Check(System.IO.File.ReadAllText(target) == "newer", "update replaces the file");
                Check(System.IO.Directory.GetFiles(System.IO.Path.GetDirectoryName(target)).Length == 1 && !System.IO.File.Exists(fresh), "nothing is left behind");
                AppOps.Remember(one, kept);
                State.Flush();
                Check(State.Paths.ContainsKey("selftest-one") && System.IO.File.ReadAllText(State.FilePath).Contains("selftest-one"), "the window remembers the path and saves it into the temporary folder");
                AppOps.Forget(one);
                State.Flush();
                Check(!State.Paths.ContainsKey("selftest-one") && !System.IO.File.ReadAllText(State.FilePath).Contains("selftest-one"), "…and forgets it after removal");
            }
            finally { AppOps.HomeOverride = null; try { System.IO.Directory.Delete(dir, true); } catch { } }

            // Что core.txt помнит о семье, переживает перезапуск; испорченное время окончания выключает «Не беспокоить»,
            // а не роняет окно и меню
            {
                long now = FamilyState.Now();
                State.FamilyTray = false; State.Focus = true; State.FocusUntil = now + 3600000;
                SaveNow();
                State.FamilyTray = true; State.Focus = false; State.FocusUntil = 0;
                State.Load();
                Check(!State.FamilyTray && State.Focus && State.FocusUntil == now + 3600000, "one tray icon and «do not disturb» with its end survive a restart");
                State.Focus = true; State.FocusUntil = 0;
                SaveNow();
                State.Focus = false;
                State.Load();
                Check(State.Focus && State.FocusUntil == 0, "«do not disturb» until switched off survives a restart");
                System.IO.File.WriteAllText(State.FilePath, "{\"settings\":{\"focus\":true,\"focusUntil\":500000000000000}}");
                State.Load();
                Check(!State.Focus && State.FocusUntil == 0 && State.FamilyTray, "a broken end time turns «do not disturb» off; one tray icon is on by default");
                System.IO.File.WriteAllText(State.FilePath, "{\"settings\":{\"focus\":true,\"focusUntil\":" + (now - 60000) + "}}");
                State.Load();
                Check(State.Focus && CoreFamily.FocusExpired(State.Focus, State.FocusUntil, now), "an end that passed while core.txt was closed turns it off on the first check");
                Check(CoreFamily.FocusLabel(CoreFamily.Make(true, true, true, 500000000000000L, false, null), DateTime.Now) == "Не беспокоить" && CoreFamily.Ends(CoreFamily.Make(true, true, true, long.MaxValue, false, null)) == null,
                    "a broken end time is not shown and does not throw");
                Check(CoreFamily.UntilOk(CoreFamily.FocusUntil(1e9, now), now) && !CoreFamily.UntilOk(now + (CoreFamily.MaxFocusMinutes + 2) * 60000.0, now) && !CoreFamily.UntilOk(0, now), "only an end within a week is accepted");
                State.Frozen = true;
                System.IO.File.Delete(State.FilePath);
                SaveNow();
                Check(!System.IO.File.Exists(State.FilePath), "the demo writes nothing");
                State.Frozen = false;
                State.Focus = false; State.FocusUntil = 0; State.FamilyTray = true;
            }

            // Настройки не теряются: запись — через временный файл и замену, прежняя версия остаётся в .bak; испорченный
            // state.json не делает core.txt только что установленным — настройки берутся из .bak, а сам файл
            // откладывается в state.broken.json. Всё — во временной папке проверки
            {
                var plain = new System.Text.UTF8Encoding(false);
                string folder = System.IO.Path.Combine(State.Dir, "atomic"), af = System.IO.Path.Combine(folder, "one.json");
                System.IO.Directory.CreateDirectory(folder);
                Files.WriteAtomic(af, "first", plain, true);
                Check(System.IO.File.ReadAllText(af) == "first" && !System.IO.File.Exists(af + ".bak") && !System.IO.File.Exists(af + ".tmp"), "atomic write: a new file appears in place, nothing is left beside it");
                Files.WriteAtomic(af, "second", plain, true);
                Check(System.IO.File.ReadAllText(af) == "second" && System.IO.File.ReadAllText(af + ".bak") == "first" && !System.IO.File.Exists(af + ".tmp"), "atomic write: the previous version stays in .bak, no .tmp is left");
                Files.WriteAtomic(af, "third", plain, false);
                Check(System.IO.File.ReadAllText(af) == "third" && System.IO.File.ReadAllText(af + ".bak") == "first", "atomic write without a backup leaves .bak alone");
                Files.WriteAtomic(af, "ё", System.Text.Encoding.UTF8, false);
                byte[] raw = System.IO.File.ReadAllBytes(af);
                Check(raw.Length == 5 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF && System.IO.File.ReadAllText(af) == "ё", "atomic write keeps the encoding's BOM, as File.WriteAllText did");
                // Файл держат открытым без права на удаление (так бывает с антивирусом): замена не выходит
                using (new System.IO.FileStream(af, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite))
                {
                    bool refused = false;
                    try { Files.WriteAtomic(af, plain.GetBytes("refused"), af + ".new", null, false); } catch { refused = true; }
                    Check(refused && !System.IO.File.Exists(af + ".new"), "atomic write without the fallback fails on a held file and cleans up after itself");
                    Files.WriteAtomic(af, plain.GetBytes("held"), af + ".core-tmp", null, true);
                }
                Check(System.IO.File.ReadAllText(af) == "held" && !System.IO.File.Exists(af + ".core-tmp"), "atomic write with the fallback writes a held file over in place, no temporary file is left");
                // Запись оборвалась на середине (здесь — нечего писать): недописанный временный файл не остаётся, файл цел
                bool broke = false;
                try { Files.WriteAtomic(af, (byte[])null, af + ".tmp", null, true); } catch { broke = true; }
                Check(broke && !System.IO.File.Exists(af + ".tmp") && System.IO.File.ReadAllText(af) == "held", "atomic write: a write that fails halfway leaves no temporary file and the file as it was");
                // Резерв не заменить («только чтение») — замена всё равно атомарная, просто без резерва: без запасного пути
                // (copyOver: false) такая запись прежде падала
                System.IO.File.WriteAllText(af + ".bak", "old backup");
                System.IO.File.SetAttributes(af + ".bak", System.IO.FileAttributes.ReadOnly);
                bool swapped = false;
                try { Files.WriteAtomic(af, plain.GetBytes("two"), af + ".tmp", af + ".bak", false); swapped = true; } catch { }
                finally { System.IO.File.SetAttributes(af + ".bak", System.IO.FileAttributes.Normal); }
                Check(swapped && System.IO.File.ReadAllText(af) == "two" && System.IO.File.ReadAllText(af + ".bak") == "old backup" && !System.IO.File.Exists(af + ".tmp"),
                    "atomic write: a backup that cannot be replaced does not stop the atomic replacement");
                // Запасной путь начал переписывать файл и не дописал — такой файл в резерв не кладётся, целый резерв цел;
                // записанный целиком — снова как обычно
                System.IO.File.WriteAllText(af + ".bak", "good backup");
                Files.Mark(af, true);
                Files.WriteAtomic(af, "next", plain, true);
                Check(System.IO.File.ReadAllText(af) == "next" && System.IO.File.ReadAllText(af + ".bak") == "good backup" && !Files.IsCut(af), "atomic write: a file left half-written by the fallback is not put into .bak");
                Files.WriteAtomic(af, "after", plain, true);
                Check(System.IO.File.ReadAllText(af + ".bak") == "next", "…and once written whole, the next write keeps it in .bak as usual");
                // Запасной путь с резервом: файл держат без права на удаление — переписан поверх, прежняя версия всё равно
                // в .bak (через свой временный файл), рядом ничего не осталось
                using (new System.IO.FileStream(af, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite))
                    Files.WriteAtomic(af, "over", plain, true);
                Check(System.IO.File.ReadAllText(af) == "over" && System.IO.File.ReadAllText(af + ".bak") == "after" && !System.IO.File.Exists(af + ".tmp") && !System.IO.File.Exists(af + ".bak.tmp") && !Files.IsCut(af),
                    "atomic write fallback: a held file is written over, the previous version still goes to .bak, nothing is left beside");

                // state.json: второе сохранение оставляет первое в .bak
                State.Section = "games"; SaveNow();
                State.Section = "keys"; SaveNow();
                Check(System.IO.File.ReadAllText(State.BakPath).Contains("\"games\"") && System.IO.File.ReadAllText(State.FilePath).Contains("\"keys\"") && !System.IO.File.Exists(State.FilePath + ".tmp"),
                    "state.json: a second save keeps the previous one in .bak and leaves no .tmp");
                // Обрезанный state.json (оборвалась запись) — настройки из .bak, обрезанный файл — в state.broken.json
                byte[] whole = System.IO.File.ReadAllBytes(State.FilePath), cut = new byte[whole.Length / 2];
                Array.Copy(whole, cut, cut.Length);
                System.IO.File.WriteAllBytes(State.FilePath, cut);
                Func<string> lastLog = delegate
                {
                    string[] lines = System.IO.File.Exists(Journal.File) ? System.IO.File.ReadAllLines(Journal.File) : new string[0];
                    return lines.Length > 0 ? lines[lines.Length - 1] : "";
                };
                State.Section = null; State.Restored = false;
                State.Load();
                Check(State.Restored && State.Section == "games", "a cut state.json: the settings come from state.json.bak");
                Check(System.IO.File.Exists(State.BrokenPath) && System.IO.File.ReadAllBytes(State.BrokenPath).Length == cut.Length && !System.IO.File.Exists(State.FilePath), "…and the cut file is put aside as state.broken.json");
                Check(lastLog().Contains("он отложен в state.broken.json"), "…and the journal says it was put aside, got: " + lastLog());
                Check(System.IO.File.Exists(State.RestoringPath), "…and state.restoring marks that a whole state.json is not written yet");
                // core.txt оборвался до первого сохранения: state.json нет, а отметка восстановления есть — снова из резерва
                State.Section = null; State.Restored = false;
                State.Load();
                Check(State.Restored && State.Section == "games" && System.IO.File.Exists(State.RestoringPath), "cut off before the first save: no state.json, state.restoring beside it — the settings come from the backup again");
                SaveNow();
                Check(System.IO.File.ReadAllText(State.FilePath).Contains("\"games\"") && System.IO.File.ReadAllText(State.BakPath).Contains("\"games\"") && System.IO.File.Exists(State.BrokenPath) && !System.IO.File.Exists(State.RestoringPath),
                    "the first save after that writes state.json again, keeps both the backup and the broken file, and the restoring marker goes");
                // Мусор, а резервной копии нет — настройки не трогаются (по умолчанию, как при первом запуске), мусор всё равно откладывается
                System.IO.File.WriteAllText(State.FilePath, "not json {");
                System.IO.File.Delete(State.BakPath);
                State.Section = "keys"; State.Restored = false;
                State.Load();
                Check(!State.Restored && State.Section == "keys" && System.IO.File.ReadAllText(State.BrokenPath) == "not json {" && !System.IO.File.Exists(State.FilePath),
                    "garbage and no backup: nothing is read, the garbage is still put aside so the first save does not overwrite it");
                // state.json удалили руками, резервная копия есть, отметки восстановления нет — core.txt открывается как в первый
                // раз: так его и сбрасывают. state.broken.json от давней порчи (копия для разбора) этому не мешает
                State.Section = "games"; SaveNow(); SaveNow();
                System.IO.File.Delete(State.FilePath);
                State.Section = null; State.Restored = false;
                State.Load();
                Check(!State.Restored && State.Section == null && System.IO.File.Exists(State.BakPath) && System.IO.File.Exists(State.BrokenPath) && !System.IO.File.Exists(State.RestoringPath),
                    "state.json deleted by hand, even with an old state.broken.json beside it: core.txt starts afresh, the backup is not taken");
                // …а state.json.tmp рядом, но не целый (оборвалась запись его самого) — из резерва
                State.Section = null; State.Restored = false;
                System.IO.File.WriteAllText(State.FilePath + ".tmp", "{");
                State.Load();
                Check(State.Restored && State.Section == "games", "no state.json, but a broken state.json.tmp beside it: the settings come from the backup");
                System.IO.File.Delete(State.FilePath + ".tmp");
                System.IO.File.Delete(State.BrokenPath);
                State.Restored = false; State.Section = null;

                // Оборвалась сама замена: прежний state.json уже стал .bak, а целый state.json.tmp (его сбросили на диск до
                // замены) не встал на место — он и есть последняя запись: настройки из него, а не из резерва
                {
                    string tmp = State.FilePath + ".tmp";
                    State.Section = "games"; SaveNow();
                    State.Section = "keys"; SaveNow();
                    System.IO.File.Copy(State.FilePath, tmp, true);
                    System.IO.File.Delete(State.FilePath);
                    System.IO.File.SetLastWriteTimeUtc(State.BakPath, DateTime.UtcNow.AddMinutes(-1));
                    System.IO.File.SetLastWriteTimeUtc(tmp, DateTime.UtcNow);
                    State.Section = null; State.Restored = false;
                    State.Load();
                    Check(State.Restored && State.Section == "keys" && lastLog().Contains("настройки взяты из state.json.tmp"),
                        "the replacement was cut off: no state.json, a whole state.json.tmp newer than the backup — the settings come from it, got: " + lastLog());
                    SaveNow();
                    Check(System.IO.File.ReadAllText(State.FilePath).Contains("\"keys\"") && System.IO.File.ReadAllText(State.BakPath).Contains("\"games\"") && !System.IO.File.Exists(tmp),
                        "…and the first save puts state.json in place, keeps the backup and leaves no .tmp");
                    // Целый, но старше резерва — остался от запасного пути записи (удалить его не дали): последнее — в резерве
                    State.Section = "games"; SaveNow();
                    State.Section = "keys"; SaveNow();
                    System.IO.File.WriteAllText(tmp, "{\"settings\":{\"section\":\"scenarios\"}}");
                    System.IO.File.Delete(State.FilePath);
                    System.IO.File.SetLastWriteTimeUtc(tmp, DateTime.UtcNow.AddHours(-1));
                    System.IO.File.SetLastWriteTimeUtc(State.BakPath, DateTime.UtcNow);
                    State.Section = null; State.Restored = false;
                    State.Load();
                    Check(State.Restored && State.Section == "games", "a whole state.json.tmp older than the backup is a leftover: the settings come from the backup");
                    System.IO.File.Delete(tmp);
                    // Следы, пережившие сеанс (state.json.tmp и state.restoring, которые не дали удалить), убирает первая же
                    // удачная запись — и удалённый потом руками state.json сбрасывает core.txt, а не берёт настройки из следов
                    State.Section = "games"; SaveNow();
                    System.IO.File.WriteAllText(tmp, "{\"settings\":{\"section\":\"keys\"}}");
                    System.IO.File.WriteAllText(State.RestoringPath, "");
                    State.Load();
                    SaveNow();
                    Check(!System.IO.File.Exists(tmp) && !System.IO.File.Exists(State.RestoringPath), "leftover state.json.tmp and state.restoring are gone after the first good save");
                    System.IO.File.Delete(State.FilePath);
                    State.Section = null; State.Restored = false;
                    State.Load();
                    Check(!State.Restored && State.Section == null, "…so state.json deleted by hand after that starts core.txt afresh");
                    State.Restored = false; State.Section = null;
                }

                int readPause = State.ReadPauseMs;
                bool onboarded = State.Onboarded;
                State.ReadPauseMs = 0;   // повторы чтения занятого файла — без пауз
                try
                {
                    // Испорченный state.json отложить не дали (на месте state.broken.json — папка, её не заменить): он остаётся
                    // на месте, и первое сохранение не кладёт его в резерв — целый резерв не затирается мусором
                    State.Section = "games"; SaveNow(); SaveNow();
                    byte[] goodBak = System.IO.File.ReadAllBytes(State.BakPath);
                    System.IO.File.WriteAllText(State.FilePath, "{ \"cut");
                    System.IO.Directory.CreateDirectory(State.BrokenPath);
                    try
                    {
                        State.Section = null; State.Restored = false;
                        State.Load();
                        Check(State.Restored && State.Section == "games" && System.IO.File.ReadAllText(State.FilePath) == "{ \"cut", "a broken state.json that cannot be put aside stays in place, the settings come from the backup");
                        Check(lastLog().Contains("отложить его не вышло, он остался на месте"), "…and the journal says it stayed in place, got: " + lastLog());
                        State.Section = "keys"; SaveNow();
                        Check(System.Linq.Enumerable.SequenceEqual(System.IO.File.ReadAllBytes(State.BakPath), goodBak) && System.IO.File.ReadAllText(State.FilePath).Contains("\"keys\""),
                            "…and the first save does not put it into the backup: the good backup stays");
                        State.Section = "games"; SaveNow();
                        Check(System.IO.File.ReadAllText(State.BakPath).Contains("\"keys\""), "…after that the backup is kept as usual");
                    }
                    finally { System.IO.Directory.Delete(State.BrokenPath, true); }

                    // Его держит другая программа без права на удаление: отложить не вышло, только копия; сохранение пишет
                    // поверх (запасной путь) — и тоже без резерва
                    goodBak = System.IO.File.ReadAllBytes(State.BakPath);
                    System.IO.File.WriteAllText(State.FilePath, "{ \"cut");
                    using (new System.IO.FileStream(State.FilePath, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite))
                    {
                        State.Section = null; State.Restored = false;
                        State.Load();
                        Check(State.Restored && State.Section == "keys" && System.IO.File.ReadAllText(State.BrokenPath) == "{ \"cut" && System.IO.File.Exists(State.FilePath)
                            && lastLog().Contains("его копия — в state.broken.json, сам он остался на месте"), "a held broken state.json is copied aside, stays in place, and the journal says so, got: " + lastLog());
                        State.Section = "scenarios"; SaveNow();
                    }
                    Check(System.Linq.Enumerable.SequenceEqual(System.IO.File.ReadAllBytes(State.BakPath), goodBak) && System.IO.File.ReadAllText(State.FilePath).Contains("\"scenarios\""),
                        "…the save writes it over in place and the good backup stays");
                    System.IO.File.Delete(State.BrokenPath);

                    // Файл держат без права чтения (антивирус, резервное копирование) — это не порча: он не откладывается и не
                    // меняется, настройки — из резерва, а сохранение не кладёт непроверенный файл в резерв. Но и не теряет:
                    // он, может быть, новее резерва — первая запись поверх него сначала кладёт его в state.unread.json
                    State.Section = "games"; SaveNow(); State.Section = "keys"; SaveNow();
                    goodBak = System.IO.File.ReadAllBytes(State.BakPath);
                    byte[] unread = System.IO.File.ReadAllBytes(State.FilePath);
                    bool unreadRestored;
                    string unreadSection;
                    Exception stillHeld = null;
                    using (new System.IO.FileStream(State.FilePath, System.IO.FileMode.Open, System.IO.FileAccess.ReadWrite, System.IO.FileShare.None))
                    {
                        State.Section = null; State.Restored = false;
                        State.Load();
                        unreadRestored = State.Restored; unreadSection = State.Section;
                        // Его всё ещё держат: копию не снять — и поверх без копии не пишем, сохранение не проходит
                        State.SaveFailed = delegate(Exception e) { stillHeld = e; };
                        try { State.Section = "scenarios"; SaveNow(); }
                        finally { State.SaveFailed = null; }
                    }
                    Check(unreadRestored && unreadSection == "games" && !System.IO.File.Exists(State.BrokenPath) && System.Linq.Enumerable.SequenceEqual(System.IO.File.ReadAllBytes(State.FilePath), unread),
                        "a state.json that cannot be read is not put aside or touched, the settings come from the backup");
                    Check(stillHeld != null && !System.IO.File.Exists(State.UnreadPath), "…while it is still held, a save fails rather than write over a file nobody has read");
                    State.Section = "scenarios"; SaveNow();
                    Check(System.Linq.Enumerable.SequenceEqual(System.IO.File.ReadAllBytes(State.BakPath), goodBak) && System.IO.File.ReadAllText(State.FilePath).Contains("\"scenarios\""),
                        "…and the next save does not put the unchecked file into the backup");
                    Check(System.IO.File.Exists(State.UnreadPath) && System.Linq.Enumerable.SequenceEqual(System.IO.File.ReadAllBytes(State.UnreadPath), unread) && lastLog().Contains("state.unread.json"),
                        "…but keeps it as state.unread.json, and the journal says so, got: " + lastLog());
                    State.Section = "games"; SaveNow();
                    Check(System.IO.File.ReadAllText(State.BakPath).Contains("\"scenarios\"") && System.IO.File.Exists(State.UnreadPath) && System.Linq.Enumerable.SequenceEqual(System.IO.File.ReadAllBytes(State.UnreadPath), unread),
                        "…after that the backup is kept as usual, and state.unread.json is left alone");
                    System.IO.File.Delete(State.UnreadPath);

                    // Держали мгновение — читается со второй попытки, через паузу, и это не порча и не резерв
                    State.ReadPauseMs = 50;
                    var moment = new System.IO.FileStream(State.FilePath, System.IO.FileMode.Open, System.IO.FileAccess.ReadWrite, System.IO.FileShare.None);
                    var letGo = new Thread(delegate() { Thread.Sleep(150); moment.Dispose(); });
                    letGo.Start();
                    State.Section = null; State.Restored = false;
                    State.Load();
                    letGo.Join();
                    State.ReadPauseMs = 0;
                    Check(!State.Restored && State.Section == "games" && !System.IO.File.Exists(State.BrokenPath), "a state.json held for a moment is read again after a pause, not taken for broken");

                    // Не прочитался, а резервной копии нет: настройки по умолчанию, но окно — не первый запуск, и до перезапуска
                    // ничего не пишется (файл не затирается), а окно узнаёт почему
                    System.IO.File.Delete(State.BakPath);
                    byte[] lone = System.IO.File.ReadAllBytes(State.FilePath);
                    Exception heldSaid = null;
                    State.SaveFailed = delegate(Exception e) { heldSaid = e; };
                    try
                    {
                        using (new System.IO.FileStream(State.FilePath, System.IO.FileMode.Open, System.IO.FileAccess.ReadWrite, System.IO.FileShare.None))
                        {
                            State.Onboarded = false; State.Section = null; State.Restored = false;
                            State.Load();
                        }
                        Check(State.Held && State.Onboarded && !State.Restored && State.Section == null && System.Linq.Enumerable.SequenceEqual(System.IO.File.ReadAllBytes(State.FilePath), lone),
                            "a state.json that cannot be read and no backup: defaults, but not the first run, and the file is not touched");
                        State.Section = "keys"; SaveNow();
                        Check(System.Linq.Enumerable.SequenceEqual(System.IO.File.ReadAllBytes(State.FilePath), lone) && !System.IO.File.Exists(State.BakPath) && heldSaid != null && heldSaid.Message == State.HeldText,
                            "…nothing is saved until a restart, and the window is told why");
                    }
                    finally { State.SaveFailed = null; }
                    State.Load();   // «перезапуск»: файл снова читается — сохранять можно
                    Check(!State.Held && State.Section == "games", "after a restart the file is read again and saving goes on");

                    // state.json испорчен, а целый резерв держит другая программа: это не «резерва нет» — настройки по умолчанию
                    // затёрли бы его со второй же записи, и следующий запуск снова стал бы первым. Ничего не трогаем и не пишем
                    // до перезапуска, окно — не первый запуск; после перезапуска — из резерва
                    State.Section = "games"; SaveNow(); State.Section = "keys"; SaveNow();
                    goodBak = System.IO.File.ReadAllBytes(State.BakPath);
                    System.IO.File.WriteAllText(State.FilePath, "{ \"cut");
                    Exception bakHeld = null;
                    State.SaveFailed = delegate(Exception e) { bakHeld = e; };
                    try
                    {
                        using (new System.IO.FileStream(State.BakPath, System.IO.FileMode.Open, System.IO.FileAccess.ReadWrite, System.IO.FileShare.None))
                        {
                            State.Onboarded = false; State.Section = null; State.Restored = false;
                            State.Load();
                            Check(State.Held && State.Onboarded && !State.Restored && State.Section == null && ReadText(State.FilePath) == "{ \"cut"
                                && !System.IO.File.Exists(State.BrokenPath) && lastLog().Contains("state.json.bak не дали прочитать"),
                                "a broken state.json and a backup held by another program: defaults, but not the first run, nothing is touched, got: " + lastLog());
                            State.Section = "scenarios"; SaveNow();
                            Check(bakHeld != null && bakHeld.Message == State.HeldText && ReadText(State.FilePath) == "{ \"cut", "…nothing is saved until a restart");
                        }
                    }
                    finally { State.SaveFailed = null; }
                    Check(System.Linq.Enumerable.SequenceEqual(System.IO.File.ReadAllBytes(State.BakPath), goodBak), "…and the backup stays as it was");
                    State.Section = null; State.Restored = false;
                    State.Load();   // «перезапуск»: резерв уже не держат
                    Check(!State.Held && State.Restored && State.Section == "games" && ReadText(State.BrokenPath) == "{ \"cut" && System.IO.File.Exists(State.RestoringPath),
                        "…after a restart the settings come from the backup and the broken file is put aside");
                    // Оборвался и этот запуск, до первой записи, а резерв снова держат: state.json нет, отметка есть — тоже ждём
                    using (new System.IO.FileStream(State.BakPath, System.IO.FileMode.Open, System.IO.FileAccess.ReadWrite, System.IO.FileShare.None))
                    {
                        State.Onboarded = false; State.Section = null; State.Restored = false;
                        State.Load();
                        Check(State.Held && State.Onboarded && !State.Restored && State.Section == null && !System.IO.File.Exists(State.FilePath) && System.IO.File.Exists(State.RestoringPath),
                            "no state.json, the restoring mark beside it and the backup held: nothing is touched, not the first run");
                    }
                    State.Section = null; State.Restored = false;
                    State.Load();
                    Check(!State.Held && State.Restored && State.Section == "games", "…and the next restart takes the backup");
                    SaveNow();
                    Check((ReadText(State.FilePath) ?? "").Contains("\"games\"") && !System.IO.File.Exists(State.RestoringPath), "…and the first save after that writes state.json again");
                    System.IO.File.Delete(State.BrokenPath);
                }
                finally { State.ReadPauseMs = readPause; State.Onboarded = onboarded; }
                State.Restored = false; State.Section = null;

                // Сохранения из нескольких потоков сразу (так бывало при фоновых установках) не сталкиваются на state.json.tmp
                Exception clash = null;
                State.SaveFailed = delegate(Exception e) { clash = e; };
                var savers = new System.Collections.Generic.List<Thread>();
                for (int i = 0; i < 4; i++)
                {
                    var t = new Thread(delegate() { for (int k = 0; k < 10; k++) State.Save(); });
                    savers.Add(t);
                    t.Start();
                }
                foreach (var t in savers) t.Join();
                State.Flush();
                Check(clash == null && !System.IO.File.Exists(State.FilePath + ".tmp") && Json.Parse(System.IO.File.ReadAllText(State.FilePath)) != null, "saves from several threads at once do not collide");
                // Сохранить не вышло — об этом узнаёт окно (SaveFailed), а не молчит. Вместо папки настроек — файл
                string home = State.DirOverride, blocker = System.IO.Path.Combine(home, "blocker");
                System.IO.File.WriteAllText(blocker, "a file where the folder should be");
                Exception said = null;
                State.SaveFailed = delegate(Exception e) { said = e; };
                State.DirOverride = System.IO.Path.Combine(blocker, "core");
                try { SaveNow(); }
                finally { State.DirOverride = home; State.SaveFailed = null; }
                Check(said != null, "a failed save is reported to the window, not swallowed");
                // …и когда пишет фоновый писатель, а не Flush: снимок помнит свою папку, ошибка доходит сама (ждём до 5 с)
                said = null;
                int saver = Thread.CurrentThread.ManagedThreadId, saidOn = 0;
                State.SaveFailed = delegate(Exception e) { saidOn = Thread.CurrentThread.ManagedThreadId; said = e; };
                State.DirOverride = System.IO.Path.Combine(blocker, "core");
                try
                {
                    State.Save();
                    State.DirOverride = home;
                    for (int k = 0; k < 500 && said == null; k++) Thread.Sleep(10);
                }
                finally { State.DirOverride = home; State.Flush(); State.SaveFailed = null; }
                Check(said != null && saidOn != saver, "a save that fails in the background writer still reaches the window");
            }

            // Сохранение не ждёт диска: снимок берётся сразу, в потоке, который сохраняет, а пишет его фоновый писатель.
            // Частые сохранения сливаются в одну запись последнего снимка, старый не пишется после нового, а Flush
            // (выход из core.txt) дописывает последний сейчас. Писатель «занят» — проверка держит его замок, как медленный диск
            {
                State.Section = "games"; SaveNow();
                string onDisk = System.IO.File.ReadAllText(State.FilePath);
                int writes;
                bool waited;
                lock (State.WriteGate)
                {
                    writes = State.Written;
                    State.Section = "keys"; State.Save();
                    State.Section = "scenarios"; State.Save();
                    State.Section = "apps"; State.Save();
                    State.Section = "general";   // после сохранения — в снимок не попадает
                    waited = System.IO.File.ReadAllText(State.FilePath) != onDisk;
                }
                Check(!waited, "a save does not wait for the disk: it returns before anything is written");
                State.Flush();
                string now = System.IO.File.ReadAllText(State.FilePath);
                Check(now.Contains("\"apps\"") && !now.Contains("\"general\"") && State.Written == writes + 1,
                    "…saves made meanwhile are merged into one write of the last snapshot, taken at the save itself");
                int idle = State.Written;
                State.Flush();
                Check(State.Written == idle, "a flush with nothing pending writes nothing");
                bool newest = true;
                for (int k = 0; k < 20; k++)
                {
                    State.Section = "games"; State.Save();
                    State.Section = "keys"; State.Save();
                    State.Flush();
                    newest &= System.IO.File.ReadAllText(State.FilePath).Contains("\"keys\"");
                }
                Check(newest, "an older snapshot is never written after a newer one");
                // Ждущий снимок пишется в ту папку, где его сделали: проверка, сменившая папку, не пишет в чужую (и в настоящую)
                string home = State.DirOverride, elsewhere = System.IO.Path.Combine(home, "elsewhere");
                lock (State.WriteGate)
                {
                    State.DirOverride = elsewhere;
                    State.Section = "replace"; State.Save();
                    State.DirOverride = home;
                }
                State.Flush();
                Check(System.IO.File.Exists(System.IO.Path.Combine(elsewhere, "state.json")) && System.IO.File.ReadAllText(System.IO.Path.Combine(elsewhere, "state.json")).Contains("\"replace\"")
                    && !System.IO.File.ReadAllText(State.FilePath).Contains("\"replace\""), "a pending snapshot is written into the folder it was taken for");
                try { System.IO.Directory.Delete(elsewhere, true); } catch { }
                // Load сначала дописывает сохранённое — читает то, что сохранили, а не прежний файл
                State.Section = "games"; State.Save();
                State.Section = null;
                State.Load();
                Check(State.Section == "games", "a load writes what was saved before reading");
                State.Section = null;
            }

            // Уведомления core.txt и core.family: куда уходит уведомление, и одно и то же состояние второй раз не шлётся
            {
                Check(CoreFamily.NotifyRoute(true, true, true, true) == "island" && CoreFamily.NotifyRoute(false, true, false, false) == "balloon"
                    && CoreFamily.NotifyRoute(false, true, true, false) == null && CoreFamily.NotifyRoute(false, true, false, true) == null && CoreFamily.NotifyRoute(false, false, false, false) == null,
                    "a notice goes to the island; without it — to Windows, but not during «do not disturb», a game, or without an icon");
                var fo = new FamilyOut();
                Check(fo.Changed(CoreFamily.Make(true, true, false, 0, false, null)) && !fo.Changed(CoreFamily.Make(true, true, false, 0, false, null))
                    && fo.Changed(CoreFamily.Make(true, true, true, 0, false, null)) && fo.Changed(CoreFamily.Make(true, true, false, 0, false, null)), "core.family is sent only when it changes");
            }

            // Клавиши — как на клавиатуре, а не английскими словами кода; плюс на цифровой клавиатуре не теряется
            {
                Func<int, int, string> caps = delegate(int mods, int vk) { return string.Join("|", CoreFamily.Caps(KeyNames.Text(mods, vk)).ToArray()); };
                Check(caps(2, 0x6B) == "Ctrl|Num +" && CoreFamily.Norm("ctrl + num+") == "Ctrl+Num+" && CoreFamily.Norm("Ctrl+Num+") != CoreFamily.Norm("Ctrl+Num-") && CoreFamily.Norm("Num+") == "Num+",
                    "the keypad plus keeps its plus, got " + caps(2, 0x6B));
                Check(caps(3, 0x22) == "Ctrl|Alt|PgDn" && caps(0, 0xB3) == "Воспр./пауза" && caps(0, 0xAF) == "Громче" && caps(1, 0xC0) == "Alt|Ё" && caps(8, 0x5D) == "Win|Меню"
                    && caps(2, 0x99) == "Ctrl|Клавиша 99" && caps(0, 0x61) == "Num 1" && caps(4, 0x2C) == "Shift|PrtSc",
                    "keys are named as on the keyboard, got " + caps(3, 0x22) + " " + caps(1, 0xC0) + " " + caps(8, 0x5D));
            }

            // Сценарии про игры: игра на весь экран (core.family) или игра из Steam (arkada.game) — хватит одного
            {
                var states = new System.Collections.Generic.Dictionary<string, object>();
                var sent = new System.Collections.Generic.List<string>();
                Func<bool, object> kapsula = delegate(bool hide) { return Json.Parse("{\"groups\":[{\"items\":[{\"key\":\"autoHide\",\"type\":\"switch\",\"value\":" + (hide ? "true" : "false") + "},{\"key\":\"walk\",\"type\":\"switch\",\"value\":true}]}]}"); };
                var sc = new Scenarios(
                    delegate(string topic) { object v; return states.TryGetValue(topic, out v) ? v : null; },
                    delegate(string target, string key, object value) { sent.Add(target + "." + key + "=" + value); if (key == "autoHide") states["kapsula.settings"] = kapsula(value is bool && (bool)value); },
                    delegate(string id) { return id == "game-hide-island"; });
                states["kapsula.settings"] = kapsula(false);
                Check(!sc.Update() && sent.Count == 0, "no game — nothing to do");
                states[CoreFamily.Topic] = CoreFamily.Make(true, true, false, 0, true, "cs2").ToData();
                Check(sc.Update() && sent.Count == 1 && sent[0] == "kapsula.autoHide=True" && sc.IsActive("game-hide-island"), "a full-screen game hides the island without arkada.txt");
                states[CoreFamily.Topic] = CoreFamily.Make(true, true, false, 0, false, null).ToData();
                states["arkada.game"] = Json.Parse("{\"appId\":730,\"name\":\"Counter-Strike 2\",\"since\":1}");
                Check(!sc.Update() && sent.Count == 1 && sc.IsActive("game-hide-island"), "a Steam game in a window keeps the island hidden");
                states.Remove("arkada.game");
                Check(sc.Update() && sent.Count == 2 && sent[1] == "kapsula.autoHide=False" && !sc.IsActive("game-hide-island"), "no game at all — the island comes back");
                states["kapsula.settings"] = kapsula(true);
                states[CoreFamily.Topic] = CoreFamily.Make(true, true, false, 0, true, "cs2").ToData();
                Check(sc.Update() && sent.Count == 2 && sc.IsActive("game-hide-island"), "a scenario that needs no change still says it now works — its note is refreshed");
                Check(Array.TrueForAll(Scenarios.All, delegate(Scenario x) { return !x.Game || Array.IndexOf(x.Needs, "arkada") < 0; }), "game scenarios do not need arkada.txt");
            }

            // async-метод, начатый до app.Run() (проверка обновлений из конструктора окна), продолжается в потоке окна,
            // а не в пуле потоков: иначе первое же обращение к окну роняло core.txt
            {
                Program.UiContext();
                int ui = Thread.CurrentThread.ManagedThreadId, after = -1;
                var frame = new DispatcherFrame();
                var stop = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                stop.Tick += delegate { stop.Stop(); frame.Continue = false; };
                stop.Start();
                AfterAwait(delegate(int id) { after = id; frame.Continue = false; });
                if (after == -1) Dispatcher.PushFrame(frame);
                stop.Stop();
                Check(after == ui, "work started before the window loop continues on the window thread");
            }
        }

        public static int Latest()
        {
            Catalog.Load();
            int bad = 0;
            foreach (var app in Catalog.Apps)
            {
                if (app.IsIntegration) continue;
                if (app.Soon) { Console.WriteLine(app.Id + ": not released yet"); continue; }
                try
                {
                    Release r = Releases.Latest(app);
                    Console.WriteLine(app.Id + ": " + (r == null ? "no release" : r.Version + " " + r.Name + " " + r.Size + " sha " + (r.Sha == null ? "none" : "ok")));
                    if (r == null || r.Sha == null) bad++;
                }
                catch (Exception e) { bad++; Console.WriteLine(app.Id + ": " + e.Message); }
            }
            return bad;
        }

        // То же, что кнопка «Установить» или «Обновить» на карточке, только без окна
        public static int InstallNow(string id)
        {
            try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { }
            State.Load();
            Catalog.Load();
            AppEntry app = Catalog.Apps.Find(delegate(AppEntry a) { return a.Id == id; });
            if (app == null || app.IsIntegration) { Console.WriteLine("нет такого приложения в каталоге: " + id); return 2; }
            try
            {
                var s = new AppStatus();
                AppOps.Refresh(app, s);
                Console.WriteLine("было: " + (s.Installed ? (s.Version == null ? "установлено" : s.Version.ToString()) : "не установлено"));
                s.Latest = Releases.Latest(app);
                if (s.Latest == null) { Console.WriteLine("в релизах нет файла " + app.Asset); return 3; }
                if (s.Installed && s.Version != null && s.Latest.Version <= s.Version) { Console.WriteLine("уже последняя версия " + s.Version); return 0; }
                string file = Releases.Download(s.Latest, app.Id, null);
                AppOps.Remember(app, AppOps.Install(app, s, file));   // как окно: State меняет тот, кто звал, а не сама установка
                AppOps.Refresh(app, s);
                Console.WriteLine("стало: " + (s.Installed ? (s.Version == null ? "установлено" : s.Version.ToString()) + " — " + s.Path : "не установлено"));
                return s.Installed ? 0 : 4;
            }
            catch (Exception e) { Console.WriteLine("не получилось: " + e.Message); return 1; }
            finally { State.Flush(); }   // запомненный путь — на диск: фоновую запись процесс не ждёт
        }

        // То же, что «Удалить» на карточке без галочки «Стереть и настройки»
        public static int UninstallNow(string id)
        {
            try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { }
            State.Load();
            Catalog.Load();
            AppEntry app = Catalog.Apps.Find(delegate(AppEntry a) { return a.Id == id; });
            if (app == null || !app.Removable) { Console.WriteLine("нет такого приложения в каталоге: " + id); return 2; }
            try
            {
                var s = new AppStatus();
                AppOps.Refresh(app, s);
                if (!s.Installed) { Console.WriteLine("не установлено"); return 0; }
                Console.WriteLine("было: " + s.Path);
                if (AppOps.Uninstall(app, s, false)) AppOps.Forget(app);   // как окно: путь забывает тот, кто звал
                AppOps.Refresh(app, s);
                InstalledApps.Sync(app, s);   // удалили из «Параметров» Windows — запись там тоже убирается
                Console.WriteLine("стало: " + (s.Installed ? "всё ещё установлено — " + s.Path : "не установлено"));
                return s.Installed ? 4 : 0;
            }
            catch (Exception e) { Console.WriteLine("не получилось: " + e.Message); return 1; }
            finally { State.Flush(); }   // забытый путь — на диск: фоновую запись процесс не ждёт
        }

        public static int Fetch(string url, string sha, string size)
        {
            try
            {
                string file = Releases.Download(new Release { Url = url, Sha = sha, Size = long.Parse(size), Name = "fetch-test.bin" }, null);
                Console.WriteLine("ok " + new System.IO.FileInfo(file).Length);
                Releases.TryDelete(file);
                return 0;
            }
            catch (Exception e) { Console.WriteLine("refused: " + e.Message); return 1; }
        }

        public static int RangeNow(string url, string at, string length)
        {
            try
            {
                var ms = new System.IO.MemoryStream();
                using (var s = Releases.Range(url, long.Parse(at), long.Parse(length))) s.CopyTo(ms);
                Console.WriteLine("ok " + ms.Length + " " + Sha(ms.ToArray()));
                return 0;
            }
            catch (Exception e) { Console.WriteLine("refused: " + e.Message); return 1; }
        }

        // Настоящей карты блоков в релизах пока нет, поэтому карты строятся тут: новая — по целой копии файла,
        // «прежняя» — по той же копии с тремя испорченными местами. Сборка идёт тем же путём, что и обновление.
        public static int PatchNow(string url, string sha, string size, string copy)
        {
            string temp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "core.txt-patch-" + System.Diagnostics.Process.GetCurrentProcess().Id);
            State.DirOverride = temp;
            try
            {
                byte[] whole = System.IO.File.ReadAllBytes(copy), damaged = (byte[])whole.Clone();
                foreach (double share in new[] { 0.1, 0.5, 0.9 }) for (int i = 0; i < 1000; i++) damaged[(int)(whole.Length * share) + i] ^= 0x5A;
                const long blockSize = 16 * 1024;
                string id = "selftest-patch", src = System.IO.Path.Combine(temp, "old.bin");
                System.IO.Directory.CreateDirectory(temp);
                System.IO.File.WriteAllBytes(src, damaged);
                Stash.Put(id, src, System.Text.Encoding.UTF8.GetBytes(MapJson(damaged, 0, Even(damaged.Length, blockSize))));
                byte[] map = Gzip(System.Text.Encoding.UTF8.GetBytes(MapJson(whole, 0, Even(whole.Length, blockSize))));
                var r = new Release { Url = url, Sha = sha.ToLowerInvariant(), Size = long.Parse(size), Name = "patch-test.bin" };
                string part = System.IO.Path.Combine(temp, "new.part");
                long done = 0, total = 0;
                bool ok = Releases.TryPatch(r, id, map, part, delegate(long d, long t) { done = d; total = t; });
                Console.WriteLine(ok ? "ok: fetched " + done + " of " + total + " bytes, file " + new System.IO.FileInfo(part).Length + " bytes" : "refused: fell back to the whole file");
                return ok ? 0 : 1;
            }
            catch (Exception e) { Console.WriteLine("refused: " + e.Message); return 1; }
            finally { State.DirOverride = null; try { System.IO.Directory.Delete(temp, true); } catch { } }
        }
    }
}
