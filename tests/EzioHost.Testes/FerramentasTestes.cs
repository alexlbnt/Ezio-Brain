using System.Net;
using System.Text;
using System.Text.Json;
using EzioHost.Servicos;
using Xunit;

namespace EzioHost.Testes;

/// <summary>Registra cada ação em vez de executá-la no Windows.</summary>
public sealed class AcoesFalsas : IAcoesPc
{
    public readonly List<string> Feitas = [];
    public string Copiado = "";
    public string Notas = "";

    public void TocarPausar() => Feitas.Add("tocar_pausar");
    public Task<string> TocarAsync() { Feitas.Add("tocar"); return Task.FromResult("Tocando: Tempo Perdido."); }
    public Task<string> PausarAsync() { Feitas.Add("pausar"); return Task.FromResult("Música pausada."); }
    public void ProximaMusica() => Feitas.Add("proxima");
    public void MusicaAnterior() => Feitas.Add("anterior");
    public void AumentarVolume(int degraus) => Feitas.Add($"volume+{degraus}");
    public void DiminuirVolume(int degraus) => Feitas.Add($"volume-{degraus}");
    public void Mudo() => Feitas.Add("mudo");
    public (bool Ok, string Texto) AbrirPrograma(string nome)
    {
        if (nome != "Spotify") return (false, $"Não achei nenhum aplicativo chamado '{nome}'.");
        Feitas.Add($"abrir:{nome}");
        return (true, "Abrindo Spotify.");
    }
    public void BloquearTela() => Feitas.Add("bloquear");
    public string MusicaAtual() => "Tocando: Tempo Perdido, de Legião Urbana.";
    public string TextoCopiado() => Copiado;
    public (int CpuPercentual, int RamLivreMb) StatusPc() => (12, 8000);
    public Task<string> ClimaAsync() => Task.FromResult("31,2°C");
    public void Anotar(string texto) => Feitas.Add($"anotar:{texto}");
    public string LerAnotacoes() => Notas;
}

public class FerramentasTestes
{
    private readonly AcoesFalsas _pc = new();
    private readonly FerramentasEzio _ferramentas;

    public FerramentasTestes() => _ferramentas = new FerramentasEzio(_pc);

    private Task<ResultadoFerramenta> Executar(string nome, object entrada) =>
        _ferramentas.ExecutarAsync(nome, JsonSerializer.SerializeToElement(entrada).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone()));

    [Theory]
    [InlineData("tocar", "tocar")]
    [InlineData("pausar", "pausar")]
    [InlineData("proxima", "proxima")]
    [InlineData("anterior", "anterior")]
    public async Task Controla_a_musica(string acao, string esperado)
    {
        var r = await Executar("controlar_musica", new { acao });

        Assert.False(r.Erro);
        Assert.Equal([esperado], _pc.Feitas);
    }

    [Theory]
    [InlineData("aumentar", null, "volume+4")]
    [InlineData("aumentar", "muito", "volume+15")]
    [InlineData("diminuir", "medio", "volume-8")]
    [InlineData("mudo", null, "mudo")]
    public async Task Ajusta_o_volume(string acao, string? intensidade, string esperado)
    {
        await Executar("ajustar_volume", new { acao, intensidade });

        Assert.Equal([esperado], _pc.Feitas);
    }

    [Fact]
    public async Task Abre_aplicativos_e_repassa_quando_nao_acha()
    {
        Assert.False((await Executar("abrir_programa", new { nome = " Spotify " })).Erro);
        var naoAchou = await Executar("abrir_programa", new { nome = "Photoshop" });
        Assert.True(naoAchou.Erro);
        Assert.Contains("Photoshop", naoAchou.Texto);
        Assert.True((await Executar("abrir_programa", new { nome = "" })).Erro);

        Assert.Equal(["abrir:Spotify"], _pc.Feitas);
    }

    [Fact]
    public async Task Bloqueia_so_com_confirmacao()
    {
        var semConfirmar = await Executar("bloquear_tela", new { confirmado = false });
        Assert.Empty(_pc.Feitas);
        Assert.Contains("confirme", semConfirmar.Texto);

        await Executar("bloquear_tela", new { confirmado = true });
        Assert.Equal(["bloquear"], _pc.Feitas);
    }

    [Fact]
    public async Task Anota_e_le_as_anotacoes()
    {
        await Executar("anotar", new { texto = "  pagar o boleto amanhã " });
        Assert.Equal(["anotar:pagar o boleto amanhã"], _pc.Feitas);

        Assert.Equal("Não há anotações.", (await Executar("ler_anotacoes", new { })).Texto);
        _pc.Notas = "pagar o boleto";
        Assert.Equal("pagar o boleto", (await Executar("ler_anotacoes", new { })).Texto);
    }

    [Fact]
    public async Task Anotacao_vazia_e_erro()
    {
        Assert.True((await Executar("anotar", new { texto = "   " })).Erro);
        Assert.Empty(_pc.Feitas);
    }

    [Fact]
    public async Task Informacoes_do_pc()
    {
        Assert.Contains("31,2°C", (await Executar("ver_clima", new { })).Texto);
        Assert.Contains("12%", (await Executar("status_pc", new { })).Texto);
        Assert.Contains("Tempo Perdido", (await Executar("musica_atual", new { })).Texto);
    }

    [Fact]
    public async Task Texto_copiado_longo_e_cortado()
    {
        _pc.Copiado = new string('a', 5000);

        var r = await Executar("ler_area_transferencia", new { });

        Assert.EndsWith("[cortado]", r.Texto);
        Assert.True(r.Texto.Length < 4100);
    }

    [Fact]
    public async Task Ferramenta_desconhecida_e_entrada_invalida_sao_erro()
    {
        Assert.True((await Executar("formatar_disco", new { })).Erro);
        Assert.True((await Executar("controlar_musica", new { acao = "explodir" })).Erro);
        Assert.Empty(_pc.Feitas);
    }

    [Fact]
    public void Toda_definicao_tem_esquema_valido()
    {
        foreach (var d in _ferramentas.Definicoes)
        {
            Assert.False(string.IsNullOrWhiteSpace(d.Descricao));
            Assert.All(d.Obrigatorias, o => Assert.True(d.Propriedades.ContainsKey(o), $"{d.Nome}: {o}"));
            Assert.All(d.Propriedades.Values, p => Assert.True(p.TryGetProperty("type", out _)));
        }
    }

    // ---------- O ciclo de ferramentas do CerebroClaude contra uma API falsa ----------

    /// <summary>Devolve uma resposta SSE por requisição, na ordem; guarda os corpos enviados.</summary>
    private sealed class ApiEmSequencia(params string[] respostas) : HttpMessageHandler
    {
        private readonly Queue<string> _respostas = new(respostas);
        public readonly List<string> Corpos = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Corpos.Add(await request.Content!.ReadAsStringAsync(ct));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(_respostas.Dequeue(), Encoding.UTF8, "text/event-stream") };
        }
    }

    private static string Sse(string stopReason, string? texto, (string Id, string Nome, string Json)? ferramenta = null)
    {
        var sb = new StringBuilder();
        void Evento(string nome, object dados) => sb.Append($"event: {nome}\ndata: {JsonSerializer.Serialize(dados)}\n\n");
        int indice = 0;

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
        if (texto != null)
        {
            Evento("content_block_start", new { type = "content_block_start", index = indice, content_block = new { type = "text", text = "" } });
            Evento("content_block_delta", new { type = "content_block_delta", index = indice, delta = new { type = "text_delta", text = texto } });
            Evento("content_block_stop", new { type = "content_block_stop", index = indice });
            indice++;
        }
        if (ferramenta is { } f)
        {
            Evento("content_block_start", new { type = "content_block_start", index = indice, content_block = new { type = "tool_use", id = f.Id, name = f.Nome, input = new { } } });
            Evento("content_block_delta", new { type = "content_block_delta", index = indice, delta = new { type = "input_json_delta", partial_json = f.Json } });
            Evento("content_block_stop", new { type = "content_block_stop", index = indice });
        }
        Evento("message_delta", new { type = "message_delta", delta = new { stop_reason = stopReason, stop_sequence = (string?)null }, usage = new { output_tokens = 5 } });
        Evento("message_stop", new { type = "message_stop" });
        return sb.ToString();
    }

    [Fact]
    public async Task Claude_usa_a_ferramenta_e_continua_a_resposta()
    {
        var api = new ApiEmSequencia(
            Sse("tool_use", "Vou passar.", ("toolu_1", "controlar_musica", """{"acao":"proxima"}""")),
            Sse("end_turn", "Pronto, próxima música."));
        var trechos = new List<string>();
        var claude = new CerebroClaude(new HttpClient(api), "chave-teste");

        var r = await claude.ConversarAsync([new(true, "passa essa música")], "ctx", trechos.Add, _ferramentas);

        Assert.False(r.Falhou);
        Assert.Equal("Vou passar. Pronto, próxima música.", r.Texto);
        Assert.Equal(["Vou passar.", "\n", "Pronto, próxima música."], trechos);
        Assert.Equal(["proxima"], _pc.Feitas);

        using var primeira = JsonDocument.Parse(api.Corpos[0]);
        Assert.Contains("controlar_musica", primeira.RootElement.GetProperty("tools").ToString());
        Assert.Contains("agir no PC", primeira.RootElement.GetProperty("system").GetString());

        using var segunda = JsonDocument.Parse(api.Corpos[1]);
        var mensagens = segunda.RootElement.GetProperty("messages").EnumerateArray().ToList();
        Assert.Equal(["user", "assistant", "user"], mensagens.Select(m => m.GetProperty("role").GetString()));
        Assert.Contains("toolu_1", mensagens[1].ToString()); // o pedido de ferramenta volta intacto
        var resultado = mensagens[2].GetProperty("content")[0];
        Assert.Equal("tool_result", resultado.GetProperty("type").GetString());
        Assert.Equal("toolu_1", resultado.GetProperty("tool_use_id").GetString());
    }

    [Fact]
    public async Task Acoes_de_uma_resposta_voltam_como_registro_na_fala_seguinte()
    {
        var api = new ApiEmSequencia(
            Sse("tool_use", null, ("toolu_1", "controlar_musica", """{"acao":"proxima"}""")),
            Sse("end_turn", "Passei."),
            Sse("end_turn", "Sim, passei a música."));
        var claude = new CerebroClaude(new HttpClient(api), "chave-teste");

        var r = await claude.ConversarAsync([new(true, "passa a música")], "ctx", _ => { }, _ferramentas);
        Assert.Equal(["controlar_musica: Passou para a próxima música."], r.Acoes);

        await claude.ConversarAsync(
            [new(true, "passa a música"), new(false, r.Texto, r.Acoes), new(true, "você passou mesmo?")], "ctx", _ => { }, _ferramentas);

        using var doc = JsonDocument.Parse(api.Corpos[2]);
        var mensagens = doc.RootElement.GetProperty("messages").EnumerateArray().ToList();
        Assert.Equal("passa a música", mensagens[0].GetProperty("content").GetString());
        Assert.Equal("Passei.", mensagens[1].GetProperty("content").GetString());
        string ultima = mensagens[2].GetProperty("content").GetString()!;
        Assert.StartsWith("[Registro do sistema: na resposta anterior você usou as ferramentas: controlar_musica: Passou", ultima);
        Assert.EndsWith("\nvocê passou mesmo?", ultima);
    }

    [Fact]
    public async Task Claude_para_depois_de_ferramentas_demais()
    {
        var respostas = Enumerable.Range(1, CerebroClaude.MaxVoltasComFerramentas)
            .Select(i => Sse("tool_use", $"Volta {i}.", ($"toolu_{i}", "status_pc", "{}")))
            .ToArray();
        var api = new ApiEmSequencia(respostas);

        var r = await new CerebroClaude(new HttpClient(api), "chave-teste").ConversarAsync([new(true, "x")], "ctx", _ => { }, _ferramentas);

        Assert.Equal(CerebroClaude.MaxVoltasComFerramentas, api.Corpos.Count);
        Assert.False(r.Falhou); // fala o que já disse
    }

    [Fact]
    public async Task Sem_ferramentas_o_claude_sabe_que_nao_pode_agir()
    {
        var api = new ApiEmSequencia(Sse("end_turn", "Ok."));

        await new CerebroClaude(new HttpClient(api), "chave-teste").ConversarAsync([new(true, "x")], "ctx", _ => { });

        using var doc = JsonDocument.Parse(api.Corpos[0]);
        Assert.False(doc.RootElement.TryGetProperty("tools", out _));
        Assert.Contains("não consegue agir", doc.RootElement.GetProperty("system").GetString());
    }
}
