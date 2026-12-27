// Наборы скриптов: какие скрипты включать и выключать вместе. И память о том, как было до изменений.
//   1. Набор это название и имена файлов. Сами скрипты он не хранит и не копирует: включение и выключение, как и у одного скрипта,
//      только добавляет к имени файла .disabled или убирает его, см. Mods.cs.
//   2. Перед первым изменением запоминается, какие скрипты включены. Следующие изменения эту запись не трогают,
//      пока игра с ними не поработает и не закроется как обычно. Поэтому «Вернуть как было» возвращает к тому, что работало,
//      даже если после вылета игрок успел попробовать что-то ещё.
// Всё лежит в script-sets.json рядом с лаунчером, отдельно для каждой папки игры.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace OpenLauncher
{
    public sealed class ScriptSet
    {
        public const int MaxName = 40;

        public string Name { get; set; }
        /// <summary>Имена файлов без .disabled. Удалённый скрипт остаётся в списке: вернётся файл, вернётся и он.</summary>
        public List<string> Files { get; set; }

        /// <summary>Скрипты набора, которые сейчас есть в папке.</summary>
        public List<ModFile> In(IEnumerable<ModFile> mods) { return mods.Where(m => ScriptSets.Has(Files, m.FileName)).ToList(); }
    }

    /// <summary>Какие скрипты были включены и выключены.</summary>
    public sealed class ScriptState
    {
        public long SavedTicks { get; set; }
        public List<string> On { get; set; }
        public List<string> Off { get; set; }

        public DateTime Saved { get { return new DateTime(SavedTicks, DateTimeKind.Utc); } }
    }

    /// <summary>Что лаунчер помнит о скриптах одной папки игры.</summary>
    public sealed class GameScripts
    {
        /// <summary>Папка игры в том же виде, что и в настройках, см. Portable.ToSaved.</summary>
        public string Game { get; set; }
        /// <summary>Лёгкая сборка, к которой относится запись: папка игры у них общая. null, если сборка в этой папке одна.</summary>
        public string Build { get; set; }
        public List<ScriptSet> Sets { get; set; }
        /// <summary>Как было до изменений. null, если лаунчер ещё ничего не менял.</summary>
        public ScriptState Before { get; set; }
        public long ChangedTicks { get; set; }
        /// <summary>Игра с последними изменениями уже поработала: при следующем изменении запомнится новое состояние.</summary>
        public bool Worked { get; set; }
    }

    /// <summary>Что нужно поменять, чтобы стало как было.</summary>
    public sealed class RestorePlan
    {
        public List<ModFile> Enable = new List<ModFile>(), Disable = new List<ModFile>();
        /// <summary>Были включены, но файлов больше нет.</summary>
        public List<string> Lost = new List<string>();
        public DateTime Saved;

        public bool IsEmpty { get { return Enable.Count + Disable.Count == 0; } }
    }

    public static class ScriptSets
    {
        public const string FileName = "script-sets.json";
        private static readonly object Gate = new object(); // «игра поработала» записывается не из потока окна

        internal static bool Has(IEnumerable<string> names, string name) { return names.Contains(name, StringComparer.OrdinalIgnoreCase); }

        // ---------- Файл ----------

        /// <summary>Запись о папке игры. Если её нет, пустая. Ошибку чтения не прячет: иначе наборы затёрлись бы пустым списком.</summary>
        public static GameScripts Load(string launcher, string game)
        {
            lock (Gate) return Of(ReadAll(launcher), Portable.ToSaved(game, launcher), launcher);
        }

        /// <summary>Меняет запись о папке игры и сохраняет файл. Записи о других папках остаются.</summary>
        public static GameScripts Update(string launcher, string game, Action<GameScripts> change)
        {
            lock (Gate)
            {
                var all = ReadAll(launcher);
                var one = Of(all, Portable.ToSaved(game, launcher), launcher);
                if (!all.Contains(one)) all.Add(one);
                change(one);
                SmallFile.Write(Path.Combine(launcher, FileName), new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(all));
                return one;
            }
        }

        private static GameScripts Of(List<GameScripts> all, string saved, string launcher)
        {
            var build = Builds.ActiveId(launcher, saved);
            return all.FirstOrDefault(g => saved.Equals(g.Game, StringComparison.OrdinalIgnoreCase) && g.Build == build) ?? new GameScripts { Game = saved, Build = build, Sets = new List<ScriptSet>() };
        }

        /// <summary>Игра обзавелась лёгкими сборками: всё, что было записано о её скриптах, относится к нынешней.</summary>
        /// <param name="copy">Новая сборка с теми же скриптами, ей достаются такие же наборы. null, если её скрипты другие.</param>
        public static void Attach(string launcher, string game, string id, string copy)
        {
            lock (Gate)
            {
                var saved = Portable.ToSaved(game, launcher);
                var all = ReadAll(launcher);
                var mine = all.Where(g => saved.Equals(g.Game, StringComparison.OrdinalIgnoreCase)).ToList();
                if (!mine.Any(g => g.Build == id)) foreach (var g in mine.Where(g => g.Build == null).Take(1)) g.Build = id;
                var from = mine.FirstOrDefault(g => g.Build == id);
                if (copy != null && from != null) all.Add(new GameScripts { Game = saved, Build = copy, Sets = from.Sets });
                if (from != null) SmallFile.Write(Path.Combine(launcher, FileName), new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(all));
            }
        }

        private static List<GameScripts> ReadAll(string launcher)
        {
            var path = Path.Combine(launcher, FileName);
            if (!File.Exists(path)) return new List<GameScripts>();
            var text = File.ReadAllText(path);
            List<GameScripts> all = null;
            try { all = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<List<GameScripts>>(text); }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            if (all == null)
            {
                File.Copy(path, path + ".bad", true); // испорчен: копия остаётся, начинаем заново
                return new List<GameScripts>();
            }
            all.RemoveAll(g => g == null || g.Game == null);
            foreach (var g in all)
            {
                g.Sets = (g.Sets ?? new List<ScriptSet>()).Where(s => s != null && !string.IsNullOrWhiteSpace(s.Name) && s.Files != null).ToList();
                foreach (var s in g.Sets) s.Files.RemoveAll(f => f == null);
                if (g.Before != null && (g.Before.On == null || g.Before.Off == null || g.Before.SavedTicks <= 0 || g.Before.SavedTicks > DateTime.MaxValue.Ticks)) g.Before = null;
            }
            return all;
        }

        // ---------- Наборы ----------

        /// <summary>Почему набор с таким названием сохранить нельзя. null, если можно.</summary>
        /// <param name="old">Набор, который меняют, или null, если он новый.</param>
        public static string Problem(IEnumerable<ScriptSet> sets, string name, ScriptSet old)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return L.T("Введите название.");
            if (name.Length > ScriptSet.MaxName) return L.T("Название длиннее ") + ScriptSet.MaxName + L.T(" символов.");
            return sets.Any(s => (old == null || s.Name != old.Name) && s.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)) ? L.T("Набор с таким названием уже есть.") : null;
        }

        /// <summary>
        /// Какие файлы переименовать, чтобы скрипты стали включены или выключены.
        /// Если один скрипт лежит и включённым, и выключенным, он считается включённым, вторая копия не трогается.
        /// </summary>
        public static List<ModFile> ToSwitch(IEnumerable<ModFile> mods, bool enabled)
        {
            return mods.GroupBy(m => m.FileName, StringComparer.OrdinalIgnoreCase).Where(g => g.Any(m => m.Enabled) != enabled)
                .Select(g => g.First(m => m.Enabled != enabled)).ToList();
        }

        // ---------- Как было ----------

        /// <summary>Вызывается перед каждым изменением скриптов.</summary>
        /// <param name="mods">Скрипты, как они есть до изменения.</param>
        public static void Remember(string launcher, string game, IEnumerable<ModFile> mods)
        {
            var on = mods.Where(m => m.Enabled).Select(m => m.FileName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var off = mods.Select(m => m.FileName).Distinct(StringComparer.OrdinalIgnoreCase).Where(n => !Has(on, n)).ToList();
            Update(launcher, game, g =>
            {
                var now = DateTime.UtcNow.Ticks;
                if (g.Before == null || g.Worked) g.Before = new ScriptState { SavedTicks = now, On = on, Off = off };
                g.Worked = false;
                g.ChangedTicks = now;
            });
        }

        /// <summary>Игра поработала и закрылась как обычно. Если скрипты с её запуска не менялись, нынешнее состояние считается рабочим.</summary>
        public static void MarkWorked(string launcher, string game, DateTime started)
        {
            try
            {
                var known = Load(launcher, game);
                if (known.Before == null || known.Worked || known.ChangedTicks >= started.Ticks) return;
                Update(launcher, game, g => g.Worked = true);
            }
            catch (IOException) { } // останется прежняя запись, она тоже рабочая
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>Чем нынешние скрипты отличаются от запомненных. Скрипт, добавленный позже, выключается, но не удаляется.</summary>
        public static RestorePlan Plan(GameScripts known, IEnumerable<ModFile> mods)
        {
            var plan = new RestorePlan();
            if (known.Before == null) return plan;
            var all = mods.ToList();
            plan.Saved = known.Before.Saved;
            plan.Enable = ToSwitch(all.Where(m => Has(known.Before.On, m.FileName)), true);
            plan.Disable = ToSwitch(all.Where(m => !Has(known.Before.On, m.FileName)), false);
            plan.Lost = known.Before.On.Where(n => !all.Any(m => m.FileName.Equals(n, StringComparison.OrdinalIgnoreCase))).ToList();
            return plan;
        }

        /// <summary>Можно ли вернуть скрипты этой игры как было. При любой ошибке нет: кнопка только подсказка.</summary>
        public static bool CanRestore(string launcher, string game)
        {
            try { return game != null && !Plan(Load(launcher, game), Mods.Find(Mods.FolderOf(game))).IsEmpty; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}