// core.txt. Windhawk.cs — оформление Windows в стиле dev.txt через моды Windhawk: панель задач, «Пуск» и центр уведомлений.
// Темы вшиты в Core.exe (windhawk\themes\*.json) и пишутся в настройки модов в реестре Windhawk. Писать туда может только
// администратор, поэтому запись делает отдельный повышенный запуск Core.exe с ключом --windhawk apply|restore. Он не берёт
// из командной строки ни путей, ни данных: тема — только из самого себя, ключ реестра — только HKLM\SOFTWARE\Windhawk
// и только три известных мода. Обычный core.txt реестр лишь читает и по коду выхода говорит, чем кончилось.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace DevTxt.Core
{
    // Что сейчас с одним модом
    enum ModLook { Missing, UserScoped, Disabled, Ours, Newer, Custom }

    class ModState
    {
        public string Id, Name, Title;
        public ModLook Look;
        public bool Installed, UserScoped, Disabled, Match, InBackup;
    }

    // Что core.txt знает о Windhawk: найден ли, годится ли, что с каждым модом, есть ли резерв «как было»
    class WindhawkState
    {
        public bool Found;
        public string Problem;   // Windhawk есть, но с ним не работаем: переносной или настройки не там
        public bool Backup, UiOpen;
        public List<ModState> Mods = new List<ModState>();

        // Есть что применять: установленный мод, который ещё не в оформлении dev.txt
        public bool CanApply
        {
            get { return Usable && Mods.Exists(delegate(ModState m) { return m.Installed && !m.UserScoped && !m.Match; }); }
        }
        // Мы уже применяли, а значения разошлись с нынешней темой — значит, тема в core.txt новее (или её поправили)
        public bool Update
        {
            get { return Usable && Mods.Exists(delegate(ModState m) { return m.Look == ModLook.Newer; }); }
        }
        public bool Usable { get { return Found && Problem == null; } }

        // Всё, что видно в разделе, одной строкой: раздел собирается заново, только когда она меняется
        public string Sig()
        {
            var sb = new StringBuilder();
            sb.Append(Found).Append('|').Append(Problem).Append('|').Append(Backup).Append('|').Append(UiOpen);
            foreach (var m in Mods) sb.Append('|').Append(m.Id).Append('=').Append(m.Look);
            return sb.ToString();
        }
    }

    static class Windhawk
    {
        // Моды и темы dev.txt к ним: id мода в Windhawk, как он называется у нас, как в Windhawk, файл темы
        public static readonly string[][] Mods =
        {
            new string[] { "windows-11-taskbar-styler", "Панель задач", "Windows 11 Taskbar Styler", "devtxt-taskbar.json" },
            new string[] { "windows-11-start-menu-styler", "Меню «Пуск»", "Windows 11 Start Menu Styler", "devtxt-startmenu.json" },
            new string[] { "windows-11-notification-center-styler", "Центр уведомлений", "Windows 11 Notification Center Styler", "devtxt-notifications.json" },
        };

        public const string Site = "https://windhawk.net";
        const string RegistryKeyName = @"HKLM\SOFTWARE\Windhawk";   // единственное место настроек, куда повышенный запуск пишет

        // Для проверок: папка Windhawk с windhawk.ini, подменный корень реестра под HKCU (вместо HKLM\SOFTWARE\Windhawk),
        // подменная %ProgramData% и журнал записей. Повышенный запуск их не видит: это поля, а не переменные окружения.
        internal static string InstallOverride, RegOverride, DataOverride;
        internal static List<string> Trace;

        // Коды выхода повышенного запуска
        public const int Done = 0, BadArgs = 1, NoWindhawk = 10, Portable = 11, OtherKey = 12, NoMods = 13, NoBackup = 14, BadBackup = 15, BadFolder = 16, Failed = 20;
        public const int Cancelled = -1, NotStarted = -2;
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

        // Годится ли такой Windhawk: null — да; иначе код отказа. Переносной хранит настройки в файлах,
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

        static string UiDir(string dir, string iniText)
        {
            string ui;
            if (!Storage(iniText).TryGetValue("UIPath", out ui) || ui == "" || ui.IndexOf("..", StringComparison.Ordinal) >= 0) ui = "UI";
            return Path.GetFullPath(Path.Combine(dir, ui));
        }

        // Корень настроек Windhawk: HKLM\SOFTWARE\Windhawk (в проверках — подмена под HKCU)
        static RegistryKey Root(bool write)
        {
            if (RegOverride != null) return write ? Registry.CurrentUser.CreateSubKey(RegOverride) : Registry.CurrentUser.OpenSubKey(RegOverride);
            using (var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                return hk.OpenSubKey(@"SOFTWARE\Windhawk", write);
        }

        const string ModsPath = @"Engine\Mods";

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

        // ───────── Темы ─────────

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
            if (a.Data.Length != b.Data.Length) return false;
            for (int i = 0; i < a.Data.Length; i++) if (a.Data[i] != b.Data[i]) return false;
            return true;
        }

        // Пустое значение ничего не меняет: мод читает массив до первой пустой строки, а 0 — выключенный флажок
        static bool Blank(RegVal v)
        {
            if (v.Type == REG_SZ) return Text(v.Data) == "";
            if (v.Type == REG_DWORD) return v.Data.Length == 4 && BitConverter.ToInt32(v.Data, 0) == 0;
            return false;
        }

        // В реестре — тема dev.txt: все её значения на месте, а лишние только пустые
        public static bool Matches(List<RegVal> theme, List<RegVal> actual)
        {
            var seen = new Dictionary<string, RegVal>(StringComparer.OrdinalIgnoreCase);
            foreach (var v in actual) seen[v.Name] = v;
            var mine = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in theme)
            {
                RegVal a;
                if (!seen.TryGetValue(t.Name, out a) || !Same(t, a)) return false;
                mine.Add(t.Name);
            }
            foreach (var a in actual) if (!mine.Contains(a.Name) && !Blank(a)) return false;
            return true;
        }

        // ───────── Резерв «как было» ─────────

        public static string DataDir
        {
            get { return Path.Combine(DataOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "dev.txt", "windhawk"); }
        }
        public static string BackupFile { get { return Path.Combine(DataDir, "before.json"); } }

        // Резерв одного мода: были ли настройки вообще, прежнее время их смены и все значения
        public class ModBackup
        {
            public bool HadSettings;
            public long? ChangeTime;
            public List<RegVal> Values = new List<RegVal>();
        }

        public static string BackupJson(Dictionary<string, ModBackup> b)
        {
            var mods = new Dictionary<string, object>();
            foreach (var kv in b)
            {
                var vals = new List<object>();
                foreach (var v in kv.Value.Values)
                    vals.Add(new Dictionary<string, object> { { "name", v.Name }, { "type", v.Type }, { "data", Convert.ToBase64String(v.Data) } });
                mods[kv.Key] = new Dictionary<string, object> { { "settings", kv.Value.HadSettings }, { "changeTime", kv.Value.ChangeTime }, { "values", vals } };
            }
            return Json.Write(new Dictionary<string, object> { { "format", 1 }, { "mods", mods } });
        }

        static bool KnownMod(string id) { return Array.Exists(Mods, delegate(string[] m) { return m[0] == id; }); }

        // Разбор резерва. Только известные моды, только обычные типы значений и разумные размеры — иначе исключение
        public static Dictionary<string, ModBackup> ParseBackup(string text)
        {
            var d = Json.Parse(text);
            if (d == null || !(Json.Obj(d, "mods") is Dictionary<string, object>)) throw new FormatException("backup has no mods");
            var result = new Dictionary<string, ModBackup>();
            foreach (var kv in Json.Obj(d, "mods"))
            {
                var m = kv.Value as Dictionary<string, object>;
                if (!KnownMod(kv.Key) || m == null) throw new FormatException("unknown mod in backup");
                object had, time;
                m.TryGetValue("settings", out had);
                m.TryGetValue("changeTime", out time);
                var mb = new ModBackup { HadSettings = had is bool && (bool)had };
                if (time is int) mb.ChangeTime = (int)time; else if (time is long) mb.ChangeTime = (long)time;
                foreach (object o in Json.List(m, "values"))
                {
                    var v = o as Dictionary<string, object>;
                    string name = Json.Str(v, "name"), data = Json.Str(v, "data");
                    object type;
                    if (v == null || name == null || data == null || !v.TryGetValue("type", out type) || !(type is int)) throw new FormatException("bad value in backup");
                    int t = (int)type;
                    if (t != REG_SZ && t != REG_EXPAND_SZ && t != REG_BINARY && t != REG_DWORD && t != REG_MULTI_SZ && t != REG_QWORD) throw new FormatException("bad value type in backup");
                    byte[] bytes = Convert.FromBase64String(data);
                    if (name.Length > 16383 || bytes.Length > 1024 * 1024) throw new FormatException("value too big in backup");
                    mb.Values.Add(new RegVal { Name = name, Type = t, Data = bytes });
                }
                result[kv.Key] = mb;
            }
            return result;
        }

        // Какие моды есть в резерве — для обычного core.txt; резерв испорчен — считаем, что он есть, но без модов
        static HashSet<string> BackupMods(out bool exists)
        {
            var set = new HashSet<string>();
            exists = File.Exists(BackupFile);
            if (!exists) return set;
            try { foreach (string id in ParseBackup(File.ReadAllText(BackupFile, Encoding.UTF8)).Keys) set.Add(id); } catch { }
            return set;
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

        static void WriteBackup(Dictionary<string, ModBackup> b)
        {
            string tmp = BackupFile + ".new";
            File.WriteAllText(tmp, BackupJson(b), new UTF8Encoding(false));
            if (File.Exists(BackupFile)) File.Replace(tmp, BackupFile, null);
            else File.Move(tmp, BackupFile);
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

        static bool IsUserScoped(RegistryKey mod)
        {
            object v = mod.GetValue("UserScoped");
            return v is int && (int)v != 0;
        }

        // Windhawk годится для записи: найден, установлен (не переносной), настройки в HKLM\SOFTWARE\Windhawk
        static int Usable()
        {
            string dir = InstallDir();
            if (dir == null) return NoWindhawk;
            return Check(File.ReadAllText(Path.Combine(dir, "windhawk.ini")));
        }

        // Применить темы dev.txt. Резерв «как было» — до первой записи и один раз на мод: повторное применение
        // его не трогает, иначе «как было» стало бы нашей темой.
        public static int Apply()
        {
            int ok = Usable();
            if (ok != Done) return ok;
            using (var root = Root(true))
            using (var mods = root != null ? root.OpenSubKey(ModsPath, true) : null)
            {
                if (mods == null) return NoMods;
                var targets = new List<string[]>();
                foreach (var m in Mods)
                    using (var k = mods.OpenSubKey(m[0]))
                        if (k != null && !IsUserScoped(k)) targets.Add(m);
                if (targets.Count == 0) return NoMods;

                if (!SecureData()) return BadFolder;
                Dictionary<string, ModBackup> backup;
                if (File.Exists(BackupFile))
                {
                    if (!TrustedFile(BackupFile)) return BadBackup;
                    try { backup = ParseBackup(File.ReadAllText(BackupFile, Encoding.UTF8)); }
                    catch { return BadBackup; }
                }
                else backup = new Dictionary<string, ModBackup>();
                bool added = false;
                foreach (var m in targets)
                {
                    if (backup.ContainsKey(m[0])) continue;
                    using (var k = mods.OpenSubKey(m[0]))
                    using (var s = k.OpenSubKey("Settings"))
                    {
                        object t = k.GetValue("SettingsChangeTime");
                        var mb = new ModBackup { HadSettings = s != null, ChangeTime = t is int ? (long?)(int)t : null };
                        if (s != null) mb.Values = ReadAll(s);
                        backup[m[0]] = mb;
                        added = true;
                    }
                }
                if (added) { WriteBackup(backup); Log("backup"); }

                foreach (var m in targets)
                {
                    var theme = Theme(m[3]);
                    using (var k = mods.OpenSubKey(m[0], true)) Replace(k, m[0], theme, true);
                }
            }
            return Done;
        }

        // Вернуть как было: из резерва, значения с их типами байт в байт; затем резерв больше не нужен
        public static int Restore()
        {
            int ok = Usable();
            if (ok != Done) return ok;
            if (!File.Exists(BackupFile)) return NoBackup;
            if (!SecureData() || !TrustedFile(BackupFile)) return BadBackup;
            Dictionary<string, ModBackup> backup;
            try { backup = ParseBackup(File.ReadAllText(BackupFile, Encoding.UTF8)); }
            catch { return BadBackup; }
            using (var root = Root(true))
            using (var mods = root != null ? root.OpenSubKey(ModsPath, true) : null)
            {
                foreach (var kv in backup)
                {
                    using (var k = mods != null ? mods.OpenSubKey(kv.Key, true) : null)
                        if (k != null) Replace(k, kv.Key, kv.Value.Values, kv.Value.HadSettings);   // мод удалили — возвращать некуда
                }
            }
            File.Delete(BackupFile);
            Log("backup deleted");
            return Done;
        }

        // Точка входа повышенного запуска: одно действие, без окна, итог — кодом выхода
        public static int Elevated(string action)
        {
            try
            {
                if (action == "apply") return Apply();
                if (action == "restore") return Restore();
                return BadArgs;
            }
            catch { return Failed; }
        }

        // ───────── Обычный core.txt ─────────

        // Запустить себя с повышением на одно действие и дождаться итога. Запрос UAC — один на действие.
        public static int Run(string action)
        {
            if (action != "apply" && action != "restore") return BadArgs;
            var psi = new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, "--windhawk " + action)
            {
                Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden
            };
            try
            {
                using (var p = Process.Start(psi))
                {
                    if (p == null) return NotStarted;
                    if (!p.WaitForExit(120000)) return Failed;
                    return p.ExitCode;
                }
            }
            catch (Win32Exception e) { return e.NativeErrorCode == 1223 ? Cancelled : NotStarted; }
            catch { return NotStarted; }
        }

        // Итог действия коротко, для человека. ok — получилось
        public static string Said(int code, string action, out bool ok)
        {
            ok = code == Done;
            switch (code)
            {
                case Done: return action == "restore" ? "Оформление возвращено как было" : "Оформление dev.txt применено";
                case Cancelled: return "Вы отменили действие — ничего не изменилось";
                case NoWindhawk: return "Windhawk не найден";
                case Portable: return PortableText;
                case OtherKey: return OtherKeyText;
                case NoMods: return "Ни одного из модов нет в Windhawk — ставить оформление некуда";
                case NoBackup: return "Возвращать нечего: резерва «как было» нет";
                case BadBackup: return "Резерв «как было» повреждён — ничего не изменилось";
                case BadFolder: return "Папка резерва %ProgramData%\\dev.txt создана не администратором — ничего не изменилось";
                case NotStarted: return "Не удалось запросить разрешение администратора";
                default: return "Не получилось: Windows не дала записать настройки";
            }
        }

        // Что сейчас: только чтение реестра и файлов, без прав администратора. Вызывается в фоне.
        public static WindhawkState Read()
        {
            var st = new WindhawkState();
            string dir = InstallDir();
            if (dir == null) return st;
            st.Found = true;
            string ini = File.ReadAllText(Path.Combine(dir, "windhawk.ini"));
            int ok = Check(ini);
            if (ok != Done) { st.Problem = ok == Portable ? PortableText : OtherKeyText; return st; }
            bool backup;
            var inBackup = BackupMods(out backup);
            st.Backup = backup;
            using (var root = Root(false))
            using (var mods = root != null ? root.OpenSubKey(ModsPath) : null)
                foreach (var m in Mods)
                {
                    var ms = new ModState { Id = m[0], Name = m[1], Title = m[2], InBackup = inBackup.Contains(m[0]) };
                    using (var k = mods != null ? mods.OpenSubKey(m[0]) : null)
                    {
                        if (k != null)
                        {
                            ms.Installed = true;
                            ms.UserScoped = IsUserScoped(k);
                            object dis = k.GetValue("Disabled");
                            ms.Disabled = dis is int && (int)dis != 0;
                            using (var s = k.OpenSubKey("Settings"))
                                ms.Match = Matches(Theme(m[3]), s != null ? ReadAll(s) : new List<RegVal>());
                        }
                    }
                    ms.Look = LookOf(ms);
                    st.Mods.Add(ms);
                }
            try { st.UiOpen = UiRunning(UiDir(dir, ini)); } catch { }
            return st;
        }

        public static ModLook LookOf(ModState m)
        {
            if (!m.Installed) return ModLook.Missing;
            if (m.UserScoped) return ModLook.UserScoped;
            if (m.Disabled) return ModLook.Disabled;
            if (m.Match) return ModLook.Ours;
            return m.InBackup ? ModLook.Newer : ModLook.Custom;
        }

        public static string LookText(ModLook l)
        {
            switch (l)
            {
                case ModLook.Missing: return "мод не установлен";
                case ModLook.UserScoped: return "настройки только для пользователя — пока не поддерживается";
                case ModLook.Disabled: return "выключен";
                case ModLook.Ours: return "оформление dev.txt";
                case ModLook.Newer: return "есть новая версия оформления dev.txt";
                default: return "своё оформление";
            }
        }

        // ───────── Открыто ли окно Windhawk ─────────
        // Окно настроек Windhawk — отдельный процесс из его папки UI (VSCodium.exe). Кнопка «Сохранить» там
        // запишет то, что открыто в окне, поверх нашей темы.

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
        // CORE_DEMO_WINDHAWK: пусто — панель в нашем оформлении, у «Пуска» новая версия, центр уведомлений своё;
        // ui — и окно Windhawk открыто; fresh — ещё не применяли; none — Windhawk не найден; portable — переносной
        public static WindhawkState Demo(string kind)
        {
            var st = new WindhawkState { Found = kind != "none" };
            if (kind == "portable") st.Problem = PortableText;
            if (!st.Usable) return st;
            st.Backup = kind != "fresh";
            st.UiOpen = kind == "ui";
            for (int i = 0; i < Mods.Length; i++)
            {
                var ms = new ModState { Id = Mods[i][0], Name = Mods[i][1], Title = Mods[i][2], Installed = true };
                if (kind == "fresh") ms.Match = false;
                else if (i == 0) { ms.Match = true; ms.InBackup = true; }
                else if (i == 1) ms.InBackup = true;
                ms.Look = LookOf(ms);
                st.Mods.Add(ms);
            }
            return st;
        }
    }
}
