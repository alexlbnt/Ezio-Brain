namespace Ezio.Ilha.Sistema;

// Esconder pela bandeja e esconder por tela cheia são independentes: sair da tela cheia
// não pode trazer de volta uma ilha que o usuário escondeu.
public static class VisibilidadeIlha
{
    public static bool Visivel(bool escondidaPelaBandeja, bool telaCheia) => !escondidaPelaBandeja && !telaCheia;
}
