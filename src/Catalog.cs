// core.txt. Catalog.cs — список приложений и то, что лаунчер помнит между запусками.
// Каталог — файл catalog.json: он лежит внутри exe, а свежий забирается из репозитория лаунчера. Новое приложение
// добавляется одной записью в этом файле; пересобирать лаунчер для этого не нужно.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Media;

namespace DevTxt.Core
{
    class AppEntry
    {
        public string Id, Name, Tagline, Kind, Repo, Asset, Exe, Process, Silent, Installed, Marker, Via, Hint;
        public Color Color;
        public bool Recommended;   // отмечено на первом запуске по умолчанию
        public bool Soon;         // ещё не выпущено: пока его нет на компьютере, вместо кнопки — «В разработке»
        public string[] Sprite;   // пиксельный значок: строки из «.» (пусто), «#» (тело) и «E» (глаз)
        public bool IsIntegration { get { return Kind == "integration"; } }
        // «Набор»: архив из релиза, который раскладывается по папкам другой программы (тема и плагин для Steam)
        public bool IsBundle { get { return Kind == "bundle"; } }
        public string Connect;          // для подключения: команда хаба приложению Via, которая его выполняет
        // Для подключения: что core.txt подключает сам, без другого приложения. Знакомо только «discord» (DiscordInstall);
        // незнакомое значение не берётся — запись остаётся обычным подключением
        public string Connector;
        public bool IsConnector { get { return IsIntegration && Connector != null; } }
        public string Requires, RequiresHint;   // для набора: папка, без которой ставить некуда, и что сказать, если её нет
        public List<BundleTarget> Targets = new List<BundleTarget>();
        public bool HasExe { get { return Kind == "portable" || Kind == "installer"; } }
        public string Data;   // папка с настройками приложения — её можно стереть вместе с ним, если человек попросит
        public bool Removable { get { return HasExe || IsBundle; } }
    }

    // Часть набора: что из архива (папка «from/») куда положить. Мест может быть несколько — берётся первое,
    // у которого уже есть родительская папка: разные версии программы держат темы в разных местах.
    class BundleTarget
    {
        public string From;
        public List<string> To = new List<string>();
    }

    static class Json
    {
        public static Dictionary<string, object> Parse(string text)
        {
            return new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }.DeserializeObject(text) as Dictionary<string, object>;
        }
        public static object ParseAny(string text) { return new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }.DeserializeObject(text); }
        public static string Write(object o) { return new JavaScriptSerializer().Serialize(o); }
        public static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) ? v as string : null;
        }
        public static Dictionary<string, object> Obj(Dictionary<string, object> d, string key)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) ? v as Dictionary<string, object> : null;
        }
        public static IEnumerable List(Dictionary<string, object> d, string key)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) && v is IEnumerable && !(v is string) ? (IEnumerable)v : new object[0];
        }
    }

    static class Catalog
    {
        // Откуда приложения можно ставить. Каталог из сети не может привести лаунчер в чужой репозиторий.
        public const string Owner = "cxxperman";
        public const string RemoteUrl = "https://raw.githubusercontent.com/cxxperman/core.txt/main/catalog.json";

        public static List<AppEntry> Apps = new List<AppEntry>();

        static readonly Regex SafeId = new Regex("^[a-z][a-z0-9-]{0,31}$");
        static readonly Regex SafeRepo = new Regex("^" + Owner + "/[A-Za-z0-9._-]{1,100}$");
        static readonly Regex SafeFile = new Regex(@"^[A-Za-z0-9._*-]{1,100}$");
        static readonly Regex SafeFolder = new Regex(@"^[A-Za-z0-9._-]{1,40}/$");
        // Папка с настройками — только внутри профиля пользователя, без «.» и «..» в пути
        static readonly Regex SafeData = new Regex(@"^%(APPDATA|LOCALAPPDATA)%(\\(?!\.{1,2}(\\|$))[A-Za-z0-9._-]{1,40}){1,3}$");
        static readonly Regex SafeCommand = new Regex(@"^[a-z][a-z0-9.]{0,40}$");
        // Набор можно класть только внутрь папки Steam: каталог из сети не должен уметь писать куда попало
        static readonly Regex SafeTarget = new Regex(@"^\{steam\}(\\(?!\.{1,2}(\\|$))[A-Za-z0-9._-]{1,40}){1,6}$");   // без «.» и «..» в пути

        public static void Load()
        {
            // Сохранённый с прошлого раза каталог из сети новее встроенного
            List<AppEntry> list = null;
            try { if (File.Exists(State.CatalogFile)) list = Read(File.ReadAllText(State.CatalogFile, Encoding.UTF8)); } catch { }
            if (list == null || list.Count == 0) list = Read(Embedded());
            Apps = list;
        }

        // Вызывается в фоне. true — каталог изменился, окно надо перестроить.
        public static bool Refresh()
        {
            try
            {
                string text = Releases.GetText(RemoteUrl);
                var list = Read(text);
                if (list.Count == 0) return false;
                string old = File.Exists(State.CatalogFile) ? File.ReadAllText(State.CatalogFile, Encoding.UTF8) : Embedded();
                if (old == text) return false;
                Directory.CreateDirectory(State.Dir);
                Files.WriteAtomic(State.CatalogFile, text, Encoding.UTF8, false);   // резерв не нужен: есть встроенный каталог
                Apps = list;
                return true;
            }
            catch { return false; }
        }

        internal static string Embedded()
        {
            using (var s = typeof(Catalog).Assembly.GetManifestResourceStream("Core.catalog.json"))
            using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
        }

        static string[] ReadSprite(Dictionary<string, object> d)
        {
            var rows = new List<string>();
            foreach (object o in Json.List(d, "sprite"))
            {
                string row = o as string;
                if (row == null || row.Length == 0 || row.Length > 24 || !Regex.IsMatch(row, "^[.#E]+$")) return null;
                if (rows.Count > 0 && row.Length != rows[0].Length) return null;
                rows.Add(row);
            }
            return rows.Count > 0 && rows.Count <= 24 ? rows.ToArray() : null;
        }

        // Записи, в которых что-то не так, пропускаются: одна плохая запись не ломает остальные
        public static List<AppEntry> Read(string text)
        {
            var list = new List<AppEntry>();
            foreach (object o in Json.List(Json.Parse(text), "apps"))
            {
                var d = o as Dictionary<string, object>;
                if (d == null) continue;
                var a = new AppEntry
                {
                    Id = Json.Str(d, "id"), Name = Json.Str(d, "name"), Tagline = Json.Str(d, "tagline") ?? "", Kind = Json.Str(d, "kind"),
                    Repo = Json.Str(d, "repo"), Asset = Json.Str(d, "asset"), Exe = Json.Str(d, "exe"), Process = Json.Str(d, "process"),
                    Silent = Json.Str(d, "silent") ?? "", Installed = Json.Str(d, "installed"), Marker = Json.Str(d, "marker"),
                    Via = Json.Str(d, "via"), Hint = Json.Str(d, "hint") ?? "",
                    Color = Tokens.Palette.Accent
                };
                if (a.Id == null || !SafeId.IsMatch(a.Id) || string.IsNullOrEmpty(a.Name)) continue;
                if (list.Exists(delegate(AppEntry x) { return x.Id == a.Id; })) continue;
                try { a.Color = (Color)ColorConverter.ConvertFromString(Json.Str(d, "color")); } catch { }
                a.Sprite = ReadSprite(d);
                object soon;
                a.Soon = d.TryGetValue("soon", out soon) && soon is bool && (bool)soon;
                object rec;
                a.Recommended = d.TryGetValue("recommended", out rec) && rec is bool && (bool)rec;
                a.Data = Json.Str(d, "data");
                if (a.Data != null && !SafeData.IsMatch(a.Data)) a.Data = null;
                a.Connect = Json.Str(d, "connect");
                if (a.Connect != null && !SafeCommand.IsMatch(a.Connect)) a.Connect = null;
                a.Requires = Json.Str(d, "requires");
                a.RequiresHint = Json.Str(d, "requiresHint");
                a.Connector = Json.Str(d, "connector");
                if (a.Connector != "discord") a.Connector = null;
                if (a.Kind == "integration")
                {
                    // Подключение core.txt делает само — через другое приложение (via) ему идти не нужно
                    if (string.IsNullOrEmpty(a.Marker)) continue;
                }
                else if (a.Kind == "bundle")
                {
                    if (a.Repo == null || !SafeRepo.IsMatch(a.Repo) || a.Asset == null || !SafeFile.IsMatch(a.Asset) || a.Asset.Contains("*") || !a.Asset.EndsWith(".zip")) continue;
                    if (string.IsNullOrEmpty(a.Marker) || !SafeTarget.IsMatch(a.Marker)) continue;   // рядом с отметкой пишется файл версии
                    if (a.Requires != null && !SafeTarget.IsMatch(a.Requires)) continue;
                    bool ok = true;
                    foreach (object to in Json.List(d, "targets"))
                    {
                        var td = to as Dictionary<string, object>;
                        var target = new BundleTarget { From = Json.Str(td, "from") };
                        string one = Json.Str(td, "to");
                        if (one != null) target.To.Add(one);
                        else foreach (object p in Json.List(td, "to")) if (p is string) target.To.Add((string)p);
                        if (target.From == null || !SafeFolder.IsMatch(target.From) || target.To.Count == 0 || !target.To.TrueForAll(delegate(string p) { return SafeTarget.IsMatch(p); })) { ok = false; break; }
                        a.Targets.Add(target);
                    }
                    if (!ok || a.Targets.Count == 0) continue;
                }
                else if (a.Kind == "portable" || a.Kind == "installer")
                {
                    if (a.Repo == null || !SafeRepo.IsMatch(a.Repo) || a.Asset == null || !SafeFile.IsMatch(a.Asset)) continue;
                    if (a.Kind == "portable" && (a.Exe == null || !SafeFile.IsMatch(a.Exe) || a.Exe.Contains("*"))) continue;
                    if (a.Kind == "installer" && string.IsNullOrEmpty(a.Installed)) continue;
                }
                else continue;   // вид, которого эта версия лаунчера не знает
                list.Add(a);
            }
            return list;
        }
    }

    // Что лаунчер помнит: где лежат приложения и какие версии он видел в прошлый раз
    static class State
    {
        static readonly string HomeDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "dev.txt", "core");
        // Для --selftest: всё, что State читает и пишет, — во временной папке, а не в настоящих настройках core.txt
        public static string DirOverride;
        // Для --demo: ничего не записывается
        public static bool Frozen;
        public static string Dir { get { return DirOverride ?? HomeDir; } }
        public static string CatalogFile { get { return Path.Combine(Dir, "catalog.json"); } }
        internal static string FilePath { get { return Path.Combine(Dir, "state.json"); } }
        // Прежняя версия state.json — её оставляет каждое сохранение (Files.WriteAtomic), и испорченный файл, который
        // Load отложил в сторону: первое же сохранение его не затрёт, и из него ещё можно что-то достать руками. На Load
        // state.broken.json не влияет — он только для разбора
        internal static string BakPath { get { return FilePath + ".bak"; } }
        internal static string BrokenPath { get { return Path.Combine(Dir, "state.broken.json"); } }
        // Отметка «идёт восстановление»: Load откладывает испорченный state.json, а целого ещё не записали. Живёт до
        // первой удачной записи — так обрыв в этом промежутке не делает core.txt только что установленным, а удалённый
        // потом руками state.json по-прежнему его сбрасывает
        internal static string RestoringPath { get { return Path.Combine(Dir, RestoringName); } }
        // state.json, который при запуске не дали прочитать (настройки взяли из .bak): первая удачная запись сначала
        // кладёт его сюда — он, может быть, новее резерва, и иначе пропал бы без следа. Одна копия: следующий такой
        // случай её заменяет. На Load не влияет — она для разбора руками
        internal static string UnreadPath { get { return Path.Combine(Dir, UnreadName); } }
        const string RestoringName = "state.restoring", UnreadName = "state.unread.json";

        // state.json не прочитался, и настройки взяты из state.json.bak: окно скажет об этом один раз и сбросит флаг
        public static bool Restored;
        // На диске state.json, который нельзя класть в резерв: испорченный (отложить его не дали) или так и не прочитанный
        // (что в нём — неизвестно). Следующее сохранение пишет без .bak — иначе он затёр бы собой целый резерв;
        // после удачной записи флаг снимается. Как и unread, — под writeGate: его читает фоновый писатель
        static bool noBak;
        // state.json при запуске не дали прочитать — перед записью поверх него он уходит в state.unread.json
        static bool unread;
        // Настройки взять неоткуда, а файл с ними, может быть, цел (state.json или резерв держит другая программа): до
        // перезапуска ничего не пишем — иначе настройки по умолчанию затёрли бы его, и следующий запуск снова стал бы первым
        static volatile bool held;
        public static bool Held { get { return held; } }
        internal const string HeldText = "файл настроек занят другой программой — перезапустите core.txt";
        // Занятый state.json читается ещё раз через паузу: всего около двух секунд. Проверки ставят паузу 0
        internal static int ReadTries = 10, ReadPauseMs = 200;
        // Сохранить не вышло (диск полон, нет прав) — окно говорит об этом в нижней строке. Зовётся в потоке, где шла
        // запись (обычно фоновый писатель), под writeGate — так Flush возвращается, когда о его записи уже сказали.
        // Поэтому ждать поток окна здесь нельзя (только BeginInvoke): окно может как раз ждать в Flush
        public static Action<Exception> SaveFailed;

        // Запись — в фоне: Save собирает снимок (JSON) в своём потоке под snapGate, а на диск его пишет один фоновый
        // писатель под writeGate — окно не ждёт сброса на диск (Flush(true) на медленном диске — сотни миллисекунд, а
        // раздел меняют щелчком). Записи ждёт не больше одного снимка: пока пишется один, новые заменяют ждущий, и частые
        // сохранения сливаются в одну запись последнего. Снимок забирают из pending только под writeGate, поэтому старый
        // никогда не пишется после нового. Порядок замков — writeGate, потом snapGate, не наоборот
        static readonly object snapGate = new object(), writeGate = new object();
        sealed class Snapshot { public string Dir, Json; }   // папка — та, что была при сохранении: проверки меняют её
        static Snapshot pending;
        static System.Threading.Thread writer;
        static readonly System.Threading.AutoResetEvent wake = new System.Threading.AutoResetEvent(false);
        static string lastFailure;   // о какой ошибке сохранения уже написали в журнал: одна и та же — один раз
        static int written;          // сколько раз state.json записан — для проверок
        internal static int Written { get { return written; } }
        // Для проверок: держат его, чтобы фоновый писатель ничего не записал, — как медленный диск
        internal static object WriteGate { get { return writeGate; } }

        public static Dictionary<string, string> Paths = new Dictionary<string, string>();
        public static Dictionary<string, Release> Latest = new Dictionary<string, Release>();
        public static DateTime Checked = DateTime.MinValue;

        // Настройки самого core.txt и общий вид экосистемы
        public static string Accent;              // "#RRGGBB" или null — у каждого приложения свой цвет
        public static bool ReducedMotion;
        public static bool Tray = true;           // оставаться в трее после закрытия окна
        public static bool AutoCheck = true;      // проверять обновления при запуске
        public static bool Onboarded;             // первый запуск пройден
        public static bool GatherPending;         // после установки core.txt перенести приложения в общий дом
        public static bool TrayHint;              // про то, что core.txt остаётся в трее, уже сказали
        public static bool FamilyTray = true;     // один значок в трее для всех приложений dev.txt — у core.txt
        public static bool Focus;                 // «Не беспокоить» для всех приложений
        public static long FocusUntil;            // когда «Не беспокоить» выключится само: мс с 1970 года (UTC); 0 — пока не выключат
        public static string Section;             // раздел, открытый в прошлый раз
        public static double WinX = double.NaN, WinY = double.NaN, WinW, WinH;   // где и какого размера было окно
        public static bool WinMax;
        public static readonly HashSet<string> Scenarios = new HashSet<string>();   // включённые сценарии
        public static List<string> Pending = new List<string>();                    // что поставить после первого запуска

        static bool Flag(Dictionary<string, object> d, string key, bool fallback)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) && v is bool ? (bool)v : fallback;
        }

        static double Number(Dictionary<string, object> d, string key, double fallback)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null || v is string || v is bool) return fallback;
            try { double n = Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); return double.IsNaN(n) || double.IsInfinity(n) ? fallback : n; } catch { return fallback; }
        }

        // Окно возвращается туда, где было, но целиком на экран: не больше рабочей области и не за её краем.
        // (sx, sy, sw, sh) — рабочая область экрана. Размер меньше наименьшего не берётся.
        public static void Fit(ref double x, ref double y, ref double w, ref double h, double sx, double sy, double sw, double sh, double minW, double minH)
        {
            w = Math.Min(Math.Max(w, minW), Math.Max(sw, 1));
            h = Math.Min(Math.Max(h, minH), Math.Max(sh, 1));
            x = Math.Max(sx, Math.Min(x, sx + sw - w));
            y = Math.Max(sy, Math.Min(y, sy + sh - h));
        }

        // Испорченный state.json (запись оборвалась, пропало питание) не делает core.txt только что установленным:
        // настройки берутся из state.json.bak, а сам файл откладывается в state.broken.json. Резерва нет или он тоже
        // испорчен — настройки по умолчанию, как при первом запуске, но испорченный файл всё равно откладывается.
        // Файл не дали прочитать (держит другая программа) — это не порча: он не трогается, настройки — из резерва.
        // Резерв, нужный вместо файла, не дали прочитать — тоже не «резерва нет»: до перезапуска ничего не трогаем и не пишем.
        // state.json нет, а рядом следы обрыва (отметка state.restoring или state.json.tmp) — из целого state.json.tmp,
        // если он не старше резерва, иначе из резерва; удалённый руками state.json следов не оставляет, и core.txt
        // открывается как в первый раз — так его и сбрасывают (state.broken.json от давней порчи этому не мешает)
        public static void Load()
        {
            // Всё сохранённое до этого — сначала на диск, и пока файлы читаются, фоновый писатель ничего не пишет
            lock (writeGate)
            {
                WritePending();
                LoadNow();
            }
        }

        static void LoadNow()
        {
            noBak = false; unread = false; held = false;
            string file = FilePath, tmp = file + ".tmp";
            Got got, gotBak;
            var d = Read(file, out got);
            if (got == Got.Broken)
            {
                // Резерв — до того, как трогать файл: его не дали прочитать — ничего не откладываем, при перезапуске эта
                // же ветка повторится и возьмёт его. Настройки по умолчанию затёрли бы резерв со второй же записи
                d = Read(BakPath, out gotBak);
                if (gotBak == Got.Unread)
                {
                    Hold();
                    Journal.Write("state.json не прочитался, а state.json.bak не дали прочитать (его держит другая программа) — "
                        + "файлы не тронуты, настройки по умолчанию и до перезапуска не сохраняются");
                }
                else
                {
                    // Отметка — до того, как файл уйдёт в сторону: оборвись core.txt между ними, следующий запуск всё равно
                    // возьмёт настройки из резерва. Не записалась — восстановление всё равно идёт, только без этой страховки
                    try { Directory.CreateDirectory(Dir); File.WriteAllText(RestoringPath, ""); } catch { }
                    string aside = PutAside(file);
                    noBak = File.Exists(file);   // остался на месте — в резерв его не класть
                    Restored = d != null;
                    Journal.Write("state.json не прочитался, " + aside + " — "
                        + (Restored ? "настройки взяты из state.json.bak" : "резервной копии нет или она испорчена, настройки по умолчанию"));
                }
            }
            else if (got == Got.Unread)
            {
                d = Read(BakPath, out gotBak);
                Restored = d != null;
                // Из резерва — тогда файл, которого никто не видел, при сохранении не заменит собой проверенный резерв, а
                // сам уйдёт в state.unread.json. Резерва нет (или и его не дали прочитать) — не пишем до перезапуска, а
                // окно открывается как обычно, не первым запуском: файл есть, значит, core.txt здесь уже был
                if (Restored) { noBak = true; unread = true; }
                else Hold();
                Journal.Write("state.json не дали прочитать (его держит другая программа), файл не тронут — "
                    + (Restored ? "настройки взяты из state.json.bak"
                        : (gotBak == Got.Unread ? "резервную копию тоже не дали прочитать" : gotBak == Got.Broken ? "резервная копия испорчена" : "резервной копии нет")
                            + ", настройки по умолчанию и до перезапуска не сохраняются"));
            }
            else if (got == Got.None && (File.Exists(RestoringPath) || File.Exists(tmp)))
            {
                // Целый state.json.tmp не старше резерва — это последняя запись: её сбросили на диск до замены, а оборвалась
                // сама замена (прежний state.json уже стал резервом). Старше резерва — остался от запасного пути записи
                // (удалить его не дали), и последнее тогда в резерве
                Got gotTmp;
                var t = Read(tmp, out gotTmp);
                if (t != null && (!File.Exists(BakPath) || File.GetLastWriteTimeUtc(tmp) >= File.GetLastWriteTimeUtc(BakPath)))
                {
                    d = t;
                    Restored = true;
                    Journal.Write("state.json нет, рядом целый state.json.tmp — оборвалась замена, настройки взяты из state.json.tmp");
                }
                else if (File.Exists(BakPath))
                {
                    d = Read(BakPath, out gotBak);
                    Restored = d != null;
                    if (gotBak == Got.Unread) Hold();
                    Journal.Write("state.json нет, рядом следы оборванной записи — "
                        + (Restored ? "настройки взяты из state.json.bak"
                            : gotBak == Got.Unread ? "state.json.bak не дали прочитать (его держит другая программа), настройки по умолчанию и до перезапуска не сохраняются"
                            : "резервная копия испорчена, настройки по умолчанию"));
                }
            }
            if (d == null) return;
            try
            {
                var paths = Json.Obj(d, "paths");
                if (paths != null) foreach (var p in paths) if (p.Value is string) Paths[p.Key] = (string)p.Value;
                var latest = Json.Obj(d, "latest");
                if (latest != null)
                    foreach (var p in latest)
                    {
                        var r = Release.From(p.Value as Dictionary<string, object>);
                        if (r != null) Latest[p.Key] = r;
                    }
                long ticks;
                if (long.TryParse(Json.Str(d, "checked") ?? "", out ticks)) Checked = new DateTime(ticks, DateTimeKind.Utc);
                var set = Json.Obj(d, "settings");
                string accent = Json.Str(set, "accent");
                Accent = accent != null && System.Text.RegularExpressions.Regex.IsMatch(accent, "^#[0-9a-fA-F]{6}$") ? accent : null;
                ReducedMotion = Flag(set, "reducedMotion", false);
                Tray = Flag(set, "tray", true);
                AutoCheck = Flag(set, "autoCheck", true);
                Onboarded = Flag(set, "onboarded", false);
                GatherPending = Flag(set, "gather", false);
                TrayHint = Flag(set, "trayHint", false);
                FamilyTray = Flag(set, "familyTray", true);
                // «Не беспокоить» на время: окончание — не дальше недели вперёд. Испорченное или поправленное руками время
                // не роняет окно и меню, а выключает режим: молчать неизвестно сколько хуже, чем показать уведомление
                Focus = Flag(set, "focus", false);
                double until = Number(set, "focusUntil", 0);
                FocusUntil = 0;
                if (Focus && until > 0)
                {
                    if (CoreFamily.UntilOk(until, FamilyState.Now())) FocusUntil = (long)until;
                    else Focus = false;
                }
                string section = Json.Str(set, "section");
                Section = section != null && System.Text.RegularExpressions.Regex.IsMatch(section, "^(apps|scenarios|general|games|keys|replace|app:[a-z][a-z0-9-]{0,31})$") ? section : null;
                var win = Json.Obj(d, "window");
                WinX = Number(win, "x", double.NaN); WinY = Number(win, "y", double.NaN);
                WinW = Number(win, "w", 0); WinH = Number(win, "h", 0);
                WinMax = Flag(win, "max", false);
                foreach (object o in Json.List(d, "scenarios")) if (o is string) Scenarios.Add((string)o);
                foreach (object o in Json.List(d, "pending")) if (o is string) Pending.Add((string)o);
            }
            catch { }
        }

        // Чем кончилось чтение: разобран; файла нет; прочитан, но это не настройки (пустой, обрезанный, нули, не объект
        // JSON); так и не дали прочитать — что в нём, неизвестно
        enum Got { Ok, None, Broken, Unread }

        // Разобранный файл или null. Ошибка чтения — не порча: файл держит другая программа (антивирус, резервное
        // копирование) — пробуем ещё, пока не кончатся попытки
        static Dictionary<string, object> Read(string file, out Got got)
        {
            for (int attempt = 1; ; attempt++)
            {
                if (!File.Exists(file)) { got = Got.None; return null; }
                string text = null;
                bool again = false;
                try { text = File.ReadAllText(file, Encoding.UTF8); }
                catch (IOException) { again = true; }
                catch (UnauthorizedAccessException) { again = true; }
                catch { }   // остальное ожиданием не лечится
                if (text != null)
                {
                    Dictionary<string, object> d = null;
                    try { d = Json.Parse(text); } catch { }
                    got = d != null ? Got.Ok : Got.Broken;
                    return d;
                }
                if (!again || attempt >= ReadTries) { got = Got.Unread; return null; }
                System.Threading.Thread.Sleep(ReadPauseMs);
            }
        }

        // Испорченный файл — в state.broken.json (прежний такой же заменяется). Перенести не дали — хотя бы копию.
        // Возвращает, что вышло, — для журнала
        static string PutAside(string file)
        {
            string broken = BrokenPath;
            try
            {
                if (File.Exists(broken)) File.Delete(broken);
                File.Move(file, broken);
                return "он отложен в state.broken.json";
            }
            catch { }
            try { File.Copy(file, broken, true); return "его копия — в state.broken.json, сам он остался на месте"; }
            catch { return "отложить его не вышло, он остался на месте"; }
        }

        // Настройки взять неоткуда, а файл с ними, может быть, цел: ничего не пишем до перезапуска, а окно — не первый
        // запуск: файл есть, значит, core.txt здесь уже был
        static void Hold() { held = true; Onboarded = true; }

        // Сохранить: снимок — сейчас, в этом потоке (State меняет он), запись — фоновым писателем. Выход из core.txt
        // дописывает последний снимок сам (Flush)
        public static void Save()
        {
            if (Frozen) return;
            Exception failed = null;
            lock (snapGate)
            {
                try
                {
                    if (held) throw new Exception(HeldText);
                    pending = new Snapshot { Dir = Dir, Json = Snap() };
                    if (writer == null)
                    {
                        // Фоновый — процесс его не ждёт: поэтому выход и зовёт Flush
                        writer = new System.Threading.Thread(WriteLoop) { IsBackground = true, Name = "core.txt state.json" };
                        writer.Start();
                    }
                }
                catch (Exception e) { failed = e; }
            }
            if (failed != null) Failed(failed);
            else wake.Set();
        }

        // Дописать последний снимок сейчас, в этом потоке, дождавшись записи, которую, может быть, как раз ведёт фоновый
        // писатель. После возврата всё, что сохранили до вызова, на диске (или о сбое уже сказали). Зовут выход из
        // core.txt (закрытие окна, «Выход», конец сеанса, конец процесса, команды без окна) и проверки
        public static void Flush() { WritePending(); }

        static void WriteLoop()
        {
            while (true)
            {
                wake.WaitOne();
                // Поток записи не должен ронять core.txt: ошибки записи WritePending ловит сам, здесь — разве что из SaveFailed
                try { WritePending(); }
                catch (Exception e) { Journal.Write("ошибка при записи настроек: " + e); }
            }
        }

        static void WritePending()
        {
            lock (writeGate)
            {
                Snapshot s;
                lock (snapGate) { s = pending; pending = null; }
                if (s == null) return;
                Exception failed = null;
                try { Write(s.Dir, s.Json); }
                catch (Exception e) { failed = e; }
                if (failed != null) { Failed(failed); return; }
                lock (snapGate) lastFailure = null;
                System.Threading.Interlocked.Increment(ref written);
            }
        }

        // Сохранить не вышло: в журнал — одна и та же ошибка один раз, окну — каждый раз
        static void Failed(Exception e)
        {
            bool first;
            lock (snapGate) { first = lastFailure != e.Message; lastFailure = e.Message; }
            if (first) Journal.Write("настройки не сохранились: " + e.Message);
            var said = SaveFailed;
            if (said != null) said(e);
        }

        // Снимок State — текст state.json
        static string Snap()
        {
            var latest = new Dictionary<string, object>();
            foreach (var p in Latest) latest[p.Key] = p.Value.ToDict();
            var set = new Dictionary<string, object> { { "accent", Accent }, { "reducedMotion", ReducedMotion }, { "tray", Tray }, { "autoCheck", AutoCheck }, { "onboarded", Onboarded }, { "gather", GatherPending },
                { "trayHint", TrayHint }, { "section", Section }, { "familyTray", FamilyTray }, { "focus", Focus }, { "focusUntil", Focus ? FocusUntil : 0L } };
            var d = new Dictionary<string, object> { { "paths", Paths }, { "latest", latest }, { "checked", Checked.Ticks.ToString() }, { "settings", set },
                { "scenarios", new List<string>(Scenarios) }, { "pending", Pending } };
            if (WinW > 0 && WinH > 0 && !double.IsNaN(WinX) && !double.IsNaN(WinY))
                d["window"] = new Dictionary<string, object> { { "x", Math.Round(WinX) }, { "y", Math.Round(WinY) }, { "w", Math.Round(WinW) }, { "h", Math.Round(WinH) }, { "max", WinMax } };
            return Json.Write(d);
        }

        // Под writeGate
        static void Write(string dir, string json)
        {
            string file = Path.Combine(dir, "state.json");
            Directory.CreateDirectory(dir);
            if (unread) KeepUnread(file, Path.Combine(dir, UnreadName));
            // Через state.json.tmp и замену; прежняя версия остаётся в state.json.bak — из неё Load возьмёт настройки,
            // если файл всё-таки испортится. На диске испорченный или непрочитанный файл (noBak) — без резерва.
            // Кодировка — как раньше (UTF-8 с меткой BOM)
            Files.WriteAtomic(file, json, Encoding.UTF8, !noBak);
            noBak = false;
            // Целый state.json на месте — следов обрыва больше нет: отметка восстановления и state.json.tmp, который
            // запасной путь записи не смог удалить. Останься они — удалённый потом руками state.json не сбросил бы core.txt:
            // Load принял бы их за обрыв. Не удалились — не беда: следующая запись попробует снова
            string restoring = Path.Combine(dir, RestoringName);
            if (File.Exists(restoring)) try { File.Delete(restoring); } catch { }
            Releases.TryDelete(file + ".tmp");
        }

        // state.json, который при запуске не дали прочитать, — в state.unread.json, прежде чем запись встанет на его место.
        // Не читается и теперь — сохранение не проходит (повторится со следующим), а файл остаётся как есть: без копии
        // поверх него не пишем
        static void KeepUnread(string file, string copy)
        {
            if (File.Exists(file))
            {
                Files.WriteAtomic(copy, File.ReadAllBytes(file), copy + ".tmp", null, false);
                Journal.Write("state.json, который при запуске не дали прочитать, сохранён в " + UnreadName + ", на его место пишутся новые настройки");
            }
            unread = false;
        }
    }
}
