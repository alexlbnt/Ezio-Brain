using System.Text.Json;
using Ezio.Contratos;
using EzioHost.Servicos;
using EzioHost.Voz;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace EzioHost.Testes;

public sealed class MemoriaTestes : IDisposable
{
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "ezio-memoria-" + Guid.NewGuid().ToString("N"));
    private readonly Memoria _memoria;

    public MemoriaTestes() => _memoria = new Memoria(_pasta);

    public void Dispose()
    {
        if (Directory.Exists(_pasta)) Directory.Delete(_pasta, true);
    }

    [Fact]
    public void Lembra_e_le_os_fatos_num_arquivo_editavel()
    {
        Assert.True(_memoria.Lembrar("A reunião de segunda é às 9h.").Ok);
        Assert.True(_memoria.Lembrar("  Gosta de café   sem açúcar \n").Ok);

        Assert.Equal(["A reunião de segunda é às 9h.", "Gosta de café sem açúcar"], _memoria.Fatos());
        string arquivo = File.ReadAllText(_memoria.CaminhoFatos);
        Assert.StartsWith("# Memória do Ezio", arquivo);
        Assert.Contains("- Gosta de café sem açúcar\n", arquivo);
    }

    [Fact]
    public void Fato_repetido_nao_duplica()
    {
        _memoria.Lembrar("Mora em Goiânia.");
        var r = _memoria.Lembrar("mora em goiânia.");

        Assert.True(r.Ok);
        Assert.Single(_memoria.Fatos());
    }

    [Fact]
    public void Recusa_fato_vazio_longo_ou_memoria_cheia()
    {
        Assert.False(_memoria.Lembrar("   ").Ok);
        Assert.False(_memoria.Lembrar(new string('x', Memoria.MaxTamanhoFato + 1)).Ok);
        for (int i = 0; i < Memoria.MaxFatos; i++) _memoria.Lembrar($"fato {i}");
        Assert.False(_memoria.Lembrar("mais um").Ok);
    }

    [Fact]
    public void Le_linhas_editadas_a_mao_e_ignora_o_resto()
    {
        File.WriteAllText(_memoria.CaminhoFatos, "# Minhas coisas\nTexto solto\n- Torce pelo Goiás\n\n- Tem um gato chamado Pixel\n");

        Assert.Equal(["Torce pelo Goiás", "Tem um gato chamado Pixel"], _memoria.Fatos());
    }

    [Fact]
    public void Esquece_so_o_que_casa_e_mantem_o_resto_do_arquivo()
    {
        _memoria.Lembrar("A reunião de segunda é às 9h.");
        _memoria.Lembrar("Gosta de café.");

        var r = _memoria.Esquecer("reunião");

        Assert.True(r.Ok);
        Assert.Contains("segunda", r.Texto);
        Assert.Equal(["Gosta de café."], _memoria.Fatos());
        Assert.StartsWith("# Memória do Ezio", File.ReadAllText(_memoria.CaminhoFatos));
    }

    [Fact]
    public void Esquecer_vago_demais_nao_apaga_nada()
    {
        for (int i = 0; i <= Memoria.MaxEsquecidosDeUmaVez; i++) _memoria.Lembrar($"Projeto {i} do Alex");

        Assert.False(_memoria.Esquecer("Projeto").Ok);
        Assert.False(_memoria.Esquecer("ab").Ok);
        Assert.False(_memoria.Esquecer("inexistente").Ok);
        Assert.Equal(Memoria.MaxEsquecidosDeUmaVez + 1, _memoria.Fatos().Count);
    }

    [Fact]
    public void Guarda_e_le_o_resumo_da_ultima_conversa()
    {
        Assert.Null(_memoria.UltimaConversa());
        var quando = new DateTimeOffset(2026, 12, 12, 13, 5, 0, TimeSpan.FromHours(-3));

        _memoria.GuardarResumo("Falamos do projeto Ezio.\n", quando);

        var (texto, lido) = _memoria.UltimaConversa()!.Value;
        Assert.Equal("Falamos do projeto Ezio.", texto);
        Assert.Equal(quando, lido);
    }

    // ---------- Ferramentas de memória ----------

    private static IReadOnlyDictionary<string, JsonElement> Entrada(object o) =>
        JsonSerializer.SerializeToElement(o).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());

    [Fact]
    public async Task Ferramentas_lembrar_e_esquecer()
    {
        var ferramentas = new FerramentasEzio(new AcoesFalsas(), _memoria);
        Assert.Contains(ferramentas.Definicoes, d => d.Nome == "lembrar");

        Assert.False((await ferramentas.ExecutarAsync("lembrar", Entrada(new { fato = "Prefere respostas curtas." }))).Erro);
        Assert.Equal(["Prefere respostas curtas."], _memoria.Fatos());

        Assert.False((await ferramentas.ExecutarAsync("esquecer", Entrada(new { trecho = "curtas" }))).Erro);
        Assert.Empty(_memoria.Fatos());
        Assert.True((await ferramentas.ExecutarAsync("esquecer", Entrada(new { trecho = "curtas" }))).Erro);
    }

    [Fact]
    public async Task Sem_memoria_nao_ha_ferramentas_de_memoria()
    {
        var ferramentas = new FerramentasEzio(new AcoesFalsas());

        Assert.DoesNotContain(ferramentas.Definicoes, d => d.Nome is "lembrar" or "esquecer");
        Assert.True((await ferramentas.ExecutarAsync("lembrar", Entrada(new { fato = "x" }))).Erro);
    }

    // ---------- Memória na conversa ----------

    private sealed class EscutaRoteiro(params string[] frases) : IEscuta
    {
        private readonly Queue<string> _frases = new(frases);
        public Task PausarAsync() => Task.CompletedTask;
        public Task RetomarAsync() => Task.CompletedTask;
        public Task<ResultadoEscuta> OuvirLivreAsync(TimeSpan silencioInicial) =>
            Task.FromResult(_frases.Count > 0 ? ResultadoEscuta.DeFrase(_frases.Dequeue()) : ResultadoEscuta.Silencio);
    }

    private sealed class FalanteMudo : IFalante
    {
        public Task FalarAsync(string texto, TipoFala tipo) => Task.CompletedTask;
    }

    private sealed class CerebroQueResume(string resumo, bool resumoFalha = false) : ICerebro
    {
        public string? Contexto;
        public string? PedidoDeResumo;
        public string Nome => "Falso";
        public bool Configurado => true;

        public Task<RespostaCerebro> PerguntarAsync(string prompt)
        {
            PedidoDeResumo = prompt;
            return Task.FromResult(new RespostaCerebro(resumo, resumoFalha));
        }

        public Task<RespostaCerebro> ConversarAsync(IReadOnlyList<TurnoConversa> historico, string contexto, Action<string> aoTrecho, IFerramentas? ferramentas = null)
        {
            Contexto = contexto;
            aoTrecho("Claro.");
            return Task.FromResult(new RespostaCerebro("Claro.", false));
        }
    }

    private FakeTimeProvider Relogio()
    {
        var relogio = new FakeTimeProvider(new DateTimeOffset(2026, 12, 12, 16, 0, 0, TimeSpan.Zero));
        relogio.SetLocalTimeZone(TimeZoneInfo.Utc);
        return relogio;
    }

    [Fact]
    public async Task Conversa_usa_os_fatos_e_o_resumo_anterior_e_guarda_um_novo_resumo()
    {
        _memoria.Lembrar("Tem um gato chamado Pixel.");
        _memoria.GuardarResumo("Falamos do cardápio da semana.", new DateTimeOffset(2026, 12, 11, 20, 0, 0, TimeSpan.Zero));
        var cerebro = new CerebroQueResume("Falamos do Pixel.");
        var sessao = new SessaoConversa(cerebro, new EscutaRoteiro("como vai o Pixel?", "tchau"), new FalanteMudo(), Relogio(), memoria: _memoria);

        await sessao.ConversarAsync();

        Assert.Contains("- Tem um gato chamado Pixel.", cerebro.Contexto);
        Assert.Contains("Falamos do cardápio da semana.", cerebro.Contexto);
        Assert.Contains("Alex: como vai o Pixel?\nEzio: Claro.", cerebro.PedidoDeResumo);
        Assert.Equal("Falamos do Pixel.", _memoria.UltimaConversa()!.Value.Texto);
    }

    [Fact]
    public async Task Conversa_sem_resposta_ou_resumo_que_falha_mantem_o_resumo_anterior()
    {
        _memoria.GuardarResumo("Resumo antigo.", DateTimeOffset.Now);

        var semFala = new CerebroQueResume("novo");
        await new SessaoConversa(semFala, new EscutaRoteiro("tchau"), new FalanteMudo(), Relogio(), memoria: _memoria).ConversarAsync();
        Assert.Null(semFala.PedidoDeResumo);

        var falha = new CerebroQueResume("erro", resumoFalha: true);
        await new SessaoConversa(falha, new EscutaRoteiro("oi", "tchau"), new FalanteMudo(), Relogio(), memoria: _memoria).ConversarAsync();

        Assert.Equal("Resumo antigo.", _memoria.UltimaConversa()!.Value.Texto);
    }

    [Fact]
    public void Contexto_sem_memoria_tem_so_a_data()
    {
        var sessao = new SessaoConversa(new CerebroQueResume(""), new EscutaRoteiro(), new FalanteMudo(), Relogio());

        Assert.Equal("Hoje é sábado, 12 de dezembro de 2026, 16:00.", sessao.MontarContexto());
    }
}
