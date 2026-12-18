using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace VoiceBar;

public enum ConnectionState { NotConfigured, DiscordNotRunning, NeedsAuthorization, Authorizing, Connected, Error }

/// <summary>What Discord told us. Video/Stream are null when Discord did not send that field.</summary>
public sealed record DiscordStatus(
    ConnectionState State,
    bool Muted = false,
    bool InVoiceChannel = false,
    bool? Video = null,
    bool? Stream = null,
    string? Detail = null,
    bool Deafened = false,
    bool MissingPermissions = false);

public sealed record Credentials(string ClientId, string? ClientSecret, string? AccessToken, string? RefreshToken, DateTime ExpiresUtc);

public sealed record TokenSet(string AccessToken, string? RefreshToken, DateTime ExpiresUtc);

/// <summary>
/// Talks to the Discord desktop app through its local IPC pipe (\\.\pipe\discord-ipc-N).
/// Read-only: it only reads voice settings and voice state; it never changes anything in Discord.
/// The only network call is the OAuth2 token exchange with https://discord.com.
/// </summary>
public sealed class DiscordClient : IDisposable
{
    private static readonly string[] Scopes = ["rpc", "rpc.voice.read", "rpc.video.read", "rpc.screenshare.read"];
    private const string TokenUrl = "https://discord.com/api/v10/oauth2/token";
    private const string RedirectUri = "http://localhost";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private Credentials _credentials = new("", null, null, null, default);

    public event Action<DiscordStatus>? StatusChanged;
    public event Action<TokenSet>? TokensChanged;

    public DiscordStatus Status { get; private set; } = new(ConnectionState.NotConfigured);

    /// <summary>(Re)starts the connection. With authorize=true Discord shows its "Authorize" window if needed.</summary>
    public void Start(Credentials credentials, bool authorize = false)
    {
        CancellationToken token;
        lock (_gate)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            _credentials = credentials;
            token = _cts.Token;
        }
        _ = Task.Run(() => RunAsync(credentials, authorize, token));
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void Publish(DiscordStatus status, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return; // an old connection must not overwrite the new one
        Status = status;
        StatusChanged?.Invoke(status);
    }

    private async Task RunAsync(Credentials creds, bool authorize, CancellationToken ct)
    {
        int errorDelay = 5000;
        while (!ct.IsCancellationRequested)
        {
            if (string.IsNullOrEmpty(creds.ClientId))
            {
                Publish(new DiscordStatus(ConnectionState.NotConfigured), ct);
                return; // settings change will call Start again
            }

            try
            {
                await SessionAsync(creds, authorize, ct).ConfigureAwait(false);
                errorDelay = 5000;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (NeedsAuthorizationException)
            {
                Publish(new DiscordStatus(ConnectionState.NeedsAuthorization), ct);
                return; // waits for the user to press "Connect" in settings
            }
            catch (DiscordNotRunningException)
            {
                Publish(new DiscordStatus(ConnectionState.DiscordNotRunning), ct);
                errorDelay = 5000;
            }
            catch (Exception ex)
            {
                Log.Error("Discord connection", ex);
                Publish(new DiscordStatus(ConnectionState.Error, Detail: ex.Message), ct);
                authorize = false; // never loop on the authorization window
                errorDelay = Math.Min(errorDelay * 2, 60000);
            }

            // Tokens may have been refreshed during the session.
            lock (_gate) creds = _credentials;
            try { await Task.Delay(errorDelay, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    // ---------------- one connection ----------------

    private async Task SessionAsync(Credentials creds, bool authorize, CancellationToken ct)
    {
        await using var pipe = await ConnectPipeAsync(ct).ConfigureAwait(false) ?? throw new DiscordNotRunningException();
        using var rpc = new RpcConnection(pipe);

        await rpc.SendAsync(IpcFrame.Handshake, new JsonObject { ["v"] = 1, ["client_id"] = creds.ClientId }, ct).ConfigureAwait(false);
        var (op, json) = await IpcFrame.ReadAsync(pipe, ct).WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
        if (op == IpcFrame.Close)
            throw new InvalidOperationException(ReadCloseMessage(json));

        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var reader = rpc.ReadLoopAsync(sessionCts.Token);

        try
        {
            await AuthenticateAsync(rpc, creds, authorize, ct).ConfigureAwait(false);

            var state = new VoiceState
            {
                UserId = rpc.UserId,
                // A token from an older version lacks the camera / screen share permissions.
                MissingPermissions = Scopes.Except(rpc.GrantedScopes).Any(),
            };
            var settings = await rpc.CommandAsync("GET_VOICE_SETTINGS", new JsonObject(), ct).ConfigureAwait(false);
            state.ApplySettings(settings);
            await rpc.CommandAsync("SUBSCRIBE", new JsonObject(), ct, evt: "VOICE_SETTINGS_UPDATE").ConfigureAwait(false);
            await rpc.CommandAsync("SUBSCRIBE", new JsonObject(), ct, evt: "VOICE_CHANNEL_SELECT").ConfigureAwait(false);

            // Camera and screen share have their own events (and scopes). Without them the app still works.
            foreach (var evt in new[] { "VIDEO_STATE_UPDATE", "SCREENSHARE_STATE_UPDATE" })
            {
                try { await rpc.CommandAsync("SUBSCRIBE", new JsonObject(), ct, evt).ConfigureAwait(false); }
                catch (DiscordRpcException ex) { Log.Info($"{evt} not available: {ex.Message}"); }
            }

            var channel = await rpc.CommandAsync("GET_SELECTED_VOICE_CHANNEL", new JsonObject(), ct).ConfigureAwait(false);
            await JoinChannelAsync(rpc, state, channel.ValueKind == JsonValueKind.Object ? channel.GetProperty("id").GetString() : null, channel, ct).ConfigureAwait(false);
            Publish(state.ToStatus(), ct);

            await foreach (var (evt, data) in rpc.Events.ReadAllAsync(ct).ConfigureAwait(false))
            {
                switch (evt)
                {
                    case "VOICE_SETTINGS_UPDATE":
                        state.ApplySettings(data);
                        break;
                    case "VOICE_CHANNEL_SELECT":
                        var id = data.TryGetProperty("channel_id", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                        await JoinChannelAsync(rpc, state, id, null, ct).ConfigureAwait(false);
                        break;
                    case "VIDEO_STATE_UPDATE":
                    case "SCREENSHARE_STATE_UPDATE":
                        state.ApplyMediaState(evt, data);
                        break;
                    case "VOICE_STATE_CREATE":
                    case "VOICE_STATE_UPDATE":
                        state.ApplyVoiceState(data);
                        break;
                    case "VOICE_STATE_DELETE":
                        if (state.IsMe(data)) state.ClearChannelState();
                        break;
                }
                Publish(state.ToStatus(), ct);
            }
        }
        finally
        {
            sessionCts.Cancel();
            try { await reader.ConfigureAwait(false); } catch { /* connection is closing anyway */ }
        }

        throw new IOException("Discord closed the connection");
    }

    private static async Task JoinChannelAsync(RpcConnection rpc, VoiceState state, string? channelId, JsonElement? channelData, CancellationToken ct)
    {
        if (state.ChannelId == channelId) return;

        if (state.ChannelId != null)
        {
            foreach (var evt in new[] { "VOICE_STATE_CREATE", "VOICE_STATE_UPDATE", "VOICE_STATE_DELETE" })
            {
                try { await rpc.CommandAsync("UNSUBSCRIBE", new JsonObject { ["channel_id"] = state.ChannelId }, ct, evt).ConfigureAwait(false); }
                catch (DiscordRpcException) { /* channel may be gone */ }
            }
        }

        state.ChannelId = channelId;
        state.ClearChannelState();
        if (channelId == null) return;

        foreach (var evt in new[] { "VOICE_STATE_CREATE", "VOICE_STATE_UPDATE", "VOICE_STATE_DELETE" })
            await rpc.CommandAsync("SUBSCRIBE", new JsonObject { ["channel_id"] = channelId }, ct, evt).ConfigureAwait(false);

        var channel = channelData ?? await rpc.CommandAsync("GET_CHANNEL", new JsonObject { ["channel_id"] = channelId }, ct).ConfigureAwait(false);
        if (channel.ValueKind == JsonValueKind.Object && channel.TryGetProperty("voice_states", out var states) && states.ValueKind == JsonValueKind.Array)
        {
            foreach (var vs in states.EnumerateArray())
                state.ApplyVoiceState(vs);
        }
    }

    // ---------------- authorization ----------------

    private async Task AuthenticateAsync(RpcConnection rpc, Credentials creds, bool authorize, CancellationToken ct)
    {
        // 1) Saved access token.
        if (!string.IsNullOrEmpty(creds.AccessToken) && creds.ExpiresUtc > DateTime.UtcNow.AddHours(1))
        {
            if (await TryAuthenticateAsync(rpc, creds.AccessToken, ct).ConfigureAwait(false)) return;
        }

        // 2) Refresh token.
        if (!string.IsNullOrEmpty(creds.RefreshToken))
        {
            try
            {
                var tokens = await ExchangeAsync(creds, new()
                {
                    ["grant_type"] = "refresh_token",
                    ["refresh_token"] = creds.RefreshToken!,
                }, ct).ConfigureAwait(false);
                SaveTokens(tokens);
                if (await TryAuthenticateAsync(rpc, tokens.AccessToken, ct).ConfigureAwait(false)) return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.Error("Token refresh failed", ex);
            }
        }

        // 3) Ask the user in Discord (only when they asked for it in settings).
        if (!authorize) throw new NeedsAuthorizationException();

        Publish(new DiscordStatus(ConnectionState.Authorizing), ct);
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        var scopes = new JsonArray();
        foreach (var s in Scopes) scopes.Add(s);

        var result = await rpc.CommandAsync("AUTHORIZE", new JsonObject
        {
            ["client_id"] = creds.ClientId,
            ["scopes"] = scopes,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
        }, ct, timeout: TimeSpan.FromMinutes(3)).ConfigureAwait(false);

        var code = result.GetProperty("code").GetString() ?? throw new InvalidOperationException("Discord returned no code");
        var newTokens = await ExchangeAsync(creds, new()
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["code_verifier"] = verifier,
            ["redirect_uri"] = RedirectUri,
        }, ct).ConfigureAwait(false);
        SaveTokens(newTokens);

        if (!await TryAuthenticateAsync(rpc, newTokens.AccessToken, ct).ConfigureAwait(false))
            throw new InvalidOperationException("Discord rejected the new token");
    }

    private void SaveTokens(TokenSet tokens)
    {
        lock (_gate)
            _credentials = _credentials with { AccessToken = tokens.AccessToken, RefreshToken = tokens.RefreshToken ?? _credentials.RefreshToken, ExpiresUtc = tokens.ExpiresUtc };
        TokensChanged?.Invoke(tokens);
    }

    private static async Task<bool> TryAuthenticateAsync(RpcConnection rpc, string accessToken, CancellationToken ct)
    {
        try
        {
            var data = await rpc.CommandAsync("AUTHENTICATE", new JsonObject { ["access_token"] = accessToken }, ct).ConfigureAwait(false);
            rpc.UserId = data.GetProperty("user").GetProperty("id").GetString();
            rpc.GrantedScopes = data.TryGetProperty("scopes", out var sc) && sc.ValueKind == JsonValueKind.Array
                ? sc.EnumerateArray().Select(x => x.GetString() ?? "").ToList()
                : [];
            Log.Info($"Signed in, scopes: {string.Join(",", rpc.GrantedScopes)}");
            return rpc.UserId != null;
        }
        catch (DiscordRpcException ex)
        {
            Log.Info($"AUTHENTICATE rejected: {ex.Message}");
            return false;
        }
    }

    private static async Task<TokenSet> ExchangeAsync(Credentials creds, Dictionary<string, string> form, CancellationToken ct)
    {
        form["client_id"] = creds.ClientId;
        if (!string.IsNullOrEmpty(creds.ClientSecret)) form["client_secret"] = creds.ClientSecret!;

        using var response = await Http.PostAsync(TokenUrl, new FormUrlEncodedContent(form), ct).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        if (!response.IsSuccessStatusCode)
        {
            var error = root.TryGetProperty("error_description", out var d) ? d.GetString()
                      : root.TryGetProperty("error", out var e) ? e.ToString() : response.StatusCode.ToString();
            throw new InvalidOperationException($"Discord token error: {error}");
        }

        var access = root.GetProperty("access_token").GetString()!;
        var refresh = root.TryGetProperty("refresh_token", out var r) ? r.GetString() : null;
        var expiresIn = root.TryGetProperty("expires_in", out var x) ? x.GetInt32() : 3600;
        return new TokenSet(access, refresh, DateTime.UtcNow.AddSeconds(expiresIn));
    }

    // ---------------- helpers ----------------

    private static async Task<NamedPipeClientStream?> ConnectPipeAsync(CancellationToken ct)
    {
        for (int i = 0; i < 10; i++)
        {
            var pipe = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await pipe.ConnectAsync(200, ct).ConfigureAwait(false);
                return pipe;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
            }
        }
        return null;
    }

    private static string ReadCloseMessage(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("message", out var m)) return $"Discord: {m.GetString()}";
        }
        catch (JsonException) { }
        return "Discord closed the connection";
    }

    private static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Current voice state of the signed-in user.</summary>
    private sealed class VoiceState
    {
        public string? UserId;
        public string? ChannelId;
        public bool MissingPermissions;
        private bool _selfMute, _selfDeaf, _serverMute, _serverDeaf;
        private bool? _video, _stream;
        private string? _lastFields;

        public void ApplySettings(JsonElement data)
        {
            if (data.TryGetProperty("mute", out var m) && m.ValueKind is JsonValueKind.True or JsonValueKind.False) _selfMute = m.GetBoolean();
            if (data.TryGetProperty("deaf", out var d) && d.ValueKind is JsonValueKind.True or JsonValueKind.False) _selfDeaf = d.GetBoolean();
        }

        public bool IsMe(JsonElement data) =>
            UserId != null && data.TryGetProperty("user", out var u) && u.TryGetProperty("id", out var id) && id.GetString() == UserId;

        public void ApplyVoiceState(JsonElement data)
        {
            if (!IsMe(data) || !data.TryGetProperty("voice_state", out var vs)) return;

            // Diagnostics: which fields Discord sends for our own voice state (booleans only, no ids).
            var fields = string.Join(",", vs.EnumerateObject()
                .Where(p => p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                .Select(p => $"{p.Name}={(p.Value.GetBoolean() ? 1 : 0)}"));
            if (fields != _lastFields)
            {
                _lastFields = fields;
                Log.Info($"voice_state: {fields}");
            }
            _serverMute = Bool(vs, "mute") == true || Bool(vs, "deaf") == true || Bool(vs, "suppress") == true;
            _serverDeaf = Bool(vs, "deaf") == true;
            _video = Bool(vs, "self_video") ?? _video;
            _stream = Bool(vs, "self_stream") ?? _stream;
            if (Bool(vs, "self_mute") is bool sm) _selfMute = sm;
            if (Bool(vs, "self_deaf") is bool sd) _selfDeaf = sd;
        }

        public void ApplyMediaState(string evt, JsonElement data)
        {
            if (data.ValueKind != JsonValueKind.Object) return;
            // Log only field names and true/false values (a screen share may name the shared app).
            var fields = string.Join(",", data.EnumerateObject().Select(p =>
                p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False ? $"{p.Name}={p.Value.GetBoolean()}" : p.Name));
            Log.Info($"{evt}: {fields}");

            // The payload is not documented; accept the usual names for "on".
            bool? active = null;
            foreach (var name in new[] { "active", "enabled", "is_active", "video", "screenshare", "streaming", "sharing" })
                active ??= Bool(data, name);
            if (active is not bool on) return;
            if (evt == "VIDEO_STATE_UPDATE") _video = on;
            else _stream = on;
        }

        public void ClearChannelState()
        {
            _serverMute = false;
            _serverDeaf = false;
            _video = null;
            _stream = null;
        }

        public DiscordStatus ToStatus() => new(
            ConnectionState.Connected,
            Muted: _selfMute || _selfDeaf || (ChannelId != null && _serverMute),
            InVoiceChannel: ChannelId != null,
            Video: ChannelId == null ? false : _video,
            Stream: ChannelId == null ? false : _stream,
            Deafened: _selfDeaf || (ChannelId != null && _serverDeaf),
            MissingPermissions: MissingPermissions);

        private static bool? Bool(JsonElement obj, string name) =>
            obj.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
    }

    /// <summary>Request/response and event plumbing over one pipe.</summary>
    private sealed class RpcConnection(Stream pipe) : IDisposable
    {
        private readonly SemaphoreSlim _writeLock = new(1, 1);
        private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> _pending = new();
        private readonly Channel<(string Evt, JsonElement Data)> _events = Channel.CreateUnbounded<(string, JsonElement)>();
        private string? _userId;

        public List<string> GrantedScopes { get; set; } = [];

        public ChannelReader<(string Evt, JsonElement Data)> Events => _events.Reader;
        public string? UserId { get => _userId; set => _userId = value; }

        public async Task SendAsync(int opcode, JsonNode payload, CancellationToken ct)
        {
            var bytes = IpcFrame.Encode(opcode, payload.ToJsonString());
            await _writeLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await pipe.WriteAsync(bytes, ct).ConfigureAwait(false);
                await pipe.FlushAsync(ct).ConfigureAwait(false);
            }
            finally
            {
                _writeLock.Release();
            }
        }

        public async Task<JsonElement> CommandAsync(string cmd, JsonObject args, CancellationToken ct, string? evt = null, TimeSpan? timeout = null)
        {
            var nonce = Guid.NewGuid().ToString();
            var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[nonce] = tcs;
            try
            {
                var payload = new JsonObject { ["cmd"] = cmd, ["args"] = args, ["nonce"] = nonce };
                if (evt != null) payload["evt"] = evt;
                await SendAsync(IpcFrame.Frame, payload, ct).ConfigureAwait(false);
                return await tcs.Task.WaitAsync(timeout ?? TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
            }
            finally
            {
                _pending.TryRemove(nonce, out _);
            }
        }

        public async Task ReadLoopAsync(CancellationToken ct)
        {
            Exception? failure = null;
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var (op, json) = await IpcFrame.ReadAsync(pipe, ct).ConfigureAwait(false);
                    switch (op)
                    {
                        case IpcFrame.Ping:
                            await SendAsync(IpcFrame.Pong, JsonNode.Parse(json) ?? new JsonObject(), ct).ConfigureAwait(false);
                            continue;
                        case IpcFrame.Close:
                            throw new IOException(ReadCloseMessage(json));
                        case IpcFrame.Frame:
                            Dispatch(json);
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                var error = failure ?? new OperationCanceledException();
                foreach (var p in _pending.Values) p.TrySetException(error);
                _events.Writer.TryComplete(failure);
            }
        }

        private void Dispatch(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var cmd = root.TryGetProperty("cmd", out var c) ? c.GetString() : null;
            var evt = root.TryGetProperty("evt", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            var data = root.TryGetProperty("data", out var d) ? d.Clone() : default;
            var nonce = root.TryGetProperty("nonce", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;

            if (cmd == "DISPATCH")
            {
                if (evt != null) _events.Writer.TryWrite((evt, data));
                return;
            }

            if (nonce != null && _pending.TryGetValue(nonce, out var tcs))
            {
                if (evt == "ERROR")
                {
                    var message = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("message", out var m) ? m.GetString() : "error";
                    var code = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("code", out var cd) && cd.ValueKind == JsonValueKind.Number ? cd.GetInt32() : 0;
                    tcs.TrySetException(new DiscordRpcException(code, $"{cmd}: {message} ({code})"));
                }
                else
                {
                    tcs.TrySetResult(data);
                }
            }
        }

        public void Dispose() => _writeLock.Dispose();
    }
}

public sealed class DiscordRpcException(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}

internal sealed class DiscordNotRunningException : Exception;
internal sealed class NeedsAuthorizationException : Exception;
