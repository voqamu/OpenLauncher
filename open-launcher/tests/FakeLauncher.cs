// Заглушка новой версии лаунчера для проверки обновления. Ведёт себя так, как сказано в файле mode.txt рядом с ней.
using System;
using System.IO;
using System.Reflection;
using System.Threading;

[assembly: AssemblyVersion("9.8.7.0")]

static class FakeLauncher
{
    static int Main(string[] args)
    {
        var folder = AppDomain.CurrentDomain.BaseDirectory;
        var mode = File.ReadAllText(Path.Combine(folder, "mode.txt"));
        File.WriteAllText(Path.Combine(folder, "started.txt"), string.Join(" ", args));
        if (mode == "crash") return 1;
        if (mode == "open") OpenLauncher.SelfUpdate.TellOpened(args);
        else Thread.Sleep(60000); // зависла
        return 0;
    }
}
