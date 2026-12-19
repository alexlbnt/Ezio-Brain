using Ezio.Contratos;
using EzioHost.Servicos;
using EzioHost.Voz;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace EzioHost.Testes;

public class SessaoConversaTestes
{
    private sealed class EscutaFalsa(params ResultadoEscuta[] roteiro) : IEscuta
    {
        private readonly Queue<ResultadoEscuta> _roteiro = new(roteiro);
        public int Pausas, Retomadas;
        public List<TimeSpan> Esperas = [];
        public ResultadoEscuta Transcricao = ResultadoEscuta.NaoEntendido;
        public int Transcricoes;

        public Task<ResultadoEscuta> TranscreverAsync(byte[] audio) { Transcricoes++; return Task.FromResult(Transcricao); }

        public Task PausarAsync() { Pausas++; return Task.CompletedTask; }
        public Task RetomarAsync() { Retomadas++; return Task.CompletedTask; }

        public Task<ResultadoEscuta> OuvirLivreAsync(TimeSpan silencioInicial)
        {
            Esperas.Add(silencioInicial);
            return Task.FromResult(_roteiro.Count > 0 ? _roteiro.Dequeue() : ResultadoEscuta.Silencio);
        }
    }

    private sealed class FalanteFalso : IFalante
    {
        public readonly List<(string Texto, TipoFala Tipo)> Falas = [];
        public readonly List<string> Preparadas = [];
        public Task FalarAsync(string texto, TipoFala tipo) { lock (Falas) Falas.Add((texto, tipo)); return Task.CompletedTask; }
        public void Preparar(string texto) { lock (Preparadas) Preparadas.Add(texto); }
        public Task BiparAsync() { lock (Falas) Falas.Add(("(bipe)", TipoFala.Confirmacao)); return Task.CompletedTask; }
    }

    /// <summary>Responde cada turno com os trechos da vez; guarda o histórico recebido.</summary>
    private sealed class CerebroRoteirizado(params (string[] Trechos, bool Falhou)[] respostas) : ICerebro
    {
        private readonly Queue<(string[] Trechos, bool Falhou)> _respostas = new(respostas);
        public readonly List<TurnoConversa[]> Historicos = [];
        public IFerramentas? FerramentasRecebidas;
        public string Nome => "Falso";
        public bool Configurado => true;
        public Task<RespostaCerebro> PerguntarAsync(string prompt) => throw new NotSupportedException();

        public Task<RespostaCerebro> ConversarAsync(IReadOnlyList<TurnoConversa> historico, string contexto, Action<string> aoTrecho, IFerramentas? ferramentas = null)
        {
            FerramentasRecebidas = ferramentas;
            Historicos.Add(historico.ToArray());
            var (trechos, falhou) = _respostas.Dequeue();
            if (falhou) return Task.FromResult(new RespostaCerebro("Erro de conexão.", true));
            foreach (var t in trechos) aoTrecho(t);
            return Task.FromResult(new RespostaCerebro(string.Concat(trechos).Trim(), false));
        }
    }

    private static (SessaoConversa, FalanteFalso) Montar(ICerebro cerebro, IEscuta escuta)
    {
        var falante = new FalanteFalso();
        return (new SessaoConversa(cerebro, escuta, falante, new FakeTimeProvider()), falante);
    }

    [Fact]
    public async Task Conversa_completa_ate_a_despedida()
    {
        var escuta = new EscutaFalsa(ResultadoEscuta.DeFrase("que calor hoje"), ResultadoEscuta.DeFrase("tchau Ezio"));
        var cerebro = new CerebroRoteirizado((["Trinta e dois graus em Goiânia, Alex. ", "Beba água."], false));
        var (sessao, falante) = Montar(cerebro, escuta);
        var ouvidas = new List<string>();
        sessao.AoOuvirFrase = ouvidas.Add;

        await sessao.ConversarAsync();

        Assert.Equal(
            [
                ("Pode falar.", TipoFala.Confirmacao),
                ("Trinta e dois graus em Goiânia, Alex.", TipoFala.Resposta),
                ("Beba água.", TipoFala.Continuacao),
                ("Até mais, Alex.", TipoFala.Resposta),
            ],
            falante.Falas);
        Assert.Equal(["que calor hoje", "tchau Ezio"], ouvidas);
        Assert.Equal(["Trinta e dois graus em Goiânia, Alex.", "Beba água."], falante.Preparadas);
        Assert.Equal((1, 1), (escuta.Pausas, escuta.Retomadas));
        Assert.All(escuta.Esperas, e => Assert.Equal(SessaoConversa.EsperaPorFala, e));
        Assert.False(sessao.Ativa);
    }

    [Fact]
    public async Task Pede_para_repetir_quando_nao_entende_e_segue_a_conversa()
    {
        var cerebro = new CerebroRoteirizado((["Oi, Alex."], false));
        var (sessao, falante) = Montar(cerebro, new EscutaFalsa(
            ResultadoEscuta.NaoEntendido, ResultadoEscuta.DeFrase("oi Ezio"), ResultadoEscuta.DeFrase("tchau")));

        await sessao.ConversarAsync();

        Assert.Equal(["Pode falar.", "Não entendi. Pode repetir?", "Oi, Alex.", "Até mais, Alex."], falante.Falas.Select(f => f.Texto));
    }

    [Fact]
    public async Task Desiste_depois_de_nao_entender_varias_vezes_seguidas()
    {
        var roteiro = Enumerable.Repeat(ResultadoEscuta.NaoEntendido, SessaoConversa.MaxNaoEntendidos).ToArray();
        var (sessao, falante) = Montar(new CerebroRoteirizado(), new EscutaFalsa(roteiro));

        await sessao.ConversarAsync();

        Assert.Equal(SessaoConversa.MaxNaoEntendidos - 1, falante.Falas.Count(f => f.Texto == "Não entendi. Pode repetir?"));
        Assert.StartsWith("Não estou conseguindo", falante.Falas[^1].Texto);
    }

    [Fact]
    public async Task Etiqueta_de_emocao_muda_o_rosto_e_nao_e_falada()
    {
        var cerebro = new CerebroRoteirizado((["[fel", "iz] Que ótimo, ", "senhor!"], false));
        var escuta = new EscutaFalsa() { Transcricao = ResultadoEscuta.DeFrase("Ezio, passei na prova") };
        var falante = new FalanteFalso();
        var sessao = new SessaoConversa(cerebro, escuta, falante, new FakeTimeProvider());
        var emocoes = new List<Humor?>();
        sessao.AoSentir = emocoes.Add;

        await sessao.ConversarPeloNomeAsync([1]);

        Assert.Equal(["Que ótimo, senhor!"], falante.Falas.Select(f => f.Texto));
        Assert.Equal([Humor.Feliz], emocoes);
    }

    // ---------- Chamado pelo nome ----------

    [Fact]
    public async Task Pedido_dito_junto_com_o_nome_e_respondido_sem_bipe_nem_pode_falar()
    {
        var cerebro = new CerebroRoteirizado((["São duas da tarde, senhor."], false));
        var escuta = new EscutaFalsa() { Transcricao = ResultadoEscuta.DeFrase("Ézio, que horas são?") };
        var falante = new FalanteFalso();
        var sessao = new SessaoConversa(cerebro, escuta, falante, new FakeTimeProvider());

        await sessao.ConversarPeloNomeAsync([1, 2, 3]);

        Assert.Equal("Que horas são?", cerebro.Historicos[0][0].Texto);
        Assert.Equal(["São duas da tarde, senhor."], falante.Falas.Select(f => f.Texto)); // silêncio depois: encerra calado
        Assert.Equal([SessaoConversa.JanelaContinuacao], escuta.Esperas);
    }

    [Fact]
    public async Task So_o_nome_bipa_e_ouve_o_pedido()
    {
        var cerebro = new CerebroRoteirizado((["Na agenda, nada hoje."], false));
        var escuta = new EscutaFalsa(ResultadoEscuta.DeFrase("o que tenho hoje"));
        var falante = new FalanteFalso();

        await new SessaoConversa(cerebro, escuta, falante, new FakeTimeProvider()).ConversarPeloNomeAsync(null);

        Assert.Equal(0, escuta.Transcricoes);
        Assert.Equal(["(bipe)", "Na agenda, nada hoje."], falante.Falas.Select(f => f.Texto));
    }

    [Fact]
    public async Task Janela_de_continuacao_segue_a_conversa_sem_o_nome()
    {
        var cerebro = new CerebroRoteirizado((["Primeira."], false), (["Segunda."], false));
        var escuta = new EscutaFalsa(ResultadoEscuta.DeFrase("e amanhã?")) { Transcricao = ResultadoEscuta.DeFrase("Ezio o que tenho hoje") };

        await new SessaoConversa(cerebro, escuta, new FalanteFalso(), new FakeTimeProvider()).ConversarPeloNomeAsync([1]);

        Assert.Equal(2, cerebro.Historicos.Count);
        Assert.Equal(["O que tenho hoje", "Primeira.", "e amanhã?"], cerebro.Historicos[1].Select(t => t.Texto));
    }

    [Fact]
    public async Task Pedido_gravado_que_nao_se_entende_vira_bipe_e_escuta()
    {
        var escuta = new EscutaFalsa(); // transcrição falha e depois silêncio: provável falso alarme
        var falante = new FalanteFalso();

        await new SessaoConversa(new CerebroRoteirizado(), escuta, falante, new FakeTimeProvider()).ConversarPeloNomeAsync([1]);

        Assert.Equal(["(bipe)"], falante.Falas.Select(f => f.Texto));
    }

    [Theory]
    [InlineData("Ezio, que horas são?", "Que horas são?")]
    [InlineData("Ecio o que eu tenho amanhã?", "O que eu tenho amanhã?")]
    [InlineData("ézio: toca música", "Toca música")]
    [InlineData("Hezio abre o Spotify", "Abre o Spotify")]
    [InlineData("Décimo que horas são?", "Que horas são?")]
    [InlineData("Ezio.", "")]
    [InlineData("Que horas são?", "Que horas são?")]
    [InlineData("Ezequiel vem hoje?", "Ezequiel vem hoje?")]
    public void Tira_o_nome_do_comeco_do_pedido(string texto, string esperado)
    {
        Assert.Equal(esperado, Chamado.SemONome(texto));
    }

    [Theory]
    [InlineData(true, null, "")]                                    // só o nome: bipa sem o Azure
    [InlineData(true, "Brasil. Que horas são?", "")]               // nome não confirmado: bipa, não executa
    [InlineData(true, "Ezio. Que horas são?", "Que horas são?")]
    [InlineData(false, "Brasil. Que horas são?", null)]
    [InlineData(true, "Flexio o que tenho amanhã?", "O que tenho amanhã?")]
    [InlineData(true, "Presio quais as minhas?", "Quais as minhas?")]
    [InlineData(false, "Flexio o que tenho amanhã?", null)]
    [InlineData(true, "Colégio amanhã cedo", "")]
    public void So_o_nome_ouvido_pelo_Windows_basta_para_bipar(bool soONome, string? transcricao, string? pedido)
    {
        Assert.Equal(pedido, Chamado.Resolver(soONome, transcricao)?.Pedido);
    }

    [Fact]
    public async Task So_o_nome_no_meio_da_conversa_bipa_e_nao_vai_ao_Claude()
    {
        var cerebro = new CerebroRoteirizado((["Primeira."], false), (["Segunda."], false));
        var falante = new FalanteFalso();
        var escuta = new EscutaFalsa(ResultadoEscuta.DeFrase("Régio."), ResultadoEscuta.DeFrase("toca música"));

        await new SessaoConversa(cerebro, escuta, falante, new FakeTimeProvider()).ConversarPeloNomeAsync(null, "Que horas são?");

        Assert.Equal(["Primeira.", "(bipe)", "Segunda."], falante.Falas.Select(f => f.Texto));
        Assert.Equal(2, cerebro.Historicos.Count);
    }

    [Fact]
    public async Task Sem_mais_fala_depois_do_nome_nao_ha_continuacao()
    {
        Assert.False(await Continuacao.EsperarAsync(() => false, TimeSpan.FromMilliseconds(60), TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Pedido_depois_de_uma_pausa_e_esperado_ate_o_fim()
    {
        int consultas = 0;
        Assert.True(await Continuacao.EsperarAsync(() => ++consultas is > 3 and < 8, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10)));
        Assert.Equal(8, consultas);
    }

    [Fact]
    public async Task Depois_de_uma_pergunta_espera_mais_pela_resposta()
    {
        var escuta = new EscutaFalsa();
        await new SessaoConversa(new CerebroRoteirizado((["Marco às três. Confirma?"], false)), escuta, new FalanteFalso(), new FakeTimeProvider())
            .ConversarPeloNomeAsync(null, "Marca dentista");
        Assert.Equal([SessaoConversa.JanelaDepoisDePergunta], escuta.Esperas);
    }

    [Fact]
    public async Task Pedido_ja_conferido_nao_e_transcrito_de_novo()
    {
        var cerebro = new CerebroRoteirizado((["São duas da tarde."], false));
        var escuta = new EscutaFalsa();

        await new SessaoConversa(cerebro, escuta, new FalanteFalso(), new FakeTimeProvider()).ConversarPeloNomeAsync(null, "Que horas são?");

        Assert.Equal("Que horas são?", cerebro.Historicos[0][0].Texto);
        Assert.Equal(0, escuta.Transcricoes);
    }

    [Theory]
    [InlineData("Ezio, que horas são?", null, "Que horas são?")]
    [InlineData("Ézio.", null, "")]
    [InlineData("Ezio, clima.", "clima", "Clima.")]
    [InlineData("Acorda, Ézio!", "acordar", "Acorda, Ézio!")]
    public void Conferencia_aceita_quem_chamou_o_Ezio(string transcricao, string? comando, string pedido)
    {
        Assert.Equal((comando, pedido), Chamado.Conferir(transcricao));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Que horas são?")]
    [InlineData("Ezequiel vem hoje?")]
    [InlineData("Falei com o Ezio ontem.")]
    public void Conferencia_recusa_o_que_nao_era_com_o_Ezio(string? transcricao)
    {
        Assert.Null(Chamado.Conferir(transcricao));
    }

    [Fact]
    public async Task Repassa_as_ferramentas_ao_cerebro()
    {
        var cerebro = new CerebroRoteirizado((["Feito."], false));
        var ferramentas = new FerramentasEzio(new AcoesFalsas());
        var sessao = new SessaoConversa(cerebro, new EscutaFalsa(ResultadoEscuta.DeFrase("próxima música"), ResultadoEscuta.DeFrase("tchau")),
            new FalanteFalso(), new FakeTimeProvider(), ferramentas);

        await sessao.ConversarAsync();

        Assert.Same(ferramentas, cerebro.FerramentasRecebidas);
    }

    [Fact]
    public async Task Historico_alterna_e_cresce_a_cada_turno()
    {
        var escuta = new EscutaFalsa(ResultadoEscuta.DeFrase("oi"), ResultadoEscuta.DeFrase("e você?"), ResultadoEscuta.DeFrase("tchau"));
        var cerebro = new CerebroRoteirizado((["Olá, Alex."], false), (["Tudo em ordem por aqui."], false));
        var (sessao, _) = Montar(cerebro, escuta);

        await sessao.ConversarAsync();

        Assert.Equal([new TurnoConversa(true, "oi")], cerebro.Historicos[0]);
        Assert.Equal(
            [new TurnoConversa(true, "oi"), new TurnoConversa(false, "Olá, Alex."), new TurnoConversa(true, "e você?")],
            cerebro.Historicos[1]);
    }

    [Fact]
    public async Task Silencio_encerra_e_retoma_os_comandos()
    {
        var escuta = new EscutaFalsa(ResultadoEscuta.Silencio);
        var (sessao, falante) = Montar(new CerebroRoteirizado(), escuta);

        await sessao.ConversarAsync();

        Assert.Equal(TipoFala.Confirmacao, falante.Falas[^1].Tipo);
        Assert.Equal((1, 1), (escuta.Pausas, escuta.Retomadas));
    }

    [Fact]
    public async Task Erro_do_microfone_e_falado_e_encerra()
    {
        var escuta = new EscutaFalsa(ResultadoEscuta.Falha("Ligue o reconhecimento online."));
        var (sessao, falante) = Montar(new CerebroRoteirizado(), escuta);
        int erros = 0;
        sessao.AoErro = () => erros++;

        await sessao.ConversarAsync();

        Assert.Equal(("Ligue o reconhecimento online.", TipoFala.Resposta), falante.Falas[^1]);
        Assert.Equal(1, erros);
    }

    [Fact]
    public async Task Falha_do_cerebro_nao_entra_no_historico()
    {
        var escuta = new EscutaFalsa(ResultadoEscuta.DeFrase("primeira"), ResultadoEscuta.DeFrase("segunda"), ResultadoEscuta.DeFrase("tchau"));
        var cerebro = new CerebroRoteirizado(([], true), (["Agora foi."], false));
        var (sessao, falante) = Montar(cerebro, escuta);

        await sessao.ConversarAsync();

        Assert.Contains(("Erro de conexão.", TipoFala.Resposta), falante.Falas);
        Assert.Equal([new TurnoConversa(true, "segunda")], cerebro.Historicos[1]);
    }

    [Fact]
    public async Task Duas_falhas_seguidas_encerram()
    {
        var escuta = new EscutaFalsa(ResultadoEscuta.DeFrase("um"), ResultadoEscuta.DeFrase("dois"), ResultadoEscuta.DeFrase("três"));
        var cerebro = new CerebroRoteirizado(([], true), ([], true));
        var (sessao, _) = Montar(cerebro, escuta);

        await sessao.ConversarAsync();

        Assert.Equal(2, cerebro.Historicos.Count);
    }

    [Fact]
    public async Task Historico_longo_e_aparado_pelo_inicio()
    {
        int turnos = SessaoConversa.MaxTurnos; // falas do Alex: o histórico passaria do limite
        var frases = Enumerable.Range(1, turnos).Select(i => ResultadoEscuta.DeFrase($"pergunta {i}")).Append(ResultadoEscuta.DeFrase("tchau")).ToArray();
        var respostas = Enumerable.Range(1, turnos).Select(i => (new[] { $"resposta {i}" }, false)).ToArray();
        var cerebro = new CerebroRoteirizado(respostas);
        var (sessao, _) = Montar(cerebro, new EscutaFalsa(frases));

        await sessao.ConversarAsync();

        var ultimo = cerebro.Historicos[^1];
        Assert.True(ultimo.Length <= SessaoConversa.MaxTurnos + 1);
        Assert.True(ultimo[0].DoUsuario);
        Assert.Equal($"pergunta {turnos}", ultimo[^1].Texto);
    }
}

public class SeparadorFrasesTestes
{
    [Fact]
    public void Entrega_a_frase_quando_a_pontuacao_e_seguida_de_espaco()
    {
        var s = new SeparadorFrases();

        Assert.Empty(s.Acrescentar("Hoje faz trinta e dois graus em Goiânia"));
        Assert.Empty(s.Acrescentar(".")); // ainda pode ser "32.5"
        Assert.Equal(["Hoje faz trinta e dois graus em Goiânia."], s.Acrescentar(" Beba"));
        Assert.Equal("Beba", s.Finalizar());
    }

    [Fact]
    public void Frase_curta_espera_a_proxima()
    {
        var s = new SeparadorFrases();

        Assert.Equal(["Claro. Vou te explicar como funciona isso."], s.Acrescentar("Claro. Vou te explicar como funciona isso. "));
    }

    [Fact]
    public void Numero_decimal_nao_quebra_a_frase()
    {
        var s = new SeparadorFrases();

        Assert.Empty(s.Acrescentar("A versão 3.5 do sistema saiu ontem"));
        Assert.Equal("A versão 3.5 do sistema saiu ontem", s.Finalizar());
    }

    [Fact]
    public void Finalizar_sem_resto_devolve_null()
    {
        var s = new SeparadorFrases();
        s.Acrescentar("Uma frase comprida o bastante para sair sozinha. ");

        Assert.Null(s.Finalizar());
    }
}

public class DespedidaTestes
{
    [Theory]
    [InlineData("tchau Ezio")]
    [InlineData("Tchau.")]
    [InlineData("valeu, até mais")]
    [InlineData("pode parar")]
    [InlineData("era só isso, obrigado")]
    [InlineData("encerrar conversa")]
    public void Reconhece_despedidas(string frase) => Assert.True(Despedida.Eh(frase));

    [Theory]
    [InlineData("como se diz tchau em inglês e em francês")]
    [InlineData("até mais tarde eu preciso sair para o mercado")]
    [InlineData("que horas são")]
    [InlineData("")]
    public void Nao_confunde_com_conversa(string frase) => Assert.False(Despedida.Eh(frase));
}
