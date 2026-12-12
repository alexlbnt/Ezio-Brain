using System.Diagnostics;
using EzioHost.Servicos;

namespace EzioHost.Sistema;

/// <summary>As ações do modo conversa executadas de verdade no Windows.</summary>
public sealed class AcoesWindows : IAcoesPc
{
    private readonly MonitorSistema _monitor;
    private readonly Clima _clima;
    private readonly Anotacoes _anotacoes;

    public AcoesWindows(MonitorSistema monitor, Clima clima, Anotacoes anotacoes)
    {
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

    // Mesmos atalhos dos comandos de voz "ezio abrir ...".
    public void AbrirPrograma(string programa)
    {
        string alvo = programa switch
        {
            "chrome" => "chrome.exe",
            "spotify" => "spotify.exe",
            "vscode" => "code",
            "calculadora" => "calc.exe",
            _ => throw new ArgumentException($"Programa fora da lista: {programa}"),
        };
        if (programa == "calculadora") Process.Start(alvo);
        else Process.Start("explorer", alvo);
    }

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
