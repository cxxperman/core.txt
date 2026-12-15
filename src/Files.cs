// core.txt. Files.cs — запись файла так, чтобы оборванная запись (пропало питание, синий экран, процесс закрыли
// силой) не оставила вместо него пустой или обрезанный: настройки core.txt, каталог, отметки и резервы.
// Сначала всё пишется во временный файл рядом и сбрасывается на диск (Flush(true)), потом встаёт на место одной
// заменой. Без сброса одной замены мало: NTFS может сохранить переименование раньше данных, и после сбоя на месте
// файла окажется пустой.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DevTxt.Core
{
    static class Files
    {
        // Файлы, которые запасной путь (copyOver) начал переписывать поверх и не дописал: такой файл мог остаться
        // обрезанным, и следующая запись не кладёт его в резерв — иначе обрезанный файл затёр бы целую прежнюю версию.
        // Помнится только до выхода: после перезапуска испорченный файл узнаёт тот, кто его читает (State.Load разбирает)
        static readonly HashSet<string> cut = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Текст — в кодировке enc и с её меткой BOM, если она есть, как пишет File.WriteAllText. keepBak — прежняя
        // версия остаётся рядом как path + ".bak": из неё можно взять настройки, если сам файл всё-таки испортится
        public static void WriteAtomic(string path, string text, Encoding enc, bool keepBak)
        {
            WriteAtomic(path, Encode(text, enc), path + ".tmp", keepBak ? path + ".bak" : null, true);
        }

        // tmp — временный файл рядом (в чужой папке — с нашим именем, чтобы не спутать с файлами той программы);
        // bak — куда отложить прежнюю версию, null — не нужно. copyOver — что делать, если замену не дали (файл держит
        // антивирус или другая программа): true — переписать поверх, не атомарно, зато записано; false — ошибка
        public static void WriteAtomic(string path, byte[] data, string tmp, string bak, bool copyOver)
        {
            if (bak != null && IsCut(path)) bak = null;
            // Не записалось (диск полон) — недописанный временный файл не остаётся лежать рядом
            try
            {
                using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    f.Write(data, 0, data.Length);
                    f.Flush(true);
                }
            }
            catch { Releases.TryDelete(tmp); throw; }
            try
            {
                Swap(tmp, path, bak);
                Mark(path, false);
                return;
            }
            catch
            {
                if (!copyOver) { Releases.TryDelete(tmp); throw; }
            }
            try
            {
                // Прежнюю версию — в резерв тоже через временный файл: оборвись копия на середине, прежний резерв цел.
                // Не прочиталась — без резерва: записать свежее важнее
                if (bak != null && File.Exists(path)) try { WriteAtomic(bak, File.ReadAllBytes(path), bak + ".tmp", null, false); } catch { }
                // Поверх — своим потоком со сбросом на диск, а не File.Copy: тот не ждёт, пока данные дойдут до диска.
                // Делим запись и чтение — так открыть файл дают и тогда, когда его держит другая программа
                using (var f = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
                {
                    Mark(path, true);   // файл уже обрезан до нуля: пока не дописан, в резерв его не класть
                    f.Write(data, 0, data.Length);
                    f.Flush(true);
                }
                Mark(path, false);
            }
            finally { Releases.TryDelete(tmp); }
        }

        // tmp встаёт на место path одной заменой. Прежнюю версию не дали отложить в bak (резерв занят или «только чтение») —
        // заменяем без резерва: свежий файл важнее, и замена остаётся атомарной
        static void Swap(string tmp, string path, string bak)
        {
            // File.Replace требует, чтобы файл уже был: первая запись — просто переносом
            if (!File.Exists(path)) { File.Move(tmp, path); return; }
            try { File.Replace(tmp, path, bak); return; }
            catch { if (bak == null) throw; }
            // Замена могла успеть отложить прежний файл в bak и не поставить новый: тогда path нет, и новый встаёт переносом
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        // Запасной путь начал переписывать файл и не дописал (on) или файл записан целиком. internal — для проверок:
        // недописанный файл они изображают этой отметкой
        internal static void Mark(string path, bool on)
        {
            lock (cut) { if (on) cut.Add(path); else cut.Remove(path); }
        }

        internal static bool IsCut(string path)
        {
            lock (cut) return cut.Contains(path);
        }

        static byte[] Encode(string text, Encoding enc)
        {
            byte[] bom = enc.GetPreamble(), body = enc.GetBytes(text);
            if (bom.Length == 0) return body;
            var all = new byte[bom.Length + body.Length];
            Buffer.BlockCopy(bom, 0, all, 0, bom.Length);
            Buffer.BlockCopy(body, 0, all, bom.Length, body.Length);
            return all;
        }
    }
}
