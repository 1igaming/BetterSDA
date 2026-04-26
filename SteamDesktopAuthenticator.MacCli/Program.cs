using Newtonsoft.Json;
using SteamAuth;
using System.Security.Cryptography;

namespace SteamDesktopAuthenticator.MacCli;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            string basePath = ResolveMaFilesPath(args);
            string command = ResolveCommand(args);
            string? accountFilter = ResolveOption(args, "--account");
            string? passkey = ResolveOption(args, "--passkey");

            if (!Directory.Exists(basePath))
            {
                Console.Error.WriteLine($"maFiles directory not found: {basePath}");
                return 1;
            }

            ManifestData manifest = LoadManifest(basePath);
            Dictionary<string, SteamGuardAccount> accounts = LoadAccounts(basePath, manifest, passkey);

            if (accounts.Count == 0)
            {
                Console.WriteLine("No accounts found.");
                return 0;
            }

            return command switch
            {
                "list" => RunList(accounts),
                "code" => RunCode(accounts, accountFilter),
                _ => PrintUsageAndFail()
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }

    private static int RunList(Dictionary<string, SteamGuardAccount> accounts)
    {
        foreach ((string name, SteamGuardAccount account) in accounts.OrderBy(kvp => kvp.Key, StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"{name} ({account.Session.SteamID})");
        }

        return 0;
    }

    private static int RunCode(Dictionary<string, SteamGuardAccount> accounts, string? accountFilter)
    {
        if (string.IsNullOrWhiteSpace(accountFilter))
        {
            Console.Error.WriteLine("Missing required option: --account \"accountNameOrSteamId\"");
            return 1;
        }

        SteamGuardAccount? selected = accounts
            .Values
            .FirstOrDefault(a =>
                string.Equals(a.AccountName, accountFilter, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a.Session.SteamID.ToString(), accountFilter, StringComparison.OrdinalIgnoreCase));

        if (selected is null)
        {
            Console.Error.WriteLine($"Account not found: {accountFilter}");
            return 1;
        }

        long steamTime = TimeAligner.GetSteamTime();
        string code = selected.GenerateSteamGuardCodeForTime(steamTime);
        Console.WriteLine(code);
        return 0;
    }

    private static string ResolveCommand(string[] args)
    {
        foreach (string arg in args)
        {
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                return arg.Trim().ToLowerInvariant();
            }
        }

        return "list";
    }

    private static string ResolveMaFilesPath(string[] args)
    {
        string? explicitPath = ResolveOption(args, "--mafiles-path");
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            return Path.GetFullPath(explicitPath);
        }

        string cwdDefault = Path.Combine(Directory.GetCurrentDirectory(), "maFiles");
        if (Directory.Exists(cwdDefault))
        {
            return cwdDefault;
        }

        return Path.Combine(AppContext.BaseDirectory, "maFiles");
    }

    private static string? ResolveOption(string[] args, string optionName)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (!string.Equals(args[i], optionName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (i + 1 >= args.Length)
            {
                throw new ArgumentException($"Missing value for option: {optionName}");
            }

            return args[i + 1];
        }

        return null;
    }

    private static ManifestData LoadManifest(string maFilesPath)
    {
        string manifestFile = Path.Combine(maFilesPath, "manifest.json");
        if (!File.Exists(manifestFile))
        {
            throw new InvalidOperationException($"manifest.json not found in {maFilesPath}");
        }

        string manifestContents = File.ReadAllText(manifestFile);
        ManifestData? manifest = JsonConvert.DeserializeObject<ManifestData>(manifestContents);
        if (manifest is null)
        {
            throw new InvalidOperationException("Unable to parse manifest.json");
        }

        manifest.Entries ??= new List<ManifestEntryData>();
        return manifest;
    }

    private static Dictionary<string, SteamGuardAccount> LoadAccounts(string maFilesPath, ManifestData manifest, string? passkey)
    {
        if (manifest.Encrypted && string.IsNullOrWhiteSpace(passkey))
        {
            throw new InvalidOperationException("Manifest is encrypted. Provide --passkey.");
        }

        Dictionary<string, SteamGuardAccount> result = new(StringComparer.OrdinalIgnoreCase);

        foreach (ManifestEntryData entry in manifest.Entries!)
        {
            string fullPath = Path.Combine(maFilesPath, entry.Filename ?? string.Empty);
            if (!File.Exists(fullPath))
            {
                continue;
            }

            string contents = File.ReadAllText(fullPath);
            if (manifest.Encrypted)
            {
                contents = FileEncryptorCompat.DecryptData(passkey!, entry.Salt!, entry.IV!, contents)
                    ?? throw new InvalidOperationException($"Failed to decrypt maFile for SteamID {entry.SteamID}");
            }

            SteamGuardAccount? account = JsonConvert.DeserializeObject<SteamGuardAccount>(contents);
            if (account is null)
            {
                continue;
            }

            string accountKey = string.IsNullOrWhiteSpace(account.AccountName)
                ? account.Session.SteamID.ToString()
                : account.AccountName;

            result[accountKey] = account;
        }

        return result;
    }

    private static int PrintUsageAndFail()
    {
        Console.WriteLine("SteamDesktopAuthenticator.MacCli");
        Console.WriteLine("Usage:");
        Console.WriteLine("  dotnet run --project SteamDesktopAuthenticator.MacCli [list] [--mafiles-path <path>] [--passkey <key>]");
        Console.WriteLine("  dotnet run --project SteamDesktopAuthenticator.MacCli code --account <nameOrSteamId> [--mafiles-path <path>] [--passkey <key>]");
        return 1;
    }
}

internal sealed class ManifestData
{
    [JsonProperty("encrypted")]
    public bool Encrypted { get; set; }

    [JsonProperty("entries")]
    public List<ManifestEntryData>? Entries { get; set; }
}

internal sealed class ManifestEntryData
{
    [JsonProperty("encryption_iv")]
    public string? IV { get; set; }

    [JsonProperty("encryption_salt")]
    public string? Salt { get; set; }

    [JsonProperty("filename")]
    public string? Filename { get; set; }

    [JsonProperty("steamid")]
    public ulong SteamID { get; set; }
}

internal static class FileEncryptorCompat
{
    private const int PBKDF2_ITERATIONS = 50000;
    private const int KEY_SIZE_BYTES = 32;

    private static byte[] GetEncryptionKey(string password, string salt)
    {
        return new Rfc2898DeriveBytes(
            password,
            Convert.FromBase64String(salt),
            PBKDF2_ITERATIONS,
            HashAlgorithmName.SHA1).GetBytes(KEY_SIZE_BYTES);
    }

    public static string? DecryptData(string password, string passwordSalt, string iv, string encryptedData)
    {
        byte[] cipherText = Convert.FromBase64String(encryptedData);
        byte[] key = GetEncryptionKey(password, passwordSalt);

        using Aes aes256 = Aes.Create();
        aes256.IV = Convert.FromBase64String(iv);
        aes256.Key = key;
        aes256.Padding = PaddingMode.PKCS7;
        aes256.Mode = CipherMode.CBC;
        ICryptoTransform decryptor = aes256.CreateDecryptor(aes256.Key, aes256.IV);

        try
        {
            using MemoryStream msDecrypt = new(cipherText);
            using CryptoStream csDecrypt = new(msDecrypt, decryptor, CryptoStreamMode.Read);
            using StreamReader srDecrypt = new(csDecrypt);
            return srDecrypt.ReadToEnd();
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
