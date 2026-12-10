using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpClient();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
});
var app = builder.Build();

var clientId = Required("AMO_CLIENT_ID");
var clientSecret = Required("AMO_CLIENT_SECRET");
var redirectUri = Required("AMO_REDIRECT_URI");
var adminApiKey = Required("BROKER_ADMIN_API_KEY");
if (adminApiKey.Length < 32) throw new InvalidOperationException("BROKER_ADMIN_API_KEY must contain at least 32 characters.");
var allowedHosts = Required("ALLOWED_AMO_HOSTS").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    .Select(x => NormalizeHost(x) ?? throw new InvalidOperationException("Invalid host in ALLOWED_AMO_HOSTS: " + x)).ToHashSet(StringComparer.OrdinalIgnoreCase);
if (!Uri.TryCreate(redirectUri, UriKind.Absolute, out var redirect) || redirect.Scheme != "https")
    throw new InvalidOperationException("AMO_REDIRECT_URI must be an HTTPS URL registered in amoCRM.");

var dataPath = Environment.GetEnvironmentVariable("BROKER_DATA_PATH");
if (string.IsNullOrWhiteSpace(dataPath)) dataPath = Path.Combine(AppContext.BaseDirectory, "data", "manager-store.json");
var managerStore = new ManagerStore(dataPath);
var pending = new ConcurrentDictionary<string, PendingAuth>();
var tickets = new ConcurrentDictionary<string, RedeemableTokens>();
var refreshLocks = new ConcurrentDictionary<string, SemaphoreSlim>(StringComparer.Ordinal);
var http = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient();

app.UseRateLimiter();

// Admin API uses a separate high-entropy secret. Never put this key in manager profiles.
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/admin"))
    {
        if (!SecretEquals(context.Request.Headers["X-MicroCRM-Admin"].ToString(), adminApiKey))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsync("Invalid administrator credential.");
            return;
        }
    }
    await next();
});

// All operational OAuth calls require an individually revocable manager credential.
app.Use(async (context, next) =>
{
    var path = (context.Request.Path.Value ?? "").TrimEnd('/');
    var protectedPath = path.Equals("/oauth/start", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/oauth/redeem", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/oauth/refresh", StringComparison.OrdinalIgnoreCase);
    if (protectedPath)
    {
        var auth = context.Request.Headers["Authorization"].ToString();
        var token = auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? auth[7..].Trim() : "";
        var manager = managerStore.FindByToken(token);
        if (manager is null || !manager.Active)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsync("Manager access is missing or revoked. Re-enroll with a valid invitation.");
            return;
        }
        context.Items["manager"] = manager;
    }
    await next();
});

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "MicroCRM OAuth Broker", version = "1.0.0-rc4", utc = DateTimeOffset.UtcNow }));

app.MapPost("/admin/invitations", (CreateInvitationRequest request) =>
{
    var label = string.IsNullOrWhiteSpace(request.Label) ? "Manager" : request.Label.Trim();
    if (label.Length > 100) return Results.BadRequest("Invitation label must be 100 characters or fewer.");
    var expiresHours = Math.Clamp(request.ExpiresInHours ?? 72, 1, 720);
    var rawCode = RandomToken(32);
    var invitation = managerStore.CreateInvitation(label, Hash(rawCode), DateTimeOffset.UtcNow.AddHours(expiresHours));
    return Results.Ok(new { invitationId = invitation.Id, label = invitation.Label, invitationCode = rawCode, expiresAtUtc = invitation.ExpiresAtUtc });
});

app.MapGet("/admin/managers", () => Results.Ok(managerStore.ListManagers().Select(m => new
{
    managerId = m.Id, label = m.Label, active = m.Active, createdAtUtc = m.CreatedAtUtc, revokedAtUtc = m.RevokedAtUtc
})));

app.MapPost("/admin/managers/{id}/revoke", (string id) =>
    managerStore.Revoke(id) ? Results.Ok(new { managerId = id, active = false }) : Results.NotFound("Manager not found."));

app.MapPost("/enroll", (EnrollRequest request) =>
{
    if (string.IsNullOrWhiteSpace(request.InvitationCode)) return Results.BadRequest("Invitation code is required.");
    var result = managerStore.RedeemInvitation(Hash(request.InvitationCode.Trim()));
    if (result is null) return Results.Problem("Invitation is invalid, expired, or already used.", statusCode: StatusCodes.Status401Unauthorized);
    return Results.Ok(new { managerId = result.Value.Manager.Id, managerLabel = result.Value.Manager.Label, managerToken = result.Value.RawToken });
});

app.MapGet("/oauth/start", (string account, string callback, string nonce, HttpContext context) =>
{
    var host = NormalizeHost(account);
    if (host is null || !allowedHosts.Contains(host)) return Results.BadRequest("This amoCRM account is not allowed by the organization broker.");
    if (!Uri.TryCreate(callback, UriKind.Absolute, out var callbackUri) || callbackUri.Scheme != "http" || callbackUri.Host != "127.0.0.1" || callbackUri.Port is < 1024 or > 65535 || !callbackUri.AbsolutePath.Equals("/oauth/callback", StringComparison.Ordinal))
        return Results.BadRequest("Callback must be a local 127.0.0.1 callback URL.");
    if (nonce.Length < 32 || nonce.Length > 256) return Results.BadRequest("Invalid nonce.");
    var manager = (ManagerRecord)context.Items["manager"]!;
    Cleanup();
    var state = RandomToken(32);
    pending[state] = new PendingAuth(host, callbackUri.ToString(), nonce, manager.Id, DateTimeOffset.UtcNow.AddMinutes(10));
    var authDomain = host.EndsWith(".kommo.com", StringComparison.OrdinalIgnoreCase) ? "www.kommo.com" : host.EndsWith(".amocrm.com", StringComparison.OrdinalIgnoreCase) ? "www.amocrm.com" : "www.amocrm.ru";
    var auth = new UriBuilder("https://" + authDomain + "/oauth") { Query = "client_id=" + Uri.EscapeDataString(clientId) + "&state=" + Uri.EscapeDataString(state) + "&mode=post_message" };
    return Results.Redirect(auth.Uri.ToString());
});

app.MapGet("/oauth/callback", async (string? code, string? state, HttpContext context) =>
{
    if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(state) || !pending.TryRemove(state, out var auth)) return Results.BadRequest("OAuth state is missing, expired, or already used.");
    if (auth.ExpiresAt < DateTimeOffset.UtcNow) return Results.BadRequest("OAuth request expired. Start again from MicroCRM Bridge.");
    if (!allowedHosts.Contains(auth.AccountHost) || !managerStore.IsActive(auth.ManagerId)) return Results.Problem("Manager access was revoked during authorization.", statusCode: StatusCodes.Status401Unauthorized);
    using var tokenResponse = await http.PostAsJsonAsync("https://" + auth.AccountHost + "/oauth2/access_token", new
    {
        client_id = clientId, client_secret = clientSecret, grant_type = "authorization_code", code, redirect_uri = redirectUri
    });
    var body = await tokenResponse.Content.ReadAsStringAsync();
    if (!tokenResponse.IsSuccessStatusCode) return Results.Problem("amoCRM token exchange failed: " + SafeError(body), statusCode: (int)tokenResponse.StatusCode);
    using var json = JsonDocument.Parse(body);
    var root = json.RootElement;
    var token = new TokenPayload(root.GetProperty("access_token").GetString()!, root.GetProperty("refresh_token").GetString()!, root.GetProperty("expires_in").GetInt32(), auth.AccountHost);
    // Bind the rotating refresh token to this exact manager and tenant. Only a hash is persisted.
    if (!managerStore.BindOAuth(auth.ManagerId, auth.AccountHost, token.RefreshToken))
        return Results.Unauthorized();
    var ticket = RandomToken(32);
    tickets[ticket] = new RedeemableTokens(token, auth.Nonce, auth.ManagerId, DateTimeOffset.UtcNow.AddMinutes(2));
    var callbackUri = new UriBuilder(auth.CallbackUrl) { Query = "ticket=" + Uri.EscapeDataString(ticket) + "&nonce=" + Uri.EscapeDataString(auth.Nonce) };
    context.Response.Headers["Cache-Control"] = "no-store";
    context.Response.Headers["Pragma"] = "no-cache";
    return Results.Redirect(callbackUri.Uri.ToString());
});

app.MapPost("/oauth/refresh", async (RefreshRequest request, HttpContext context) =>
{
    var manager = (ManagerRecord)context.Items["manager"]!;
    var host = NormalizeHost(request.AccountHost);
    if (host is null || !allowedHosts.Contains(host)) return Results.BadRequest("This amoCRM account is not allowed by the organization broker.");
    if (string.IsNullOrWhiteSpace(request.RefreshToken)) return Results.BadRequest("Refresh token is required.");

    // Serialize refreshes for one manager: amoCRM rotates refresh tokens, so two
    // concurrent requests with the same old token must not race each other.
    var refreshLock = refreshLocks.GetOrAdd(manager.Id, _ => new SemaphoreSlim(1, 1));
    await refreshLock.WaitAsync();
    try
    {
        if (!managerStore.IsActive(manager.Id)) return Results.Unauthorized();
        if (!managerStore.OwnsRefreshToken(manager.Id, host, request.RefreshToken))
            return Results.Unauthorized();

        using var tokenResponse = await http.PostAsJsonAsync("https://" + host + "/oauth2/access_token", new
        {
            client_id = clientId, client_secret = clientSecret, grant_type = "refresh_token", refresh_token = request.RefreshToken, redirect_uri = redirectUri
        });
        var body = await tokenResponse.Content.ReadAsStringAsync();
        if (!tokenResponse.IsSuccessStatusCode) return Results.Problem("amoCRM refresh failed: " + SafeError(body), statusCode: (int)tokenResponse.StatusCode);
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        var refreshed = new TokenPayload(root.GetProperty("access_token").GetString()!, root.GetProperty("refresh_token").GetString()!, root.GetProperty("expires_in").GetInt32(), host);
        if (!managerStore.RotateRefreshToken(manager.Id, host, request.RefreshToken, refreshed.RefreshToken))
            return Results.Unauthorized();
        return Results.Ok(refreshed);
    }
    finally { refreshLock.Release(); }
});

app.MapPost("/oauth/redeem", (RedeemRequest request, HttpContext context) =>
{
    var manager = (ManagerRecord)context.Items["manager"]!;
    if (string.IsNullOrWhiteSpace(request.Ticket) || string.IsNullOrWhiteSpace(request.Nonce)) return Results.BadRequest("Ticket and nonce are required.");
    if (!tickets.TryRemove(request.Ticket, out var stored) || stored.ExpiresAt < DateTimeOffset.UtcNow) return Results.BadRequest("Ticket expired or already redeemed.");
    if (!managerStore.IsActive(manager.Id) || stored.ManagerId != manager.Id) return Results.Unauthorized();
    if (!SecretEquals(stored.Nonce, request.Nonce)) return Results.Unauthorized();
    context.Response.Headers["Cache-Control"] = "no-store";
    return Results.Ok(stored.Token);
});

app.MapGet("/", () => Results.Text("MicroCRM OAuth Broker 1.0.0-rc4"));
app.Run();

void Cleanup()
{
    foreach (var old in pending.Where(x => x.Value.ExpiresAt < DateTimeOffset.UtcNow).Select(x => x.Key).ToArray()) pending.TryRemove(old, out _);
    foreach (var old in tickets.Where(x => x.Value.ExpiresAt < DateTimeOffset.UtcNow).Select(x => x.Key).ToArray()) tickets.TryRemove(old, out _);
}

static string Required(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : throw new InvalidOperationException($"Missing required environment variable: {name}");
static string RandomToken(int bytes) => Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
static bool SecretEquals(string a, string b)
{
    var left = Encoding.UTF8.GetBytes(a ?? ""); var right = Encoding.UTF8.GetBytes(b ?? "");
    return left.Length == right.Length && CryptographicOperations.FixedTimeEquals(left, right);
}
static string? NormalizeHost(string value)
{
    var raw = value.Trim(); if (!raw.Contains("://", StringComparison.Ordinal)) raw = "https://" + raw;
    if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || uri.AbsolutePath != "/") return null;
    var host = uri.Host.ToLowerInvariant();
    return (host.EndsWith(".amocrm.ru") || host.EndsWith(".amocrm.com") || host.EndsWith(".kommo.com")) && host.Count(c => c == '.') >= 2 ? host : null;
}
static string SafeError(string body)
{
    try { using var doc = JsonDocument.Parse(body); if (doc.RootElement.TryGetProperty("hint", out var hint)) return hint.GetString() ?? "OAuth error"; if (doc.RootElement.TryGetProperty("title", out var title)) return title.GetString() ?? "OAuth error"; }
    catch { }
    return body.Length > 300 ? body[..300] : body;
}
record PendingAuth(string AccountHost, string CallbackUrl, string Nonce, string ManagerId, DateTimeOffset ExpiresAt);
record RedeemableTokens(TokenPayload Token, string Nonce, string ManagerId, DateTimeOffset ExpiresAt);
record TokenPayload(string AccessToken, string RefreshToken, int ExpiresIn, string AccountHost);
record RedeemRequest(string Ticket, string Nonce);
record RefreshRequest(string AccountHost, string RefreshToken);
record CreateInvitationRequest(string? Label, int? ExpiresInHours);
record EnrollRequest(string InvitationCode);

sealed class ManagerStore
{
    private readonly string _path;
    private readonly object _gate = new();
    private StoreData _data;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    public ManagerStore(string path)
    {
        _path = path;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        try { _data = File.Exists(path) ? JsonSerializer.Deserialize<StoreData>(File.ReadAllText(path)) ?? new() : new(); }
        catch (Exception ex) { throw new InvalidOperationException("Cannot load manager store. Back up and repair the store file before starting broker.", ex); }
    }
    public InvitationRecord CreateInvitation(string label, string codeHash, DateTimeOffset expires)
    {
        lock (_gate) { _data.Invitations.RemoveAll(x => x.ExpiresAtUtc < DateTimeOffset.UtcNow || x.Used); var item = new InvitationRecord(Guid.NewGuid().ToString("N"), label, codeHash, DateTimeOffset.UtcNow, expires, false); _data.Invitations.Add(item); Save(); return item; }
    }
    public (ManagerRecord Manager, string RawToken)? RedeemInvitation(string codeHash)
    {
        lock (_gate)
        {
            _data.Invitations.RemoveAll(x => x.ExpiresAtUtc < DateTimeOffset.UtcNow || x.Used);
            var invite = _data.Invitations.FirstOrDefault(x => !x.Used && x.ExpiresAtUtc > DateTimeOffset.UtcNow && SecretEquals(x.CodeHash, codeHash));
            if (invite is null) return null;
            invite.Used = true;
            var raw = RandomTokenLocal(48);
            var manager = new ManagerRecord(Guid.NewGuid().ToString("N"), invite.Label, HashLocal(raw), true, DateTimeOffset.UtcNow, null);
            _data.Managers.Add(manager); Save(); return (manager, raw);
        }
    }
    public ManagerRecord? FindByToken(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var hash = HashLocal(raw);
        lock (_gate) return _data.Managers.FirstOrDefault(x => x.Active && SecretEquals(x.TokenHash, hash));
    }
    public bool IsActive(string id) { lock (_gate) return _data.Managers.Any(x => x.Id == id && x.Active); }
    public bool BindOAuth(string id, string accountHost, string refreshToken)
    {
        lock (_gate)
        {
            var manager = _data.Managers.FirstOrDefault(x => x.Id == id && x.Active);
            if (manager is null) return false;
            manager.AccountHost = accountHost;
            manager.RefreshTokenHash = HashLocal(refreshToken);
            Save();
            return true;
        }
    }
    public bool OwnsRefreshToken(string id, string accountHost, string refreshToken)
    {
        lock (_gate)
        {
            var manager = _data.Managers.FirstOrDefault(x => x.Id == id && x.Active);
            if (manager is null || !string.Equals(manager.AccountHost, accountHost, StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(manager.RefreshTokenHash)) return false;
            return SecretEquals(manager.RefreshTokenHash, HashLocal(refreshToken));
        }
    }
    public bool RotateRefreshToken(string id, string accountHost, string oldRefreshToken, string newRefreshToken)
    {
        lock (_gate)
        {
            var manager = _data.Managers.FirstOrDefault(x => x.Id == id && x.Active);
            if (manager is null || !string.Equals(manager.AccountHost, accountHost, StringComparison.OrdinalIgnoreCase) || !SecretEquals(manager.RefreshTokenHash, HashLocal(oldRefreshToken))) return false;
            manager.RefreshTokenHash = HashLocal(newRefreshToken);
            Save();
            return true;
        }
    }
    public bool Revoke(string id)
    {
        lock (_gate) { var manager = _data.Managers.FirstOrDefault(x => x.Id == id); if (manager is null) return false; manager.Active = false; manager.RevokedAtUtc = DateTimeOffset.UtcNow; Save(); return true; }
    }
    public List<ManagerRecord> ListManagers() { lock (_gate) return _data.Managers.ToList(); }
    private void Save()
    {
        var temp = _path + ".tmp"; File.WriteAllText(temp, JsonSerializer.Serialize(_data, JsonOptions)); File.Move(temp, _path, true);
    }
    private static string HashLocal(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static string RandomTokenLocal(int bytes) => Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static bool SecretEquals(string a, string b) { var x = Encoding.UTF8.GetBytes(a); var y = Encoding.UTF8.GetBytes(b); return x.Length == y.Length && CryptographicOperations.FixedTimeEquals(x, y); }
    public sealed class StoreData { public List<InvitationRecord> Invitations { get; set; } = new(); public List<ManagerRecord> Managers { get; set; } = new(); }
}
sealed class InvitationRecord
{
    public string Id { get; set; } = ""; public string Label { get; set; } = ""; public string CodeHash { get; set; } = ""; public DateTimeOffset CreatedAtUtc { get; set; } public DateTimeOffset ExpiresAtUtc { get; set; } public bool Used { get; set; }
    public InvitationRecord() { }
    public InvitationRecord(string id, string label, string hash, DateTimeOffset created, DateTimeOffset expires, bool used) { Id=id; Label=label; CodeHash=hash; CreatedAtUtc=created; ExpiresAtUtc=expires; Used=used; }
}
sealed class ManagerRecord
{
    public string Id { get; set; } = ""; public string Label { get; set; } = ""; public string TokenHash { get; set; } = ""; public bool Active { get; set; } public DateTimeOffset CreatedAtUtc { get; set; } public DateTimeOffset? RevokedAtUtc { get; set; }
    // Only the SHA-256 hash of the current rotating amoCRM refresh token is stored.
    public string AccountHost { get; set; } = ""; public string RefreshTokenHash { get; set; } = "";
    public ManagerRecord() { }
    public ManagerRecord(string id, string label, string tokenHash, bool active, DateTimeOffset created, DateTimeOffset? revoked) { Id=id; Label=label; TokenHash=tokenHash; Active=active; CreatedAtUtc=created; RevokedAtUtc=revoked; }
}
