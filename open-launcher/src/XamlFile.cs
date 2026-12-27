// Открывает разметку окон, вложенную в программу, на выбранном языке. См. Texts.cs.
using System.Reflection;
using System.Windows.Markup;
using System.Xml;

namespace OpenLauncher
{
    public static class XamlFile
    {
        public static object Load(string name)
        {
            // Пробелы между соседними <Run> видны на экране, поэтому сохраняются.
            var file = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)) file.Load(s);
            L.Translate(file);
            using (var reader = new XmlNodeReader(file)) return XamlReader.Load(reader);
        }
    }
}
