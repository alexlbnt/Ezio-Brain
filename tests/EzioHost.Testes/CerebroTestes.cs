using System.Net;
using System.Text;
using System.Text.Json;
using EzioHost.Servicos;
using Xunit;

namespace EzioHost.Testes;

public class CerebroTestes
{
    private sealed class CerebroFalso(string nome, bool configurado, RespostaCerebro resposta, params string[] trechos) : ICerebro
    {
        public int Chamadas;
        public string Nome => nome;
        public bool Configurado => configurado;
        public Task<RespostaCerebro> PerguntarAsync(string prompt) { Chamadas++; return Task.FromResult(resposta); }

        public Task<RespostaCerebro> ConversarAsync(IReadOnlyList<TurnoConversa> historico, string contexto, Action<string> aoTrecho, IFerramentas? ferramentas = null)
        {
            Chamadas++;
            foreach (var t in trechos) aoTrecho(t);
            return Task.FromResult(resposta);
        }
    }

    private static readonly RespostaCerebro Ok = new("oi", false);
    private static readonly RespostaCerebro Erro = new("deu erro", true);
    private static readonly TurnoConversa[] UmaPergunta = [new(true, "oi")];

    [Fact]
    public async Task Principal_ok_nao_chama_reserva()
    {
        var principal = new CerebroFalso("A", true, Ok);
        var reserva = new CerebroFalso("B", true, Ok);

        var r = await new CerebroComReserva(principal, reserva).PerguntarAsync("x");

        Assert.Equal(Ok, r);
        Assert.Equal(0, reserva.Chamadas);
    }

    [Fact]
    public async Task Principal_falhou_usa_reserva()
    {
        var reserva = new CerebroFalso("B", true, new RespostaCerebro("da reserva", false));

        var r = await new CerebroComReserva(new CerebroFalso("A", true, Erro), reserva).PerguntarAsync("x");

        Assert.Equal("da reserva", r.Texto);
    }

    [Fact]
    public async Task Principal_sem_chave_vai_direto_para_reserva()
    {
        var principal = new CerebroFalso("A", false, Ok);
        var reserva = new CerebroFalso("B", true, new RespostaCerebro("da reserva", false));

        var r = await new CerebroComReserva(principal, reserva).PerguntarAsync("x");

        Assert.Equal("da reserva", r.Texto);
        Assert.Equal(0, principal.Chamadas);
    }

    [Fact]
    public async Task Os_dois_falharam_fala_o_erro_do_principal()
    {
        var r = await new CerebroComReserva(new CerebroFalso("A", true, Erro), new CerebroFalso("B", true, new RespostaCerebro("outro erro", true))).PerguntarAsync("x");

        Assert.Equal(Erro, r);
    }

    [Fact]
    public async Task Nenhum_configurado_falha()
    {
        var r = await new CerebroComReserva(new CerebroFalso("A", false, Ok), new CerebroFalso("B", false, Ok)).PerguntarAsync("x");

        Assert.True(r.Falhou);
    }

    [Fact]
    public async Task Conversa_principal_falhou_sem_falar_nada_usa_reserva()
    {
        var reserva = new CerebroFalso("B", true, new RespostaCerebro("da reserva", false), "da reserva");
        var trechos = new List<string>();

        var r = await new CerebroComReserva(new CerebroFalso("A", true, Erro), reserva).ConversarAsync(UmaPergunta, "", trechos.Add);

        Assert.Equal("da reserva", r.Texto);
        Assert.Equal(["da reserva"], trechos);
    }

    [Fact]
    public async Task Conversa_principal_falhou_depois_de_falar_nao_usa_reserva()
    {
        var reserva = new CerebroFalso("B", true, Ok, "oi");
        var trechos = new List<string>();

        var r = await new CerebroComReserva(new CerebroFalso("A", true, Erro, "Começo da"), reserva).ConversarAsync(UmaPergunta, "", trechos.Add);

        Assert.Equal(Erro, r);
        Assert.Equal(["Começo da"], trechos);
        Assert.Equal(0, reserva.Chamadas);
    }

    // ---------- CerebroClaude contra uma API falsa (respostas em streaming, SSE) ----------

    private sealed class ApiFalsa(HttpStatusCode status, string corpo, string tipo = "text/event-stream") : HttpMessageHandler
    {
        public string? CorpoEnviado;
        public HttpRequestMessage? Requisicao;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requisicao = request;
            CorpoEnviado = request.Content == null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(corpo, Encoding.UTF8, tipo) };
        }
    }

    private static string Sse(string stopReason, params string[] textos)
    {
        var sb = new StringBuilder();
        void Evento(string nome, object dados) => sb.Append($"event: {nome}\ndata: {JsonSerializer.Serialize(dados)}\n\n");

        Evento("message_start", new
        {
            type = "message_start",
            message = new
            {
                id = "msg_1", type = "message", role = "assistant", model = "claude-haiku-5-5",
                content = Array.Empty<object>(), stop_reason = (string?)null, stop_sequence = (string?)null,
                usage = new { input_tokens = 10, output_tokens = 1 },
            },
        });
        // Bloco de pensamento antes do texto: precisa ser ignorado.
        Evento("content_block_start", new { type = "content_block_start", index = 0, content_block = new { type = "thinking", thinking = "", signature = "" } });
        Evento("content_block_delta", new { type = "content_block_delta", index = 0, delta = new { type = "signature_delta", signature = "s" } });
        Evento("content_block_stop", new { type = "content_block_stop", index = 0 });
        if (textos.Length > 0)
        {
            Evento("content_block_start", new { type = "content_block_start", index = 1, content_block = new { type = "text", text = "" } });
            foreach (var t in textos)
                Evento("content_block_delta", new { type = "content_block_delta", index = 1, delta = new { type = "text_delta", text = t } });
            Evento("content_block_stop", new { type = "content_block_stop", index = 1 });
        }
        Evento("message_delta", new { type = "message_delta", delta = new { stop_reason = stopReason, stop_sequence = (string?)null }, usage = new { output_tokens = 5 } });
        Evento("message_stop", new { type = "message_stop" });
        return sb.ToString();
    }

    [Fact]
    public async Task Claude_junta_os_trechos_e_ignora_o_pensamento()
    {
        var api = new ApiFalsa(HttpStatusCode.OK, Sse("end_turn", "Bom dia,", " Alex."));

        var r = await new CerebroClaude(new HttpClient(api), "chave-teste").PerguntarAsync("acordei");

        Assert.False(r.Falhou);
        Assert.Equal("Bom dia, Alex.", r.Texto);
    }

    [Fact]
    public async Task Claude_envia_modelo_padrao_personalidade_e_pergunta()
    {
        var api = new ApiFalsa(HttpStatusCode.OK, Sse("end_turn", "ok"));

        await new CerebroClaude(new HttpClient(api), "chave-teste").PerguntarAsync("que horas são");

        using var doc = JsonDocument.Parse(api.CorpoEnviado!);
        Assert.Equal("claude-haiku-5-5", doc.RootElement.GetProperty("model").GetString());
        Assert.Contains("Ezio", doc.RootElement.GetProperty("system").GetString());
        Assert.Contains("que horas são", api.CorpoEnviado);
        // O SDK manda a chave como "Authorization: Bearer".
        Assert.Equal("chave-teste", api.Requisicao!.Headers.Authorization?.Parameter);
        Assert.Equal("api.anthropic.com", api.Requisicao.RequestUri!.Host);
    }

    [Fact]
    public async Task Claude_conversa_envia_historico_e_contexto_e_repassa_os_trechos()
    {
        var api = new ApiFalsa(HttpStatusCode.OK, Sse("end_turn", "Trinta", " graus."));
        var trechos = new List<string>();
        TurnoConversa[] historico = [new(true, "oi"), new(false, "Fala, Alex."), new(true, "e o calor?")];

        var r = await new CerebroClaude(new HttpClient(api), "chave-teste").ConversarAsync(historico, "Hoje é sábado.", trechos.Add);

        Assert.Equal("Trinta graus.", r.Texto);
        Assert.Equal(["Trinta", " graus."], trechos);
        using var doc = JsonDocument.Parse(api.CorpoEnviado!);
        var mensagens = doc.RootElement.GetProperty("messages").EnumerateArray().ToList();
        Assert.Equal(["user", "assistant", "user"], mensagens.Select(m => m.GetProperty("role").GetString()));
        Assert.Contains("e o calor?", mensagens[2].ToString());
        string sistema = doc.RootElement.GetProperty("system").GetString()!;
        Assert.Contains("conversa contínua", sistema);
        Assert.Contains("Hoje é sábado.", sistema);
    }

    [Fact]
    public async Task Claude_recusa_vira_falha()
    {
        var api = new ApiFalsa(HttpStatusCode.OK, Sse("refusal"));

        var r = await new CerebroClaude(new HttpClient(api), "chave-teste").PerguntarAsync("x");

        Assert.True(r.Falhou);
    }

    [Fact]
    public async Task Claude_chave_invalida_vira_falha()
    {
        var api = new ApiFalsa(HttpStatusCode.Unauthorized,
            """{"type":"error","error":{"type":"authentication_error","message":"invalid x-api-key"}}""", "application/json");

        var r = await new CerebroClaude(new HttpClient(api), "chave-ruim").PerguntarAsync("x");

        Assert.True(r.Falhou);
        Assert.Contains("inválida", r.Texto);
    }

    [Fact]
    public void Claude_sem_chave_nao_esta_configurado()
    {
        Assert.False(new CerebroClaude(new HttpClient(), null).Configurado);
    }

    // ---------- Gemini (reserva) na conversa ----------

    [Fact]
    public async Task Gemini_conversa_envia_papeis_e_personalidade()
    {
        var api = new ApiFalsa(HttpStatusCode.OK,
            """{"candidates":[{"content":{"parts":[{"text":"Tudo certo."}]}}]}""", "application/json");
        var trechos = new List<string>();

        var r = await new Gemini(new HttpClient(api), "chave", "modelo").ConversarAsync([new(true, "oi"), new(false, "Olá."), new(true, "tudo bem?")], "ctx", trechos.Add);

        Assert.Equal("Tudo certo.", r.Texto);
        Assert.Equal(["Tudo certo."], trechos);
        using var doc = JsonDocument.Parse(api.CorpoEnviado!);
        Assert.Equal(["user", "model", "user"], doc.RootElement.GetProperty("contents").EnumerateArray().Select(c => c.GetProperty("role").GetString()));
        Assert.Contains("Ezio", doc.RootElement.GetProperty("system_instruction").ToString());
    }
}
