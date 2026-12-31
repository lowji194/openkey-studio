using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using OpenKeyStudio.Models;

namespace OpenKeyStudio.Services;

public sealed class DeviceCodeInfo
{
    public string DeviceCode { get; set; } = "";
    public string UserCode { get; set; } = "";
    public string VerificationUri { get; set; } = "https://github.com/login/device";
    public int ExpiresIn { get; set; } = 900;
    public int Interval { get; set; } = 5;
}

public sealed class RemoteGistSummary
{
    public string GistId { get; set; } = "";
    public string HtmlUrl { get; set; } = "";
    public DateTime UpdatedAtUtc { get; set; }
}

public sealed class SyncOperationResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = "";
    public RemoteGistSummary? RemoteGist { get; set; }
}

public sealed class GitHubSyncService : IDisposable
{
    public const string ClientId = "Ov23linmjnBWUuzdj9J1";
    private const string SyncFileName = "openkey-studio-sync.json";
    private const string MacroTextFileName = "macros.txt";
    private const string GistDescription = "OpenKey Studio Cloud Sync (Cài đặt, Ngoại lệ ứng dụng & Gõ tắt)";
    private static readonly string AuthFilePath = Path.Combine(AppConfig.AppDataDir, "github-auth.dat");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private sealed class StoredAuth
    {
        public string AccessToken { get; set; } = "";
        public string Username { get; set; } = "";
    }

    private sealed class SyncPayload
    {
        public int SchemaVersion { get; set; } = 1;
        public DateTime UpdatedAtUtc { get; set; }
        public string MachineName { get; set; } = "";
        public SyncedSettings Config { get; set; } = new();
        public List<MacroItem> Macros { get; set; } = new();
    }

    private sealed class SyncedSettings
    {
        public int InputType { get; set; }
        public int CodeTable { get; set; }
        public int SwitchHotkey { get; set; }
        public bool BeepOnSwitch { get; set; }

        public bool CheckSpelling { get; set; }
        public bool RestoreIfWrongSpelling { get; set; }
        public bool UseModernOrthography { get; set; }
        public bool FreeMark { get; set; }
        public bool QuickTelex { get; set; }
        public bool AllowConsonantZFWJ { get; set; }
        public bool QuickStartConsonant { get; set; }
        public bool QuickEndConsonant { get; set; }
        public bool FixRecommendBrowser { get; set; }
        public bool RunWithWindows { get; set; }
        public bool RunAsAdmin { get; set; }

        public bool UseSpecialAppRules { get; set; }
        public List<SpecialAppRule> SpecialRules { get; set; } = new();

        public bool UseMacro { get; set; }
        public bool UseMacroInEnglishMode { get; set; }
        public bool AutoCapsMacro { get; set; }

        public bool AutoCapitalizeSentence { get; set; }
        public bool DoubleSpaceToPeriod { get; set; }
        public bool AutoFixSpelling { get; set; }

        public bool LdBridgeEnabled { get; set; }
        public bool LdAutoDetect { get; set; }
        public bool LdInstantClipboardPaste { get; set; }
        public bool LdForceSocketMode { get; set; }
        public string LdAdbPath { get; set; } = "";
        public string LdSerial { get; set; } = "";
        public int LdPort { get; set; } = 28991;
    }

    private readonly App _app;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _syncLock = new(1, 1);
    private CancellationTokenSource? _debounceCts;
    private StoredAuth? _auth;
    private string _lastUploadedHash = "";
    private bool _disposed;

    public bool IsSignedIn => !string.IsNullOrEmpty(_auth?.AccessToken);
    public string Username => !string.IsNullOrEmpty(_auth?.Username) ? _auth!.Username : _app.Config.CloudGitHubUser;
    public bool IsBusy { get; private set; }
    public string StatusMessage { get; private set; } = "Chưa kết nối tài khoản GitHub.";

    public event Action? StateChanged;
    public event Action? ConfigRestored;

    public GitHubSyncService(App app)
    {
        _app = app;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("OpenKeyStudio/1.0");
        LoadStoredAuth();

        if (IsSignedIn)
        {
            _lastUploadedHash = ComputeCurrentPayloadHash();
            StatusMessage = _app.Config.CloudLastSyncUtc.HasValue
                ? $"Đã đồng bộ lần cuối lúc {_app.Config.CloudLastSyncUtc.Value.ToLocalTime():HH:mm:ss dd/MM/yyyy}"
                : $"Đã kết nối @{Username}. Sẵn sàng đồng bộ.";
        }
    }

    public void ScheduleAutoUpload()
    {
        if (_disposed || !IsSignedIn || !_app.Config.CloudAutoSyncEnabled) return;

        var oldCts = Interlocked.Exchange(ref _debounceCts, new CancellationTokenSource());
        try { oldCts?.Cancel(); oldCts?.Dispose(); } catch { }

        var token = _debounceCts!.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(2500, token);
                if (token.IsCancellationRequested || _disposed) return;
                await UploadAsync(force: false);
            }
            catch (OperationCanceledException) { }
            catch { }
        }, token);
    }

    public async Task AutoSyncOnStartupAsync()
    {
        if (_disposed || !IsSignedIn || !_app.Config.CloudAutoSyncEnabled) return;
        try
        {
            await Task.Delay(1800);
            if (_disposed || !IsSignedIn) return;

            var remote = await FindRemoteSyncGistAsync();
            if (remote != null)
            {
                DateTime knownRemote = _app.Config.CloudRemoteUpdatedAtUtc ?? DateTime.MinValue;
                if (remote.UpdatedAtUtc > knownRemote.AddSeconds(2) &&
                    remote.UpdatedAtUtc > _app.Config.LocalModifiedUtc.AddSeconds(2))
                {
                    await DownloadAndApplyAsync(remote.GistId);
                    return;
                }
            }

            if (_app.Config.LocalModifiedUtc > (_app.Config.CloudLastSyncUtc ?? DateTime.MinValue).AddSeconds(2) || remote == null)
            {
                await UploadAsync(force: remote == null);
            }
        }
        catch { }
    }

    public async Task<DeviceCodeInfo?> StartDeviceFlowAsync(CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://github.com/login/device/code");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Content = new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("client_id", ClientId),
            new KeyValuePair<string, string>("scope", "gist")
        });

        using var resp = await _http.SendAsync(req, ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            SetStatus("Không khởi tạo được phiên đăng nhập GitHub.");
            return null;
        }

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        if (!root.TryGetProperty("device_code", out var dcProp) ||
            !root.TryGetProperty("user_code", out var ucProp))
        {
            SetStatus("Phản hồi xác thực GitHub không hợp lệ.");
            return null;
        }

        return new DeviceCodeInfo
        {
            DeviceCode = dcProp.GetString() ?? "",
            UserCode = ucProp.GetString() ?? "",
            VerificationUri = root.TryGetProperty("verification_uri", out var vu) ? (vu.GetString() ?? "https://github.com/login/device") : "https://github.com/login/device",
            ExpiresIn = root.TryGetProperty("expires_in", out var exp) ? exp.GetInt32() : 900,
            Interval = root.TryGetProperty("interval", out var iv) ? Math.Max(5, iv.GetInt32()) : 5
        };
    }

    public async Task<SyncOperationResult> PollDeviceFlowAsync(DeviceCodeInfo info, CancellationToken ct)
    {
        int intervalSec = Math.Max(5, info.Interval);
        var deadline = DateTime.UtcNow.AddSeconds(Math.Max(60, info.ExpiresIn));

        while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(intervalSec), ct);

            using var req = new HttpRequestMessage(HttpMethod.Post, "https://github.com/login/oauth/access_token");
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            req.Content = new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("client_id", ClientId),
                new KeyValuePair<string, string>("device_code", info.DeviceCode),
                new KeyValuePair<string, string>("grant_type", "urn:ietf:params:oauth:grant-type:device_code")
            });

            using var resp = await _http.SendAsync(req, ct);
            string body = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            if (root.TryGetProperty("access_token", out var tokProp))
            {
                string token = tokProp.GetString() ?? "";
                if (!string.IsNullOrEmpty(token))
                {
                    string login = await FetchGitHubUsernameAsync(token, ct);
                    _auth = new StoredAuth { AccessToken = token, Username = login };
                    SaveStoredAuth(_auth);
                    _app.Config.CloudGitHubUser = login;
                    _app.Config.Save(markLocalChange: false);

                    var existingGist = await FindRemoteSyncGistAsync();
                    SetStatus($"Đã đăng nhập GitHub @{login}.");
                    return new SyncOperationResult
                    {
                        Success = true,
                        Message = $"Đã kết nối thành công với @{login}.",
                        RemoteGist = existingGist
                    };
                }
            }

            if (root.TryGetProperty("error", out var errProp))
            {
                string err = errProp.GetString() ?? "";
                if (err == "authorization_pending") continue;
                if (err == "slow_down")
                {
                    intervalSec += 5;
                    continue;
                }
                if (err == "expired_token")
                {
                    SetStatus("Mã xác thực đã hết hạn. Vui lòng thử lại.");
                    return new SyncOperationResult { Success = false, Message = "Mã xác thực đã hết hạn." };
                }
                if (err == "access_denied")
                {
                    SetStatus("Bạn đã từ chối cấp quyền trên GitHub.");
                    return new SyncOperationResult { Success = false, Message = "Đã hủy xác thực trên GitHub." };
                }
            }
        }

        return new SyncOperationResult { Success = false, Message = "Đã hủy hoặc hết thời gian chờ." };
    }

    public void SignOut()
    {
        var oldCts = Interlocked.Exchange(ref _debounceCts, null);
        try { oldCts?.Cancel(); oldCts?.Dispose(); } catch { }

        _auth = null;
        _lastUploadedHash = "";
        try
        {
            if (File.Exists(AuthFilePath)) File.Delete(AuthFilePath);
        }
        catch { }

        _app.Config.CloudGitHubUser = "";
        _app.Config.CloudGistId = "";
        _app.Config.CloudLastSyncUtc = null;
        _app.Config.CloudRemoteUpdatedAtUtc = null;
        _app.Config.Save(markLocalChange: false);

        SetStatus("Đã đăng xuất khỏi GitHub.");
    }

    public async Task<RemoteGistSummary?> FindRemoteSyncGistAsync()
    {
        if (!IsSignedIn) return null;

        if (!string.IsNullOrWhiteSpace(_app.Config.CloudGistId))
        {
            using var req = CreateAuthedRequest(HttpMethod.Get, $"https://api.github.com/gists/{_app.Config.CloudGistId}");
            using var resp = await _http.SendAsync(req);
            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                if (TryExtractSummary(doc.RootElement, out var found)) return found;
            }
        }

        for (int page = 1; page <= 3; page++)
        {
            using var req = CreateAuthedRequest(HttpMethod.Get, $"https://api.github.com/gists?per_page=100&page={page}");
            using var resp = await _http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) break;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0) break;

            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.TryGetProperty("files", out var files) && files.TryGetProperty(SyncFileName, out _))
                {
                    if (TryExtractSummary(item, out var summary))
                    {
                        _app.Config.CloudGistId = summary.GistId;
                        _app.Config.Save(markLocalChange: false);
                        return summary;
                    }
                }
            }
        }

        return null;
    }

    public async Task<SyncOperationResult> UploadAsync(bool force = true)
    {
        if (!IsSignedIn)
        {
            return new SyncOperationResult { Success = false, Message = "Bạn chưa đăng nhập GitHub." };
        }

        if (!await _syncLock.WaitAsync(TimeSpan.FromSeconds(30)))
        {
            return new SyncOperationResult { Success = false, Message = "Đang có tác vụ đồng bộ khác chạy. Vui lòng thử lại sau." };
        }
        try
        {
            string currentHash = ComputeCurrentPayloadHash();
            if (!force && currentHash == _lastUploadedHash && !string.IsNullOrEmpty(_app.Config.CloudGistId))
            {
                return new SyncOperationResult { Success = true, Message = "Dữ liệu không thay đổi." };
            }

            SetBusy(true, "Đang đồng bộ cài đặt, ngoại lệ và gõ tắt lên GitHub...");

            var payload = BuildPayload();
            string payloadJson = JsonSerializer.Serialize(payload, JsonOpts);
            string macroText = BuildMacroText(payload.Macros);

            var bodyObj = new
            {
                description = GistDescription,
                @public = false,
                files = new Dictionary<string, object>
                {
                    [SyncFileName] = new { content = payloadJson },
                    [MacroTextFileName] = new { content = macroText }
                }
            };
            string requestJson = JsonSerializer.Serialize(bodyObj);

            string gistId = _app.Config.CloudGistId;
            if (string.IsNullOrWhiteSpace(gistId))
            {
                var found = await FindRemoteSyncGistAsync();
                gistId = found?.GistId ?? "";
            }

            HttpResponseMessage resp;
            if (!string.IsNullOrWhiteSpace(gistId))
            {
                using var patchReq = CreateAuthedRequest(new HttpMethod("PATCH"), $"https://api.github.com/gists/{gistId}");
                patchReq.Content = new StringContent(requestJson, Encoding.UTF8, "application/json");
                resp = await _http.SendAsync(patchReq);

                if (resp.StatusCode == HttpStatusCode.NotFound)
                {
                    resp.Dispose();
                    gistId = "";
                    using var postReq = CreateAuthedRequest(HttpMethod.Post, "https://api.github.com/gists");
                    postReq.Content = new StringContent(requestJson, Encoding.UTF8, "application/json");
                    resp = await _http.SendAsync(postReq);
                }
            }
            else
            {
                using var postReq = CreateAuthedRequest(HttpMethod.Post, "https://api.github.com/gists");
                postReq.Content = new StringContent(requestJson, Encoding.UTF8, "application/json");
                resp = await _http.SendAsync(postReq);
            }

            using (resp)
            {
                if (resp.StatusCode == HttpStatusCode.Unauthorized)
                {
                    SetStatus("Phiên GitHub hết hạn hoặc bị thu hồi. Vui lòng đăng nhập lại.");
                    return new SyncOperationResult { Success = false, Message = StatusMessage };
                }
                if (!resp.IsSuccessStatusCode)
                {
                    SetStatus($"Đồng bộ thất bại (mã HTTP {(int)resp.StatusCode}).");
                    return new SyncOperationResult { Success = false, Message = StatusMessage };
                }

                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                TryExtractSummary(doc.RootElement, out var summary);

                _app.Config.CloudGistId = summary?.GistId ?? gistId;
                _app.Config.CloudLastSyncUtc = DateTime.UtcNow;
                _app.Config.CloudRemoteUpdatedAtUtc = summary?.UpdatedAtUtc ?? DateTime.UtcNow;
                _app.Config.Save(markLocalChange: false);
                _lastUploadedHash = currentHash;

                SetStatus($"Đã đồng bộ lên GitHub lúc {DateTime.Now:HH:mm:ss}.");
                return new SyncOperationResult
                {
                    Success = true,
                    Message = $"Đã lưu {payload.Config.SpecialRules.Count} ngoại lệ và {payload.Macros.Count} từ gõ tắt lên GitHub.",
                    RemoteGist = summary
                };
            }
        }
        catch (Exception)
        {
            SetStatus("Không kết nối được GitHub (kiểm tra mạng).");
            return new SyncOperationResult { Success = false, Message = StatusMessage };
        }
        finally
        {
            SetBusy(false);
            try { _syncLock.Release(); } catch (ObjectDisposedException) { }
        }
    }

    public async Task<SyncOperationResult> DownloadAndApplyAsync(string? explicitGistId = null)
    {
        if (!IsSignedIn)
        {
            return new SyncOperationResult { Success = false, Message = "Bạn chưa đăng nhập GitHub." };
        }

        if (!await _syncLock.WaitAsync(TimeSpan.FromSeconds(30)))
        {
            return new SyncOperationResult { Success = false, Message = "Đang có tác vụ đồng bộ khác chạy. Vui lòng thử lại sau." };
        }
        try
        {
            SetBusy(true, "Đang tải cấu hình từ GitHub...");

            string gistId = !string.IsNullOrWhiteSpace(explicitGistId) ? explicitGistId : _app.Config.CloudGistId;
            if (string.IsNullOrWhiteSpace(gistId))
            {
                var found = await FindRemoteSyncGistAsync();
                gistId = found?.GistId ?? "";
            }
            if (string.IsNullOrWhiteSpace(gistId))
            {
                SetStatus("Chưa có bản đồng bộ nào trên tài khoản GitHub này.");
                return new SyncOperationResult { Success = false, Message = StatusMessage };
            }

            using var req = CreateAuthedRequest(HttpMethod.Get, $"https://api.github.com/gists/{gistId}");
            using var resp = await _http.SendAsync(req);
            if (!resp.IsSuccessStatusCode)
            {
                SetStatus($"Không tải được dữ liệu đồng bộ (mã HTTP {(int)resp.StatusCode}).");
                return new SyncOperationResult { Success = false, Message = StatusMessage };
            }

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            TryExtractSummary(root, out var summary);

            if (!root.TryGetProperty("files", out var files) || !files.TryGetProperty(SyncFileName, out var syncFile))
            {
                SetStatus("Gist không chứa tệp cấu hình OpenKey Studio.");
                return new SyncOperationResult { Success = false, Message = StatusMessage };
            }

            string jsonText = "";
            bool truncated = syncFile.TryGetProperty("truncated", out var tr) && tr.GetBoolean();
            if (!truncated && syncFile.TryGetProperty("content", out var contentProp))
            {
                jsonText = contentProp.GetString() ?? "";
            }
            else if (syncFile.TryGetProperty("raw_url", out var rawProp))
            {
                string rawUrl = rawProp.GetString() ?? "";
                if (!string.IsNullOrEmpty(rawUrl))
                {
                    using var rawReq = CreateAuthedRequest(HttpMethod.Get, rawUrl);
                    using var rawResp = await _http.SendAsync(rawReq);
                    jsonText = await rawResp.Content.ReadAsStringAsync();
                }
            }

            var payload = JsonSerializer.Deserialize<SyncPayload>(jsonText, JsonOpts);
            if (payload == null)
            {
                SetStatus("Dữ liệu đồng bộ bị lỗi định dạng.");
                return new SyncOperationResult { Success = false, Message = StatusMessage };
            }

            await _app.Dispatcher.InvokeAsync(() =>
            {
                ApplyPayloadToLocal(payload, summary);
            });

            _lastUploadedHash = ComputeCurrentPayloadHash();
            SetStatus($"Đã khôi phục cấu hình từ GitHub lúc {DateTime.Now:HH:mm:ss}.");
            return new SyncOperationResult
            {
                Success = true,
                Message = $"Đã tải {payload.Config.SpecialRules.Count} ngoại lệ và {payload.Macros.Count} từ gõ tắt từ GitHub.",
                RemoteGist = summary
            };
        }
        catch (Exception)
        {
            SetStatus("Lỗi khi tải cấu hình từ GitHub.");
            return new SyncOperationResult { Success = false, Message = StatusMessage };
        }
        finally
        {
            SetBusy(false);
            try { _syncLock.Release(); } catch (ObjectDisposedException) { }
        }
    }

    private void ApplyPayloadToLocal(SyncPayload payload, RemoteGistSummary? summary)
    {
        var src = payload.Config;
        var dst = _app.Config;

        dst.InputType = src.InputType;
        dst.CodeTable = src.CodeTable;
        dst.SwitchHotkey = src.SwitchHotkey;
        dst.BeepOnSwitch = src.BeepOnSwitch;

        dst.CheckSpelling = src.CheckSpelling;
        dst.RestoreIfWrongSpelling = src.RestoreIfWrongSpelling;
        dst.UseModernOrthography = src.UseModernOrthography;
        dst.FreeMark = src.FreeMark;
        dst.QuickTelex = src.QuickTelex;
        dst.AllowConsonantZFWJ = src.AllowConsonantZFWJ;
        dst.QuickStartConsonant = src.QuickStartConsonant;
        dst.QuickEndConsonant = src.QuickEndConsonant;
        dst.FixRecommendBrowser = src.FixRecommendBrowser;

        bool startupChanged = dst.RunWithWindows != src.RunWithWindows || dst.RunAsAdmin != src.RunAsAdmin;
        dst.RunWithWindows = src.RunWithWindows;
        dst.RunAsAdmin = src.RunAsAdmin;
        if (startupChanged)
        {
            _app.ApplyRunWithWindows(dst.RunWithWindows, dst.RunAsAdmin);
        }

        dst.UseSpecialAppRules = src.UseSpecialAppRules;
        dst.SpecialRules = (src.SpecialRules ?? new List<SpecialAppRule>())
            .Select(r => new SpecialAppRule
            {
                ProcessExe = r.ProcessExe,
                ExePath = r.ExePath,
                Mode = r.Mode
            })
            .ToList();

        dst.UseMacro = src.UseMacro;
        dst.UseMacroInEnglishMode = src.UseMacroInEnglishMode;
        dst.AutoCapsMacro = src.AutoCapsMacro;

        dst.AutoCapitalizeSentence = src.AutoCapitalizeSentence;
        dst.DoubleSpaceToPeriod = src.DoubleSpaceToPeriod;
        dst.AutoFixSpelling = src.AutoFixSpelling;

        dst.LdBridgeEnabled = src.LdBridgeEnabled;
        dst.LdAutoDetect = src.LdAutoDetect;
        dst.LdInstantClipboardPaste = src.LdInstantClipboardPaste;
        dst.LdForceSocketMode = src.LdForceSocketMode;
        dst.LdPort = src.LdPort > 0 && src.LdPort < 65536 ? src.LdPort : 28991;

        // Preserve valid local ADB executable on another PC when AutoDetect is on
        if (!string.IsNullOrWhiteSpace(src.LdAdbPath) && (File.Exists(src.LdAdbPath) || !File.Exists(dst.LdAdbPath)))
        {
            dst.LdAdbPath = src.LdAdbPath;
        }
        if (!string.IsNullOrWhiteSpace(src.LdSerial) && (!dst.LdAutoDetect || string.IsNullOrWhiteSpace(dst.LdSerial)))
        {
            dst.LdSerial = src.LdSerial;
        }

        if (summary != null)
        {
            dst.CloudGistId = summary.GistId;
            dst.CloudRemoteUpdatedAtUtc = summary.UpdatedAtUtc;
        }
        dst.CloudLastSyncUtc = DateTime.UtcNow;
        dst.LocalModifiedUtc = DateTime.UtcNow;
        dst.Save(markLocalChange: false);

        // Apply Macros to memory, disk and native C++ engine
        _app.Macros.Clear();
        lock (NativeEngine.SyncLock)
        {
            NativeEngine.ok_macro_clear();
            foreach (var m in payload.Macros ?? new List<MacroItem>())
            {
                if (string.IsNullOrWhiteSpace(m.Key) || string.IsNullOrEmpty(m.Value)) continue;
                if (NativeEngine.ok_macro_add(m.Key, m.Value) != 0)
                {
                    _app.Macros.Add(new MacroItem { Key = m.Key, Value = m.Value });
                }
            }
            Directory.CreateDirectory(AppConfig.AppDataDir);
            NativeEngine.ok_macro_save_file(AppConfig.MacroPath);
        }

        _app.HookService.SyncEngineConfig();
        _app.HookService.ReevaluateForegroundRules();
        _app.LdConn.UpdateTarget(dst.LdAdbPath, dst.LdSerial, dst.LdPort, dst.LdBridgeEnabled, dst.LdAutoDetect);
        _app.UpdateTrayUi();
        ConfigRestored?.Invoke();
    }

    private SyncPayload BuildPayload()
    {
        var c = _app.Config;
        return new SyncPayload
        {
            SchemaVersion = 1,
            UpdatedAtUtc = DateTime.UtcNow,
            MachineName = Environment.MachineName,
            Config = new SyncedSettings
            {
                InputType = c.InputType,
                CodeTable = c.CodeTable,
                SwitchHotkey = c.SwitchHotkey,
                BeepOnSwitch = c.BeepOnSwitch,
                CheckSpelling = c.CheckSpelling,
                RestoreIfWrongSpelling = c.RestoreIfWrongSpelling,
                UseModernOrthography = c.UseModernOrthography,
                FreeMark = c.FreeMark,
                QuickTelex = c.QuickTelex,
                AllowConsonantZFWJ = c.AllowConsonantZFWJ,
                QuickStartConsonant = c.QuickStartConsonant,
                QuickEndConsonant = c.QuickEndConsonant,
                FixRecommendBrowser = c.FixRecommendBrowser,
                RunWithWindows = c.RunWithWindows,
                RunAsAdmin = c.RunAsAdmin,
                UseSpecialAppRules = c.UseSpecialAppRules,
                SpecialRules = c.SpecialRules.Select(r => new SpecialAppRule
                {
                    ProcessExe = r.ProcessExe,
                    ExePath = r.ExePath,
                    Mode = r.Mode
                }).ToList(),
                UseMacro = c.UseMacro,
                UseMacroInEnglishMode = c.UseMacroInEnglishMode,
                AutoCapsMacro = c.AutoCapsMacro,
                AutoCapitalizeSentence = c.AutoCapitalizeSentence,
                DoubleSpaceToPeriod = c.DoubleSpaceToPeriod,
                AutoFixSpelling = c.AutoFixSpelling,
                LdBridgeEnabled = c.LdBridgeEnabled,
                LdAutoDetect = c.LdAutoDetect,
                LdInstantClipboardPaste = c.LdInstantClipboardPaste,
                LdForceSocketMode = c.LdForceSocketMode,
                LdAdbPath = c.LdAdbPath,
                LdSerial = c.LdSerial,
                LdPort = c.LdPort
            },
            Macros = _app.Macros.Select(m => new MacroItem { Key = m.Key, Value = m.Value }).ToList()
        };
    }

    private string ComputeCurrentPayloadHash()
    {
        var p = BuildPayload();
        // Hash stable settings + rules + macros only (exclude timestamps and machine name)
        string stableJson = JsonSerializer.Serialize(new { p.SchemaVersion, p.Config, p.Macros });
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(stableJson));
        return Convert.ToHexString(bytes);
    }

    private static string BuildMacroText(IEnumerable<MacroItem> macros)
    {
        var sb = new StringBuilder();
        sb.AppendLine("; OpenKey Studio Macros");
        foreach (var m in macros)
        {
            sb.Append(m.Key).Append(':').AppendLine(m.Value);
        }
        return sb.ToString();
    }

    private async Task<string> FetchGitHubUsernameAsync(string token, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/user");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        using var resp = await _http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) return "GitHubUser";

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        return doc.RootElement.TryGetProperty("login", out var loginProp)
            ? (loginProp.GetString() ?? "GitHubUser")
            : "GitHubUser";
    }

    private HttpRequestMessage CreateAuthedRequest(HttpMethod method, string url)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _auth?.AccessToken ?? "");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return req;
    }

    private static bool TryExtractSummary(JsonElement el, out RemoteGistSummary summary)
    {
        summary = new RemoteGistSummary();
        if (!el.TryGetProperty("id", out var idProp)) return false;
        summary.GistId = idProp.GetString() ?? "";
        summary.HtmlUrl = el.TryGetProperty("html_url", out var urlProp) ? (urlProp.GetString() ?? "") : "";
        if (el.TryGetProperty("updated_at", out var updProp) &&
            DateTime.TryParse(updProp.GetString(), null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var dt))
        {
            summary.UpdatedAtUtc = dt;
        }
        return !string.IsNullOrEmpty(summary.GistId);
    }

    private void SetStatus(string msg)
    {
        StatusMessage = msg;
        StateChanged?.Invoke();
    }

    private void SetBusy(bool busy, string? msg = null)
    {
        IsBusy = busy;
        if (msg != null) StatusMessage = msg;
        StateChanged?.Invoke();
    }

    private void LoadStoredAuth()
    {
        try
        {
            if (!File.Exists(AuthFilePath)) return;
            byte[] encrypted = File.ReadAllBytes(AuthFilePath);
            byte[] plain = DpapiUnprotect(encrypted);
            var auth = JsonSerializer.Deserialize<StoredAuth>(Encoding.UTF8.GetString(plain));
            if (auth != null && !string.IsNullOrWhiteSpace(auth.AccessToken))
            {
                _auth = auth;
            }
        }
        catch { }
    }

    private static void SaveStoredAuth(StoredAuth auth)
    {
        try
        {
            Directory.CreateDirectory(AppConfig.AppDataDir);
            byte[] plain = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(auth));
            byte[] encrypted = DpapiProtect(plain);
            File.WriteAllBytes(AuthFilePath, encrypted);
        }
        catch { }
    }

    #region Windows DPAPI (crypt32.dll)

    private const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DATA_BLOB
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        ref DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn,
        IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        ref DATA_BLOB pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private static byte[] DpapiProtect(byte[] data)
    {
        var inBlob = new DATA_BLOB();
        var outBlob = new DATA_BLOB();
        try
        {
            inBlob.cbData = data.Length;
            inBlob.pbData = Marshal.AllocHGlobal(data.Length);
            Marshal.Copy(data, 0, inBlob.pbData, data.Length);
            if (!CryptProtectData(ref inBlob, "OpenKeyStudioGitHubAuth", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, ref outBlob))
                return Array.Empty<byte>();
            byte[] result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            if (inBlob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(inBlob.pbData);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }

    private static byte[] DpapiUnprotect(byte[] encrypted)
    {
        var inBlob = new DATA_BLOB();
        var outBlob = new DATA_BLOB();
        try
        {
            inBlob.cbData = encrypted.Length;
            inBlob.pbData = Marshal.AllocHGlobal(encrypted.Length);
            Marshal.Copy(encrypted, 0, inBlob.pbData, encrypted.Length);
            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, ref outBlob))
                return Array.Empty<byte>();
            byte[] result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            if (inBlob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(inBlob.pbData);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }

    #endregion

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var old = Interlocked.Exchange(ref _debounceCts, null);
        try { old?.Cancel(); old?.Dispose(); } catch { }
        _syncLock.Dispose();
        _http.Dispose();
    }
}
