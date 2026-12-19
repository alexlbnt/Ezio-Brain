using System.Net;
using System.Text;
using System.Text.Json;
using EzioHost.Servicos;
using EzioHost.Servicos.Google;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace EzioHost.Testes;

public sealed class GoogleTestes : IDisposable
{
    private static readonly TimeZoneInfo Brasilia = TimeZoneInfo.CreateCustomTimeZone("BRT", TimeSpan.FromHours(-3), "BRT", "BRT");
    private static readonly TimeSpan Fuso = TimeSpan.FromHours(-3);
    private readonly FakeTimeProvider _relogio = new(new DateTimeOffset(2026, 12, 19, 14, 0, 0, Fuso)); // sábado
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "ezio-google-" + Guid.NewGuid().ToString("N"));
    private readonly GoogleFalso _google = new();
    private readonly FerramentasAgenda _f;
    private int _mudancas;

    public GoogleTestes()
    {
        _relogio.SetLocalTimeZone(Brasilia);
        _f = new FerramentasAgenda(_google, _google, _google, _relogio, () => { _mudancas++; return Task.CompletedTask; });
    }

    public void Dispose() { if (Directory.Exists(_pasta)) Directory.Delete(_pasta, true); }

    internal sealed class GoogleFalso : IAcessoGoogle, IAgenda, ITarefas
    {
        public bool Conectado { get; set; } = true;
        public Task<bool> ConectarAsync() => Task.FromResult(true);
        public readonly List<string> Feitas = [];
        public List<Compromisso> Compromissos = [];
        public List<Tarefa> Tarefas = [];
        public (DateTimeOffset De, DateTimeOffset Ate) Pedido;
        public DadosCompromisso? Dados;
        public Task<IReadOnlyList<Compromisso>> ListarAsync(DateTimeOffset de, DateTimeOffset ate)
        {
            Pedido = (de, ate);
            return Task.FromResult<IReadOnlyList<Compromisso>>(Compromissos.Where(c => c.Inicio < ate && c.Fim > de).ToList());
        }
        public Task CriarAsync(DadosCompromisso d) { Dados = d; Feitas.Add("criar"); return Task.CompletedTask; }
        public Task AlterarAsync(string id, DadosCompromisso d) { Dados = d; Feitas.Add("alterar:" + id); return Task.CompletedTask; }
        public Task CancelarAsync(string id) { Feitas.Add("cancelar:" + id); return Task.CompletedTask; }
        public Task<IReadOnlyList<Tarefa>> PendentesAsync() => Task.FromResult<IReadOnlyList<Tarefa>>(Tarefas);
        public Task CriarAsync(string titulo, DateOnly? prazo, string? notas) { Feitas.Add($"tarefa:{titulo}:{prazo:yyyy-MM-dd}"); return Task.CompletedTask; }
        public Task ConcluirAsync(string id) { Feitas.Add("concluir:" + id); return Task.CompletedTask; }
    }

    private Task<ResultadoFerramenta> Pedir(string nome, object? entrada = null) => _f.ExecutarAsync(nome,
        JsonSerializer.SerializeToElement(entrada ?? new { }).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone()));

    private static DateTimeOffset Em(int dia, int hora, int minuto = 0) => new(2026, 12, dia, hora, minuto, 0, Fuso);
    private static string Codigo(string texto) => texto[1..texto.IndexOf(']')];

    [Fact]
    public async Task Marcar_so_acontece_depois_de_o_Alex_falar_de_novo()
    {
        _f.AoNovaFala();
        var proposta = await Pedir("criar_evento", new { titulo = "Dentista", inicio = "2026-12-22T15:00" });
        Assert.Contains("Dentista, terça-feira, 22 de dezembro de 2026, das 15:00 às 16:00", proposta.Texto);

        Assert.True((await Pedir("confirmar_alteracao")).Erro); // o modelo não pode confirmar por conta própria
        Assert.Empty(_google.Feitas);

        _f.AoNovaFala();
        Assert.False((await Pedir("confirmar_alteracao")).Erro);
        Assert.Equal(["criar"], _google.Feitas);
        Assert.Equal(Em(22, 15), _google.Dados!.Inicio);
        Assert.Equal(1, _mudancas);

        Assert.True((await Pedir("confirmar_alteracao")).Erro); // e não marca em dobro
        Assert.Single(_google.Feitas);
    }

    [Fact]
    public async Task Proposta_velha_nao_pode_ser_confirmada()
    {
        await Pedir("criar_tarefa", new { titulo = "Boleto", prazo = "2026-12-20" });
        _f.AoNovaFala(); // ele corrigiu, e o modelo só falou, sem refazer a proposta
        Assert.Contains("Boleto", _f.Situacao());
        _f.AoNovaFala();
        Assert.Null(_f.Situacao());

        Assert.True((await Pedir("confirmar_alteracao")).Erro);
        Assert.Empty(_google.Feitas);
    }

    [Theory]
    [InlineData("2025-12-22T15:00")] // ano errado: erro comum do modelo
    [InlineData("2026-12-19T10:00")]
    [InlineData("terça às 15h")]
    public async Task Data_passada_ou_invalida_nao_vira_proposta(string inicio)
    {
        Assert.True((await Pedir("criar_evento", new { titulo = "X", inicio })).Erro);
        _f.AoNovaFala();
        Assert.True((await Pedir("confirmar_alteracao")).Erro);
    }

    [Fact]
    public async Task Avisa_quando_o_horario_ja_esta_ocupado()
    {
        _google.Compromissos = [new("a", "Reunião", Em(22, 15, 30), Em(22, 16, 30))];
        Assert.Contains("já há Reunião", (await Pedir("criar_evento", new { titulo = "Dentista", inicio = "2026-12-22T15:00" })).Texto);
        Assert.DoesNotContain("já há", (await Pedir("criar_evento", new { titulo = "Dentista", inicio = "2026-12-22T09:00" })).Texto);
    }

    [Fact]
    public async Task Mudar_a_hora_mantem_a_duracao()
    {
        _google.Compromissos = [new("id-longo", "Reunião", Em(21, 14), Em(21, 14, 30))];
        string codigo = Codigo((await Pedir("ver_agenda", new { de = "2026-12-21" })).Texto);
        Assert.Equal((Em(21, 0), Em(22, 0)), _google.Pedido);

        await Pedir("alterar_evento", new { qual = codigo, inicio = "2026-12-21T10:00" });
        _f.AoNovaFala();
        await Pedir("confirmar_alteracao");

        Assert.Equal(["alterar:id-longo"], _google.Feitas);
        Assert.Equal((Em(21, 10), Em(21, 10, 30)), (_google.Dados!.Inicio!.Value, _google.Dados.Fim!.Value));
    }

    [Fact]
    public async Task Cancelar_e_concluir_exigem_um_item_que_existe()
    {
        Assert.True((await Pedir("cancelar_evento", new { qual = "academia" })).Erro);
        Assert.True((await Pedir("concluir_tarefa", new { qual = "boleto" })).Erro);

        _google.Tarefas = [new("t-google", "Pagar o boleto", new DateOnly(2026, 12, 20))];
        string codigo = Codigo((await Pedir("ver_tarefas")).Texto);
        await Pedir("concluir_tarefa", new { qual = codigo });
        _f.AoNovaFala();
        await Pedir("confirmar_alteracao");
        Assert.Equal(["concluir:t-google"], _google.Feitas);
    }

    [Fact]
    public async Task Acha_o_compromisso_pelas_palavras_do_Alex()
    {
        _google.Compromissos = [new("a", "Reunião com a equipe", Em(21, 14), Em(21, 15)), new("b", "Reunião com o João", Em(22, 9), Em(22, 10)), new("c", "Almoço", Em(21, 12), Em(21, 13))];

        Assert.StartsWith("PROPOSTA", (await Pedir("cancelar_evento", new { qual = "a reuniao", dia = "2026-12-21" })).Texto);
        var ambiguo = await Pedir("cancelar_evento", new { qual = "reunião" });
        Assert.True(ambiguo.Erro);
        Assert.Contains("João", ambiguo.Texto);
        Assert.DoesNotContain("Almoço", ambiguo.Texto);
        Assert.Contains("Não achei", (await Pedir("cancelar_evento", new { qual = "dentista" })).Texto);
    }

    [Fact]
    public async Task Um_pedido_que_falha_descarta_a_proposta_anterior()
    {
        await Pedir("criar_tarefa", new { titulo = "Boleto" });
        _f.AoNovaFala();
        await Pedir("cancelar_evento", new { qual = "não existe" });
        _f.AoNovaFala();
        Assert.True((await Pedir("confirmar_alteracao")).Erro); // o "sim" agora seria sobre outra coisa
        Assert.Empty(_google.Feitas);
    }

    [Fact]
    public async Task Um_sim_vale_para_tudo_o_que_foi_proposto_na_mesma_fala()
    {
        _google.Tarefas = [new("1", "Nota do ENEM"), new("2", "Att Fabrício")];
        _f.AoNovaFala();
        await Pedir("concluir_tarefa", new { qual = "ENEM" });
        await Pedir("concluir_tarefa", new { qual = "Fabricio" });
        await Pedir("concluir_tarefa", new { qual = "ENEM" }); // repetida: não conclui duas vezes
        Assert.True((await Pedir("confirmar_alteracao")).Erro);

        _f.AoNovaFala();
        Assert.False((await Pedir("confirmar_alteracao")).Erro);
        Assert.Equal(["concluir:1", "concluir:2"], _google.Feitas.Order());
    }

    [Fact]
    public async Task Corrigir_numa_fala_nova_troca_a_proposta()
    {
        _f.AoNovaFala();
        await Pedir("criar_evento", new { titulo = "Dentista", inicio = "2026-12-22T15:00" });
        _f.AoNovaFala();
        await Pedir("criar_evento", new { titulo = "Consulta no dentista", inicio = "2026-12-22T16:00" });
        _f.AoNovaFala();
        await Pedir("confirmar_alteracao");
        Assert.Equal(["criar"], _google.Feitas);
        Assert.Equal(Em(22, 16), _google.Dados!.Inicio);
    }

    [Fact]
    public async Task Refazer_a_mesma_proposta_no_sim_nao_pede_outra_confirmacao()
    {
        object estudos = new { titulo = "Estudos", inicio = "2026-12-20T16:00" };
        _f.AoNovaFala();
        await Pedir("criar_evento", estudos);
        _f.AoNovaFala();
        await Pedir("criar_evento", estudos);
        Assert.False((await Pedir("confirmar_alteracao")).Erro);
        Assert.Equal(["criar"], _google.Feitas);

        await Pedir("criar_evento", estudos); // já feito: um segundo pedido na mesma fala precisa de outro sim
        Assert.True((await Pedir("confirmar_alteracao")).Erro);
        Assert.Equal(["criar"], _google.Feitas);
    }

    [Fact]
    public async Task Refazer_com_outro_horario_exige_um_novo_sim()
    {
        _f.AoNovaFala();
        await Pedir("criar_evento", new { titulo = "Estudos", inicio = "2026-12-20T15:00" });
        _f.AoNovaFala();
        await Pedir("criar_evento", new { titulo = "Estudos", inicio = "2026-12-20T16:00" });
        Assert.True((await Pedir("confirmar_alteracao")).Erro);
        Assert.Empty(_google.Feitas);
    }

    [Fact]
    public async Task Sem_conta_conectada_orienta_a_conectar()
    {
        _google.Conectado = false;
        var r = await Pedir("ver_agenda", new { de = "2026-12-21" });
        Assert.True(r.Erro);
        Assert.Contains("conectar_google", r.Texto);
    }

    [Fact]
    public async Task O_dia_entra_no_contexto_e_some_quando_vira_a_data()
    {
        _google.Compromissos = [new("a", "Academia", Em(19, 18), Em(19, 19), Local: "Centro")];
        _google.Tarefas = [new("1", "Boleto", new DateOnly(2026, 12, 18)), new("2", "Relatório", new DateOnly(2026, 12, 30))];
        var dia = new AgendaDoDia(_google, _google, _google, _relogio);
        await dia.AtualizarAsync();

        string texto = dia.Texto();
        Assert.Contains("18:00 às 19:00 Academia (Centro)", texto);
        Assert.Contains("Boleto (atrasada, era 18/12)", texto);
        Assert.DoesNotContain("Relatório", texto);
        Assert.Contains("terça-feira 2026-12-22", texto);

        _relogio.Advance(TimeSpan.FromDays(1));
        Assert.DoesNotContain("Academia", dia.Texto());
    }

    // ---------- APIs do Google ----------

    private sealed class Servidor(params (HttpStatusCode Status, string Corpo)[] respostas) : HttpMessageHandler
    {
        public readonly List<(string Pedido, string Corpo)> Pedidos = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage p, CancellationToken c)
        {
            Pedidos.Add(($"{p.Method} {p.RequestUri}", p.Content == null ? "" : await p.Content.ReadAsStringAsync(c)));
            var (status, corpo) = respostas[Math.Min(Pedidos.Count, respostas.Length) - 1];
            return new HttpResponseMessage(status) { Content = new StringContent(corpo, Encoding.UTF8, "application/json") };
        }
    }

    private static ApiGoogle Api(Servidor s) => new(new HttpClient(s), _ => Task.FromResult("token"));

    [Fact]
    public async Task Le_eventos_com_hora_de_dia_inteiro_e_ignora_cancelados()
    {
        var s = new Servidor((HttpStatusCode.OK, """
            {"items":[
              {"id":"1","status":"confirmed","summary":"Natal","start":{"date":"2026-12-25"},"end":{"date":"2026-12-26"}},
              {"id":"2","status":"cancelled"},
              {"id":"3","summary":"Call","location":"Meet","start":{"dateTime":"2026-12-25T13:00:00Z"},"end":{"dateTime":"2026-12-25T14:00:00Z"},
               "reminders":{"useDefault":false,"overrides":[{"method":"email","minutes":0},{"method":"popup","minutes":30},{"method":"popup","minutes":5}]}}]}
            """));
        var lista = await new AgendaGoogle(Api(s), _relogio).ListarAsync(Em(25, 0), Em(26, 0));

        Assert.Equal([new("1", "Natal", Em(25, 0), Em(26, 0), true), new("3", "Call", Em(25, 10), Em(25, 11), false, "Meet", 5)], lista);
        Assert.Contains("timeMin=2026-12-25T00%3A00%3A00-03%3A00", s.Pedidos[0].Pedido.Replace(":00:00", "%3A00%3A00"));
    }

    [Fact]
    public async Task Alterar_manda_so_o_que_mudou()
    {
        var s = new Servidor((HttpStatusCode.OK, "{}"));
        await new AgendaGoogle(Api(s), _relogio).AlterarAsync("abc", new DadosCompromisso(Titulo: "Novo"));
        Assert.StartsWith("PATCH", s.Pedidos[0].Pedido);
        Assert.Equal("""{"summary":"Novo"}""", s.Pedidos[0].Corpo);
    }

    [Fact]
    public async Task Prazo_da_tarefa_nao_anda_um_dia_por_causa_do_fuso()
    {
        var s = new Servidor((HttpStatusCode.OK, """{"items":[{"id":"1","title":"Boleto","due":"2026-12-20T00:00:00.000Z"}]}"""));
        var tarefas = new TarefasGoogle(Api(s));
        Assert.Equal(new DateOnly(2026, 12, 20), (await tarefas.PendentesAsync())[0].Prazo);
        await tarefas.CriarAsync("X", new DateOnly(2026, 12, 20), null);
        Assert.Contains("2026-12-20T00:00:00.000Z", s.Pedidos[1].Corpo);
    }

    [Fact]
    public async Task Token_recusado_e_renovado_uma_vez()
    {
        var s = new Servidor((HttpStatusCode.Unauthorized, "{}"), (HttpStatusCode.OK, "{}"));
        var renovacoes = new List<bool>();
        await new ApiGoogle(new HttpClient(s), r => { renovacoes.Add(r); return Task.FromResult("t"); }).EnviarAsync(HttpMethod.Get, "https://exemplo.test/");
        Assert.Equal([false, true], renovacoes);
    }

    // ---------- Autorização ----------

    private AcessoGoogle Acesso(Servidor s, Action<string>? navegador = null) =>
        new(new HttpClient(s), "cliente", "segredo", _pasta, _relogio, navegador ?? (_ => { }));

    private static string TokenOk(string escopos) =>
        JsonSerializer.Serialize(new { access_token = "acesso", refresh_token = "renovacao-secreta", expires_in = 3600, scope = escopos });

    // Faz o papel do navegador: lê a URL de autorização e volta ao Ezio com o código.
    private static void Autorizar(string url, string? estado = null)
    {
        var q = System.Web.HttpUtility.ParseQueryString(new Uri(url).Query);
        _ = Task.Run(async () =>
        {
            using var http = new HttpClient();
            if (estado != null) Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"{q["redirect_uri"]}?code=falso&state={estado}")).StatusCode);
            await http.GetAsync($"{q["redirect_uri"]}?code=abc&state={q["state"]}");
        });
    }

    [Fact]
    public async Task Conecta_e_guarda_o_acesso_criptografado()
    {
        var s = new Servidor((HttpStatusCode.OK, TokenOk(string.Join(' ', AcessoGoogle.Escopos))));
        Assert.True(await Acesso(s, url => Autorizar(url, "outro-estado")).ConectarAsync());

        Assert.Contains("code=abc", s.Pedidos[0].Corpo);
        Assert.Contains("code_verifier=", s.Pedidos[0].Corpo);
        Assert.DoesNotContain("renovacao-secreta", Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(_pasta, "google.dat"))));
        Assert.True(Acesso(s).Conectado); // sobrevive a um reinício
    }

    [Fact]
    public async Task Permissao_desmarcada_nao_conecta()
    {
        var s = new Servidor((HttpStatusCode.OK, TokenOk(AcessoGoogle.Escopos[0])));
        var acesso = Acesso(s, url => Autorizar(url));
        Assert.False(await acesso.ConectarAsync());
        Assert.False(acesso.Conectado);
    }

    [Theory]
    [InlineData("invalid_grant")]
    [InlineData("unauthorized_client")] // a chave do aplicativo foi trocada
    public async Task Autorizacao_que_nao_vale_mais_desconecta(string erro)
    {
        var s = new Servidor((HttpStatusCode.OK, TokenOk(string.Join(' ', AcessoGoogle.Escopos))), (HttpStatusCode.BadRequest, $$"""{"error":"{{erro}}"}"""));
        var acesso = Acesso(s, url => Autorizar(url));
        await acesso.ConectarAsync();
        Assert.Equal("acesso", await acesso.TokenAsync()); // ainda válido: não pede outro
        _relogio.Advance(TimeSpan.FromHours(2));
        await Assert.ThrowsAsync<FalhaGoogleException>(() => acesso.TokenAsync());
        Assert.False(acesso.Conectado);
        Assert.False(File.Exists(Path.Combine(_pasta, "google.dat")));
    }
}
