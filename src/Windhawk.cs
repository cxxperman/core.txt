// core.txt. Windhawk.cs — оформление Windows в стиле dev.txt двумя нашими модами Windhawk: «dev.txt — оформление»
// (панель задач, «Пуск», уведомления, Проводник, громкость колесом) и «dev.txt — программы» (тёмные меню, размеры
// файлов). Они заменяют семь оригинальных модов, а те при установке выключаются: вместе с ними Проводник падает.
//
// Готовые dll и исходники лежат в релизе windhawk-mods-… репозитория core.txt. Что там должно быть — имена файлов,
// размеры и SHA-256 — знает только манифест, вшитый в Core.exe (windhawk\mods\release.json). Обычный core.txt качает
// файлы и сверяет их, запускает себя с повышением (--windhawk install <папка> <ключ> | restore <ключ>). Повышенный
// запуск («помощник») ещё раз сверяет каждый файл с вшитым манифестом, прочитав его один раз в память, проверяет
// Windhawk и резерв — и только тогда говорит «готов» (именованные события с ключом действия). Отказал или менять
// нечего — просто выходит, Проводник никто не трогал. Готов — core.txt останавливает Проводник и отвечает «пиши» или
// «отмена»; ждёт итога и снова запускает Проводник — что бы ни случилось. Пока Проводник остановлен, на диске лежит
// отметка: если core.txt оборвётся, следующий запуск вернёт Проводник. Помощник пишет только в
// HKLM\SOFTWARE\Windhawk\Engine\Mods\<известные моды>, в папки модов Windhawk и в резерв «как было». Проводник при
// этом остановлен: горячая замена мода-оформителя в живом explorer.exe может его уронить.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace DevTxt.Core
{
    // Что сейчас с нашим модом
    enum OurLook { Missing, Current, Newer, Disabled }

    class OurMod
    {
        public string Id, Name, Hint, Version, Latest;
        public bool Installed, Disabled, ThemeOld;   // ThemeOld — тема в core.txt новее той, что в настройках мода
        public OurLook Look;
    }

    // Что core.txt знает о Windhawk: найден ли, годится ли, что с нашими модами и с оригиналами, есть ли резерв
    class WindhawkState
    {
        public bool Found;
        public string Problem;   // Windhawk есть, но с ним не работаем: переносной, настройки не там, другая версия
        public bool Backup, Legacy, UiOpen;   // Legacy — резерв от core.txt 0.10 (темы для оригинальных модов)
        public List<OurMod> Ours = new List<OurMod>();
        public List<string> OriginalsOn = new List<string>();   // оригиналы, которые ещё включены: при установке выключатся
        public bool ShellOnly;   // глобальный Exclude Windhawk содержит «*»: моды работают только там, где разрешает Include
        public List<string> Missing = new List<string>();   // процессы нашего мода оформления, которых нет в глобальном Include (при ShellOnly)

        public bool Usable { get { return Found && Problem == null; } }
        public bool AnyInstalled { get { return Ours.Exists(delegate(OurMod m) { return m.Installed; }); } }
        // Есть что ставить: какого-то мода нет, он старее, выключен — или включены оригиналы
        public bool CanInstall
        {
            get { return Usable && (Ours.Exists(delegate(OurMod m) { return m.Look != OurLook.Current; }) || OriginalsOn.Count > 0); }
        }

        // Всё, что видно в разделе, одной строкой: раздел собирается заново, только когда она меняется
        public string Sig()
        {
            var sb = new StringBuilder();
            sb.Append(Found).Append('|').Append(Problem).Append('|').Append(Backup).Append('|').Append(Legacy).Append('|').Append(UiOpen);
            foreach (var m in Ours) sb.Append('|').Append(m.Id).Append('=').Append(m.Look).Append(',').Append(m.Version).Append(',').Append(m.Latest).Append(',').Append(m.ThemeOld);
            foreach (string o in OriginalsOn) sb.Append("|on=").Append(o);
            sb.Append("|shell=").Append(ShellOnly);
            foreach (string o in Missing) sb.Append("|missing=").Append(o);
            return sb.ToString();
        }
    }

    static class Windhawk
    {
        public const string StyleId = "local@devtxt-style", AppsId = "local@devtxt-apps";

        // Наши моды: id в Windhawk, название там, что делает (строка раздела), тема или настройки по умолчанию
        public static readonly string[][] Ours =
        {
            new string[] { StyleId, "dev.txt — оформление", "Панель задач, «Пуск», уведомления и Проводник", "devtxt-style.json" },
            new string[] { AppsId, "dev.txt — программы", "Тёмные меню и размеры файлов во всех программах", "devtxt-apps.json" },
        };

        // Оригиналы, которые заменяют наши моды: id, название в Windhawk, чей мод его заменяет и с каким префиксом
        // туда переезжают его настройки при первой установке (null — не переезжают: у оформителей своя тема)
        public static readonly string[][] Originals =
        {
            new string[] { "windows-11-taskbar-styler", "Windows 11 Taskbar Styler", StyleId, null },
            new string[] { "windows-11-start-menu-styler", "Windows 11 Start Menu Styler", StyleId, null },
            new string[] { "windows-11-notification-center-styler", "Windows 11 Notification Center Styler", StyleId, null },
            new string[] { "windows-11-file-explorer-styler", "Windows 11 File Explorer Styler", StyleId, null },
            new string[] { "taskbar-volume-control", "Taskbar Volume Control", StyleId, "volume." },
            new string[] { "dark-menus", "Dark mode context menus", AppsId, "darkMenus." },
            new string[] { "explorer-details-better-file-sizes", "Better file sizes in Explorer details", AppsId, "fileSizes." },
        };

        // core.txt 0.10 писал тему dev.txt прямо в настройки этих трёх; его резерв — их настройки до темы
        static readonly string[] LegacyMods = { "windows-11-taskbar-styler", "windows-11-start-menu-styler", "windows-11-notification-center-styler" };

        public const string Site = "https://windhawk.net";
        const string RegistryKeyName = @"HKLM\SOFTWARE\Windhawk";   // единственное место настроек, куда повышенный запуск пишет

        // Для проверок: папка Windhawk с windhawk.ini, подменный корень реестра под HKCU (вместо HKLM\SOFTWARE\Windhawk),
        // подменная %ProgramData%, свой манифест и журнал записей. Повышенный запуск их не видит: это поля, а не
        // переменные окружения или аргументы.
        internal static string InstallOverride, RegOverride, DataOverride, ManifestOverride;
        internal static List<string> Trace;

        // Шаги обычного core.txt, которые проверки подменяют: скачать (путь к папке; исключение — не вышло),
        // остановить Проводник (false — не остановился), запустить себя с повышением (аргументы → помощник),
        // запустить Проводник (true — просит сам человек кнопкой: зависший наш explorer.exe можно заменить) и узнать,
        // поднялась ли оболочка. И «работает ли Проводник» — его спрашивает и помощник.
        // LaunchedAlive — жив ли explorer.exe, запущенный нами последним: пока жив, второй не запускаем
        internal static Func<string> Fetch = FetchFiles;
        internal static Func<bool> StopExplorer = StopShell;
        internal static Func<string, Helper> Elevate = StartElevated;
        internal static Action<bool> StartExplorer = StartShell;
        internal static Func<bool> ShellUp = ShellAlive;
        internal static Func<bool> ExplorerRunning = ExplorerInSession;
        internal static Func<bool> LaunchedAlive = OwnExplorerAlive;
        // Сроки, мс. Помощник: сколько после «готов» ждёт ответа core.txt (ExplorerWaitMs), сколько после «пиши»
        // Проводника не должно быть ни разу, прежде чем писать (ExplorerQuietMs, страховка), и как часто смотреть.
        // core.txt: сколько ждёт «готов» (ReadyMs), итога после «пиши» (HelperMs), выхода после «отмена» (CancelMs),
        // оболочку после запуска explorer.exe (ShellRiseMs; пока запущенный нами жив — дольше, но всего не больше
        // ShellGiveUpMs) и при запуске core.txt, когда explorer.exe есть, а оболочки нет (ShellLoginMs). Проверки ставят малые
        internal static int ExplorerWaitMs = 60000, ExplorerQuietMs = 1000, ExplorerPollMs = 200;
        internal static int ReadyMs = 60000, HelperMs = 300000, CancelMs = 15000, ShellRiseMs = 10000, ShellGiveUpMs = 30000, ShellLoginMs = 30000, ShellPollMs = 250;
        // Сколько процесс, который завершается, ждёт помощника, которому уже сказали «пиши», прежде чем запустить Проводник.
        // Падение (необработанная ошибка) не торопит — помощник обычно дописывает за секунды, а Проводник поверх
        // недописанных модов хуже; обычному выходу .NET даёт всего пару секунд на все обработчики
        internal const int CrashHelperMs = 30000, ExitHelperMs = 1000;

        // Коды выхода повышенного запуска
        public const int Done = 0, BadArgs = 1, NoWindhawk = 10, Portable = 11, OtherKey = 12, NoMods = 13, NoBackup = 14, BadBackup = 15,
            BadFolder = 16, OtherEngine = 17, BadFile = 18, ExplorerUp = 19, Failed = 20, BadManifest = 21;
        // И обычного core.txt. ShellDown — после действия оболочка не поднялась (флаг и отметка остаются);
        // StillRunning — помощник прошлого действия ещё работает, новое не начато; TooSlow — помощник не сказал «готов»
        // вовремя, Проводник не тронут; AlreadyDone — помощник вышел с Done, не тронув Проводник: менять было нечего
        public const int Cancelled = -1, NotStarted = -2, NoDownload = -3, ExplorerStuck = -4, ShellDown = -5, StillRunning = -6, TooSlow = -7, AlreadyDone = -8;
        public const string PortableText = "Переносной Windhawk пока не поддерживается";
        public const string OtherKeyText = "Windhawk хранит настройки не там, где обычно — такой пока не поддерживается";

        // ───────── Где Windhawk ─────────

        // Папка установки: по записи об удалении программы, иначе обычное место. null — Windhawk не найден.
        public static string InstallDir()
        {
            if (InstallOverride != null) return File.Exists(Path.Combine(InstallOverride, "windhawk.ini")) ? InstallOverride : null;
            foreach (RegistryView view in new RegistryView[] { RegistryView.Registry32, RegistryView.Registry64 })
            {
                try
                {
                    using (var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (var k = hk.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Windhawk"))
                    {
                        string dir = k != null ? k.GetValue("InstallLocation") as string : null;
                        if (!string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "windhawk.ini"))) return dir;
                    }
                }
                catch { }
            }
            string std = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windhawk");
            return File.Exists(Path.Combine(std, "windhawk.ini")) ? std : null;
        }

        // Раздел [Storage] из windhawk.ini
        public static Dictionary<string, string> Storage(string iniText)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            bool inside = false;
            foreach (string raw in iniText.Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith("[")) { inside = string.Equals(line, "[Storage]", StringComparison.OrdinalIgnoreCase); continue; }
                int eq = line.IndexOf('=');
                if (inside && eq > 0) d[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            return d;
        }

        // Годится ли такой Windhawk: Done — да; иначе код отказа. Переносной хранит настройки в файлах,
        // а с другим ключом реестра повышенный запуск не работает вовсе — не пишем туда, куда велит чужой файл.
        public static int Check(string iniText)
        {
            var s = Storage(iniText);
            string portable, key;
            s.TryGetValue("Portable", out portable);
            s.TryGetValue("RegistryKey", out key);
            if (portable != "0") return Portable;
            if (!string.Equals(key, RegistryKeyName, StringComparison.OrdinalIgnoreCase)) return OtherKey;
            return Done;
        }

        // Версия движка — из EnginePath (Engine\1.7.3). Как он держит моды (имена dll, ключи, папки), проверено на 1.7;
        // у 2.x настройки устроены иначе, туда не пишем.
        public static int CheckEngine(string iniText, out string version)
        {
            version = null;
            string path;
            if (!Storage(iniText).TryGetValue("EnginePath", out path) || path == "") return OtherEngine;
            string last = path.TrimEnd('\\', '/');
            int cut = last.LastIndexOfAny(new char[] { '\\', '/' });
            version = cut >= 0 ? last.Substring(cut + 1) : last;
            Version v;
            if (!Version.TryParse(version, out v)) { version = null; return OtherEngine; }
            return v.Major == 1 && v.Minor == 7 ? Done : OtherEngine;
        }

        public static string EngineText(string version)
        {
            return version == null ? "Не удалось понять версию Windhawk — такой пока не поддерживается"
                : "Windhawk " + version + " пока не поддерживается — core.txt умеет работать с 1.7";
        }

        static string UiDir(string dir, string iniText)
        {
            string ui;
            if (!Storage(iniText).TryGetValue("UIPath", out ui) || ui == "" || ui.IndexOf("..", StringComparison.Ordinal) >= 0) ui = "UI";
            return Path.GetFullPath(Path.Combine(dir, ui));
        }

        // Папка данных Windhawk (%ProgramData%\Windhawk): в ней Engine\Mods\64|32 с dll модов и ModsSource с исходниками.
        // windhawk.ini лежит в Program Files, куда пишут только администраторы, — ему повышенный запуск верит.
        static string AppDataDir(string dir, string iniText)
        {
            string p;
            if (!Storage(iniText).TryGetValue("AppDataPath", out p) || p == "") throw new IOException("windhawk.ini has no AppDataPath");
            p = Environment.ExpandEnvironmentVariables(p);
            return Path.GetFullPath(Path.IsPathRooted(p) ? p : Path.Combine(dir, p));
        }

        static string DllDir(string appData, string arch) { return Path.Combine(appData, "Engine", "Mods", arch); }
        static string SourceFile(string appData, string id) { return Path.Combine(appData, "ModsSource", id + ".wh.cpp"); }

        // Корень настроек Windhawk: HKLM\SOFTWARE\Windhawk (в проверках — подмена под HKCU)
        static RegistryKey Root(bool write)
        {
            if (RegOverride != null) return write ? Registry.CurrentUser.CreateSubKey(RegOverride) : Registry.CurrentUser.OpenSubKey(RegOverride);
            using (var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                return hk.OpenSubKey(@"SOFTWARE\Windhawk", write);
        }

        const string ModsPath = @"Engine\Mods";

        // Windhawk годится для записи: найден, установлен (не переносной), настройки в HKLM\SOFTWARE\Windhawk, движок 1.7
        static int Usable(out string appData)
        {
            appData = null;
            string dir = InstallDir();
            if (dir == null) return NoWindhawk;
            string ini = File.ReadAllText(Path.Combine(dir, "windhawk.ini"));
            int ok = Check(ini);
            if (ok != Done) return ok;
            string version;
            ok = CheckEngine(ini, out version);
            if (ok != Done) return ok;
            appData = AppDataDir(dir, ini);
            return Done;
        }

        // ───────── Значения реестра как есть: тип и байты ─────────

        public class RegVal
        {
            public string Name;
            public int Type;
            public byte[] Data;
        }

        const int REG_SZ = 1, REG_EXPAND_SZ = 2, REG_BINARY = 3, REG_DWORD = 4, REG_MULTI_SZ = 7, REG_QWORD = 11;

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern int RegQueryValueExW(SafeRegistryHandle key, string name, IntPtr reserved, out int type, byte[] data, ref int size);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern int RegSetValueExW(SafeRegistryHandle key, string name, int reserved, int type, byte[] data, int size);

        // Все значения ключа байт в байт: .NET дописывает к строкам нуль и меняет типы, а резерв должен вернуть ровно то, что было
        public static List<RegVal> ReadAll(RegistryKey k)
        {
            var list = new List<RegVal>();
            foreach (string name in k.GetValueNames())
            {
                int type, size = 0;
                if (RegQueryValueExW(k.Handle, name, IntPtr.Zero, out type, null, ref size) != 0) continue;
                var data = new byte[size];
                if (size > 0 && RegQueryValueExW(k.Handle, name, IntPtr.Zero, out type, data, ref size) != 0) continue;
                if (size != data.Length) Array.Resize(ref data, size);
                list.Add(new RegVal { Name = name, Type = type, Data = data });
            }
            return list;
        }

        public static void WriteRaw(RegistryKey k, RegVal v)
        {
            int err = RegSetValueExW(k.Handle, v.Name, 0, v.Type, v.Data, v.Data.Length);
            if (err != 0) throw new Win32Exception(err);
        }

        static byte[] Sz(string s) { return Encoding.Unicode.GetBytes(s + "\0"); }

        static List<RegVal> SettingsOf(RegistryKey mod)
        {
            using (var s = mod.OpenSubKey("Settings")) return s == null ? null : ReadAll(s);
        }

        // Мод включён: Disabled нет или 0
        static bool On(RegistryKey mod)
        {
            object v = mod.GetValue("Disabled");
            return !(v is int) || (int)v == 0;
        }

        // ───────── Темы и настройки по умолчанию ─────────

        public static string ThemeText(string file)
        {
            using (var s = typeof(Windhawk).Assembly.GetManifestResourceStream("Core.windhawk." + file))
            {
                if (s == null) return null;
                using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
            }
        }

        // Плоский JSON темы → значения реестра: строка — REG_SZ, число или true/false — REG_DWORD.
        // Другое (вложенное, дробь, null) — тема испорчена: такую не пишем вовсе.
        public static List<RegVal> ThemeValues(string json)
        {
            var d = Json.Parse(json);
            if (d == null) throw new FormatException("theme is not an object");
            var list = new List<RegVal>();
            foreach (var kv in d)
            {
                object v = kv.Value;
                if (v is string) list.Add(new RegVal { Name = kv.Key, Type = REG_SZ, Data = Sz((string)v) });
                else if (v is bool) list.Add(new RegVal { Name = kv.Key, Type = REG_DWORD, Data = BitConverter.GetBytes((bool)v ? 1 : 0) });
                else if (v is int && (int)v >= 0) list.Add(new RegVal { Name = kv.Key, Type = REG_DWORD, Data = BitConverter.GetBytes((int)v) });
                else if (v is long && (long)v >= 0 && (long)v <= uint.MaxValue) list.Add(new RegVal { Name = kv.Key, Type = REG_DWORD, Data = BitConverter.GetBytes((uint)(long)v) });
                else throw new FormatException("theme value " + kv.Key + " is neither a string nor a whole number");
            }
            return list;
        }

        public static List<RegVal> Theme(string file) { return ThemeValues(ThemeText(file)); }

        // Строка из REG_SZ: без завершающих нулей — Windhawk может записать её и без нуля в конце
        static string Text(byte[] data) { return Encoding.Unicode.GetString(data).TrimEnd('\0'); }

        static bool Same(RegVal a, RegVal b)
        {
            if (a.Type != b.Type) return false;
            if (a.Type == REG_SZ || a.Type == REG_EXPAND_SZ) return Text(a.Data) == Text(b.Data);
            return SameBytes(a.Data, b.Data);
        }

        static bool SameBytes(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        static RegVal Find(List<RegVal> list, string name)
        {
            return list.Find(delegate(RegVal v) { return string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase); });
        }

        // Ровно те же значения: те же имена, те же типы и данные
        static bool SameSet(List<RegVal> a, List<RegVal> b)
        {
            if (a.Count != b.Count) return false;
            foreach (var x in a)
            {
                var y = Find(b, x.Name);
                if (y == null || !Same(x, y)) return false;
            }
            return true;
        }

        // Все значения темы на месте (прочее в настройках — дело человека)
        static bool Covers(List<RegVal> actual, List<RegVal> theme)
        {
            foreach (var t in theme)
            {
                var a = Find(actual, t.Name);
                if (a == null || !Same(t, a)) return false;
            }
            return true;
        }

        // top поверх bottom: одноимённые заменяются, новые добавляются
        static List<RegVal> Overlay(List<RegVal> bottom, List<RegVal> top)
        {
            var list = new List<RegVal>(bottom);
            foreach (var t in top)
            {
                int i = list.FindIndex(delegate(RegVal v) { return string.Equals(v.Name, t.Name, StringComparison.OrdinalIgnoreCase); });
                if (i >= 0) list[i] = t; else list.Add(t);
            }
            return list;
        }

        // Часть мода, к которой относится настройка: taskbar.…, startMenu.…, volume.…
        static string Part(string name) { int dot = name.IndexOf('.'); return dot > 0 ? name.Substring(0, dot) : name; }

        static string[] OurDef(string id) { return Array.Find(Ours, delegate(string[] d) { return d[0] == id; }); }

        // Настройки оригиналов, которые переезжают в наш мод при первой установке: с префиксом части, типы как были
        static List<RegVal> Migrated(RegistryKey mods, string ourId)
        {
            var list = new List<RegVal>();
            foreach (var o in Originals)
            {
                if (o[2] != ourId || o[3] == null) continue;
                using (var k = mods.OpenSubKey(o[0]))
                {
                    var s = k != null ? SettingsOf(k) : null;
                    if (s != null) foreach (var v in s) list.Add(new RegVal { Name = o[3] + v.Name, Type = v.Type, Data = v.Data });
                }
            }
            return list;
        }

        // Какими должны стать настройки нашего мода. existing — нынешние (null — мода ещё не было).
        // Первая установка: тема или настройки по умолчанию, поверх — перенесённые из оригиналов.
        // Обновление «оформления»: части темы (taskbar., startMenu., notifications.) — ровно тема, прочее остаётся как есть
        // (громкость, свои части человека). Обновление «программ»: всё как есть, недостающее — по умолчанию.
        static List<RegVal> Target(string[] def, List<RegVal> existing, List<RegVal> migrated)
        {
            var theme = Theme(def[3]);
            if (existing == null) return Overlay(theme, migrated);
            if (def[0] == StyleId)
            {
                var parts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var t in theme) parts.Add(Part(t.Name));
                return Overlay(existing.FindAll(delegate(RegVal v) { return !parts.Contains(Part(v.Name)); }), theme);
            }
            return Overlay(existing, theme.FindAll(delegate(RegVal t) { return Find(existing, t.Name) == null; }));
        }

        // ───────── Манифест релиза модов ─────────

        public class Asset
        {
            public string Name, Sha;
            public long Size;
        }

        public class ModRelease
        {
            public string Id, Version, Name, Include, Exclude, Architecture;
            public Asset Source;
            public SortedDictionary<string, Asset> Dlls = new SortedDictionary<string, Asset>();   // "64", "32" → dll

            public List<Asset> Files()
            {
                var list = new List<Asset>(Dlls.Values);
                list.Add(Source);
                return list;
            }
        }

        public class ModsRelease
        {
            public string Tag;
            public List<ModRelease> Mods = new List<ModRelease>();
            public ModRelease Of(string id) { return Mods.Find(delegate(ModRelease m) { return m.Id == id; }); }
        }

        static readonly Regex AssetName = new Regex(@"^[A-Za-z0-9][A-Za-z0-9._\-]*$"), ShaHex = new Regex("^[0-9a-f]{64}$"),
            VersionNum = new Regex(@"^\d+(\.\d+){1,3}$"), TagName = new Regex(@"^windhawk-mods-[A-Za-z0-9.\-]+$");

        static bool Odd(string s)
        {
            foreach (char c in s) if (c < ' ' || c == '"') return true;
            return false;
        }

        static Asset AssetOf(Dictionary<string, object> a)
        {
            string name = Json.Str(a, "asset"), sha = Json.Str(a, "sha256");
            object size = null;
            if (a != null) a.TryGetValue("size", out size);
            long n = size is int ? (int)size : size is long ? (long)size : -1;
            if (name == null || !AssetName.IsMatch(name) || name.Contains("..") || sha == null || !ShaHex.IsMatch(sha) || n <= 0 || n > 64L * 1024 * 1024)
                throw new FormatException("bad asset in the manifest");
            return new Asset { Name = name, Sha = sha, Size = n };
        }

        // Разбор манифеста. Только наши два мода, только простые имена файлов и настоящие SHA-256 — иначе исключение
        public static ModsRelease ParseManifest(string json)
        {
            var d = Json.Parse(json);
            if (d == null) throw new FormatException("the manifest is not an object");
            var r = new ModsRelease { Tag = Json.Str(d, "tag") };
            if (r.Tag == null || !TagName.IsMatch(r.Tag)) throw new FormatException("bad tag in the manifest");
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object o in Json.List(d, "mods"))
            {
                var m = o as Dictionary<string, object>;
                var mr = new ModRelease
                {
                    Id = Json.Str(m, "id"), Version = Json.Str(m, "version"), Name = Json.Str(m, "name"),
                    Include = Json.Str(m, "include"), Exclude = Json.Str(m, "exclude"), Architecture = Json.Str(m, "architecture")
                };
                if (mr.Id == null || OurDef(mr.Id) == null || r.Of(mr.Id) != null) throw new FormatException("unknown or repeated mod in the manifest");
                if (mr.Version == null || !VersionNum.IsMatch(mr.Version)) throw new FormatException("bad version in the manifest");
                if (mr.Name == null || mr.Include == null || mr.Exclude == null || mr.Architecture == null || mr.Include == "" || Odd(mr.Name) || Odd(mr.Include) || Odd(mr.Exclude) || Odd(mr.Architecture))
                    throw new FormatException("bad mod values in the manifest");
                mr.Source = AssetOf(Json.Obj(m, "source"));
                var dlls = Json.Obj(m, "dll");
                if (dlls == null || dlls.Count == 0) throw new FormatException("no dll in the manifest");
                foreach (var kv in dlls)
                {
                    if (kv.Key != "32" && kv.Key != "64") throw new FormatException("bad architecture in the manifest");
                    mr.Dlls[kv.Key] = AssetOf(kv.Value as Dictionary<string, object>);
                }
                foreach (var a in mr.Files()) if (!names.Add(a.Name)) throw new FormatException("repeated file in the manifest");
                r.Mods.Add(mr);
            }
            if (r.Mods.Count == 0) throw new FormatException("no mods in the manifest");
            return r;
        }

        // Манифест — только вшитый в Core.exe (в проверках — подмена в поле)
        public static ModsRelease Manifest() { return ParseManifest(ManifestOverride ?? ThemeText("release.json")); }

        public static string AssetUrl(string tag, string name) { return "https://github.com/" + Catalog.Owner + "/core.txt/releases/download/" + tag + "/" + name; }

        public static string Sha(byte[] data)
        {
            using (var s = SHA256.Create()) return BitConverter.ToString(s.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
        }

        // Файл из папки загрузки — один раз в память, и проверяется уже прочитанное: между проверкой и записью
        // его никто не подменит. null — нет такого, другой размер или другая сумма.
        static byte[] ReadAsset(string dir, Asset a)
        {
            try
            {
                using (var f = new FileStream(Path.Combine(dir, a.Name), FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (f.Length != a.Size) return null;
                    var b = new byte[a.Size];
                    int at = 0, n;
                    while (at < b.Length && (n = f.Read(b, at, b.Length - at)) > 0) at += n;
                    if (at != b.Length || f.ReadByte() != -1) return null;
                    return Sha(b) == a.Sha ? b : null;
                }
            }
            catch { return null; }
        }

        // ───────── Резерв «как было» ─────────

        public static string DataDir
        {
            get { return Path.Combine(DataOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "dev.txt", "windhawk"); }
        }
        public static string BackupFile { get { return Path.Combine(DataDir, "before.json"); } }

        // Ключ мода до нас: был ли, все его значения (Disabled, LibraryFileName…), были ли настройки и какие
        public class KeyBackup
        {
            public bool Present, HadSettings;
            public List<RegVal> Values = new List<RegVal>(), Settings = new List<RegVal>();
        }

        // Резерв (формат 2): семь оригиналов — с настройками, наши два — только ключ
        public class Backup
        {
            public Dictionary<string, KeyBackup> Originals = new Dictionary<string, KeyBackup>(), Ours = new Dictionary<string, KeyBackup>();
        }

        static List<object> ValsJson(List<RegVal> vals)
        {
            var list = new List<object>();
            foreach (var v in vals) list.Add(new Dictionary<string, object> { { "name", v.Name }, { "type", v.Type }, { "data", Convert.ToBase64String(v.Data) } });
            return list;
        }

        // Только обычные типы значений и разумные размеры — иначе исключение
        static List<RegVal> ValsParse(System.Collections.IEnumerable list)
        {
            var result = new List<RegVal>();
            foreach (object o in list)
            {
                var v = o as Dictionary<string, object>;
                string name = Json.Str(v, "name"), data = Json.Str(v, "data");
                object type;
                if (v == null || name == null || data == null || !v.TryGetValue("type", out type) || !(type is int)) throw new FormatException("bad value in backup");
                int t = (int)type;
                if (t != REG_SZ && t != REG_EXPAND_SZ && t != REG_BINARY && t != REG_DWORD && t != REG_MULTI_SZ && t != REG_QWORD) throw new FormatException("bad value type in backup");
                byte[] bytes = Convert.FromBase64String(data);
                if (name.Length > 16383 || bytes.Length > 1024 * 1024) throw new FormatException("value too big in backup");
                result.Add(new RegVal { Name = name, Type = t, Data = bytes });
            }
            return result;
        }

        public static string BackupJson(Backup b)
        {
            var originals = new Dictionary<string, object>();
            foreach (var kv in b.Originals)
                originals[kv.Key] = new Dictionary<string, object> { { "present", kv.Value.Present }, { "values", ValsJson(kv.Value.Values) }, { "settings", kv.Value.HadSettings }, { "settingsValues", ValsJson(kv.Value.Settings) } };
            var ours = new Dictionary<string, object>();
            foreach (var kv in b.Ours)
                ours[kv.Key] = new Dictionary<string, object> { { "present", kv.Value.Present }, { "values", ValsJson(kv.Value.Values) } };
            return new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }.Serialize(
                new Dictionary<string, object> { { "format", 2 }, { "originals", originals }, { "ours", ours } });
        }

        static bool KnownOriginal(string id) { return Array.Exists(Originals, delegate(string[] o) { return o[0] == id; }); }

        public static Backup ParseBackup(string text)
        {
            var d = Json.Parse(text);
            object format = null;
            if (d != null) d.TryGetValue("format", out format);
            if (!(format is int) || (int)format != 2) throw new FormatException("not a format 2 backup");
            var b = new Backup();
            foreach (string part in new string[] { "originals", "ours" })
            {
                var mods = Json.Obj(d, part);
                if (mods == null) throw new FormatException("backup has no " + part);
                foreach (var kv in mods)
                {
                    var m = kv.Value as Dictionary<string, object>;
                    bool known = part == "originals" ? KnownOriginal(kv.Key) : OurDef(kv.Key) != null;
                    if (!known || m == null) throw new FormatException("unknown mod in backup");
                    object present, had;
                    m.TryGetValue("present", out present);
                    m.TryGetValue("settings", out had);
                    var kb = new KeyBackup { Present = present is bool && (bool)present, HadSettings = had is bool && (bool)had };
                    kb.Values = ValsParse(Json.List(m, "values"));
                    kb.Settings = ValsParse(Json.List(m, "settingsValues"));
                    (part == "originals" ? b.Originals : b.Ours)[kv.Key] = kb;
                }
            }
            return b;
        }

        // Резерв core.txt 0.10 (формат 1): у него нет поля format или оно 1
        public static bool IsLegacy(string text)
        {
            var d = Json.Parse(text);
            if (d == null) throw new FormatException("backup is not an object");
            object format;
            return !d.TryGetValue("format", out format) || format is int && (int)format == 1;
        }

        // Резерв 0.10 для одного мода: были ли настройки вообще, прежнее время их смены и все значения
        public class ModBackup
        {
            public bool HadSettings;
            public long? ChangeTime;
            public List<RegVal> Values = new List<RegVal>();
        }

        // Как писал резерв 0.10 — для проверок совместимости
        public static string LegacyJson(Dictionary<string, ModBackup> b)
        {
            var mods = new Dictionary<string, object>();
            foreach (var kv in b)
                mods[kv.Key] = new Dictionary<string, object> { { "settings", kv.Value.HadSettings }, { "changeTime", kv.Value.ChangeTime }, { "values", ValsJson(kv.Value.Values) } };
            return Json.Write(new Dictionary<string, object> { { "format", 1 }, { "mods", mods } });
        }

        // Разбор резерва 0.10. Только три оформителя, которых он касался
        public static Dictionary<string, ModBackup> ParseLegacy(string text)
        {
            var d = Json.Parse(text);
            if (d == null || !(Json.Obj(d, "mods") is Dictionary<string, object>)) throw new FormatException("backup has no mods");
            var result = new Dictionary<string, ModBackup>();
            foreach (var kv in Json.Obj(d, "mods"))
            {
                var m = kv.Value as Dictionary<string, object>;
                if (Array.IndexOf(LegacyMods, kv.Key) < 0 || m == null) throw new FormatException("unknown mod in backup");
                object had, time;
                m.TryGetValue("settings", out had);
                m.TryGetValue("changeTime", out time);
                var mb = new ModBackup { HadSettings = had is bool && (bool)had };
                if (time is int) mb.ChangeTime = (int)time; else if (time is long) mb.ChangeTime = (long)time;
                mb.Values = ValsParse(Json.List(m, "values"));
                result[kv.Key] = mb;
            }
            return result;
        }

        // Папка резерва: писать — только администраторам и системе, читать — всем. В %ProgramData% обычный
        // пользователь может создавать файлы в чужих подпапках, а резерв повышенный запуск потом пишет в реестр.
        static DirectorySecurity Locked()
        {
            var s = new DirectorySecurity();
            s.SetAccessRuleProtection(true, false);
            var all = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            s.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
            s.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
            s.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute, all, PropagationFlags.None, AccessControlType.Allow));
            // Проверки идут без повышения: себе — полный доступ, иначе за собой не убрать
            if (DataOverride != null)
                s.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User, FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
            return s;
        }

        // Владелец — администраторы или система. Папку или файл, созданные обычным пользователем, не используем.
        static bool Trusted(FileSystemSecurity sec)
        {
            var owner = sec.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
            if (owner == null) return false;
            if (owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || owner.IsWellKnown(WellKnownSidType.LocalSystemSid)) return true;
            return DataOverride != null && owner == WindowsIdentity.GetCurrent().User;
        }

        public static bool IsLocked(string dir)
        {
            var info = new DirectoryInfo(dir);
            if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0) return false;
            var sec = info.GetAccessControl();
            if (!Trusted(sec) || !sec.AreAccessRulesProtected) return false;
            foreach (FileSystemAccessRule r in sec.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            {
                var sid = (SecurityIdentifier)r.IdentityReference;
                bool admin = sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || sid.IsWellKnown(WellKnownSidType.LocalSystemSid) || DataOverride != null && sid == WindowsIdentity.GetCurrent().User;
                const FileSystemRights writes = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteAttributes | FileSystemRights.WriteExtendedAttributes | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
                if (r.AccessControlType == AccessControlType.Allow && !admin && (r.FileSystemRights & writes) != 0) return false;
            }
            return true;
        }

        // Создать или проверить и закрыть %ProgramData%\dev.txt и …\windhawk. false — папка чужая или это ссылка.
        static bool Secure(string dir)
        {
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir, Locked());
            var info = new DirectoryInfo(dir);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0) return false;
            if (!Trusted(info.GetAccessControl(AccessControlSections.Owner))) return false;
            info.SetAccessControl(Locked());
            return true;
        }

        static bool SecureData()
        {
            string dir = DataDir;
            return Secure(Path.GetDirectoryName(dir)) && Secure(dir);
        }

        // Файл резерва годится: не ссылка и создан администратором
        static bool TrustedFile(string file)
        {
            var info = new FileInfo(file);
            return (info.Attributes & FileAttributes.ReparsePoint) == 0 && Trusted(info.GetAccessControl(AccessControlSections.Owner));
        }

        // Через before.json.new и замену. Переписать поверх, если замену не дали, — нет: резерв «как было» лучше не
        // записать вовсе (тогда установка не начнётся), чем записать наполовину
        static void WriteBackup(string json)
        {
            Files.WriteAtomic(BackupFile, new UTF8Encoding(false).GetBytes(json), BackupFile + ".new", null, false);
        }

        static KeyBackup Snapshot(RegistryKey mods, string id, bool settings)
        {
            var kb = new KeyBackup();
            using (var k = mods.OpenSubKey(id))
            {
                if (k == null) return kb;
                kb.Present = true;
                kb.Values = ReadAll(k);
                if (settings)
                    using (var s = k.OpenSubKey("Settings"))
                    {
                        kb.HadSettings = s != null;
                        if (s != null) kb.Settings = ReadAll(s);
                    }
            }
            return kb;
        }

        // Какой резерв уже лежит — до остановки Проводника, только чтение. kept — наш, целый, нового формата: его не
        // трогаем; legacy — резерв 0.10 (его настройки перейдут в новый); нет файла — оба пусты. Чужой или испорченный —
        // BadBackup, и ничего не начинается
        static int CheckBackup(out bool kept, out Dictionary<string, ModBackup> legacy)
        {
            kept = false;
            legacy = null;
            if (!File.Exists(BackupFile)) return Done;
            if (!TrustedFile(BackupFile)) return BadBackup;
            try
            {
                string text = File.ReadAllText(BackupFile, Encoding.UTF8);
                if (IsLegacy(text)) legacy = ParseLegacy(text);
                else { ParseBackup(text); kept = true; }
                return Done;
            }
            catch { return BadBackup; }
        }

        // Резерв — до первой записи и один раз: повторная установка и обновление его не трогают (CheckBackup → kept),
        // иначе «как было» стало бы нашими модами. Резерв 0.10 превращается в новый: настройки трёх оформителей из него
        // (до темы dev.txt), остальное — как сейчас в реестре.
        static void EnsureBackup(RegistryKey mods, Dictionary<string, ModBackup> legacy)
        {
            var b = new Backup();
            foreach (var o in Originals) b.Originals[o[0]] = Snapshot(mods, o[0], true);
            foreach (var d in Ours) b.Ours[d[0]] = Snapshot(mods, d[0], false);
            if (legacy != null)
                foreach (var kv in legacy)
                {
                    KeyBackup kb;
                    if (b.Originals.TryGetValue(kv.Key, out kb) && kb.Present) { kb.HadSettings = kv.Value.HadSettings; kb.Settings = kv.Value.Values; }
                }
            WriteBackup(BackupJson(b));
            Log("backup");
        }

        // ───────── Запись ─────────

        // Время смены настроек: по нему движок Windhawk замечает новые настройки и мод перечитывает их без перезапуска.
        // Должно вырасти — иначе на единицу больше прежнего.
        public static int NextTime(object previous, long unixNow)
        {
            int now = (int)(unixNow & 0x7fffffff);
            if (previous is int && now <= (int)previous && (int)previous < int.MaxValue) return (int)previous + 1;
            return now;
        }

        static long UnixNow() { return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds; }

        static void Log(string what) { if (Trace != null) Trace.Add(what); }

        // Настройки мода целиком заменяются на values: сначала ключ Settings очищается (мод читает массив до первой
        // пустой строки, и хвост прежнего длинного массива иначе остался бы), потом значения, и последним — новое время.
        static void Replace(RegistryKey mod, string id, List<RegVal> values, bool keepSettings)
        {
            mod.DeleteSubKeyTree("Settings", false);
            Log("clear " + id);
            if (keepSettings)
                using (var s = mod.CreateSubKey("Settings"))
                    foreach (var v in values) { WriteRaw(s, v); Log("set " + id + " " + v.Name); }
            mod.SetValue("SettingsChangeTime", NextTime(mod.GetValue("SettingsChangeTime"), UnixNow()), RegistryValueKind.DWord);
            Log("time " + id);
        }

        static void SetDword(RegistryKey k, string id, string name, int value, string what)
        {
            object v = k.GetValue(name);
            if (v is int && (int)v == value && k.GetValueKind(name) == RegistryValueKind.DWord) return;
            k.SetValue(name, value, RegistryValueKind.DWord);
            Log(what + " " + id);
        }

        static void SetText(RegistryKey k, string id, string name, string value)
        {
            if (k.GetValue(name) as string == value && k.GetValueKind(name) == RegistryValueKind.String) return;
            k.SetValue(name, value, RegistryValueKind.String);
            Log("value " + id + " " + name);
        }

        static bool SameText(RegistryKey k, string name, string value)
        {
            if (k.GetValue(name) as string != value) return false;
            try { return k.GetValueKind(name) == RegistryValueKind.String; } catch { return false; }
        }

        // Новый файл пишется на месте, а не переносится из временной папки: так он наследует права папки Windhawk
        // (чтение для ALL APPLICATION PACKAGES — иначе мод не загрузится в приложения из Store)
        static void WriteNew(string file, byte[] data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            using (var f = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None)) f.Write(data, 0, data.Length);
        }

        static void WriteOver(string file, byte[] data)
        {
            string tmp = file + ".devtxt-new";
            if (File.Exists(tmp)) File.Delete(tmp);
            WriteNew(tmp, data);
            if (File.Exists(file)) File.Replace(tmp, file, null);
            else File.Move(tmp, file);
        }

        static bool SameFile(string file, byte[] data)
        {
            try { return File.Exists(file) && new FileInfo(file).Length == data.Length && SameBytes(File.ReadAllBytes(file), data); }
            catch { return false; }
        }

        // Нынешняя dll мода — ровно та, что в манифесте, во всех нужных архитектурах
        static bool DllsMatch(string appData, ModRelease m, string lib)
        {
            if (string.IsNullOrEmpty(lib) || lib.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !lib.StartsWith(m.Id + "_", StringComparison.OrdinalIgnoreCase)) return false;
            foreach (var kv in m.Dlls)
            {
                string f = Path.Combine(DllDir(appData, kv.Key), lib);
                try
                {
                    if (!File.Exists(f) || new FileInfo(f).Length != kv.Value.Size || Sha(File.ReadAllBytes(f)) != kv.Value.Sha) return false;
                }
                catch { return false; }
            }
            return true;
        }

        static readonly Random Rnd = new Random();

        // Имя dll, как у Windhawk: <id>_<версия>_<6 случайных цифр>.dll — каждый раз новое: прежнюю может держать процесс
        static string NewDllName(string appData, ModRelease m)
        {
            while (true)
            {
                string name = m.Id + "_" + m.Version + "_" + Rnd.Next(100000, 1000000) + ".dll";
                bool taken = false;
                foreach (string arch in new string[] { "32", "64" }) if (File.Exists(Path.Combine(DllDir(appData, arch), name))) taken = true;
                if (!taken) return name;
            }
        }

        // Прежние dll нашего мода — удалить, кроме keep. Занятую процессом Windows удалить не даст: она остаётся до следующего раза.
        static void Sweep(string appData, string id, string keep)
        {
            foreach (string arch in new string[] { "32", "64" })
            {
                string dir = DllDir(appData, arch);
                if (!Directory.Exists(dir)) continue;
                foreach (string f in Directory.GetFiles(dir, "*.dll"))
                {
                    string n = Path.GetFileName(f);
                    if (!n.StartsWith(id + "_", StringComparison.OrdinalIgnoreCase) || !n.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;
                    if (keep != null && string.Equals(n, keep, StringComparison.OrdinalIgnoreCase)) continue;
                    try { File.Delete(f); Log("removed " + arch + " " + n); }
                    catch { Log("busy " + arch + " " + n); }
                }
            }
        }

        // Один наш мод: dll, исходник, значения ключа, настройки, и включается он последним. dry — только узнать,
        // нужно ли что-то менять. true — нужно (или изменено).
        static bool SyncOurs(RegistryKey mods, string appData, ModRelease m, Dictionary<string, byte[]> bytes, bool dry)
        {
            string[] def = OurDef(m.Id);
            RegistryKey k = mods.OpenSubKey(m.Id, !dry);
            bool fresh = k == null;
            try
            {
                string lib = fresh ? null : k.GetValue("LibraryFileName") as string;
                bool dllOk = !fresh && DllsMatch(appData, m, lib);
                bool valuesOk = dllOk && SameText(k, "Version", m.Version) && SameText(k, "Include", m.Include) && SameText(k, "Exclude", m.Exclude) && SameText(k, "Architecture", m.Architecture);
                string src = SourceFile(appData, m.Id);
                bool srcOk = SameFile(src, bytes[m.Source.Name]);
                List<RegVal> existing = fresh ? null : SettingsOf(k) ?? new List<RegVal>();
                var target = Target(def, existing, fresh ? Migrated(mods, m.Id) : null);
                bool settingsOk = !fresh && SameSet(existing, target);
                if (valuesOk && srcOk && settingsOk && On(k)) return false;
                if (dry) return true;

                // Пока меняются dll и ключ, мод выключен: движок выгрузит прежнюю dll и загрузит новую уже с новыми настройками
                if (fresh) k = mods.CreateSubKey(m.Id);
                if (fresh || !valuesOk) SetDword(k, m.Id, "Disabled", 1, "off");
                if (!dllOk)
                {
                    lib = NewDllName(appData, m);
                    foreach (var kv in m.Dlls) { WriteNew(Path.Combine(DllDir(appData, kv.Key), lib), bytes[kv.Value.Name]); Log("dll " + m.Id + " " + kv.Key + " " + lib); }
                }
                if (!srcOk) { WriteOver(src, bytes[m.Source.Name]); Log("source " + m.Id); }
                if (!valuesOk)
                {
                    SetText(k, m.Id, "LibraryFileName", lib);
                    SetText(k, m.Id, "Version", m.Version);
                    SetText(k, m.Id, "Include", m.Include);
                    SetText(k, m.Id, "Exclude", m.Exclude);
                    SetText(k, m.Id, "Architecture", m.Architecture);
                }
                if (!settingsOk) Replace(k, m.Id, target, true);
                SetDword(k, m.Id, "Disabled", 0, "on");
                return true;
            }
            finally { if (k != null) k.Close(); }
        }

        // Вся установка: сначала выключить оригиналы, потом наши моды, потом убрать их прежние dll
        static bool Sync(RegistryKey mods, string appData, ModsRelease rel, Dictionary<string, byte[]> bytes, bool dry)
        {
            bool changed = false;
            foreach (var o in Originals)
                using (var k = mods.OpenSubKey(o[0], !dry))
                    if (k != null && On(k))
                    {
                        changed = true;
                        if (!dry) SetDword(k, o[0], "Disabled", 1, "off");
                    }
            foreach (var m in rel.Mods) if (SyncOurs(mods, appData, m, bytes, dry)) changed = true;
            if (!dry)
                foreach (var m in rel.Mods)
                {
                    string lib;
                    using (var k = mods.OpenSubKey(m.Id)) lib = k != null ? k.GetValue("LibraryFileName") as string : null;
                    Sweep(appData, m.Id, lib);
                }
            return changed;
        }

        // Для проверок: «пиши» сразу, без core.txt (страховка ExplorerGone всё равно смотрит на подменный Проводник)
        static bool GoAtOnce() { return true; }

        internal static int Install(string dir) { return Install(dir, GoAtOnce); }
        internal static int Restore() { return Restore(GoAtOnce); }

        // Поставить или обновить наши моды из файлов в dir. Сначала все проверки — только чтение: Windhawk, манифест,
        // каждый файл против вшитого манифеста, есть ли что менять, папка и файл резерва. Хоть что-то не так — отказ;
        // всё уже как надо — Done; Проводник при этом никто не трогал. Есть что писать — ready(): «готов» для core.txt и
        // его ответ. «Пиши» (true) — Проводник остановлен; только тогда запись. Отмена или молчание — ExplorerUp.
        internal static int Install(string dir, Func<bool> ready)
        {
            if (string.IsNullOrEmpty(dir) || !Path.IsPathRooted(dir)) return BadArgs;
            string appData;
            int ok = Usable(out appData);
            if (ok != Done) return ok;
            ModsRelease rel;
            try { rel = Manifest(); }
            catch { return BadManifest; }
            var bytes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in rel.Mods)
                foreach (var a in m.Files())
                {
                    byte[] b = ReadAsset(dir, a);
                    if (b == null) return BadFile;
                    bytes[a.Name] = b;
                }
            // Есть ли что менять — ключ открыт только на чтение. Ключа модов ещё нет — значит, нет и наших модов
            using (var root = Root(false))
            {
                if (root == null) return NoMods;
                using (var read = root.OpenSubKey(ModsPath))
                    if (read != null && !Sync(read, appData, rel, bytes, true)) return Done;
            }
            if (!SecureData()) return BadFolder;
            bool kept;
            Dictionary<string, ModBackup> legacy;
            ok = CheckBackup(out kept, out legacy);
            if (ok != Done) return ok;
            if (!ready() || !ExplorerGone()) return ExplorerUp;
            using (var root = Root(true))
            using (var mods = root != null ? root.CreateSubKey(ModsPath) : null)
            {
                if (mods == null) return NoMods;
                if (!Sync(mods, appData, rel, bytes, true)) return Done;   // пока ждали ответа, всё стало как надо
                if (!kept) EnsureBackup(mods, legacy);
                Sync(mods, appData, rel, bytes, false);
            }
            return Done;
        }

        // Вернуть как было. Сначала наши: ключ, которого до нас не было, удаляется вместе с исходником и dll; бывший до нас —
        // только выключается (включённым рядом с оригиналами ему нельзя). Потом оригиналам — их настройки (с новым временем,
        // если они менялись) и включённость, байт в байт. Резерв 0.10 возвращает настройки трёх оформителей, как в 0.10.
        // Как и установка: все проверки и разбор резерва — до ready(), запись — только после «пиши».
        internal static int Restore(Func<bool> ready)
        {
            string appData;
            int ok = Usable(out appData);
            if (ok != Done) return ok;
            if (!File.Exists(BackupFile)) return NoBackup;
            if (!SecureData() || !TrustedFile(BackupFile)) return BadBackup;
            Backup b = null;
            Dictionary<string, ModBackup> legacy = null;
            try
            {
                string text = File.ReadAllText(BackupFile, Encoding.UTF8);
                if (IsLegacy(text)) legacy = ParseLegacy(text); else b = ParseBackup(text);
            }
            catch { return BadBackup; }
            if (!ready() || !ExplorerGone()) return ExplorerUp;
            using (var root = Root(true))
            using (var mods = root != null ? root.OpenSubKey(ModsPath, true) : null)
            {
                if (mods != null && legacy != null)
                    foreach (var kv in legacy)
                        using (var k = mods.OpenSubKey(kv.Key, true))
                            if (k != null) Replace(k, kv.Key, kv.Value.Values, kv.Value.HadSettings);   // мод удалили — возвращать некуда
                if (mods != null && b != null) RestoreAll(mods, appData, b);
            }
            File.Delete(BackupFile);
            Log("backup deleted");
            return Done;
        }

        static void RestoreAll(RegistryKey mods, string appData, Backup b)
        {
            foreach (var kv in b.Ours)
            {
                string lib = null;
                bool there;
                using (var k = mods.OpenSubKey(kv.Key, true))
                {
                    there = k != null;
                    if (there && kv.Value.Present)
                    {
                        lib = k.GetValue("LibraryFileName") as string;
                        SetDword(k, kv.Key, "Disabled", 1, "off");
                    }
                }
                if (!kv.Value.Present)
                {
                    if (there) { mods.DeleteSubKeyTree(kv.Key, false); Log("delete " + kv.Key); }
                    string src = SourceFile(appData, kv.Key);
                    if (File.Exists(src)) { File.Delete(src); Log("source deleted " + kv.Key); }
                }
                Sweep(appData, kv.Key, lib);
            }
            foreach (var kv in b.Originals)
            {
                if (!kv.Value.Present) continue;
                using (var k = mods.OpenSubKey(kv.Key, true))
                {
                    if (k == null) continue;   // мод удалили — возвращать некуда
                    bool has;
                    List<RegVal> now;
                    using (var s = k.OpenSubKey("Settings")) { has = s != null; now = has ? ReadAll(s) : new List<RegVal>(); }
                    if (has != kv.Value.HadSettings || !SameSet(now, kv.Value.Settings)) Replace(k, kv.Key, kv.Value.Settings, kv.Value.HadSettings);
                    var was = Find(kv.Value.Values, "Disabled");
                    var cur = Find(ReadAll(k), "Disabled");
                    if (was != null && (cur == null || cur.Type != was.Type || !SameBytes(cur.Data, was.Data))) { WriteRaw(k, was); Log("disabled " + kv.Key); }
                    else if (was == null && cur != null) { k.DeleteValue("Disabled"); Log("disabled " + kv.Key); }
                }
            }
        }

        // Точка входа повышенного запуска: одно действие, без окна, итог — кодом выхода.
        // --windhawk install <папка с файлами> <ключ> | --windhawk restore <ключ> — и ничего больше. Ключ — номер
        // действия (Guid, 32 строчные шестнадцатеричные цифры): по нему открываются события рукопожатия, которые создал
        // обычный core.txt. Их нет (ключ чужой, core.txt уже закрылся) — BadArgs, ничего не меняется.
        public static int Elevated(string[] args)
        {
            try
            {
                string key;
                if (args.Length == 3 && args[0] == "--windhawk" && args[1] == "restore" && (key = Key(args[2])) != null)
                    using (var hs = Handshake.Open(key)) return hs == null ? BadArgs : Restore(hs.Ready);
                if (args.Length == 4 && args[0] == "--windhawk" && args[1] == "install" && (key = Key(args[3])) != null)
                    using (var hs = Handshake.Open(key)) return hs == null ? BadArgs : Install(args[2], hs.Ready);
                return BadArgs;
            }
            catch { return Failed; }
        }

        // Ключ действия: ровно так, как его пишет core.txt (Guid "N"), — иначе null
        internal static string Key(string s)
        {
            Guid g;
            return s != null && Guid.TryParseExact(s, "N", out g) && g.ToString("N") == s ? s : null;
        }

        // Событие рукопожатия: what — ready, go или cancel. В Local\ — сеанс тот же, а повышенный и обычный запуски
        // видят одни имена. create — его создаёт обычный core.txt: себе и администраторам (помощник бывает и другой
        // учётной записью — «вход администратора» в запросе Windows). Имя уже занято — не наше, исключение
        internal static EventWaitHandle Signal(string key, string what, bool create)
        {
            string name = @"Local\devtxt-core-wh-" + key + "-" + what;
            if (!create) return EventWaitHandle.OpenExisting(name, EventWaitHandleRights.Synchronize | EventWaitHandleRights.Modify);
            var sec = new EventWaitHandleSecurity();
            using (var me = WindowsIdentity.GetCurrent())   // токен процесса — освобождаем сразу, а не когда соберёт финализатор
                sec.AddAccessRule(new EventWaitHandleAccessRule(me.User, EventWaitHandleRights.FullControl, AccessControlType.Allow));
            sec.AddAccessRule(new EventWaitHandleAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), EventWaitHandleRights.Synchronize | EventWaitHandleRights.Modify, AccessControlType.Allow));
            bool fresh;
            var h = new EventWaitHandle(false, EventResetMode.ManualReset, name, out fresh, sec);
            if (!fresh) { h.Close(); throw new IOException("the handshake name is taken"); }
            return h;
        }

        // Помощник: те же три события, открытые по ключу
        internal sealed class Handshake : IDisposable
        {
            EventWaitHandle ready, go, cancel;

            // null — событий нет или их не открыть
            public static Handshake Open(string key)
            {
                var h = new Handshake();
                try
                {
                    h.ready = Signal(key, "ready", false);
                    h.go = Signal(key, "go", false);
                    h.cancel = Signal(key, "cancel", false);
                    return h;
                }
                catch { h.Dispose(); return null; }
            }

            // Всё проверено, есть что писать: «готов» — и ждём ответа не дольше ExplorerWaitMs. true — «пиши» (Проводник
            // остановлен); false — «отмена» или ответа нет. Взведены оба — отмена важнее
            public bool Ready()
            {
                ready.Set();
                return WaitHandle.WaitAny(new WaitHandle[] { cancel, go }, ExplorerWaitMs) == 1;
            }

            public void Dispose()
            {
                foreach (var e in new EventWaitHandle[] { ready, go, cancel }) if (e != null) try { e.Close(); } catch { }
            }
        }

        // ───────── Обычный core.txt ─────────

        internal static string FetchError;   // чем кончилось скачивание, для человека

        // Повышенный помощник глазами обычного core.txt. Не запущен — Started == false, а Code говорит почему (отменили
        // запрос, не запустился). Запущен — рукопожатие: помощник взводит Ready, когда всё проверил и готов писать;
        // core.txt отвечает Go (Проводник остановлен — пиши) или Cancel (ничего не меняй). Exited взведён, когда
        // помощник вышел, ExitCode — его код. Dispose освобождает события и дескриптор процесса — на любом пути
        internal class Helper : IDisposable
        {
            public int Code, Id;   // Id — номер процесса помощника (0 — неизвестен): он попадает в отметку
            public WaitHandle Exited;
            public Func<int> ExitCode;
            public EventWaitHandle Ready, Go, Cancel;
            public Action Free;    // что освободить ещё (процесс)

            public bool Started { get { return Exited != null; } }

            // Вышел ли он за ms. Дескриптор уже закрыт — ждать нечего
            public bool Gone(int ms)
            {
                try { return Exited.WaitOne(ms); }
                catch { return true; }
            }

            public int Exit()
            {
                try { return ExitCode(); }
                catch { return Failed; }
            }

            public void Stop() { try { Cancel.Set(); } catch { } }

            public void Dispose()
            {
                foreach (var h in new WaitHandle[] { Ready, Go, Cancel, Exited }) if (h != null) try { h.Close(); } catch { }
                Action free = Free;
                Free = null;
                if (free != null) try { free(); } catch { }
            }
        }

        // Дескриптор процесса как WaitHandle — чтобы ждать его вместе с событиями (WaitAny). Сам дескриптор принадлежит
        // Process и закрывается вместе с ним
        sealed class ProcessWait : WaitHandle
        {
            public ProcessWait(IntPtr handle) { SafeWaitHandle = new SafeWaitHandle(handle, false); }
        }

        static volatile Helper current;    // помощник идущего действия: его отменяет ShellBack
        static Helper straggler;           // помощник прошлого действия, не вышедший вовремя
        static volatile bool recovering;   // RecoverShell ждёт помощника прошлого запуска core.txt или оболочку
        static volatile bool recoverHelper;   // …и сейчас — именно помощника
        static readonly object helperGate = new object();

        // Идёт возврат Проводника после прошлого запуска (RecoverShell). Его поток фоновый и умер бы вместе с процессом,
        // так и не вернув Проводник: окно ждёт его, как действие с модами (MainWindow.Waiting), и не открывает окно папки
        internal static bool Recovering { get { return recovering; } }

        // RecoverShell ждёт помощника прошлого запуска: он, может быть, как раз пишет моды — сеанс просят подождать
        // (Program.EndingRefused). Ожидание оболочки сеанс не держит: после входа Windows поднимет Проводник сама
        internal static bool RecoveringHelper { get { return recoverHelper; } }

        // Новое действие сейчас начинать нельзя: ещё работает помощник прошлого действия (этого запуска или прошлого) —
        // два помощника писали бы в одни и те же ключи, а Проводник остановили бы дважды
        internal static bool HelperBusy { get { lock (helperGate) return straggler != null || recovering; } }

        // Установить (install) или вернуть как было (restore). Файлы скачиваются и проверяются до того, как тронут
        // Проводник. Потом — запрос Windows: Process.Start с runas возвращается только после ответа, а отвечать можно
        // сколько угодно — Проводник всё это время работает. Отказали или помощник не запустился — Проводник не тронут.
        // Согласились — рукопожатие (Talk): Проводник останавливается, только когда помощник всё проверил и сказал
        // «готов», и запускается снова — даже если помощник упал. stage — что сейчас происходит, для раздела.
        public static int Run(string action, Action<string> stage)
        {
            if (action != "install" && action != "restore") return BadArgs;
            if (stage == null) stage = delegate { };
            string what = action == "install" ? "моды Windhawk, установка" : "моды Windhawk, возврат как было";
            if (HelperBusy)
            {
                Journal.Write(what + ": помощник прошлого действия ещё работает — не начинаю");
                return StillRunning;
            }
            string args = "--windhawk restore";
            if (action == "install")
            {
                stage("Скачиваю моды…");
                FetchError = null;
                string dir;
                try { dir = Fetch(); }
                catch (Exception e) { FetchError = e.Message; Journal.Write(what + ": не скачалось — " + e.Message); return NoDownload; }
                if (string.IsNullOrEmpty(dir) || dir.IndexOf('"') >= 0) return NoDownload;
                args = "--windhawk install \"" + dir.TrimEnd('\\') + "\"";
            }
            stage("Жду разрешения Windows…");
            Helper helper = null;
            try { helper = Elevate(args); } catch { }
            if (helper == null || !helper.Started)
            {
                int no = helper == null ? NotStarted : helper.Code;
                if (helper != null) helper.Dispose();
                Journal.Write(what + ": помощник не запущен, код " + no + " — Проводник не тронут");
                return no;
            }
            bool alive = false;
            int code;
            try
            {
                current = helper;
                code = Talk(helper, action, what, stage, out alive);
            }
            finally
            {
                current = null;
                if (alive) Straggle(helper, what); else helper.Dispose();
            }
            Journal.Write(what + ": код " + code);
            return code;
        }

        // Рукопожатие с помощником и Проводник. alive — помощник так и не вышел: его дескриптор освободится, когда выйдет
        static int Talk(Helper helper, string action, string what, Action<string> stage, out bool alive)
        {
            alive = false;
            // Помощник проверяет Windhawk, файлы и резерв. Отказал или менять нечего — вышел сам: Проводник не тронут
            int first = WaitHandle.WaitAny(new WaitHandle[] { helper.Exited, helper.Ready }, ReadyMs);
            if (first == 0) return Untouched(helper, what, "закончил");
            if (first == WaitHandle.WaitTimeout)
            {
                helper.Stop();
                alive = !helper.Gone(CancelMs);
                Journal.Write(what + ": помощник не сказал «готов» за " + ReadyMs / 1000 + " с — отменено, Проводник не тронут");
                return TooSlow;
            }
            stage("Останавливаю Проводник…");
            // Вышел, уже сказав «готов» (не дождался ответа, упал), — тоже не трогаем: остановленный Проводник был бы зря.
            // Смотрим последним делом перед отметкой и остановкой: дескриптор процесса уже сигнален — помощника нет
            if (helper.Gone(0)) return Untouched(helper, what, "вышел после «готов», не дождавшись «пиши»");
            int code;
            bool stopped = false, back;
            try
            {
                // Отметка — до остановки: процесс может оборваться посреди неё. false — core.txt уже завершается
                if (MarkStopped(helper.Id))
                {
                    stopped = StopExplorer();
                    Journal.Write(stopped ? "Проводник остановлен" : "Проводник не остановился");
                }
                if (stopped && GoAhead(helper))
                {
                    stage(action == "install" ? "Ставлю моды…" : "Возвращаю как было…");
                    if (helper.Gone(HelperMs)) code = helper.Exit();
                    else
                    {
                        alive = true;
                        code = Failed;
                        Journal.Write(what + ": помощник не закончил за " + HelperMs / 1000 + " с");
                    }
                }
                else
                {
                    // Проводник не остановился (или core.txt закрывается): помощнику — «отмена», а Проводник запускаем,
                    // только когда он вышел. Успел записать (Done) — так и говорим
                    stage("Отменяю…");
                    helper.Stop();
                    if (helper.Gone(CancelMs)) code = helper.Exit() == Done ? Done : ExplorerStuck;
                    else { alive = true; code = ExplorerStuck; }
                }
            }
            catch (Exception e)
            {
                Journal.Write(what + ": " + e.Message);
                helper.Stop();
                alive = !helper.Gone(CancelMs);
                code = Failed;
            }
            finally
            {
                stage("Запускаю Проводник…");
                try { back = StartAgain(false); } catch { back = false; }
            }
            if (!back)
            {
                Journal.Write(what + ": код " + code + ", но Проводник не запустился");
                code = ShellDown;
            }
            return code;
        }

        // Помощник вышел, а Проводник никто не трогал: его код как есть. Done здесь — менять было нечего (AlreadyDone):
        // «Проводник перезапущен» было бы неправдой
        static int Untouched(Helper helper, string what, string how)
        {
            int c = helper.Exit();
            Journal.Write(what + ": помощник " + how + ", код " + c + " — Проводник не тронут");
            return c == Done ? AlreadyDone : c;
        }

        // «Пиши» — под тем же замком, что и выход процесса: если core.txt уже завершается (ShellBack запускает
        // Проводник), помощнику писать нельзя
        static bool GoAhead(Helper h)
        {
            lock (shellGate)
            {
                if (Leaving) return false;
                h.Go.Set();
                return true;
            }
        }

        // Помощник не вышел вовремя: его дескриптор держим, пока он не выйдет (тогда и освобождаем), а новое действие
        // до тех пор не начинается (HelperBusy)
        static void Straggle(Helper h, string what)
        {
            lock (helperGate) straggler = h;
            try
            {
                new Thread(delegate()
                {
                    h.Gone(Timeout.Infinite);
                    Journal.Write(what + ": помощник всё-таки вышел, код " + h.Exit());
                    lock (helperGate) if (straggler == h) straggler = null;
                    h.Dispose();
                }) { IsBackground = true, Name = "windhawk-helper" }.Start();
            }
            catch
            {
                lock (helperGate) straggler = null;
                h.Dispose();
            }
        }

        // Скачать файлы релиза модов из вшитого манифеста во временную папку, с проверкой размера и SHA-256
        static string FetchFiles()
        {
            var rel = Manifest();
            string dir = null;
            foreach (var m in rel.Mods)
                foreach (var a in m.Files())
                {
                    string file = Releases.Download(new Release { Version = new Version(1, 0), Url = AssetUrl(rel.Tag, a.Name), Sha = a.Sha, Name = a.Name, Size = a.Size }, null);
                    dir = Path.GetDirectoryName(file);
                }
            return dir;
        }

        // Запустить себя с повышением на одно действие. Запрос UAC — один на действие; Process.Start возвращается после
        // ответа на него. События рукопожатия создаются до запуска — с новым ключом на каждое действие, так что чужой
        // процесс не может ни выдать себя за «готов» прошлого действия, ни ответить за core.txt
        static Helper StartElevated(string args)
        {
            string key = Guid.NewGuid().ToString("N");
            var h = new Helper { Code = NotStarted };
            try
            {
                h.Ready = Signal(key, "ready", true);
                h.Go = Signal(key, "go", true);
                h.Cancel = Signal(key, "cancel", true);
            }
            catch (Exception e)
            {
                Journal.Write("моды Windhawk: события рукопожатия не созданы — " + e.Message);
                return h;
            }
            var psi = new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, args + " " + key)
            {
                Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden
            };
            Process p = null;
            try { p = Process.Start(psi); }
            catch (Win32Exception e) { h.Code = e.NativeErrorCode == 1223 ? Cancelled : NotStarted; }
            catch { }
            if (p == null) return h;
            h.Free = delegate { p.Dispose(); };
            try
            {
                h.Id = p.Id;
                h.Exited = new ProcessWait(p.Handle);
                h.ExitCode = delegate { return p.ExitCode; };
            }
            catch
            {
                // Без дескриптора процесса ждать нечего: просим его отменить и считаем, что не запустился
                try { h.Cancel.Set(); } catch { }
                h.Exited = null;
            }
            return h;
        }

        // ───────── Проводник ─────────

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")]
        static extern bool PostMessageW(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")]
        static extern int GetWindowThreadProcessId(IntPtr hwnd, out int pid);
        [DllImport("user32.dll")]
        static extern IntPtr GetShellWindow();

        // explorer.exe в нашем сеансе: шелл и окна папок в отдельных процессах. Чужие сеансы не трогаем. Процесс без
        // потоков уже вышел (его ещё держит чей-то дескриптор) — это не Проводник
        static List<Process> ExplorerProcesses()
        {
            int me;
            using (var self = Process.GetCurrentProcess()) me = self.SessionId;
            var list = new List<Process>();
            foreach (var p in Process.GetProcessesByName("explorer"))
            {
                bool mine = false;
                try { mine = p.SessionId == me && p.Threads.Count > 0; } catch { }
                if (mine) list.Add(p); else p.Dispose();
            }
            return list;
        }

        static bool ExplorerInSession()
        {
            var list = ExplorerProcesses();
            foreach (var p in list) p.Dispose();
            return list.Count > 0;
        }

        // Есть ли в сеансе explorer.exe, запущенный не раньше since (времени отметки, UTC — MarkTime). Окна папок в
        // отдельных процессах, пережившие остановку Проводника, старше отметки: оболочку они не поднимут, и ждать её от
        // них незачем (RecoverShell). Время запуска не узнать — процесс считаем свежим: подождать лишнее лучше, чем
        // запустить второй explorer.exe, который откроет окно папки
        static bool ExplorerSince(DateTime since)
        {
            bool any = false;
            foreach (var p in ExplorerProcesses())
            {
                try
                {
                    if (any) continue;
                    DateTime at;
                    try { at = p.StartTime.ToUniversalTime(); } catch { at = DateTime.MaxValue; }
                    any = StartedSince(at, since);
                }
                finally { p.Dispose(); }
            }
            return any;
        }

        // Допуск в пользу «свежий»: часы перевели назад (синхронизация времени) между отметкой и запуском Проводника —
        // его explorer.exe окажется «старше» отметки, и без допуска рядом с ним запустился бы второй
        internal static readonly TimeSpan MarkSlack = TimeSpan.FromMinutes(2);

        // started и since — UTC. Отметка без времени (since — DateTime.MinValue) — свежий любой explorer.exe
        internal static bool StartedSince(DateTime started, DateTime since)
        {
            return since.Ticks <= MarkSlack.Ticks || started >= since - MarkSlack;
        }

        static bool WaitGone(int ms)
        {
            var sw = Stopwatch.StartNew();
            while (ExplorerInSession())
            {
                if (sw.ElapsedMilliseconds >= ms) return false;
                Thread.Sleep(200);
            }
            return true;
        }

        static int OwnerPid(IntPtr w)
        {
            int pid;
            GetWindowThreadProcessId(w, out pid);
            return pid;
        }

        static bool IsExplorer(int pid)
        {
            if (pid == 0) return false;
            try { using (var p = Process.GetProcessById(pid)) return string.Equals(p.ProcessName, "explorer", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        // Окно верхнего уровня класса cls, которым владеет explorer.exe. Тот же класс бывает и у других программ (замены
        // панели задач, их окна-заглушки) — их пропускаем, как dock.txt (ShellWindows.Tray)
        static IntPtr ExplorerWindow(string cls)
        {
            IntPtr w = IntPtr.Zero;
            for (int i = 0; i < 8; i++)
            {
                w = FindWindowExW(IntPtr.Zero, w, cls, null);
                if (w == IntPtr.Zero) break;
                if (IsExplorer(OwnerPid(w))) return w;
            }
            return IntPtr.Zero;
        }

        // Оболочка Проводника на месте: его панель задач, рабочий стол или окно оболочки. Есть — новый explorer.exe не
        // нужен: поверх живой оболочки он лишь открыл бы окно папки. Окна чужих программ с теми же классами не в счёт
        static bool ShellAlive()
        {
            if (ExplorerWindow("Shell_TrayWnd") != IntPtr.Zero || ExplorerWindow("Progman") != IntPtr.Zero) return true;
            IntPtr s = GetShellWindow();
            return s != IntPtr.Zero && IsExplorer(OwnerPid(s));
        }

        // Помощнику, после «пиши»: core.txt уже остановил Проводник. Страховка: ExplorerQuietMs его не должно быть ни разу
        // (поднять его могли Windows или сам человек). Появился — false, и ничего не меняется (ExplorerUp)
        internal static bool ExplorerGone()
        {
            var sw = Stopwatch.StartNew();
            while (true)
            {
                if (ExplorerRunning()) return false;
                if (sw.ElapsedMilliseconds >= ExplorerQuietMs) return true;
                Thread.Sleep(ExplorerPollMs);
            }
        }

        // Сколько ждать шелл, которого попросили выйти (он закрывает окна и сохраняет состояние), и сколько — выхода
        // процесса, который завершаем. И сколько StartShell ждёт, не поднимет ли оболочку чужой explorer.exe
        const int PostedExitMs = 8000, KillWaitMs = 3000, OtherShellMs = 3000;

        // Шелл, которого StopShell попросил выйти. Держим его дескриптор, а не номер: пока дескриптор открыт, номер не
        // достанется другому процессу, и StartShell ждёт (а если надо — завершает) именно его. Только под shellGate
        static Process postedShell;

        // Процесс pid с открытым дескриптором; null — открыть не вышло
        static Process Hold(int pid)
        {
            Process p = null;
            try
            {
                p = Process.GetProcessById(pid);
                if (p.Handle != IntPtr.Zero) return p;
            }
            catch { }
            if (p != null) p.Dispose();
            return null;
        }

        // Вышел ли процесс. Не узнать (дескриптор закрыт, нет прав) — ждать его всё равно нечем: считаем вышедшим
        static bool Exited(Process p)
        {
            try { return p.HasExited; }
            catch { return true; }
        }

        // Под shellGate. Шелл, которого просили выйти, вышел — дескриптор больше не нужен
        static void DropPosted()
        {
            if (postedShell == null || !Exited(postedShell)) return;
            postedShell.Dispose();
            postedShell = null;
        }

        // Остановить Проводник. Шелл просим выйти сам — как «Выход из Проводника» в меню панели задач (Ctrl+Shift+правая
        // кнопка): так он выходит чисто, и Windows не поднимает его заново (она перезапускает только упавший шелл,
        // AutoRestartShell, который мы не трогаем). Окна папок в отдельных процессах и не вышедший шелл — завершаем.
        // Шелл всё равно поднялся сам — ещё одна попытка; не вышло — false, и дальше ничего не делается. Просьба выйти
        // и завершение — под замком и только пока процесс не завершается (Leaving): иначе они пришлись бы на Проводник,
        // который только что запустил выход процесса (ShellBack)
        static bool StopShell()
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                int pid = 0;
                lock (shellGate)
                {
                    if (Leaving) return false;
                    IntPtr tray = ExplorerWindow("Shell_TrayWnd");
                    if (tray != IntPtr.Zero)
                    {
                        pid = OwnerPid(tray);
                        if (postedShell != null) postedShell.Dispose();
                        postedShell = Hold(pid);
                        PostMessageW(tray, 0x5B4, IntPtr.Zero, IntPtr.Zero);   // WM_USER + 436: «Выход из Проводника»
                    }
                }
                // Ждём своим объектом процесса, а не postedShell: тот живёт под замком, и его может освободить StartShell
                if (pid != 0) try { using (var shell = Process.GetProcessById(pid)) shell.WaitForExit(PostedExitMs); } catch { }
                foreach (var p in ExplorerProcesses())
                {
                    try { lock (shellGate) if (!Leaving) p.Kill(); } catch { }
                    finally { p.Dispose(); }
                }
                WaitGone(KillWaitMs);
                lock (shellGate) DropPosted();
                // Упавший шелл Windows поднимает через пару секунд: смотрим, не вернулся ли он
                Thread.Sleep(2500);
                if (!ExplorerInSession()) return true;
            }
            return false;
        }

        // Что StartShell делает дальше — решение отдельно, чтобы его можно было проверить. posted — шелл, которого
        // StopShell попросил выйти, ещё жив, postedMs — сколько StartShell его уже ждёт; shell — оболочка на месте;
        // ownMs — сколько живёт запущенный нами explorer.exe (-1 — его нет или он вышел); force — запустить Проводник
        // просит сам человек (кнопка «Запустить Проводник»); other — в сеансе есть чужой explorer.exe, otherMs — сколько
        // ждём оболочку от него
        internal enum StartStep { WaitPosted, KillPosted, Up, WaitOwn, KillOwn, WaitOther, Run }

        internal static StartStep NextStart(bool posted, long postedMs, bool shell, long ownMs, bool force, bool other, long otherMs)
        {
            // Сначала — шелл, которого мы попросили выйти: пока он жив, его окна выглядят как оболочка, а выйдет он чисто
            // уже после того, как её засчитали, — и Windows его не поднимет. Ждём столько же, сколько StopShell, потом
            // завершаем: выйти его уже попросили
            if (posted) return postedMs < PostedExitMs ? StartStep.WaitPosted : StartStep.KillPosted;
            if (shell) return StartStep.Up;
            // Наш explorer.exe ещё поднимает оболочку — второй открыл бы окно папки, её ждут (StartAgain). Но человек сам
            // просит запустить Проводник, а наш живёт без оболочки дольше ShellGiveUpMs — он завис (например, на только что
            // записанных модах): завершаем его и запускаем новый, иначе выбраться можно было бы только диспетчером задач
            if (ownMs >= 0) return force && ownMs >= ShellGiveUpMs ? StartStep.KillOwn : StartStep.WaitOwn;
            // Чужой explorer.exe есть, а оболочки нет — она, может быть, как раз поднимается: ждём её несколько секунд
            if (other && otherMs < OtherShellMs) return StartStep.WaitOther;
            return StartStep.Run;
        }

        // Запустить Проводник от имени человека (обычный core.txt — не повышенный). Оболочка уже есть (Windows подняла
        // её сама) — не запускаем: второй explorer.exe открыл бы окно папки. Что ещё учесть — NextStart. Шелл, которого
        // попросили выйти, или наш зависший explorer.exe не завершились — исключение: попытка не засчитывается, флаг и
        // отметка остаются (StartAgain). Зовётся под shellGate (StartAgain)
        static void StartShell(bool force)
        {
            var sw = Stopwatch.StartNew();
            Stopwatch other = null;
            while (true)
            {
                bool posted = postedShell != null && !Exited(postedShell);
                if (!posted) DropPosted();
                bool shell = !posted && ShellAlive();
                long own = posted || shell ? -1 : OwnExplorerMs();
                bool others = !posted && !shell && own < 0 && ExplorerInSession();
                if (others && other == null) other = Stopwatch.StartNew();
                switch (NextStart(posted, sw.ElapsedMilliseconds, shell, own, force, others, other == null ? 0 : other.ElapsedMilliseconds))
                {
                    case StartStep.WaitPosted:
                        try { postedShell.WaitForExit((int)Math.Max(1, PostedExitMs - sw.ElapsedMilliseconds)); } catch { }
                        continue;
                    case StartStep.KillPosted:
                        Journal.Write("explorer.exe, которого попросили выйти, не вышел за " + PostedExitMs / 1000 + " с — завершаю его");
                        try { postedShell.Kill(); } catch { }
                        try { postedShell.WaitForExit(KillWaitMs); } catch { }
                        if (!Exited(postedShell)) throw new IOException("explorer.exe, которого попросили выйти, не завершился");
                        continue;
                    case StartStep.KillOwn:
                        Journal.Write("запущенный нами explorer.exe за " + own / 1000 + " с так и не поднял оболочку — завершаю его и запускаю новый");
                        KillOwn();
                        continue;
                    case StartStep.WaitOther:
                        Thread.Sleep(ShellPollMs);
                        continue;
                    case StartStep.Run:
                        RunExplorer();
                        return;
                    default:   // Up, WaitOwn
                        return;
                }
            }
        }

        static Process launched;       // explorer.exe, запущенный нами последним; его дескриптор держим, чтобы знать, жив ли он
        static Stopwatch launchedAt;   // …и с каких пор он живёт
        static readonly object launchGate = new object();

        static void RunExplorer()
        {
            Track(Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) { UseShellExecute = false }));
        }

        // Запомнить запущенный нами explorer.exe, освободив прежний дескриптор. null — забыть
        internal static void Track(Process p)
        {
            lock (launchGate)
            {
                if (launched != null) launched.Dispose();
                launched = p;
                launchedAt = Stopwatch.StartNew();
            }
        }

        // Держим ли дескриптор запущенного нами explorer.exe — для проверок
        internal static bool Tracking { get { lock (launchGate) return launched != null; } }

        // Оболочка подтверждена — дескриптор запущенного нами explorer.exe больше не нужен
        static void ForgetLaunched() { Track(null); }

        // Запущенный нами explorer.exe ещё работает. Вышел (упал или отдал окно уже работающей оболочке) — дескриптор
        // больше не нужен
        static bool OwnExplorerAlive()
        {
            lock (launchGate)
            {
                if (launched == null) return false;
                try { if (!launched.HasExited) return true; } catch { }
                launched.Dispose();
                launched = null;
                return false;
            }
        }

        // Сколько живёт запущенный нами explorer.exe, мс; -1 — его нет или он вышел
        static long OwnExplorerMs()
        {
            lock (launchGate) return OwnExplorerAlive() ? launchedAt.ElapsedMilliseconds : -1;
        }

        // Завершить запущенный нами explorer.exe, так и не поднявший оболочку, и дождаться его выхода. Не вышел —
        // исключение (StartShell)
        static void KillOwn()
        {
            lock (launchGate)
            {
                if (launched == null) return;
                try { launched.Kill(); } catch { }
                try { launched.WaitForExit(KillWaitMs); } catch { }
                if (!Exited(launched)) throw new IOException("зависший explorer.exe не завершился");
                launched.Dispose();
                launched = null;
            }
        }

        // ───────── «Проводник остановлен нами» ─────────
        // Пока Проводник остановлен ради модов, поднят флаг ShellStopped, а на диске лежит отметка (время, номер процесса
        // core.txt и помощника). Процесс завершается раньше, чем запустил Проводник (необработанная ошибка, выход), —
        // флаг видят обработчики выхода в Program.cs и запускают Проводник (ShellBack). Процесс оборвали так, что не
        // успело ничего (закрыли силой, пропало питание), — отметку увидит следующий запуск core.txt (RecoverShell).
        // Проводник вернули другим путём (диспетчер задач, Windows) — флаг и отметку убирает таймер окна (ShellCameBack).

        internal static volatile bool ShellStopped;
        internal static volatile bool Leaving;   // процесс завершается: остановка Проводника больше ничего не завершает
        static readonly object shellGate = new object();

        // Отметка — в %LOCALAPPDATA%: она про этот компьютер и не должна уезжать с профилем на другой
        public static string ShellMarker
        {
            get
            {
                string dir = State.DirOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "dev.txt", "core");
                return Path.Combine(dir, "explorer-stopped");
            }
        }

        // Флаг и отметка — до остановки Проводника, под замком. false — процесс уже завершается (Leaving): Проводник не
        // останавливаем вовсе
        internal static bool MarkStopped(int helper)
        {
            lock (shellGate)
            {
                if (Leaving) return false;
                ShellStopped = true;
                try
                {
                    string f = ShellMarker;
                    Directory.CreateDirectory(Path.GetDirectoryName(f));
                    int pid;
                    using (var me = Process.GetCurrentProcess()) pid = me.Id;
                    // Первое поле — местное время «s»: так отметку читает dock.txt (RestartRules.CoreHolds). Последнее — то же
                    // время в UTC: местное в час перевода часов назад неоднозначно, а по нему решается, какой explorer.exe свежий
                    DateTime now = DateTime.Now;
                    File.WriteAllText(f, now.ToString("s") + " core.txt " + pid + " helper " + helper
                        + " utc " + now.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture));
                }
                catch (Exception e) { Journal.Write("отметка «Проводник остановлен» не записалась: " + e.Message); }
                return true;
            }
        }

        // Запустить Проводник, если его остановили мы, и убедиться, что оболочка поднялась, — до двух попыток.
        // Поднялась — флаг опущен, отметка убрана; нет — оба остаются (false), и Проводник ещё попробуют вернуть кнопка
        // в разделе, выход процесса и следующий запуск. Второй explorer.exe — только если первый уже вышел: пока
        // запущенный нами жив, оболочку ждём дальше (всего до ShellGiveUpMs), иначе второй открыл бы окно папки. Под
        // замком: действие и выход процесса не должны запустить два explorer.exe. force — просит сам человек (кнопка
        // «Запустить Проводник»): наш explorer.exe, зависший без оболочки, тогда заменяется новым (NextStart)
        internal static bool StartAgain() { return StartAgain(false); }

        internal static bool StartAgain(bool force)
        {
            lock (shellGate)
            {
                if (!ShellStopped) return true;
                string why = null;
                var total = Stopwatch.StartNew();
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    try { StartExplorer(force); }
                    catch (Exception e) { why = e.Message; continue; }
                    if (WaitShell(ShellRiseMs, total))
                    {
                        ShellStopped = false;
                        try { File.Delete(ShellMarker); } catch { }
                        ForgetLaunched();
                        Journal.Write("Проводник запущен");
                        return true;
                    }
                    why = "оболочка не поднялась за " + total.ElapsedMilliseconds / 1000 + " с";
                    if (Launched()) { why += ", а запущенный explorer.exe ещё работает — второй не запускаю"; break; }
                }
                Journal.Write("Проводник не запустился: " + why);
                return false;
            }
        }

        static bool Launched()
        {
            try { return LaunchedAlive(); } catch { return false; }
        }

        // Оболочку ждём ms; дольше — пока запущенный нами explorer.exe жив (он, может быть, ещё поднимается), но не
        // дальше ShellGiveUpMs от начала StartAgain (total)
        static bool WaitShell(int ms, Stopwatch total)
        {
            var sw = Stopwatch.StartNew();
            while (true)
            {
                bool up = false;
                try { up = ShellUp(); } catch { }
                if (up) return true;
                if (sw.ElapsedMilliseconds >= ms && (total.ElapsedMilliseconds >= ShellGiveUpMs || !Launched())) return false;
                Thread.Sleep(ShellPollMs);
            }
        }

        // Проводник остановлен нами и ещё не вернулся. Вернули его другим путём (диспетчер задач, Windows) — уже не в
        // счёт, даже если флаг ещё не опущен (его опускает ShellCameBack). Оболочку спрашиваем, только когда флаг поднят
        internal static bool ShellStillDown()
        {
            if (!ShellStopped) return false;
            try { return !ShellUp(); } catch { return true; }
        }

        // Флаг поднят, а оболочка на месте — Проводник вернули другим путём: флаг опускаем, отметку убираем, в журнал.
        // Зовёт окно по таймеру, когда действие с модами не идёт. Замок занят (Проводник сейчас запускают) — в другой раз:
        // поток окна не ждёт. true — флаг опущен сейчас
        internal static bool ShellCameBack()
        {
            if (!ShellStopped || ShellStillDown()) return false;
            if (!Monitor.TryEnter(shellGate)) return false;
            try
            {
                if (!ShellStopped) return false;
                ShellStopped = false;
                try { File.Delete(ShellMarker); } catch { }
                ForgetLaunched();
            }
            finally { Monitor.Exit(shellGate); }
            Journal.Write("Проводник вернулся без core.txt (диспетчер задач или Windows) — отметка «Проводник остановлен» убрана");
            return true;
        }

        // Процесс завершается — запускаем Проводник, если его остановили мы. why — что случилось, для журнала. Помощнику
        // идущего действия — «отмена»; если ему уже сказали «пиши», ждём его не дольше waitMs (ExitHelperMs при обычном
        // выходе — обработчикам .NET даёт всего пару секунд; CrashHelperMs при падении), чтобы замена модов не пришлась
        // на живой explorer.exe
        internal static void ShellBack(string why, int waitMs)
        {
            // С этой минуты Проводник не останавливается, а помощнику не скажут «пиши» (GoAhead). Под тем же замком, что и
            // MarkStopped: иначе флаг мог бы подняться между нашим Leaving и взглядом на него, и Проводник остался бы
            // остановленным. Замок короткий — StartAgain ниже возьмёт его сам
            bool stopped;
            lock (shellGate)
            {
                Leaving = true;
                stopped = ShellStopped;
            }
            if (!stopped) return;
            Journal.Write(why + " — Проводник остановлен ради модов Windhawk, запускаю его");
            Helper h = current;
            if (h != null)
            {
                h.Stop();
                if (!h.Gone(waitMs)) Journal.Write("помощник ещё работает — запускаю Проводник, не дожидаясь его");
            }
            StartAgain();
        }

        // Что делать при запуске core.txt с отметкой. Помощник из отметки ещё работает — сначала ждём его (WaitHelper).
        // Оболочка на месте — отметка не нужна (Forget): Проводник вернули Windows (после входа), сам человек или наш
        // explorer.exe. В сеансе есть свежий explorer.exe (запущенный после отметки), а оболочки ещё нет (вход в Windows,
        // Проводник поднимается) — ждём её до ShellLoginMs (WaitShell), а второй explorer.exe не запускаем: не дождались —
        // сдаёмся (GiveUp), отметка остаётся, а кнопку «Запустить Проводник» даёт флаг (StayDown). Свежего explorer.exe
        // нет — запускаем свой (Start), так же бережно, как dock.txt (ExplorerRules.MayStartShell)
        public enum AfterMark { Nothing, WaitHelper, Forget, WaitShell, Start, GiveUp }

        public static AfterMark OnLaunch(bool marker, bool helper, bool shell, bool explorer, int waitedMs)
        {
            if (!marker) return AfterMark.Nothing;
            if (helper) return AfterMark.WaitHelper;
            if (shell) return AfterMark.Forget;
            if (explorer) return waitedMs < ShellLoginMs ? AfterMark.WaitShell : AfterMark.GiveUp;
            return AfterMark.Start;
        }

        // Номер помощника из отметки («… helper 1234»), 0 — нет
        internal static int MarkHelper(string mark)
        {
            var m = Regex.Match(mark ?? "", @"\bhelper (\d{1,9})\b");
            int pid;
            return m.Success && int.TryParse(m.Groups[1].Value, out pid) ? pid : 0;
        }

        // Процесс pid — помощник core.txt: тот же exe, но не мы
        static bool HelperRunning(int pid)
        {
            try
            {
                using (var me = Process.GetCurrentProcess())
                {
                    if (pid == me.Id) return false;
                    string path = ImagePath(pid);
                    if (path != null) return string.Equals(path, System.Reflection.Assembly.GetExecutingAssembly().Location, StringComparison.OrdinalIgnoreCase);
                    using (var p = Process.GetProcessById(pid)) return string.Equals(p.ProcessName, me.ProcessName, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { return false; }
        }

        // Время из отметки, в UTC. Понимает оба вида: UTC с явным «Z» («2026-12-15T07:00:00.0000000Z core.txt …») и
        // местное время без зоны («2026-12-15T10:00:00 core.txt …», формат «s») — его пишет MarkStopped, и так же отметку
        // читает dock.txt (RestartRules.CoreHolds). Не разобрать — DateTime.MinValue: тогда свежим считается любой
        // explorer.exe, как без этой проверки
        internal static DateTime MarkTime(string mark)
        {
            string s = (mark ?? "").Trim();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            DateTime t;
            // Есть поле «utc <время>» (MarkStopped пишет его последним) — оно точнее местного первого поля
            string[] parts = s.Split(new char[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 1; i + 1 < parts.Length; i++)
                if (parts[i] == "utc" && parts[i + 1].EndsWith("Z", StringComparison.Ordinal)
                    && DateTime.TryParseExact(parts[i + 1], new string[] { "o", "yyyy'-'MM'-'dd'T'HH':'mm':'ssK" }, inv, System.Globalization.DateTimeStyles.AdjustToUniversal, out t))
                    return t;
            int sp = s.IndexOf(' ');
            if (sp >= 0) s = s.Substring(0, sp);
            if (s.EndsWith("Z", StringComparison.Ordinal))
                return DateTime.TryParseExact(s, new string[] { "o", "yyyy'-'MM'-'dd'T'HH':'mm':'ssK" }, inv, System.Globalization.DateTimeStyles.AdjustToUniversal, out t) ? t : DateTime.MinValue;
            return DateTime.TryParseExact(s, "s", inv, System.Globalization.DateTimeStyles.AssumeLocal | System.Globalization.DateTimeStyles.AdjustToUniversal, out t) ? t : DateTime.MinValue;
        }

        // При запуске core.txt (обычном и в трее): прошлый запуск остановил Проводник и не вернул его. В фоне — окно
        // открывается сразу, но не закрывается, пока возврат идёт (Recovering): поток фоновый и умер бы вместе с процессом.
        // Новое действие с модами до конца не начинается (HelperBusy)
        public static void RecoverShell()
        {
            try
            {
                if (!File.Exists(ShellMarker)) return;
                lock (helperGate) recovering = true;
                new Thread(delegate() { RecoverShell(ShellAlive, ExplorerSince, HelperRunning, RunExplorer, Thread.Sleep); })
                    { IsBackground = true, Name = "recover-shell" }.Start();
            }
            catch (Exception e)
            {
                lock (helperGate) recovering = false;
                Journal.Write("Проводник после прошлого запуска не вернулся: " + e.Message);
            }
        }

        // explorerSince — есть ли explorer.exe, запущенный не раньше данного времени (ExplorerSince)
        internal static void RecoverShell(Func<bool> shellAlive, Func<DateTime, bool> explorerSince, Func<int, bool> helperAlive, Action start, Action<int> sleep)
        {
            string f = ShellMarker;
            try
            {
                if (!File.Exists(f)) return;
                string mark = "";
                try { mark = File.ReadAllText(f).Trim(); } catch { }
                // Оболочку ждём только от explorer.exe, запущенного после отметки: после входа в Windows это сам Проводник,
                // после нашего запуска — наш. Окна папок в отдельных процессах, пережившие остановку, старше отметки — их
                // за поднимающуюся оболочку не принимаем, иначе explorer.exe не запустил бы никто
                DateTime since = MarkTime(mark);
                int helper = MarkHelper(mark), helperWaited = 0, shellWaited = 0, starts = 0;
                int step = Math.Max(1, ShellPollMs);
                while (true)
                {
                    // Помощника ждём не дольше, чем он сам ждёт ответа, и с запасом на запись
                    bool busy = helper != 0 && helperWaited < ExplorerWaitMs + 30000 && helperAlive(helper);
                    var next = OnLaunch(true, busy, shellAlive(), explorerSince(since), shellWaited);
                    recoverHelper = next == AfterMark.WaitHelper;
                    if (next == AfterMark.WaitHelper || next == AfterMark.WaitShell)
                    {
                        sleep(step);
                        if (next == AfterMark.WaitHelper) helperWaited += step; else shellWaited += step;
                        continue;
                    }
                    if (next == AfterMark.Start && starts < 2)
                    {
                        // Свой explorer.exe — и снова по кругу: пока он жив, ждём оболочку (WaitShell), а второй
                        // запускаем, только если он вышел. Не запустился (исключение) — отметка остаётся
                        lock (shellGate)
                        {
                            if (ShellStopped) return;   // Проводник уже остановило действие этого запуска — отметка теперь его
                            start();
                        }
                        starts++;
                        shellWaited = 0;
                        Journal.Write("Проводник остался остановленным после прошлого запуска (" + mark + ") — explorer.exe запущен, жду оболочку");
                        continue;
                    }
                    if (next == AfterMark.Forget)
                    {
                        // Отметка уходит, только когда оболочка подтвердилась — как в StartAgain
                        lock (shellGate)
                        {
                            if (ShellStopped) return;
                            File.Delete(f);
                            ForgetLaunched();
                        }
                        Journal.Write(starts > 0 ? "Проводник после прошлого запуска (" + mark + ") вернулся, отметка убрана"
                            : "отметка «Проводник остановлен» от прошлого запуска (" + mark + ") убрана: оболочка на месте");
                        return;
                    }
                    // Оболочка так и не подтвердилась — отметка остаётся, а флаг поднимается (StayDown)
                    Journal.Write("Проводник после прошлого запуска (" + mark + ") не вернулся: "
                        + (next == AfterMark.GiveUp ? "explorer.exe работает, а оболочки за " + ShellLoginMs / 1000 + " с так и нет — второй не запускаю"
                            : "explorer.exe дважды вышел, не подняв оболочку")
                        + "; отметка остаётся, запустить его можно кнопкой в разделе «Оформление Windows»");
                    StayDown(f, shellAlive);
                    return;
                }
            }
            catch (Exception e)
            {
                Journal.Write("Проводник после прошлого запуска не вернулся: " + e.Message);
                StayDown(f, shellAlive);
            }
            finally
            {
                recoverHelper = false;
                lock (helperGate) recovering = false;
            }
        }

        // Возврат после прошлого запуска не удался: отметка на месте, а оболочки нет. Поднимаем флаг, как после действия,
        // кончившегося ShellDown: раздел покажет «Запустить Проводник», окно не спрячется и не закроется, выход процесса
        // попробует вернуть Проводник (ShellBack), а вернётся он другим путём — флаг опустит таймер окна (ShellCameBack)
        static void StayDown(string f, Func<bool> shellAlive)
        {
            try
            {
                lock (shellGate)
                {
                    if (Leaving || ShellStopped || !File.Exists(f)) return;
                    bool up = false;
                    try { up = shellAlive(); } catch { }
                    if (!up) ShellStopped = true;
                }
            }
            catch { }
        }

        // Итог действия коротко, для человека. ok — получилось
        public static string Said(int code, string action, out bool ok)
        {
            ok = code == Done || code == AlreadyDone;
            switch (code)
            {
                case Done: return action == "restore" ? "Готово — всё как было, Проводник перезапущен" : "Готово — Проводник перезапущен";
                case AlreadyDone: return action == "restore" ? "Готово — всё уже как было" : "Готово — всё уже на месте";
                case TooSlow: return "Помощник с правами администратора не ответил вовремя — Проводник не тронут, попробуйте ещё раз";
                case Cancelled: return "Вы отменили — ничего не изменилось";
                case NoDownload: return (FetchError ?? "Не удалось скачать моды") + " — ничего не изменилось";
                case ExplorerStuck: return "Проводник не остановился — ничего не изменилось";
                case ExplorerUp: return "Проводник запустился сам раньше времени — ничего не изменилось. Попробуйте ещё раз";
                case BadFile: return "Скачанные файлы не совпали с ожидаемыми — ничего не изменилось";
                case BadManifest: return "Список модов внутри core.txt повреждён — ничего не изменилось";
                case NoWindhawk: return "Windhawk не найден";
                case Portable: return PortableText;
                case OtherKey: return OtherKeyText;
                case OtherEngine: return EngineText(null);
                case NoMods: return "Windhawk установлен не до конца — ничего не изменилось";
                case NoBackup: return "Возвращать нечего: резерва «как было» нет";
                case BadBackup: return "Резерв «как было» повреждён — ничего не изменилось";
                case BadFolder: return "Папка резерва %ProgramData%\\dev.txt создана не администратором — ничего не изменилось";
                case NotStarted: return "Не удалось запросить разрешение администратора";
                case ShellDown: return "Проводник не запустился — запустите его кнопкой «Запустить Проводник»";
                case StillRunning: return "Прошлое действие с модами ещё не закончилось — попробуйте через минуту";
                default: return "Не получилось: Windows не дала записать моды";
            }
        }

        // ───────── Что сейчас ─────────
        // Только чтение реестра и файлов, без прав администратора. Вызывается в фоне.
        public static WindhawkState Read()
        {
            var st = new WindhawkState();
            string dir = InstallDir();
            if (dir == null) return st;
            st.Found = true;
            string ini = File.ReadAllText(Path.Combine(dir, "windhawk.ini"));
            int ok = Check(ini);
            if (ok != Done) { st.Problem = ok == Portable ? PortableText : OtherKeyText; return st; }
            string engine;
            if (CheckEngine(ini, out engine) != Done) { st.Problem = EngineText(engine); return st; }
            ModsRelease rel = null;
            try { rel = Manifest(); } catch { }
            st.Backup = File.Exists(BackupFile);
            if (st.Backup) try { st.Legacy = IsLegacy(File.ReadAllText(BackupFile, Encoding.UTF8)); } catch { }
            using (var root = Root(false))
            using (var mods = root != null ? root.OpenSubKey(ModsPath) : null)
            {
                foreach (var d in Ours)
                {
                    var om = new OurMod { Id = d[0], Name = d[1], Hint = d[2] };
                    ModRelease mr = rel != null ? rel.Of(d[0]) : null;
                    if (mr != null) om.Latest = mr.Version;
                    using (var k = mods != null ? mods.OpenSubKey(d[0]) : null)
                        if (k != null)
                        {
                            om.Installed = true;
                            om.Version = k.GetValue("Version") as string;
                            om.Disabled = !On(k);
                            if (d[0] == StyleId) om.ThemeOld = !Covers(SettingsOf(k) ?? new List<RegVal>(), Theme(d[3]));
                        }
                    om.Look = LookOf(om);
                    st.Ours.Add(om);
                }
                foreach (var o in Originals)
                    using (var k = mods != null ? mods.OpenSubKey(o[0]) : null)
                        if (k != null && On(k)) st.OriginalsOn.Add(o[1]);
                // Общие правила движка поверх правил модов — только чтение; нет ключа — не ошибка
                try
                {
                    using (var es = root != null ? root.OpenSubKey(@"Engine\Settings") : null)
                    {
                        ModRelease sr = rel != null ? rel.Of(StyleId) : null;
                        Shell(es != null ? es.GetValue("Include") as string : null, es != null ? es.GetValue("Exclude") as string : null, sr != null ? sr.Include : null, st);
                    }
                }
                catch { }
            }
            try { st.UiOpen = UiRunning(UiDir(dir, ini)); } catch { }
            return st;
        }

        static List<string> Items(string list)
        {
            var r = new List<string>();
            if (list != null) foreach (string s in list.Split('|')) { string t = s.Trim(); if (t != "") r.Add(t); }
            return r;
        }

        static bool Has(List<string> list, string name)
        {
            return list.Exists(delegate(string s) { return string.Equals(s, name, StringComparison.OrdinalIgnoreCase); });
        }

        // Глобальные Include/Exclude движка: ShellOnly — в Exclude есть «*» (Windhawk пускает моды только туда, куда
        // сказано в Include); Missing — процессы мода оформления (его Include), которых в глобальном Include нет
        public static void Shell(string include, string exclude, string styleInclude, WindhawkState st)
        {
            st.ShellOnly = Has(Items(exclude), "*");
            st.Missing = new List<string>();
            if (!st.ShellOnly) return;
            List<string> allowed = Items(include);
            if (Has(allowed, "*")) return;
            foreach (string p in Items(styleInclude)) if (!Has(allowed, p) && !Has(st.Missing, p)) st.Missing.Add(p);
        }

        // Версия have старее latest (неразборчивая — тоже старее)
        static bool Older(string have, string latest)
        {
            Version a, b;
            return latest != null && Version.TryParse(latest, out b) && (!Version.TryParse(have ?? "", out a) || a < b);
        }

        public static OurLook LookOf(OurMod m)
        {
            if (!m.Installed) return OurLook.Missing;
            if (m.Disabled) return OurLook.Disabled;
            if (Older(m.Version, m.Latest) || m.ThemeOld) return OurLook.Newer;
            return OurLook.Current;
        }

        public static string LookText(OurMod m)
        {
            switch (m.Look)
            {
                case OurLook.Missing: return "не установлен";
                case OurLook.Disabled: return "выключен";
                case OurLook.Newer: return Older(m.Version, m.Latest) ? "есть версия " + m.Latest : "есть новое оформление";
                default: return "версия " + m.Version;
            }
        }

        // ───────── Открыто ли окно Windhawk ─────────
        // Окно настроек Windhawk — отдельный процесс из его папки UI (VSCodium.exe). Кнопка «Сохранить» там
        // запишет то, что открыто в окне, поверх наших настроек.

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool QueryFullProcessImageNameW(IntPtr process, int flags, StringBuilder name, ref int size);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);

        static string ImagePath(int pid)
        {
            IntPtr h = OpenProcess(0x1000, false, pid);   // PROCESS_QUERY_LIMITED_INFORMATION: хватает и для повышенных процессов
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return QueryFullProcessImageNameW(h, 0, sb, ref size) ? sb.ToString(0, size) : null;
            }
            finally { CloseHandle(h); }
        }

        static bool UiRunning(string uiDir)
        {
            string prefix = uiDir.TrimEnd('\\') + "\\";
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == 0 || p.Id == 4) continue;
                    string path = ImagePath(p.Id);
                    if (path != null && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch { }
                finally { p.Dispose(); }
            }
            return false;
        }

        // ───────── Демо ─────────
        // CORE_DEMO_WINDHAWK: пусто — «оформление» старее релиза, «программы» свежие, резерв есть; fresh — ничего
        // не установлено, оригиналы включены; confirm — то же, и раздел спрашивает подтверждение; done — всё свежее;
        // off — «программы» выключены, один оригинал снова включён; legacy — остался резерв 0.10; ui — и окно Windhawk
        // открыто; none — Windhawk не найден; portable — переносной; engine2 — Windhawk 2; shellonly — Windhawk
        // ограничен процессами оболочки; shellonly-missing — и одного нужного процесса в его списке нет
        public static WindhawkState Demo(string kind)
        {
            var st = new WindhawkState { Found = kind != "none" };
            if (kind == "portable") st.Problem = PortableText;
            if (kind == "engine2") st.Problem = EngineText("2.0.0");
            if (!st.Usable) return st;
            ModsRelease rel = null;
            try { rel = Manifest(); } catch { }
            bool none = kind == "fresh" || kind == "confirm" || kind == "legacy";
            st.Backup = !none || kind == "legacy";
            st.Legacy = kind == "legacy";
            st.UiOpen = kind == "ui";
            foreach (var d in Ours)
            {
                var om = new OurMod { Id = d[0], Name = d[1], Hint = d[2], Installed = !none };
                ModRelease mr = rel != null ? rel.Of(d[0]) : null;
                om.Latest = mr != null ? mr.Version : "1.0.0";
                om.Version = om.Latest;
                if ((kind == "" || kind == "ui") && d[0] == StyleId) om.Version = "1.1.0";
                if (kind == "off" && d[0] == AppsId) om.Disabled = true;
                om.Look = LookOf(om);
                st.Ours.Add(om);
            }
            if (none) foreach (var o in Originals) if (o[0] != "windows-11-file-explorer-styler") st.OriginalsOn.Add(o[1]);
            if (kind == "off") st.OriginalsOn.Add(Originals[5][1]);
            if (kind == "shellonly" || kind == "shellonly-missing") st.ShellOnly = true;
            if (kind == "shellonly-missing") st.Missing.Add("StartMenuExperienceHost.exe");
            return st;
        }
    }
}
