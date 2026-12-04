using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace MicroCRM.Bridge;

internal static class Program
{
    private static Mutex? _mutex;

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        var settings = SettingsStore.Load();

        if (args.Length > 0 && args[0].Equals("--call-answer", StringComparison.OrdinalIgnoreCase))
        {
            var number = args.Skip(1).FirstOrDefault(IsPhoneLike);
            if (!string.IsNullOrWhiteSpace(number))
                CallHandler.HandleAsync(number, settings).GetAwaiter().GetResult();
            return;
        }

        _mutex = new Mutex(initiallyOwned: true, name: "Local\\MicroCRMBridge_Main", out var createdNew);
        if (!createdNew)
        {
            // The settings window is already running. A second launch must exit;
            // starting another copy here would recursively spawn processes.
            _mutex.Dispose();
            _mutex = null;
            return;
        }

        try
        {
            Application.Run(new MainForm(settings));
        }
        finally
        {
            _mutex.ReleaseMutex();
            _mutex.Dispose();
            _mutex = null;
        }
    }

    private static bool IsPhoneLike(string value) => Regex.IsMatch(value, @"^\+?[0-9][0-9() .-]{4,}$");
}

internal sealed class AppSettings
{
    public string AccountHost { get; set; } = "";
    public string Browser { get; set; } = "Системный браузер";
    public string BrowserPath { get; set; } = "";
    public string MicroSipIniPath { get; set; } = "";
    public string MatchMode { get; set; } = "List";
    public string ClientId { get; set; } = "";
    public string ClientSecretProtected { get; set; } = "";
    public string AccessTokenProtected { get; set; } = "";
    public string RefreshTokenProtected { get; set; } = "";
    public long TokenExpiresAt { get; set; }
    public bool RunAtStartup { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    public string RedirectUri { get; set; } = "https://example.com/";

    [JsonIgnore] public string ClientSecret { get => Dpapi.Unprotect(ClientSecretProtected); set => ClientSecretProtected = Dpapi.Protect(value); }
    [JsonIgnore] public string AccessToken { get => Dpapi.Unprotect(AccessTokenProtected); set => AccessTokenProtected = Dpapi.Protect(value); }
    [JsonIgnore] public string RefreshToken { get => Dpapi.Unprotect(RefreshTokenProtected); set => RefreshTokenProtected = Dpapi.Protect(value); }
}

internal static class SettingsStore
{
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MicroCRM Bridge");
    private static readonly string FilePath = Path.Combine(Folder, "settings.json");
    private static readonly Mutex SaveMutex = new(false, "Local\\MicroCRMBridge_SettingsSave");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (Exception ex) { AppLog.Write("Не удалось прочитать настройки: " + ex.Message); }
        return new();
    }

    public static void Save(AppSettings settings, bool preserveLatestTokens = true)
    {
        var ownsMutex = false;
        try
        {
            try { ownsMutex = SaveMutex.WaitOne(TimeSpan.FromSeconds(15)); }
            catch (AbandonedMutexException) { ownsMutex = true; }
            if (!ownsMutex) throw new TimeoutException("Не удалось получить блокировку файла настроек за 15 секунд.");

            Directory.CreateDirectory(Folder);
            if (preserveLatestTokens && File.Exists(FilePath))
            {
                try
                {
                    var latest = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
                    var sameIntegration = latest is not null
                        && string.Equals(latest.AccountHost, settings.AccountHost, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(latest.ClientId, settings.ClientId, StringComparison.Ordinal)
                        && string.Equals(latest.ClientSecret, settings.ClientSecret, StringComparison.Ordinal)
                        && string.Equals(latest.RedirectUri, settings.RedirectUri, StringComparison.Ordinal);
                    if (sameIntegration && latest!.TokenExpiresAt > settings.TokenExpiresAt
                        && !string.IsNullOrWhiteSpace(latest.RefreshTokenProtected))
                    {
                        // Do not let an older settings-window snapshot overwrite a
                        // refresh token that a call-answer process has just rotated.
                        settings.AccessTokenProtected = latest.AccessTokenProtected;
                        settings.RefreshTokenProtected = latest.RefreshTokenProtected;
                        settings.TokenExpiresAt = latest.TokenExpiresAt;
                    }
                }
                catch (Exception ex) { AppLog.Write("Не удалось согласовать OAuth-токены перед сохранением: " + ex.Message); }
            }

            // Each process gets a unique temporary file. The named mutex serializes
            // the merge-and-replace transaction across the settings UI and call jobs.
            var temp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
                File.Move(temp, FilePath, true);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }
        }
        finally
        {
            if (ownsMutex) SaveMutex.ReleaseMutex();
        }
    }

    public static string LogPath => Path.Combine(Folder, "bridge.log");
}

internal static class AppLog
{
    private static readonly object Gate = new();
    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsStore.LogPath)!);
                File.AppendAllText(SettingsStore.LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {SecretRedactor.Redact(message)}{Environment.NewLine}", Encoding.UTF8);
            }
        }
        catch { }
    }
}

internal sealed class MainForm : Form
{
    private readonly AppSettings _settings;
    private readonly TextBox _host = new() { Width = 350, PlaceholderText = "например: company.amocrm.ru" };
    private readonly ComboBox _browser = new() { Width = 350, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _browserPath = new() { Width = 260, PlaceholderText = "Путь к браузеру (необязательно)" };
    private readonly TextBox _ini = new() { Width = 350, PlaceholderText = "Путь к microsip.ini" };
    private readonly ComboBox _mode = new() { Width = 350, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _clientId = new() { Width = 350 };
    private readonly TextBox _clientSecret = new() { Width = 350, UseSystemPasswordChar = true };
    private readonly TextBox _redirectUri = new() { Width = 350 };
    private readonly TextBox _authCode = new() { Width = 350, PlaceholderText = "Вставь Authorization code из amoCRM" };
    private readonly CheckBox _startup = new() { Text = "Запускать вместе с Windows", AutoSize = true };
    private readonly CheckBox _tray = new() { Text = "Сворачивать в системный трей при закрытии", AutoSize = true };
    private readonly Label _connection = new() { AutoSize = true, ForeColor = Color.DarkRed, Text = "amoCRM: не подключена" };
    private readonly NotifyIcon _notify;
    private bool _allowClose;
    private string _lastDiagnostics = "";

    public MainForm(AppSettings settings)
    {
        _settings = settings;
        Text = "MicroCRM Bridge 0.3.0";
        Width = 570; Height = 760; MinimumSize = new Size(570, 650);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false;

        _browser.Items.AddRange(new object[] { "Системный браузер", "Яндекс Браузер", "Google Chrome", "Microsoft Edge", "Mozilla Firefox", "Другой браузер" });
        _mode.Items.AddRange(new object[] { "Показать список сделок", "Открыть самую новую сделку" });
        _host.Text = settings.AccountHost;
        _browser.SelectedItem = settings.Browser;
        if (_browser.SelectedIndex < 0) _browser.SelectedIndex = 0;
        _browserPath.Text = settings.BrowserPath;
        _ini.Text = settings.MicroSipIniPath;
        _mode.SelectedIndex = settings.MatchMode == "Newest" ? 1 : 0;
        _clientId.Text = settings.ClientId;
        _clientSecret.Text = settings.ClientSecret;
        _redirectUri.Text = settings.RedirectUri;
        _startup.Checked = settings.RunAtStartup;
        _tray.Checked = settings.MinimizeToTray;

        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(18) };
        Controls.Add(panel);
        AddField(panel, "Адрес аккаунта amoCRM", _host);
        AddField(panel, "Браузер для открытия карточек", _browser);
        var browserRow = new FlowLayoutPanel { Width = 500, Height = 36 };
        browserRow.Controls.Add(_browserPath);
        var browseBrowser = new Button { Text = "Обзор…", AutoSize = true };
        browseBrowser.Click += (_, _) => PickExe(_browserPath);
        browserRow.Controls.Add(browseBrowser); panel.Controls.Add(browserRow);
        AddField(panel, "Файл конфигурации MicroSIP", _ini);
        var iniRow = new FlowLayoutPanel { Width = 500, Height = 36 };
        var pickIni = new Button { Text = "Выбрать microsip.ini", AutoSize = true };
        pickIni.Click += (_, _) => PickIni();
        iniRow.Controls.Add(pickIni); panel.Controls.Add(iniRow);
        AddField(panel, "Если найдено несколько сделок", _mode);
        AddField(panel, "OAuth Client ID интеграции amoCRM", _clientId);
        AddField(panel, "OAuth Client Secret интеграции", _clientSecret);
        AddField(panel, "Redirect URI (должен совпадать с настройкой интеграции)", _redirectUri);
        AddField(panel, "Authorization code (вставить перед подключением)", _authCode);
        panel.Controls.Add(_startup); panel.Controls.Add(_tray);

        var oauthNote = new Label { AutoSize = true, MaximumSize = new Size(500, 0), ForeColor = Color.DimGray,
            Text = "Создай интеграцию в amoCRM, укажи этот HTTPS Redirect URI и права чтения контактов/сделок. После включения скопируй Authorization code из окна интеграции (код действует 20 минут)." };
        panel.Controls.Add(oauthNote);
        _connection.Text = HasTokens() ? "amoCRM: токены сохранены" : "amoCRM: не подключена";
        _connection.ForeColor = HasTokens() ? Color.DarkGreen : Color.DarkRed;
        panel.Controls.Add(_connection);

        var buttons = new FlowLayoutPanel { Width = 500, Height = 88, Padding = new Padding(0, 8, 0, 0) };
        var save = new Button { Text = "Сохранить настройки", AutoSize = true };
        save.Click += (_, _) => SaveSettings(true);
        var connect = new Button { Text = "Подключить amoCRM", AutoSize = true };
        connect.Click += async (_, _) => { if (SaveSettings(false)) await ConnectAmoAsync(_authCode.Text.Trim()); };
        var test = new Button { Text = "Диагностика прав API", AutoSize = true };
        test.Click += async (_, _) => { if (SaveSettings(false)) await TestConnectionAsync(); };
        var hook = new Button { Text = "Подключить MicroSIP", AutoSize = true };
        hook.Click += (_, _) => { if (SaveSettings(false)) InstallHook(); };
        buttons.Controls.Add(save); buttons.Controls.Add(connect); buttons.Controls.Add(test); buttons.Controls.Add(hook); panel.Controls.Add(buttons);

        var extras = new FlowLayoutPanel { Width = 500, Height = 38 };
        var log = new Button { Text = "Открыть журнал", AutoSize = true };
        log.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(SettingsStore.LogPath) { UseShellExecute = true }); } catch { MessageBox.Show("Журнал пока пуст."); } };
        var redirect = new Button { Text = "Копировать Redirect URI", AutoSize = true };
        var copyDiagnostics = new Button { Text = "Копировать диагностику", AutoSize = true };
        copyDiagnostics.Click += (_, _) => { if (string.IsNullOrWhiteSpace(_lastDiagnostics)) { MessageBox.Show("Сначала выполни диагностику прав API."); return; } Clipboard.SetText(_lastDiagnostics); MessageBox.Show("Отчёт диагностики скопирован. В нём нет OAuth-токенов и Client Secret."); };
        redirect.Click += (_, _) => { Clipboard.SetText(_redirectUri.Text.Trim()); MessageBox.Show("Redirect URI скопирован."); };
        extras.Controls.Add(log); extras.Controls.Add(redirect); extras.Controls.Add(copyDiagnostics); panel.Controls.Add(extras);

        _notify = new NotifyIcon { Text = "MicroCRM Bridge", Icon = SystemIcons.Application, Visible = true };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Открыть настройки", null, (_, _) => ShowFromTray());
        menu.Items.Add("Выход", null, (_, _) => { _allowClose = true; _notify.Visible = false; Close(); });
        _notify.ContextMenuStrip = menu;
        _notify.DoubleClick += (_, _) => ShowFromTray();
        FormClosing += (_, e) =>
        {
            if (!_allowClose && _tray.Checked && e.CloseReason == CloseReason.UserClosing)
            { e.Cancel = true; Hide(); _notify.ShowBalloonTip(1500, "MicroCRM Bridge", "Программа продолжает работать в фоне.", ToolTipIcon.Info); }
            else _notify.Visible = false;
        };
    }

    private bool HasTokens() => !string.IsNullOrWhiteSpace(_settings.RefreshToken) && !string.IsNullOrWhiteSpace(_settings.AccountHost);
    private static void AddField(Control parent, string label, Control input)
    {
        parent.Controls.Add(new Label { Text = label, AutoSize = true, Padding = new Padding(0, 8, 0, 4) });
        parent.Controls.Add(input);
    }
    private void PickExe(TextBox target)
    {
        using var dialog = new OpenFileDialog { Filter = "Программы (*.exe)|*.exe|Все файлы (*.*)|*.*" };
        if (dialog.ShowDialog() == DialogResult.OK) target.Text = dialog.FileName;
    }
    private void PickIni()
    {
        using var dialog = new OpenFileDialog { Filter = "Файл конфигурации (microsip.ini)|microsip.ini|INI файлы (*.ini)|*.ini" };
        if (dialog.ShowDialog() == DialogResult.OK) _ini.Text = dialog.FileName;
    }
    private bool SaveSettings(bool showMessage)
    {
        var redirectText = _redirectUri.Text.Trim();
        if (!Uri.TryCreate(redirectText, UriKind.Absolute, out var redirect) || redirect.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(redirect.UserInfo) || !string.IsNullOrEmpty(redirect.Fragment))
        { MessageBox.Show("Redirect URI должен быть полным HTTPS-адресом, например https://example.com/."); return false; }
        var host = AmoHost.Normalize(_host.Text);
        if (!string.IsNullOrWhiteSpace(_host.Text) && host is null)
        { MessageBox.Show("Укажи адрес вида company.amocrm.ru или company.amocrm.com."); return false; }
        var oldHost = _settings.AccountHost;
        var oldClientId = _settings.ClientId;
        var oldClientSecret = _settings.ClientSecret;
        var oldRedirect = _settings.RedirectUri;
        _settings.AccountHost = host ?? "";
        _settings.Browser = _browser.SelectedItem?.ToString() ?? "Системный браузер";
        _settings.BrowserPath = _browserPath.Text.Trim();
        _settings.MicroSipIniPath = _ini.Text.Trim();
        _settings.MatchMode = _mode.SelectedIndex == 1 ? "Newest" : "List";
        _settings.ClientId = _clientId.Text.Trim();
        _settings.ClientSecret = _clientSecret.Text;
        _settings.RedirectUri = redirectText;
        if (oldHost != _settings.AccountHost || oldClientId != _settings.ClientId || oldClientSecret != _settings.ClientSecret || oldRedirect != _settings.RedirectUri)
        {
            _settings.AccessToken = "";
            _settings.RefreshToken = "";
            _settings.TokenExpiresAt = 0;
        }
        _settings.RunAtStartup = _startup.Checked;
        _settings.MinimizeToTray = _tray.Checked;
        SettingsStore.Save(_settings);
        StartupManager.SetEnabled(_settings.RunAtStartup);
        if (showMessage) MessageBox.Show("Настройки сохранены.", "MicroCRM Bridge", MessageBoxButtons.OK, MessageBoxIcon.Information);
        return true;
    }
    private async Task ConnectAmoAsync(string code)
    {
        if (string.IsNullOrWhiteSpace(_settings.AccountHost) || string.IsNullOrWhiteSpace(_settings.ClientId) || string.IsNullOrWhiteSpace(_settings.ClientSecret) || string.IsNullOrWhiteSpace(code))
        { MessageBox.Show("Укажи адрес amoCRM, Client ID, Client Secret и Authorization code."); return; }
        try
        {
            _connection.Text = "amoCRM: получаем токены…";
            _connection.ForeColor = Color.DarkOrange;
            var tokens = await OAuthFlow.ExchangeCodeAsync(_settings, code);
            _authCode.Clear();
            _settings.AccessToken = tokens.AccessToken;
            _settings.RefreshToken = tokens.RefreshToken;
            _settings.TokenExpiresAt = DateTimeOffset.UtcNow.AddSeconds(tokens.ExpiresIn).ToUnixTimeSeconds();
            SettingsStore.Save(_settings, preserveLatestTokens: false);
            _connection.Text = "amoCRM: подключена"; _connection.ForeColor = Color.DarkGreen;
            MessageBox.Show("amoCRM успешно подключена.", "MicroCRM Bridge", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            _connection.Text = "amoCRM: ошибка подключения"; _connection.ForeColor = Color.DarkRed;
            AppLog.Write("OAuth: " + ex.Message);
            MessageBox.Show("Не удалось подключить amoCRM:\n" + ex.Message, "MicroCRM Bridge", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
    private async Task TestConnectionAsync()
    {
        try
        {
            var api = new AmoApi(_settings);
            var diagnostics = await api.DiagnoseAsync();
            _lastDiagnostics = diagnostics.ToRedactedReport(_settings.AccountHost);
            MessageBox.Show(_lastDiagnostics, "Диагностика amoCRM API", MessageBoxButtons.OK,
                diagnostics.AllRequiredChecksPassed ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            _lastDiagnostics = "MicroCRM Bridge 0.3.0 diagnostics\nAccount: " + _settings.AccountHost +
                "\nResult: ERROR\n" + SecretRedactor.Redact(ex.Message);
            MessageBox.Show(_lastDiagnostics, "Диагностика amoCRM API", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
    private void InstallHook()
    {
        if (!File.Exists(_ini.Text)) { MessageBox.Show("Выбери существующий microsip.ini. В MicroSIP можно найти его через меню настроек или папку программы."); return; }
        try
        {
            var command = "\"" + Application.ExecutablePath + "\" --call-answer";
            MicroSipIni.SetValue(_ini.Text, "cmdCallAnswer", command);
            MessageBox.Show("Команда cmdCallAnswer добавлена. Перезапусти MicroSIP, чтобы применить изменение.", "MicroCRM Bridge", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) { MessageBox.Show("Не удалось изменить microsip.ini:\n" + ex.Message); }
    }
    private void ShowFromTray() { Show(); WindowState = FormWindowState.Normal; Activate(); }
}

internal static class AmoHost
{
    public static string? Normalize(string value)
    {
        var s = value.Trim();
        if (!s.Contains("://", StringComparison.Ordinal)) s = "https://" + s;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || uri.AbsolutePath != "/" || !uri.IsDefaultPort) return null;
        var host = uri.Host.ToLowerInvariant();
        if (!(host.EndsWith(".amocrm.ru") || host.EndsWith(".amocrm.com") || host.EndsWith(".kommo.com"))) return null;
        if (host.StartsWith("www.") || host.Count(c => c == '.') < 2) return null;
        return host;
    }
    public static string BaseUrl(AppSettings settings) => "https://" + (Normalize(settings.AccountHost) ?? throw new InvalidOperationException("Некорректный адрес amoCRM."));
}

internal sealed record OAuthTokens(string AccessToken, string RefreshToken, int ExpiresIn);

internal sealed record DiagnosticCheck(string Name, bool Success, string Status, string Detail);

internal sealed record ConnectionDiagnostics(string AccountName, DiagnosticCheck Account, DiagnosticCheck Contacts, DiagnosticCheck Leads, DiagnosticCheck LeadLinks)
{
    public bool AllRequiredChecksPassed => Account.Success && Contacts.Success && Leads.Success && LeadLinks.Success;
    public string ToRedactedReport(string accountHost) => string.Join(Environment.NewLine, new[]
    {
        "MicroCRM Bridge 0.3.0 — диагностика amoCRM API",
        "Аккаунт: " + accountHost,
        "Профиль: " + AccountName,
        "",
        Format(Account), Format(Contacts), Format(Leads), Format(LeadLinks),
        "",
        "Отчёт не содержит Client Secret, access token, refresh token или Authorization code."
    });
    private static string Format(DiagnosticCheck check) => $"{check.Name}: {(check.Success ? "OK" : check.Status)} — {SecretRedactor.Redact(check.Detail)}";
}

internal static class SecretRedactor
{
    private static readonly Regex Bearer = new(@"(?i)Bearer\\s+\\S+", RegexOptions.Compiled);
    private static readonly Regex SecretFields = new(@"(?i)(access_token|refresh_token|client_secret|authorization_code)\\s*[:=]\\s*[^\\s,;&]+", RegexOptions.Compiled);
    public static string Redact(string value) => SecretFields.Replace(Bearer.Replace(value, "Bearer [REDACTED]"), "$1=[REDACTED]");
}

internal static class OAuthFlow
{
    public static async Task<OAuthTokens> ExchangeCodeAsync(AppSettings settings, string code)
    {
        using var http = new HttpClient();
        var body = new
        {
            client_id = settings.ClientId,
            client_secret = settings.ClientSecret,
            grant_type = "authorization_code",
            code,
            redirect_uri = settings.RedirectUri
        };
        var response = await http.PostAsJsonAsync(AmoHost.BaseUrl(settings) + "/oauth2/access_token", body);
        var json = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"Ошибка обмена OAuth-кода ({(int)response.StatusCode}): {AmoApi.SafeError(json)}. Проверь срок действия кода и точное совпадение Redirect URI.");
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        return new OAuthTokens(root.GetProperty("access_token").GetString()!, root.GetProperty("refresh_token").GetString()!, root.GetProperty("expires_in").GetInt32());
    }
}

internal sealed record LeadRecord(long Id, string Name, long CreatedAt, long ContactId)
{
    public string Url(AppSettings settings) => AmoHost.BaseUrl(settings) + "/leads/detail/" + Id;
    public string CreatedText => DateTimeOffset.FromUnixTimeSeconds(CreatedAt).ToLocalTime().ToString("dd.MM.yyyy HH:mm");
}

internal sealed class AmoApiException : Exception
{
    public int StatusCode { get; }
    public string Endpoint { get; }
    public AmoApiException(int statusCode, string endpoint, string detail)
        : base($"amoCRM API {statusCode} ({endpoint}): {SecretRedactor.Redact(detail)}")
    { StatusCode = statusCode; Endpoint = endpoint; }
}

internal sealed class AmoApi
{
    private readonly AppSettings _settings;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };
    // A named OS mutex coordinates refresh-token rotation across the main
    // settings process and independent MicroSIP --call-answer processes.
    private static readonly Mutex CrossProcessRefreshMutex = new(false, "Local\\MicroCRMBridge_OAuthRefresh");
    public AmoApi(AppSettings settings) => _settings = settings;

    public async Task<string> GetAccountAsync()
    {
        using var doc = await GetJsonAsync("/api/v4/account");
        var name = doc.RootElement.TryGetProperty("name", out var n) ? n.GetString() : null;
        return string.IsNullOrWhiteSpace(name) ? "соединение подтверждено" : name;
    }

    public async Task<ConnectionDiagnostics> DiagnoseAsync()
    {
        var accountName = "не определён";
        var account = await CheckAsync("Аккаунт /api/v4/account", async () => accountName = await GetAccountAsync());
        var contacts = await CheckAsync("Чтение контактов /api/v4/contacts", async () =>
        {
            using var doc = await GetJsonAsync("/api/v4/contacts?limit=1&page=1");
        });
        var leads = await CheckAsync("Чтение сделок /api/v4/leads", async () =>
        {
            using var doc = await GetJsonAsync("/api/v4/leads?limit=1&page=1");
        });
        var leadLinks = await CheckAsync("Чтение связей сделок /api/v4/leads/{id}/links", async () =>
        {
            using var doc = await GetJsonAsync("/api/v4/leads?limit=1&page=1");
            if (doc.RootElement.TryGetProperty("_embedded", out var embedded) &&
                embedded.TryGetProperty("leads", out var items) && items.ValueKind == JsonValueKind.Array &&
                items.GetArrayLength() > 0 && items[0].TryGetProperty("id", out var idNode) && idNode.TryGetInt64(out var leadId))
            {
                using var links = await GetJsonAsync($"/api/v4/leads/{leadId}/links?limit=1&page=1");
            }
        });
        return new ConnectionDiagnostics(accountName, account, contacts, leads, leadLinks);
    }

    private static async Task<DiagnosticCheck> CheckAsync(string name, Func<Task> action)
    {
        try { await action(); return new DiagnosticCheck(name, true, "OK", "доступ подтверждён"); }
        catch (AmoApiException ex) when (ex.StatusCode == 403)
        { return new DiagnosticCheck(name, false, "НЕТ ПРАВ (403)", "amoCRM запретила чтение этого ресурса"); }
        catch (AmoApiException ex) when (ex.StatusCode == 401)
        { return new DiagnosticCheck(name, false, "АВТОРИЗАЦИЯ (401)", "токен не принят; переподключи интеграцию"); }
        catch (Exception ex)
        { return new DiagnosticCheck(name, false, "ОШИБКА", SecretRedactor.Redact(ex.Message)); }
    }

    public async Task<List<LeadRecord>> FindLeadsByPhoneAsync(string rawPhone)
    {
        var phone = PhoneTools.Normalize(rawPhone);
        if (phone.Length < 5) return new();
        var leads = new Dictionary<long, LeadRecord>();
        var matchingContactIds = new HashSet<long>();

        // The API returns at most 250 contacts per page. Follow _links.next
        // rather than treating the first page as a complete search result.
        for (var page = 1; ; page++)
        {
            using var contactsDoc = await GetJsonAsync($"/api/v4/contacts?limit=250&page={page}&query=" + Uri.EscapeDataString(rawPhone));
            if (contactsDoc.RootElement.TryGetProperty("_embedded", out var embedded) &&
                embedded.TryGetProperty("contacts", out var contacts) && contacts.ValueKind == JsonValueKind.Array)
            {
                foreach (var contact in contacts.EnumerateArray())
                {
                    if (!contact.TryGetProperty("id", out var idNode) || !idNode.TryGetInt64(out var contactId)) continue;
                    if (HasMatchingPhone(contact, phone)) matchingContactIds.Add(contactId);
                }
            }
            if (!HasNextPage(contactsDoc.RootElement)) break;
        }

        foreach (var contactId in matchingContactIds.OrderBy(id => id))
        {
            for (var page = 1; ; page++)
            {
                var linksPath = $"/api/v4/leads/links?filter%5Bto_entity_id%5D={contactId}&filter%5Bto_entity_type%5D=contacts&limit=250&page={page}";
                using var linksDoc = await GetJsonAsync(linksPath);
                if (linksDoc.RootElement.TryGetProperty("_embedded", out var linkEmbedded) &&
                    linkEmbedded.TryGetProperty("links", out var links) && links.ValueKind == JsonValueKind.Array)
                {
                    foreach (var link in links.EnumerateArray())
                    {
                        var toType = link.TryGetProperty("to_entity_type", out var t) ? t.GetString() : null;
                        var entityType = link.TryGetProperty("entity_type", out var et) ? et.GetString() : null;
                        if (!string.Equals(toType, "contacts", StringComparison.OrdinalIgnoreCase) ||
                            !string.Equals(entityType, "leads", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!link.TryGetProperty("entity_id", out var leadIdNode) || !leadIdNode.TryGetInt64(out var leadId)) continue;
                        if (leads.ContainsKey(leadId)) continue;
                        using var leadDoc = await GetJsonAsync($"/api/v4/leads/{leadId}");
                        var lead = leadDoc.RootElement;
                        var name = lead.TryGetProperty("name", out var nameNode) ? nameNode.GetString() ?? "Сделка без названия" : "Сделка без названия";
                        var created = lead.TryGetProperty("created_at", out var createdNode) && createdNode.TryGetInt64(out var createdAt) ? createdAt : 0;
                        leads[leadId] = new LeadRecord(leadId, name, created, contactId);
                    }
                }
                if (!HasNextPage(linksDoc.RootElement)) break;
            }
        }
        return leads.Values.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).ToList();
    }

    private static bool HasNextPage(JsonElement root) =>
        root.TryGetProperty("_links", out var links) &&
        links.TryGetProperty("next", out var next) &&
        next.ValueKind == JsonValueKind.Object;

    private static bool HasMatchingPhone(JsonElement contact, string target)
    {
        if (!contact.TryGetProperty("custom_fields_values", out var fields) || fields.ValueKind != JsonValueKind.Array) return false;
        foreach (var field in fields.EnumerateArray())
        {
            var code = field.TryGetProperty("field_code", out var c) ? c.GetString() : null;
            var fieldName = field.TryGetProperty("field_name", out var f) ? f.GetString() : null;
            if (!string.Equals(code, "PHONE", StringComparison.OrdinalIgnoreCase) && !string.Equals(fieldName, "Телефон", StringComparison.OrdinalIgnoreCase)) continue;
            if (!field.TryGetProperty("values", out var values) || values.ValueKind != JsonValueKind.Array) continue;
            foreach (var item in values.EnumerateArray())
            {
                if (!item.TryGetProperty("value", out var value)) continue;
                var candidate = PhoneTools.Normalize(value.ToString());
                if (PhoneTools.Equivalent(candidate, target)) return true;
            }
        }
        return false;
    }

    private async Task<JsonDocument> GetJsonAsync(string path)
    {
        var token = await GetValidAccessTokenAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, AmoHost.BaseUrl(_settings) + path);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.ParseAdd("application/hal+json");
        var response = await Http.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            await RefreshTokenAsync(force: true, rejectedAccessToken: token);
            token = _settings.AccessToken;
            using var retry = new HttpRequestMessage(HttpMethod.Get, AmoHost.BaseUrl(_settings) + path);
            retry.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            retry.Headers.Accept.ParseAdd("application/hal+json");
            response = await Http.SendAsync(retry); body = await response.Content.ReadAsStringAsync();
        }
        if (!response.IsSuccessStatusCode) throw new AmoApiException((int)response.StatusCode, path, SafeError(body));
        return JsonDocument.Parse(body);
    }

    private async Task<string> GetValidAccessTokenAsync()
    {
        if (string.IsNullOrWhiteSpace(_settings.AccessToken) || _settings.TokenExpiresAt < DateTimeOffset.UtcNow.AddMinutes(2).ToUnixTimeSeconds())
            await RefreshTokenAsync();
        if (string.IsNullOrWhiteSpace(_settings.AccessToken)) throw new InvalidOperationException("Нет OAuth-токена. Подключи amoCRM в настройках.");
        return _settings.AccessToken;
    }

    private Task RefreshTokenAsync(bool force = false, string? rejectedAccessToken = null)
    {
        // Keep acquisition, token rotation, persistence, and release on the same
        // worker thread. A Windows Mutex is abandoned automatically if a process
        // exits unexpectedly, unlike a named Semaphore.
        return Task.Run(() =>
        {
            var ownsMutex = false;
            try
            {
                try { ownsMutex = CrossProcessRefreshMutex.WaitOne(TimeSpan.FromSeconds(30)); }
                catch (AbandonedMutexException) { ownsMutex = true; }
                if (!ownsMutex) throw new TimeoutException("Не удалось получить блокировку обновления OAuth-токена за 30 секунд.");

                // Another process may already have rotated the one-time refresh token.
                // Reload the persisted credentials only after entering the shared lock.
                var latest = SettingsStore.Load();
                if (!string.IsNullOrWhiteSpace(latest.RefreshToken) &&
                    (!string.Equals(latest.RefreshToken, _settings.RefreshToken, StringComparison.Ordinal) ||
                     !string.Equals(latest.AccessToken, _settings.AccessToken, StringComparison.Ordinal)))
                {
                    _settings.AccessToken = latest.AccessToken;
                    _settings.RefreshToken = latest.RefreshToken;
                    _settings.TokenExpiresAt = latest.TokenExpiresAt;
                }

                var tokenIsValid = _settings.TokenExpiresAt > DateTimeOffset.UtcNow.AddMinutes(2).ToUnixTimeSeconds()
                    && !string.IsNullOrWhiteSpace(_settings.AccessToken);

                // A concurrent request may have received 401 for an old access token
                // after another process already refreshed it. Reuse the new token.
                if (force && tokenIsValid && !string.IsNullOrWhiteSpace(rejectedAccessToken) &&
                    !string.Equals(_settings.AccessToken, rejectedAccessToken, StringComparison.Ordinal)) return;
                if (!force && tokenIsValid) return;
                if (string.IsNullOrWhiteSpace(_settings.RefreshToken)) throw new InvalidOperationException("Нет Refresh Token. Подключи amoCRM заново.");

                var body = new { client_id = _settings.ClientId, client_secret = _settings.ClientSecret, grant_type = "refresh_token", refresh_token = _settings.RefreshToken, redirect_uri = _settings.RedirectUri };
                using var response = Http.PostAsJsonAsync(AmoHost.BaseUrl(_settings) + "/oauth2/access_token", body).GetAwaiter().GetResult();
                var json = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                if (!response.IsSuccessStatusCode) throw new InvalidOperationException("Не удалось обновить токен amoCRM: " + SafeError(json));
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                _settings.AccessToken = root.GetProperty("access_token").GetString()!;
                _settings.RefreshToken = root.GetProperty("refresh_token").GetString()!;
                _settings.TokenExpiresAt = DateTimeOffset.UtcNow.AddSeconds(root.GetProperty("expires_in").GetInt32()).ToUnixTimeSeconds();
                SettingsStore.Save(_settings);
            }
            finally
            {
                if (ownsMutex) CrossProcessRefreshMutex.ReleaseMutex();
            }
        });
    }

    public static string SafeError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("detail", out var detail)) return detail.GetString() ?? "неизвестная ошибка";
            if (doc.RootElement.TryGetProperty("title", out var title)) return title.GetString() ?? "ошибка API";
        }
        catch { }
        return "amoCRM вернула некорректный ответ об ошибке.";
    }
}

internal static class PhoneTools
{
    public static string Normalize(string value) => new(value.Where(char.IsDigit).ToArray());
    public static bool Equivalent(string a, string b)
    {
        if (a == b) return true;
        if (a.Length >= 10 && b.Length >= 10) return a[^10..] == b[^10..];
        return false;
    }
}

internal static class CallHandler
{
    public static async Task HandleAsync(string rawNumber, AppSettings settings)
    {
        var number = PhoneTools.Normalize(rawNumber);
        if (number.Length < 5) return;
        AppLog.Write("Входящий ответ принят; поиск по номеру ***" + number[^Math.Min(4, number.Length)..]);
        if (string.IsNullOrWhiteSpace(settings.AccountHost) || string.IsNullOrWhiteSpace(settings.RefreshToken))
        { AppLog.Write("CRM не подключена или не настроена."); return; }
        try
        {
            var api = new AmoApi(settings);
            var leads = await api.FindLeadsByPhoneAsync(rawNumber);
            if (leads.Count == 0)
            {
                AppLog.Write("Совпадений в amoCRM не найдено.");
                using var noMatch = new NoticeForm("Клиент не найден", $"В amoCRM не найдены сделки для номера {rawNumber}.");
                noMatch.ShowDialog();
                return;
            }
            AppLog.Write($"Найдено сделок: {leads.Count}.");
            if (settings.MatchMode == "Newest") { BrowserOpener.Open(leads[0].Url(settings), settings); return; }
            using var picker = new LeadPickerForm(leads, settings);
            picker.ShowDialog();
        }
        catch (Exception ex)
        {
            AppLog.Write("Ошибка обработки звонка: " + ex.Message);
            using var notice = new NoticeForm("Ошибка MicroCRM Bridge", ex.Message);
            notice.ShowDialog();
        }
    }
}

internal sealed class LeadPickerForm : Form
{
    private readonly List<LeadRecord> _leads;
    private readonly AppSettings _settings;
    private readonly ListBox _list = new() { Dock = DockStyle.Fill, SelectionMode = SelectionMode.MultiExtended };
    public LeadPickerForm(List<LeadRecord> leads, AppSettings settings)
    {
        _leads = leads; _settings = settings;
        Text = "Найденные сделки amoCRM"; Width = 680; Height = 420; StartPosition = FormStartPosition.CenterScreen;
        _list.DisplayMember = nameof(LeadItem.Display);
        foreach (var lead in leads) _list.Items.Add(new LeadItem(lead));
        _list.DoubleClick += (_, _) => OpenSelected();
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 52, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        var open = new Button { Text = "Открыть выбранные", AutoSize = true };
        open.Click += (_, _) => OpenSelected();
        var all = new Button { Text = "Открыть все", AutoSize = true };
        all.Click += (_, _) => { foreach (var lead in _leads) BrowserOpener.Open(lead.Url(_settings), _settings); Close(); };
        var cancel = new Button { Text = "Отмена", AutoSize = true };
        cancel.Click += (_, _) => Close();
        bottom.Controls.Add(cancel); bottom.Controls.Add(all); bottom.Controls.Add(open);
        Controls.Add(_list); Controls.Add(bottom);
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
    }
    private void OpenSelected()
    {
        var selected = _list.SelectedItems.Cast<LeadItem>().ToList();
        if (selected.Count == 0) return;
        foreach (var item in selected) BrowserOpener.Open(item.Lead.Url(_settings), _settings);
        Close();
    }
    private sealed class LeadItem
    {
        public LeadRecord Lead { get; }
        public string Display => $"{Lead.Name}  |  создана: {Lead.CreatedText}  |  ID: {Lead.Id}";
        public LeadItem(LeadRecord lead) => Lead = lead;
        public override string ToString() => Display;
    }
}

internal sealed class NoticeForm : Form
{
    public NoticeForm(string title, string message)
    {
        Text = title; Width = 470; Height = 180; StartPosition = FormStartPosition.CenterScreen;
        var label = new Label { Text = message, Dock = DockStyle.Fill, Padding = new Padding(18), AutoSize = false };
        var button = new Button { Text = "Закрыть", Dock = DockStyle.Bottom, Height = 34 };
        button.Click += (_, _) => Close(); Controls.Add(label); Controls.Add(button);
    }
}

internal static class BrowserOpener
{
    public static void Open(string url, AppSettings settings)
    {
        try
        {
            var exe = !string.IsNullOrWhiteSpace(settings.BrowserPath) && File.Exists(settings.BrowserPath) ? settings.BrowserPath : BrowserResolver.Resolve(settings.Browser);
            if (string.IsNullOrWhiteSpace(exe)) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            else Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, ArgumentList = { url } });
        }
        catch (Exception ex) { AppLog.Write("Не удалось открыть браузер: " + ex.Message); }
    }
}

internal static class BrowserResolver
{
    public static string? Resolve(string browser)
    {
        var appName = browser switch
        {
            "Яндекс Браузер" => "browser.exe", "Google Chrome" => "chrome.exe", "Microsoft Edge" => "msedge.exe", "Mozilla Firefox" => "firefox.exe", _ => ""
        };
        if (appName.Length == 0) return null;
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var key = hive.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{appName}");
                var value = key?.GetValue(null)?.ToString();
                if (!string.IsNullOrWhiteSpace(value) && File.Exists(value)) return value;
            }
            catch { }
        }
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var candidates = browser switch
        {
            "Яндекс Браузер" => new[] { Path.Combine(local, @"Yandex\YandexBrowser\Application\browser.exe"), @"C:\Program Files (x86)\Yandex\YandexBrowser\Application\browser.exe" },
            "Google Chrome" => new[] { Path.Combine(local, @"Google\Chrome\Application\chrome.exe"), @"C:\Program Files\Google\Chrome\Application\chrome.exe", @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe" },
            "Microsoft Edge" => new[] { @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", @"C:\Program Files\Microsoft\Edge\Application\msedge.exe" },
            "Mozilla Firefox" => new[] { @"C:\Program Files\Mozilla Firefox\firefox.exe", @"C:\Program Files (x86)\Mozilla Firefox\firefox.exe" },
            _ => Array.Empty<string>()
        };
        return candidates.FirstOrDefault(File.Exists);
    }
}

internal static class MicroSipIni
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WritePrivateProfileString(string section, string key, string? value, string filePath);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetPrivateProfileString(string section, string key, string defaultValue, StringBuilder returnedString, uint size, string filePath);

    public static void SetValue(string path, string key, string value)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Файл microsip.ini не найден.", path);
        var backup = path + ".microcrm.bak";
        if (!File.Exists(backup)) File.Copy(path, backup);
        if (!WritePrivateProfileString("Settings", key, value, path)) throw new InvalidOperationException("Windows не смогла записать параметр в microsip.ini.");
        var verify = new StringBuilder(2048);
        GetPrivateProfileString("Settings", key, "", verify, (uint)verify.Capacity, path);
        if (!verify.ToString().Equals(value, StringComparison.Ordinal)) throw new InvalidOperationException("Не удалось проверить запись cmdCallAnswer.");
    }
}

internal static class StartupManager
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue("MicroCRM Bridge", "\"" + Application.ExecutablePath + "\"");
        else key.DeleteValue("MicroCRM Bridge", false);
    }
}

internal static class Dpapi
{
    [StructLayout(LayoutKind.Sequential)] private struct DataBlob { public int cbData; public IntPtr pbData; }
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Auto)] private static extern bool CryptProtectData(ref DataBlob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref DataBlob output);
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Auto)] private static extern bool CryptUnprotectData(ref DataBlob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref DataBlob output);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
    public static string Protect(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var bytes = Encoding.UTF8.GetBytes(value); var input = ToBlob(bytes); var output = new DataBlob();
        try
        {
            if (!CryptProtectData(ref input, "MicroCRM Bridge", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref output)) throw new CryptographicException(Marshal.GetLastWin32Error());
            var result = new byte[output.cbData]; Marshal.Copy(output.pbData, result, 0, result.Length); return Convert.ToBase64String(result);
        }
        finally { FreeBlob(ref input); if (output.pbData != IntPtr.Zero) LocalFree(output.pbData); }
    }
    public static string Unprotect(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        try
        {
            var input = ToBlob(Convert.FromBase64String(value)); var output = new DataBlob();
            try
            {
                if (!CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref output)) return "";
                var result = new byte[output.cbData]; Marshal.Copy(output.pbData, result, 0, result.Length); return Encoding.UTF8.GetString(result);
            }
            finally { FreeBlob(ref input); if (output.pbData != IntPtr.Zero) LocalFree(output.pbData); }
        }
        catch { return ""; }
    }
    private static DataBlob ToBlob(byte[] bytes)
    {
        var ptr = Marshal.AllocHGlobal(bytes.Length); Marshal.Copy(bytes, 0, ptr, bytes.Length); return new DataBlob { cbData = bytes.Length, pbData = ptr };
    }
    private static void FreeBlob(ref DataBlob blob) { if (blob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(blob.pbData); blob = default; }
}
