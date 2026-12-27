// Вопросы и сообщения лаунчера: своё окно вместо системного с английскими Yes и No. Разметка в AskWindow.xaml.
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
        public static bool Ask(Window owner, ResourceDictionary look, string text, bool yesByDefault)
        {
            var window = Create(owner, look, text, true, yesByDefault);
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
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("AskWindow.xaml"))
                window = (Window)XamlReader.Load(s);
            window.Resources.MergedDictionaries.Add(look);
            if (owner != null) window.Owner = owner;
            else { window.WindowStartupLocation = WindowStartupLocation.CenterScreen; window.ShowInTaskbar = true; }
            window.SourceInitialized += (s, e) => LookView.TitleBar(window);

            var q = question ? Question.Parse(text) : new Question { Title = "", Text = text, Yes = "Понятно" };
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
