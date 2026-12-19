using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace EzioHost.Servicos.Google;

/// <summary>Chamadas autenticadas às APIs do Google, com os erros já traduzidos.</summary>
public sealed class ApiGoogle(HttpClient http, Func<bool, Task<string>> token)
{
    public async Task<JsonElement> EnviarAsync(HttpMethod metodo, string url, JsonNode? corpo = null)
    {
        for (bool renovar = false; ; renovar = true)
        {
            using var pedido = new HttpRequestMessage(metodo, url);
            pedido.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await token(renovar));
            if (corpo != null) pedido.Content = JsonContent.Create(corpo);
            using var resposta = await http.SendAsync(pedido);
            if (resposta.StatusCode == HttpStatusCode.Unauthorized && !renovar) continue;

            string texto = await resposta.Content.ReadAsStringAsync();
            if (resposta.IsSuccessStatusCode)
            {
                if (string.IsNullOrWhiteSpace(texto)) return default;
                using var doc = JsonDocument.Parse(texto);
                return doc.RootElement.Clone();
            }
            Console.WriteLine($"[GOOGLE] Erro {(int)resposta.StatusCode}: {texto.ReplaceLineEndings(" ")[..Math.Min(300, texto.ReplaceLineEndings(" ").Length)]}");
            throw new FalhaGoogleException(resposta.StatusCode switch
            {
                HttpStatusCode.Forbidden when texto.Contains("SERVICE_DISABLED") || texto.Contains("accessNotConfigured")
                    => "Falta ativar essa API no projeto do Google Cloud.",
                HttpStatusCode.Forbidden => "O Google não permitiu essa ação.",
                HttpStatusCode.NotFound or HttpStatusCode.Gone => "Esse item não existe mais.",
                HttpStatusCode.TooManyRequests => "O Google pediu para esperar um pouco.",
                _ => $"O Google respondeu com erro {(int)resposta.StatusCode}.",
            });
        }
    }
}

/// <summary>A agenda principal do Alex.</summary>
public sealed class AgendaGoogle(ApiGoogle api, TimeProvider relogio) : IAgenda
{
    private const string Base = "https://www.googleapis.com/calendar/v3/calendars/primary/events";

    public async Task<IReadOnlyList<Compromisso>> ListarAsync(DateTimeOffset de, DateTimeOffset ate)
    {
        // singleEvents: cada ocorrência de um evento repetido vem separada, e mudar uma não muda as outras.
        var json = await api.EnviarAsync(HttpMethod.Get,
            $"{Base}?singleEvents=true&orderBy=startTime&maxResults=100&timeMin={Data(de)}&timeMax={Data(ate)}");
        var lista = new List<Compromisso>();
        if (!json.TryGetProperty("items", out var itens)) return lista;
        foreach (var e in itens.EnumerateArray())
        {
            if (Texto(e, "status") == "cancelled") continue;
            var (inicio, diaInteiro) = Momento(e.GetProperty("start"));
            var (fim, _) = Momento(e.GetProperty("end"));
            lista.Add(new Compromisso(Texto(e, "id")!, Texto(e, "summary") ?? "(sem título)", inicio, fim, diaInteiro, Texto(e, "location"), Lembrete(e)));
        }
        return lista;
    }

    // Com vários lembretes, vale o mais perto do começo. E-mail não conta: não é um aviso na hora.
    private static int? Lembrete(JsonElement e) =>
        e.TryGetProperty("reminders", out var r) && r.TryGetProperty("overrides", out var lista)
            ? lista.EnumerateArray().Where(l => Texto(l, "method") == "popup").Select(l => (int?)l.GetProperty("minutes").GetInt32()).Min()
            : null;

    public Task CriarAsync(DadosCompromisso dados) => api.EnviarAsync(HttpMethod.Post, Base, Corpo(dados));
    public Task AlterarAsync(string id, DadosCompromisso dados) => api.EnviarAsync(HttpMethod.Patch, $"{Base}/{Uri.EscapeDataString(id)}", Corpo(dados));
    public Task CancelarAsync(string id) => api.EnviarAsync(HttpMethod.Delete, $"{Base}/{Uri.EscapeDataString(id)}");

    private JsonObject Corpo(DadosCompromisso d)
    {
        var corpo = new JsonObject();
        if (d.Titulo != null) corpo["summary"] = d.Titulo;
        if (d.Local != null) corpo["location"] = d.Local;
        if (d.Inicio is { } inicio) corpo["start"] = Momento(inicio, d.DiaInteiro);
        if (d.Fim is { } fim) corpo["end"] = Momento(fim, d.DiaInteiro);
        if (d.LembreteMinutos is { } minutos)
            corpo["reminders"] = new JsonObject
            {
                ["useDefault"] = false,
                ["overrides"] = new JsonArray(new JsonObject { ["method"] = "popup", ["minutes"] = minutos }),
            };
        return corpo;
    }

    // O campo que não vale vai como null: numa alteração, é o que troca "dia inteiro" por hora marcada e vice-versa.
    private static JsonObject Momento(DateTimeOffset quando, bool diaInteiro) => diaInteiro
        ? new() { ["date"] = quando.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["dateTime"] = null }
        : new() { ["dateTime"] = quando.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture), ["date"] = null };

    private (DateTimeOffset Quando, bool DiaInteiro) Momento(JsonElement e)
    {
        var fuso = relogio.LocalTimeZone;
        if (Texto(e, "dateTime") is { } hora)
            return (TimeZoneInfo.ConvertTime(DateTimeOffset.Parse(hora, CultureInfo.InvariantCulture), fuso), false);
        var dia = DateTime.ParseExact(Texto(e, "date")!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        return (new DateTimeOffset(dia, fuso.GetUtcOffset(dia)), true);
    }

    private static string Data(DateTimeOffset d) => Uri.EscapeDataString(d.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture));
    private static string? Texto(JsonElement e, string nome) => e.TryGetProperty(nome, out var v) ? v.GetString() : null;
}

/// <summary>A lista de tarefas padrão do Alex.</summary>
public sealed class TarefasGoogle(ApiGoogle api) : ITarefas
{
    private const string Base = "https://tasks.googleapis.com/tasks/v1/lists/@default/tasks";

    public async Task<IReadOnlyList<Tarefa>> PendentesAsync()
    {
        var json = await api.EnviarAsync(HttpMethod.Get, $"{Base}?showCompleted=false&maxResults=100");
        if (!json.TryGetProperty("items", out var itens)) return [];
        return itens.EnumerateArray()
            .Where(t => !string.IsNullOrWhiteSpace(Texto(t, "title")))
            // O prazo vem como meia-noite UTC, mas vale só o dia: converter para o fuso local voltaria um dia.
            .Select(t => new Tarefa(Texto(t, "id")!, Texto(t, "title")!,
                Texto(t, "due") is { } p ? DateOnly.ParseExact(p[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture) : null, Texto(t, "notes")))
            .OrderBy(t => t.Prazo ?? DateOnly.MaxValue)
            .ToList();
    }

    public Task CriarAsync(string titulo, DateOnly? prazo, string? notas)
    {
        var corpo = new JsonObject { ["title"] = titulo };
        if (prazo is { } p) corpo["due"] = p.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00.000Z";
        if (notas != null) corpo["notes"] = notas;
        return api.EnviarAsync(HttpMethod.Post, Base, corpo);
    }

    public Task ConcluirAsync(string id) =>
        api.EnviarAsync(HttpMethod.Patch, $"{Base}/{Uri.EscapeDataString(id)}", new JsonObject { ["status"] = "completed" });

    private static string? Texto(JsonElement e, string nome) => e.TryGetProperty(nome, out var v) ? v.GetString() : null;
}
