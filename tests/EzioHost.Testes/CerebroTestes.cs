using System.Net;
using System.Text.Json;
using EzioHost.Servicos;
using Xunit;

namespace EzioHost.Testes;

public class CerebroTestes
{
    private sealed class CerebroFalso(string nome, bool configurado, RespostaCerebro resposta) : ICerebro
    {
        public int Chamadas;
        public string Nome => nome;
        public bool Configurado => configurado;
        public Task<RespostaCerebro> PerguntarAsync(string prompt) { Chamadas++; return Task.FromResult(resposta); }
    }

    private static readonly RespostaCerebro Ok = new("oi", false);
    private static readonly RespostaCerebro Erro = new("deu erro", true);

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

    // ---------- CerebroClaude contra uma API falsa ----------

    private sealed class ApiFalsa(HttpStatusCode status, string corpo) : HttpMessageHandler
    {
        public string? CorpoEnviado;
        public HttpRequestMessage? Requisicao;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requisicao = request;
            CorpoEnviado = request.Content == null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(corpo, System.Text.Encoding.UTF8, "application/json") };
        }
    }

    private static string Mensagem(string stopReason, params object[] blocos) => JsonSerializer.Serialize(new
    {
        id = "msg_1",
        type = "message",
        role = "assistant",
        model = "claude-haiku-5-5",
        content = blocos,
        stop_reason = stopReason,
        stop_sequence = (string?)null,
        usage = new { input_tokens = 10, output_tokens = 5 },
    });

    [Fact]
    public async Task Claude_devolve_o_texto_e_ignora_o_pensamento()
    {
        var api = new ApiFalsa(HttpStatusCode.OK, Mensagem("end_turn",
            new { type = "thinking", thinking = "", signature = "s" },
            new { type = "text", text = "Bom dia, Alex." }));
        var claude = new CerebroClaude(new HttpClient(api), "chave-teste");

        var r = await claude.PerguntarAsync("acordei");

        Assert.False(r.Falhou);
        Assert.Equal("Bom dia, Alex.", r.Texto);
    }

    [Fact]
    public async Task Claude_envia_modelo_padrao_personalidade_e_pergunta()
    {
        var api = new ApiFalsa(HttpStatusCode.OK, Mensagem("end_turn", new { type = "text", text = "ok" }));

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
    public async Task Claude_recusa_vira_falha()
    {
        var api = new ApiFalsa(HttpStatusCode.OK, Mensagem("refusal"));

        var r = await new CerebroClaude(new HttpClient(api), "chave-teste").PerguntarAsync("x");

        Assert.True(r.Falhou);
    }

    [Fact]
    public async Task Claude_chave_invalida_vira_falha()
    {
        var api = new ApiFalsa(HttpStatusCode.Unauthorized,
            """{"type":"error","error":{"type":"authentication_error","message":"invalid x-api-key"}}""");

        var r = await new CerebroClaude(new HttpClient(api), "chave-ruim").PerguntarAsync("x");

        Assert.True(r.Falhou);
        Assert.Contains("inválida", r.Texto);
    }

    [Fact]
    public void Claude_sem_chave_nao_esta_configurado()
    {
        Assert.False(new CerebroClaude(new HttpClient(), null).Configurado);
    }
}
