// core.txt. Journal.cs — журнал core.log: необработанные ошибки и ключевые шаги, после которых человеку есть что
// показать («почему не встало», «почему пропал Проводник»): моды Windhawk и Проводник, самообновление.
// Лежит рядом с настройками, как dock.log и smena.log: %APPDATA%\dev.txt\core\core.log. Строка — время и текст.
// Больше ~1 МБ — файл уходит в core.old.log (прежний core.old.log стирается), и журнал начинается заново: так
// на диске не больше двух мегабайт, а последние записи перед ротацией не теряются.
using System;
using System.Collections.Generic;
using System.IO;

namespace DevTxt.Core
{
    static class Journal
    {
        public const long Limit = 1024 * 1024;
        static readonly object gate = new object();   // пишут окно, фоновые задачи и обработчики выхода процесса

        public static string File { get { return Path.Combine(State.Dir, "core.log"); } }

        // Записать строку. Демо, снимки и запись сцен ничего не пишут (State.Frozen), как и в настройки
        public static void Write(string text)
        {
            if (State.Frozen) return;
            Write(File, text, Limit);
        }

        // Журнал не должен ронять core.txt: любая ошибка записи (диск полон, файл занят) глотается. Ротация — отдельно:
        // не удалось убрать core.old.log или переименовать журнал (его держит открытым другая программа) — строка всё
        // равно дописывается, файл просто подрастёт до следующей попытки
        internal static void Write(string file, string text, long limit)
        {
            lock (gate)
            {
                try { Directory.CreateDirectory(Path.GetDirectoryName(file)); }
                catch { }
                try
                {
                    var info = new FileInfo(file);
                    if (info.Exists && info.Length >= limit)
                    {
                        string old = OldFile(file);
                        if (System.IO.File.Exists(old)) System.IO.File.Delete(old);
                        System.IO.File.Move(file, old);
                    }
                }
                catch { }
                try { System.IO.File.AppendAllText(file, DateTime.Now.ToString("s") + " " + text + "\r\n"); }
                catch { }
            }
        }

        // Повторы одной и той же ошибки (окна): полностью — только в первый раз, дальше — «повторилась» с числом не чаще
        // раза в минуту. Ошибка в том, что срабатывает каждый кадр, иначе заполнила бы журнал за минуты и вытеснила то,
        // ради чего он есть. now — часы (проверки подставляют свои)
        internal sealed class Repeats
        {
            sealed class Seen { public int Count; public DateTime Said; }

            readonly Func<DateTime> now;
            readonly Dictionary<string, Seen> seen = new Dictionary<string, Seen>();

            public Repeats(Func<DateTime> now) { this.now = now; }

            // Что записать об ошибке e после «ошибка в окне», или null — ничего
            public string Next(Exception e)
            {
                string key = Key(e);
                lock (seen)
                {
                    DateTime t = now();
                    Seen s;
                    if (!seen.TryGetValue(key, out s))
                    {
                        if (seen.Count >= 64) seen.Clear();   // столько разных ошибок подряд — память важнее счёта
                        seen[key] = new Seen { Said = t };
                        return ": " + e;
                    }
                    s.Count++;
                    if (t - s.Said < TimeSpan.FromMinutes(1)) return null;
                    string line = " повторилась, ещё " + s.Count + " — " + e.GetType().Name + ": " + e.Message;
                    s.Count = 0;
                    s.Said = t;
                    return line;
                }
            }

            // Одна и та же ошибка — тот же тип, текст и место (первая строка стека)
            internal static string Key(Exception e)
            {
                string stack = e.StackTrace ?? "";
                int nl = stack.IndexOf('\n');
                return e.GetType().FullName + "|" + e.Message + "|" + (nl >= 0 ? stack.Substring(0, nl) : stack).Trim();
            }
        }

        // core.log → core.old.log
        internal static string OldFile(string file)
        {
            return Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file) + ".old" + Path.GetExtension(file));
        }
    }
}
