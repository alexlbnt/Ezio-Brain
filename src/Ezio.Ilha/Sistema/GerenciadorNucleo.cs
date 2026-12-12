using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Ezio.Ilha.Sistema;

// A ilha é a porta de entrada do dia a dia: se o núcleo não está no ar, ela o inicia sem janela
// e cuida dele. Só é "dona" do processo que ela mesma iniciou: um núcleo de "dotnet run" no
// desenvolvimento nunca é reiniciado nem derrubado por ela.
public sealed class GerenciadorNucleo : IDisposable
{
    private const string NomeDoExecutavel = "EzioHost.exe";

    private readonly string _pasta;
    private readonly Func<Task<bool>> _nucleoNoAr;
    private readonly PoliticaReinicio _politica;
    private readonly Lock _trava = new();
    private Process? _processo;
    private bool _encerrando;

    public GerenciadorNucleo(string pastaDosExecutaveis, Func<Task<bool>> nucleoNoAr, PoliticaReinicio politica)
    {
        _pasta = pastaDosExecutaveis;
        _nucleoNoAr = nucleoNoAr;
        _politica = politica;
    }

    // O núcleo escreve no código de página do seu console oculto (OEM, 850 no Windows em pt-BR);
    // lido como UTF-8, todo acento do log viraria lixo.
    private static readonly Encoding CodificacaoDoConsole = CodificacaoOem();

    private string CaminhoDoNucleo => Path.Combine(_pasta, NomeDoExecutavel);

    /// Se já está no ar, não faz nada e não "é dono"; senão inicia o EzioHost.exe da pasta da ilha.
    public async Task GarantirNoArAsync()
    {
        if (await _nucleoNoAr().ConfigureAwait(false))
            return;

        // Rodando pela IDE (bin\Debug da ilha) não há núcleo ao lado: quem desenvolve sobe o seu.
        if (!File.Exists(CaminhoDoNucleo))
        {
            LogIlha.Escrever($"AVISO: núcleo fora do ar e {NomeDoExecutavel} não encontrado em {_pasta}; nada foi iniciado.");
            return;
        }

        lock (_trava)
        {
            if (_encerrando || _processo is not null)
                return;
            Iniciar();
        }
    }

    /// Mata o processo só se foi a ilha que o iniciou.
    public void Encerrar()
    {
        Process? processo;
        lock (_trava)
        {
            _encerrando = true;
            processo = _processo;
            _processo = null;
        }

        if (processo is null)
            return;

        try
        {
            if (!processo.HasExited)
            {
                // Só o núcleo: apps que ele abriu por voz (calculadora etc.) não são da ilha.
                processo.Kill();
                processo.WaitForExit(2000);
            }
        }
        catch (Exception e)
        {
            LogIlha.Erro("encerrar núcleo", e);
        }
        finally
        {
            processo.Dispose();
        }
    }

    public void Dispose() => Encerrar();

    // Chamar com _trava tomada.
    private void Iniciar()
    {
        var inicio = new ProcessStartInfo(CaminhoDoNucleo)
        {
            WorkingDirectory = _pasta,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = CodificacaoDoConsole,
            StandardErrorEncoding = CodificacaoDoConsole
        };

        var processo = new Process { StartInfo = inicio, EnableRaisingEvents = true };
        // Sem console, o que o núcleo escreveria nele vai para o arquivo do dia.
        processo.OutputDataReceived += (_, e) => { if (e.Data is not null) LogIlha.Acrescentar("nucleo", e.Data); };
        processo.ErrorDataReceived += (_, e) => { if (e.Data is not null) LogIlha.Acrescentar("nucleo", e.Data); };
        processo.Exited += AoSairNucleo;

        try
        {
            processo.Start();
            processo.BeginOutputReadLine();
            processo.BeginErrorReadLine();
            _processo = processo;
            LogIlha.Escrever($"Núcleo iniciado (PID {processo.Id}).");
        }
        catch (Exception e)
        {
            LogIlha.Erro("iniciar núcleo", e);
            processo.Dispose();
        }
    }

    private void AoSairNucleo(object? sender, EventArgs e)
    {
        if (sender is not Process processo)
            return;

        // Encerrar() já soltou o processo: foi a própria ilha que o derrubou.
        lock (_trava)
        {
            if (_encerrando || !ReferenceEquals(processo, _processo))
                return;
        }

        // O Exited chega antes de as últimas linhas serem lidas; espera um pouco para a pilha de
        // um erro fatal ir para o log. Com prazo: um filho que herdou o pipe o manteria aberto.
        try
        {
            processo.WaitForExit(2000);
        }
        catch (Exception)
        {
            // Encerrar() descartou o processo no meio da espera; a checagem abaixo resolve.
        }

        lock (_trava)
        {
            if (_encerrando || !ReferenceEquals(processo, _processo))
                return;

            var codigo = processo.ExitCode;
            _processo = null;
            processo.Dispose();

            if (!_politica.PodeReiniciar())
            {
                // O ClienteEzio já deixa os olhos cinza ao perder a conexão; aqui só fica o registro.
                LogIlha.Escrever($"Núcleo saiu (código {codigo}) e já foi reiniciado demais no último minuto; desistindo.");
                return;
            }

            LogIlha.Escrever($"Núcleo saiu (código {codigo}); reiniciando.");
            Iniciar();
        }
    }

    private static Encoding CodificacaoOem()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        try
        {
            return Encoding.GetEncoding((int)GetOEMCP());
        }
        catch (Exception)
        {
            return Encoding.UTF8;
        }
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetOEMCP();
}
