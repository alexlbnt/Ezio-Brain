using System.Windows;
using Ezio.Ilha.Conexao;
using Forms = System.Windows.Forms;

namespace Ezio.Ilha.Sistema;

// O WPF não tem ícone de bandeja; o NotifyIcon do WinForms roda no mesmo laço de mensagens.
// É o único jeito de chegar à ilha escondida e de encerrá-la (ela não aparece na barra de tarefas).
public sealed class Bandeja : IDisposable
{
    private readonly Forms.NotifyIcon _icone;
    private readonly InicioComWindows _inicio;
    private readonly Forms.ToolStripMenuItem _abrirAoIniciar;
    private readonly Forms.ToolStripMenuItem _sonsDaIlha;
    private readonly Forms.ToolStripMenuItem _microfoneMudo;

    public Bandeja(InicioComWindows inicio, Sons sons, ControleMicrofone microfone, Action alternarIlha, Action sair)
    {
        _inicio = inicio;
        _microfoneMudo = new Forms.ToolStripMenuItem("Microfone mudo", null, (_, _) => microfone.Alternar());
        _sonsDaIlha = new Forms.ToolStripMenuItem("Sons da ilha", null, (_, _) =>
        {
            sons.Ligados = !sons.Ligados;
            _sonsDaIlha!.Checked = sons.Ligados;
        }) { Checked = sons.Ligados };

        _abrirAoIniciar = new Forms.ToolStripMenuItem("Abrir ao iniciar o Windows", null, (_, _) => AlternarInicio());

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Mostrar/esconder a ilha", null, (_, _) => alternarIlha());
        menu.Items.Add(_microfoneMudo);
        menu.Items.Add(_abrirAoIniciar);
        menu.Items.Add(_sonsDaIlha);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Sair", null, (_, _) => sair());
        // Lido na hora de abrir: a chave Run pode ter sido mexida por fora (Gerenciador de Tarefas).
        menu.Opening += (_, _) =>
        {
            _abrirAoIniciar.Checked = LerInicio();
            _microfoneMudo.Checked = microfone.Mudo;
        };

        _icone = new Forms.NotifyIcon
        {
            Icon = CarregarIcone(),
            Text = "Ezio",
            ContextMenuStrip = menu,
            Visible = true
        };
    }

    public void Dispose()
    {
        // Sem isto o ícone fica "fantasma" na bandeja até o mouse passar por cima.
        _icone.Visible = false;
        _icone.ContextMenuStrip?.Dispose();
        _icone.Icon?.Dispose();
        _icone.Dispose();
    }

    private static System.Drawing.Icon CarregarIcone()
    {
        var recurso = Application.GetResourceStream(new Uri("pack://application:,,,/Recursos/ezio.ico"))!;
        using var fluxo = recurso.Stream;
        return new System.Drawing.Icon(fluxo, Forms.SystemInformation.SmallIconSize);
    }

    private bool LerInicio()
    {
        try
        {
            return _inicio.Ativo;
        }
        catch (Exception e)
        {
            LogIlha.Erro("ler início com o Windows", e);
            return false;
        }
    }

    private void AlternarInicio()
    {
        try
        {
            _inicio.Ativo = !LerInicio();
        }
        catch (Exception e)
        {
            LogIlha.Erro("gravar início com o Windows", e);
        }
        _abrirAoIniciar.Checked = LerInicio();
    }
}
