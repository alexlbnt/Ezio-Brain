using System.Text.Json;
using Ezio.Contratos;
using EzioHost.Eventos;
using EzioHost.Voz;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace EzioHost.Testes;

public class EmocoesTestes
{
    private static (string Texto, List<Humor?> Emocoes) Filtrar(params string[] trechos)
    {
        var emocoes = new List<Humor?>();
        var filtro = new FiltroEmocao(emocoes.Add);
        string texto = string.Concat(trechos.Select(filtro.Filtrar)) + filtro.Finalizar();
        return (texto, emocoes);
    }

    [Fact]
    public void Tira_a_etiqueta_do_comeco_e_avisa_a_emocao()
    {
        var (texto, emocoes) = Filtrar("[feliz] Claro, senhor.");
        Assert.Equal("Claro, senhor.", texto);
        Assert.Equal([Humor.Feliz], emocoes);
    }

    [Fact]
    public void Etiqueta_quebrada_entre_trechos_tambem_some()
    {
        var (texto, emocoes) = Filtrar("[sur", "pre", "so] Sério", "?");
        Assert.Equal("Sério?", texto);
        Assert.Equal([Humor.Surpreso], emocoes);
    }

    [Fact]
    public void Neutro_e_desconhecida_somem_sem_emocao()
    {
        var (texto, emocoes) = Filtrar("[neutro] Ok. [pensativo2]");
        Assert.Equal([null], emocoes);
        Assert.StartsWith("Ok.", texto);
        Assert.Contains("[pensativo2]", texto); // tem número: não é etiqueta
    }

    [Fact]
    public void Colchete_que_nao_e_etiqueta_continua_no_texto()
    {
        Assert.Equal("Nota [1] e [ok", Filtrar("Nota [1] e [ok").Texto);
    }

    [Fact]
    public void Emocao_no_meio_da_resposta_tambem_avisa()
    {
        var (texto, emocoes) = Filtrar("[neutro] Abrindo. [animado] Pronto!");
        Assert.Equal("Abrindo.  Pronto!", texto);
        Assert.Equal([null, Humor.Animado], emocoes);
        Assert.Equal("Abrindo. Pronto!", FiltroEmocao.Limpar("[neutro] Abrindo. [animado] Pronto!"));
    }

    // ---------- Rosto ----------

    private readonly FakeTimeProvider _relogio = new();

    private ControleRosto NovoRosto() => new(new BarramentoEventos(_relogio), _relogio);

    [Fact]
    public void Fala_com_a_emocao_e_ela_fica_um_pouco_depois()
    {
        var rosto = NovoRosto();
        rosto.AoPensar();
        rosto.AoSentir(Humor.Feliz);
        Assert.Equal(Humor.Pensando, rosto.Atual); // só muda quando começa a falar

        rosto.AoFalar();
        Assert.Equal(Humor.Feliz, rosto.Atual);
        rosto.AoFimDaFala();
        Assert.Equal(Humor.Feliz, rosto.Atual);

        rosto.AoFalar(); // segunda frase da mesma resposta
        rosto.AoFimDaFala();
        _relogio.Advance(ControleRosto.PermanenciaDaEmocao - TimeSpan.FromMilliseconds(100));
        Assert.Equal(Humor.Feliz, rosto.Atual);
        _relogio.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Equal(Humor.Normal, rosto.Atual);
    }

    [Fact]
    public void Sem_emocao_fala_normal_e_volta_na_hora()
    {
        var rosto = NovoRosto();
        rosto.AoPensar();
        rosto.AoSentir(null);
        rosto.AoFalar();
        Assert.Equal(Humor.Falando, rosto.Atual);
        rosto.AoFimDaFala();
        Assert.Equal(Humor.Normal, rosto.Atual);
    }

    [Fact]
    public void Emocao_que_chega_durante_a_fala_muda_na_hora()
    {
        var rosto = NovoRosto();
        rosto.AoFalar();
        rosto.AoSentir(Humor.Triste);
        Assert.Equal(Humor.Triste, rosto.Atual);
    }

    [Fact]
    public void Nova_pergunta_apaga_a_emocao_anterior()
    {
        var rosto = NovoRosto();
        rosto.AoSentir(Humor.Animado);
        rosto.AoFalar();
        rosto.AoFimDaFala();
        rosto.AoOuvir(true);
        rosto.AoOuvir(false);
        Assert.Equal(Humor.Normal, rosto.Atual); // a emoção não volta depois de ouvir
        rosto.AoPensar();
        rosto.AoFalar();
        Assert.Equal(Humor.Falando, rosto.Atual);
    }

    [Fact]
    public void Erro_continua_bravo_mesmo_com_emocao()
    {
        var rosto = NovoRosto();
        rosto.AoSentir(Humor.Feliz);
        rosto.AoErro();
        rosto.AoFalar();
        Assert.Equal(Humor.Bravo, rosto.Atual);
        rosto.AoFimDaFala();
        Assert.Equal(Humor.Normal, rosto.Atual);
    }

    // ---------- Voz e contrato ----------

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.001, 0)]     // -60 dB
    [InlineData(0.01, 40)]     // -40 dB
    [InlineData(0.316, 100)]   // -10 dB
    [InlineData(1, 100)]
    public void Nivel_da_voz_vai_de_menos_60_a_menos_10_db(double rms, int esperado)
    {
        Assert.Equal(esperado, BufferAudio.NivelDe(rms));
    }

    [Fact]
    public void Nivel_le_as_ultimas_amostras()
    {
        var buffer = new BufferAudio(TimeSpan.FromSeconds(1));
        Assert.Equal(0, buffer.Nivel(TimeSpan.FromMilliseconds(100)));
        buffer.Acrescentar(Enumerable.Repeat((short)3277, 1600).ToArray(), DateTime.UtcNow); // ~ -20 dB
        Assert.InRange(buffer.Nivel(TimeSpan.FromMilliseconds(100)), 78, 82);
        Assert.Equal(10, BufferAudio.Pico(BitConverter.GetBytes((short)3277)));
    }

    [Fact]
    public void Nivel_da_voz_e_as_emocoes_vao_pelo_canal()
    {
        using var doc = JsonDocument.Parse(SerializadorEventos.Serializar(new EventoNivelVoz(42)));
        Assert.Equal("nivel_voz", doc.RootElement.GetProperty("tipo").GetString());
        Assert.Equal("surpreso", JsonDocument.Parse(SerializadorEventos.Serializar(new EventoRosto(Humor.Surpreso)))
            .RootElement.GetProperty("rosto").GetString());
    }

    [Fact]
    public void Microfone_mudo_entra_no_estado_e_vai_pelo_canal()
    {
        var barramento = new BarramentoEventos(_relogio);
        Assert.False(barramento.Estado.MicrofoneMudo);
        barramento.Publicar(new EventoMicrofone(true));
        Assert.True(barramento.Estado.MicrofoneMudo);

        var volta = SerializadorEventos.Desserializar(SerializadorEventos.Serializar(new EventoEstado(barramento.Estado)));
        Assert.True(Assert.IsType<EventoEstado>(volta).Estado.MicrofoneMudo);
        barramento.Publicar(new EventoMicrofone(false));
        Assert.False(barramento.Estado.MicrofoneMudo);
    }
}
