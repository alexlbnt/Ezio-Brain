using Ezio.Ilha.Estado;

namespace Ezio.Ilha.Conexao;

// Botão de microfone da ilha e item da bandeja: silencia ou religa a escuta do Ezio.
// O estado mostrado vem do núcleo (EventoMicrofone), então a tela só muda quando ele confirma.
public sealed class ControleMicrofone
{
    private readonly ControleMusica _api;
    private readonly EstadoIlha _estado;

    public ControleMicrofone(ControleMusica api, EstadoIlha estado)
    {
        _api = api;
        _estado = estado;
    }

    public bool Mudo => _estado.Dados?.MicrofoneMudo ?? false;

    /// Sem núcleo conectado não há o que silenciar: não faz nada.
    public void Alternar()
    {
        if (!_estado.Conectado) return;
        _ = _api.EnviarAsync(Mudo ? "microfone/ligado" : "microfone/mudo");
    }
}
