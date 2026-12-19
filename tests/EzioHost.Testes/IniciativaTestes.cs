using EzioHost.Servicos;
using EzioHost.Servicos.Google;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace EzioHost.Testes;

public sealed class IniciativaTestes : IDisposable
{
    private static readonly TimeSpan Fuso = TimeSpan.FromHours(-3);
    private readonly FakeTimeProvider _relogio = new(Utc(8, 0));
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "ezio-iniciativa-" + Guid.NewGuid().ToString("N"));
    private readonly GoogleTestes.GoogleFalso _google = new();
    private readonly AgendaDoDia _agenda;
    private readonly List<string> _falas = [];
    private bool _ocupado;

    public IniciativaTestes()
    {
        _relogio.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("BRT", Fuso, "BRT", "BRT"));
        _agenda = new AgendaDoDia(_google, _google, _google, _relogio);
    }

    public void Dispose() { if (Directory.Exists(_pasta)) Directory.Delete(_pasta, true); }

    // Em UTC: o FakeTimeProvider soma o fuso por cima do que recebe.
    private static DateTimeOffset Utc(int hora, int minuto, int dia = 19) => Em(hora, minuto, dia).ToUniversalTime();
    private static DateTimeOffset Em(int hora, int minuto, int dia = 19) => new(2026, 12, dia, hora, minuto, 0, Fuso);
    private static Compromisso Evento(string titulo, int hora, int minuto, string? local = null) =>
        new(titulo, titulo, Em(hora, minuto), Em(hora, minuto).AddHours(1), Local: local);

    private Avisos NovosAvisos() => new(_agenda, HorarioSilencio.Padrao, new FeitosDoDia(_pasta), () => _ocupado,
        t => { _falas.Add(t); return Task.CompletedTask; }, _relogio);
    private Iniciativa NovaIniciativa() => new(_agenda, () => "27,4°C", HorarioSilencio.Padrao, new FeitosDoDia(_pasta), _relogio);

    // Como no programa: a agenda se atualiza e os avisos conferem.
    private async Task As(Avisos a, int hora, int minuto, int dia = 19)
    {
        _relogio.SetUtcNow(Utc(hora, minuto, dia));
        await _agenda.AtualizarAsync();
        await a.VerificarAsync();
    }

    [Theory]
    [InlineData(21, 59, false)]
    [InlineData(22, 0, true)]
    [InlineData(3, 0, true)]
    [InlineData(6, 59, true)]
    [InlineData(7, 0, false)]
    public void Silencio_atravessa_a_meia_noite(int hora, int minuto, bool vale) => Assert.Equal(vale, HorarioSilencio.Padrao.Vale(Em(hora, minuto)));

    [Fact]
    public void Silencio_mal_escrito_fica_no_padrao()
    {
        Assert.Equal(HorarioSilencio.Padrao, HorarioSilencio.Ler(null, "cedo"));
        Assert.Equal(new TimeOnly(23, 30), HorarioSilencio.Ler("23:30", null).Inicio);
    }

    [Fact]
    public async Task Avisa_uma_vez_dez_minutos_antes()
    {
        _google.Compromissos = [Evento("Dentista", 15, 0, "Centro")];
        var a = NovosAvisos();
        await As(a, 14, 49);
        Assert.Empty(_falas);
        await As(a, 14, 50);
        await As(a, 14, 51);
        Assert.Equal(["Alex, Dentista começa em 10 minutos, em Centro."], _falas);
        Assert.Contains("Dentista", a.Recente());
        _relogio.Advance(TimeSpan.FromMinutes(20));
        Assert.Null(a.Recente());
    }

    [Theory]
    [InlineData(0, "Alex, está na hora: Beber água.")] // "me lembra às três" é às três, não dez minutos antes
    [InlineData(30, "Alex, Beber água começa em 30 minutos.")]
    [InlineData(1440, "Alex, Beber água começa em 10 minutos.")]
    public async Task Respeita_o_lembrete_do_compromisso(int minutos, string esperado)
    {
        _google.Compromissos = [Evento("Beber água", 15, 0) with { AvisoMinutos = minutos }];
        var a = NovosAvisos();
        foreach (int m in new[] { 29, 30, 49, 50, 59 }) await As(a, 14, m);
        await As(a, 15, 0);
        Assert.Equal([esperado], _falas);
    }

    [Fact]
    public async Task Cancelado_no_celular_nao_e_avisado()
    {
        _google.Compromissos = [Evento("Dentista", 15, 0)];
        var a = NovosAvisos();
        await As(a, 14, 49);
        _google.Compromissos = []; // o Ezio ainda não sabe
        _relogio.SetUtcNow(Utc(14, 50));
        await a.VerificarAsync();
        Assert.Empty(_falas);
    }

    [Fact]
    public async Task Adiado_avisa_de_novo_no_novo_horario()
    {
        _google.Compromissos = [Evento("Dentista", 15, 0)];
        var a = NovosAvisos();
        await As(a, 14, 50);
        _google.Compromissos = [new("Dentista", "Dentista", Em(16, 0), Em(17, 0))];
        await As(a, 14, 55);
        await As(a, 15, 50);
        Assert.Equal(2, _falas.Count);
    }

    [Fact]
    public async Task Numa_chamada_espera_e_depois_desiste()
    {
        _google.Compromissos = [Evento("Dentista", 15, 0), Evento("Academia", 18, 0)];
        var a = NovosAvisos();
        _ocupado = true;
        await As(a, 14, 50);
        Assert.Empty(_falas);
        _ocupado = false;
        await As(a, 14, 57);
        Assert.Equal(["Alex, Dentista começa em 3 minutos."], _falas);

        _ocupado = true;
        await As(a, 16, 59); // sem as tarefas das 17h no caminho
        await As(a, 17, 55);
        _ocupado = false;
        await As(a, 18, 6);
        Assert.Single(_falas);
    }

    [Fact]
    public async Task No_silencio_nao_fala()
    {
        _google.Compromissos = [Evento("Remédio", 23, 0), new("Corrida", "Corrida", Em(7, 5, 20), Em(8, 0, 20))];
        var a = NovosAvisos();
        await As(a, 22, 50);
        await As(a, 6, 55, 20);
        Assert.Empty(_falas);
        await As(a, 7, 0, 20);
        Assert.Equal(["Alex, Corrida começa em 5 minutos."], _falas);
    }

    [Fact]
    public async Task Marcado_em_cima_da_hora_avisa_no_comeco()
    {
        var a = NovosAvisos();
        await As(a, 14, 0);
        _google.Compromissos = [Evento("Tirar o bolo", 14, 6)];
        await As(a, 14, 1);
        Assert.Empty(_falas); // ele acabou de marcar
        await As(a, 14, 6);
        Assert.Equal(["Alex, está na hora: Tirar o bolo."], _falas);
    }

    [Fact]
    public async Task Ligou_o_PC_em_cima_da_hora_avisa_ja()
    {
        _google.Compromissos = [Evento("Dentista", 15, 0)];
        await As(NovosAvisos(), 14, 56);
        Assert.Equal(["Alex, Dentista começa em 4 minutos."], _falas);
    }

    [Fact]
    public async Task Dia_inteiro_nao_vira_aviso()
    {
        _google.Compromissos = [new("f", "Feriado", Em(0, 0, 20), Em(0, 0, 21), DiaInteiro: true)];
        await As(NovosAvisos(), 7, 0, 20);
        await As(NovosAvisos(), 9, 0, 20);
        Assert.Empty(_falas);
    }

    [Fact]
    public async Task Tarefas_de_hoje_sao_lembradas_uma_vez_mesmo_reiniciando()
    {
        var hoje = new DateOnly(2026, 12, 19);
        _google.Tarefas = [new("1", "Boleto", hoje), new("2", "Velha", hoje.AddDays(-9)), new("3", "Relatório", hoje)];
        var a = NovosAvisos();
        await As(a, 16, 59);
        Assert.Empty(_falas);
        await As(a, 17, 0);
        await As(NovosAvisos(), 17, 30);
        Assert.Equal(["Alex, ainda faltam tarefas que vencem hoje: Boleto e Relatório."], _falas);
    }

    [Fact]
    public async Task Resumo_so_na_primeira_resposta_do_dia()
    {
        await _agenda.AtualizarAsync();
        var i = NovaIniciativa();
        Assert.Contains("primeira conversa do dia", i.Texto());
        Assert.Contains("primeira conversa do dia", i.Texto()); // chamou e desistiu: continua valendo
        i.AoResponder("Bom dia.");
        Assert.DoesNotContain("primeira conversa do dia", NovaIniciativa().Texto()); // sobrevive a um reinício
        Assert.Contains("agora: 27 graus", i.PedidoAcordar()); // sem casas decimais, que soam mal

        _relogio.SetUtcNow(Utc(9, 0, 20));
        await _agenda.AtualizarAsync();
        Assert.Contains("primeira conversa do dia", i.Texto());
    }

    [Fact]
    public async Task Sem_agenda_carregada_ou_de_madrugada_nao_ha_resumo()
    {
        Assert.DoesNotContain("primeira conversa", NovaIniciativa().Texto());
        Assert.Contains("não afirme", NovaIniciativa().PedidoAcordar());
        _relogio.SetUtcNow(Utc(0, 30, 20));
        await _agenda.AtualizarAsync();
        Assert.DoesNotContain("primeira conversa", NovaIniciativa().Texto());
    }

    [Fact]
    public async Task Sugestao_respeita_o_intervalo()
    {
        _google.Compromissos = [Evento("Dentista", 10, 0)];
        await _agenda.AtualizarAsync();
        var i = NovaIniciativa();
        i.AoAcordar();
        Assert.Contains("08:00 às 10:00, 11:00 às 20:00", i.Texto());
        i.AoResponder("Pronto, aumentei."); // não sugeriu: a vez continua
        Assert.Contains("única sugestão", i.Texto());
        i.AoResponder("Quer que eu reserve às onze?");
        Assert.DoesNotContain("sugira", i.Texto());
        _relogio.Advance(Iniciativa.IntervaloSugestoes);
        Assert.Contains("única sugestão", i.Texto());
    }
}
