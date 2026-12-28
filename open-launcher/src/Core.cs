// Вся логика лаунчера без интерфейса: серверы, параметры запуска, настройки, проверка файлов.
// Код рассчитан на компилятор C# 5, который уже есть в Windows (см. build.cmd).
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace OpenLauncher
{
    /// <summary>Игровой проект: откуда брать список серверов и с каким флагом запускать игру.</summary>
    public sealed class Project
    {
        public string Id, Title, Flag, ServersUrl, FilesUrl;

        /// <summary>Общий список серверов всех проектов, его читает и официальный лаунчер. Только в нём есть множитель опыта. Раздел проекта называется как Id.</summary>
        public const string AllServersUrl = "https://api.arizona-five.com/launcher/servers";

        /// <summary>Тот же список на запасном адресе. Нужен, когда основной не отвечает.</summary>
        public const string ReserveServersUrl = "https://arz-api-reserve.s-amp.com/launcher/servers";

        /// <summary>Набор MoonLoader из раздела «Моды» официального лаунчера: список файлов и сами файлы. См. ModSet.cs.</summary>
        public string ModListUrl, ModFilesUrl;

        /// <summary>Папка с самими файлами игры лежит рядом со списком: game.json и game/.</summary>
        public string DownloadUrl { get { return FilesUrl.Substring(0, FilesUrl.LastIndexOf('.')) + "/"; } }

        // Это все адреса, к которым обращается лаунчер, ещё два ниже, в PluginRelease, и библиотека arizona-events в LibrarySetup.cs и выпуски самого лаунчера в SelfUpdate.cs. Других в программе нет.
        public static readonly Project[] All =
        {
            new Project
            {
                Id = "arizona", Title = "Arizona", Flag = "-arizona",
                ServersUrl = "https://arizona-ping.react.group/desktop/ping/Arizona/ping.json",
                FilesUrl = "https://arz-pc.react-group.tech/release/game.json",
                ModListUrl = "https://api-samp.arizona-five.com/launcher/mods/arizona/1", ModFilesUrl = "https://arz-pc.react-group.tech/resource/mods/1/"
            },
            new Project
            {
                Id = "rodina", Title = "Rodina", Flag = "-rodina",
                ServersUrl = "https://arizona-ping.react.group/desktop/ping/Rodina/ping.json",
                FilesUrl = "https://rod-pc.react-group.tech/release/game.json",
                ModListUrl = "https://api-samp.arizona-five.com/launcher/mods/rodina/1", ModFilesUrl = "https://rod-pc.react-group.tech/resource/mods/1/"
            }
        };

        public static Project ById(string id)
        {
            return All.FirstOrDefault(p => p.Id == id) ?? All[0];
        }
    }

    /// <summary>
    /// Сторонний плагин, который лаунчер скачивает по просьбе игрока. Версия и суммы записаны здесь намеренно:
    /// новая сборка не попадёт в игру, пока её не проверят и не поменяют эти строки.
    /// </summary>
    public sealed class PluginRelease
    {
        public string Version, Url, Sha256, FileName, FileSha256;
        public long Size;

        public static PluginRelease ModernCore = new PluginRelease
        {
            Version = "1.4 beta",
            Url = "https://github.com/xKumorio/ModernCore/releases/download/v1.4/ModernCore.zip",
            Size = 969191,
            Sha256 = "a96e14f9108a734eb8862f3358924d57272ceff4b8bbef73fe73975382978198",
            FileName = "ModernCore(tg @softik_inquisitor).asi",
            FileSha256 = "dde211b56237d0a51c7bc0df56691a4299643917a5bcaf578ee1fc7f7a2bc928"
        };

        public static PluginRelease MoonLoader = new PluginRelease
        {
            Version = "026.5 beta",
            Url = "https://www.blast.hk/moonloader/files/moonloader-026.zip",
            Size = 1930588,
            Sha256 = "21d55eeefe4c7bb9962a879c0f64ba28c564bc36a330fd282dcd46c8b7280d9f",
            FileName = "MoonLoader.asi",
            FileSha256 = "2dde661ed1954f242ac76e8c5dc30aee77541910edb30fe7133893b90aa1da3f"
        };
    }

    public sealed class Server : INotifyPropertyChanged
    {
        public int Number { get; set; }
        public string Name { get; set; }
        public string Host { get; set; }
        public int Port { get; set; }
        public int Online { get; set; }
        public int MaxPlayers { get; set; }
        public int Queue { get; set; }
        public bool Favorite { get; set; }

        /// <summary>Множитель опыта на всём сервере. 0, если сервер его не сообщил.</summary>
        public decimal Experience { get; set; }

        // Готовые подписи для списка в окне.
        public string QueueText { get { return Queue > 0 ? L.T("очередь ") + Queue : ""; } }

        public string BonusText { get { return Experience > 1 ? "x" + Experience.ToString("0.##", CultureInfo.InvariantCulture) + L.T(" опыт") : ""; } }

        /// <summary>Мест почти нет: занято 95% и больше.</summary>
        public bool Tight { get { return MaxPlayers > 0 && Online >= MaxPlayers * .95; } }
        /// <summary>Что важно знать до входа: очередь или сколько мест осталось. Пусто, если места есть.</summary>
        public string MarkText { get { return Queue > 0 ? QueueText : !Tight ? "" : Online >= MaxPlayers ? L.T("мест нет") : L.T("осталось {0}", MaxPlayers - Online); } }
        public string FreeText { get { return MarkText.Length == 0 ? L.T("Свободно мест: {0}", MaxPlayers - Online) : Queue > 0 ? L.T("Очередь {0}", Queue) : Online >= MaxPlayers ? L.T("Мест нет") : L.T("Осталось мест: {0}", MaxPlayers - Online); } }
        /// <summary>Короткая метка «x2». Слово «опыт» рядом с ней только там, где хватает места.</summary>
        public string BonusMark { get { return Experience > 1 ? "x" + Experience.ToString("0.##", CultureInfo.InvariantCulture) : ""; } }
        public string BonusWord { get { return BonusMark.Length > 0 && MarkText.Length == 0 ? L.T("опыт") : ""; } }
        public bool Crowded { get { return BonusMark.Length > 0 && MarkText.Length > 0; } }
        public string NumberText { get { return "№ " + Number; } }
        public string OnlineHint { get { return L.T("Занято {0} из {1}", Online, MaxPlayers); } }
        /// <summary>Что прочитает экранный диктор.</summary>
        public string FullName { get { return string.Join(", ", new[] { Name, NumberText, OnlineHint, MarkText, BonusText, Favorite ? L.T("Избранное") : "" }.Where(x => x.Length > 0)); } }
        public string StarHint { get { return Favorite ? L.T("Убрать из избранного (F)") : L.T("В избранное (F)"); } }

        /// <summary>Кисть полоски онлайна, её выбирает окно.</summary>
        public object BarFill { get; private set; }
        public void SetBarFill(object brush)
        {
            BarFill = brush;
            if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("BarFill"));
        }

        // Пинг приходит позже остального, поэтому список узнаёт о нём отдельно.
        public event PropertyChangedEventHandler PropertyChanged;
        private long? ping;
        private bool pingKnown;
        public string PingText { get { return !pingKnown ? "" : ping == null ? "—" : ping + L.T(" мс"); } }
        /// <summary>Без «мс»: единица написана в заголовке колонки.</summary>
        public string PingNumber { get { return !pingKnown ? "" : ping == null ? "—" : ping.ToString(); } }
        public string PingHint { get { return !pingKnown ? L.T("Пинг измеряется") : ping == null ? L.T("Сервер не ответил на ping") : L.T("Пинг до сервера"); } }

        public void SetPing(long? ms)
        {
            ping = ms;
            pingKnown = true;
            PingChanged();
        }

        /// <summary>Берёт прежний пинг, пока не измерен новый, чтобы колонка не мигала при каждом обновлении онлайна.</summary>
        public void CopyPing(Server old)
        {
            if (old == null || !old.pingKnown) return;
            SetPing(old.ping);
        }

        private void PingChanged()
        {
            if (PropertyChanged == null) return;
            PropertyChanged(this, new PropertyChangedEventArgs("PingText"));
            PropertyChanged(this, new PropertyChangedEventArgs("PingNumber"));
            PropertyChanged(this, new PropertyChangedEventArgs("PingHint"));
        }
    }

    /// <summary>Переключатель в окне, который добавляет игре один параметр запуска.</summary>
    public sealed class GameOption
    {
        public string Flag { get; private set; }
        private readonly string title, hint;
        public string Title { get { return L.T(title); } }
        public string Hint { get { return L.T(hint); } }
        public bool Default { get; private set; }

        private GameOption(string flag, string title, string hint, bool def)
        {
            Flag = flag; this.title = title; this.hint = hint; Default = def;
        }

        public static readonly GameOption[] All =
        {
            new GameOption("-widescreen", /*L*/"Широкий экран", /*L*/"Правильные пропорции на широких мониторах", true),
            new GameOption("-modern_scale", /*L*/"Современный масштаб", /*L*/"Новый режим масштабирования окна игры", true),
            new GameOption("-x", /*L*/"Автовход", /*L*/"Автоматический вход в аккаунт, если он настроен в игре", false),
            new GameOption("-auth_cef_enable", /*L*/"Новая авторизация", /*L*/"Новое окно входа на сервер", false),
            new GameOption("-trees_new", /*L*/"Новая графика", /*L*/"Деревья и оружие из Arizona Future. Файлы скачиваются один раз, до 54 МБ", false),
            new GameOption("-enable_grass", /*L*/"Трава", /*L*/"Включает траву, нагружает видеокарту", false),
            new GameOption("-allow_hdr", "HDR", /*L*/"Для мониторов с поддержкой HDR", false),
            new GameOption("-ldo", /*L*/"Предзагрузка", /*L*/"Загружает ресурсы заранее, нужно больше памяти", false),
            new GameOption("-t", /*L*/"Слабый ПК", /*L*/"Облегчённый режим для слабых компьютеров", false),
            new GameOption("-16bpp", /*L*/"Низкое качество цвета", /*L*/"16-битный цвет для старых видеокарт", false),
            new GameOption("-old_window", /*L*/"Старое окно", /*L*/"Прежний режим окна игры", false),
            new GameOption("-offcef", /*L*/"Отключить CEF", /*L*/"Выключает браузерный интерфейс. Часть меню сервера может не работать", false),
            new GameOption("-show_dialog_ids", /*L*/"ID диалогов", /*L*/"Показывает номера диалогов, полезно авторам скриптов", false),
            new GameOption("-use_d3dx9_43", /*L*/"D3DX9 43 вместо 25", /*L*/"Более новая библиотека DirectX 9", false)
        };
    }

    /// <summary>
    /// Параметры, которые игрок вписал сам. Понимает ли их игра, лаунчер не знает,
    /// поэтому проверяет только запись и то, что они не спорят с его собственными настройками.
    /// </summary>
    public static class ExtraArguments
    {
        public const int MaxLength = 400;
        // Кавычек и других знаков, которые могли бы разорвать командную строку, здесь нет.
        private static readonly Regex Name = new Regex(@"\A--?[A-Za-z][A-Za-z0-9_-]*(=[A-Za-z0-9_.,:/-]+)?\z");
        private static readonly Regex Value = new Regex(@"\A[A-Za-z0-9_.,:/][A-Za-z0-9_.,:/-]*\z");

        // Эти параметры лаунчер передаёт сам.
        private static readonly string[] Own = { "-c", "-h", "-p", "-n", "-mem", "-window", "-cdn", "-arizona", "-rodina", "-village" };

        private static readonly Dictionary<string, string> Risky = new Dictionary<string, string>
        {
            { "-remote-debugging-port", /*L*/"открывает интерфейсы игры другим программам на этом компьютере" },
            { "-cef_local_browser_url", /*L*/"подменяет адрес интерфейсов игры, где вводят и пароль" },
            { "-test_crash", /*L*/"роняет игру по F12" }
        };

        public static string[] Split(string text)
        {
            return (text ?? "").Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        }

        /// <summary>Что не так с записью. null, если всё в порядке.</summary>
        public static string Error(string text)
        {
            if ((text ?? "").Length > MaxLength) return L.T("слишком длинно, не больше ") + MaxLength + L.T(" знаков");
            var seen = new HashSet<string>();
            var afterName = false;
            foreach (var part in Split(text))
            {
                if (!part.StartsWith("-"))
                {
                    if (!afterName) return L.T("«{0}»: параметр начинается с дефиса, а значение пишется сразу после него", part);
                    if (!Value.IsMatch(part)) return L.T("«{0}»: в значении можно только латинские буквы, цифры и знаки . , : / _ -", part);
                    afterName = false;
                    continue;
                }
                if (!Name.IsMatch(part)) return L.T("«{0}»: можно только латинские буквы, цифры, дефис и _, значение пишется после = или пробела", part);
                var name = Key(part);
                if (name == "-z") return L.T("пароль здесь хранился бы открытым текстом, поэтому -z не принимается");
                if (Own.Contains(name)) return part + L.T(" лаунчер задаёт сам");
                var option = GameOption.All.FirstOrDefault(o => o.Flag == name);
                if (option != null) return L.T("для {0} есть переключатель «{1}»", part, option.Title);
                if (!seen.Add(name)) return part + L.T(" указан дважды");
                afterName = !part.Contains("=");
            }
            return null;
        }

        /// <summary>Предупреждение об опасном параметре. Запускать игру с ним можно. null, если таких нет.</summary>
        public static string Warning(string text)
        {
            var found = Split(text).Where(p => p.StartsWith("-")).Select(Key).FirstOrDefault(Risky.ContainsKey);
            return found == null ? null : found + " " + L.T(Risky[found]);
        }

        // Игра понимает и один дефис, и два.
        private static string Key(string part)
        {
            return "-" + part.TrimStart('-').Split('=')[0].ToLowerInvariant();
        }
    }

    /// <summary>
    /// Откуда игра качает свои данные. В параметре -cdn три числа, по одному на каждый вид данных:
    /// 0 означает основной адрес, 1 резервный. Сами адреса знает игра.
    /// </summary>
    public static class Cdn
    {
        public static readonly string[] Kinds = { /*L*/"Ресурсы", /*L*/"Звук", "API" };

        public static string Argument(IList<bool> reserve)
        {
            return "-cdn " + string.Join(",", Kinds.Select((k, i) => reserve[i] ? "1" : "0"));
        }
    }

    /// <summary>Настройки. Лежат обычным текстом в settings.json рядом с программой.</summary>
    public sealed class Settings
    {
        public string Project { get; set; }
        /// <summary>Язык лаунчера, ru или en. null, пока он не выбран, см. Texts.cs.</summary>
        public string Language { get; set; }
        public string Nick { get; set; }
        public List<string> Nicks { get; set; }
        public int Memory { get; set; }
        public string Accent { get; set; }
        /// <summary>Палитра окна, имена в Palettes.All.</summary>
        public string Palette { get; set; }
        public bool LightLook { get; set; }
        public bool Animation { get; set; }
        /// <summary>Небо в шапке: по часам или всегда одно, имена в Palettes.Skies.</summary>
        public string SkyTime { get; set; }
        /// <summary>Последнее оформление, о котором игроку рассказали. Сейчас второе, с шапкой во всю ширину.</summary>
        public int LookSeen { get; set; }
        public const int LookNow = 2;
        /// <summary>Игрок сам менял оформление. В версиях до 1.5 так же записывалась и кнопка «Оставить так».</summary>
        public bool LookChosen { get; set; }
        public bool CloseAfterStart { get; set; }
        public Dictionary<string, string> GameFolders { get; set; }
        public Dictionary<string, int> LastServer { get; set; }
        public List<string> Favorites { get; set; }
        public Dictionary<string, bool> Options { get; set; }
        public List<bool> ReserveCdn { get; set; }
        public bool OmitCdn { get; set; }
        public bool CheckUpdates { get; set; }

        /// <summary>Параметры запуска, которые игрок вписал сам.</summary>
        public string ExtraArguments { get; set; }

        /// <summary>Лимит скорости загрузки в мегабитах в секунду, 0 без лимита. Варианты в SpeedLimit.Choices.</summary>
        public int SpeedLimit { get; set; }

        /// <summary>Небезопасная функция из Preload.cs, по умолчанию выключена.</summary>
        public bool PreloadDlls { get; set; }
        /// <summary>Возвращать свернувшееся окно игры позади остальных окон.</summary>
        public bool KeepWindow { get; set; }

        /// <summary>Ставить MoonLoader вместе с игрой. Запоминается, потому что загрузку могут продолжить в другой день.</summary>
        public bool WithMoonLoader { get; set; }

        /// <summary>Версия лаунчера, о которой игрок попросил не напоминать.</summary>
        public string HiddenLauncher { get; set; }

        /// <summary>Игрок прочитал, что «Сборки» это бета.</summary>
        public bool BuildsBetaSeen { get; set; }

        /// <summary>Проблемы компьютера, о которых игрок попросил не напоминать, см. PcCheck.Signature.</summary>
        public string HiddenPc { get; set; }

        /// <summary>Отличия, о которых игрок попросил не напоминать: проект и отпечаток из FileReport.</summary>
        public Dictionary<string, string> HiddenUpdates { get; set; }

        public Settings()
        {
            Project = "arizona";
            Nick = "";
            Memory = 2048;
            Accent = "#FF8A3D";
            Animation = true;
            CheckUpdates = true;
            Normalize();
        }

        private void Normalize()
        {
            if (Nicks == null) Nicks = new List<string>();
            if (GameFolders == null) GameFolders = new Dictionary<string, string>();
            if (LastServer == null) LastServer = new Dictionary<string, int>();
            if (Favorites == null) Favorites = new List<string>();
            if (HiddenUpdates == null) HiddenUpdates = new Dictionary<string, string>();
            if (Options == null) Options = new Dictionary<string, bool>();
            if (ReserveCdn == null || ReserveCdn.Count != Cdn.Kinds.Length) ReserveCdn = Cdn.Kinds.Select(k => false).ToList();
            if (Array.IndexOf(Launch.MemoryChoices, Memory) < 0) Memory = 2048;
            if (Array.IndexOf(OpenLauncher.SpeedLimit.Choices, SpeedLimit) < 0) SpeedLimit = 0;
            Nick = Nick ?? "";
            // До версии 1.5 «Небо» стояло само. Кто на вопрос об оформлении не отвечал, получает нынешнюю палитру по умолчанию, остальным остаётся их выбор.
            if (LookSeen == 0 && !LookChosen && Palette == Palettes.Sky) Palette = null;
            Palette = Palettes.Known(Palette);
            SkyTime = Palettes.KnownSky(SkyTime);
            ExtraArguments = ExtraArguments ?? "";
        }

        public bool IsOn(GameOption o)
        {
            bool v;
            return Options.TryGetValue(o.Flag, out v) ? v : o.Default;
        }

        public static Settings Load(string path)
        {
            if (!File.Exists(path)) return new Settings();
            try
            {
                var s = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(path, Encoding.UTF8));
                if (s == null) return new Settings();
                s.Normalize();
                return s;
            }
            catch (Exception)
            {
                // Файл испорчен: сохраняем его копию, чтобы ничего не потерять, и начинаем с настроек по умолчанию.
                try { File.Copy(path, path + ".bad", true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                return new Settings();
            }
        }

        public void Save(string path)
        {
            // Сначала пишем во временный файл, чтобы сбой посреди записи не испортил настройки.
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }
    }

    /// <summary>Общий лимит скорости для всех загрузок лаунчера. Его можно менять, пока файлы скачиваются.</summary>
    public static class SpeedLimit
    {
        /// <summary>Мегабиты в секунду, 0 без лимита. Меньше 10 нельзя: на шесть соединений пришлось бы так мало, что Net принял бы их за зависшие.</summary>
        public static readonly int[] Choices = { 0, 10, 25, 50, 100 };

        private const double Credit = 0.1; // на столько секунд можно отстать и потом наверстать: таймер Windows неточный
        private static readonly object Gate = new object();
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static double bytesPerSecond, next;

        public static void Set(int megabits)
        {
            lock (Gate) { bytesPerSecond = megabits * 1000000 / 8.0; next = 0; }
        }

        /// <summary>Учитывает скачанное. Возвращает, сколько ждать до следующей порции.</summary>
        internal static TimeSpan Take(int bytes)
        {
            lock (Gate)
            {
                if (bytesPerSecond <= 0) return TimeSpan.Zero;
                var now = Clock.Elapsed.TotalSeconds;
                next = Math.Max(next, now - Credit) + bytes / bytesPerSecond;
                return TimeSpan.FromSeconds(Math.Max(0, next - now));
            }
        }
    }

    public static class Net
    {
        // Второй не переходит по переадресациям сам: каждый новый адрес сначала проверяется.
        private static readonly HttpClient Client = Create(true), Careful = Create(false);

        private static HttpClient Create(bool redirect)
        {
            ServicePointManager.DefaultConnectionLimit = Math.Max(ServicePointManager.DefaultConnectionLimit, 2 * GameUpdate.Connections); // обычно Windows даёт только два соединения
            var c = new HttpClient(new HttpClientHandler { AllowAutoRedirect = redirect }) { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 16 * 1024 * 1024 };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("OpenLauncher/1.0");
            return c;
        }

        /// <summary>Обычная загрузка текста. Ник и другие данные никуда не отправляются.</summary>
        public static async Task<string> GetAsync(string url)
        {
            return Encoding.UTF8.GetString(await Client.GetByteArrayAsync(url).ConfigureAwait(false));
        }

        /// <summary>То же, но обращается только к разрешённым адресам.</summary>
        public static async Task<string> GetAsync(string url, Func<Uri, bool> allowed)
        {
            using (var r = await SendAsync(url, allowed, HttpCompletionOption.ResponseContentRead).ConfigureAwait(false))
            {
                r.EnsureSuccessStatusCode();
                return Encoding.UTF8.GetString(await r.Content.ReadAsByteArrayAsync().ConfigureAwait(false));
            }
        }

        private static async Task<HttpResponseMessage> SendAsync(string url, Func<Uri, bool> allowed, HttpCompletionOption option)
        {
            var uri = new Uri(url);
            for (var i = 0; i < 6; i++)
            {
                if (!allowed(uri)) throw new IOException(L.T("сервер отправил на посторонний адрес ") + uri.Host);
                var r = await Careful.GetAsync(uri, option).ConfigureAwait(false);
                if ((int)r.StatusCode < 301 || (int)r.StatusCode > 308 || r.Headers.Location == null) return r;
                uri = new Uri(uri, r.Headers.Location);
                r.Dispose();
            }
            throw new IOException(L.T("сервер слишком много раз отправил на другой адрес"));
        }

        /// <summary>Скачивает файл известного размера. Лишнего не примет и не зависнет, если связь пропала.</summary>
        /// <param name="progress">Сколько байт готово. Вызывается хотя бы раз в секунду, даже если данных нет: так загрузку можно остановить сразу.</param>
        /// <param name="resume">Продолжить начатый файл. Соединение, которое еле идёт, при этом обрывается, чтобы открыть новое.</param>
        /// <param name="allowed">К каким адресам можно обращаться. null, если ограничений нет. С resume не сочетается.</param>
        public static async Task DownloadAsync(string url, string path, long size, Action<long> progress, bool resume = false, Func<Uri, bool> allowed = null)
        {
            var total = resume && File.Exists(path) ? new FileInfo(path).Length : 0;
            if (total > size) total = 0;
            if (total > 0 && total == size) { progress(total); return; }

            var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (total > 0) request.Headers.Range = new RangeHeaderValue(total, null);
            using (request)
            using (var r = await (allowed == null ? Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead) : SendAsync(url, allowed, HttpCompletionOption.ResponseHeadersRead)).ConfigureAwait(false))
            {
                r.EnsureSuccessStatusCode();
                var range = r.Content.Headers.ContentRange;
                if (r.StatusCode != HttpStatusCode.PartialContent || range == null || range.From != total) total = 0; // сервер прислал файл с начала
                using (var from = await r.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var to = new FileStream(path, total > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write))
                {
                    var buffer = new byte[81920];
                    var watch = Stopwatch.StartNew();
                    long mark = total;
                    progress(total);
                    while (true)
                    {
                        var read = from.ReadAsync(buffer, 0, buffer.Length);
                        var silent = Stopwatch.StartNew();
                        while (await Task.WhenAny(read, Task.Delay(1000)).ConfigureAwait(false) != read)
                        {
                            progress(total);
                            if (silent.Elapsed.TotalSeconds > SilenceSeconds) throw new IOException(L.T("сервер перестал отвечать"));
                        }
                        var n = await read.ConfigureAwait(false);
                        if (n == 0) break;
                        if (total + n > size) throw new IOException(L.T("файл на сервере больше, чем в списке"));
                        to.Write(buffer, 0, n);
                        total += n;
                        progress(total);
                        var pause = SpeedLimit.Take(n); // меньше секунды, поэтому остановка загрузки не задержится
                        if (pause > TimeSpan.Zero) await Task.Delay(pause).ConfigureAwait(false);
                        if (!resume || watch.Elapsed.TotalSeconds < SilenceSeconds) continue;
                        if (total - mark < SlowBytes) throw new IOException(L.T("соединение почти остановилось"));
                        mark = total;
                        watch.Restart();
                    }
                    if (total < size) throw new IOException(L.T("файл скачался не полностью"));
                }
            }
        }

        private const int SilenceSeconds = 15, SlowBytes = 150000; // медленнее 10 КБ/с: проще открыть новое соединение
    }

    public static class Json
    {
        /// <summary>Разбирает ответ сервера. Если он оборван или испорчен, ошибка будет понятной, а не с куском самого ответа.</summary>
        public static Dictionary<string, object> Parse(string text)
        {
            try { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 }.DeserializeObject(text) as Dictionary<string, object>; }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            throw new FormatException(L.T("сервер прислал испорченный список, попробуйте ещё раз"));
        }
    }

    public static class ServerList
    {
        private static readonly Regex HostRule = new Regex(@"\A[A-Za-z0-9]([A-Za-z0-9.-]{0,251}[A-Za-z0-9])?\z");

        public static bool IsValidHost(string host)
        {
            return host != null && HostRule.IsMatch(host);
        }

        /// <summary>
        /// Берёт общий список с множителями опыта: с основного адреса, потом с запасного.
        /// Если недоступны оба, список одного проекта без множителей: онлайн важнее.
        /// </summary>
        /// <param name="patience">Сколько миллисекунд ждать каждый из первых двух адресов.</param>
        public static async Task<string> LoadAsync(Project project, Func<string, Task<string>> get, int patience = 7000)
        {
            foreach (var url in new[] { Project.AllServersUrl, Project.ReserveServersUrl })
                try
                {
                    var asked = get(url);
                    if (await Task.WhenAny(asked, Task.Delay(patience)) != asked) continue;
                    var json = await asked;
                    if (Parse(json, project.Id).Count > 0) return json;
                }
                catch (Exception) { /* если не ответит и последний адрес, об ошибке скажет он */ }
            return await get(project.ServersUrl);
        }

        /// <summary>Пометка к сохранённому списку: онлайн в нём старый.</summary>
        public static string StaleText(DateTime loaded, DateTime now)
        {
            return L.T("Онлайн устарел, список от ") + loaded.ToString(loaded.Date == now.Date ? "HH:mm" : L.T("dd.MM в HH:mm"));
        }

        /// <param name="section">Раздел в общем списке. В списке одного проекта раздел всегда query.</param>
        public static List<Server> Parse(string json, string section = "query")
        {
            var root = Json.Parse(json);
            object list;
            if (root == null || (!root.TryGetValue(section, out list) && !root.TryGetValue("query", out list)) || !(list is object[]))
                throw new FormatException(L.T("Сервер вернул список в неизвестном формате"));

            var result = new List<Server>();
            foreach (var item in ((object[])list).OfType<Dictionary<string, object>>())
            {
                var s = new Server
                {
                    Number = Int(item, "number"),
                    Name = Str(item, "name"),
                    Host = Str(item, "ip"),
                    Port = Int(item, "port"),
                    Online = Int(item, "online"),
                    MaxPlayers = Int(item, "maxplayers"),
                    Queue = Int(item, "queue"),
                    Experience = Multiplier(item, "experienceMultiplier")
                };
                // Адрес попадёт в командную строку игры, поэтому всё подозрительное пропускаем.
                if (IsValidHost(s.Host) && s.Port > 0 && s.Port <= 65535 && s.Name.Length > 0) result.Add(s);
            }
            return result.OrderBy(s => s.Number).ToList();
        }

        private static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) && v is string ? (string)v : "";
        }

        private static int Int(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) && v is int ? (int)v : 0;
        }

        /// <summary>Множитель может быть дробным. Всё непохожее на множитель считается отсутствием акции.</summary>
        private static decimal Multiplier(Dictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v)) return 0;
            var x = v is int ? (int)v : v is decimal ? (decimal)v : 0;
            return x > 0 && x <= 100 ? x : 0;
        }
    }

    /// <summary>Время до PayDay. Сервер его не сообщает, поэтому оно считается по часам компьютера.</summary>
    public static class PayDay
    {
        /// <summary>Раз во сколько минут приходит PayDay, считая от начала часа.</summary>
        public const int Every = 30;

        /// <summary>Для Rodina расписание не проверено, поэтому там ничего не показывается.</summary>
        public static string Text(Project project, DateTime utc)
        {
            return project.Id == "arizona" ? L.T("PayDay через ") + (Every - utc.Minute % Every) + L.T(" мин") : "";
        }
    }

    public static class Launch
    {
        public const string GameExe = "gta_sa.exe";

        /// <summary>Варианты памяти в МБ. 0 означает «не задавать»: параметр -mem игре не передаётся.</summary>
        public static readonly int[] MemoryChoices = { 0, 512, 1024, 2048, 4096 };
        private static readonly Regex NickRule = new Regex(@"\A[A-Za-z0-9_]{3,20}\z");

        public static bool IsValidNick(string nick)
        {
            return nick != null && NickRule.IsMatch(nick);
        }

        /// <summary>Собирает параметры запуска в том же порядке, что и официальный лаунчер.</summary>
        public static string BuildArguments(Project project, Server server, Settings settings)
        {
            if (!IsValidNick(settings.Nick)) throw new ArgumentException(L.T("Ник: 3–20 символов, латинские буквы, цифры и _"));
            if (!ServerList.IsValidHost(server.Host)) throw new ArgumentException(L.T("Недопустимый адрес сервера"));
            var wrong = ExtraArguments.Error(settings.ExtraArguments);
            if (wrong != null) throw new ArgumentException(L.T("Свои параметры: ") + wrong);

            var a = new List<string>
            {
                "-c", "-h " + server.Host, "-p " + server.Port,
                "-n " + settings.Nick
            };
            if (settings.Memory > 0) a.Add("-mem " + settings.Memory);
            a.Add("-window");
            a.AddRange(GameOption.All.Where(settings.IsOn).Select(o => o.Flag));
            a.Add(project.Flag);
            if (!settings.OmitCdn) a.Add(Cdn.Argument(settings.ReserveCdn));
            a.AddRange(ExtraArguments.Split(settings.ExtraArguments));
            return string.Join(" ", a);
        }

        public static bool HasGame(string folder)
        {
            return !string.IsNullOrWhiteSpace(folder) && File.Exists(Path.Combine(folder, GameExe));
        }

        /// <summary>Ищет игру в обычных местах: сначала рядом с лаунчером, потом в стандартных папках на дисках.</summary>
        public static string FindGame(Project project, string launcherFolder)
        {
            var places = new List<string> { launcherFolder };
            places.AddRange(Portable.GamePlaces(project, launcherFolder));
            var own = Path.GetPathRoot(Path.GetFullPath(launcherFolder)); // диск лаунчера подходит, даже если это флешка
            foreach (var d in DriveInfo.GetDrives().Where(d => (d.DriveType == DriveType.Fixed || d.Name.Equals(own, StringComparison.OrdinalIgnoreCase)) && d.IsReady))
                foreach (var p in new[] { @"Games\Arizona", @"Games\Arizona Games Launcher", "Arizona Games Launcher", "Arizona" })
                    places.Add(Path.Combine(d.RootDirectory.FullName, p, "bin", project.Id));
            return places.FirstOrDefault(HasGame);
        }

        /// <summary>Проверки отвечают сами, чтобы не зависеть от игры, в которую сейчас играют на этом компьютере. Обычно null.</summary>
        internal static Func<bool> Running = null;

        public static bool IsGameRunning()
        {
            if (Running != null) return Running();
            var found = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(GameExe));
            foreach (var p in found) p.Dispose();
            return found.Length > 0;
        }

        /// <param name="environment">Переменные, которые нужно поменять только для игры, или null.</param>
        /// <returns>Запущенная игра или null, если следить за ней не удалось.</returns>
        public static GameProcess Start(string folder, string arguments, IDictionary<string, string> environment = null)
        {
            var info = new ProcessStartInfo(Path.Combine(folder, GameExe), arguments)
            {
                WorkingDirectory = folder,
                UseShellExecute = false
            };
            if (environment != null)
                foreach (var v in environment) info.EnvironmentVariables[v.Key] = v.Value;
            try
            {
                return Run(info);
            }
            catch (Win32Exception e)
            {
                if (e.NativeErrorCode != 740) throw;
                if (environment != null) throw new InvalidOperationException(L.T("игра требует прав администратора, с ними она писала бы в обычные «Документы». Снимите права в свойствах ") + GameExe);
                // Для самой игры включён запуск от администратора: пусть Windows спросит разрешение.
                info.UseShellExecute = true;
                return Run(info);
            }
        }

        private static GameProcess Run(ProcessStartInfo info)
        {
            using (var p = Process.Start(info)) return p == null ? null : GameProcess.Open(p.Id);
        }
    }

    public sealed class FileReport
    {
        public int Checked;
        public readonly List<string> Missing = new List<string>();
        public readonly List<string> Changed = new List<string>();
        public bool Ok { get { return Missing.Count == 0 && Changed.Count == 0; } }

        /// <summary>
        /// Отпечаток найденных отличий. Меняется, когда выходит новое обновление,
        /// поэтому скрытое сообщение появится снова только при новых отличиях.
        /// </summary>
        public string Signature = "";
    }

    /// <summary>Сверяет файлы игры с официальным списком. Ничего не скачивает и не меняет.</summary>
    public static class FileCheck
    {
        private static readonly HashSet<string> Code = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".exe", ".dll", ".asi" };

        // Эти файлы игра и игрок меняют сами, поэтому отличия в них нормальны.
        private static readonly HashSet<string> UserFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".ini", ".cfg", ".json", ".log", ".txt", ".dat", ".set" };

        public static FileReport Compare(string manifestJson, string gameFolder)
        {
            var root = Json.Parse(manifestJson);
            object data;
            if (root == null || !root.TryGetValue("data", out data) || !(data is object[]))
                throw new FormatException(L.T("Список файлов в неизвестном формате"));

            var report = new FileReport();
            var marks = new List<string>();
            Walk((object[])data, gameFolder, "", report, marks);
            report.Missing.Sort(StringComparer.OrdinalIgnoreCase);
            report.Changed.Sort(StringComparer.OrdinalIgnoreCase);
            if (marks.Count > 0) report.Signature = Fingerprint(marks);
            return report;
        }

        internal static string Fingerprint(IEnumerable<string> marks)
        {
            using (var md5 = MD5.Create())
                return Hex(md5.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", marks.OrderBy(m => m, StringComparer.Ordinal)))));
        }

        private static void Walk(object[] items, string folder, string relative, FileReport report, List<string> marks)
        {
            // У файла может быть несколько вариантов (например, обычная и новая графика):
            // в списке у них разные имена, но ставятся они под одним, из поля install_as.
            var files = new Dictionary<string, List<Dictionary<string, object>>>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items.OfType<Dictionary<string, object>>())
            {
                if (Text(item, "type") == "delete") continue; // такого файла в игре быть и не должно
                var name = Text(item, "install_as") ?? Text(item, "name");
                if (!IsSafeName(name)) continue;

                object v;
                if (item.TryGetValue("data", out v) && v is object[])
                {
                    Walk((object[])v, Path.Combine(folder, name), Join(relative, name), report, marks);
                    continue;
                }
                if (!files.ContainsKey(name)) files[name] = new List<Dictionary<string, object>>();
                files[name].Add(item);
            }

            foreach (var f in files)
            {
                report.Checked++;
                var file = new FileInfo(Path.Combine(folder, f.Key));
                var rel = Join(relative, f.Key);
                if (!file.Exists) report.Missing.Add(rel);
                else if (!f.Value.Any(x => Matches(file, x))) report.Changed.Add(rel);
                else continue;
                marks.Add(rel.ToLowerInvariant() + "|" + string.Join("|", f.Value.Select(x => Text(x, "hash"))));
            }
        }

        private static bool Matches(FileInfo file, Dictionary<string, object> official)
        {
            if (UserFiles.Contains(file.Extension)) return true;
            object v;
            var hash = Text(official, "hash");
            if (official.TryGetValue("size", out v) && (v is int || v is long) && Convert.ToInt64(v) != file.Length) return OldCasing.IsOurs(file.FullName, hash);
            return hash == null || !Code.Contains(file.Extension) || Md5(file.FullName).Equals(hash, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsCode(string path) { return Code.Contains(Path.GetExtension(path)); }
        internal static bool IsUserFile(string path) { return UserFiles.Contains(Path.GetExtension(path)); }

        /// <summary>Имя из списка не должно выводить за пределы папки игры.</summary>
        internal static bool IsSafeName(string name)
        {
            return !string.IsNullOrEmpty(name) && name != "." && name != ".." && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        }

        private static string Join(string relative, string name)
        {
            return relative.Length == 0 ? name : relative + "\\" + name;
        }

        internal static string Text(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) ? v as string : null;
        }

        private static string Hex(byte[] bytes)
        {
            return BitConverter.ToString(bytes).Replace("-", "");
        }

        internal static string Md5(string path)
        {
            using (var md5 = MD5.Create())
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                return Hex(md5.ComputeHash(f));
        }
    }

    /// <summary>Создаёт обычный ярлык Windows.</summary>
    public static class Shortcut
    {
        public static void Create(string lnkPath, string target, string arguments, string workingFolder, string icon = null)
        {
            var link = (IShellLinkW)new ShellLink();
            try
            {
                link.SetPath(target);
                link.SetArguments(arguments);
                link.SetWorkingDirectory(workingFolder);
                link.SetIconLocation(icon ?? target, 0);
                ((IPersistFile)link).Save(lnkPath, true);
            }
            finally { Marshal.FinalReleaseComObject(link); }
        }

        /// <summary>Читает ярлык: [0] программа, [1] параметры. Нужно тестам.</summary>
        public static string[] Read(string lnkPath)
        {
            var link = (IShellLinkW)new ShellLink();
            try
            {
                ((IPersistFile)link).Load(lnkPath, 0);
                var path = new StringBuilder(1024);
                var args = new StringBuilder(2048);
                link.GetPath(path, path.Capacity, IntPtr.Zero, 0);
                link.GetArguments(args, args.Capacity);
                return new[] { path.ToString(), args.ToString() };
            }
            finally { Marshal.FinalReleaseComObject(link); }
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr findData, uint flags);
            void GetIDList(out IntPtr idList);
            void SetIDList(IntPtr idList);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int max);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int max);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int max);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short hotkey);
            void SetHotkey(short hotkey);
            void GetShowCmd(out int showCmd);
            void SetShowCmd(int showCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int max, out int icon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int icon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
            void Resolve(IntPtr hwnd, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }
    }
}
