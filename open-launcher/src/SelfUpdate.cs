// Обновление самого лаунчера. Само ничего не ставится: окно только предлагает, а решает игрок.
//   1. Лаунчер спрашивает у GitHub последний выпуск. Вход в аккаунт не нужен, о компьютере ничего не отправляется.
//   2. По кнопке новый файл скачивается рядом с программой, под именем OpenLauncher.exe.new.
//   3. Он сверяется с контрольной суммой, которую GitHub сам посчитал для этого файла.
//      Затем проверяется подпись: её может поставить только владелец ключа, даже если кто-то получил доступ к GitHub.
//   4. Прежний файл переименовывается в OpenLauncher.exe.old, новый встаёт на его место и запускается.
//   5. Когда окно новой версии открылось, прежняя закрывается, а её файл удаляется.
//      Если новая не запустилась, прежний файл возвращается на место.
// Меняется только сам exe, под каким бы именем он ни лежал. Настройки и игра не затрагиваются.
//
// Чтобы выпуск увидели, его тег должен быть вида v1.2.0, файл называться OpenLauncher.exe,
// рядом лежать подпись OpenLauncher.exe.sig из sign.cmd, а AssemblyVersion в App.cs совпадать с тегом.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace OpenLauncher
{
    /// <summary>Откуда брать выпуски. Проверки подставляют сюда свой сервер, в самой программе это всегда GitHub.</summary>
    public sealed class ReleaseSource
    {
        public string Api, Downloads, Pages;

        /// <summary>Куда разрешено обращаться. Проверяется и каждая переадресация.</summary>
        public Func<Uri, bool> Allowed;

        /// <summary>Открытые ключи, подписи которых принимаются. Пока список пуст, лаунчер не ставит никакие обновления.</summary>
        public string[] Keys = new string[0];

        public static readonly ReleaseSource GitHub = new ReleaseSource
        {
            Api = "https://api.github.com/repos/voqamu/OpenLauncher/releases/latest",
            Downloads = "https://github.com/voqamu/OpenLauncher/releases/download/",
            Pages = "https://github.com/voqamu/OpenLauncher/releases/tag/",
            // Открытый ключ печатает new-key.cmd. Он не секретный: им можно только проверить подпись, а не поставить её.
            Keys = new string[]
            {
                "wYSEFW0/cbDSXUef7OXmQYXNt+8BbaTC5RTzfzGcSdAUDR9crQ2W9oSL9bSyw2xz47HD2Gu3W1n5bIjv8X+otqEuY65Z5uZEQ5alRFEtnoKbS6ucCg/HFo+iq9bZ7ZF7yCNQtvqEeR8Ss8Ni9S8yd4ZrhmQ3ow4iho0qwcnK8FPubAdfRn9weyuRS4u8qbQtvzZB/F/QU1ieNINOxh307OjnKs/KyppHS3o4HQZCtbMDVU3ihqggQinMcPYYvedouTXCvK7kJIFXyC/58nMmEcIyFawIbPhbB7e0vVQmOFISP4ApZu04EDr6GcX4j/MHf3lfhRDXbXqldmwPV38BPo7fU1ZJiBUBXeeuwAo1k7I3PYg4VUb4mTC/42UqSy1UA+YY3FbwdMsM4D3B3hp89MWsVeFpyT5nllzInsJ50pAaKmQ8smGuojuTGRIGpoi97Nz4yJBlGvN3llsaiSQaM1LxlQrxUcpWhHaW1YEII0Q23AQFsFMHflIR9dNqK4wd"
            },
            // Сами файлы GitHub отдаёт с адресов на githubusercontent.com.
            Allowed = u => u.Scheme == "https" && u.IsDefaultPort &&
                (u.Host == "api.github.com" || u.Host == "github.com" || u.Host.EndsWith(".githubusercontent.com", StringComparison.Ordinal))
        };
    }

    public sealed class LauncherRelease
    {
        public Version Version;
        public string Url, SignatureUrl, Page, Sha256;
        public long Size;
    }

    public static class SelfUpdate
    {
        public const string AssetName = "OpenLauncher.exe", SignatureName = AssetName + ".sig";

        /// <summary>С этим параметром прежняя версия запускает новую. Вторым идёт имя сигнала «окно открылось».</summary>
        public const string Flag = "--updated";

        private const long MaxSize = 50000000;
        private static readonly Regex TagRule = new Regex(@"\Av?(\d{1,5})\.(\d{1,5})(?:\.(\d{1,5}))?\z");
        private static readonly Regex DigestRule = new Regex(@"\Asha256:([0-9a-fA-F]{64})\z");
        private static readonly Regex SignalRule = new Regex(@"\A[0-9a-f]{32}\z");

        /// <summary>Версия без четвёртого числа: 1.1.0.</summary>
        public static Version Short(Version v) { return new Version(v.Major, v.Minor, Math.Max(v.Build, 0)); }

        // ---------- Поиск ----------

        /// <summary>Выпуск новее текущего или null.</summary>
        public static async Task<LauncherRelease> FindAsync(ReleaseSource source, Version current)
        {
            return Parse(await Net.GetAsync(source.Api, source.Allowed).ConfigureAwait(false), source, current);
        }

        internal static LauncherRelease Parse(string json, ReleaseSource source, Version current)
        {
            var root = Json.Parse(json);
            if (root == null) throw new FormatException(L.T("GitHub прислал непонятный ответ"));
            if (IsTrue(root, "draft") || IsTrue(root, "prerelease")) return null;
            var tag = FileCheck.Text(root, "tag_name") ?? "";
            var m = TagRule.Match(tag);
            if (!m.Success) throw new FormatException(L.T("не удалось понять номер последнего выпуска"));
            var version = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0);
            if (version <= Short(current)) return null;

            object list;
            root.TryGetValue("assets", out list);
            var assets = (list as object[] ?? new object[0]).OfType<Dictionary<string, object>>().ToList();
            var asset = assets.FirstOrDefault(a => FileCheck.Text(a, "name") == AssetName);
            if (asset == null) throw new FormatException(L.T("в последнем выпуске нет файла ") + AssetName);
            if (!assets.Any(a => FileCheck.Text(a, "name") == SignatureName)) throw new FormatException(L.T("последний выпуск не подписан"));
            var digest = DigestRule.Match(FileCheck.Text(asset, "digest") ?? "");
            if (!digest.Success) throw new FormatException(L.T("у файла в последнем выпуске нет контрольной суммы"));
            object size;
            asset.TryGetValue("size", out size);
            if (!(size is int) || (int)size <= 0 || (int)size > MaxSize) throw new FormatException(L.T("у файла в последнем выпуске странный размер"));
            // Адрес собирается здесь, а не берётся из ответа: так файл может прийти только из выпусков этого репозитория.
            return new LauncherRelease { Version = version, Url = source.Downloads + tag + "/" + AssetName, SignatureUrl = source.Downloads + tag + "/" + SignatureName, Page = source.Pages + tag, Sha256 = digest.Groups[1].Value, Size = (int)size };
        }

        private static bool IsTrue(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) && v is bool && (bool)v;
        }

        // ---------- Загрузка ----------

        private static string NewFile(string exe) { return exe + ".new"; }
        internal static string OldFile(string exe) { return exe + ".old"; }

        /// <summary>Проверяет, что в папку лаунчера можно писать. Если нельзя, будет ошибка, и ничего не изменится.</summary>
        public static void CheckFolder(string exe)
        {
            using (new FileStream(NewFile(exe), FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
        }

        /// <summary>Скачивает новую версию и проверяет её. Файл, который не прошёл проверку, удаляется.</summary>
        public static async Task DownloadAsync(ReleaseSource source, LauncherRelease release, string exe)
        {
            var file = NewFile(exe);
            var ready = false;
            try
            {
                var signature = await Net.GetAsync(release.SignatureUrl, source.Allowed).ConfigureAwait(false);
                await Net.DownloadAsync(release.Url, file, release.Size, n => { }, false, source.Allowed).ConfigureAwait(false);
                if (!ModernCore.Sha256(file).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase)) throw new IOException(L.T("скачанный файл не совпал с контрольной суммой"));
                if (!Signed(File.ReadAllBytes(file), signature, source.Keys)) throw new IOException(L.T("подпись новой версии не подошла, поэтому ставить её нельзя"));
                // Подписан сам файл, а номер версии внутри него: старый подписанный выпуск под видом нового тоже не пройдёт.
                // Иначе лаунчер после обновления предлагал бы ту же версию снова и снова.
                if (VersionOf(file) != release.Version) throw new IOException(L.T("в выпуске лежит файл другой версии"));
                ready = true;
            }
            finally { if (!ready) TryDelete(file); }
        }

        /// <summary>
        /// Подходит ли подпись хотя бы к одному из ключей. В файле подписи может быть несколько строк, по одной на ключ:
        /// так при смене ключа выпуск примут и старые лаунчеры, и новые.
        /// </summary>
        internal static bool Signed(byte[] data, string signature, string[] keys)
        {
            foreach (var line in signature.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Take(10))
                foreach (var key in keys)
                    try
                    {
                        using (var rsa = new RSACng())
                        {
                            rsa.ImportParameters(new RSAParameters { Modulus = Convert.FromBase64String(key), Exponent = new byte[] { 1, 0, 1 } });
                            if (rsa.VerifyData(data, Convert.FromBase64String(line), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) return true;
                        }
                    }
                    catch (FormatException) { } // не подпись, а что-то другое
                    catch (CryptographicException) { }
            return false;
        }

        /// <summary>Версия программы в файле. Сам файл при этом не запускается.</summary>
        private static Version VersionOf(string file)
        {
            try { return Short(AssemblyName.GetAssemblyName(file).Version); }
            catch (BadImageFormatException) { throw new IOException(L.T("скачанный файл не похож на лаунчер")); }
        }

        // ---------- Замена ----------

        /// <summary>
        /// Ставит скачанный файл и ждёт, пока откроется окно новой версии. После этого текущую нужно закрыть.
        /// При любой ошибке прежний файл возвращается на место.
        /// </summary>
        public static void Replace(string exe, LauncherRelease release, TimeSpan patience)
        {
            string fresh = NewFile(exe), old = OldFile(exe);
            try
            {
                if (File.Exists(exe) && VersionOf(exe) >= release.Version) throw new IOException(L.T("лаунчер уже обновлён, закройте его и откройте снова"));
                Delete(old); // мог остаться от прошлого раза
                File.Move(exe, old); // работающую программу нельзя перезаписать, но можно переименовать
            }
            catch (Exception)
            {
                TryDelete(fresh);
                throw;
            }
            try
            {
                File.Move(fresh, exe);
                StartAndWait(exe, patience);
            }
            catch (Exception e)
            {
                try { Restore(exe); }
                catch (Exception) { throw new IOException(L.T("не получилось вернуть прежний файл. Он лежит рядом под именем ") + Path.GetFileName(old) + L.T(", уберите из имени .old"), e); }
                throw;
            }
        }

        private static void Restore(string exe)
        {
            var fresh = NewFile(exe);
            for (var i = 0; ; i++)
                try
                {
                    // Антивирус мог убрать новый файл или ещё держать его. Переименовать занятый файл можно и тогда, когда удалить нельзя.
                    if (File.Exists(exe))
                    {
                        TryDelete(fresh);
                        File.Move(exe, fresh);
                    }
                    File.Move(OldFile(exe), exe);
                    break;
                }
                catch (Exception)
                {
                    if (i == 10) throw;
                    Thread.Sleep(300);
                }
            TryDelete(fresh);
        }

        private static void StartAndWait(string exe, TimeSpan patience)
        {
            var name = Guid.NewGuid().ToString("N");
            using (var opened = new EventWaitHandle(false, EventResetMode.ManualReset, SignalName(name)))
            using (var p = Process.Start(new ProcessStartInfo(exe, Flag + " " + name) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) }))
            {
                var watch = Stopwatch.StartNew();
                while (!opened.WaitOne(200))
                {
                    if (p.HasExited)
                    {
                        if (opened.WaitOne(0)) return; // открылась, и её сразу закрыли
                        throw new IOException(L.T("новая версия не запустилась"));
                    }
                    if (watch.Elapsed < patience) continue;
                    try { p.Kill(); p.WaitForExit(5000); }
                    catch (InvalidOperationException) { } // успела закрыться сама
                    catch (System.ComponentModel.Win32Exception) { }
                    throw new IOException(L.T("новая версия не открылась вовремя"));
                }
            }
        }

        private static string SignalName(string name) { return @"Local\OpenLauncher-updated-" + name; }

        // ---------- Новая версия ----------

        /// <summary>Сообщает прежней версии, что окно открылось. При обычном запуске ничего не делает.</summary>
        public static void TellOpened(string[] args)
        {
            if (args.Length != 2 || args[0] != Flag || !SignalRule.IsMatch(args[1])) return;
            EventWaitHandle opened;
            if (!EventWaitHandle.TryOpenExisting(SignalName(args[1]), out opened)) return; // прежняя версия уже не ждёт
            using (opened) opened.Set();
        }

        /// <summary>Удаляет файл прежней версии. Сразу после обновления она ещё закрывается, поэтому попыток несколько.</summary>
        public static async Task CleanUpAsync(string exe, int attempts)
        {
            var old = OldFile(exe);
            for (var i = 0; i < attempts && File.Exists(old) && !TryDelete(old); i++) await Task.Delay(500).ConfigureAwait(false);
        }

        private static void Delete(string file)
        {
            if (!File.Exists(file)) return;
            File.SetAttributes(file, FileAttributes.Normal);
            File.Delete(file);
        }

        private static bool TryDelete(string file)
        {
            try { Delete(file); return true; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; } // так Windows отвечает и на удаление работающей программы
        }
    }
}
