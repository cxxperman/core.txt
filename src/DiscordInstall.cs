// core.txt. DiscordInstall.cs — «Подключить» у Maska: ставит в Discord нашу сборку Vencord — это официальный Vencord
// плюс плагин Maska (github.com/cxxperman/maska.txt; она сама собирается из каждого обновления Vencord). Если Vencord
// уже стоит, меняются только его файлы, а прежние сохраняются рядом — «Отключить» возвращает их на место. Если
// Vencord нет, core.txt делает то же, что его установщик. Ваши плагины и настройки Vencord не трогаются. Пока Discord
// запущен, ничего не меняется: закрыть его можно только кнопкой «Закрыть Discord и …», которую нажал сам человек.
// Раньше это делала kapsula.txt. Имена отметки и резерва — её же: подключение, сделанное ею, core.txt узнаёт и снимает.
using System;
using System.Collections.Generic;
using System.IO;

namespace DevTxt.Core
{
    static class DiscordInstall
    {
        public const string Repo = "cxxperman/maska.txt";
        static readonly string[] Files = { "patcher.js", "preload.js", "renderer.js", "renderer.css" };
        static readonly string[] Names = { "Discord", "DiscordPTB", "DiscordCanary" };

        // Для проверок (--selftest): поддельные папки AppData и готовая сборка из папки вместо скачивания
        public const string TestRoaming = "CORE_TEST_APPDATA", TestLocal = "CORE_TEST_LOCALAPPDATA", TestBuild = "CORE_TEST_VENCORD_DIR";
        static string RoamingRoot { get { return Environment.GetEnvironmentVariable(TestRoaming) ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData); } }
        static string LocalRoot { get { return Environment.GetEnvironmentVariable(TestLocal) ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); } }
        static bool Fake { get { return Environment.GetEnvironmentVariable(TestLocal) != null; } }
        static string Roaming(string name) { return Path.Combine(RoamingRoot, name); }
        static string Dist { get { return Path.Combine(Roaming("Vencord"), "dist"); } }
        // Резерв и отметка — с прежними именами: их писала kapsula.txt, у подключённых они уже есть
        static string Backup { get { return Path.Combine(Roaming("Vencord"), "dist-before-kapsula"); } }
        public static string Marker { get { return Path.Combine(Dist, "kapsula.txt"); } }

        public static bool Installed { get { return File.Exists(Marker); } }

        // Наш плагин действительно в сборке: официальный установщик Vencord («Repair») мог вернуть свою
        public static bool PluginInBuild { get { return OurBuild(Dist); } }

        // Что уже узнали о renderer.js: карточка спрашивает каждые несколько секунд, а файл большой — перечитываем,
        // только если он поменялся
        static string seenFile;
        static long seenLength;
        static DateTime seenTime;
        static bool seenOurs;

        // В этой папке — наша сборка Vencord (с плагином Maska или, у сборок постарше, Kapsula), а не официальная
        public static bool OurBuild(string dir)
        {
            try
            {
                string f = Path.Combine(dir, "renderer.js");
                var fi = new FileInfo(f);
                if (!fi.Exists) return false;
                lock (Files)
                {
                    if (seenFile == fi.FullName && seenLength == fi.Length && seenTime == fi.LastWriteTimeUtc) return seenOurs;
                    string text = File.ReadAllText(f);
                    bool ours = text.Contains("\"Maska\"") || text.Contains("\"Kapsula\"");
                    seenFile = fi.FullName; seenLength = fi.Length; seenTime = fi.LastWriteTimeUtc; seenOurs = ours;
                    return ours;
                }
            }
            catch { return false; }
        }

        // Discord запущен (хоть в трее у часов): свой app.asar он держит открытым — встроиться не выйдет.
        // На поддельных папках проверок настоящий Discord ни при чём
        static bool DiscordRunning()
        {
            if (Fake) return false;
            return Running(ProcSnap.Take(Names));   // один обход системы на все три имени; завершившиеся не в счёт
        }

        // Ответ, когда Discord открыт: карточка по нему предлагает «Закрыть Discord и подключить»
        public const string NeedClose = "закройте Discord (и в трее у часов) и нажмите ещё раз";
        public static bool Running() { return DiscordRunning(); }

        // Имена процессов Discord — для общего снимка процессов карточек
        public static string[] ProcessNames { get { return (string[])Names.Clone(); } }

        // То же по готовому снимку процессов: проверка карточек обходит систему один раз на всех
        public static bool Running(ProcSnap procs)
        {
            if (Fake || procs == null) return false;
            foreach (string name in Names) if (procs.Has(name)) return true;
            return false;
        }

        // Закрыть Discord (и в трее у часов) — только по кнопке «Закрыть Discord и …» на карточке, которую нажал сам
        // человек. Возвращает, какие из Discord были открыты: их потом запускаем снова (StartDiscord)
        public static List<string> CloseDiscord()
        {
            var was = new List<string>();
            if (Fake) return was;
            foreach (string name in Names)
            {
                System.Diagnostics.Process[] ps;
                try { ps = System.Diagnostics.Process.GetProcessesByName(name); } catch { continue; }
                if (ps.Length > 0) was.Add(name);
                foreach (System.Diagnostics.Process p in ps)
                {
                    try { p.Kill(); p.WaitForExit(5000); } catch { }
                    finally { p.Dispose(); }
                }
            }
            if (was.Count > 0) System.Threading.Thread.Sleep(1000);   // app.asar отпускается не сразу после выхода
            return was;
        }

        // Запустить снова те Discord, что закрыли, — так же, как их ярлык: Update.exe --processStart
        public static void StartDiscord(List<string> names)
        {
            if (names == null) return;
            foreach (string name in names)
            {
                try
                {
                    string upd = Path.Combine(Path.Combine(LocalRoot, name), "Update.exe");
                    if (File.Exists(upd)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(upd, "--processStart " + name + ".exe") { UseShellExecute = false });
                }
                catch { }   // не запустился — человек запустит сам: подключение от этого не зависит
            }
        }

        // Папки resources у установленных Discord (обычный, PTB, Canary) — у самой новой версии каждого
        static List<string> DiscordResources()
        {
            var list = new List<string>();
            string local = LocalRoot;
            foreach (string name in Names)
            {
                string root = Path.Combine(local, name);
                if (!Directory.Exists(root)) continue;
                string best = null; Version bestV = null;
                foreach (string d in Directory.GetDirectories(root, "app-*"))
                {
                    Version v;
                    if (!Version.TryParse(Path.GetFileName(d).Substring(4), out v)) continue;
                    if (bestV == null || v > bestV) { bestV = v; best = d; }
                }
                if (best != null && Directory.Exists(Path.Combine(best, "resources"))) list.Add(Path.Combine(best, "resources"));
            }
            return list;
        }

        static string JsString(string s) { return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""; }

        // Все версии Discord (обычный, PTB, Canary): Vencord сам переносит заглушку в новую версию после обновления
        static List<string> AllResources()
        {
            var list = new List<string>();
            foreach (string name in Names)
            {
                string root = Path.Combine(LocalRoot, name);
                if (!Directory.Exists(root)) continue;
                foreach (string d in Directory.GetDirectories(root, "app-*"))
                    if (Directory.Exists(Path.Combine(d, "resources"))) list.Add(Path.Combine(d, "resources"));
            }
            return list;
        }

        // Заглушка app.asar — точно как у установщика Vencord: крошечный архив asar, где index.js загружает Vencord из
        // его папки. Настоящий Discord лежит рядом в _app.asar: Vencord находит его сам, а после обновления Discord сам
        // переносит заглушку в новую версию. (Формат asar: заголовок-«pickle» с JSON-оглавлением, потом файлы подряд.)
        public static byte[] StubAsar()
        {
            byte[] idx = System.Text.Encoding.UTF8.GetBytes("require(" + JsString(Path.Combine(Dist, "patcher.js")) + ")");
            byte[] pkg = System.Text.Encoding.UTF8.GetBytes("{\n\t\"name\": \"discord\",\n\t\"main\": \"index.js\"\n}");
            byte[] json = System.Text.Encoding.UTF8.GetBytes("{\"files\":{\"index.js\":{\"size\":" + idx.Length + ",\"offset\":\"0\"},\"package.json\":{\"size\":" + pkg.Length + ",\"offset\":\"" + idx.Length + "\"}}}");
            int pad = (4 - json.Length % 4) % 4;
            int payload = 4 + json.Length + pad;
            using (var ms = new MemoryStream())
            {
                var w = new BinaryWriter(ms);
                w.Write(4); w.Write(4 + payload); w.Write(payload); w.Write(json.Length);
                w.Write(json); w.Write(new byte[pad]); w.Write(idx); w.Write(pkg);
                w.Flush();
                return ms.ToArray();
            }
        }

        // app.asar — заглушка Vencord, а не сам Discord: маленький файл, который загружает patcher.js
        public static bool IsStub(string asar)
        {
            try
            {
                var fi = new FileInfo(asar);
                return fi.Exists && fi.Length < 8192 && System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(asar)).Contains("patcher.js");
            }
            catch { return false; }
        }

        // Папка app с загрузчиком Vencord — так встраивала kapsula.txt 0.6.1–0.6.2. Рядом с переименованным _app.asar это
        // не работает: Vencord из папки app ищет исходный Discord в app.asar, а его там нет — Discord не запускался
        // («Cannot find module …\app.asar\package.json»). Узнаём только свою папку: index.js и package.json, и всё.
        public static bool OldLoader(string app)
        {
            try
            {
                if (!Directory.Exists(app) || Directory.GetDirectories(app).Length > 0) return false;
                foreach (string f in Directory.GetFiles(app))
                {
                    string n = Path.GetFileName(f);
                    if (n != "index.js" && n != "package.json") return false;
                }
                string idx = Path.Combine(app, "index.js");
                return File.Exists(idx) && File.ReadAllText(idx).Contains("patcher.js");
            }
            catch { return false; }
        }

        // Сборка скачалась, но не сошлась с релизом devbuild: другой размер или SHA-256. В dist при этом ничего не записано
        public const string BadBuild = "сборка скачалась с ошибкой — ничего не изменилось";
        // CI maska.txt перевыкладывает сборку (в релизе не хватает файла или суммы, или он менялся, пока качали) и так и
        // не закончил за все попытки
        public const string Updating = "сборка сейчас обновляется — попробуйте через минуту";
        // Сколько раз спросить релиз и сколько ждать перед новой попыткой, если в нём не хватает файла или суммы: CI
        // заливает файлы несколько секунд. Проверки ставят паузу 0
        internal const int Rounds = 5;
        internal static int RetryPauseMs = 4000;

        // Релиз с плавающим тегом devbuild: его перевыкладывает CI maska.txt после каждого обновления Vencord
        const string ReleaseApi = "https://api.github.com/repos/" + Repo + "/releases/tags/devbuild";

        // Что должно скачаться — по ответу GitHub о релизе devbuild: адрес, размер и SHA-256 каждого из четырёх файлов.
        // null — какого-то файла нет, у него нет суммы или адрес не из этого релиза: такую сборку не ставим
        internal static Dictionary<string, Release> Expected(string json)
        {
            Dictionary<string, object> rel;
            try { rel = json == null ? null : Json.ParseAny(json) as Dictionary<string, object>; }
            catch { return null; }
            if (rel == null) return null;
            string prefix = "https://github.com/" + Repo + "/releases/download/devbuild/";
            var want = new Dictionary<string, Release>();
            foreach (object o in Json.List(rel, "assets"))
            {
                var asset = o as Dictionary<string, object>;
                string name = Json.Str(asset, "name"), url = Json.Str(asset, "browser_download_url"), digest = Json.Str(asset, "digest") ?? "";
                if (name == null || Array.IndexOf(Files, name) < 0 || url != prefix + name || !digest.StartsWith("sha256:")) continue;
                object size;
                long n;
                try { n = asset.TryGetValue("size", out size) ? Convert.ToInt64(size) : 0; } catch { continue; }
                string sha = digest.Substring(7).Trim().ToLowerInvariant();
                if (n <= 0 || sha.Length == 0) continue;
                want[name] = new Release { Name = name, Url = url, Size = n, Sha = sha };
            }
            foreach (string f in Files) if (!want.ContainsKey(f)) return null;
            return want;
        }

        // Байты те, что указаны в релизе: тот же размер и тот же SHA-256
        internal static bool Matches(byte[] b, Release r)
        {
            if (b == null || r == null || b.LongLength != r.Size || string.IsNullOrEmpty(r.Sha)) return false;
            using (var sha = System.Security.Cryptography.SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(b)).Replace("-", "").ToLowerInvariant() == r.Sha;
        }

        // В обоих ответах о релизе у каждого файла те же размер и сумма: пока качали, сборку не перевыкладывали
        static bool Same(Dictionary<string, Release> a, Dictionary<string, Release> b)
        {
            foreach (string f in Files) if (a[f].Sha != b[f].Sha || a[f].Size != b[f].Size) return false;
            return true;
        }

        // Скачать сборку целиком и сверить каждый файл с релизом devbuild. CI выкладывает файлы по одному (gh release
        // upload --clobber: старый файл сначала удаляется, потом заливается новый), и если он перевыкладывал сборку, пока
        // мы качали, части могли оказаться из разных версий, а сам список файлов — неполным или смешанным. Поэтому после
        // скачивания релиз спрашивается ещё раз: суммы поменялись — всё заново; в релизе не хватает файла или суммы —
        // CI ещё заливает: пауза и заново. Всего Rounds попыток. release — ответ GitHub о релизе, download — байты файла
        // (у настоящей загрузки размер и SHA-256 уже сверены в Releases.Download; здесь — ещё раз, по тем байтам, что
        // пойдут в dist). null — получилось, и в data все четыре файла; иначе — что пошло не так, и data пустой
        internal static string Fetch(Func<string> release, Func<Release, byte[]> download, Dictionary<string, byte[]> data)
        {
            bool pause = false;
            for (int round = 0; round < Rounds; round++)
            {
                data.Clear();
                if (pause && RetryPauseMs > 0) System.Threading.Thread.Sleep(RetryPauseMs);
                pause = false;
                Dictionary<string, Release> want;
                try { want = Expected(release()); }
                catch (Exception ex) { return Unreachable(ex); }
                if (want == null)
                {
                    Journal.Write("сборка Vencord: в релизе devbuild не хватает файла или суммы — CI перевыкладывает, жду и заново");
                    pause = true;
                    continue;
                }
                bool whole = true;
                Exception failed = null;   // файл не скачался (связь, диск) — это не «сборка не сошлась»
                foreach (string f in Files)
                {
                    byte[] b = null;
                    try { b = download(want[f]); }
                    catch (Exception ex)
                    {
                        Journal.Write("сборка Vencord: " + f + " не скачался — " + ex.Message);
                        // У настоящей загрузки несовпавшая сумма — тоже исключение, но байты при этом пришли и не сошлись
                        if (Errors.Short(ex) != Errors.Checksum) failed = ex;
                    }
                    if (!Matches(b, want[f])) { whole = false; break; }
                    data[f] = b;
                }
                // Оборвалось или не сошлось — тоже спросить релиз: если его перевыкладывали, это и есть причина
                Dictionary<string, Release> now;
                try { now = Expected(release()); }
                catch (Exception ex) { data.Clear(); return Unreachable(ex); }
                if (now == null)
                {
                    Journal.Write("сборка Vencord: пока качали, из релиза devbuild пропал файл или сумма — CI перевыкладывает, жду и заново");
                    pause = true;
                    continue;
                }
                if (Same(want, now))
                {
                    if (whole) return null;
                    data.Clear();
                    return failed != null ? Unreachable(failed) : BadBuild;
                }
                Journal.Write("сборка Vencord: релиз devbuild поменялся, пока качали, — заново");
            }
            data.Clear();
            return Updating;
        }

        // Так обрыв связи при скачивании файла называет Releases.Download: WebException он заменяет этим текстом
        internal const string DownloadOffline = "Не удалось скачать: нет связи с GitHub";

        // Не достучались до GitHub или файл не скачался. «GitHub» в начале причины (лимит запросов) остаётся с заглавной
        static string Unreachable(Exception ex)
        {
            string why = Errors.Short(ex);
            if (why == DownloadOffline) why = Errors.Offline;   // «не удалось скачать» уже сказано; причина — как без API
            return "не удалось скачать сборку (" + (why.StartsWith("GitHub") ? why : Errors.Lower(why)) + ")";
        }

        // null — получилось; иначе — что пошло не так (для карточки). Всё или ничего: не вышло на полпути — всё
        // возвращается как было, иначе следующая попытка приняла бы нашу же сборку за прежний Vencord
        public static string Install()
        {
            if (Directory.Exists(Roaming("BetterDiscord"))) return "у вас стоит BetterDiscord — вместе с Vencord он не уживается";
            List<string> res = DiscordResources();
            if (res.Count == 0) return "Discord не найден";
            if (DiscordRunning()) return NeedClose;
            // 1. Сначала скачать сборку целиком и сверить с релизом — и только потом что-то менять. Скачанное ложится
            //    во временную папку core.txt и читается в память; dist меняется ниже, только когда сошлись все четыре
            var data = new Dictionary<string, byte[]>();
            string testDir = Environment.GetEnvironmentVariable(TestBuild);
            string got;
            if (testDir != null)
                // Проверки: ответ GitHub о релизе (release.json) и сами файлы — из папки, без сети; сверка та же
                got = Fetch(delegate { return File.ReadAllText(Path.Combine(testDir, "release.json")); },
                    delegate(Release r) { return File.ReadAllBytes(Path.Combine(testDir, r.Name)); }, data);
            else
                got = Fetch(delegate { return Releases.GetText(ReleaseApi); },
                    delegate(Release r)
                    {
                        string file = Releases.Download(r, null, null);
                        try { return File.ReadAllBytes(file); }
                        finally { Releases.TryDelete(file); }
                    }, data);
            if (got != null) return got;
            foreach (var kv in data) if (kv.Value.Length < 100) return "скачалась пустая сборка";
            // Что было до нас: файлы сборки в dist и папки — чтобы откатить, если что-то не выйдет
            var before = new Dictionary<string, byte[]>();
            var injected = new List<string>();
            bool vencordMade = !Directory.Exists(Roaming("Vencord")), distMade = !Directory.Exists(Dist), backupMade = false, wrote = false;
            Action undo = delegate
            {
                // Discord — как при «Отключить». Не вышло — сборку не трогаем: без неё заглушка не запустит Discord
                foreach (string r in injected)
                {
                    string asar = Path.Combine(r, "app.asar"), orig = Path.Combine(r, "_app.asar");
                    try
                    {
                        if (File.Exists(orig) && (!File.Exists(asar) || IsStub(asar)))
                        {
                            if (File.Exists(asar)) File.Delete(asar);
                            File.Move(orig, asar);
                        }
                    }
                    catch { return; }
                }
                try
                {
                    if (wrote)
                        foreach (string f in Files)
                        {
                            string p = Path.Combine(Dist, f);
                            byte[] prev;
                            if (before.TryGetValue(f, out prev)) File.WriteAllBytes(p, prev);
                            else if (File.Exists(p)) File.Delete(p);
                        }
                    if (backupMade) Directory.Delete(Backup, true);
                }
                catch { return; }
                // пустые папки, которые создали сами: иначе в следующий раз решили бы, что Vencord стоит
                try { if (distMade) Directory.Delete(Dist); if (vencordMade) Directory.Delete(Roaming("Vencord")); } catch { }
            };
            try
            {
                // 2. Прежнюю сборку Vencord — в сторонку. Один раз: повторное подключение резерв не перезаписывает
                Directory.CreateDirectory(Dist);
                bool hadVencord = false;
                foreach (string f in Files)
                {
                    string p = Path.Combine(Dist, f);
                    if (File.Exists(p)) { hadVencord = true; before[f] = File.ReadAllBytes(p); }
                }
                // Наша же сборка без отметки — остаток неудачной попытки прежней kapsula.txt, а не прежний Vencord
                if (hadVencord && !Installed && !Directory.Exists(Backup) && PluginInBuild) hadVencord = false;
                if (hadVencord && !Installed && !Directory.Exists(Backup))
                {
                    Directory.CreateDirectory(Backup);
                    backupMade = true;
                    foreach (string file in Directory.GetFiles(Dist)) File.Copy(file, Path.Combine(Backup, Path.GetFileName(file)), true);
                }
                bool ours = !hadVencord || Installed && File.ReadAllText(Marker).Contains("vencord=kapsula");
                // 3. Наша сборка
                wrote = true;
                foreach (var kv in data) File.WriteAllBytes(Path.Combine(Dist, kv.Key), kv.Value);
                // 4. Discord без Vencord — встроить так же, как его установщик: исходный app.asar → _app.asar,
                //    а на его место — заглушка app.asar, которая загружает Vencord из его папки
                foreach (string r in res)
                {
                    string asar = Path.Combine(r, "app.asar"), orig = Path.Combine(r, "_app.asar"), app = Path.Combine(r, "app");
                    try
                    {
                        if (OldLoader(app)) Directory.Delete(app, true);   // так встраивала kapsula.txt 0.6.1–0.6.2 — с этим Discord не запускался
                        if (File.Exists(orig))
                        {
                            // Vencord уже встроен; заглушки нет (после 0.6.1–0.6.2) — поставить
                            if (!File.Exists(asar)) { File.WriteAllBytes(asar, StubAsar()); injected.Add(r); }
                            continue;
                        }
                        if (!File.Exists(asar)) continue;
                        File.Move(asar, orig);
                        try { File.WriteAllBytes(asar, StubAsar()); }
                        catch { File.Move(orig, asar); throw; }   // без заглушки Discord не запустится — вернуть как было
                        injected.Add(r);
                    }
                    catch (IOException) { undo(); return NeedClose; }
                    catch (UnauthorizedAccessException) { undo(); return NeedClose; }
                }
                // Отметка — в прежнем формате kapsula.txt: первая строка — кто и когда, дальше vencord= и injected=
                string old = Installed ? File.ReadAllText(Marker) : "";
                var sb = new System.Text.StringBuilder();
                sb.Append("core.txt · ").Append(DateTime.Now.ToString("s")).Append("\r\n");
                sb.Append(ours ? "vencord=kapsula\r\n" : "vencord=before\r\n");
                foreach (string line in old.Split('\n')) if (line.StartsWith("injected=")) sb.Append(line.TrimEnd('\r')).Append("\r\n");
                foreach (string r in injected) sb.Append("injected=").Append(r).Append("\r\n");
                // Через временный файл: обрезанная отметка потеряла бы injected=, и «Отключить» не вернул бы Discord.
                // Папка — Vencord, поэтому временный файл с нашим именем и без .bak. (Files здесь — список файлов сборки)
                DevTxt.Core.Files.WriteAtomic(Marker, new System.Text.UTF8Encoding(false).GetBytes(sb.ToString()), Marker + ".core-tmp", null, true);
                return null;
            }
            catch (Exception ex) { undo(); return Errors.Lower(Errors.Short(ex)); }
        }

        // Вернуть всё как было: прежнюю сборку Vencord (или убрать Vencord, если его ставили мы)
        public static string Uninstall()
        {
            if (!Installed) return null;
            try
            {
                string[] lines = File.ReadAllLines(Marker);
                // В резерве — наша же сборка: так бывало после неудачного первого «Подключить» в прежних версиях
                // kapsula.txt. Прежнего Vencord тогда не было — убираем всё, как за собой
                bool fakeBackup = Directory.Exists(Backup) && OurBuild(Backup);
                bool ours = fakeBackup || Array.Exists(lines, delegate(string l) { return l.Trim() == "vencord=kapsula"; });
                // 1. Сначала Discord — пока он запущен, ничего не меняем: иначе он остался бы без сборки, которую загружает.
                //    Где встраивали мы, вернуть исходный app.asar; если и Vencord ставили мы — то же во всех версиях
                //    Discord (Vencord сам переносит заглушку в новую версию после обновления)
                var places = new List<string>();
                foreach (string line in lines) if (line.StartsWith("injected=")) places.Add(line.Substring(9).Trim());
                if (ours) foreach (string r in AllResources()) if (!places.Contains(r)) places.Add(r);
                foreach (string r in places)
                {
                    string app = Path.Combine(r, "app"), orig = Path.Combine(r, "_app.asar"), asar = Path.Combine(r, "app.asar");
                    try
                    {
                        if (OldLoader(app)) Directory.Delete(app, true);
                        if (File.Exists(orig) && (!File.Exists(asar) || IsStub(asar)))
                        {
                            if (File.Exists(asar)) File.Delete(asar);
                            File.Move(orig, asar);
                        }
                    }
                    catch (IOException) { return NeedClose; }
                    catch (UnauthorizedAccessException) { return NeedClose; }
                }
                // 2. Сборка Vencord: прежняя — на место, иначе убрать нашу
                if (Directory.Exists(Backup) && !fakeBackup)
                {
                    foreach (string f in Files) { string p = Path.Combine(Dist, f); if (File.Exists(p)) File.Delete(p); }
                    foreach (string file in Directory.GetFiles(Backup)) File.Copy(file, Path.Combine(Dist, Path.GetFileName(file)), true);
                    Directory.Delete(Backup, true);
                }
                else
                {
                    foreach (string f in Files) { string p = Path.Combine(Dist, f); if (File.Exists(p)) File.Delete(p); }
                    if (fakeBackup) Directory.Delete(Backup, true);
                }
                File.Delete(Marker);
                return null;
            }
            catch (Exception ex) { return Errors.Lower(Errors.Short(ex)); }
        }
    }
}
