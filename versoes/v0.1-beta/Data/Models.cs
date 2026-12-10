using Avalonia.Media.Imaging;

namespace NanoLeaf;

/// <summary>Item da lista de tarefas (checkbox + texto).</summary>
internal sealed class TaskItem
{
    public string Text { get; set; } = "";
    public bool Done { get; set; }
}

/// <summary>Dias marcados, lembretes por dia e o mês exibido. Cada cartão tem o seu próprio calendário.</summary>
internal sealed class CalendarData
{
    public HashSet<DateOnly> Days { get; } = new();
    public Dictionary<DateOnly, string> Reminders { get; } = new();
    public DateOnly Month { get; set; } = new(DateTime.Today.Year, DateTime.Today.Month, 1);
}

/// <summary>Conteúdo de uma tabela estilo planilha.</summary>
internal sealed class TableData
{
    public int Rows { get; set; } = 12;
    public int Cols { get; set; } = 8;
    public Dictionary<(int Row, int Col), string> Cells { get; } = new();
}

internal enum BlockKind
{
    Text,
    Task,
    Calendar,
    Table,
}

/// <summary>Bloco de um cartão do tipo Misto.</summary>
internal sealed class Block
{
    public Block(BlockKind kind)
    {
        Kind = kind;
    }

    public BlockKind Kind { get; set; }
    public string Text { get; set; } = "";
    public bool Done { get; set; }
    public CalendarData? Calendar { get; set; }
    public TableData? Table { get; set; }
}

/// <summary>
/// Tipo do cartão, definido na criação. Novos tipos entram aqui (e em TypeName/TypeHint/BuildBody).
/// Desde 06/12 não existe mais o cartão de Tabela: as tabelas ficam só como bloco do Misto (cartões de Tabela
/// antigos viram um Misto com a mesma tabela ao carregar, veja StateStore.CardFromDto).
/// </summary>
internal enum CardType
{
    Tasks,
    Notes,
    Mixed,
}

/// <summary>
/// Como uma imagem é enquadrada: zoom (1 = a imagem inteira cobrindo a área) e o ponto da imagem que fica
/// no centro (X e Y de 0 a 1; 0,5 e 0,5 = centro). Vale para a imagem do cartão e para a foto do perfil.
/// </summary>
public sealed class ImageFrame
{
    public const double MaxZoom = 3;

    public double Zoom { get; set; } = 1;
    public double X { get; set; } = 0.5;
    public double Y { get; set; } = 0.5;

    public ImageFrame Clone() => new() { Zoom = Zoom, X = X, Y = Y };

    public void Reset()
    {
        Zoom = 1;
        X = 0.5;
        Y = 0.5;
    }

    /// <summary>Corrige valores fora do limite (arquivo editado à mão, por exemplo).</summary>
    public ImageFrame Sanitized()
    {
        Zoom = double.IsFinite(Zoom) ? Math.Clamp(Zoom, 1, MaxZoom) : 1;
        X = double.IsFinite(X) ? Math.Clamp(X, 0, 1) : 0.5;
        Y = double.IsFinite(Y) ? Math.Clamp(Y, 0, 1) : 0.5;
        return this;
    }
}

internal sealed class CardInfo
{
    public CardInfo(string title, CardType type, string from, string to)
    {
        Title = title;
        Type = type;
        From = from;
        To = to;
    }

    public string Title { get; set; }
    public CardType Type { get; }
    public string From { get; set; }   // cor do degradê (aparece quando o cartão não tem imagem)
    public string To { get; set; }
    public string? ImagePath { get; set; }

    /// <summary>Qual parte da imagem aparece (posição e zoom).</summary>
    public ImageFrame Frame { get; set; } = new();

    /// <summary>A imagem em tamanho reduzido. Vem do cache (ImageCache), não fica guardada dentro do cartão.</summary>
    public Bitmap? Image => ImageCache.Get(ImagePath, ImageCache.CardWidth);

    // Conteúdo de cada tipo
    public List<TaskItem> Tasks { get; } = new();
    public CalendarData Calendar { get; } = new();
    public string Note { get; set; } = string.Empty;
    public List<Block> Blocks { get; } = new();
}

internal sealed class TabInfo
{
    public TabInfo(string name)
    {
        Name = name;
    }

    public string Name { get; }
    public List<CardInfo> Cards { get; } = new();
    public int CardIndex { get; set; }
}
