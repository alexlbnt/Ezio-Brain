using System.Xml.Linq;
using EzioHost.Voz;
using Xunit;

namespace EzioHost.Testes;

public class AudioTestes
{
    private static short[] Rampa(int n) => Enumerable.Range(0, n).Select(i => (short)i).ToArray();

    [Fact]
    public void Recorta_pelo_horario_das_amostras()
    {
        var buffer = new BufferAudio(TimeSpan.FromSeconds(10));
        var fim = new DateTime(2026, 12, 12, 12, 0, 2, DateTimeKind.Utc);
        buffer.Acrescentar(Rampa(2 * BufferAudio.Taxa), fim); // 2 s terminando em "fim"

        var recorte = buffer.Recortar(fim - TimeSpan.FromSeconds(1), fim - TimeSpan.FromSeconds(0.5));

        Assert.Equal(BufferAudio.Taxa / 2 * 2, recorte.Length); // meio segundo, 2 bytes por amostra
        Assert.Equal(BufferAudio.Taxa, BitConverter.ToInt16(recorte, 0)); // começa na amostra do segundo 1
    }

    [Fact]
    public void Recorte_fica_dentro_do_que_esta_guardado()
    {
        var buffer = new BufferAudio(TimeSpan.FromSeconds(1));
        var fim = DateTime.UtcNow;
        buffer.Acrescentar(new short[3 * BufferAudio.Taxa], fim); // 3 s num buffer de 1 s

        Assert.Equal(BufferAudio.Taxa * 2, buffer.Recortar(fim - TimeSpan.FromSeconds(5), fim + TimeSpan.FromSeconds(1)).Length);
        Assert.Empty(buffer.Recortar(fim, fim - TimeSpan.FromSeconds(1)));
        Assert.Empty(new BufferAudio(TimeSpan.FromSeconds(1)).Recortar(fim.AddSeconds(-1), fim));
    }

    [Fact]
    public void Converte_float_estereo_48k_para_16k_mono()
    {
        // 48 kHz estéreo float: canal esquerdo 0,5 e direito 0,1 → média 0,3.
        var dados = new byte[48000 * 2 * 4];
        for (int i = 0; i < 48000; i++)
        {
            BitConverter.GetBytes(0.5f).CopyTo(dados, i * 8);
            BitConverter.GetBytes(0.1f).CopyTo(dados, i * 8 + 4);
        }

        var amostras = BufferAudio.Converter(dados, 48000, 2, ehFloat: true);

        Assert.Equal(16000, amostras.Length);
        Assert.All(amostras, a => Assert.InRange(a, 9800, 9860));
    }

    [Fact]
    public void Converte_pcm16_mono_44k()
    {
        var dados = new byte[44100 * 2];
        for (int i = 0; i < 44100; i++) BitConverter.GetBytes((short)-1000).CopyTo(dados, i * 2);

        var amostras = BufferAudio.Converter(dados, 44100, 1, ehFloat: false);

        Assert.Equal(16000, amostras.Length);
        Assert.All(amostras, a => Assert.InRange(a, -1001, -999));
    }

    [Fact]
    public void Gramatica_tem_os_comandos_o_nome_e_o_pedido_livre()
    {
        var xml = XDocument.Parse(GramaticaComandos.Montar(["ezio status", "ezio <teste> & cia"]));
        XNamespace ns = "http://www.w3.org/2001/06/grammar";
        var itens = xml.Descendants(ns + "item").ToList();

        Assert.Contains(itens, i => i.Value == "ezio status");
        Assert.Contains(itens, i => i.Value == "ezio <teste> & cia"); // escapado no XML
        Assert.Contains(itens, i => i.Value == "ezio" && !i.HasElements);
        Assert.Contains(itens, i => i.Element(ns + "ruleref")?.Attribute("special")?.Value == "GARBAGE");
    }
}
