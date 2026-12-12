using System.Diagnostics;
using EzioHost.Servicos;

namespace EzioHost.Sistema;

/// <summary>As ações do modo conversa executadas de verdade no Windows.</summary>
public sealed class AcoesWindows : IAcoesPc
{
    private readonly MonitorSistema _monitor;
    private readonly Clima _clima;
    private readonly Anotacoes _anotacoes;
    private readonly Aplicativos _aplicativos;
    private static readonly TimeSpan EsperaSpotify = TimeSpan.FromSeconds(20);
    private DateTime _spotifyAbertoEm = DateTime.MinValue;

    public AcoesWindows(MonitorSistema monitor, Clima clima, Anotacoes anotacoes, Aplicativos aplicativos)
    {
        _aplicativos = aplicativos;
        _monitor = monitor;
        _clima = clima;
        _anotacoes = anotacoes;
    }

    public void TocarPausar() => WindowsNativo.TocarPausar();
    public void ProximaMusica() => WindowsNativo.ProximaMusica();
    public void MusicaAnterior() => WindowsNativo.MusicaAnterior();
    public void AumentarVolume(int degraus) => WindowsNativo.AumentarVolume(degraus);
    public void DiminuirVolume(int degraus) => WindowsNativo.DiminuirVolume(degraus);
    public void Mudo() => WindowsNativo.Mudo();
    public void BloquearTela() => WindowsNativo.BloquearTela();

    public (bool Ok, string Texto) AbrirPrograma(string nome)
    {
        var busca = _aplicativos.Procurar(nome);
        if (busca.Encontrado is { } app)
        {
            Aplicativos.Abrir(app);
            if (app.Nome.Contains("spotify", StringComparison.OrdinalIgnoreCase)) _spotifyAbertoEm = DateTime.Now;
            Console.WriteLine($"[APPS] Abrindo {app.Nome} ({app.AppId}).");
            return (true, $"Abrindo {app.Nome}.");
        }
        if (busca.Parecidos.Count > 0)
            return (false, $"Há mais de um aplicativo com esse nome: {string.Join(", ", busca.Parecidos)}. Pergunte qual.");
        return (false, $"Não achei nenhum aplicativo chamado '{nome}' no menu Iniciar.");
    }

    public async Task<string> TocarAsync()
    {
        var antes = await SpotifyProntoAsync();
        if (antes.Tocando) return $"Já está tocando: {Descrever(antes)}.";
        WindowsNativo.TocarPausar();
        if (!antes.SpotifyAberto) return "Mandei o comando de tocar para o player do PC.";

        await Task.Delay(1500);
        var depois = Spotify.Atual();
        return depois.Tocando
            ? $"Tocando: {Descrever(depois)}."
            : "Mandei tocar, mas o Spotify continua pausado. Talvez seja preciso escolher uma música nele.";
    }

    public async Task<string> PausarAsync()
    {
        var antes = Spotify.Atual();
        if (antes.SpotifyAberto && !antes.Tocando) return "A música já está pausada.";
        WindowsNativo.TocarPausar();
        return "Música pausada.";
    }

    // Logo depois de abrir, o Spotify ignora o comando de tocar até a janela carregar.
    private async Task<Ezio.Contratos.InfoMusica> SpotifyProntoAsync()
    {
        var m = Spotify.Atual();
        if (DateTime.Now - _spotifyAbertoEm > EsperaSpotify) return m;
        var limite = DateTime.Now + EsperaSpotify;
        while (!m.SpotifyAberto && DateTime.Now < limite)
        {
            await Task.Delay(500);
            m = Spotify.Atual();
        }
        await Task.Delay(2500); // a janela aparece antes de o player aceitar comandos
        return Spotify.Atual();
    }

    private static string Descrever(Ezio.Contratos.InfoMusica m) =>
        m.Titulo == null ? "música" : m.Titulo + (m.Artista != null ? $", de {m.Artista}" : "");

    public string MusicaAtual()
    {
        var m = Spotify.Atual();
        if (!m.SpotifyAberto) return "O Spotify está fechado.";
        if (m.Titulo == null) return "O Spotify está aberto, mas pausado.";
        return $"Tocando: {m.Titulo}" + (m.Artista != null ? $", de {m.Artista}." : ".");
    }

    public string TextoCopiado() => AreaTransferencia.LerTexto();
    public (int CpuPercentual, int RamLivreMb) StatusPc() => (_monitor.CpuPercentual(), _monitor.RamLivreMb());
    public Task<string> ClimaAsync() => _clima.TemperaturaGoianiaAsync();
    public void Anotar(string texto) => _anotacoes.Adicionar(texto);
    public string LerAnotacoes() => _anotacoes.Ler();
}
