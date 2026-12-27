// Проверка компьютера в окне лаунчера: сама в фоне, когда нашлась папка игры, и по кнопке «Проверить компьютер».
// Запуск игры её не ждёт. Сама проверка в PcCheck.cs.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace OpenLauncher
{
    public sealed partial class MainView
    {
        /// <summary>Проверка папки игры. Тесты подставляют готовый ответ.</summary>
        public Func<string, List<PcFinding>> LookAtPc;
        /// <summary>Показывает результат. Тесты подставляют своё.</summary>
        public Action<List<PcFinding>> ShowPc;

        private List<PcFinding> pc = new List<PcFinding>();
        private int pcChecks;

        private void WirePc()
        {
            LookAtPc = game => PcCheck.Run(PcCheck.Collect(game, folder, project));
            ShowPc = found => PcWindow.Create(found, Window).ShowDialog();
            Get<Button>("CheckPc").Click += async (s, e) => await CheckPcAsync(true);
            Get<Button>("PcDetails").Click += (s, e) => ShowPc(pc);
            Get<Button>("HidePc").Click += (s, e) =>
            {
                settings.HiddenPc = PcCheck.Signature(pc);
                Save();
                Get<Border>("PcBar").Visibility = Visibility.Collapsed;
            };
        }

        /// <param name="manual">По кнопке: показать всё, даже если проблем нет.</param>
        private async Task CheckPcAsync(bool manual)
        {
            if (switching) { if (manual) Say(L.T("Подождите, меняются файлы игры.")); return; } // половины файлов сейчас может не быть
            var number = ++pcChecks;
            var game = GameFolder;
            if (manual) { Get<Button>("CheckPc").IsEnabled = false; Say(L.T("Проверяю компьютер...")); }
            List<PcFinding> found = null;
            try { found = await Task.Run(() => LookAtPc(game)); }
            catch (Exception e) { if (manual) Fail(L.T("Проверить компьютер не удалось: {0}.", Reason(e))); }
            if (manual) Get<Button>("CheckPc").IsEnabled = true;
            if (found == null || discarded || number != pcChecks || switching) return;
            pc = found;
            var bad = found.Where(f => f.Bad).ToList();
            if (manual) settings.HiddenPc = "";
            Get<TextBlock>("PcText").Text = bad.Count == 0 ? "" : (game == null ? "" : L.T("Игра может не запуститься.") + " ") + string.Join(". ", bad.Take(2).Select(f => f.Title)) + ".";
            Get<Border>("PcBar").Visibility = bad.Count > 0 && settings.HiddenPc != PcCheck.Signature(found) ? Visibility.Visible : Visibility.Collapsed;
            if (!manual) return;
            Say(bad.Count == 0 ? L.T("Компьютер проверен, игре ничего не мешает.") : L.T("Компьютер проверен, нашлось проблем: {0}.", bad.Count));
            ShowPc(found);
        }
    }

    public static class PcWindow
    {
        public static Window Create(List<PcFinding> found, Window owner)
        {
            var window = (Window)XamlFile.Load("PcWindow.xaml");
            window.Resources.MergedDictionaries.Add(owner.Resources);
            window.Owner = owner;
            window.SourceInitialized += (s, e) => LookView.TitleBar(window);
            ((TextBlock)window.FindName("Heading")).Text = found.Any(f => f.Bad) ? L.T("Вот что может мешать игре") : L.T("Игре ничего не мешает");
            var items = (ItemsControl)window.FindName("Items");
            items.ItemsSource = found;
            items.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var button = e.OriginalSource as Button;
                var link = button == null ? null : button.Tag as string;
                if (string.IsNullOrEmpty(link)) return;
                try { using (System.Diagnostics.Process.Start(link)) { } }
                catch (Exception) { button.Content = link; } // браузер не открылся: адрес хотя бы видно
            }));
            return window;
        }
    }
}
