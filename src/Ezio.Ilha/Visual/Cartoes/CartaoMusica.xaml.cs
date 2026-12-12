using System.Windows;
using System.Windows.Controls;
using Ezio.Ilha.Conexao;

namespace Ezio.Ilha.Visual.Cartoes;

public partial class CartaoMusica : UserControl
{
    public CartaoMusica() => InitializeComponent();

    /// Definido pela janela; os botões não fazem nada enquanto for null.
    public ControleMusica? Controle { get; set; }

    // A Tag de cada botão é a rota da API (anterior, playpause, next). EnviarAsync nunca lança.
    private void Botao_Click(object sender, RoutedEventArgs e)
    {
        if (Controle is not null && sender is FrameworkElement { Tag: string acao })
            _ = Controle.EnviarAsync(acao);
    }
}
