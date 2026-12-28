// Что именно изменит обновление или починка: какие файлы новые, какие заменятся, какие останутся. Окно в UpdateFilesView.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenLauncher
{
    public enum ChangeKind { New, Missing, Changed, Own, Kept }

    public sealed class FileChange
    {
        public string Target;
        public ChangeKind Kind;
        /// <summary>Размер сейчас или -1, если файла нет.</summary>
        public long OldSize;
        public long NewSize;
        /// <summary>Когда Arizona изменила файл. null, если в списке этого нет или стоит дата-заглушка.</summary>
        public DateTime? Date;

        /// <summary>«120 МБ → 134 МБ», а если размер почти не изменился, то просто «134 МБ».</summary>
        public string SizeText
        {
            get
            {
                string before = OldSize < 0 ? "" : UpdateFiles.Size(OldSize), after = UpdateFiles.Size(NewSize);
                if (Kind == ChangeKind.Kept) return before;
                return before == "" || before == after ? after : before + " → " + after;
            }
        }
    }

    public static class UpdateFiles
    {
        /// <summary>1 января 2020 года. Стоит в списке Arizona почти у всех файлов вместо настоящей даты, поэтому не показывается.</summary>
        private const long NoDate = 1577836800;

        /// <summary>Все файлы плана по порядку показа. Размеры берутся из папки игры, поэтому вызывать до установки.</summary>
        /// <param name="repair">Починка: отсутствующие файлы не новые, их просто не хватает.</param>
        public static List<FileChange> Of(UpdatePlan plan, string game, bool repair)
        {
            var own = new HashSet<GameFile>(plan.Own);
            var lost = new HashSet<GameFile>(plan.Lost);
            var all = new List<FileChange>();
            foreach (var f in plan.Download)
            {
                var size = Length(game, f);
                all.Add(Change(f, size, own.Contains(f) ? ChangeKind.Own : size >= 0 ? ChangeKind.Changed : repair || lost.Contains(f) ? ChangeKind.Missing : ChangeKind.New));
            }
            all.AddRange(plan.KeptFiles.Concat(plan.Replaced).Select(f => Change(f, Length(game, f), ChangeKind.Kept)));
            return all.OrderBy(c => c.Kind).ThenBy(c => c.Target, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <param name="kind">null, если нужны все.</param>
        /// <param name="search">Часть пути. Косая черта подходит любая.</param>
        public static List<FileChange> Find(IEnumerable<FileChange> all, ChangeKind? kind, string search)
        {
            var part = (search ?? "").Trim().Replace('/', '\\');
            return all.Where(c => (kind == null || c.Kind == kind) && c.Target.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        }

        public static string Size(long bytes)
        {
            return bytes < 1000000 ? (bytes + 999) / 1000 + L.T(" КБ") : (bytes + 999999) / 1000000 + L.T(" МБ");
        }

        private static FileChange Change(GameFile f, long size, ChangeKind kind)
        {
            return new FileChange { Target = f.Target, Kind = kind, OldSize = size, NewSize = f.Size, Date = f.Date > 0 && f.Date != NoDate ? new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(f.Date).ToLocalTime() : (DateTime?)null };
        }

        private static long Length(string game, GameFile f)
        {
            var info = new FileInfo(Path.Combine(game, f.Target));
            return info.Exists ? info.Length : -1;
        }
    }
}
