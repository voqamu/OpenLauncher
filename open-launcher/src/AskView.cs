// Вопросы и сообщения лаунчера: своё окно вместо системного с английскими Yes и No. Разметка в AskWindow.xaml.
using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace OpenLauncher
{
    public static class AskView
    {
        /// <param name="owner">Окно, поверх которого задан вопрос. null, если окна нет, например при запуске с ярлыка.</param>
        /// <param name="yesByDefault">Что нажмёт Enter. Для удаления и других рискованных действий это отказ.</param>
        /// <param name="more">Надпись на кнопке с подробностями, null, если её нет.</param>
        /// <param name="showMore">Показывает подробности поверх вопроса. Сам вопрос остаётся открытым.</param>
        public static bool Ask(Window owner, ResourceDictionary look, string text, bool yesByDefault, string more = null, Action<Window> showMore = null)
        {
            var window = Create(owner, look, text, true, yesByDefault);
            if (more != null)
            {
                var button = (Button)window.FindName("More");
                button.Content = more;
                button.Visibility = Visibility.Visible;
                button.Click += (s, e) => showMore(window);
            }
            return window.ShowDialog() == true;
        }

        /// <summary>Сообщение с одной кнопкой.</summary>
        public static void Tell(Window owner, ResourceDictionary look, string text)
        {
            Create(owner, look, text, false, true).ShowDialog();
        }

        public static Window Create(Window owner, ResourceDictionary look, string text, bool question, bool yesByDefault)
        {
            Window window;
            window = (Window)XamlFile.Load("AskWindow.xaml");
            window.Resources.MergedDictionaries.Add(look);
            if (owner != null) window.Owner = owner;
            else { window.WindowStartupLocation = WindowStartupLocation.CenterScreen; window.ShowInTaskbar = true; }
            window.SourceInitialized += (s, e) => LookView.TitleBar(window);

            var q = question ? Question.Parse(text) : new Question { Title = "", Text = text, Yes = L.T("Понятно") };
            var heading = (TextBlock)window.FindName("Heading");
            heading.Text = q.Title;
            heading.Visibility = q.Title.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            var body = (TextBlock)window.FindName("Body");
            body.Text = q.Text;
            body.Visibility = q.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            System.Windows.Automation.AutomationProperties.SetName(window, q.Title.Length > 0 ? q.Title : q.Text);

            Button yes = (Button)window.FindName("Yes"), no = (Button)window.FindName("No");
            yes.Content = q.Yes;
            no.Content = q.No;
            no.Visibility = question ? Visibility.Visible : Visibility.Collapsed;
            yes.IsCancel = !question; // Esc закрывает и сообщение
            yes.Click += (s, e) => window.DialogResult = true;
            var first = yesByDefault ? yes : no;
            first.IsDefault = true;
            window.Loaded += (s, e) => first.Focus();
            return window;
        }
    }
}
