using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Web;
using Pcus.Core;

namespace Pcus.Services;

/// <summary>
/// OAuth client ids for sign-in. They identify the PCUS app to Google / GitHub (they are not user passwords).
/// Read from oauth.json embedded at build time, or from %AppData%\PCUS\oauth.json (overrides). See docs/LOGIN_SETUP.md.
/// </summary>
public sealed class OAuthConfig
{
    public string? GitHubClientId { get; set; }
    public string? GoogleClientId { get; set; }
    /// <summary>Google issues a "secret" for desktop apps too; Google documents it as not confidential for installed apps.</summary>
    public string? GoogleClientSecret { get; set; }

    public bool HasGitHub => !string.IsNullOrWhiteSpace(GitHubClientId);
    public bool HasGoogle => !string.IsNullOrWhiteSpace(GoogleClientId) && !string.IsNullOrWhiteSpace(GoogleClientSecret);

    /// <summary>Client ids embedded at build time (src/PCUS/oauth.json); %AppData%\PCUS\oauth.json can override single values.</summary>
    public static OAuthConfig Load()
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        var config = new OAuthConfig();
        try
        {
            using var stream = typeof(OAuthConfig).Assembly.GetManifestResourceStream("oauth.json");
            if (stream is not null) config = JsonSerializer.Deserialize<OAuthConfig>(stream, options) ?? config;
        }
        catch (Exception ex) { Log.Warn("Embedded oauth.json could not be read: " + ex.Message); }
        try
        {
            var user = Path.Combine(AppPaths.DataFolder, "oauth.json");
            if (File.Exists(user) && JsonSerializer.Deserialize<OAuthConfig>(File.ReadAllText(user), options) is { } o)
            {
                if (!string.IsNullOrWhiteSpace(o.GitHubClientId)) config.GitHubClientId = o.GitHubClientId;
                if (!string.IsNullOrWhiteSpace(o.GoogleClientId)) config.GoogleClientId = o.GoogleClientId;
                if (!string.IsNullOrWhiteSpace(o.GoogleClientSecret)) config.GoogleClientSecret = o.GoogleClientSecret;
            }
        }
        catch (Exception ex) { Log.Warn("oauth.json could not be read: " + ex.Message); }
        config.GitHubClientId = config.GitHubClientId?.Trim();
        config.GoogleClientId = config.GoogleClientId?.Trim();
        config.GoogleClientSecret = config.GoogleClientSecret?.Trim();
        return config;
    }
}

/// <summary>Signed-in account, stored encrypted for the current Windows user (DPAPI) in %AppData%\PCUS\account.dat.</summary>
public sealed class AccountData
{
    public string Provider { get; set; } = "";     // "google" or "github"
    public string AccessToken { get; set; } = "";
    public string? RefreshToken { get; set; }
    public DateTime? ExpiresUtc { get; set; }
    public string? Name { get; set; }
    public string? Email { get; set; }
    public string? Login { get; set; }
    public string? AvatarUrl { get; set; }
    public string? BackupId { get; set; }           // Gist id or Drive file id
    public DateTime? LastBackupUtc { get; set; }
}

public sealed record DeviceCode(string UserCode, string VerificationUri);

public sealed class AccountException(string messageKey, string? detail = null) : Exception(detail ?? messageKey)
{
    public string MessageKey { get; } = messageKey;
}

/// <summary>
/// "Sign in with Google / GitHub" and settings backup to the user's own cloud storage. No PCUS server is involved:
///  • GitHub: OAuth device flow (the user enters a short code on github.com). Backup = a private (secret) Gist.
///  • Google: OAuth for desktop apps with a loopback redirect + PKCE. Backup = the hidden app-data folder of the
///    user's Google Drive (scope drive.appdata: PCUS can only see its own file there, nothing else in Drive).
/// </summary>
public sealed class AccountService
{
    private const string BackupFileName = "pcus-settings.json";
    private static readonly string AccountFile = Path.Combine(AppPaths.DataFolder, "account.dat");

    private readonly HttpClient _http;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public OAuthConfig Config { get; } = OAuthConfig.Load();
    public AccountData? Account { get; private set; }

    public event Action? Changed;

    public AccountService()
    {
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"PCUS/{AppInfo.Version}");
        Account = LoadAccount();
    }

    // ═════════════════════════════════════════════════════════════════════════
    //  GitHub — device flow
    // ═════════════════════════════════════════════════════════════════════════

    public async Task SignInGitHubAsync(Action<DeviceCode> showCode, CancellationToken ct)
    {
        if (!Config.HasGitHub) throw new AccountException("acc_err_not_configured");

        var start = await PostFormAsync("https://github.com/login/device/code",
            new() { ["client_id"] = Config.GitHubClientId!, ["scope"] = "read:user user:email gist" }, ct);
        string deviceCode = Need(start, "device_code");
        string userCode = Need(start, "user_code");
        string uri = start["verification_uri"]?.ToString() ?? "https://github.com/login/device";
        int interval = Math.Max(5, start["interval"]?.GetValue<int>() ?? 5);
        int expires = start["expires_in"]?.GetValue<int>() ?? 900;

        showCode(new DeviceCode(userCode, uri));
        Shell.OpenUrl(uri);

        var deadline = DateTime.UtcNow.AddSeconds(expires);
        string? token = null;
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromSeconds(interval), ct);
            var poll = await PostFormAsync("https://github.com/login/oauth/access_token", new()
            {
                ["client_id"] = Config.GitHubClientId!,
                ["device_code"] = deviceCode,
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
            }, ct);
            if (poll["access_token"]?.ToString() is { Length: > 0 } t) { token = t; break; }
            switch (poll["error"]?.ToString())
            {
                case "authorization_pending": continue;
                case "slow_down": interval += 5; continue;
                case "expired_token": throw new AccountException("acc_err_expired");
                case "access_denied": throw new AccountException("acc_err_denied");
                case "device_flow_disabled": throw new AccountException("acc_err_device_flow");
                case "incorrect_client_credentials": throw new AccountException("acc_err_not_configured", "GitHub client id is wrong");
                default: throw new AccountException("acc_err_generic", poll["error_description"]?.ToString() ?? poll["error"]?.ToString());
            }
        }
        if (token is null) throw new AccountException("acc_err_expired");

        var user = await GetJsonAsync("https://api.github.com/user", token, ct, github: true);
        var account = new AccountData
        {
            Provider = "github",
            AccessToken = token,
            Login = user["login"]?.ToString(),
            Name = user["name"]?.ToString() is { Length: > 0 } n ? n : user["login"]?.ToString(),
            Email = user["email"]?.ToString(),
            AvatarUrl = user["avatar_url"]?.ToString(),
        };
        SetAccount(account);
        Log.Info($"Signed in with GitHub as {account.Login}");
    }

    // ═════════════════════════════════════════════════════════════════════════
    //  Google — loopback redirect + PKCE
    // ═════════════════════════════════════════════════════════════════════════

    public async Task SignInGoogleAsync(CancellationToken ct)
    {
        if (!Config.HasGoogle) throw new AccountException("acc_err_not_configured");

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string redirect = $"http://127.0.0.1:{port}/";

        string verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        string challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        string state = Base64Url(RandomNumberGenerator.GetBytes(16));

        string url = "https://accounts.google.com/o/oauth2/v2/auth"
            + "?client_id=" + Uri.EscapeDataString(Config.GoogleClientId!)
            + "&redirect_uri=" + Uri.EscapeDataString(redirect)
            + "&response_type=code"
            + "&scope=" + Uri.EscapeDataString("openid email profile https://www.googleapis.com/auth/drive.appdata")
            + "&code_challenge=" + challenge + "&code_challenge_method=S256"
            + "&state=" + state
            + "&access_type=offline&prompt=consent";
        Shell.OpenUrl(url);

        string? code = null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        while (code is null)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(timeout.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new AccountException("acc_err_expired"); }

            using (client)
            {
                var stream = client.GetStream();
                var buffer = new byte[8192];
                // Browsers open speculative "preconnect" sockets that never send anything: don't wait on them
                int read;
                using (var perClient = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token))
                {
                    perClient.CancelAfter(TimeSpan.FromSeconds(3));
                    try { read = await stream.ReadAsync(buffer, perClient.Token); }
                    catch (OperationCanceledException) when (!timeout.IsCancellationRequested) { continue; }
                    catch (IOException) { continue; }
                }
                if (read == 0) continue;
                string request = Encoding.ASCII.GetString(buffer, 0, read);
                string line = request.Split("\r\n")[0];                     // GET /?state=..&code=.. HTTP/1.1
                string target = line.Split(' ').ElementAtOrDefault(1) ?? "/";
                var query = HttpUtility.ParseQueryString(target.Contains('?') ? target[(target.IndexOf('?') + 1)..] : "");

                bool done = query["code"] is not null || query["error"] is not null;
                string html = done
                    ? "<html><head><meta charset='utf-8'><title>PCUS</title></head><body style='background:#000;color:#fff;font-family:Segoe UI,sans-serif;text-align:center;padding-top:80px'>"
                      + $"<h2>{WebUtility.HtmlEncode(Loc.T(query["error"] is null ? "acc_browser_ok" : "acc_browser_fail"))}</h2>"
                      + $"<p style='color:#b3b3b3'>{WebUtility.HtmlEncode(Loc.T("acc_browser_close"))}</p></body></html>"
                    : "";
                var body = Encoding.UTF8.GetBytes(html);
                var header = Encoding.ASCII.GetBytes($"HTTP/1.1 {(done ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(header, timeout.Token);
                await stream.WriteAsync(body, timeout.Token);
                if (!done) continue;

                if (query["state"] != state) throw new AccountException("acc_err_generic", "state mismatch");
                if (query["error"] is string err)
                    throw new AccountException(err == "access_denied" ? "acc_err_denied" : "acc_err_generic", err);
                code = query["code"];
            }
        }
        // Bring PCUS back to the front is left to the user: stealing focus from the browser is considered rude

        var tokens = await PostFormAsync("https://oauth2.googleapis.com/token", new()
        {
            ["code"] = code,
            ["client_id"] = Config.GoogleClientId!,
            ["client_secret"] = Config.GoogleClientSecret!,
            ["redirect_uri"] = redirect,
            ["grant_type"] = "authorization_code",
            ["code_verifier"] = verifier,
        }, ct);
        string access = Need(tokens, "access_token");
        var info = await GetJsonAsync("https://openidconnect.googleapis.com/v1/userinfo", access, ct);
        var account = new AccountData
        {
            Provider = "google",
            AccessToken = access,
            RefreshToken = tokens["refresh_token"]?.ToString(),
            ExpiresUtc = DateTime.UtcNow.AddSeconds((tokens["expires_in"]?.GetValue<int>() ?? 3600) - 60),
            Name = info["name"]?.ToString(),
            Email = info["email"]?.ToString(),
            AvatarUrl = info["picture"]?.ToString(),
        };
        SetAccount(account);
        Log.Info("Signed in with Google");
    }

    private async Task<string> GoogleTokenAsync(CancellationToken ct)
    {
        var a = Account ?? throw new AccountException("acc_err_signed_out");
        if (a.ExpiresUtc is DateTime exp && exp > DateTime.UtcNow) return a.AccessToken;
        if (a.RefreshToken is null) throw new AccountException("acc_err_session");
        var tokens = await PostFormAsync("https://oauth2.googleapis.com/token", new()
        {
            ["client_id"] = Config.GoogleClientId!,
            ["client_secret"] = Config.GoogleClientSecret!,
            ["refresh_token"] = a.RefreshToken,
            ["grant_type"] = "refresh_token",
        }, ct);
        if (tokens["access_token"]?.ToString() is not { Length: > 0 } access)
            throw new AccountException("acc_err_session", tokens["error"]?.ToString());
        a.AccessToken = access;
        a.ExpiresUtc = DateTime.UtcNow.AddSeconds((tokens["expires_in"]?.GetValue<int>() ?? 3600) - 60);
        SaveAccount(a);
        return access;
    }

    // ═════════════════════════════════════════════════════════════════════════
    //  Backup / restore
    // ═════════════════════════════════════════════════════════════════════════

    public async Task BackupAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            var a = Account ?? throw new AccountException("acc_err_signed_out");
            string json = AppSettings.Current.ToBackupJson();
            if (a.Provider == "github") await GitHubBackupAsync(a, json, ct);
            else await GoogleBackupAsync(a, json, ct);
            a.LastBackupUtc = DateTime.UtcNow;
            SaveAccount(a);
            Log.Info($"Settings backed up to {a.Provider}");
        }
        finally { _lock.Release(); Changed?.Invoke(); }
    }

    /// <summary>Downloads the backup. null = there is no backup yet.</summary>
    public async Task<AppSettings?> DownloadBackupAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            var a = Account ?? throw new AccountException("acc_err_signed_out");
            string? json = a.Provider == "github" ? await GitHubDownloadAsync(a, ct) : await GoogleDownloadAsync(a, ct);
            if (json is null) return null;
            return AppSettings.FromBackupJson(json) ?? throw new AccountException("acc_err_bad_backup");
        }
        finally { _lock.Release(); }
    }

    private async Task GitHubBackupAsync(AccountData a, string json, CancellationToken ct)
    {
        a.BackupId ??= await FindGistAsync(a.AccessToken, ct);
        var body = new JsonObject
        {
            ["description"] = "PCUS settings backup",
            ["files"] = new JsonObject { [BackupFileName] = new JsonObject { ["content"] = json } },
        };
        if (a.BackupId is null)
        {
            body["public"] = false;
            var created = await SendJsonAsync(HttpMethod.Post, "https://api.github.com/gists", a.AccessToken, body, ct, github: true);
            a.BackupId = created["id"]?.ToString();
        }
        else
        {
            try { await SendJsonAsync(HttpMethod.Patch, $"https://api.github.com/gists/{a.BackupId}", a.AccessToken, body, ct, github: true); }
            catch (AccountException ex) when (ex.Message.Contains("404"))
            {
                a.BackupId = null; // deleted on github.com: create a new one
                await GitHubBackupAsync(a, json, ct);
            }
        }
    }

    private async Task<string?> GitHubDownloadAsync(AccountData a, CancellationToken ct)
    {
        a.BackupId ??= await FindGistAsync(a.AccessToken, ct);
        if (a.BackupId is null) return null;
        var gist = await GetJsonAsync($"https://api.github.com/gists/{a.BackupId}", a.AccessToken, ct, github: true);
        var file = gist["files"]?[BackupFileName];
        if (file is null) return null;
        if (file["truncated"]?.GetValue<bool>() == true && file["raw_url"]?.ToString() is string raw)
            return await _http.GetStringAsync(raw, ct);
        return file["content"]?.ToString();
    }

    private async Task<string?> FindGistAsync(string token, CancellationToken ct)
    {
        for (int page = 1; page <= 5; page++)
        {
            var list = await GetJsonArrayAsync($"https://api.github.com/gists?per_page=100&page={page}", token, ct);
            foreach (var g in list)
                if (g?["files"]?[BackupFileName] is not null) return g["id"]?.ToString();
            if (list.Count < 100) break;
        }
        return null;
    }

    private async Task GoogleBackupAsync(AccountData a, string json, CancellationToken ct)
    {
        string token = await GoogleTokenAsync(ct);
        a.BackupId ??= await FindDriveFileAsync(token, ct);
        if (a.BackupId is not null)
        {
            using var req = new HttpRequestMessage(HttpMethod.Patch, $"https://www.googleapis.com/upload/drive/v3/files/{a.BackupId}?uploadType=media")
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var res = await _http.SendAsync(req, ct);
            if (res.StatusCode == HttpStatusCode.NotFound) { a.BackupId = null; }
            else { await EnsureOk(res, ct); return; }
        }

        const string boundary = "pcus_backup_boundary";
        var metadata = new JsonObject { ["name"] = BackupFileName, ["parents"] = new JsonArray("appDataFolder") }.ToJsonString();
        var multipart = $"--{boundary}\r\nContent-Type: application/json; charset=UTF-8\r\n\r\n{metadata}\r\n" +
                        $"--{boundary}\r\nContent-Type: application/json\r\n\r\n{json}\r\n--{boundary}--";
        using var create = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/upload/drive/v3/files?uploadType=multipart&fields=id")
        {
            Content = new StringContent(multipart, Encoding.UTF8),
        };
        create.Content.Headers.ContentType = MediaTypeHeaderValue.Parse($"multipart/related; boundary={boundary}");
        create.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var created = await _http.SendAsync(create, ct);
        await EnsureOk(created, ct);
        a.BackupId = JsonNode.Parse(await created.Content.ReadAsStringAsync(ct))?["id"]?.ToString();
    }

    private async Task<string?> GoogleDownloadAsync(AccountData a, CancellationToken ct)
    {
        string token = await GoogleTokenAsync(ct);
        a.BackupId ??= await FindDriveFileAsync(token, ct);
        if (a.BackupId is null) return null;
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://www.googleapis.com/drive/v3/files/{a.BackupId}?alt=media");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var res = await _http.SendAsync(req, ct);
        if (res.StatusCode == HttpStatusCode.NotFound) { a.BackupId = null; return null; }
        await EnsureOk(res, ct);
        return await res.Content.ReadAsStringAsync(ct);
    }

    private async Task<string?> FindDriveFileAsync(string token, CancellationToken ct)
    {
        string q = Uri.EscapeDataString($"name='{BackupFileName}' and trashed=false");
        var list = await GetJsonAsync($"https://www.googleapis.com/drive/v3/files?spaces=appDataFolder&q={q}&fields=files(id,modifiedTime)&orderBy=modifiedTime desc", token, ct);
        return (list["files"] as JsonArray)?.FirstOrDefault()?["id"]?.ToString();
    }

    // ═════════════════════════════════════════════════════════════════════════
    //  Sign out / storage
    // ═════════════════════════════════════════════════════════════════════════

    public async Task SignOutAsync()
    {
        var a = Account;
        SetAccount(null);
        if (a?.Provider == "google")
        {
            // Revoke the token at Google as well (best effort). GitHub tokens are revoked by the user on github.com.
            try
            {
                using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = a.RefreshToken ?? a.AccessToken });
                using var _ = await _http.PostAsync("https://oauth2.googleapis.com/revoke", content);
            }
            catch (Exception ex) { Log.Info("Google token revoke failed: " + ex.Message); }
        }
        Log.Info("Signed out");
    }

    private void SetAccount(AccountData? account)
    {
        Account = account;
        if (account is null)
        {
            try { File.Delete(AccountFile); } catch { /* ignore */ }
        }
        else SaveAccount(account);
        Changed?.Invoke();
    }

    private static void SaveAccount(AccountData a)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataFolder);
            var plain = JsonSerializer.SerializeToUtf8Bytes(a);
            File.WriteAllBytes(AccountFile, Dpapi.Protect(plain));
        }
        catch (Exception ex) { Log.Error("Account could not be saved", ex); }
    }

    private static AccountData? LoadAccount()
    {
        try
        {
            if (!File.Exists(AccountFile)) return null;
            var plain = Dpapi.Unprotect(File.ReadAllBytes(AccountFile));
            return JsonSerializer.Deserialize<AccountData>(plain);
        }
        catch (Exception ex)
        {
            // Another Windows user's file or a damaged file: start signed out
            Log.Warn("Account file could not be read: " + ex.Message);
            return null;
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    //  HTTP helpers
    // ═════════════════════════════════════════════════════════════════════════

    private async Task<JsonObject> PostFormAsync(string url, Dictionary<string, string> form, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(form) };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var res = await SendAsync(req, ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        try { return JsonNode.Parse(text) as JsonObject ?? new JsonObject(); }
        catch (JsonException) { throw new AccountException("acc_err_generic", $"{(int)res.StatusCode}: {Trim(text)}"); }
    }

    private async Task<JsonObject> GetJsonAsync(string url, string token, CancellationToken ct, bool github = false)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        Authorize(req, token, github);
        using var res = await SendAsync(req, ct);
        await EnsureOk(res, ct);
        return JsonNode.Parse(await res.Content.ReadAsStringAsync(ct)) as JsonObject ?? new JsonObject();
    }

    private async Task<JsonArray> GetJsonArrayAsync(string url, string token, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        Authorize(req, token, github: true);
        using var res = await SendAsync(req, ct);
        await EnsureOk(res, ct);
        return JsonNode.Parse(await res.Content.ReadAsStringAsync(ct)) as JsonArray ?? new JsonArray();
    }

    private async Task<JsonObject> SendJsonAsync(HttpMethod method, string url, string token, JsonObject body, CancellationToken ct, bool github)
    {
        using var req = new HttpRequestMessage(method, url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        Authorize(req, token, github);
        using var res = await SendAsync(req, ct);
        await EnsureOk(res, ct);
        return JsonNode.Parse(await res.Content.ReadAsStringAsync(ct)) as JsonObject ?? new JsonObject();
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        try { return await _http.SendAsync(req, ct); }
        catch (HttpRequestException ex) { throw new AccountException("acc_err_network", ex.Message); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new AccountException("acc_err_network", "timeout"); }
    }

    private static void Authorize(HttpRequestMessage req, string token, bool github)
    {
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (github)
        {
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            req.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        }
    }

    private async Task EnsureOk(HttpResponseMessage res, CancellationToken ct)
    {
        if (res.IsSuccessStatusCode) return;
        string text = await res.Content.ReadAsStringAsync(ct);
        if (res.StatusCode == HttpStatusCode.Unauthorized) throw new AccountException("acc_err_session", $"401: {Trim(text)}");
        if (res.StatusCode == HttpStatusCode.Forbidden && Account?.Provider == "google" && text.Contains("accessNotConfigured"))
            throw new AccountException("acc_err_drive_api", Trim(text));
        throw new AccountException("acc_err_generic", $"{(int)res.StatusCode}: {Trim(text)}");
    }

    private static string Need(JsonObject o, string key)
        => o[key]?.ToString() is { Length: > 0 } v ? v
           : throw new AccountException(o["error"]?.ToString() == "invalid_client" ? "acc_err_not_configured" : "acc_err_generic",
                o["error_description"]?.ToString() ?? o["error"]?.ToString() ?? key + " missing");

    private static string Trim(string s) => s.Length > 300 ? s[..300] : s;

    private static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>Windows DPAPI (CurrentUser scope): only this Windows user on this computer can decrypt the account file.</summary>
internal static class Dpapi
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("PCUS account v1");

    public static byte[] Protect(byte[] data) => Run(data, protect: true);
    public static byte[] Unprotect(byte[] data) => Run(data, protect: false);

    private static byte[] Run(byte[] data, bool protect)
    {
        var input = new DataBlob();
        var entropy = new DataBlob();
        var output = new DataBlob();
        var hData = GCHandle.Alloc(data, GCHandleType.Pinned);
        var hEntropy = GCHandle.Alloc(Entropy, GCHandleType.Pinned);
        try
        {
            input.Size = data.Length; input.Data = hData.AddrOfPinnedObject();
            entropy.Size = Entropy.Length; entropy.Data = hEntropy.AddrOfPinnedObject();
            bool ok = protect
                ? CryptProtectData(ref input, null, ref entropy, IntPtr.Zero, IntPtr.Zero, 0x1 /* UI_FORBIDDEN */, ref output)
                : CryptUnprotectData(ref input, IntPtr.Zero, ref entropy, IntPtr.Zero, IntPtr.Zero, 0x1, ref output);
            if (!ok) throw new CryptographicException(Marshal.GetLastWin32Error());
            var result = new byte[output.Size];
            Marshal.Copy(output.Data, result, 0, output.Size);
            return result;
        }
        finally
        {
            hData.Free();
            hEntropy.Free();
            if (output.Data != IntPtr.Zero) LocalFree(output.Data);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref DataBlob input, string? description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, ref DataBlob output);

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref DataBlob input, IntPtr description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, ref DataBlob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr mem);
}
