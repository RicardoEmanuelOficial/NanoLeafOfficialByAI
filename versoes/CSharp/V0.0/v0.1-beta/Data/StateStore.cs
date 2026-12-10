using System.Globalization;
using System.Text.Json;

namespace NanoLeaf;

// ---------- Formato do arquivo (state.json) ----------
// Classes simples só com texto, números e listas, para o JSON ficar estável entre versões.

public sealed class StateDto
{
    public int Version { get; set; } = 1;
    public int SelectedTab { get; set; }
    public List<TabDto> Tabs { get; set; } = new();
    public List<DockClock> Clocks { get; set; } = new(); // relógios da dock (timer, alarme, pomodoro)
}

public sealed class TabDto
{
    public string Name { get; set; } = "";
    public int CardIndex { get; set; }
    public List<CardDto> Cards { get; set; } = new();
}

public sealed class CardDto
{
    public string Title { get; set; } = "";
    public string Type { get; set; } = "Notes";
    public string From { get; set; } = "#0B3D2E";
    public string To { get; set; } = "#10261F";
    public string? ImagePath { get; set; }
    public double ImageZoom { get; set; } = 1;
    public double ImageX { get; set; } = 0.5;
    public double ImageY { get; set; } = 0.5;
    public string Note { get; set; } = "";
    public List<TaskDto> Tasks { get; set; } = new();
    public CalendarDto Calendar { get; set; } = new();
    public TableDto? Table { get; set; }       // só nos cartões de Tabela antigos (lido para converter em Misto)
    public List<BlockDto> Blocks { get; set; } = new();
}

public sealed class TaskDto
{
    public string Text { get; set; } = "";
    public bool Done { get; set; }
}

public sealed class CalendarDto
{
    public string Month { get; set; } = "";
    public List<string> Days { get; set; } = new();
    public List<ReminderDto> Reminders { get; set; } = new();
}

public sealed class ReminderDto
{
    public string Date { get; set; } = "";
    public string Text { get; set; } = "";
}

public sealed class TableDto
{
    public int Rows { get; set; } = 12;
    public int Cols { get; set; } = 8;
    public List<CellDto> Cells { get; set; } = new();
}

public sealed class CellDto
{
    public int Row { get; set; }
    public int Col { get; set; }
    public string Text { get; set; } = "";
}

public sealed class BlockDto
{
    public string Kind { get; set; } = "Text";
    public string Text { get; set; } = "";
    public bool Done { get; set; }
    public CalendarDto? Calendar { get; set; }
    public TableDto? Table { get; set; }
}

/// <summary>Salva e carrega as abas e os cartões (com todo o conteúdo) em um arquivo JSON.</summary>
internal static class StateStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const string DateFormat = "yyyy-MM-dd";

    // ---------- Salvar ----------

    /// <summary>Transforma o estado atual em JSON. Serve também para saber se algo mudou desde o último salvamento.</summary>
    public static string Capture(IReadOnlyList<TabInfo> tabs, int selectedTab, IReadOnlyList<DockClock> clocks)
    {
        var dto = new StateDto
        {
            SelectedTab = selectedTab,
            Tabs = tabs.Select(t => TabToDto(t)).ToList(),
            Clocks = clocks.ToList(),
        };

        return JsonSerializer.Serialize(dto, Options);
    }

    /// <summary>Devolve false se não conseguiu gravar (o chamador tenta de novo no próximo ciclo).</summary>
    /// <summary>file: o state.json do perfil da sessão (preso à sessão, para nunca gravar na pasta de outro perfil).</summary>
    public static bool Write(string json, string file)
    {
        // Uma gravação por vez (o salvamento automático roda em segundo plano e o do fechamento, na hora).
        lock (WriteGate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);

                // Grava num arquivo temporário e troca: se o app fechar no meio, o arquivo bom não se perde.
                var temp = file + ".tmp";
                File.WriteAllText(temp, json);
                File.Move(temp, file, overwrite: true);
                return true;
            }
            catch (Exception)
            {
                return false; // melhor esforço: o próximo ciclo tenta de novo
            }
        }
    }

    private static readonly object WriteGate = new();

    private static TabDto TabToDto(TabInfo tab) => new()
    {
        Name = tab.Name,
        CardIndex = tab.CardIndex,
        Cards = tab.Cards.Select(c => CardToDto(c)).ToList(),
    };

    private static CardDto CardToDto(CardInfo card) => new()
    {
        Title = card.Title,
        Type = card.Type.ToString(),
        From = card.From,
        To = card.To,
        ImagePath = card.ImagePath,
        ImageZoom = card.Frame.Zoom,
        ImageX = card.Frame.X,
        ImageY = card.Frame.Y,
        Note = card.Note,
        Tasks = card.Tasks.Select(t => new TaskDto { Text = t.Text, Done = t.Done }).ToList(),
        Calendar = CalendarToDto(card.Calendar),
        Blocks = card.Blocks.Select(b => BlockToDto(b)).ToList(),
    };

    private static CalendarDto CalendarToDto(CalendarData data) => new()
    {
        Month = data.Month.ToString(DateFormat, Inv),
        Days = data.Days.OrderBy(d => d).Select(d => d.ToString(DateFormat, Inv)).ToList(),
        Reminders = data.Reminders
            .OrderBy(r => r.Key)
            .Select(r => new ReminderDto { Date = r.Key.ToString(DateFormat, Inv), Text = r.Value })
            .ToList(),
    };

    private static TableDto TableToDto(TableData data) => new()
    {
        Rows = data.Rows,
        Cols = data.Cols,
        Cells = data.Cells
            .OrderBy(c => c.Key.Row)
            .ThenBy(c => c.Key.Col)
            .Select(c => new CellDto { Row = c.Key.Row, Col = c.Key.Col, Text = c.Value })
            .ToList(),
    };

    private static BlockDto BlockToDto(Block block) => new()
    {
        Kind = block.Kind.ToString(),
        Text = block.Text,
        Done = block.Done,
        Calendar = block.Calendar is null ? null : CalendarToDto(block.Calendar),
        Table = block.Table is null ? null : TableToDto(block.Table),
    };

    // ---------- Carregar ----------

    /// <summary>True se existia um arquivo de estado mas ele não pôde ser lido (a limpeza de imagens fica desligada).</summary>
    public static bool LoadFailed { get; private set; }

    /// <summary>Devolve as abas salvas, ou null se não houver arquivo (primeira execução) ou ele estiver ilegível.</summary>
    public static (List<TabInfo> Tabs, int Selected, List<DockClock> Clocks)? Load()
    {
        LoadFailed = false;

        try
        {
            if (!File.Exists(AppPaths.StateFile)) return null;

            var dto = JsonSerializer.Deserialize<StateDto>(File.ReadAllText(AppPaths.StateFile), Options);
            if (dto is null || dto.Tabs.Count == 0)
            {
                LoadFailed = true;
                return null;
            }

            var tabs = dto.Tabs.Select(t => TabFromDto(t)).ToList();
            var clocks = (dto.Clocks ?? new List<DockClock>())
                .Where(c => c is not null)
                .Select(c => c.Sanitized())
                .GroupBy(c => c.Id)
                .Select(g => g.First())
                .Take(DockClock.MaxClocks)
                .ToList();

            return (tabs, Math.Clamp(dto.SelectedTab, 0, tabs.Count - 1), clocks);
        }
        catch (Exception)
        {
            LoadFailed = true;

            // Arquivo corrompido: guarda uma cópia para não perder nada e começa do zero.
            try
            {
                File.Copy(AppPaths.StateFile, AppPaths.StateFile + ".bak", overwrite: true);
            }
            catch (Exception)
            {
                // sem permissão: segue sem a cópia
            }

            return null;
        }
    }

    /// <summary>
    /// Imagens dos cartões de um perfil (sem carregar o resto), para o fundo da tela de login no estilo do repouso.
    /// Não mexe em LoadFailed nem cria cópias: só lê.
    /// </summary>
    public static List<string> PeekCardImages(string dataDir)
    {
        try
        {
            var file = Path.Combine(dataDir, "state.json");
            if (!File.Exists(file)) return new List<string>();

            var dto = JsonSerializer.Deserialize<StateDto>(File.ReadAllText(file), Options);
            var images = Path.Combine(dataDir, "images");

            return dto?.Tabs
                .SelectMany(t => t.Cards)
                .Select(c => AppPaths.ResolveImage(c.ImagePath, images))
                .Where(p => !string.IsNullOrEmpty(p) && File.Exists(p))
                .Select(p => p!)
                .Distinct()
                .ToList() ?? new List<string>();
        }
        catch (Exception)
        {
            return new List<string>();
        }
    }

    /// <summary>Imagem do cartão em que o perfil parou (aba e cartão selecionados), ou null se ele não tem imagem.</summary>
    public static string? PeekCurrentCardImage(string dataDir)
    {
        try
        {
            var file = Path.Combine(dataDir, "state.json");
            if (!File.Exists(file)) return null;

            var dto = JsonSerializer.Deserialize<StateDto>(File.ReadAllText(file), Options);
            if (dto is null || dto.Tabs.Count == 0) return null;

            var tab = dto.Tabs[Math.Clamp(dto.SelectedTab, 0, dto.Tabs.Count - 1)];
            if (tab.Cards.Count == 0) return null;

            var card = tab.Cards[Math.Clamp(tab.CardIndex, 0, tab.Cards.Count - 1)];
            var path = AppPaths.ResolveImage(card.ImagePath, Path.Combine(dataDir, "images"));
            return !string.IsNullOrEmpty(path) && File.Exists(path) ? path : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static TabInfo TabFromDto(TabDto dto)
    {
        var tab = new TabInfo(dto.Name);
        foreach (var card in dto.Cards)
            tab.Cards.Add(CardFromDto(card));

        tab.CardIndex = Math.Clamp(dto.CardIndex, 0, Math.Max(0, tab.Cards.Count - 1));
        return tab;
    }

    private static CardInfo CardFromDto(CardDto dto)
    {
        // Cartão de Tabela antigo: vira um Misto com a mesma tabela como bloco (nada se perde).
        var legacyTable = dto.Type == "Table";
        var type = legacyTable ? CardType.Mixed
            : Enum.TryParse<CardType>(dto.Type, out var parsed) && Enum.IsDefined(parsed) ? parsed
            : CardType.Notes;

        var card = new CardInfo(dto.Title, type, dto.From, dto.To)
        {
            ImagePath = AppPaths.ResolveImage(dto.ImagePath), // a imagem em si só é carregada quando o cartão aparece (ImageCache)
            Frame = new ImageFrame { Zoom = dto.ImageZoom, X = dto.ImageX, Y = dto.ImageY }.Sanitized(),
            Note = dto.Note,
        };

        foreach (var task in dto.Tasks)
            card.Tasks.Add(new TaskItem { Text = task.Text, Done = task.Done });

        FillCalendar(card.Calendar, dto.Calendar);

        foreach (var block in dto.Blocks)
            card.Blocks.Add(BlockFromDto(block));

        if (legacyTable)
        {
            var table = new TableData();
            if (dto.Table is not null) FillTable(table, dto.Table);
            card.Blocks.Insert(0, new Block(BlockKind.Table) { Table = table });
        }

        return card;
    }

    private static Block BlockFromDto(BlockDto dto)
    {
        var kind = Enum.TryParse<BlockKind>(dto.Kind, out var parsed) ? parsed : BlockKind.Text;
        var block = new Block(kind) { Text = dto.Text, Done = dto.Done };

        if (dto.Calendar is not null)
        {
            block.Calendar = new CalendarData();
            FillCalendar(block.Calendar, dto.Calendar);
        }

        if (dto.Table is not null)
        {
            block.Table = new TableData();
            FillTable(block.Table, dto.Table);
        }

        return block;
    }

    private static void FillCalendar(CalendarData target, CalendarDto dto)
    {
        if (TryDate(dto.Month, out var month))
            target.Month = new DateOnly(month.Year, month.Month, 1);

        foreach (var text in dto.Days)
        {
            if (TryDate(text, out var day))
                target.Days.Add(day);
        }

        foreach (var reminder in dto.Reminders)
        {
            if (TryDate(reminder.Date, out var day) && !string.IsNullOrWhiteSpace(reminder.Text))
                target.Reminders[day] = reminder.Text;
        }
    }

    private static void FillTable(TableData target, TableDto dto)
    {
        target.Rows = Math.Max(1, dto.Rows);
        target.Cols = Math.Max(1, dto.Cols);

        foreach (var cell in dto.Cells)
            target.Cells[(cell.Row, cell.Col)] = cell.Text;
    }

    private static bool TryDate(string text, out DateOnly date) =>
        DateOnly.TryParseExact(text, DateFormat, Inv, DateTimeStyles.None, out date);
}
