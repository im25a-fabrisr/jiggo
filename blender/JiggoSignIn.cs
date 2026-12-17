using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Web.Script.Serialization;

internal sealed class JiggoChatError : Exception
{
    public JiggoChatError(string message) : base(message) { }
}

internal static class JiggoJson
{
    internal static string Write(object value) { return new JavaScriptSerializer().Serialize(value); }
    internal static T Parse<T>(string value) { return new JavaScriptSerializer().Deserialize<T>(value); }
    internal static Dictionary<string, object> Object(string json)
    {
        return Parse<Dictionary<string, object>>(json);
    }

    internal static string Text(Dictionary<string, object> value, string name)
    {
        object item;
        return value != null && value.TryGetValue(name, out item) ? item as string : null;
    }

    internal static Dictionary<string, object> Field(Dictionary<string, object> value, string name)
    {
        object item;
        return value != null && value.TryGetValue(name, out item) ? item as Dictionary<string, object> : null;
    }

    internal static IEnumerable<object> Array(Dictionary<string, object> value, string name)
    {
        object item;
        if (value != null && value.TryGetValue(name, out item))
        {
            var items = item as System.Collections.IEnumerable;
            if (items != null && !(item is string))
                return items.Cast<object>();
        }
        return Enumerable.Empty<object>();
    }

    internal static long Number(Dictionary<string, object> value, string name)
    {
        long result;
        object item;
        return value != null && value.TryGetValue(name, out item)
            && long.TryParse(Convert.ToString(item, System.Globalization.CultureInfo.InvariantCulture), out result)
            ? result : 0;
    }
}

internal sealed class JiggoAccount
{
    public string ClientId { get; set; }
    public string Subject { get; set; }
    public string Email { get; set; }
    public string IdToken { get; set; }
    public string AccessToken { get; set; }
    public string RefreshToken { get; set; }
    public string Scope { get; set; }
    public long ExpiresAt { get; set; }
    public bool Welcomed { get; set; }
    public string PreferredModel { get; set; }

    public bool CanChat()
    {
        return !string.IsNullOrEmpty(AccessToken) && JiggoSignIn.HasPlanScope(Scope)
            && (ExpiresAt > DateTimeOffset.UtcNow.ToUnixTimeSeconds() || !string.IsNullOrEmpty(RefreshToken));
    }
}

internal sealed class JiggoAccountSettings
{
    public JiggoAccountSettings() { Accounts = new List<JiggoAccount>(); }
    public string HostId { get; set; }
    public string SelectedClient { get; set; }
    public List<JiggoAccount> Accounts { get; set; }
}

internal sealed class JiggoSignIn
{
    internal const string Resource = "https://api.openai.com/v1";
    private const string Issuer = "https://auth.openai.com";
    private const string AuthorizeEndpoint = Issuer + "/api/accounts/authorize";
    private const string TokenEndpoint = Issuer + "/api/accounts/oauth/token";
    private const string RevocationEndpoint = Issuer + "/api/accounts/oauth/revoke";
    private const string KeysEndpoint = Issuer + "/.well-known/jwks.json";
    private const string RegistrationClient = "dynamic_agent_client";
    private const string CallbackPath = "/auth/callback";
    private const string Scope = "openid profile email offline_access resource.invoke chatgpt.tokens.use.direct";
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Jiggo OAuth session v1");
    private readonly HttpClient http;
    private readonly string settingsPath;
    private readonly SemaphoreSlim sessionLock = new SemaphoreSlim(1, 1);
    private JiggoAccountSettings settings;

    internal JiggoSignIn(HttpClient http, string folder = null)
    {
        this.http = http;
        string defaultFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                            "Jiggo", "ChatGPT");
        settingsPath = Path.Combine(folder ?? defaultFolder, "accounts.dat");
        settings = new JiggoAccountSettings();
        try
        {
            if (File.Exists(settingsPath))
            {
                var plain = ProtectedData.Unprotect(File.ReadAllBytes(settingsPath), Entropy, DataProtectionScope.CurrentUser);
                var saved = JiggoJson.Parse<JiggoAccountSettings>(Encoding.UTF8.GetString(plain));
                if (saved == null || saved.Accounts == null)
                    throw new InvalidDataException();
                settings = saved;
            }
        }
        catch (Exception error)
        {
            if (!(error is IOException || error is InvalidOperationException || error is ArgumentException ||
                  error is CryptographicException || error is UnauthorizedAccessException))
                throw;
            StorageNotice = "Die gespeicherte Anmeldung konnte nicht gelesen werden. Bitte melde dich erneut an.";
        }
    }

    internal string StorageNotice { get; private set; }
    internal JiggoAccount Active { get { return settings.Accounts.FirstOrDefault(a => a.ClientId == settings.SelectedClient); } }
    internal IEnumerable<JiggoAccount> Accounts { get { return settings.Accounts.ToArray(); } }
    internal static bool HasPlanScope(string scope)
    {
        return (scope ?? "").Split(' ').Contains("chatgpt.tokens.use.direct", StringComparer.Ordinal);
    }

    internal static HttpClient CreateHttpClient()
    {
        return new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        }) { Timeout = TimeSpan.FromSeconds(35) };
    }

    internal static void OpenBrowser(Uri url)
    {
        Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
    }

    internal void Select(JiggoAccount account)
    {
        Commit(settings.Accounts, account == null ? null : account.ClientId, settings.HostId);
    }

    internal void PreferModel(string slug)
    {
        var account = Active;
        if (account == null || account.PreferredModel == slug) return;
        var prior = account.PreferredModel;
        account.PreferredModel = slug;
        try { Commit(settings.Accounts, settings.SelectedClient, settings.HostId); }
        catch { account.PreferredModel = prior; throw; }
    }

    internal void AcknowledgePlan()
    {
        var account = Active;
        if (account != null && !account.Welcomed)
        {
            account.Welcomed = true;
            try { Commit(settings.Accounts, settings.SelectedClient, settings.HostId); }
            catch { account.Welcomed = false; throw; }
        }
    }

    internal async Task<JiggoAccount> SignInAsync(JiggoAccount existing, CancellationToken cancel, Action<Uri> openBrowser)
    {
        await sessionLock.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            if (string.IsNullOrEmpty(settings.HostId))
                Commit(settings.Accounts, settings.SelectedClient, "urn:uuid:" + Guid.NewGuid().ToString());
            string verifier = RandomUrl();
            string state = RandomUrl();
            string nonce = RandomUrl();
            string challenge;
            using (var sha = SHA256.Create())
                challenge = Base64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Server.ExclusiveAddressUse = true;
            listener.Start(5);
            string origin = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
            string redirect = origin + CallbackPath;
            var parameters = new Dictionary<string, string>
            {
                { "client_id", existing == null ? RegistrationClient : existing.ClientId },
                { "ext_agent_host_id", settings.HostId }, { "response_type", "code" },
                { "redirect_uri", redirect }, { "scope", Scope }, { "resource", Resource },
                { "state", state }, { "nonce", nonce }, { "code_challenge_method", "S256" },
                { "code_challenge", challenge }
            };
            if (existing == null)
                parameters.Add("agent_name_hint", "Jiggo");
            else if (!HasPlanScope(existing.Scope))
                parameters.Add("prompt", "consent");
            NameValueCollection callback;
            try
            {
                using (var wait = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                {
                    wait.CancelAfter(TimeSpan.FromMinutes(4));
                    using (wait.Token.Register(listener.Stop))
                    {
                        openBrowser(new Uri(AuthorizeEndpoint + "?" + QueryString(parameters)));
                        callback = await WaitForCallback(listener, origin, state, wait.Token).ConfigureAwait(false);
                    }
                }
            }
            finally { listener.Stop(); }

            if (!string.IsNullOrEmpty(One(callback, "error")))
                throw new JiggoChatError("Die ChatGPT-Anmeldung wurde abgelehnt oder abgebrochen.");
            string registeredClient = One(callback, "client_id");
            string clientId = existing == null ? registeredClient : existing.ClientId;
            string code = One(callback, "code");
            if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(clientId) || clientId == RegistrationClient ||
                (callback.GetValues("client_id") != null && registeredClient == null) ||
                (existing != null && registeredClient != null && registeredClient != existing.ClientId))
                throw new JiggoChatError("ChatGPT hat die Anmeldung nicht vollständig bestätigt.");

            var response = await TokenRequest(new Dictionary<string, string>
            {
                { "grant_type", "authorization_code" }, { "client_id", clientId }, { "code", code },
                { "code_verifier", verifier }, { "redirect_uri", redirect }, { "resource", Resource }
            }, cancel).ConfigureAwait(false);
            string idToken = JiggoJson.Text(response, "id_token");
            var claims = await ValidateIdentity(idToken, clientId, nonce, cancel).ConfigureAwait(false);
            string subject = JiggoJson.Text(claims, "sub");
            if (existing != null && subject != existing.Subject)
                throw new JiggoChatError("Für dieses Konto wurde eine andere Identität bestätigt.");
            var account = MakeAccount(response, clientId, subject, JiggoJson.Text(claims, "email"), null, idToken);
            account.Welcomed = existing != null && existing.Welcomed;
            account.PreferredModel = existing == null ? null : existing.PreferredModel;
            ReplaceAccount(account);
            return account;
        }
        finally { sessionLock.Release(); }
    }

    internal async Task<string> AccessTokenAsync(bool refresh, CancellationToken cancel)
    {
        await sessionLock.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            var account = Active;
            if (account == null || !account.CanChat())
                throw new JiggoChatError("Verbinde Jiggo zuerst mit einem berechtigten ChatGPT-Konto.");
            if (!refresh && account.ExpiresAt > DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 75)
                return account.AccessToken;
            if (string.IsNullOrEmpty(account.RefreshToken))
            {
                if (!refresh && account.ExpiresAt > DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                    return account.AccessToken;
                ClearSession(account);
                throw new JiggoChatError("Deine Anmeldung ist abgelaufen. Verbinde dein Konto erneut.");
            }

            var next = await TokenRequest(new Dictionary<string, string>
            {
                { "grant_type", "refresh_token" }, { "client_id", account.ClientId },
                { "refresh_token", account.RefreshToken }, { "resource", Resource }
            }, cancel, account).ConfigureAwait(false);
            string idToken = JiggoJson.Text(next, "id_token");
            if (idToken != null)
            {
                var claims = await ValidateIdentity(idToken, account.ClientId, null, cancel).ConfigureAwait(false);
                if (JiggoJson.Text(claims, "sub") != account.Subject)
                    throw new JiggoChatError("Die erneuerte Sitzung passt nicht zum ausgewählten Konto.");
            }
            var renewed = MakeAccount(next, account.ClientId, account.Subject, account.Email, account, idToken ?? account.IdToken);
            ReplaceAccount(renewed);
            if (!renewed.CanChat())
                throw new JiggoChatError("Dein Konto hat Jiggo keine Nutzung des ChatGPT-Plans erlaubt.");
            return renewed.AccessToken;
        }
        finally { sessionLock.Release(); }
    }

    internal async Task<bool> SignOutAsync(CancellationToken cancel)
    {
        await sessionLock.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            var account = Active;
            if (account == null)
                return true;
            bool revoked = string.IsNullOrEmpty(account.RefreshToken);
            try
            {
                for (int attempt = 0; attempt < 2 && !revoked; attempt++)
                {
                    try
                    {
                        using (var body = new FormUrlEncodedContent(new Dictionary<string, string>
                        {
                            { "client_id", account.ClientId }, { "token", account.RefreshToken },
                            { "token_type_hint", "refresh_token" }
                        }))
                        using (var response = await http.PostAsync(RevocationEndpoint, body, cancel).ConfigureAwait(false))
                        {
                            revoked = response.IsSuccessStatusCode;
                            if (!revoked && (int)response.StatusCode < 500)
                                break;
                        }
                    }
                    catch (HttpRequestException) { }
                    if (!revoked && attempt == 0)
                        await Task.Delay(600, cancel).ConfigureAwait(false);
                }
            }
            finally { ClearSession(account); }
            return revoked;
        }
        finally { sessionLock.Release(); }
    }

    private async Task<Dictionary<string, object>> TokenRequest(Dictionary<string, string> form, CancellationToken cancel,
                                                                JiggoAccount refreshing = null)
    {
        using (var content = new FormUrlEncodedContent(form))
        using (var response = await http.PostAsync(TokenEndpoint, content, cancel).ConfigureAwait(false))
        {
            string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            Dictionary<string, object> payload = null;
            try { payload = JiggoJson.Object(json); }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            if (!response.IsSuccessStatusCode)
            {
                string error = JiggoJson.Text(payload, "error");
                if (refreshing != null && new[] { "invalid_grant", "invalid_refresh_token", "token_expired",
                    "refresh_token_expired", "refresh_token_invalidated", "refresh_token_reused" }.Contains(error))
                {
                    ClearSession(refreshing);
                    throw new JiggoChatError("Deine ChatGPT-Sitzung ist abgelaufen. Verbinde dein Konto erneut.");
                }
                throw new JiggoChatError("ChatGPT konnte die Anmeldung gerade nicht bestätigen (HTTP " +
                                         (int)response.StatusCode + ").");
            }
            if (payload == null)
                throw new JiggoChatError("Die Antwort der ChatGPT-Anmeldung konnte nicht gelesen werden.");
            return payload;
        }
    }

    private static JiggoAccount MakeAccount(Dictionary<string, object> values, string client, string subject,
                                           string email, JiggoAccount previous, string identity)
    {
        string token = JiggoJson.Text(values, "access_token");
        long seconds = JiggoJson.Number(values, "expires_in");
        if (string.IsNullOrWhiteSpace(token) || seconds <= 0 || seconds > 365 * 86400 ||
            !string.Equals(JiggoJson.Text(values, "token_type"), "Bearer", StringComparison.OrdinalIgnoreCase))
            throw new JiggoChatError("Die ChatGPT-Sitzung enthält keine nutzbaren Zugangsdaten.");
        return new JiggoAccount
        {
            ClientId = client, Subject = subject, Email = email, IdToken = identity, AccessToken = token,
            RefreshToken = JiggoJson.Text(values, "refresh_token") ?? (previous == null ? null : previous.RefreshToken),
            Scope = JiggoJson.Text(values, "scope") ?? (previous == null ? null : previous.Scope),
            ExpiresAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + seconds,
            Welcomed = previous != null && previous.Welcomed,
            PreferredModel = previous == null ? null : previous.PreferredModel
        };
    }

    private async Task<Dictionary<string, object>> ValidateIdentity(string token, string client, string nonce, CancellationToken cancel)
    {
        string[] parts = (token ?? "").Split('.');
        if (parts.Length != 3 || parts.Any(string.IsNullOrEmpty))
            throw IdentityError();
        var header = JiggoJson.Object(Encoding.UTF8.GetString(DecodeUrl(parts[0])));
        string kid = JiggoJson.Text(header, "kid");
        if (JiggoJson.Text(header, "alg") != "RS256" || string.IsNullOrEmpty(kid))
            throw IdentityError();

        using (var response = await http.GetAsync(KeysEndpoint, cancel).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();
            var keys = JiggoJson.Object(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            var key = JiggoJson.Array(keys, "keys").OfType<Dictionary<string, object>>()
                .FirstOrDefault(k => JiggoJson.Text(k, "kid") == kid && JiggoJson.Text(k, "kty") == "RSA" &&
                    (JiggoJson.Text(k, "use") == null || JiggoJson.Text(k, "use") == "sig") &&
                    (JiggoJson.Text(k, "alg") == null || JiggoJson.Text(k, "alg") == "RS256"));
            if (key == null)
                throw IdentityError();
            using (var rsa = new RSACryptoServiceProvider { PersistKeyInCsp = false })
            {
                rsa.ImportParameters(new RSAParameters
                {
                    Modulus = DecodeUrl(JiggoJson.Text(key, "n")),
                    Exponent = DecodeUrl(JiggoJson.Text(key, "e"))
                });
                if (rsa.KeySize < 2048 ||
                    !rsa.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), "SHA256", DecodeUrl(parts[2])))
                    throw IdentityError();
            }
        }

        var claims = JiggoJson.Object(Encoding.UTF8.GetString(DecodeUrl(parts[1])));
        string oneAudience = JiggoJson.Text(claims, "aud");
        var audiences = oneAudience == null ? JiggoJson.Array(claims, "aud").OfType<string>().ToArray() : new[] { oneAudience };
        string authorizedParty = JiggoJson.Text(claims, "azp");
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (JiggoJson.Text(claims, "iss") != Issuer || !audiences.Contains(client, StringComparer.Ordinal) ||
            ((audiences.Length > 1 || authorizedParty != null) && authorizedParty != client) ||
            JiggoJson.Number(claims, "exp") <= now || JiggoJson.Number(claims, "nbf") > now + 60 ||
            (nonce != null && !Same(nonce, JiggoJson.Text(claims, "nonce"))) ||
            string.IsNullOrWhiteSpace(JiggoJson.Text(claims, "sub")))
            throw IdentityError();
        return claims;
    }

    private static JiggoChatError IdentityError()
    {
        return new JiggoChatError("Die Identität der ChatGPT-Anmeldung konnte nicht bestätigt werden.");
    }

    private void ReplaceAccount(JiggoAccount account)
    {
        var next = settings.Accounts.Where(a => a.ClientId != account.ClientId).ToList();
        next.Add(account);
        Commit(next, account.ClientId, settings.HostId);
    }

    private void ClearSession(JiggoAccount account)
    {
        ReplaceAccount(new JiggoAccount
        {
            ClientId = account.ClientId, Subject = account.Subject, Email = account.Email,
            Welcomed = account.Welcomed, PreferredModel = account.PreferredModel
        });
    }

    private void Commit(List<JiggoAccount> accounts, string selected, string host)
    {
        var next = new JiggoAccountSettings { Accounts = accounts, SelectedClient = selected, HostId = host };
        string temporary = settingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
            var json = Encoding.UTF8.GetBytes(JiggoJson.Write(next));
            File.WriteAllBytes(temporary, ProtectedData.Protect(json, Entropy, DataProtectionScope.CurrentUser));
            if (File.Exists(settingsPath))
                File.Replace(temporary, settingsPath, null);
            else
                File.Move(temporary, settingsPath);
            settings = next;
            StorageNotice = null;
        }
        catch (Exception error)
        {
            if (!(error is IOException || error is UnauthorizedAccessException || error is CryptographicException))
                throw;
            throw new JiggoChatError("Windows konnte die ChatGPT-Anmeldung nicht sicher speichern.");
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static async Task<NameValueCollection> WaitForCallback(TcpListener listener, string origin, string state,
                                                                  CancellationToken cancel)
    {
        while (true)
        {
            cancel.ThrowIfCancellationRequested();
            TcpClient incoming;
            try { incoming = await listener.AcceptTcpClientAsync().ConfigureAwait(false); }
            catch (Exception error)
            {
                if (cancel.IsCancellationRequested)
                    throw new OperationCanceledException(cancel);
                if (error is SocketException || error is ObjectDisposedException)
                    throw new JiggoChatError("Die Rückleitung vom Browser konnte nicht empfangen werden.");
                throw;
            }
            using (incoming)
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(4));
                using (deadline.Token.Register(incoming.Close))
                {
                    var stream = incoming.GetStream();
                    try
                    {
                        string headers = await ReadHeaders(stream, deadline.Token).ConfigureAwait(false);
                        var query = CallbackQuery(headers, origin, state);
                        await ReturnToApp(stream, query != null, deadline.Token).ConfigureAwait(false);
                        if (query != null)
                            return query;
                    }
                    catch (IOException) { cancel.ThrowIfCancellationRequested(); }
                    catch (ObjectDisposedException) { cancel.ThrowIfCancellationRequested(); }
                    catch (OperationCanceledException) { cancel.ThrowIfCancellationRequested(); }
                }
            }
        }
    }

    private static async Task<string> ReadHeaders(NetworkStream stream, CancellationToken cancel)
    {
        var bytes = new byte[12288];
        int length = 0;
        while (length < bytes.Length)
        {
            int count = await stream.ReadAsync(bytes, length, bytes.Length - length, cancel).ConfigureAwait(false);
            if (count == 0)
                return "";
            int scan = Math.Max(0, length - 3);
            length += count;
            for (int index = scan; index + 3 < length; index++)
                if (bytes[index] == 13 && bytes[index + 1] == 10 && bytes[index + 2] == 13 && bytes[index + 3] == 10)
                    return Encoding.ASCII.GetString(bytes, 0, index);
        }
        return "";
    }

    private static NameValueCollection CallbackQuery(string headers, string origin, string state)
    {
        string[] lines = headers.Split(new[] { "\r\n" }, StringSplitOptions.None);
        var request = lines[0].Split(' ');
        string host = new Uri(origin).Authority;
        if (request.Length != 3 || request[0] != "GET" || !request[1].StartsWith(CallbackPath + "?", StringComparison.Ordinal) ||
            !lines.Skip(1).Any(line => string.Equals(line, "Host: " + host, StringComparison.OrdinalIgnoreCase)))
            return null;
        var values = HttpUtility.ParseQueryString(request[1].Substring(CallbackPath.Length + 1));
        string optionalIssuer = One(values, "iss");
        return Same(state, One(values, "state")) && (values.GetValues("iss") == null || optionalIssuer == Issuer)
            ? values : null;
    }

    private static string One(NameValueCollection fields, string name)
    {
        string[] values = fields.GetValues(name);
        return values != null && values.Length == 1 ? values[0] : null;
    }

    private static async Task ReturnToApp(NetworkStream stream, bool accepted, CancellationToken cancel)
    {
        string html = "<meta charset=utf-8><title>Jiggo</title><p>" + (accepted
            ? "Du kannst zu Jiggo zurückkehren."
            : "Diese Anmeldung passt zu keinem offenen Versuch in Jiggo.") + "</p>";
        byte[] body = Encoding.UTF8.GetBytes(html);
        string headers = "HTTP/1.1 " + (accepted ? "200 OK" : "400 Bad Request") +
            "\r\nContent-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer" +
            "\r\nContent-Security-Policy: default-src 'none'\r\nConnection: close\r\nContent-Length: " + body.Length + "\r\n\r\n";
        var prefix = Encoding.ASCII.GetBytes(headers);
        await stream.WriteAsync(prefix, 0, prefix.Length, cancel).ConfigureAwait(false);
        await stream.WriteAsync(body, 0, body.Length, cancel).ConfigureAwait(false);
    }

    private static string QueryString(Dictionary<string, string> entries)
    {
        return string.Join("&", entries.Select(entry => Uri.EscapeDataString(entry.Key) + "=" + Uri.EscapeDataString(entry.Value)));
    }

    private static string RandomUrl()
    {
        var secret = new byte[32];
        using (var random = RandomNumberGenerator.Create())
            random.GetBytes(secret);
        return Base64Url(secret);
    }

    private static string Base64Url(byte[] bytes) { return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
    private static byte[] DecodeUrl(string value)
    {
        if (string.IsNullOrEmpty(value))
            throw IdentityError();
        string padded = value.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(padded.PadRight((padded.Length + 3) / 4 * 4, '='));
    }

    private static bool Same(string expected, string actual)
    {
        if (actual == null || expected.Length != actual.Length)
            return false;
        int diff = 0;
        for (int i = 0; i < expected.Length; i++)
            diff |= expected[i] ^ actual[i];
        return diff == 0;
    }
}
