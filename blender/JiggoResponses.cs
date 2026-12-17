using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal sealed class JiggoMessage
{
    internal readonly string Role;
    internal readonly string Text;

    internal JiggoMessage(string role, string text) { Role = role; Text = text; }
}

internal sealed class JiggoResponses
{
    private readonly HttpClient http;
    private readonly JiggoSignIn signIn;
    private string usingClient;
    private string model;
    internal string ModelName { get; private set; }

    internal JiggoResponses(HttpClient http, JiggoSignIn signIn)
    {
        this.http = http;
        this.signIn = signIn;
    }

    internal void ResetModel()
    {
        model = null;
        ModelName = null;
    }

    internal async Task<string> SendAsync(IEnumerable<JiggoMessage> history, IProgress<string> progress,
                                          CancellationToken cancel)
    {
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel))
        {
            deadline.CancelAfter(TimeSpan.FromMinutes(3));
            var token = deadline.Token;
            string client = signIn.Active == null ? null : signIn.Active.ClientId;
            if (client != usingClient)
            {
                usingClient = client;
                ResetModel();
            }
            var input = history.Select(message =>
            {
                var item = new Dictionary<string, object> { { "role", message.Role }, { "content", message.Text } };
                if (message.Role == "assistant")
                    item.Add("phase", "final_answer");
                return item;
            }).ToArray();

            for (int attempt = 0; attempt < 2; attempt++)
            {
                string accessToken = await signIn.AccessTokenAsync(attempt > 0, token).ConfigureAwait(false);
                if (model == null)
                {
                    using (var request = Authorized(HttpMethod.Get, "/models", accessToken))
                    using (var result = await http.SendAsync(request, token).ConfigureAwait(false))
                    {
                        if (result.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
                            continue;
                        await RequireSuccess(result).ConfigureAwait(false);
                        var catalog = JiggoJson.Object(await result.Content.ReadAsStringAsync().ConfigureAwait(false));
                        var choices = JiggoJson.Array(catalog, "models").OfType<Dictionary<string, object>>()
                            .Where(entry => JiggoJson.Text(entry, "visibility") == "list" &&
                                            !string.IsNullOrEmpty(JiggoJson.Text(entry, "slug"))).ToArray();
                        var selected = choices.FirstOrDefault(entry => JiggoJson.Text(entry, "slug") == "gpt-6.2-sol")
                            ?? choices.FirstOrDefault();
                        if (selected == null)
                            throw new JiggoChatError("Für dieses ChatGPT-Konto wurde kein Chat-Modell gefunden.");
                        model = JiggoJson.Text(selected, "slug");
                        ModelName = JiggoJson.Text(selected, "display_name") ?? model;
                    }
                }

                using (var request = Authorized(HttpMethod.Post, "/responses", accessToken))
                {
                    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
                    request.Content = new StringContent(JiggoJson.Write(new
                    {
                        model,
                        instructions = "Du antwortest als ChatGPT im Jiggo-Desktopchat. Antworte in der Sprache des Nutzers. "
                                     + "Formuliere direkte Antworten als lesbaren Text. Verwende kurze Absätze.",
                        input,
                        store = false,
                        stream = true
                    }), Encoding.UTF8, "application/json");
                    using (var result = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                    {
                        if (result.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
                            continue;
                        await RequireSuccess(result).ConfigureAwait(false);
                        var type = result.Content.Headers.ContentType;
                        if (type == null || !string.Equals(type.MediaType, "text/event-stream", StringComparison.OrdinalIgnoreCase))
                            throw new JiggoChatError("ChatGPT hat keinen Antwortstream geöffnet.");
                        using (var stream = await result.Content.ReadAsStreamAsync().ConfigureAwait(false))
                            return await ReadResponse(stream, progress, token).ConfigureAwait(false);
                    }
                }
            }
            throw new JiggoChatError("ChatGPT konnte dein Konto nicht bestätigen. Verbinde Jiggo erneut.");
        }
    }

    private static HttpRequestMessage Authorized(HttpMethod method, string path, string token)
    {
        var request = new HttpRequestMessage(method, JiggoSignIn.Resource + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private static async Task RequireSuccess(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
            return;
        string code = null;
        try
        {
            var root = JiggoJson.Object(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            code = JiggoJson.Text(JiggoJson.Field(root, "error"), "code");
        }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
        int status = (int)response.StatusCode;
        if (status == 429)
            throw new JiggoChatError("Ein Nutzungslimit wurde erreicht. Details findest du unter „Nutzung“.");
        if (code == "subscription_sharing_user_not_eligible")
            throw new JiggoChatError("Dein ChatGPT-Plan oder Workspace hat Jiggo derzeit nicht freigegeben.");
        if (status == 401)
            throw new JiggoChatError("ChatGPT konnte die Sitzung nicht bestätigen. Verbinde dein Konto erneut.");
        if (status == 403)
            throw new JiggoChatError("ChatGPT hat Jiggo für dieses Konto oder diese Anfrage nicht freigegeben.");
        if (status >= 500)
            throw new JiggoChatError("ChatGPT ist gerade nicht erreichbar. Versuche es später erneut.");
        if (code == "model_not_found")
            throw new JiggoChatError("Das Modell ist für dein Konto nicht mehr verfügbar. Starte einen neuen Chat.");
        throw new JiggoChatError("ChatGPT hat die Anfrage abgelehnt (HTTP " + status + ").");
    }

    internal static async Task<string> ReadResponse(Stream stream, IProgress<string> progress, CancellationToken cancel)
    {
        var commentary = new HashSet<string>(StringComparer.Ordinal);
        var answer = new StringBuilder();
        var data = new StringBuilder();
        try
        {
            using (var reader = new StreamReader(stream, Encoding.UTF8, true, 4096, true))
            using (cancel.Register(stream.Dispose))
            {
                while (true)
                {
                    cancel.ThrowIfCancellationRequested();
                    string line = await reader.ReadLineAsync().ConfigureAwait(false);
                    if (line == null)
                        break;
                    if (line.StartsWith("data:", StringComparison.Ordinal))
                    {
                        if (data.Length > 0)
                            data.Append('\n');
                        data.Append(line.Length > 5 && line[5] == ' ' ? line.Substring(6) : line.Substring(5));
                    }
                    if (line.Length != 0 || data.Length == 0)
                        continue;

                    string payload = data.ToString();
                    data.Clear();
                    if (payload == "[DONE]")
                        break;
                    var notification = JiggoJson.Object(payload);
                    switch (JiggoJson.Text(notification, "type"))
                    {
                        case "response.output_item.added":
                            var item = JiggoJson.Field(notification, "item");
                            if (JiggoJson.Text(item, "phase") == "commentary")
                                commentary.Add(JiggoJson.Text(item, "id"));
                            break;
                        case "response.output_text.delta":
                        case "response.refusal.delta":
                            string delta = JiggoJson.Text(notification, "delta");
                            if (!string.IsNullOrEmpty(delta) && !commentary.Contains(JiggoJson.Text(notification, "item_id")))
                            {
                                answer.Append(delta);
                                if (progress != null)
                                    progress.Report(delta);
                            }
                            break;
                        case "response.completed":
                            string completed = CompletedText(JiggoJson.Field(notification, "response"));
                            if (!string.IsNullOrWhiteSpace(completed))
                                return completed;
                            if (answer.Length > 0)
                                return answer.ToString();
                            throw new JiggoChatError("ChatGPT hat keinen Antworttext zurückgegeben.");
                        case "response.failed":
                        case "response.incomplete":
                        case "error":
                            throw new JiggoChatError("ChatGPT hat die Antwort vorzeitig beendet. Du kannst die Nachricht erneut senden.");
                    }
                }
            }
        }
        catch (ObjectDisposedException) { cancel.ThrowIfCancellationRequested(); throw; }
        catch (IOException) { cancel.ThrowIfCancellationRequested(); throw; }
        cancel.ThrowIfCancellationRequested();
        throw new JiggoChatError("Die Verbindung endete mitten in der Antwort. Du kannst die Nachricht erneut senden.");
    }

    private static string CompletedText(Dictionary<string, object> response)
    {
        var messages = JiggoJson.Array(response, "output").OfType<Dictionary<string, object>>()
            .Where(item => JiggoJson.Text(item, "type") == "message" && JiggoJson.Text(item, "phase") != "commentary")
            .Select(item => string.Concat(JiggoJson.Array(item, "content").OfType<Dictionary<string, object>>()
                .Select(part => JiggoJson.Text(part, "type") == "output_text" ? JiggoJson.Text(part, "text") :
                                JiggoJson.Text(part, "type") == "refusal" ? JiggoJson.Text(part, "refusal") : null)))
            .Where(text => !string.IsNullOrEmpty(text));
        return string.Join("\n\n", messages);
    }
}
