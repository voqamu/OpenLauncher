// Подпись новых версий лаунчера. Это отдельная программа для того, кто выпускает версии, в сам лаунчер она не входит.
//   new-key.cmd                     один раз создаёт ключ и печатает его открытую часть
//   sign.cmd [путь к файлу]         подписывает OpenLauncher.exe, рядом появляется OpenLauncher.exe.sig
// Ключ лежит в папке OpenLauncher-key профиля Windows, вне репозитория, и зашифрован паролем. Пароль нигде не сохраняется.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

public static class Signer
{
    private const string Header = "OpenLauncher update key 1";
    private const int Rounds = 600000, MinPassword = 12;

    // ---------- Ключ ----------

    /// <summary>Создаёт ключ. Возвращает содержимое файла, уже зашифрованное паролем.</summary>
    public static string Create(string password, out string open)
    {
        using (var rsa = new RSACng(3072))
        {
            open = Open(rsa);
            var blob = rsa.Key.Export(CngKeyBlobFormat.GenericPrivateBlob);
            byte[] salt = Random(32), iv = Random(16), secret = Derive(password, salt), data;
            using (var aes = Cipher(secret, iv))
            using (var e = aes.CreateEncryptor()) data = e.TransformFinalBlock(blob, 0, blob.Length);
            Array.Clear(blob, 0, blob.Length);
            return string.Join("\r\n", Header, Convert.ToBase64String(salt), Convert.ToBase64String(iv), Convert.ToBase64String(data), Convert.ToBase64String(Mac(secret, salt, iv, data))) + "\r\n";
        }
    }

    private static RSACng Load(string file, string password)
    {
        var lines = file.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length != 5 || lines[0] != Header) throw new InvalidDataException("Это не файл ключа, или он повреждён.");
        byte[] salt, iv, data, mac;
        try { salt = Convert.FromBase64String(lines[1]); iv = Convert.FromBase64String(lines[2]); data = Convert.FromBase64String(lines[3]); mac = Convert.FromBase64String(lines[4]); }
        catch (FormatException) { throw new InvalidDataException("Файл ключа повреждён, возьмите копию."); }
        var secret = Derive(password, salt);
        if (!Mac(secret, salt, iv, data).SequenceEqual(mac)) throw new InvalidDataException("Пароль не подошёл, или файл ключа повреждён.");
        using (var aes = Cipher(secret, iv))
        using (var d = aes.CreateDecryptor())
            return new RSACng(CngKey.Import(d.TransformFinalBlock(data, 0, data.Length), CngKeyBlobFormat.GenericPrivateBlob));
    }

    private static string Open(RSACng rsa) { return Convert.ToBase64String(rsa.ExportParameters(false).Modulus); }

    /// <summary>64 байта из пароля: первая половина для шифрования, вторая для проверки, что файл не меняли.</summary>
    private static byte[] Derive(string password, byte[] salt)
    {
        using (var k = new Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(password.Normalize()), salt, Rounds, HashAlgorithmName.SHA256)) return k.GetBytes(64);
    }

    private static Aes Cipher(byte[] secret, byte[] iv)
    {
        var aes = Aes.Create();
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        aes.Key = secret.Take(32).ToArray();
        aes.IV = iv;
        return aes;
    }

    private static byte[] Mac(byte[] secret, byte[] salt, byte[] iv, byte[] data)
    {
        using (var h = new HMACSHA256(secret.Skip(32).ToArray())) return h.ComputeHash(salt.Concat(iv).Concat(data).ToArray());
    }

    private static byte[] Random(int count)
    {
        var b = new byte[count];
        using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
        return b;
    }

    // ---------- Подпись ----------

    public static string Sign(byte[] data, string keyFile, string password)
    {
        string open;
        return Sign(data, keyFile, password, out open);
    }

    private static string Sign(byte[] data, string keyFile, string password, out string open)
    {
        using (var rsa = Load(keyFile, password))
        {
            open = Open(rsa);
            return Convert.ToBase64String(rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        }
    }

    /// <summary>Вписан ли открытый ключ в собранный лаунчер. Без этого следующую версию он бы уже не принял.</summary>
    public static bool Knows(byte[] exe, string open)
    {
        // Латинская кодировка превращает байты в символы один к одному, поэтому искать можно как в обычной строке.
        var latin = Encoding.GetEncoding(28591);
        return latin.GetString(exe).IndexOf(latin.GetString(Encoding.Unicode.GetBytes(open)), StringComparison.Ordinal) >= 0;
    }

    // ---------- Программа ----------

    static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        try
        {
            var list = args.ToList();
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OpenLauncher-key");
            var at = list.IndexOf("--folder"); // другая папка для ключа, например на флешке
            if (at >= 0 && at + 1 < list.Count) { folder = Path.GetFullPath(list[at + 1]); list.RemoveRange(at, 2); }
            var key = Path.Combine(folder, "openlauncher-update.key");
            if (list.FirstOrDefault() == "new") NewKey(key);
            else SignFile(key, list.FirstOrDefault() ?? "OpenLauncher.exe");
            return 0;
        }
        catch (Exception e)
        {
            Console.WriteLine("\nНе получилось. " + e.Message);
            return 1;
        }
    }

    private static void NewKey(string path)
    {
        if (File.Exists(path)) throw new IOException("Ключ уже есть, второй не нужен: " + path);
        for (var d = new DirectoryInfo(Path.GetDirectoryName(path)); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, ".git")) || File.Exists(Path.Combine(d.FullName, ".git")))
                throw new IOException("Эта папка внутри репозитория, ключ мог бы попасть на GitHub: " + d.FullName);
        Console.WriteLine("Придумайте пароль для ключа, не короче " + MinPassword + " знаков. Вместо букв видны звёздочки.");
        Console.WriteLine("Запишите его: восстановить забытый пароль нельзя.\n");
        var password = Ask("Пароль: ");
        if (password.Length < MinPassword) throw new IOException("Пароль слишком короткий. Запустите ещё раз.");
        if (Ask("Ещё раз: ") != password) throw new IOException("Пароли не совпали. Запустите ещё раз.");

        string open;
        var text = Create(password, out open);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using (var f = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write), new UTF8Encoding(false))) f.Write(text);
        Sign(new byte[1], File.ReadAllText(path), password); // записанный файл открывается
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(path), "public.txt"), open + "\r\n");
        Console.WriteLine("\nГотово. Ключ: " + path);
        Console.WriteLine("Скопируйте этот файл на флешку. Никому его не отправляйте.");
        Console.WriteLine("\nОткрытая часть, она не секретная и лежит рядом в public.txt:\n" + open);
    }

    private static void SignFile(string key, string exe)
    {
        exe = Path.GetFullPath(exe);
        if (!File.Exists(key)) throw new IOException("Нет ключа " + key + ". Верните его с копии.");
        if (!File.Exists(exe)) throw new IOException("Нет файла " + exe);
        var version = AssemblyName.GetAssemblyName(exe).Version;
        Console.WriteLine("Подписываю Open Launcher " + version.ToString(3) + "\n" + exe + "\n");
        var data = File.ReadAllBytes(exe);
        string open;
        var signature = Sign(data, File.ReadAllText(key), Ask("Пароль от ключа: "), out open);
        if (!Knows(data, open)) throw new IOException("В этой сборке не вписан ваш открытый ключ: такой лаунчер не принял бы следующие версии.");
        File.WriteAllText(exe + ".sig", signature + "\r\n");
        Console.WriteLine("\nГотово: " + exe + ".sig");
    }

    private static string Ask(string question)
    {
        Console.Write(question);
        if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
        var s = new StringBuilder();
        while (true)
        {
            var k = Console.ReadKey(true);
            if (k.Key == ConsoleKey.Enter) { Console.WriteLine(); return s.ToString(); }
            if (k.Key == ConsoleKey.Backspace) { if (s.Length > 0) { s.Length--; Console.Write("\b \b"); } }
            else if (!char.IsControl(k.KeyChar)) { s.Append(k.KeyChar); Console.Write("*"); }
        }
    }
}
