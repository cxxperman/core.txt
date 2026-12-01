// core.txt. Windhawk.cs — оформление Windows в стиле dev.txt двумя нашими модами Windhawk: «dev.txt — оформление»
// (панель задач, «Пуск», уведомления, Проводник, громкость колесом) и «dev.txt — программы» (тёмные меню, размеры
// файлов). Они заменяют семь оригинальных модов, а те при установке выключаются: вместе с ними Проводник падает.
//
// Готовые dll и исходники лежат в релизе windhawk-mods-… репозитория core.txt. Что там должно быть — имена файлов,
// размеры и SHA-256 — знает только манифест, вшитый в Core.exe (windhawk\mods\release.json). Обычный core.txt качает
// файлы и сверяет их, останавливает Проводник, запускает себя с повышением (--windhawk install <папка> | restore),
// ждёт и снова запускает Проводник — что бы ни случилось. Повышенный запуск ещё раз сверяет каждый файл с вшитым
// манифестом, прочитав его один раз в память, и пишет только в HKLM\SOFTWARE\Windhawk\Engine\Mods\<известные моды>,
// в папки модов Windhawk и в резерв «как было». Проводник при этом остановлен: горячая замена мода-оформителя
// в живом explorer.exe может его уронить.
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
        // остановить Проводник (false — не остановился), запустить себя с повышением (аргументы → код выхода),
        // запустить Проводник. И «работает ли Проводник» — его спрашивает и повышенный запуск.
        internal static Func<string> Fetch = FetchFiles;
        internal static Func<bool> StopExplorer = StopShell;
        internal static Func<string, int> Elevate = RunElevated;
        internal static Action StartExplorer = StartShell;
        internal static Func<bool> ExplorerRunning = ExplorerInSession;

        // Коды выхода повышенного запуска
        public const int Done = 0, BadArgs = 1, NoWindhawk = 10, Portable = 11, OtherKey = 12, NoMods = 13, NoBackup = 14, BadBackup = 15,
            BadFolder = 16, OtherEngine = 17, BadFile = 18, ExplorerUp = 19, Failed = 20, BadManifest = 21;
        // И обычного core.txt
        public const int Cancelled = -1, NotStarted = -2, NoDownload = -3, ExplorerStuck = -4;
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

        static void WriteBackup(string json)
        {
            string tmp = BackupFile + ".new";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            if (File.Exists(BackupFile)) File.Replace(tmp, BackupFile, null);
            else File.Move(tmp, BackupFile);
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

        // Резерв — до первой записи и один раз: повторная установка и обновление его не трогают, иначе «как было»
        // стало бы нашими модами. Резерв 0.10 превращается в новый: настройки трёх оформителей из него (до темы dev.txt),
        // остальное — как сейчас в реестре.
        static int EnsureBackup(RegistryKey mods)
        {
            Dictionary<string, ModBackup> legacy = null;
            if (File.Exists(BackupFile))
            {
                if (!TrustedFile(BackupFile)) return BadBackup;
                try
                {
                    string text = File.ReadAllText(BackupFile, Encoding.UTF8);
                    if (!IsLegacy(text)) { ParseBackup(text); return Done; }
                    legacy = ParseLegacy(text);
                }
                catch { return BadBackup; }
            }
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
            return Done;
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

        // Поставить или обновить наши моды из файлов в dir. Каждый файл сверяется с вшитым манифестом; хоть один не тот —
        // отказ без единой записи. Всё уже как надо — тоже ни одной записи, и резерва не появится.
        public static int Install(string dir)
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
            if (ExplorerRunning()) return ExplorerUp;
            using (var root = Root(true))
            using (var mods = root != null ? root.CreateSubKey(ModsPath) : null)
            {
                if (mods == null) return NoMods;
                if (!Sync(mods, appData, rel, bytes, true)) return Done;
                if (!SecureData()) return BadFolder;
                ok = EnsureBackup(mods);
                if (ok != Done) return ok;
                Sync(mods, appData, rel, bytes, false);
            }
            return Done;
        }

        // Вернуть как было. Сначала наши: ключ, которого до нас не было, удаляется вместе с исходником и dll; бывший до нас —
        // только выключается (включённым рядом с оригиналами ему нельзя). Потом оригиналам — их настройки (с новым временем,
        // если они менялись) и включённость, байт в байт. Резерв 0.10 возвращает настройки трёх оформителей, как в 0.10.
        public static int Restore()
        {
            string appData;
            int ok = Usable(out appData);
            if (ok != Done) return ok;
            if (!File.Exists(BackupFile)) return NoBackup;
            if (ExplorerRunning()) return ExplorerUp;
            if (!SecureData() || !TrustedFile(BackupFile)) return BadBackup;
            Backup b = null;
            Dictionary<string, ModBackup> legacy = null;
            try
            {
                string text = File.ReadAllText(BackupFile, Encoding.UTF8);
                if (IsLegacy(text)) legacy = ParseLegacy(text); else b = ParseBackup(text);
            }
            catch { return BadBackup; }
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
        // --windhawk install <папка с файлами> | --windhawk restore — и ничего больше.
        public static int Elevated(string[] args)
        {
            try
            {
                if (args.Length == 2 && args[0] == "--windhawk" && args[1] == "restore") return Restore();
                if (args.Length == 3 && args[0] == "--windhawk" && args[1] == "install") return Install(args[2]);
                return BadArgs;
            }
            catch { return Failed; }
        }

        // ───────── Обычный core.txt ─────────

        internal static string FetchError;   // чем кончилось скачивание, для человека

        // Установить (install) или вернуть как было (restore). Файлы скачиваются и проверяются до того, как тронут
        // Проводник; затем он останавливается, повышенный запуск делает своё, и Проводник запускается снова — даже если
        // помощник упал, его отменили или он не запустился. stage — что сейчас происходит, для раздела.
        public static int Run(string action, Action<string> stage)
        {
            if (action != "install" && action != "restore") return BadArgs;
            if (stage == null) stage = delegate { };
            string args = "--windhawk restore";
            if (action == "install")
            {
                stage("Скачиваю моды…");
                FetchError = null;
                string dir;
                try { dir = Fetch(); }
                catch (Exception e) { FetchError = e.Message; return NoDownload; }
                if (string.IsNullOrEmpty(dir) || dir.IndexOf('"') >= 0) return NoDownload;
                args = "--windhawk install \"" + dir.TrimEnd('\\') + "\"";
            }
            int code;
            try
            {
                stage("Останавливаю Проводник…");
                if (!StopExplorer()) return ExplorerStuck;
                stage("Жду разрешения Windows…");
                code = Elevate(args);
            }
            catch { code = Failed; }
            finally
            {
                stage("Запускаю Проводник…");
                try { StartExplorer(); } catch { }
            }
            return code;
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

        // Запустить себя с повышением на одно действие и дождаться итога. Запрос UAC — один на действие.
        static int RunElevated(string args)
        {
            var psi = new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, args)
            {
                Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden
            };
            try
            {
                using (var p = Process.Start(psi))
                {
                    if (p == null) return NotStarted;
                    if (!p.WaitForExit(300000)) return Failed;
                    return p.ExitCode;
                }
            }
            catch (Win32Exception e) { return e.NativeErrorCode == 1223 ? Cancelled : NotStarted; }
            catch { return NotStarted; }
        }

        // ───────── Проводник ─────────

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr FindWindowW(string cls, string title);
        [DllImport("user32.dll")]
        static extern bool PostMessageW(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")]
        static extern int GetWindowThreadProcessId(IntPtr hwnd, out int pid);

        // explorer.exe в нашем сеансе: шелл и окна папок в отдельных процессах. Чужие сеансы не трогаем.
        static List<Process> ExplorerProcesses()
        {
            int me;
            using (var self = Process.GetCurrentProcess()) me = self.SessionId;
            var list = new List<Process>();
            foreach (var p in Process.GetProcessesByName("explorer"))
            {
                bool mine = false;
                try { mine = p.SessionId == me; } catch { }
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

        // Остановить Проводник. Шелл просим выйти сам — как «Выход из Проводника» в меню панели задач (Ctrl+Shift+правая
        // кнопка): так он выходит чисто, и Windows не поднимает его заново (она перезапускает только упавший шелл,
        // AutoRestartShell, который мы не трогаем). Окна папок в отдельных процессах и не вышедший шелл — завершаем.
        // Шелл всё равно поднялся сам — ещё одна попытка; не вышло — false, и дальше ничего не делается.
        static bool StopShell()
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                IntPtr tray = FindWindowW("Shell_TrayWnd", null);
                if (tray != IntPtr.Zero)
                {
                    int pid;
                    GetWindowThreadProcessId(tray, out pid);
                    PostMessageW(tray, 0x5B4, IntPtr.Zero, IntPtr.Zero);   // WM_USER + 436: «Выход из Проводника»
                    try { using (var shell = Process.GetProcessById(pid)) shell.WaitForExit(8000); } catch { }
                }
                foreach (var p in ExplorerProcesses())
                {
                    try { p.Kill(); } catch { }
                    finally { p.Dispose(); }
                }
                WaitGone(3000);
                // Упавший шелл Windows поднимает через пару секунд: смотрим, не вернулся ли он
                Thread.Sleep(2500);
                if (!ExplorerInSession()) return true;
            }
            return false;
        }

        // Запустить Проводник от имени человека (обычный core.txt — не повышенный). Шелл уже есть (Windows подняла его
        // сама) — не запускаем: второй explorer.exe открыл бы окно папки.
        static void StartShell()
        {
            if (ExplorerInSession()) return;
            using (Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) { UseShellExecute = false })) { }
        }

        // Итог действия коротко, для человека. ok — получилось
        public static string Said(int code, string action, out bool ok)
        {
            ok = code == Done;
            switch (code)
            {
                case Done: return action == "restore" ? "Готово — всё как было, Проводник перезапущен" : "Готово — Проводник перезапущен";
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
