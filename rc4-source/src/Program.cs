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
        if (args.Length > 0 && args[0].Equals("--self-test-profile-crypto", StringComparison.OrdinalIgnoreCase))
        {
            OrganizationProfileCrypto.RunSelfTests();
            return;
        }
        var settings = SettingsStore.Load();

        if (args.Length > 0 && args[0].Equals("--call-answer", StringComparison.OrdinalIgnoreCase))
        {
            var number = args.Skip(1).FirstOrDefault(IsPhoneLike);
            if (!string.IsNullOrWhiteSpace(number))
                CallHandler.HandleAsync(number, settings).GetAwaiter().GetResult();
            return;
        }

        _mutex = new Mutex(true, "Local\\MicroCRMBridge_Main", out var createdNew);
        if (!createdNew)
        {
            try { Process.Start(new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = true }); } catch { }
            return;
        }

        Application.Run(new MainForm(settings));
        _mutex.ReleaseMutex();
    }

    private static bool IsPhoneLike(string value) => Regex.IsMatch(value, @"^\+?[0-9][0-9() .-]{4,}$");
}

internal sealed class AppSettings
{
    public string AccountHost { get; set; } = "";
    public string OrganizationName { get; set; } = "";
    public string BrokerUrl { get; set; } = "";
    public string ManagerTokenProtected { get; set; } = "";
    public string ManagerId { get; set; } = "";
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
    public string OAuthStatePending { get; set; } = "";

    [JsonIgnore] public string ManagerToken { get => Dpapi.Unprotect(ManagerTokenProtected); set => ManagerTokenProtected = Dpapi.Protect(value); }
    [JsonIgnore] public string ClientSecret { get => Dpapi.Unprotect(ClientSecretProtected); set => ClientSecretProtected = Dpapi.Protect(value); }
    [JsonIgnore] public string AccessToken { get => Dpapi.Unprotect(AccessTokenProtected); set => AccessTokenProtected = Dpapi.Protect(value); }
    [JsonIgnore] public string RefreshToken { get => Dpapi.Unprotect(RefreshTokenProtected); set => RefreshTokenProtected = Dpapi.Protect(value); }
}

internal static class SettingsStore
{
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MicroCRM Bridge");
    private static readonly string FilePath = Path.Combine(Folder, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (Exception ex) { AppLog.Write("Не удалось прочитать настройки: " + ex.Message); }
        return new();
    }

    public static void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Folder);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, FilePath, true);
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
                File.AppendAllText(SettingsStore.LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}", Encoding.UTF8);
            }
        }
        catch { }
    }
}

internal sealed class MainForm : Form
{
    private readonly AppSettings _settings;
    private FlowLayoutPanel? _settingsPanel;
    private readonly TextBox _host = new() { Width = 350, PlaceholderText = "например: company.amocrm.ru" };
    private readonly TextBox _organization = new() { Width = 350, PlaceholderText = "Название организации" };
    private readonly TextBox _brokerUrl = new() { Width = 350, PlaceholderText = "https://bridge.company.ru" };
    private readonly TextBox _inviteCode = new() { Width = 350, UseSystemPasswordChar = true, PlaceholderText = "Персональное приглашение от администратора" };
    private readonly Label _managerStatus = new() { AutoSize = true, Text = "Доступ менеджера: не активирован", ForeColor = Color.DarkOrange };
    private readonly CheckBox _adminMode = new() { Text = "Режим администратора: настройка и экспорт профиля", AutoSize = true };
    private readonly ComboBox _browser = new() { Width = 350, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _browserPath = new() { Width = 260, PlaceholderText = "Путь к браузеру (необязательно)" };
    private readonly TextBox _ini = new() { Width = 350, PlaceholderText = "Определится автоматически" };
    private readonly Label _microSipStatus = new() { AutoSize = true, ForeColor = Color.DarkOrange, Text = "MicroSIP: поиск…" };
    private readonly ComboBox _mode = new() { Width = 350, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _clientId = new() { Width = 350 };
    private readonly TextBox _clientSecret = new() { Width = 350, UseSystemPasswordChar = true };
    private readonly TextBox _redirectUri = new() { Width = 350 };
    private readonly TextBox _authCode = new() { Width = 350, PlaceholderText = "Вставь полный URL возврата из адресной строки браузера" };
    private readonly CheckBox _startup = new() { Text = "Запускать вместе с Windows", AutoSize = true };
    private readonly CheckBox _tray = new() { Text = "Сворачивать в системный трей при закрытии", AutoSize = true };
    private readonly Label _connection = new() { AutoSize = true, ForeColor = Color.DarkRed, Text = "amoCRM: не подключена" };
    private readonly NotifyIcon _notify;
    private bool _allowClose;
    private Button? _exportProfileButton;
    private Button? _enrollButton;
    private Label? _profileHint;
    private Button? _importProfileButton;

    public MainForm(AppSettings settings)
    {
        _settings = settings;
        Text = "MicroCRM Bridge 1.0.0-rc4";
        Width = 570; Height = 760; MinimumSize = new Size(570, 650);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false;

        _browser.Items.AddRange(new object[] { "Системный браузер", "Яндекс Браузер", "Google Chrome", "Microsoft Edge", "Mozilla Firefox", "Другой браузер" });
        _mode.Items.AddRange(new object[] { "Показать список сделок", "Открыть самую новую сделку" });
        _host.Text = settings.AccountHost;
        _organization.Text = settings.OrganizationName;
        _brokerUrl.Text = settings.BrokerUrl;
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
        _adminMode.Checked = string.IsNullOrWhiteSpace(settings.BrokerUrl);

        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(18) };
        _settingsPanel = panel;
        Controls.Add(panel);

        // First-run onboarding: organization profile import is available immediately,
        // without scrolling through advanced settings.
        var onboarding = new FlowLayoutPanel { Width = 500, Height = 108, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 0, 0, 10) };
        _profileHint = new Label { Text = string.IsNullOrWhiteSpace(settings.BrokerUrl) ? "Первый запуск? Импортируй профиль организации, полученный от администратора." : "Профиль организации загружен. Здесь можно импортировать профиль другой организации.", AutoSize = true, MaximumSize = new Size(490, 0), ForeColor = Color.DarkSlateBlue };
        _importProfileButton = new Button { Text = string.IsNullOrWhiteSpace(settings.BrokerUrl) ? "Импортировать профиль организации…" : "Заменить профиль организации…", AutoSize = true };
        _importProfileButton.Click += (_, _) => ImportOrganizationProfile();
        var onboardingButtons = new FlowLayoutPanel { Width = 490, Height = 36, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0) };
        onboardingButtons.Controls.Add(_importProfileButton);
        var helpButton = new Button { Text = "Инструкция", AutoSize = true };
        helpButton.Click += (_, _) => new HelpForm().ShowDialog(this);
        onboardingButtons.Controls.Add(helpButton);
        onboarding.Controls.Add(_profileHint);
        onboarding.Controls.Add(onboardingButtons);
        panel.Controls.Add(onboarding);

        panel.Controls.Add(_adminMode);
        _adminMode.CheckedChanged += (_, _) => ApplyRoleMode();
        AddField(panel, "Организация", _organization);
        AddField(panel, "Сервер безопасной OAuth-интеграции (из профиля организации)", _brokerUrl);
        AddField(panel, "Персональный код приглашения", _inviteCode);
        panel.Controls.Add(_managerStatus);
        _enrollButton = new Button { Text = "Активировать доступ менеджера", AutoSize = true };
        _enrollButton.Click += async (_, _) => { if (SaveSettings(false)) await EnrollManagerAsync(); };
        panel.Controls.Add(_enrollButton);
        AddField(panel, "Адрес аккаунта amoCRM", _host);
        AddField(panel, "Браузер для открытия карточек", _browser);
        var browserRow = new FlowLayoutPanel { Width = 500, Height = 36 };
        browserRow.Controls.Add(_browserPath);
        var browseBrowser = new Button { Text = "Обзор…", AutoSize = true };
        browseBrowser.Click += (_, _) => PickExe(_browserPath);
        browserRow.Controls.Add(browseBrowser); panel.Controls.Add(browserRow);
        AddField(panel, "Подключение MicroSIP", _microSipStatus);
        var iniRow = new FlowLayoutPanel { Width = 500, Height = 38 };
        var detectIni = new Button { Text = "Найти автоматически", AutoSize = true };
        detectIni.Click += (_, _) => DetectMicroSip(true);
        var pickIni = new Button { Text = "Выбрать вручную…", AutoSize = true };
        pickIni.Click += (_, _) => PickIni();
        iniRow.Controls.Add(detectIni); iniRow.Controls.Add(pickIni); panel.Controls.Add(iniRow);
        _ini.Visible = false; // путь скрыт по умолчанию: менеджеру не нужно его вводить
        panel.Controls.Add(_ini);
        AddField(panel, "Если найдено несколько сделок", _mode);
        AddField(panel, "OAuth Client ID интеграции amoCRM", _clientId);
        AddField(panel, "OAuth Client Secret интеграции", _clientSecret);
        AddField(panel, "Redirect URI (должен совпадать с настройкой интеграции)", _redirectUri);
        AddField(panel, "Полный URL возврата после входа в amoCRM", _authCode);
        panel.Controls.Add(_startup); panel.Controls.Add(_tray);

        var oauthNote = new Label { AutoSize = true, MaximumSize = new Size(500, 0), ForeColor = Color.DimGray,
            Text = "Локальный режим: импортируй зашифрованный профиль организации, нажми «Открыть авторизацию amoCRM», войди в свою учётную запись, скопируй полный URL возврата из адресной строки и вставь его ниже. Каждый сотрудник получает собственные токены; сервер Broker не требуется." };
        panel.Controls.Add(oauthNote);
        DetectMicroSip(false);
        ApplyBrokerMode();
        ApplyRoleMode();
        _managerStatus.Text = string.IsNullOrWhiteSpace(_settings.ManagerToken) ? "Доступ менеджера: не активирован" : "Доступ менеджера: активирован";
        _managerStatus.ForeColor = string.IsNullOrWhiteSpace(_settings.ManagerToken) ? Color.DarkOrange : Color.DarkGreen;
        _connection.Text = HasTokens() ? "amoCRM: токены сохранены" : "amoCRM: не подключена";
        _connection.ForeColor = HasTokens() ? Color.DarkGreen : Color.DarkRed;
        panel.Controls.Add(_connection);

        var buttons = new FlowLayoutPanel { Width = 500, Height = 88, Padding = new Padding(0, 8, 0, 0) };
        var save = new Button { Text = "Сохранить настройки", AutoSize = true };
        save.Click += (_, _) => SaveSettings(true);
        var authorize = new Button { Text = "Открыть авторизацию amoCRM", AutoSize = true };
        authorize.Click += (_, _) => { if (SaveSettings(false)) StartOAuthAuthorization(); };
        var connect = new Button { Text = "Завершить подключение", AutoSize = true };
        connect.Click += async (_, _) => { if (SaveSettings(false)) await ConnectAmoAsync(_authCode.Text.Trim()); };
        var test = new Button { Text = "Проверить подключение", AutoSize = true };
        test.Click += async (_, _) => { if (SaveSettings(false)) await TestConnectionAsync(); };
        var hook = new Button { Text = "Подключить MicroSIP", AutoSize = true };
        hook.Click += (_, _) => { if (SaveSettings(false)) InstallHook(); };
        var diagnostics = new Button { Text = "Диагностика рабочего места…", AutoSize = true };
        diagnostics.Click += async (_, _) => await RunDiagnosticsAsync();
        buttons.Controls.Add(save); buttons.Controls.Add(authorize); buttons.Controls.Add(connect); buttons.Controls.Add(test); buttons.Controls.Add(hook); buttons.Controls.Add(diagnostics); panel.Controls.Add(buttons);

        var extras = new FlowLayoutPanel { Width = 500, Height = 76 };
        var log = new Button { Text = "Открыть журнал", AutoSize = true };
        log.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(SettingsStore.LogPath) { UseShellExecute = true }); } catch { MessageBox.Show("Журнал пока пуст."); } };
        var redirect = new Button { Text = "Копировать Redirect URI", AutoSize = true };
        redirect.Click += (_, _) => { Clipboard.SetText(_redirectUri.Text.Trim()); MessageBox.Show("Redirect URI скопирован."); };
        extras.Controls.Add(log); extras.Controls.Add(redirect);
        var exportProfile = new Button { Text = "Экспорт профиля организации…", AutoSize = true };
        exportProfile.Click += (_, _) => ExportOrganizationProfile();
        _exportProfileButton = exportProfile;
        extras.Controls.Add(exportProfile); panel.Controls.Add(extras);
        ApplyRoleMode();

        _notify = new NotifyIcon { Text = "MicroCRM Bridge", Icon = SystemIcons.Application, Visible = true };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Открыть настройки", null, (_, _) => ShowFromTray());
        menu.Items.Add("Инструкция", null, (_, _) => { ShowFromTray(); new HelpForm().ShowDialog(this); });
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
        using var dialog = new OpenFileDialog { Filter = "Файл конфигурации (microsip.ini)|microsip.ini|INI файлы (*.ini)|*.ini", FileName = "microsip.ini" };
        if (dialog.ShowDialog() == DialogResult.OK)
        {
            _ini.Text = dialog.FileName;
            _settings.MicroSipIniPath = dialog.FileName;
            _microSipStatus.Text = "MicroSIP: конфигурация выбрана вручную";
            _microSipStatus.ForeColor = Color.DarkGreen;
            SettingsStore.Save(_settings);
        }
    }

    private void DetectMicroSip(bool showResult)
    {
        var found = MicroSipDiscovery.FindIniFiles();
        if (!string.IsNullOrWhiteSpace(_settings.MicroSipIniPath) && File.Exists(_settings.MicroSipIniPath))
            found = found.Prepend(_settings.MicroSipIniPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        if (found.Count == 1)
        {
            _ini.Text = found[0];
            _settings.MicroSipIniPath = found[0];
            _microSipStatus.Text = "MicroSIP: найден автоматически";
            _microSipStatus.ForeColor = Color.DarkGreen;
            SettingsStore.Save(_settings);
            if (showResult) MessageBox.Show("MicroSIP найден. Путь к конфигурации определён автоматически.", "MicroCRM Bridge", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (found.Count > 1)
        {
            using var chooser = new MicroSipChoiceForm(found);
            if (chooser.ShowDialog(this) == DialogResult.OK && chooser.SelectedPath is not null)
            {
                _ini.Text = chooser.SelectedPath;
                _settings.MicroSipIniPath = chooser.SelectedPath;
                _microSipStatus.Text = "MicroSIP: выбрана найденная конфигурация";
                _microSipStatus.ForeColor = Color.DarkGreen;
                SettingsStore.Save(_settings);
            }
            else
            {
                _microSipStatus.Text = $"MicroSIP: найдено конфигураций: {found.Count}, требуется выбор";
                _microSipStatus.ForeColor = Color.DarkOrange;
            }
            return;
        }
        _microSipStatus.Text = "MicroSIP: конфигурация не найдена";
        _microSipStatus.ForeColor = Color.DarkRed;
        if (showResult) MessageBox.Show("Не удалось автоматически найти microsip.ini. Убедись, что MicroSIP установлен и хотя бы один раз запускался. Если используется portable-версия, выбери файл вручную.", "MicroCRM Bridge", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
    private bool SaveSettings(bool showMessage)
    {
        var redirectText = _redirectUri.Text.Trim();
        if (!Uri.TryCreate(redirectText, UriKind.Absolute, out var redirect) || redirect.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(redirect.UserInfo) || !string.IsNullOrEmpty(redirect.Query) || !string.IsNullOrEmpty(redirect.Fragment))
        { MessageBox.Show("Redirect URI должен быть полным HTTPS-адресом, например https://example.com/."); return false; }
        var host = AmoHost.Normalize(_host.Text);
        if (!string.IsNullOrWhiteSpace(_host.Text) && host is null)
        { MessageBox.Show("Укажи адрес вида company.amocrm.ru или company.amocrm.com."); return false; }
        var oldHost = _settings.AccountHost;
        var oldBroker = _settings.BrokerUrl;
        var oldClientId = _settings.ClientId;
        var oldClientSecret = _settings.ClientSecret;
        var oldRedirect = _settings.RedirectUri;
        _settings.AccountHost = host ?? "";
        _settings.OrganizationName = _organization.Text.Trim();
        _settings.BrokerUrl = _brokerUrl.Text.Trim().TrimEnd('/');
        _settings.Browser = _browser.SelectedItem?.ToString() ?? "Системный браузер";
        _settings.BrowserPath = _browserPath.Text.Trim();
        _settings.MicroSipIniPath = _ini.Text.Trim();
        _settings.MatchMode = _mode.SelectedIndex == 1 ? "Newest" : "List";
        _settings.ClientId = _clientId.Text.Trim();
        _settings.ClientSecret = _clientSecret.Text;
        _settings.RedirectUri = redirectText;
        if (oldHost != _settings.AccountHost || oldBroker != _settings.BrokerUrl || oldClientId != _settings.ClientId || oldClientSecret != _settings.ClientSecret || oldRedirect != _settings.RedirectUri)
        {
            if (oldBroker != _settings.BrokerUrl) { _settings.ManagerToken = ""; _settings.ManagerId = ""; }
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
    private async Task EnrollManagerAsync()
    {
        if (!Uri.TryCreate(_settings.BrokerUrl, UriKind.Absolute, out var broker) || broker.Scheme != "https")
        { MessageBox.Show("Сначала импортируй профиль организации с HTTPS-адресом сервера."); return; }
        if (string.IsNullOrWhiteSpace(_inviteCode.Text))
        { MessageBox.Show("Введи персональный код приглашения, который выдал администратор."); return; }
        try
        {
            using var http = new HttpClient();
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(broker, "/enroll"))
            { Content = JsonContent.Create(new { invitationCode = _inviteCode.Text.Trim() }) };
            using var response = await http.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException(AmoApi.SafeError(body));
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            _settings.ManagerId = root.GetProperty("managerId").GetString() ?? "";
            _settings.ManagerToken = root.GetProperty("managerToken").GetString() ?? "";
            SettingsStore.Save(_settings);
            _inviteCode.Clear();
            _managerStatus.Text = "Доступ менеджера: активирован";
            _managerStatus.ForeColor = Color.DarkGreen;
            MessageBox.Show("Доступ активирован. Теперь можно подключать свой аккаунт amoCRM.", "MicroCRM Bridge", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) { AppLog.Write("Manager enrollment: " + ex.Message); MessageBox.Show("Не удалось активировать доступ: " + ex.Message); }
    }

    private void StartOAuthAuthorization()
    {
        if (!string.IsNullOrWhiteSpace(_settings.BrokerUrl))
        {
            MessageBox.Show("Для этой организации включён OAuth Broker. Используй обычное подключение через сервер.");
            return;
        }
        if (string.IsNullOrWhiteSpace(_settings.AccountHost) || string.IsNullOrWhiteSpace(_settings.ClientId) ||
            string.IsNullOrWhiteSpace(_settings.ClientSecret) || !Uri.TryCreate(_settings.RedirectUri, UriKind.Absolute, out var redirect) ||
            redirect.Scheme != Uri.UriSchemeHttps)
        {
            MessageBox.Show("Сначала импортируй профиль организации и укажи домен amoCRM. Client ID, Client Secret и HTTPS Redirect URI должны быть заполнены.");
            return;
        }

        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        _settings.OAuthStatePending = state;
        SettingsStore.Save(_settings);
        var authUrl = AmoHost.BaseUrl(_settings) + "/oauth?client_id=" + Uri.EscapeDataString(_settings.ClientId) +
                      "&state=" + Uri.EscapeDataString(state);
        if (!BrowserOpener.TryOpen(authUrl, _settings, out var error))
        {
            _settings.OAuthStatePending = "";
            SettingsStore.Save(_settings);
            MessageBox.Show("Не удалось открыть браузер: " + error);
            return;
        }
        MessageBox.Show("Войди в amoCRM под своей учётной записью. После перенаправления на Redirect URI скопируй полный адрес из адресной строки браузера и вставь его в поле Authorization URL. Затем нажми «Завершить подключение». Код авторизации действует ограниченное время.");
    }

    private static Dictionary<string, string> ParseOAuthQuery(Uri uri)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var query = uri.Query.TrimStart('?');
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(parts[0].Replace('+', ' '));
            var value = parts.Length > 1 ? Uri.UnescapeDataString(parts[1].Replace('+', ' ')) : "";
            result[key] = value;
        }
        return result;
    }

    private async Task ConnectAmoAsync(string code)
    {
        if (!string.IsNullOrWhiteSpace(_settings.BrokerUrl))
        {
            if (string.IsNullOrWhiteSpace(_settings.ManagerToken))
            { MessageBox.Show("Сначала активируй персональный доступ по приглашению администратора.", "MicroCRM Bridge", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (string.IsNullOrWhiteSpace(_settings.AccountHost))
            {
                MessageBox.Show("Сначала укажи адрес своего аккаунта amoCRM, например company.amocrm.ru.", "MicroCRM Bridge", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            try
            {
                _connection.Text = "amoCRM: ожидаем авторизацию в браузере…";
                _connection.ForeColor = Color.DarkOrange;
                var tokens = await BrokerOAuth.ConnectAsync(_settings);
                _settings.AccessToken = tokens.AccessToken;
                _settings.RefreshToken = tokens.RefreshToken;
                _settings.TokenExpiresAt = DateTimeOffset.UtcNow.AddSeconds(tokens.ExpiresIn).ToUnixTimeSeconds();
                SettingsStore.Save(_settings);
                _connection.Text = "amoCRM: подключена через сервер организации";
                _connection.ForeColor = Color.DarkGreen;
                MessageBox.Show("amoCRM успешно подключена. OAuth Client Secret не передавался на компьютер менеджера.", "MicroCRM Bridge", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                _connection.Text = "amoCRM: ошибка авторизации";
                _connection.ForeColor = Color.DarkRed;
                AppLog.Write("Broker OAuth: " + ex.Message);
                MessageBox.Show("Не удалось подключить amoCRM через сервер организации:\n" + ex.Message, "MicroCRM Bridge", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            return;
        }
        if (string.IsNullOrWhiteSpace(_settings.AccountHost) || string.IsNullOrWhiteSpace(_settings.ClientId) || string.IsNullOrWhiteSpace(_settings.ClientSecret) ||
            !Uri.TryCreate(code, UriKind.Absolute, out var callbackUri) ||
            !Uri.TryCreate(_settings.RedirectUri, UriKind.Absolute, out var registeredRedirect) ||
            Uri.Compare(callbackUri, registeredRedirect, UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped, StringComparison.Ordinal) != 0)
        { MessageBox.Show("Вставь полный URL перенаправления amoCRM. Адрес должен совпадать с Redirect URI из профиля."); return; }

        var callbackValues = ParseOAuthQuery(callbackUri);
        if (!callbackValues.TryGetValue("code", out var authorizationCode) || string.IsNullOrWhiteSpace(authorizationCode) ||
            !callbackValues.TryGetValue("state", out var returnedState) || string.IsNullOrWhiteSpace(_settings.OAuthStatePending) ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(returnedState), Encoding.UTF8.GetBytes(_settings.OAuthStatePending)))
        {
            MessageBox.Show("Не удалось проверить OAuth callback: отсутствует код или state не совпадает. Запусти авторизацию заново.");
            return;
        }
        try
        {
            _connection.Text = "amoCRM: получаем токены…";
            _connection.ForeColor = Color.DarkOrange;
            var tokens = await OAuthFlow.ExchangeCodeAsync(_settings, authorizationCode);
            _authCode.Clear();
            _settings.AccessToken = tokens.AccessToken;
            _settings.RefreshToken = tokens.RefreshToken;
            _settings.TokenExpiresAt = DateTimeOffset.UtcNow.AddSeconds(tokens.ExpiresIn).ToUnixTimeSeconds();
            SettingsStore.Save(_settings);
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
            var account = await api.GetAccountAsync();
            MessageBox.Show("Подключение работает. Аккаунт: " + account, "MicroCRM Bridge", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) { MessageBox.Show("Проверка не прошла:\n" + ex.Message); }
    }
    private async Task RunDiagnosticsAsync()
    {
        var lines = new List<string>
        {
            "MicroCRM Bridge diagnostic report",
            "Generated: " + DateTimeOffset.Now.ToString("O"),
            "App version: 1.0.0-rc4",
            "OS: " + Environment.OSVersion,
            "Process architecture: " + (Environment.Is64BitProcess ? "x64" : "x86"),
            "",
            "[CRM]",
            "Account host: " + (AmoHost.Normalize(_host.Text) ?? "NOT SET / INVALID"),
            "OAuth tokens present: " + (!string.IsNullOrWhiteSpace(_settings.RefreshToken) ? "yes" : "no"),
            "Manager enrollment: " + (!string.IsNullOrWhiteSpace(_settings.ManagerToken) ? "active locally" : "not enrolled"),
            "Browser selection: " + (_browser.SelectedItem?.ToString() ?? "system default"),
            "Browser executable: " + (BrowserResolver.Resolve(_browser.SelectedItem?.ToString() ?? "") ?? "system default / not resolved"),
            "",
            "[MicroSIP]",
            "INI path: " + (File.Exists(_ini.Text) ? _ini.Text : "NOT FOUND"),
            ""
        };

        if (File.Exists(_ini.Text))
        {
            var hook = MicroSipIni.GetValue(_ini.Text, "cmdCallAnswer");
            lines.Add("cmdCallAnswer configured: " + (!string.IsNullOrWhiteSpace(hook) ? "yes" : "no"));
            lines.Add("cmdCallAnswer points to this app: " + (hook.Contains(Application.ExecutablePath, StringComparison.OrdinalIgnoreCase) ? "yes" : "no"));
        }
        else
        {
            lines.Add("cmdCallAnswer configured: cannot check (INI missing)");
        }

        lines.Add("");
        lines.Add("[Organization broker]");
        lines.Add("Broker URL: " + (Uri.TryCreate(_brokerUrl.Text.Trim(), UriKind.Absolute, out var brokerUri) && brokerUri.Scheme == "https" ? brokerUri.GetLeftPart(UriPartial.Authority) : "NOT SET / INVALID"));
        if (Uri.TryCreate(_brokerUrl.Text.Trim(), UriKind.Absolute, out brokerUri) && brokerUri.Scheme == "https")
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
                using var response = await http.GetAsync(new Uri(brokerUri, "/health"));
                lines.Add("Broker health: " + (response.IsSuccessStatusCode ? "reachable" : "HTTP " + (int)response.StatusCode));
            }
            catch (Exception ex) { lines.Add("Broker health: unavailable (" + ex.GetType().Name + ")"); }
        }
        else lines.Add("Broker health: skipped");

        var report = string.Join(Environment.NewLine, lines);
        AppLog.Write("Diagnostics completed.");
        using var dialog = new DiagnosticsForm(report);
        dialog.ShowDialog(this);
    }

    private void InstallHook()
    {
        if (!File.Exists(_ini.Text)) DetectMicroSip(false);
        if (!File.Exists(_ini.Text))
        {
            MessageBox.Show("MicroSIP не найден автоматически. Если у тебя portable-версия или нестандартная установка, нажми «Выбрать вручную…».", "MicroCRM Bridge", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            var command = "\"" + Application.ExecutablePath + "\" --call-answer";
            MicroSipIni.SetValue(_ini.Text, "cmdCallAnswer", command);
            _settings.MicroSipIniPath = _ini.Text;
            SettingsStore.Save(_settings);
            _microSipStatus.Text = "MicroSIP: интеграция установлена";
            _microSipStatus.ForeColor = Color.DarkGreen;
            MessageBox.Show("Интеграция MicroSIP установлена автоматически. Перезапусти MicroSIP, чтобы применить изменение.", "MicroCRM Bridge", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) { MessageBox.Show("Не удалось изменить microsip.ini:\n" + ex.Message); }
    }
    private void ApplyRoleMode()
    {
        var admin = _adminMode.Checked;
        SetFieldVisibility(_organization, admin);
        SetFieldVisibility(_brokerUrl, admin);
        SetFieldVisibility(_inviteCode, admin);
        _managerStatus.Visible = !admin;
        if (_enrollButton is not null) _enrollButton.Visible = !admin;
        if (_exportProfileButton is not null) _exportProfileButton.Visible = admin;
    }

    private void SetFieldVisibility(Control input, bool visible)
    {
        input.Visible = visible;
        if (_settingsPanel is null) return;
        var index = _settingsPanel.Controls.IndexOf(input);
        if (index > 0 && _settingsPanel.Controls[index - 1] is Label label) label.Visible = visible;
    }

    private void ApplyBrokerMode()
    {
        if (_settingsPanel is null) return;
        var brokerMode = !string.IsNullOrWhiteSpace(_brokerUrl.Text);
        foreach (var target in new Control[] { _clientId, _clientSecret, _redirectUri, _authCode })
        {
            target.Visible = !brokerMode;
            var index = _settingsPanel.Controls.IndexOf(target);
            if (index > 0 && _settingsPanel.Controls[index - 1] is Label label) label.Visible = !brokerMode;
        }
        foreach (Control control in _settingsPanel.Controls)
        {
            if (control is Label label && label.Text.StartsWith("Создай интеграцию", StringComparison.Ordinal)) label.Visible = !brokerMode;
        }
    }

    private void ImportOrganizationProfile()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Выбери профиль организации от администратора",
            Filter = "Профиль MicroCRM (*.mcbprofile;*.json)|*.mcbprofile;*.json|Все файлы (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var info = new FileInfo(dialog.FileName);
            if (info.Length <= 0 || info.Length > 64 * 1024)
                throw new InvalidOperationException("Размер файла профиля должен быть от 1 байта до 64 КБ.");

            using var document = JsonDocument.Parse(File.ReadAllText(dialog.FileName));
            var root = document.RootElement;

            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("Format", out var format) &&
                format.GetString() == "MicroCRM-Encrypted-Profile")
            {
                var password = PasswordPromptForm.ShowPrompt(this, "Импорт профиля", "Введи пароль, который администратор передал отдельно от файла.");
                if (string.IsNullOrEmpty(password)) return;
                var encrypted = JsonSerializer.Deserialize<EncryptedOrganizationProfile>(root.GetRawText())
                    ?? throw new InvalidOperationException("Файл профиля повреждён.");
                var localProfile = OrganizationProfileCrypto.Decrypt(encrypted, password);
                if (localProfile.SchemaVersion != 1 || localProfile.Product != "MicroCRM Bridge" ||
                    string.IsNullOrWhiteSpace(localProfile.OrganizationName) ||
                    string.IsNullOrWhiteSpace(localProfile.ClientId) ||
                    string.IsNullOrWhiteSpace(localProfile.ClientSecret) ||
                    !Uri.TryCreate(localProfile.RedirectUri, UriKind.Absolute, out var localRedirect) ||
                    localRedirect.Scheme != Uri.UriSchemeHttps)
                    throw new InvalidOperationException("Профиль не содержит корректные параметры OAuth.");
                var confirmLocal = MessageBox.Show(
                    $"Импортировать зашифрованный профиль?\\n\\nОрганизация: {localProfile.OrganizationName}\\nRedirect URI: {localRedirect.GetLeftPart(UriPartial.Authority)}\\n\\nClient Secret будет сохранён через DPAPI для текущего пользователя Windows. Токены amoCRM не импортируются.",
                    "Подтверждение импорта", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
                if (confirmLocal != DialogResult.OK) return;

                _settings.OrganizationName = localProfile.OrganizationName.Trim();
                _settings.BrokerUrl = "";
                _settings.ManagerToken = "";
                _settings.ManagerId = "";
                _settings.ClientId = localProfile.ClientId.Trim();
                _settings.ClientSecret = localProfile.ClientSecret;
                _settings.RedirectUri = localProfile.RedirectUri.Trim();
                _settings.MatchMode = localProfile.DefaultMatchMode == "Newest" ? "Newest" : "List";
                _settings.AccessToken = "";
                _settings.RefreshToken = "";
                _settings.TokenExpiresAt = 0;
                _organization.Text = _settings.OrganizationName;
                _brokerUrl.Clear();
                _clientId.Text = _settings.ClientId;
                _clientSecret.Text = _settings.ClientSecret;
                _redirectUri.Text = _settings.RedirectUri;
                _mode.SelectedIndex = _settings.MatchMode == "Newest" ? 1 : 0;
                SettingsStore.Save(_settings);
                _adminMode.Checked = false;
                ApplyBrokerMode();
                ApplyRoleMode();
                _managerStatus.Text = "Локальный OAuth: готов к авторизации";
                _managerStatus.ForeColor = Color.DarkGreen;
                _connection.Text = "amoCRM: требуется личная авторизация";
                _connection.ForeColor = Color.DarkOrange;
                if (_profileHint is not null) _profileHint.Text = "Локальный профиль организации импортирован. Подключи свою учётную запись amoCRM.";
                if (_importProfileButton is not null) _importProfileButton.Text = "Импортировать другой профиль…";
                MessageBox.Show("Профиль импортирован. Теперь укажи домен своей amoCRM, получи Authorization code по Redirect URI и подключи личную учётную запись. Токены будут храниться только на этом компьютере.", "MicroCRM Bridge", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException("Файл профиля должен содержать JSON-объект.");
            if (ContainsForbiddenProfileProperty(root))
                throw new InvalidOperationException("Профиль содержит запрещённое поле с секретом, токеном, паролем или ключом. Попроси администратора создать новый безопасный профиль.");

            var profile = JsonSerializer.Deserialize<OrganizationProfile>(root.GetRawText(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (profile is null || profile.SchemaVersion != 3 || string.IsNullOrWhiteSpace(profile.OrganizationName))
                throw new InvalidOperationException("Неподдерживаемая версия профиля или отсутствует название организации.");
            if (!string.IsNullOrWhiteSpace(profile.Product) && !profile.Product.Equals("MicroCRM Bridge", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Этот файл создан не для MicroCRM Bridge.");
            if (!Uri.TryCreate(profile.BrokerUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
                string.IsNullOrWhiteSpace(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) ||
                !string.IsNullOrEmpty(uri.Fragment) || (uri.AbsolutePath != "/" && !string.IsNullOrEmpty(uri.AbsolutePath)))
                throw new InvalidOperationException("В профиле должен быть указан HTTPS-адрес сервера организации без логина, пароля, пути, параметров и фрагмента.");

            var matchMode = profile.DefaultMatchMode == "Newest" ? "самую новую сделку" : "список найденных сделок";
            var confirm = MessageBox.Show(
                $"Импортировать профиль организации?\n\nОрганизация: {profile.OrganizationName}\nСервер: {uri.GetLeftPart(UriPartial.Authority)}\nРежим поиска по умолчанию: {matchMode}\n\nЛокальные настройки браузера и адрес вашей amoCRM сохранятся. Текущий персональный доступ и OAuth-токены будут сброшены, если они относятся к другой конфигурации.",
                "Подтверждение импорта профиля", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            if (confirm != DialogResult.OK) return;

            var normalizedBroker = uri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
            var brokerChanged = !string.Equals(_settings.BrokerUrl.TrimEnd('/'), normalizedBroker, StringComparison.OrdinalIgnoreCase) ||
                                !string.Equals(_settings.OrganizationName, profile.OrganizationName.Trim(), StringComparison.OrdinalIgnoreCase);
            _organization.Text = profile.OrganizationName.Trim();
            _brokerUrl.Text = normalizedBroker;
            _settings.OrganizationName = _organization.Text;
            _settings.BrokerUrl = normalizedBroker;
            _settings.MatchMode = profile.DefaultMatchMode == "Newest" ? "Newest" : "List";
            _mode.SelectedIndex = _settings.MatchMode == "Newest" ? 1 : 0;

            // Keep manager-specific settings on this PC (account host, browser and path).
            // Clear organization-bound credentials only when switching to another broker.
            if (brokerChanged)
            {
                _settings.ManagerToken = "";
                _settings.ManagerId = "";
                _settings.AccessToken = "";
                _settings.RefreshToken = "";
                _settings.TokenExpiresAt = 0;
            }
            SettingsStore.Save(_settings);

            _adminMode.Checked = false;
            if (_profileHint is not null) _profileHint.Text = "Профиль организации загружен. Чтобы сменить организацию, импортируй новый профиль.";
            if (_importProfileButton is not null) _importProfileButton.Text = "Заменить профиль организации…";
            ApplyBrokerMode();
            ApplyRoleMode();
            _managerStatus.Text = string.IsNullOrWhiteSpace(_settings.ManagerToken) ? "Доступ менеджера: не активирован" : "Доступ менеджера: активирован";
            _managerStatus.ForeColor = string.IsNullOrWhiteSpace(_settings.ManagerToken) ? Color.DarkOrange : Color.DarkGreen;
            _connection.Text = HasTokens() ? "amoCRM: токены сохранены" : "amoCRM: требуется авторизация";
            _connection.ForeColor = HasTokens() ? Color.DarkGreen : Color.DarkOrange;

            MessageBox.Show(
                "Профиль организации успешно импортирован.\n\nТеперь введи адрес своего аккаунта amoCRM, выбери браузер и активируй персональное приглашение администратора. Путь к MicroSIP программа найдёт автоматически.",
                "MicroCRM Bridge", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLog.Write("Profile import failed: " + ex.Message);
            MessageBox.Show("Не удалось импортировать профиль:\n" + ex.Message, "MicroCRM Bridge", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static bool ContainsForbiddenProfileProperty(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                var key = property.Name.Replace("_", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal).ToLowerInvariant();
                if (key.Contains("secret") || key.Contains("token") || key.Contains("password") || key.Contains("apikey") || key.Contains("authorizationcode") || key.Contains("clientsecret"))
                    return true;
                if (ContainsForbiddenProfileProperty(property.Value)) return true;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                if (ContainsForbiddenProfileProperty(item)) return true;
        }
        return false;
    }

    private void ExportOrganizationProfile()
    {
        if (!SaveSettings(false)) return;
        if (!string.IsNullOrWhiteSpace(_settings.BrokerUrl))
        {
            MessageBox.Show("Для экспорта локального профиля очисти поле Broker URL. В этом режиме сотрудники подключаются напрямую к amoCRM без сервера.");
            return;
        }
        if (string.IsNullOrWhiteSpace(_settings.OrganizationName) ||
            string.IsNullOrWhiteSpace(_settings.ClientId) ||
            string.IsNullOrWhiteSpace(_settings.ClientSecret) ||
            !Uri.TryCreate(_settings.RedirectUri, UriKind.Absolute, out var redirect) ||
            redirect.Scheme != Uri.UriSchemeHttps)
        {
            MessageBox.Show("Для профиля без сервера укажи название организации, OAuth Client ID, Client Secret и точный HTTPS Redirect URI из настроек интеграции amoCRM.");
            return;
        }

        var password = PasswordPromptForm.ShowPrompt(this, "Защита профиля", "Придумай пароль для файла профиля (не менее 12 символов). Передай пароль сотрудникам отдельно от файла.");
        if (string.IsNullOrEmpty(password)) return;
        if (password.Length < 12)
        {
            MessageBox.Show("Пароль должен содержать не менее 12 символов.");
            return;
        }
        var confirm = PasswordPromptForm.ShowPrompt(this, "Подтверждение пароля", "Повтори пароль для шифрования профиля.");
        if (!string.Equals(password, confirm, StringComparison.Ordinal))
        {
            MessageBox.Show("Пароли не совпадают. Профиль не создан.");
            return;
        }

        try
        {
            var profile = new LocalOrganizationProfile(
                1, "MicroCRM Bridge", _settings.OrganizationName, _settings.ClientId,
                _settings.ClientSecret, _settings.RedirectUri, _settings.MatchMode, DateTimeOffset.UtcNow);
            var encrypted = OrganizationProfileCrypto.Encrypt(profile, password);
            using var dialog = new SaveFileDialog { Filter = "Зашифрованный профиль MicroCRM (*.mcbprofile)|*.mcbprofile", FileName = "MicroCRM-Organization.mcbprofile" };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(encrypted, new JsonSerializerOptions { WriteIndented = true }));
            MessageBox.Show("Зашифрованный профиль организации создан. Сотрудникам нужно передать файл и пароль разными каналами. OAuth-токены в профиль не включаются.", "MicroCRM Bridge", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLog.Write("Encrypted profile export failed: " + ex.GetType().Name);
            MessageBox.Show("Не удалось создать профиль: " + ex.Message);
        }
    }

    private void ShowFromTray() { Show(); WindowState = FormWindowState.Normal; Activate(); }
}

internal sealed class HelpForm : Form
{
    public HelpForm()
    {
        Text = "Инструкция по MicroCRM Bridge";
        Width = 760;
        Height = 650;
        MinimumSize = new Size(640, 500);
        StartPosition = FormStartPosition.CenterParent;

        var tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(12, 5) };
        Controls.Add(tabs);
        AddTab(tabs, "Быстрый старт", """
            MICROCRM BRIDGE: КРАТКАЯ ИНСТРУКЦИЯ

            Назначение программы
            MicroCRM Bridge связывает входящие звонки MicroSIP с контактами и сделками amoCRM. После ответа на звонок программа получает номер, ищет контакт и открывает найденные сделки в выбранном браузере.

            Перед началом
            • Нужен компьютер с Windows 11 и установленным MicroSIP.
            • Нужен личный доступ менеджера к нужному аккаунту amoCRM.
            • Администратор должен один раз создать OAuth-интеграцию и передать зашифрованный профиль организации и пароль отдельно.

            Обычный порядок работы
            1. Импортируйте профиль организации, если его выдал администратор.
            2. Укажите адрес аккаунта amoCRM, например company.amocrm.ru.
            3. Выберите браузер, установленный на этом компьютере.
            4. Активируйте персональный код приглашения.
            5. Нажмите «Подключить amoCRM» и войдите в свой аккаунт.
            6. Нажмите «Проверить подключение».
            7. Нажмите «Подключить MicroSIP» и перезапустите MicroSIP.
            8. Сделайте тестовый входящий звонок.
            """);
        AddTab(tabs, "Менеджеру", """
            ИНСТРУКЦИЯ ДЛЯ МЕНЕДЖЕРА

            1. Импорт профиля
            Нажмите «Импортировать профиль организации…» в верхней части окна и выберите файл .mcbprofile, который передал администратор. Проверьте название организации в окне подтверждения. Не импортируйте файл, полученный из неизвестного источника.

            2. Адрес amoCRM
            Введите домен своего аккаунта без https:// и без дополнительных путей: например company.amocrm.ru. У каждого сотрудника должна быть собственная учётная запись amoCRM с необходимыми правами. Профиль организации не содержит пользовательские токены и не заменяет вход в CRM.

            3. Выбор браузера
            Выберите браузер, который установлен именно на этом компьютере. Обычно путь указывать не требуется: программа пытается найти браузер автоматически. Если автоматическое обнаружение не сработало, выберите «Другой браузер» и укажите EXE-файл через «Обзор…». Выбор браузера локальный и не меняет настройки коллег.

            4. Авторизация amoCRM
            Нажмите «Открыть авторизацию amoCRM» и войдите под своей учётной записью. После возврата на Redirect URI скопируйте полный URL из адресной строки браузера, вставьте его в поле «Полный URL возврата» и нажмите «Завершить подключение». У каждого сотрудника создаются собственные OAuth-токены.

            5. Подключение MicroSIP
            Нажмите «Найти автоматически», если конфигурация не определилась. Если найдено несколько файлов microsip.ini, выберите тот, который использует ваш MicroSIP. Ручной выбор нужен только для portable-версии или нестандартной установки. Затем нажмите «Подключить MicroSIP» и полностью перезапустите MicroSIP.
            """);
        AddTab(tabs, "Администратору", """
            ИНСТРУКЦИЯ ДЛЯ АДМИНИСТРАТОРА — ЛОКАЛЬНЫЙ РЕЖИМ

            1. В amoCRM один раз создайте интеграцию для вашей компании. Сохраните Client ID и Client Secret. Не используйте чужие ключи.
            2. Укажите HTTPS Redirect URI в настройках интеграции. Он должен точно совпадать с адресом, который будет указан в MicroCRM Bridge. Для страницы возврата можно использовать статический HTML-файл oauth-callback.html, размещённый на бесплатном HTTPS-хостинге.
            3. На компьютере администратора откройте MicroCRM Bridge, включите «Режим администратора», укажите название организации, Client ID, Client Secret и Redirect URI. Поле Broker URL оставьте пустым.
            4. Нажмите «Экспорт профиля организации…». Придумайте длинный пароль. Программа создаст зашифрованный файл .mcbprofile.
            5. Передайте сотрудникам файл и пароль разными каналами связи. Не публикуйте их в общих чатах и не отправляйте пароль вместе с файлом.
            6. Каждый сотрудник импортирует профиль, указывает свой домен amoCRM, нажимает «Открыть авторизацию amoCRM» и входит под собственной учётной записью. Его токены сохраняются локально через Windows DPAPI.

            В профиле нет access token и refresh token. Client Secret зашифрован паролем при передаче и хранении в файле, а после импорта защищается DPAPI. Важно: при работе программы секрет необходим для OAuth-обмена и потенциально может быть извлечён с компьютера с достаточными правами. Распространяйте профиль только доверенным сотрудникам. Если секрет скомпрометирован, перевыпустите его в amoCRM и создайте новый профиль.

            Для локального режима платный сервер OAuth Broker не требуется. Broker остаётся отдельным дополнительным режимом на будущее.
            """);
        AddTab(tabs, "Звонки и диагностика", """
            ПРОВЕРКА РАБОТЫ И РЕШЕНИЕ ПРОБЛЕМ

            Ожидаемый сценарий
            Входящий звонок → менеджер отвечает в MicroSIP → MicroSIP запускает MicroCRM Bridge с номером звонящего → поиск контакта и связанных сделок → открытие списка сделок или самой новой сделки в выбранном браузере.

            Если MicroSIP не найден
            • Убедитесь, что MicroSIP установлен и хотя бы один раз запускался.
            • Нажмите «Найти автоматически».
            • Если используется portable-версия или найдено несколько конфигураций, выберите нужный microsip.ini вручную.
            • После подключения полностью закройте и снова запустите MicroSIP.

            Если карточка не открывается
            • Нажмите «Проверить подключение» и убедитесь, что amoCRM авторизована.
            • Проверьте правильность домена amoCRM и права пользователя на просмотр контактов и сделок.
            • Проверьте выбранный браузер и путь к EXE, если он задан вручную.
            • Убедитесь, что в карточке контакта указан номер в сопоставимом формате.
            • Если найдено несколько сделок, проверьте настройку «Если найдено несколько сделок».

            Если проблема сохраняется
            Нажмите «Диагностика рабочего места…», сохраните отчёт и передайте его администратору. Дополнительно можно открыть журнал через кнопку «Открыть журнал». Перед отправкой проверьте содержимое отчёта и журнала и удалите личные данные, если они туда попали.
            """);
        AddTab(tabs, "Безопасность", """
            БЕЗОПАСНОСТЬ И ОГРАНИЧЕНИЯ

            • Не передавайте никому свой пароль amoCRM, OAuth Client Secret или персональный код приглашения.
            • Не отправляйте файл профиля от неизвестного отправителя. Профиль должен содержать только название организации, HTTPS-адрес сервера и настройки.
            • Не публикуйте журнал и диагностический отчёт в открытом доступе.
            • При увольнении сотрудника администратор должен отозвать его доступ в Broker. Для немедленного прекращения действия уже выданной авторизации дополнительно отзовите доступ интеграции в amoCRM.

            ОГРАНИЧЕНИЯ ТЕКУЩЕГО RELEASE CANDIDATE
            Эта сборка является кандидатом на релиз. До промышленного запуска администратор должен выполнить тесты из DEPLOYMENT.md: сборка и установка на Windows 11, OAuth на тестовом аккаунте, проверка MicroSIP на реальном входящем звонке, поиск контакта и связанных сделок, отзыв доступа менеджера и резервное копирование данных Broker.

            Для развёртывания сервера и полного списка переменных окружения см. DEPLOYMENT.md в исходном комплекте программы.
            """);

        var footer = new Panel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(8) };
        var close = new Button { Text = "Закрыть", DialogResult = DialogResult.OK, Width = 100, Dock = DockStyle.Right };
        footer.Controls.Add(close);
        Controls.Add(footer);
        AcceptButton = close;
    }

    private static void AddTab(TabControl tabs, string title, string content)
    {
        var page = new TabPage(title);
        var text = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            BackColor = SystemColors.Window,
            Font = new Font("Segoe UI", 10F),
            DetectUrls = false,
            WordWrap = true,
            ScrollBars = RichTextBoxScrollBars.Vertical,
            Text = content
        };
        page.Padding = new Padding(10);
        page.Controls.Add(text);
        tabs.TabPages.Add(page);
    }
}

internal sealed record OrganizationProfile(int SchemaVersion, string OrganizationName, string BrokerUrl, string DefaultMatchMode, DateTimeOffset CreatedUtc, string? Product = null);

internal sealed record LocalOrganizationProfile(
    int SchemaVersion, string Product, string OrganizationName, string ClientId,
    string ClientSecret, string RedirectUri, string DefaultMatchMode, DateTimeOffset CreatedUtc);

internal sealed record EncryptedOrganizationProfile(
    string Format, int Version, string Kdf, int Iterations, string Salt, string Nonce, string Tag, string Ciphertext);

internal static class OrganizationProfileCrypto
{
    private const int Iterations = 600_000;

    public static EncryptedOrganizationProfile Encrypt(LocalOrganizationProfile profile, string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(profile);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Encrypt(nonce, plaintext, ciphertext, tag);
            return new EncryptedOrganizationProfile(
                "MicroCRM-Encrypted-Profile", 1, "PBKDF2-SHA256", Iterations,
                Convert.ToBase64String(salt), Convert.ToBase64String(nonce),
                Convert.ToBase64String(tag), Convert.ToBase64String(ciphertext));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public static void RunSelfTests()
    {
        var original = new LocalOrganizationProfile(
            1, "MicroCRM Bridge", "Test Organization", "client-id-test",
            "secret-that-must-not-leak", "https://example.org/oauth/callback",
            "List", DateTimeOffset.UtcNow);
        var encrypted = Encrypt(original, "a-strong-test-passphrase");
        if (encrypted.Ciphertext.Contains(original.ClientSecret, StringComparison.Ordinal))
            throw new InvalidOperationException("Profile self-test failed: plaintext secret leaked into ciphertext.");
        var decrypted = Decrypt(encrypted, "a-strong-test-passphrase");
        if (decrypted != original)
            throw new InvalidOperationException("Profile self-test failed: encrypted profile round-trip differs.");

        var rejectedWrongPassword = false;
        try { _ = Decrypt(encrypted, "incorrect-passphrase"); }
        catch (InvalidOperationException) { rejectedWrongPassword = true; }
        if (!rejectedWrongPassword)
            throw new InvalidOperationException("Profile self-test failed: incorrect password was accepted.");

        var bytes = Convert.FromBase64String(encrypted.Ciphertext);
        bytes[0] ^= 0x01;
        var tampered = encrypted with { Ciphertext = Convert.ToBase64String(bytes) };
        var rejectedTampering = false;
        try { _ = Decrypt(tampered, "a-strong-test-passphrase"); }
        catch (InvalidOperationException) { rejectedTampering = true; }
        if (!rejectedTampering)
            throw new InvalidOperationException("Profile self-test failed: modified ciphertext was accepted.");
    }

    public static LocalOrganizationProfile Decrypt(EncryptedOrganizationProfile profile, string password)
    {
        if (profile.Format != "MicroCRM-Encrypted-Profile" || profile.Version != 1 ||
            profile.Kdf != "PBKDF2-SHA256" || profile.Iterations != Iterations)
            throw new InvalidOperationException("Неподдерживаемый формат зашифрованного профиля.");
        byte[] salt, nonce, tag, ciphertext;
        try
        {
            salt = Convert.FromBase64String(profile.Salt);
            nonce = Convert.FromBase64String(profile.Nonce);
            tag = Convert.FromBase64String(profile.Tag);
            ciphertext = Convert.FromBase64String(profile.Ciphertext);
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("Файл профиля повреждён или имеет неверный формат.");
        }
        if (salt.Length != 16 || nonce.Length != 12 || tag.Length != 16 || ciphertext.Length == 0 || ciphertext.Length > 48 * 1024)
            throw new InvalidOperationException("Размеры криптографических данных профиля недопустимы.");

        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, profile.Iterations, HashAlgorithmName.SHA256, 32);
        var plaintext = new byte[ciphertext.Length];
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, ciphertext, tag, plaintext);
            return JsonSerializer.Deserialize<LocalOrganizationProfile>(plaintext)
                ?? throw new InvalidOperationException("Не удалось прочитать содержимое профиля.");
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException("Неверный пароль или файл профиля повреждён.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }
}

internal sealed class PasswordPromptForm : Form
{
    private readonly TextBox _password = new() { Width = 340, UseSystemPasswordChar = true };
    private PasswordPromptForm(string title, string prompt)
    {
        Text = title; Width = 410; Height = 155; StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
        var label = new Label { Text = prompt, Dock = DockStyle.Top, Height = 42, Padding = new Padding(8) };
        _password.Left = 18; _password.Top = 48;
        var ok = new Button { Text = "Продолжить", DialogResult = DialogResult.OK, Left = 190, Top = 82, Width = 90 };
        var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, Left = 286, Top = 82, Width = 90 };
        Controls.Add(label); Controls.Add(_password); Controls.Add(ok); Controls.Add(cancel);
        AcceptButton = ok; CancelButton = cancel;
    }

    public static string? ShowPrompt(IWin32Window owner, string title, string prompt)
    {
        using var form = new PasswordPromptForm(title, prompt);
        return form.ShowDialog(owner) == DialogResult.OK ? form._password.Text : null;
    }
}

internal static class BrokerOAuth
{
    public static async Task<OAuthTokens> ConnectAsync(AppSettings settings)
    {
        if (!Uri.TryCreate(settings.BrokerUrl, UriKind.Absolute, out var broker) || broker.Scheme != "https")
            throw new InvalidOperationException("В профиле организации должен быть указан HTTPS OAuth-сервер.");
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        var callback = $"http://127.0.0.1:{port}/oauth/callback";
        var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        try
        {
            var start = new UriBuilder(new Uri(broker, "/oauth/start"));
            start.Query = "account=" + Uri.EscapeDataString(settings.AccountHost) + "&callback=" + Uri.EscapeDataString(callback) + "&nonce=" + Uri.EscapeDataString(nonce);
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
            using var startRequest = new HttpRequestMessage(HttpMethod.Get, start.Uri);
            startRequest.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", settings.ManagerToken);
            using var startResponse = await http.SendAsync(startRequest);
            if (startResponse.StatusCode != HttpStatusCode.Redirect || startResponse.Headers.Location is null)
                throw new InvalidOperationException("Сервер организации отклонил запрос авторизации: " + await startResponse.Content.ReadAsStringAsync());
            var acceptTask = listener.AcceptTcpClientAsync();
            if (!BrowserOpener.TryOpen(startResponse.Headers.Location.ToString(), settings, out var browserError))
                throw new InvalidOperationException("Не удалось открыть окно авторизации в выбранном браузере: " + browserError);
            var completed = await Task.WhenAny(acceptTask, Task.Delay(TimeSpan.FromMinutes(3)));
            if (completed != acceptTask) throw new TimeoutException("Время ожидания авторизации истекло.");
            using var client = await acceptTask;
            using var stream = client.GetStream();
            var headerBytes = new List<byte>();
            var one = new byte[1];
            while (headerBytes.Count < 16384)
            {
                var read = await stream.ReadAsync(one);
                if (read == 0) break;
                headerBytes.Add(one[0]);
                var n = headerBytes.Count;
                if (n >= 4 && headerBytes[n - 4] == 13 && headerBytes[n - 3] == 10 && headerBytes[n - 2] == 13 && headerBytes[n - 1] == 10) break;
            }
            var requestText = Encoding.ASCII.GetString(headerBytes.ToArray());
            var requestLine = requestText.Split("\r\n", StringSplitOptions.None).FirstOrDefault() ?? "";
            var requestParts = requestLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (requestParts.Length < 2 || !requestParts[0].Equals("GET", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Получен некорректный локальный callback.");
            var callbackUri = new Uri(new Uri("http://127.0.0.1:" + port), requestParts[1]);
            var query = ParseQuery(callbackUri.Query);
            var ticket = query.GetValueOrDefault("ticket");
            var returnedNonce = query.GetValueOrDefault("nonce");
            var html = "<!doctype html><meta charset=utf-8><title>MicroCRM Bridge</title><p>Авторизация завершена. Можно вернуться в MicroCRM Bridge.</p>";
            var bodyBytes = Encoding.UTF8.GetBytes(html);
            var header = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nConnection: close\r\nContent-Length: " + bodyBytes.Length + "\r\n\r\n");
            await stream.WriteAsync(header);
            await stream.WriteAsync(bodyBytes);
            if (string.IsNullOrWhiteSpace(ticket) || returnedNonce != nonce) throw new InvalidOperationException("Локальный callback не прошёл проверку.");
            using var redeemRequest = new HttpRequestMessage(HttpMethod.Post, new Uri(broker, "/oauth/redeem"))
            { Content = JsonContent.Create(new { ticket, nonce }) };
            redeemRequest.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", settings.ManagerToken);
            var response = await http.SendAsync(redeemRequest);
            var body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException("Сервер не выдал OAuth-токены: " + AmoApi.SafeError(body));
            using var payloadDoc = JsonDocument.Parse(body);
            var payload = payloadDoc.RootElement;
            var host = payload.GetProperty("accountHost").GetString();
            if (!string.Equals(host, settings.AccountHost, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Сервер вернул токен для другого аккаунта amoCRM.");
            return new OAuthTokens(payload.GetProperty("accessToken").GetString()!, payload.GetProperty("refreshToken").GetString()!, payload.GetProperty("expiresIn").GetInt32());
        }
        finally { listener.Stop(); }
    }

    public static async Task<OAuthTokens> RefreshAsync(AppSettings settings)
    {
        if (!Uri.TryCreate(settings.BrokerUrl, UriKind.Absolute, out var broker) || broker.Scheme != "https")
            throw new InvalidOperationException("Некорректный адрес OAuth-сервера организации.");
        using var http = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(broker, "/oauth/refresh"))
        { Content = JsonContent.Create(new { accountHost = settings.AccountHost, refreshToken = settings.RefreshToken }) };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", settings.ManagerToken);
        var response = await http.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException("Сервер не смог обновить OAuth-токен: " + AmoApi.SafeError(body));
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        return new OAuthTokens(root.GetProperty("accessToken").GetString()!, root.GetProperty("refreshToken").GetString()!, root.GetProperty("expiresIn").GetInt32());
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2);
            var key = Uri.UnescapeDataString(pair[0].Replace('+', ' '));
            var value = pair.Length > 1 ? Uri.UnescapeDataString(pair[1].Replace('+', ' ')) : "";
            result[key] = value;
        }
        return result;
    }
}

internal static class AmoHost
{
    public static string? Normalize(string value)
    {
        var s = value.Trim();
        if (!s.Contains("://", StringComparison.Ordinal)) s = "https://" + s;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return null;
        var host = uri.Host.ToLowerInvariant();
        if (!(host.EndsWith(".amocrm.ru") || host.EndsWith(".amocrm.com") || host.EndsWith(".kommo.com"))) return null;
        if (host.StartsWith("www.") || host.Count(c => c == '.') < 2) return null;
        return host;
    }
    public static string BaseUrl(AppSettings settings) => "https://" + (Normalize(settings.AccountHost) ?? throw new InvalidOperationException("Некорректный адрес amoCRM."));
}

internal sealed record OAuthTokens(string AccessToken, string RefreshToken, int ExpiresIn);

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

internal sealed class AmoApi
{
    private readonly AppSettings _settings;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    public AmoApi(AppSettings settings) => _settings = settings;

    public async Task<string> GetAccountAsync()
    {
        using var doc = await GetJsonAsync("/api/v4/account");
        var name = doc.RootElement.TryGetProperty("name", out var n) ? n.GetString() : null;
        return string.IsNullOrWhiteSpace(name) ? "соединение подтверждено" : name;
    }

    public async Task<List<LeadRecord>> FindLeadsByPhoneAsync(string rawPhone)
    {
        var phone = PhoneTools.Normalize(rawPhone);
        if (phone.Length < 5) return new();

        var leads = new Dictionary<long, LeadRecord>();
        // amoCRM collection endpoints are paginated. Search up to five pages to
        // avoid silently missing a matching contact in a large account.
        for (var page = 1; page <= 5; page++)
        {
            using var contactsDoc = await GetJsonAsync("/api/v4/contacts?limit=250&page=" + page + "&query=" + Uri.EscapeDataString(rawPhone));
            if (!contactsDoc.RootElement.TryGetProperty("_embedded", out var embedded) ||
                !embedded.TryGetProperty("contacts", out var contacts) || contacts.ValueKind != JsonValueKind.Array)
                break;

            foreach (var contact in contacts.EnumerateArray())
            {
                if (!contact.TryGetProperty("id", out var idNode) || !idNode.TryGetInt64(out var contactId)) continue;
                if (!HasMatchingPhone(contact, phone)) continue;

                // The contact-specific endpoint returns linked leads as
                // entity_type=contacts, to_entity_type=leads.
                using var linksDoc = await GetJsonAsync($"/api/v4/contacts/{contactId}/links?limit=250");
                if (!linksDoc.RootElement.TryGetProperty("_embedded", out var linkEmbedded) ||
                    !linkEmbedded.TryGetProperty("links", out var links) || links.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var link in links.EnumerateArray())
                {
                    var entityType = link.TryGetProperty("entity_type", out var et) ? et.GetString() : null;
                    var toType = link.TryGetProperty("to_entity_type", out var t) ? t.GetString() : null;
                    if (!string.Equals(entityType, "contacts", StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(toType, "leads", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!link.TryGetProperty("to_entity_id", out var leadIdNode) || !leadIdNode.TryGetInt64(out var leadId)) continue;
                    if (leads.ContainsKey(leadId)) continue;

                    using var leadDoc = await GetJsonAsync($"/api/v4/leads/{leadId}");
                    var lead = leadDoc.RootElement;
                    var name = lead.TryGetProperty("name", out var nameNode) ? nameNode.GetString() ?? "Сделка без названия" : "Сделка без названия";
                    var created = lead.TryGetProperty("created_at", out var createdNode) && createdNode.TryGetInt64(out var createdAt) ? createdAt : 0;
                    leads[leadId] = new LeadRecord(leadId, name, created, contactId);
                }
            }

            var hasNext = contactsDoc.RootElement.TryGetProperty("_links", out var pageLinks) &&
                          pageLinks.TryGetProperty("next", out var nextLink) && nextLink.ValueKind == JsonValueKind.Object;
            if (!hasNext) break;
        }

        return leads.Values.OrderByDescending(x => x.CreatedAt).ToList();
    }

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
            await RefreshTokenAsync(force: true);
            token = _settings.AccessToken;
            using var retry = new HttpRequestMessage(HttpMethod.Get, AmoHost.BaseUrl(_settings) + path);
            retry.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            retry.Headers.Accept.ParseAdd("application/hal+json");
            response = await Http.SendAsync(retry); body = await response.Content.ReadAsStringAsync();
        }
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"amoCRM API {(int)response.StatusCode}: {SafeError(body)}");
        return JsonDocument.Parse(body);
    }

    private async Task<string> GetValidAccessTokenAsync()
    {
        if (string.IsNullOrWhiteSpace(_settings.AccessToken) || _settings.TokenExpiresAt < DateTimeOffset.UtcNow.AddMinutes(2).ToUnixTimeSeconds())
            await RefreshTokenAsync();
        if (string.IsNullOrWhiteSpace(_settings.AccessToken)) throw new InvalidOperationException("Нет OAuth-токена. Подключи amoCRM в настройках.");
        return _settings.AccessToken;
    }

    private async Task RefreshTokenAsync(bool force = false)
    {
        await _refreshLock.WaitAsync();
        try
        {
            if (!force && _settings.TokenExpiresAt > DateTimeOffset.UtcNow.AddMinutes(2).ToUnixTimeSeconds() && !string.IsNullOrWhiteSpace(_settings.AccessToken)) return;
            if (string.IsNullOrWhiteSpace(_settings.RefreshToken)) throw new InvalidOperationException("Нет Refresh Token. Подключи amoCRM в настройках.");
            if (!string.IsNullOrWhiteSpace(_settings.BrokerUrl))
            {
                var brokerTokens = await BrokerOAuth.RefreshAsync(_settings);
                _settings.AccessToken = brokerTokens.AccessToken;
                _settings.RefreshToken = brokerTokens.RefreshToken;
                _settings.TokenExpiresAt = DateTimeOffset.UtcNow.AddSeconds(brokerTokens.ExpiresIn).ToUnixTimeSeconds();
                SettingsStore.Save(_settings);
                return;
            }
            var body = new { client_id = _settings.ClientId, client_secret = _settings.ClientSecret, grant_type = "refresh_token", refresh_token = _settings.RefreshToken, redirect_uri = _settings.RedirectUri };
            var response = await Http.PostAsJsonAsync(AmoHost.BaseUrl(_settings) + "/oauth2/access_token", body);
            var json = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException("Не удалось обновить токен amoCRM: " + SafeError(json));
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            _settings.AccessToken = root.GetProperty("access_token").GetString()!;
            _settings.RefreshToken = root.GetProperty("refresh_token").GetString()!;
            _settings.TokenExpiresAt = DateTimeOffset.UtcNow.AddSeconds(root.GetProperty("expires_in").GetInt32()).ToUnixTimeSeconds();
            SettingsStore.Save(_settings);
        }
        finally { _refreshLock.Release(); }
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
        return body.Length > 350 ? body[..350] : body;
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
                using var noMatch = new NoticeForm("Клиент не найден", $"В amoCRM не найдены сделки для номера ***{number[^Math.Min(4, number.Length)..]}.");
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


internal sealed class DiagnosticsForm : Form
{
    public DiagnosticsForm(string report)
    {
        Text = "Диагностика MicroCRM Bridge";
        Width = 760; Height = 620; MinimumSize = new Size(620, 420);
        StartPosition = FormStartPosition.CenterParent;
        var text = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill, Font = new Font("Consolas", 9), Text = report };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        var save = new Button { Text = "Сохранить отчёт…", AutoSize = true };
        save.Click += (_, _) =>
        {
            using var dialog = new SaveFileDialog { Filter = "Текстовый отчёт (*.txt)|*.txt", FileName = "MicroCRM-Diagnostics.txt" };
            if (dialog.ShowDialog(this) == DialogResult.OK) File.WriteAllText(dialog.FileName, report, Encoding.UTF8);
        };
        var copy = new Button { Text = "Копировать", AutoSize = true };
        copy.Click += (_, _) => Clipboard.SetText(report);
        var close = new Button { Text = "Закрыть", AutoSize = true };
        close.Click += (_, _) => Close();
        buttons.Controls.Add(close); buttons.Controls.Add(copy); buttons.Controls.Add(save);
        Controls.Add(text); Controls.Add(buttons);
    }
}

internal static class MicroSipDiscovery
{
    public static List<string> FindIniFiles()
    {
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        Add(Path.Combine(appData, "MicroSIP", "microsip.ini"));
        Add(Path.Combine(local, "MicroSIP", "microsip.ini"));
        Add(Path.Combine(appData, "microsip.ini"));
        Add(Path.Combine(local, "microsip.ini"));
        Add(Path.Combine(programFiles, "MicroSIP", "microsip.ini"));
        Add(Path.Combine(programFilesX86, "MicroSIP", "microsip.ini"));

        // Portable installs commonly keep the INI beside MicroSIP.exe.
        try
        {
            foreach (var process in Process.GetProcessesByName("MicroSIP"))
            {
                try
                {
                    var exe = process.MainModule?.FileName;
                    if (!string.IsNullOrWhiteSpace(exe)) Add(Path.Combine(Path.GetDirectoryName(exe)!, "microsip.ini"));
                }
                catch { }
                finally { process.Dispose(); }
            }
        }
        catch { }

        // Read installation directories from both 32-bit and 64-bit uninstall registry views.
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (uninstall is null) continue;
                foreach (var name in uninstall.GetSubKeyNames())
                {
                    try
                    {
                        using var item = uninstall.OpenSubKey(name);
                        var display = item?.GetValue("DisplayName")?.ToString() ?? "";
                        if (!display.Contains("MicroSIP", StringComparison.OrdinalIgnoreCase)) continue;
                        var location = item?.GetValue("InstallLocation")?.ToString();
                        if (!string.IsNullOrWhiteSpace(location)) Add(Path.Combine(location, "microsip.ini"));
                        var icon = item?.GetValue("DisplayIcon")?.ToString()?.Trim('"');
                        if (!string.IsNullOrWhiteSpace(icon) && File.Exists(icon)) Add(Path.Combine(Path.GetDirectoryName(icon)!, "microsip.ini"));
                    }
                    catch { }
                }
            }
            catch { }
        }

        return candidates.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();

        void Add(string path)
        {
            try
            {
                var full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path));
                if (File.Exists(full) && Path.GetFileName(full).Equals("microsip.ini", StringComparison.OrdinalIgnoreCase))
                    candidates.Add(full);
            }
            catch { }
        }
    }
}

internal sealed class MicroSipChoiceForm : Form
{
    private readonly ComboBox _paths = new() { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
    public string? SelectedPath => _paths.SelectedItem?.ToString();

    public MicroSipChoiceForm(IReadOnlyList<string> paths)
    {
        Text = "Выбор конфигурации MicroSIP";
        Width = 650; Height = 170; StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
        var label = new Label { Text = "Найдено несколько файлов настроек. Выбери тот, который использует запущенный MicroSIP:", Dock = DockStyle.Top, Height = 42, Padding = new Padding(8) };
        foreach (var path in paths) _paths.Items.Add(path);
        if (_paths.Items.Count > 0) _paths.SelectedIndex = 0;
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        var ok = new Button { Text = "Выбрать", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, AutoSize = true };
        buttons.Controls.Add(ok); buttons.Controls.Add(cancel);
        Controls.Add(_paths); Controls.Add(label); Controls.Add(buttons);
        AcceptButton = ok; CancelButton = cancel;
    }
}

internal static class BrowserOpener
{
    public static bool TryOpen(string url, AppSettings settings, out string error)
    {
        try
        {
            var selected = settings.Browser ?? "Системный браузер";
            string? exe = null;
            if (!string.IsNullOrWhiteSpace(settings.BrowserPath))
            {
                if (!File.Exists(settings.BrowserPath))
                    throw new FileNotFoundException("Указанный путь к браузеру не существует.", settings.BrowserPath);
                exe = settings.BrowserPath;
            }
            else if (!selected.Equals("Системный браузер", StringComparison.OrdinalIgnoreCase))
            {
                exe = BrowserResolver.Resolve(selected);
                if (string.IsNullOrWhiteSpace(exe))
                    throw new FileNotFoundException("Выбранный браузер не найден. Установи его или укажи путь к EXE.");
            }

            if (string.IsNullOrWhiteSpace(exe))
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, ArgumentList = { url } });
            error = "";
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            AppLog.Write("Не удалось открыть браузер: " + ex.Message);
            return false;
        }
    }

    public static void Open(string url, AppSettings settings)
    {
        if (!TryOpen(url, settings, out var error))
            AppLog.Write("Открытие ссылки не выполнено: " + error);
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

    public static string GetValue(string path, string key)
    {
        if (!File.Exists(path)) return "";
        var value = new StringBuilder(4096);
        GetPrivateProfileString("Settings", key, "", value, (uint)value.Capacity, path);
        return value.ToString();
    }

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
