// Заглушка вместо игры: записывает свои параметры, папку, загруженные из preloading_plugins DLL,
// где для неё «Документы» и AppData, и сразу закрывается.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

static class FakeGame
{
    static void Main(string[] args)
    {
        var folder = AppDomain.CurrentDomain.BaseDirectory;
        var dlls = Process.GetCurrentProcess().Modules.Cast<ProcessModule>()
            .Where(m => m.FileName.IndexOf("\\preloading_plugins\\", StringComparison.OrdinalIgnoreCase) >= 0)
            .Select(m => m.ModuleName).OrderBy(m => m);
        File.WriteAllLines(Path.Combine(folder, "started.tmp"), new[] { string.Join(" ", args), Environment.CurrentDirectory, string.Join(",", dlls),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetEnvironmentVariable("LOCALAPPDATA"), Environment.GetEnvironmentVariable("PATH") });
        File.Move(Path.Combine(folder, "started.tmp"), Path.Combine(folder, "started.txt"));
    }
}
