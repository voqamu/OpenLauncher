// Скрипты MoonLoader: список, включение и выключение, добавление, удаление.
// Выключенный скрипт остаётся на месте, к имени файла добавляется .disabled, и MoonLoader его не видит.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.VisualBasic.FileIO;

namespace OpenLauncher
{
    public sealed class ModFile : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        public string FullPath { get; set; }
        /// <summary>Имя файла без окончания .disabled.</summary>
        public string FileName { get; set; }
        public bool Enabled { get; set; }

        /// <summary>Просит окно заново показать, включён ли скрипт на самом деле.</summary>
        public void NotifyEnabled() { Notify("Enabled"); }

        public void Notify(string property)
        {
            if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(property));
        }

        public string Title { get; set; }
        public string Version { get; set; }
        public string Author { get; set; }
        public string Description { get; set; }
        /// <summary>Скрипт скомпилирован: посмотреть, что он делает, нельзя.</summary>
        public bool Compiled { get; set; }
        /// <summary>Библиотеки, без которых скрипт не запустится, и те, без которых он обойдётся.</summary>
        public List<string> Missing { get; set; }
        public List<string> MissingOptional { get; set; }
        /// <summary>Скрипты, которые этот вызывает через import, и те из них, которых нет или которые выключены.</summary>
        public List<string> Imports { get; set; }
        public List<string> MissingImports { get; set; }
        /// <summary>Что перечислил автор в script_dependencies, и чего из этого точно нет.</summary>
        public List<string> Dependencies { get; set; }
        public List<string> MissingPrograms { get; set; }
        /// <summary>Нужная версия MoonLoader, если установленная старше, иначе 0.</summary>
        public int NeedsMoonLoader { get; set; }
        public int MoonLoaderVersion { get; set; }

        /// <summary>Скрипту чего-то не хватает для работы.</summary>
        public bool HasProblem { get { return MissingText.Length > 0; } }

        // Готовые подписи для окна.
        public string Details
        {
            get
            {
                var parts = new[] { FileName, Version.Length > 0 ? L.T("версия ") + Version : "", Author, Compiled ? L.T("скомпилирован, код и библиотеки не проверить") : "" };
                return string.Join("  ·  ", parts.Where(p => p.Length > 0));
            }
        }
        public string MissingText
        {
            get
            {
                return string.Join("\n", new[]
                {
                    Missing.Count == 0 ? "" : L.T("Не запустится, не хватает: ") + string.Join(", ", Missing),
                    NeedsMoonLoader == 0 ? "" : L.T("Не запустится, нужен MoonLoader ") + NeedsMoonLoader.ToString("000") + L.T(" или новее, у вас ") + MoonLoaderVersion.ToString("000"),
                    MissingImports.Count == 0 ? "" : L.T("Может не заработать, нужен другой скрипт: ") + string.Join(", ", MissingImports),
                    MissingPrograms.Count == 0 ? "" : L.T("Может не заработать, в игре нет: ") + string.Join(", ", MissingPrograms)
                }.Where(t => t.Length > 0));
            }
        }
        public string DependsText { get { return Dependencies.Count == 0 ? "" : L.T("Автор указал, что нужно: ") + string.Join(", ", Dependencies); } }
        public string OptionalText { get { return MissingOptional.Count == 0 ? "" : L.T("Может работать не полностью, нет: ") + string.Join(", ", MissingOptional); } }
        public string Hint { get { return Description.Length > 0 ? Description : null; } }
        public string SwitchName { get { return L.T("Включить ") + Title; } }
        public string DeleteName { get { return L.T("Удалить ") + Title; } }
    }

    public static class Mods
    {
        public const string FolderName = "moonloader";
        public const string Disabled = ".disabled";
        private static readonly string[] Extensions = { ".lua", ".luac" };

        public static string FolderOf(string gameFolder)
        {
            return Path.Combine(gameFolder, FolderName);
        }

        /// <summary>Скрипты из самой папки moonloader. Библиотеки во вложенных папках не показываются.</summary>
        public static List<ModFile> Find(string folder)
        {
            if (!Directory.Exists(folder)) return new List<ModFile>();
            return Directory.GetFiles(folder).Select(f => Read(f, folder)).Where(m => m != null)
                .OrderBy(m => m.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(m => m.FileName, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static ModFile Read(string path, string folder)
        {
            var name = Path.GetFileName(path);
            var enabled = !name.EndsWith(Disabled, StringComparison.OrdinalIgnoreCase);
            if (!enabled) name = name.Substring(0, name.Length - Disabled.Length);
            if (!IsScript(name)) return null;

            var bytes = ReadShared(path);
            var compiled = bytes.Length > 2 && bytes[0] == 0x1B && bytes[1] == 'L'; // LuaJIT и обычный Lua
            var text = compiled ? "" : Decode(bytes);
            var title = Field(text, "name");
            var needs = Libraries.Parse(text);
            var game = Path.GetDirectoryName(folder);
            var installed = needs.MoonLoader == 0 ? 0 : MoonLoader.VersionOf(game);
            return new ModFile
            {
                Imports = needs.Imports, MissingImports = ImportProblems(needs.Imports, folder),
                Dependencies = needs.Dependencies, MissingPrograms = needs.Dependencies.Where(d => Libraries.HasProgram(d, game) == false).ToList(),
                NeedsMoonLoader = installed > 0 && needs.MoonLoader > installed ? needs.MoonLoader : 0, MoonLoaderVersion = installed,
                Missing = needs.Needed.Where(n => !Libraries.Exists(n, folder)).ToList(),
                MissingOptional = needs.Optional.Where(n => !Libraries.Exists(n, folder)).ToList(),
                FullPath = path, FileName = name, Enabled = enabled, Compiled = compiled,
                Title = title.Length > 0 ? title : Path.GetFileNameWithoutExtension(name),
                Version = Field(text, "version"), Author = Field(text, "authors?"), Description = Field(text, "description")
            };
        }

        private static List<string> ImportProblems(List<string> imports, string folder)
        {
            return imports.Select(i => Libraries.ImportProblem(i, folder)).Where(i => i != null).ToList();
        }

        /// <summary>После включения или выключения скрипта проверяет заново те, которым он нужен.</summary>
        public static void RecheckImports(IEnumerable<ModFile> mods, string folder)
        {
            foreach (var m in mods.Where(m => m.Imports.Count > 0))
            {
                m.MissingImports = ImportProblems(m.Imports, folder);
                m.Notify("MissingText");
            }
        }

        private static bool IsScript(string name)
        {
            return Extensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);
        }

        private static byte[] ReadShared(string path)
        {
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var m = new MemoryStream())
            {
                f.CopyTo(m);
                return m.ToArray();
            }
        }

        internal static string ReadText(string path) { return Decode(ReadShared(path)); }

        /// <summary>Скрипты для SA-MP бывают и в UTF-8, и в Windows-1251.</summary>
        internal static string Decode(byte[] bytes)
        {
            try { return new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException) { return Encoding.GetEncoding(1251).GetString(bytes); }
        }

        /// <summary>Достаёт значение из строки вида script_name("Название").</summary>
        private static string Field(string text, string field)
        {
            var m = Regex.Match(text, @"^[ \t\uFEFF]*script_" + field + @"[ \t]*\(?[ \t]*(['""])(.*?)\1", RegexOptions.Multiline);
            var value = Regex.Replace(m.Groups[2].Value, @"\{[0-9A-Fa-f]{6}\}", "").Trim(); // без цветовых кодов SA-MP
            return value.Length > 200 ? value.Substring(0, 200) + "…" : value;
        }

        public static void SetEnabled(ModFile mod, bool enabled)
        {
            var target = Path.Combine(Path.GetDirectoryName(mod.FullPath), mod.FileName + (enabled ? "" : Disabled));
            if (string.Equals(target, mod.FullPath, StringComparison.OrdinalIgnoreCase)) return;
            if (File.Exists(target)) throw new IOException(L.T("файл ") + Path.GetFileName(target) + L.T(" уже есть, уберите один из двух"));
            File.Move(mod.FullPath, target);
            mod.FullPath = target;
            mod.Enabled = enabled;
        }

        /// <summary>Есть ли уже скрипт с таким именем файла, включённый или выключенный.</summary>
        public static ModFile Existing(string source, string folder)
        {
            return Find(folder).FirstOrDefault(m => m.FileName.Equals(Path.GetFileName(source), StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Копирует скрипт в moonloader. Если такой уже есть, прежний уходит в корзину,
        /// а новый остаётся включённым или выключенным, как был прежний.
        /// </summary>
        public static void Add(string source, string folder, Action<string> recycle)
        {
            if (!IsScript(source)) throw new ArgumentException(L.T("подходят только файлы .lua и .luac"));
            if (string.Equals(Path.GetDirectoryName(Path.GetFullPath(source)), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(L.T("этот скрипт уже лежит в папке ") + FolderName);
            var old = Existing(source, folder);
            var target = old != null ? old.FullPath : Path.Combine(folder, Path.GetFileName(source));
            var temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
            File.Copy(source, temp); // сначала копия: если она не удастся, прежний скрипт останется
            try
            {
                if (old != null) recycle(old.FullPath);
                File.Move(temp, target);
            }
            finally { File.Delete(temp); }
        }

        public static void Recycle(string path)
        {
            FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
        }
    }
}
