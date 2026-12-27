// Портативный режим: лаунчер и игра лежат в одной папке и запускаются с любого диска и компьютера.
//   1. Игра ищется в папке game рядом с лаунчером.
//   2. Выбранная вручную папка запоминается без буквы диска, если игра на том же диске, что и лаунчер.
//   3. Вместо «Документов» такая игра пишет в папку profile рядом с лаунчером.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Win32;

namespace OpenLauncher
{
    public static class Portable
    {
        public const string GameFolderName = "game", ProfileFolder = "profile";

        // ---------- Папка с игрой ----------

        /// <summary>Где рядом с лаунчером может лежать игра.</summary>
        public static IEnumerable<string> GamePlaces(Project project, string launcher)
        {
            var own = Path.Combine(launcher, GameFolderName);
            yield return Path.Combine(own, project.Id);
            yield return Path.Combine(own, "bin", project.Id);
            // Прямо в game без подпапки может лежать только Arizona, иначе Rodina запустила бы чужую игру.
            if (project == Project.All[0]) yield return own;
        }

        /// <summary>
        /// Как записать папку в настройки: внутри папки лаунчера «game\arizona»,
        /// на том же диске «\Games\Arizona», на другом диске полный путь.
        /// </summary>
        public static string ToSaved(string game, string launcher)
        {
            game = Path.GetFullPath(game).TrimEnd('\\') + "\\";
            launcher = Path.GetFullPath(launcher).TrimEnd('\\') + "\\";
            if (game.StartsWith(launcher, StringComparison.OrdinalIgnoreCase))
            {
                var inside = game.Substring(launcher.Length).TrimEnd('\\');
                return inside.Length == 0 ? "." : inside;
            }
            var drive = Path.GetPathRoot(launcher);
            return game.StartsWith(drive, StringComparison.OrdinalIgnoreCase)
                ? "\\" + game.Substring(drive.Length).Trim('\\')
                : game.TrimEnd('\\');
        }

        /// <summary>Полный путь к игре на этом компьютере или null, если её там нет.</summary>
        public static string FromSaved(string saved, string launcher) { return FromSaved(saved, launcher, Launch.HasGame); }

        /// <param name="fits">Как узнать нужную папку.</param>
        public static string FromSaved(string saved, string launcher, Func<string, bool> fits)
        {
            if (string.IsNullOrWhiteSpace(saved)) return null;
            try
            {
                if (saved[0] != '\\' || saved.StartsWith("\\\\")) // полный путь или путь от папки лаунчера
                {
                    var folder = Path.GetFullPath(Path.Combine(launcher, saved));
                    return fits(folder) ? folder : null;
                }
                // Путь без буквы диска: сначала диск лаунчера, потом остальные.
                var roots = new[] { Path.GetPathRoot(Path.GetFullPath(launcher)) }
                    .Concat(DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.RootDirectory.FullName));
                return roots.Select(r => Path.Combine(r, saved.TrimStart('\\'))).FirstOrDefault(fits);
            }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (PathTooLongException) { return null; }
        }

        /// <summary>Лежит ли игра внутри папки лаунчера: такую папку можно носить с собой целиком.</summary>
        public static bool IsBeside(string game, string launcher)
        {
            return game != null && !Path.IsPathRooted(ToSaved(game, launcher));
        }

        // ---------- Свои «Документы» ----------
        //
        // Игра спрашивает папку «Документы» у Windows, а Windows берёт её из реестра: %USERPROFILE%\Documents.
        // Если запустить игру с другим значением USERPROFILE, «Документы» и AppData для неё окажутся в папке profile.
        // Меняется это только для самой игры: ни реестр, ни другие программы не затрагиваются.

        private const string UserFiles = "GTA San Andreas User Files", UserProfile = "%USERPROFILE%";

        /// <summary>Переменные, с которыми запускается портативная игра.</summary>
        public static Dictionary<string, string> Variables(string launcher)
        {
            var profile = Profile(launcher);
            return new Dictionary<string, string>
            {
                { "USERPROFILE", profile },
                { "APPDATA", Path.Combine(profile, @"AppData\Roaming") },
                { "LOCALAPPDATA", Path.Combine(profile, @"AppData\Local") }
            };
        }

        /// <summary>Почему на этом компьютере подменить «Документы» нельзя. null, если можно.</summary>
        public static string WhyNot(string launcher, string registered)
        {
            if (DocumentsIn(launcher, registered) == null) return L.T("«Документы» на этом компьютере перенесены в другую папку, например в OneDrive");
            // Игра старая и понимает только буквы из языка системы.
            var profile = Profile(launcher);
            if (Encoding.Default.GetString(Encoding.Default.GetBytes(profile)) != profile) return L.T("в пути к лаунчеру есть буквы, которых нет в языке системы");
            return null;
        }

        /// <summary>Как «Документы» записаны в реестре, обычно %USERPROFILE%\Documents.</summary>
        public static string RegisteredDocuments()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders"))
                return key == null ? null : key.GetValue("Personal", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
        }

        /// <summary>Где окажутся «Документы» портативной игры.</summary>
        public static string DocumentsIn(string launcher, string registered)
        {
            registered = registered ?? UserProfile + @"\Documents";
            if (!registered.StartsWith(UserProfile + "\\", StringComparison.OrdinalIgnoreCase)) return null;
            var inside = registered.Substring(UserProfile.Length).Trim('\\');
            return inside.Length == 0 || inside.Contains("%") ? null : Path.Combine(Profile(launcher), inside);
        }

        /// <summary>
        /// Создаёт папку profile и при первом запуске копирует туда настройки игры из обычных «Документов».
        /// Оригиналы остаются на месте. Уже существующие портативные настройки не заменяются.
        /// </summary>
        public static void Prepare(Project project, string launcher, string registered, string documents)
        {
            var own = DocumentsIn(launcher, registered);
            Directory.CreateDirectory(own);
            foreach (var v in Variables(launcher).Values) Directory.CreateDirectory(v);
            foreach (var file in new[] { project.Id + ".set", @"SAMP\sa-mp.cfg" })
            {
                string from = Path.Combine(documents, UserFiles, file), to = Path.Combine(own, UserFiles, file);
                if (File.Exists(to) || !File.Exists(from)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                File.Copy(from, to);
            }
        }

        private static string Profile(string launcher)
        {
            return Path.Combine(Path.GetFullPath(launcher), ProfileFolder);
        }
    }
}