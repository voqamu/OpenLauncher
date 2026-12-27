// Старая гильза для галочки «Старые частицы». Сама настройка игры, см. Particles.cs, гильзу не меняет:
// её картинка лежит в models\effectsPC.txd вместе с сотней других.
//
// Рядом с этим файлом игра хранит ещё два официальных: effectsPC.txd_default со старыми картинками
// и effectsPC.txd_future с новыми. Лаунчер берёт из первого три картинки (гильза, дым, мелкая частица)
// и ставит их в effectsPC.txd вместо новых. Остальное остаётся байт в байт, скачивать ничего не нужно.
//
//   - Прежние три картинки сохраняются в папке old-casing рядом с лаунчером, под суммой исходного файла.
//     С ними файл собирается обратно в точности. Если их нет, подходят картинки из effectsPC.txd_future.
//   - Проверка файлов узнаёт замену так же: собирает исходный файл и сверяет его официальную сумму.
//     Поэтому повреждённый или чужой файл она по-прежнему находит.
//   - Файл меняется только при закрытой игре. Если что-то не так, он остаётся как был, а игра запускается.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace OpenLauncher
{
    /// <summary>Картинки внутри файла TXD. Читает только заголовки и то, что попросили.</summary>
    internal sealed class Txd : IDisposable
    {
        internal sealed class Part { public string Name; public long Offset; public int Length; }

        private const int Root = 0x16, Struct = 1, Texture = 0x15, Header = 12, MaxPart = 64 * 1024 * 1024;
        private readonly FileStream file;
        public readonly List<Part> Parts = new List<Part>();

        public Txd(string path)
        {
            // Разрешаем другим читать и заменять файл: в это время его может сверять проверка.
            file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            try { ReadParts(); }
            catch
            {
                file.Dispose();
                throw;
            }
        }

        public void Dispose() { file.Dispose(); }

        private void ReadParts()
        {
            var head = Read(0, Header * 2 + 4);
            if (Int(head, 0) != Root || Int(head, 4) != file.Length - Header || Int(head, Header) != Struct || Int(head, Header + 4) != 4) throw Unknown();
            var count = BitConverter.ToUInt16(head, Header * 2);
            var at = (long)head.Length;
            while (at < file.Length)
            {
                var chunk = Read(at, Header);
                long size = Int(chunk, 4);
                if (size < 0 || at + Header + size > file.Length) throw Unknown();
                if (Int(chunk, 0) == Texture)
                {
                    // Дальше вложенный заголовок, два числа и имя на 32 байта.
                    if (size < Header + 40 || size > MaxPart) throw Unknown();
                    var name = Encoding.ASCII.GetString(Read(at + Header * 2 + 8, 32));
                    var end = name.IndexOf('\0');
                    Parts.Add(new Part { Name = end < 0 ? name : name.Substring(0, end), Offset = at, Length = (int)size + Header });
                }
                at += Header + size;
            }
            if (Parts.Count != count) throw Unknown();
        }

        private static int Int(byte[] b, int at) { return BitConverter.ToInt32(b, at); }
        private static FormatException Unknown() { return new FormatException(L.T("файл эффектов в неизвестном формате")); }

        private byte[] Read(long at, int length)
        {
            if (at + length > file.Length) throw Unknown();
            var bytes = new byte[length];
            file.Position = at;
            for (var done = 0; done < length;)
            {
                var n = file.Read(bytes, done, length - done);
                if (n == 0) throw Unknown();
                done += n;
            }
            return bytes;
        }

        /// <summary>Картинки с этими именами вместе с заголовками. Каждая должна быть ровно одна.</summary>
        public List<byte[]> Take(IEnumerable<string> names) { return Find(names).Select(p => Read(p.Offset, p.Length)).ToList(); }

        private List<Part> Find(IEnumerable<string> names)
        {
            return names.Select(n =>
            {
                var same = Parts.Where(p => p.Name.Equals(n, StringComparison.OrdinalIgnoreCase)).ToList();
                if (same.Count != 1) throw Unknown();
                return same[0];
            }).ToList();
        }

        /// <summary>Пишет весь файл, но с другими картинками под этими именами.</summary>
        public void Write(Stream to, IList<string> names, IList<byte[]> pictures)
        {
            var places = Find(names).Select((p, i) => new { Part = p, Picture = pictures[i] }).OrderBy(x => x.Part.Offset).ToList();
            var size = file.Length - Header + places.Sum(x => (long)x.Picture.Length - x.Part.Length);
            if (size > int.MaxValue) throw Unknown();
            to.Write(BitConverter.GetBytes(Root), 0, 4);
            to.Write(BitConverter.GetBytes((int)size), 0, 4);
            long at = 8;
            foreach (var x in places)
            {
                Copy(at, x.Part.Offset, to);
                to.Write(x.Picture, 0, x.Picture.Length);
                at = x.Part.Offset + x.Part.Length;
            }
            Copy(at, file.Length, to);
        }

        private void Copy(long from, long end, Stream to)
        {
            var buffer = new byte[1 << 16];
            file.Position = from;
            for (var left = end - from; left > 0;)
            {
                var n = file.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                if (n == 0) throw Unknown();
                to.Write(buffer, 0, n);
                left -= n;
            }
        }

        /// <summary>Сумма MD5 файла, который получился бы из Write.</summary>
        public string Md5With(IList<string> names, IList<byte[]> pictures)
        {
            using (var md5 = MD5.Create())
            {
                using (var to = new CryptoStream(Stream.Null, md5, CryptoStreamMode.Write)) Write(to, names, pictures);
                return BitConverter.ToString(md5.Hash).Replace("-", "");
            }
        }
    }

    public static class OldCasing
    {
        public const string StoreFolder = "old-casing", Target = @"models\effectsPC.txd";
        private const string OldSet = "_default", NewSet = "_future", Temp = ".old-casing-tmp";
        private static readonly string[] Pictures = { "gunshell", "collisionsmoke", "pixel" };

        /// <summary>Где лежат прежние картинки. Проверки подставляют свою папку.</summary>
        internal static string Store = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, StoreFolder);

        // ---------- Проверка файлов ----------

        /// <summary>Это официальный файл с такой суммой, в котором лаунчер заменил гильзу. Больше в нём ничего не изменено.</summary>
        public static bool IsOurs(string path, string officialMd5)
        {
            // При установке обновления прежний файл ненадолго получает другое имя.
            var name = Path.GetFileName(path);
            if (officialMd5 == null || !name.StartsWith(Path.GetFileName(Target), StringComparison.OrdinalIgnoreCase) || name.EndsWith(OldSet, StringComparison.OrdinalIgnoreCase) || name.EndsWith(NewSet, StringComparison.OrdinalIgnoreCase)) return false;
            try { return HasOld(path) && Original(path, officialMd5) != null; }
            catch (Exception e) { if (!IsExpected(e)) throw; return false; }
        }

        private static string Beside(string path, string set) { return Path.Combine(Path.GetDirectoryName(path), Path.GetFileName(Target) + set); }

        private static List<byte[]> Take(string path) { using (var txd = new Txd(path)) return txd.Take(Pictures); }

        private static bool Same(List<byte[]> a, List<byte[]> b) { return a.Zip(b, (x, y) => x.SequenceEqual(y)).All(x => x); }

        private static bool HasOld(string path) { return File.Exists(Beside(path, OldSet)) && Same(Take(path), Take(Beside(path, OldSet))); }

        /// <summary>Картинки, с которыми файл снова станет официальным, или null.</summary>
        private static List<byte[]> Original(string path, string officialMd5)
        {
            foreach (var source in new[] { Saved(officialMd5), Beside(path, NewSet) }.Where(File.Exists))
                try
                {
                    var pictures = Take(source);
                    using (var txd = new Txd(path))
                        if (txd.Md5With(Pictures, pictures).Equals(officialMd5, StringComparison.OrdinalIgnoreCase)) return pictures;
                }
                catch (FormatException) { } // эта копия не подходит, но может подойти другая
            return null;
        }

        private static string Saved(string officialMd5) { return Path.Combine(Store, officialMd5.ToLowerInvariant() + ".txd"); }

        private static bool IsExpected(Exception e) { return e is IOException || e is UnauthorizedAccessException || e is FormatException; }

        // ---------- Замена ----------

        /// <summary>Приводит гильзу к тому, что выбрано в «Старых частицах». Пока запущена игра, ничего не меняет.</summary>
        /// <returns>Почему не получилось, или null. Запускать игру это не мешает.</returns>
        public static string Update(Project project, string game, string launcher)
        {
            if (!Particles.IsFor(project) || Launch.IsGameRunning()) return null;
            return Set(game, Particles.AreOld(), Official(project, launcher));
        }

        /// <summary>Запись об этом файле из последнего официального списка или null, если списка ещё нет.</summary>
        private static GameFile Official(Project project, string launcher)
        {
            try
            {
                var list = FileList.SavedPath(launcher, project);
                return File.Exists(list) ? GameUpdate.Parse(File.ReadAllText(list, Encoding.UTF8), Graphics.Old).FirstOrDefault(f => f.Target.Equals(Target, StringComparison.OrdinalIgnoreCase)) : null;
            }
            catch (Exception e) { if (!IsExpected(e) && !(e is ArgumentException) && !(e is InvalidOperationException)) throw; return null; }
        }

        /// <param name="official">Запись из официального списка или null.</param>
        internal static string Set(string game, bool old, GameFile official)
        {
            var path = Path.Combine(game, Target);
            try
            {
                if (!File.Exists(path)) return null;
                if (old && !File.Exists(Beside(path, OldSet))) return L.T("в игре нет файла ") + Path.GetFileName(Target) + OldSet + L.T(", старую гильзу взять неоткуда");
                try { if (HasOld(path) == old) return null; }
                catch (FormatException) { if (!old) return null; throw; } // такой файл лаунчер не менял, возвращать нечего
                GameReset.CheckLinks(game, new[] { Target });
                return old ? PutOld(path, official) : PutNew(path, official);
            }
            catch (Exception e)
            {
                if (!IsExpected(e)) throw;
                return e.Message.TrimEnd('.');
            }
        }

        private static string PutOld(string path, GameFile official)
        {
            var now = Take(path);
            var md5 = FileCheck.Md5(path);
            // Заменяем только картинки Arizona. Если гильзу поменял мод, это выбор игрока.
            var isNew = File.Exists(Beside(path, NewSet)) && Same(now, Take(Beside(path, NewSet)));
            if (!isNew && official == null) return L.T("неизвестно, официальный ли это файл. Нажмите «Проверить файлы игры»");
            if (!isNew && !official.Hash.Equals(md5, StringComparison.OrdinalIgnoreCase)) return L.T("гильза в игре изменена модом, её лаунчер не трогает");

            Directory.CreateDirectory(Store);
            var saved = Saved(md5);
            Save(saved, now);
            File.SetLastWriteTimeUtc(saved, File.GetLastWriteTimeUtc(path));
            Replace(path, Take(Beside(path, OldSet)), null, null);
            return null;
        }

        private static string PutNew(string path, GameFile official)
        {
            var hashes = new List<string>();
            if (official != null)
            {
                if (FileCheck.Md5(path).Equals(official.Hash, StringComparison.OrdinalIgnoreCase)) return null; // старая гильза теперь и в официальном файле
                hashes.Add(official.Hash);
            }
            if (Directory.Exists(Store)) hashes.AddRange(Directory.GetFiles(Store, "*.txd").Select(Path.GetFileNameWithoutExtension));
            foreach (var hash in hashes.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var pictures = Original(path, hash);
                if (pictures == null) continue;
                DateTime? date = null;
                if (File.Exists(Saved(hash))) date = File.GetLastWriteTimeUtc(Saved(hash));
                else if (official.Date >= 0) date = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(official.Date);
                Replace(path, pictures, hash, date);
                return null;
            }
            return L.T("не нашлось исходной гильзы. Её вернёт «Починить игру»");
        }

        /// <summary>Собирает новый файл рядом, проверяет его и только потом ставит на место прежнего.</summary>
        /// <param name="md5">Какая сумма должна получиться, или null.</param>
        private static void Replace(string path, List<byte[]> pictures, string md5, DateTime? date)
        {
            var temp = path + Temp;
            try
            {
                using (var txd = new Txd(path))
                using (var to = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    txd.Write(to, Pictures, pictures);
                    to.Flush(true);
                    md5 = md5 ?? txd.Md5With(Pictures, pictures);
                }
                if (!FileCheck.Md5(temp).Equals(md5, StringComparison.OrdinalIgnoreCase) || !Same(Take(temp), pictures)) throw new IOException(L.T("файл эффектов записался с ошибкой"));
                if (date != null) File.SetLastWriteTimeUtc(temp, date.Value);
                File.SetAttributes(path, FileAttributes.Normal); // «только чтение» помешало бы заменить файл
                File.Replace(temp, path, null, true);
                if (date != null) File.SetLastWriteTimeUtc(path, date.Value);
            }
            finally { File.Delete(temp); }
        }

        /// <summary>Сохраняет картинки обычным файлом TXD.</summary>
        private static void Save(string path, List<byte[]> pictures)
        {
            var version = pictures[0].Skip(8).Take(4).ToArray();
            using (var all = new MemoryStream())
            {
                Action<int, int> header = (id, size) =>
                {
                    all.Write(BitConverter.GetBytes(id), 0, 4);
                    all.Write(BitConverter.GetBytes(size), 0, 4);
                    all.Write(version, 0, 4);
                };
                header(0x16, 16 + pictures.Sum(p => p.Length));
                header(1, 4);
                all.Write(BitConverter.GetBytes(pictures.Count), 0, 4);
                foreach (var p in pictures) all.Write(p, 0, p.Length);
                File.WriteAllBytes(path + ".tmp", all.ToArray());
            }
            if (!Same(Take(path + ".tmp"), pictures)) throw new IOException(L.T("не удалось сохранить прежнюю гильзу"));
            File.Delete(path);
            File.Move(path + ".tmp", path);
        }
    }
}
