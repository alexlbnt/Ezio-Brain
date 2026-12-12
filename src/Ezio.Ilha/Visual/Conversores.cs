using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using Ezio.Contratos;
using Ezio.Ilha.Estado;

namespace Ezio.Ilha.Visual;

// Conversores pequenos para o XAML ler o EstadoIlha direto; o texto em si fica em Formatos.

public sealed class NomeDoCartaoEmMaiusculas : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is Cartao cartao ? Formatos.NomeDoCartao(cartao).ToUpper(culture) : "";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// Visível só quando CartaoAtual é o cartão do parâmetro (nome do enum).
public sealed class VisivelNoCartao : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is Cartao atual && Enum.Parse<Cartao>((string)parameter) == atual ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// [Tag do pontinho, CartaoAtual] → o pontinho está aceso?
public sealed class CartaoAtivo : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values.Length == 2 && values[0] is Cartao ponto && values[1] is Cartao atual && ponto == atual;

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// [Quando, Agora] → "há X min".
public sealed class HaQuantoTempo : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values.Length == 2 && values[0] is DateTimeOffset quando && values[1] is DateTimeOffset agora
            ? Formatos.HaQuantoTempo(quando, agora)
            : "";

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// [TextoNaPilula, Dados.Rosto] → texto ao lado dos olhos na pílula fechada.
public sealed class TextoAoLadoDosOlhos : IMultiValueConverter
{
    public object? Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        Formatos.TextoAoLadoDosOlhos(values.ElementAtOrDefault(0) as string, values.ElementAtOrDefault(1) as Humor?);

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class TextoDaMusica : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is InfoMusica musica ? Formatos.TextoDaMusica(musica) : "Nenhuma música";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class RamLivre : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int megabytes ? Formatos.RamLivre(megabytes) : "";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// RAM livre em % da memória física, para a barrinha (o canal só manda o livre, não o total).
public sealed class PercentualDeRamLivre : IValueConverter
{
    private static readonly double TotalMb = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024.0 * 1024.0);

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int megabytes && TotalMb > 0 ? Math.Clamp(megabytes / TotalMb * 100, 0, 100) : 0.0;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// Visível quando há algo (não nulo, texto não vazio, lista não vazia). Com parâmetro "vazio", o contrário.
public sealed class VisivelSeTem : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var tem = value switch
        {
            null => false,
            string texto => texto.Length > 0,
            ICollection lista => lista.Count > 0,
            _ => true,
        };
        if (parameter as string == "vazio")
            tem = !tem;
        return tem ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// Aberta → visível; com parâmetro "fechada", o contrário.
public sealed class VisivelSeAberta : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var aberta = value is true;
        if (parameter as string == "fechada")
            aberta = !aberta;
        return aberta ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
