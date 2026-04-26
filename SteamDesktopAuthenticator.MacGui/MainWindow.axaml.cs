using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Newtonsoft.Json;
using OtpNet;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SteamAuth;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Security.Cryptography;
using ZXing;
using ZXing.Common;

namespace SteamDesktopAuthenticator.MacGui;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<string> _accountNames = new();
    private readonly Dictionary<string, SteamGuardAccount> _accounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ObservableCollection<string> _totpNames = new();
    private readonly List<TotpEntry> _totpEntries = new();
    private readonly DispatcherTimer _timer;
    private readonly string _totpStorePath;
    private readonly string _maFileStackPath;
    private readonly List<string> _selectedMaFilePaths = new();
    private bool _suppressPathTextChanged;

    public MainWindow()
    {
        InitializeComponent();
        AccountsListBox.ItemsSource = _accountNames;
        TotpListBox.ItemsSource = _totpNames;
        MaFilesPathTextBox.Text = GetDefaultMaFilesPath();
        _totpStorePath = GetTotpStorePath();
        _maFileStackPath = GetMaFileStackPath();
        LoadTotpStore();
        LoadMaFileStack();
        RefreshTotpList();
        TotpDigitsNumeric.Value = 6;
        TotpPeriodNumeric.Value = 30;
        if (_selectedMaFilePaths.Count > 0)
        {
            LoadSelectedMaFiles(_selectedMaFilePaths, false);
            RefreshSelectedMaFilesSummary();
            StatusText.Text = $"Loaded {_accounts.Count} persisted account(s).";
        }

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += Timer_Tick;
        _timer.Start();
    }

    private async void BrowseFolder_Click(object? sender, RoutedEventArgs e)
    {
        IReadOnlyList<IStorageFolder> folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            AllowMultiple = false,
            Title = "Choose maFiles directory or folder containing .maFile files"
        });

        if (folders.Count == 0)
        {
            return;
        }

        _selectedMaFilePaths.Clear();
        SetPathText(folders[0].Path.LocalPath);
    }

    private async void BrowseMaFile_Click(object? sender, RoutedEventArgs e)
    {
        IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = true,
            Title = "Choose account .maFile files",
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Steam Authenticator File")
                {
                    Patterns = new[] { "*.maFile" }
                },
                new FilePickerFileType("All Files")
                {
                    Patterns = new[] { "*.*" }
                }
            }
        });

        if (files.Count == 0)
        {
            return;
        }

        bool changed = false;
        foreach (string file in files.Select(x => x.Path.LocalPath))
        {
            string normalized = NormalizePath(file);
            if (_selectedMaFilePaths.Contains(normalized, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            _selectedMaFilePaths.Add(normalized);
            changed = true;
        }

        if (changed)
        {
            SaveMaFileStack();
        }

        RefreshSelectedMaFilesSummary();

        try
        {
            LoadSelectedMaFiles(_selectedMaFilePaths);
            StatusText.Text = $"Loaded {_accounts.Count} stacked account(s).";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Load failed: {ex.Message}";
        }
    }

    private void Load_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            string maFilesPath = (MaFilesPathTextBox.Text ?? string.Empty).Trim();
            string passkey = PasskeyTextBox.Text ?? string.Empty;
            if (_selectedMaFilePaths.Count > 0)
            {
                LoadSelectedMaFiles(_selectedMaFilePaths);
            }
            else
            {
                LoadAccounts(maFilesPath, passkey);
            }

            StatusText.Text = $"Loaded {_accounts.Count} account(s).";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Load failed: {ex.Message}";
        }
    }

    private void MaFilesPathTextBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_suppressPathTextChanged)
        {
            return;
        }

        _selectedMaFilePaths.Clear();
    }

    private async void CopyCode_Click(object? sender, RoutedEventArgs e)
    {
        await CopyTextToClipboard(CodeText.Text ?? string.Empty, "No code to copy.", "Code copied to clipboard.", false);
    }

    private void SponsorLink_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "https://sbox.trading",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Unable to open link: {ex.Message}";
        }
    }

    private void AccountsListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        UpdateSelectedAccountDisplay();
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        UpdateSelectedAccountDisplay();
        UpdateSelectedTotpDisplay();
    }

    private void UpdateSelectedAccountDisplay()
    {
        if (AccountsListBox.SelectedItem is not string selectedName || !_accounts.TryGetValue(selectedName, out SteamGuardAccount? account))
        {
            SelectedAccountText.Text = "-";
            CodeText.Text = "------";
            CodeProgressBar.Value = 0;
            return;
        }

        long steamTime = TimeAligner.GetSteamTime();
        string code = account.GenerateSteamGuardCodeForTime(steamTime);
        long chunk = steamTime / 30;
        int elapsed = (int)(steamTime - chunk * 30);

        SelectedAccountText.Text = $"{account.AccountName} ({account.Session.SteamID})";
        CodeText.Text = code;
        CodeProgressBar.Value = 30 - elapsed;
    }

    private void TotpListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        int idx = TotpListBox.SelectedIndex;
        if (idx < 0 || idx >= _totpEntries.Count)
        {
            TotpLabelTextBox.Text = string.Empty;
            TotpIssuerTextBox.Text = string.Empty;
            TotpSecretTextBox.Text = string.Empty;
            TotpDigitsNumeric.Value = 6;
            TotpPeriodNumeric.Value = 30;
            UpdateSelectedTotpDisplay();
            return;
        }

        TotpEntry entry = _totpEntries[idx];
        TotpLabelTextBox.Text = entry.Label;
        TotpIssuerTextBox.Text = entry.Issuer;
        TotpSecretTextBox.Text = entry.Secret;
        TotpDigitsNumeric.Value = entry.Digits;
        TotpPeriodNumeric.Value = entry.Period;
        UpdateSelectedTotpDisplay();
    }

    private async void ImportTotpQr_Click(object? sender, RoutedEventArgs e)
    {
        IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            Title = "Select screenshot/image with TOTP QR",
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Image Files") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp" } }
            }
        });

        if (files.Count == 0)
        {
            return;
        }

        try
        {
            string path = files[0].Path.LocalPath;
            string payload = DecodeQrFromImage(path);
            TotpImport parsed = ParseTotpUri(payload);
            TotpLabelTextBox.Text = parsed.Label;
            TotpIssuerTextBox.Text = parsed.Issuer;
            TotpSecretTextBox.Text = parsed.Secret;
            TotpDigitsNumeric.Value = parsed.Digits;
            TotpPeriodNumeric.Value = parsed.Period;
            TotpStatusText.Text = "QR parsed. Review fields and click Add / Update.";
        }
        catch (Exception ex)
        {
            TotpStatusText.Text = $"Import failed: {ex.Message}";
        }
    }

    private void AddOrUpdateTotp_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            string label = (TotpLabelTextBox.Text ?? string.Empty).Trim();
            string issuer = (TotpIssuerTextBox.Text ?? string.Empty).Trim();
            string secret = NormalizeSecret(TotpSecretTextBox.Text ?? string.Empty);
            int digits = (int)(TotpDigitsNumeric.Value ?? 6);
            int period = (int)(TotpPeriodNumeric.Value ?? 30);

            if (string.IsNullOrWhiteSpace(label))
            {
                throw new InvalidOperationException("Label is required.");
            }

            if (string.IsNullOrWhiteSpace(secret))
            {
                throw new InvalidOperationException("Secret is required.");
            }

            _ = Base32Encoding.ToBytes(secret);
            int idx = TotpListBox.SelectedIndex;
            TotpEntry entry = new()
            {
                Label = label,
                Issuer = issuer,
                Secret = secret,
                Digits = digits,
                Period = period
            };

            if (idx >= 0 && idx < _totpEntries.Count)
            {
                _totpEntries[idx] = entry;
            }
            else
            {
                _totpEntries.Add(entry);
                TotpListBox.SelectedIndex = _totpEntries.Count - 1;
            }

            SaveTotpStore();
            RefreshTotpList();
            UpdateSelectedTotpDisplay();
            TotpStatusText.Text = "TOTP entry saved.";
        }
        catch (Exception ex)
        {
            TotpStatusText.Text = $"Save failed: {ex.Message}";
        }
    }

    private void DeleteTotp_Click(object? sender, RoutedEventArgs e)
    {
        int idx = TotpListBox.SelectedIndex;
        if (idx < 0 || idx >= _totpEntries.Count)
        {
            TotpStatusText.Text = "No TOTP entry selected.";
            return;
        }

        _totpEntries.RemoveAt(idx);
        SaveTotpStore();
        RefreshTotpList();
        TotpStatusText.Text = "TOTP entry deleted.";
    }

    private async void CopyTotpCode_Click(object? sender, RoutedEventArgs e)
    {
        await CopyTextToClipboard(TotpCodeText.Text ?? string.Empty, "No TOTP code to copy.", "TOTP code copied to clipboard.", true);
    }

    private async void CodeText_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        await CopyTextToClipboard(CodeText.Text ?? string.Empty, "No code to copy.", "Code copied to clipboard.", false);
    }

    private async void TotpCodeText_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        await CopyTextToClipboard(TotpCodeText.Text ?? string.Empty, "No TOTP code to copy.", "TOTP code copied to clipboard.", true);
    }

    private void UpdateSelectedTotpDisplay()
    {
        int idx = TotpListBox.SelectedIndex;
        if (idx < 0 || idx >= _totpEntries.Count)
        {
            TotpSelectedLabelText.Text = "-";
            TotpCodeText.Text = "------";
            TotpProgressBar.Value = 0;
            TotpProgressBar.Maximum = 30;
            return;
        }

        TotpEntry entry = _totpEntries[idx];
        byte[] secretBytes = Base32Encoding.ToBytes(entry.Secret);
        Totp totp = new(secretBytes, step: entry.Period, mode: OtpHashMode.Sha1, totpSize: entry.Digits);
        string code = totp.ComputeTotp(DateTime.UtcNow);
        long unixNow = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        int elapsed = (int)(unixNow % entry.Period);
        int remaining = entry.Period - elapsed;

        TotpSelectedLabelText.Text = string.IsNullOrWhiteSpace(entry.Issuer) ? entry.Label : $"{entry.Issuer} - {entry.Label}";
        TotpCodeText.Text = code;
        TotpProgressBar.Maximum = entry.Period;
        TotpProgressBar.Value = remaining;
    }

    private void LoadAccounts(string maFilesPath, string passkey)
    {
        if (File.Exists(maFilesPath))
        {
            LoadSingleMaFile(maFilesPath);
            return;
        }

        if (!Directory.Exists(maFilesPath))
        {
            throw new InvalidOperationException("Path not found. Select a .maFile or a directory.");
        }

        string manifestFile = Path.Combine(maFilesPath, "manifest.json");
        if (!File.Exists(manifestFile))
        {
            LoadMaFilesWithoutManifest(maFilesPath);
            return;
        }

        string manifestContents = File.ReadAllText(manifestFile);
        ManifestData? manifest = JsonConvert.DeserializeObject<ManifestData>(manifestContents);
        if (manifest is null)
        {
            throw new InvalidOperationException("manifest.json could not be parsed.");
        }

        if (manifest.Encrypted && string.IsNullOrWhiteSpace(passkey))
        {
            throw new InvalidOperationException("Passkey is required for encrypted manifest.");
        }

        _accounts.Clear();
        _accountNames.Clear();

        foreach (ManifestEntryData entry in manifest.Entries ?? Enumerable.Empty<ManifestEntryData>())
        {
            if (string.IsNullOrWhiteSpace(entry.Filename))
            {
                continue;
            }

            string accountFile = Path.Combine(maFilesPath, entry.Filename);
            if (!File.Exists(accountFile))
            {
                continue;
            }

            string accountText = File.ReadAllText(accountFile);
            if (manifest.Encrypted)
            {
                if (string.IsNullOrWhiteSpace(entry.Salt) || string.IsNullOrWhiteSpace(entry.IV))
                {
                    continue;
                }

                accountText = FileEncryptorCompat.DecryptData(passkey, entry.Salt, entry.IV, accountText)
                    ?? throw new InvalidOperationException($"Unable to decrypt account file: {entry.Filename}");
            }

            SteamGuardAccount? account = JsonConvert.DeserializeObject<SteamGuardAccount>(accountText);
            if (account is null)
            {
                continue;
            }

            string name = string.IsNullOrWhiteSpace(account.AccountName)
                ? account.Session.SteamID.ToString()
                : account.AccountName;

            _accounts[name] = account;
        }

        foreach (string name in _accounts.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            _accountNames.Add(name);
        }

        if (_accountNames.Count > 0)
        {
            AccountsListBox.SelectedIndex = 0;
        }
    }

    private void LoadSingleMaFile(string maFilePath)
    {
        string accountText = File.ReadAllText(maFilePath);
        SteamGuardAccount? account = JsonConvert.DeserializeObject<SteamGuardAccount>(accountText);
        if (account is null)
        {
            throw new InvalidOperationException("Selected file is not a valid plaintext .maFile.");
        }

        _accounts.Clear();
        _accountNames.Clear();

        string name = string.IsNullOrWhiteSpace(account.AccountName)
            ? account.Session.SteamID.ToString()
            : account.AccountName;

        _accounts[name] = account;
        _accountNames.Add(name);
        AccountsListBox.SelectedIndex = 0;
    }

    private void LoadSelectedMaFiles(IReadOnlyList<string> files, bool throwIfNoAccounts = true)
    {
        _accounts.Clear();
        _accountNames.Clear();
        bool removedMissing = false;

        foreach (string file in files.ToArray())
        {
            if (!File.Exists(file))
            {
                if (_selectedMaFilePaths.Remove(file))
                {
                    removedMissing = true;
                }
                continue;
            }

            string accountText = File.ReadAllText(file);
            SteamGuardAccount? account = JsonConvert.DeserializeObject<SteamGuardAccount>(accountText);
            if (account is null)
            {
                continue;
            }

            string name = string.IsNullOrWhiteSpace(account.AccountName)
                ? account.Session.SteamID.ToString()
                : account.AccountName;

            _accounts[name] = account;
        }

        foreach (string name in _accounts.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            _accountNames.Add(name);
        }

        if (_accountNames.Count == 0 && throwIfNoAccounts)
        {
            throw new InvalidOperationException("No valid plaintext .maFile files were selected.");
        }

        if (_accountNames.Count > 0)
        {
            AccountsListBox.SelectedIndex = 0;
        }

        if (removedMissing)
        {
            SaveMaFileStack();
        }
    }

    private void LoadMaFilesWithoutManifest(string folderPath)
    {
        _accounts.Clear();
        _accountNames.Clear();

        foreach (string file in Directory.GetFiles(folderPath, "*.maFile", SearchOption.TopDirectoryOnly))
        {
            string accountText = File.ReadAllText(file);
            SteamGuardAccount? account = JsonConvert.DeserializeObject<SteamGuardAccount>(accountText);
            if (account is null)
            {
                continue;
            }

            string name = string.IsNullOrWhiteSpace(account.AccountName)
                ? account.Session.SteamID.ToString()
                : account.AccountName;

            _accounts[name] = account;
        }

        foreach (string name in _accounts.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            _accountNames.Add(name);
        }

        if (_accountNames.Count == 0)
        {
            throw new InvalidOperationException("No valid plaintext .maFile files found in selected folder.");
        }

        AccountsListBox.SelectedIndex = 0;
    }

    private static string GetDefaultMaFilesPath()
    {
        string local = Path.Combine(Directory.GetCurrentDirectory(), "maFiles");
        return Directory.Exists(local) ? local : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    private void SetPathText(string value)
    {
        _suppressPathTextChanged = true;
        MaFilesPathTextBox.Text = value;
        _suppressPathTextChanged = false;
    }

    private static string GetTotpStorePath()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string folder = Path.Combine(appData, "SteamDesktopAuthenticatorMac");
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, "totp-entries.json");
    }

    private static string GetMaFileStackPath()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string folder = Path.Combine(appData, "SteamDesktopAuthenticatorMac");
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, "stacked-mafiles.json");
    }

    private void LoadMaFileStack()
    {
        if (!File.Exists(_maFileStackPath))
        {
            return;
        }

        try
        {
            string json = File.ReadAllText(_maFileStackPath);
            List<string>? items = JsonConvert.DeserializeObject<List<string>>(json);
            _selectedMaFilePaths.Clear();
            if (items is null)
            {
                return;
            }

            foreach (string file in items)
            {
                string normalized = NormalizePath(file);
                if (_selectedMaFilePaths.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                _selectedMaFilePaths.Add(normalized);
            }
        }
        catch
        {
            StatusText.Text = "Failed to load saved .maFile stack.";
        }
    }

    private void SaveMaFileStack()
    {
        string json = JsonConvert.SerializeObject(_selectedMaFilePaths, Formatting.Indented);
        File.WriteAllText(_maFileStackPath, json);
    }

    private void RefreshSelectedMaFilesSummary()
    {
        if (_selectedMaFilePaths.Count == 0)
        {
            return;
        }

        if (_selectedMaFilePaths.Count == 1)
        {
            SetPathText(_selectedMaFilePaths[0]);
            return;
        }

        SetPathText($"{_selectedMaFilePaths.Count} stacked .maFile files");
    }

    private static string NormalizePath(string path)
    {
        return Path.GetFullPath(path.Trim());
    }

    private async Task CopyTextToClipboard(string text, string emptyMessage, string successMessage, bool isTotp)
    {
        if (string.IsNullOrWhiteSpace(text) || text == "------")
        {
            if (isTotp)
            {
                TotpStatusText.Text = emptyMessage;
            }
            else
            {
                StatusText.Text = emptyMessage;
            }

            return;
        }

        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
            if (isTotp)
            {
                TotpStatusText.Text = successMessage;
            }
            else
            {
                StatusText.Text = successMessage;
            }
        }
    }

    private void LoadTotpStore()
    {
        if (!File.Exists(_totpStorePath))
        {
            return;
        }

        try
        {
            string json = File.ReadAllText(_totpStorePath);
            List<TotpEntry>? entries = JsonConvert.DeserializeObject<List<TotpEntry>>(json);
            _totpEntries.Clear();
            if (entries is not null)
            {
                _totpEntries.AddRange(entries.Where(x => !string.IsNullOrWhiteSpace(x.Secret) && !string.IsNullOrWhiteSpace(x.Label)));
            }
        }
        catch
        {
            TotpStatusText.Text = "Failed to load TOTP vault file.";
        }
    }

    private void SaveTotpStore()
    {
        string json = JsonConvert.SerializeObject(_totpEntries, Formatting.Indented);
        File.WriteAllText(_totpStorePath, json);
    }

    private void RefreshTotpList()
    {
        List<TotpEntry> ordered = _totpEntries
            .OrderBy(x => x.Issuer, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();

        _totpEntries.Clear();
        _totpEntries.AddRange(ordered);
        _totpNames.Clear();
        foreach (TotpEntry item in _totpEntries)
        {
            _totpNames.Add(string.IsNullOrWhiteSpace(item.Issuer) ? item.Label : $"{item.Issuer} - {item.Label}");
        }

        if (_totpNames.Count > 0 && TotpListBox.SelectedIndex < 0)
        {
            TotpListBox.SelectedIndex = 0;
        }
    }

    private static string NormalizeSecret(string secret)
    {
        return new string(secret.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray()).ToUpperInvariant();
    }

    private static string DecodeQrFromImage(string path)
    {
        using SixLabors.ImageSharp.Image<Rgba32> image = SixLabors.ImageSharp.Image.Load<Rgba32>(path);
        byte[] pixels = new byte[image.Width * image.Height * 4];
        image.CopyPixelDataTo(pixels);

        RGBLuminanceSource source = new(pixels, image.Width, image.Height, RGBLuminanceSource.BitmapFormat.RGBA32);
        BarcodeReaderGeneric reader = new()
        {
            AutoRotate = true,
            Options = new DecodingOptions
            {
                TryHarder = true,
                PossibleFormats = new List<BarcodeFormat> { BarcodeFormat.QR_CODE }
            }
        };

        Result? result = reader.Decode(source);
        if (result is null || string.IsNullOrWhiteSpace(result.Text))
        {
            throw new InvalidOperationException("No QR code payload found in image.");
        }

        return result.Text;
    }

    private static TotpImport ParseTotpUri(string payload)
    {
        if (!Uri.TryCreate(payload, UriKind.Absolute, out Uri? uri))
        {
            throw new InvalidOperationException("QR payload is not a URI.");
        }

        if (!string.Equals(uri.Scheme, "otpauth", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("QR payload is not an otpauth URI.");
        }

        string type = uri.Host.Trim().ToLowerInvariant();
        if (type != "totp")
        {
            throw new InvalidOperationException("Only TOTP QR payloads are supported.");
        }

        Dictionary<string, string> query = ParseQuery(uri.Query);
        if (!query.TryGetValue("secret", out string? secret))
        {
            throw new InvalidOperationException("TOTP secret missing in QR payload.");
        }

        string rawLabel = Uri.UnescapeDataString(uri.AbsolutePath.Trim('/'));
        string issuerFromLabel = string.Empty;
        string label = rawLabel;

        int colon = rawLabel.IndexOf(':');
        if (colon > 0)
        {
            issuerFromLabel = rawLabel[..colon].Trim();
            label = rawLabel[(colon + 1)..].Trim();
        }

        string issuer = query.TryGetValue("issuer", out string? issuerQuery) ? issuerQuery : issuerFromLabel;
        int digits = query.TryGetValue("digits", out string? digitsStr) && int.TryParse(digitsStr, out int d) ? d : 6;
        int period = query.TryGetValue("period", out string? periodStr) && int.TryParse(periodStr, out int p) ? p : 30;

        return new TotpImport
        {
            Label = string.IsNullOrWhiteSpace(label) ? "Imported account" : label,
            Issuer = issuer ?? string.Empty,
            Secret = NormalizeSecret(secret),
            Digits = digits,
            Period = period
        };
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        Dictionary<string, string> map = new(StringComparer.OrdinalIgnoreCase);
        string q = query.TrimStart('?');
        if (string.IsNullOrWhiteSpace(q))
        {
            return map;
        }

        string[] pairs = q.Split('&', StringSplitOptions.RemoveEmptyEntries);
        foreach (string pair in pairs)
        {
            int idx = pair.IndexOf('=');
            if (idx <= 0)
            {
                continue;
            }

            string key = Uri.UnescapeDataString(pair[..idx]);
            string val = Uri.UnescapeDataString(pair[(idx + 1)..]);
            map[key] = val;
        }

        return map;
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

internal sealed class TotpEntry
{
    [JsonProperty("label")]
    public string Label { get; set; } = string.Empty;

    [JsonProperty("issuer")]
    public string Issuer { get; set; } = string.Empty;

    [JsonProperty("secret")]
    public string Secret { get; set; } = string.Empty;

    [JsonProperty("digits")]
    public int Digits { get; set; } = 6;

    [JsonProperty("period")]
    public int Period { get; set; } = 30;
}

internal sealed class TotpImport
{
    public string Label { get; set; } = string.Empty;
    public string Issuer { get; set; } = string.Empty;
    public string Secret { get; set; } = string.Empty;
    public int Digits { get; set; } = 6;
    public int Period { get; set; } = 30;
}
