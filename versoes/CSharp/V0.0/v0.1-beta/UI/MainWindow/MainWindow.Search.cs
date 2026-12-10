using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace NanoLeaf;

// Busca rápida (Alt+Q), no estilo do Spotlight do macOS: procura cartões em todas as abas, pelo título e pelo
// conteúdo (tarefas, anotações, blocos do Misto, lembretes do calendário e células de tabelas). Cada resultado
// mostra a aba do cartão no canto direito. ↑ ↓ escolhem, Enter abre o cartão, Esc (ou Alt+Q de novo) fecha.
// A busca ignora acentos e maiúsculas, e cada palavra digitada precisa aparecer no cartão.
public partial class MainWindow
{
    // Um cartão pronto para a busca: os textos dele já "dobrados" (sem acento e em minúsculas) uma vez só,
    // ao abrir a busca, e não a cada letra digitada.
    private sealed record SearchEntry(TabInfo Tab, int TabOrder, CardInfo Card, int CardOrder,
        string FoldedTitle, string FoldedType, List<string> Texts, List<string> FoldedTexts);

    // Score: 0 título começa com o texto · 1 uma palavra do título começa com ele · 2 título contém · 3 todas as
    // palavras no título · 4 o texto aparece no conteúdo · 5 as palavras aparecem espalhadas · 6 tipo do cartão.
    // TextIndex: em qual texto do conteúdo achou (para mostrar o trecho), ou -1.
    private sealed record SearchHit(SearchEntry Entry, int Score, int TextIndex, string Needle);

    private const int MaxSearchResults = 40;
    private const int SearchThumbSize = 40;
    private const int SearchThumbWidth = 160; // largura com que a imagem é carregada para a miniatura

    private List<SearchEntry> _searchIndex = new();
    private readonly List<(Button Row, SearchHit Hit)> _searchRows = new();
    private int _searchSelected = -1;
    private int _searchToken; // cada lista nova de resultados: miniaturas atrasadas da lista anterior são ignoradas

    private void InitSearch()
    {
        SearchIcon.Child = Ui.Magnifier(20, 2, "#9AA29E");
        Ui.OnText(SearchBox, _ => RunSearch());
        Ui.Hook(SearchBox, OnSearchKey);
    }

    private void ToggleSearch()
    {
        if (Overlay.IsVisible && SearchPanel.IsVisible) CloseSearch();
        else OpenSearch();
    }

    private void OpenSearch()
    {
        if (!SessionLive || _diaryActive || _restActive || _loginActive) return;

        BuildSearchIndex();

        // Como no Spotlight: a última busca continua lá, toda selecionada (digitar substitui).
        RunSearch();
        SearchPanel.Margin = new Thickness(0, Math.Clamp(Bounds.Height * 0.16, 48, 220), 0, 0);
        ShowPanel(SearchPanel, CloseSearch);
        Scrim.Opacity = 0.6; // escurece menos que os outros painéis: a tela continua à vista

        Dispatcher.UIThread.Post(() =>
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
        });
    }

    private void CloseSearch()
    {
        HideOverlay();

        // Solta as miniaturas e o índice (o texto digitado fica para a próxima vez).
        _searchToken++;
        SearchResults.Children.Clear();
        _searchRows.Clear();
        _searchSelected = -1;
        _searchIndex = new List<SearchEntry>();
    }

    private void OnSearchKey(KeyEventArgs e)
    {
        // Busca fechada: não mexe em tecla nenhuma. (Antes o campo continuava com o foco depois de fechar e "comia"
        // o Esc e as setas do cartão aberto pela busca.)
        if (!Overlay.IsVisible || !SearchPanel.IsVisible) return;

        switch (e.Key)
        {
            case Key.Down:
                e.Handled = true;
                MoveSearchSelection(+1);
                break;
            case Key.Up:
                e.Handled = true;
                MoveSearchSelection(-1);
                break;
            case Key.PageDown:
                e.Handled = true;
                MoveSearchSelection(+6);
                break;
            case Key.PageUp:
                e.Handled = true;
                MoveSearchSelection(-6);
                break;
            case Key.Enter:
                e.Handled = true;
                if (_searchSelected >= 0 && _searchSelected < _searchRows.Count)
                    OpenSearchHit(_searchRows[_searchSelected].Hit);
                break;
            case Key.Escape:
                e.Handled = true;
                CloseSearch();
                break;
        }
    }

    // ---------- Índice e busca ----------

    private void BuildSearchIndex()
    {
        var list = new List<SearchEntry>();

        for (var t = 0; t < _tabs.Count; t++)
        {
            var tab = _tabs[t];
            for (var c = 0; c < tab.Cards.Count; c++)
            {
                var card = tab.Cards[c];
                var texts = SearchTexts(card)
                    .Select(OneLine)
                    .Where(text => text.Length > 0)
                    .Distinct()
                    .ToList();

                list.Add(new SearchEntry(tab, t, card, c, Fold(card.Title), Fold(TypeName(card.Type)),
                    texts, texts.Select(Fold).ToList()));
            }
        }

        _searchIndex = list;
    }

    // Todo o texto de um cartão, uma linha por item (a ordem é a de quem lê o cartão).
    private static IEnumerable<string> SearchTexts(CardInfo card)
    {
        foreach (var task in card.Tasks) yield return task.Text;
        foreach (var line in Lines(card.Note)) yield return line;
        foreach (var reminder in Reminders(card.Calendar)) yield return reminder;

        foreach (var block in card.Blocks)
        {
            foreach (var line in Lines(block.Text)) yield return line;
            if (block.Calendar is { } calendar)
            {
                foreach (var reminder in Reminders(calendar)) yield return reminder;
            }

            if (block.Table is { } table)
            {
                foreach (var cell in table.Cells.OrderBy(p => p.Key.Row).ThenBy(p => p.Key.Col))
                    yield return cell.Value;
            }
        }

        static IEnumerable<string> Lines(string? text) =>
            string.IsNullOrEmpty(text) ? Array.Empty<string>() : text.Split('\n');

        static IEnumerable<string> Reminders(CalendarData calendar) =>
            calendar.Reminders.OrderBy(p => p.Key).Select(p => p.Value);
    }

    private static string OneLine(string text) =>
        string.Join(' ', text.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));

    private void RunSearch()
    {
        var query = (SearchBox.Text ?? string.Empty).Trim();
        var words = Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (words.Length == 0)
        {
            ShowSearchResults(new List<SearchHit>(), words, empty: true);
            return;
        }

        var phrase = string.Join(' ', words);
        var current = _tabs.Count > 0 ? Current : null;

        var hits = _searchIndex
            .Select(entry => MatchSearch(entry, words, phrase))
            .OfType<SearchHit>()
            .OrderBy(hit => hit.Score)
            .ThenBy(hit => hit.Entry.Tab == current ? 0 : 1) // empate: a aba atual primeiro
            .ThenBy(hit => hit.Entry.TabOrder)
            .ThenBy(hit => hit.Entry.CardOrder)
            .ToList();

        ShowSearchResults(hits, words, empty: false);
    }

    private static SearchHit? MatchSearch(SearchEntry entry, string[] words, string phrase)
    {
        var title = entry.FoldedTitle;

        if (title.StartsWith(phrase, StringComparison.Ordinal)) return new SearchHit(entry, 0, -1, phrase);
        if (title.Contains(" " + phrase, StringComparison.Ordinal)) return new SearchHit(entry, 1, -1, phrase);
        if (title.Contains(phrase, StringComparison.Ordinal)) return new SearchHit(entry, 2, -1, phrase);
        if (words.All(w => title.Contains(w, StringComparison.Ordinal))) return new SearchHit(entry, 3, -1, phrase);

        var texts = entry.FoldedTexts;

        // O texto inteiro num item do conteúdo.
        var index = texts.FindIndex(t => t.Contains(phrase, StringComparison.Ordinal));
        if (index >= 0) return new SearchHit(entry, 4, index, phrase);

        // Cada palavra em algum lugar (título ou conteúdo). O trecho mostrado é o da primeira palavra que não está no título.
        if (words.All(w => title.Contains(w, StringComparison.Ordinal) || texts.Any(t => t.Contains(w, StringComparison.Ordinal))))
        {
            var word = words.FirstOrDefault(w => !title.Contains(w, StringComparison.Ordinal)) ?? words[0];
            return new SearchHit(entry, 5, texts.FindIndex(t => t.Contains(word, StringComparison.Ordinal)), word);
        }

        // Pelo tipo ("tarefas", "anotação", "misto"): todas as palavras no título ou no nome do tipo.
        var withType = title + " " + entry.FoldedType;
        if (words.All(w => withType.Contains(w, StringComparison.Ordinal))) return new SearchHit(entry, 6, -1, phrase);

        return null;
    }

    // ---------- Lista de resultados ----------

    private void ShowSearchResults(List<SearchHit> hits, string[] words, bool empty)
    {
        var token = ++_searchToken;
        SearchResults.Children.Clear();
        _searchRows.Clear();

        var total = _searchIndex.Count;
        var tabsWithCards = _searchIndex.Select(e => e.Tab).Distinct().Count();

        foreach (var hit in hits.Take(MaxSearchResults))
        {
            var row = MakeSearchRow(hit, words, token);
            var index = _searchRows.Count;
            row.Click += (_, _) => OpenSearchHit(hit);
            // O mouse também escolhe, mas só quando ele se mexe (a lista mudando embaixo dele parado não conta).
            row.PointerMoved += (_, _) =>
            {
                if (_searchSelected != index) SetSearchSelection(index, scroll: false);
            };

            SearchResults.Children.Add(row);
            _searchRows.Add((row, hit));
        }

        SearchScroll.IsVisible = _searchRows.Count > 0;
        SearchDivider.IsVisible = !empty || total == 0;
        SearchScroll.Offset = default;

        if (total == 0)
        {
            SearchEmpty.Text = "Ainda não há cartões. Crie um com “+ Cartão” na barra de baixo.";
            SearchEmpty.IsVisible = true;
        }
        else if (!empty && hits.Count == 0)
        {
            SearchEmpty.Text = "Nenhum cartão encontrado. A busca procura no título e no conteúdo dos cartões de todas as abas.";
            SearchEmpty.IsVisible = true;
        }
        else
        {
            SearchEmpty.IsVisible = false;
        }

        SearchCount.Text = empty
            ? $"{Plural(total, "cartão", "cartões")} em {Plural(tabsWithCards, "aba", "abas")}"
            : hits.Count > MaxSearchResults
                ? $"{MaxSearchResults} de {hits.Count} resultados"
                : Plural(hits.Count, "resultado", "resultados");

        _searchSelected = -1;
        SetSearchSelection(_searchRows.Count > 0 ? 0 : -1, scroll: false);
    }

    private static string Plural(int count, string one, string many) => $"{count} {(count == 1 ? one : many)}";

    private Button MakeSearchRow(SearchHit hit, string[] words, int token)
    {
        var entry = hit.Entry;
        var card = entry.Card;

        // Miniatura: a imagem do cartão (carregada em segundo plano) ou o degradê dele.
        var thumb = new Border
        {
            Width = SearchThumbSize,
            Height = SearchThumbSize,
            CornerRadius = new CornerRadius(10),
            ClipToBounds = true,
            VerticalAlignment = VerticalAlignment.Center,
            Background = CardBackground(card.From, card.To, null, null, 1),
        };
        LoadSearchThumb(thumb, card, token);

        var title = new TextBlock
        {
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brush.Parse("#E8E6E1"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        AddHighlighted(title, card.Title, words);

        var detail = new TextBlock
        {
            FontSize = 12,
            Foreground = Brush.Parse("#9AA29E"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        detail.Inlines?.Add(new Run(TypeName(card.Type)));
        if (hit.TextIndex >= 0 && hit.TextIndex < entry.Texts.Count)
        {
            detail.Inlines?.Add(new Run("  ·  "));
            AddHighlighted(detail, Snippet(entry.Texts[hit.TextIndex], hit.Needle), words);
        }

        var info = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 12, 0),
        };
        info.Children.Add(title);
        info.Children.Add(detail);

        // A aba do cartão, no canto direito da faixa.
        var tab = new Border
        {
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(10, 3),
            MaxWidth = 170,
            VerticalAlignment = VerticalAlignment.Center,
            Background = Brush.Parse(entry.Tab == Current ? "#2A2420" : "#1B211E"),
            BorderBrush = Brush.Parse(entry.Tab == Current ? "#5A4A3C" : "#2E3532"),
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = entry.Tab.Name,
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                Foreground = Brush.Parse("#C9C4BA"),
                TextTrimming = TextTrimming.CharacterEllipsis,
            },
        };
        ToolTip.SetTip(tab, entry.Tab == Current ? $"Aba “{entry.Tab.Name}” (a aba atual)" : $"Aba “{entry.Tab.Name}”");

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        Grid.SetColumn(info, 1);
        Grid.SetColumn(tab, 2);
        grid.Children.Add(thumb);
        grid.Children.Add(info);
        grid.Children.Add(tab);

        var row = new Button
        {
            Content = grid,
            Padding = new Thickness(10, 8),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Focusable = false, // o teclado fica no campo de busca
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        row.Classes.Add("menuitem");
        return row;
    }

    private void LoadSearchThumb(Border thumb, CardInfo card, int token)
    {
        var path = card.ImagePath;
        if (string.IsNullOrEmpty(path)) return;

        if (ImageCache.TryGet(path, SearchThumbWidth, out var cached) && cached is not null)
        {
            thumb.Background = CardBackground(card.From, card.To, cached, card.Frame, 1);
            return;
        }

        var frame = card.Frame;
        _ = Task.Run(() => ImageCache.Get(path, SearchThumbWidth)).ContinueWith(task =>
        {
            if (task.IsCompletedSuccessfully && task.Result is { } bitmap)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (token == _searchToken) thumb.Background = CardBackground(card.From, card.To, bitmap, frame, 1);
                });
            }
        }, TaskScheduler.Default);
    }

    // Um pedaço de ~70 letras em volta do que foi achado, com "…" onde foi cortado.
    private static string Snippet(string text, string needle)
    {
        const int width = 70;
        if (text.Length <= width) return text;

        var (folded, map) = FoldMapped(text);
        var at = folded.IndexOf(needle, StringComparison.Ordinal);
        var start = at < 0 ? 0 : map[at];

        var from = Math.Max(0, start - 24);
        var to = Math.Min(text.Length, from + width);
        from = Math.Max(0, to - width);

        // Não corta palavras no meio.
        if (from > 0)
        {
            var space = text.IndexOf(' ', from);
            if (space >= 0 && space < start) from = space + 1;
        }

        if (to < text.Length)
        {
            var space = text.LastIndexOf(' ', to - 1);
            if (space > start) to = space;
        }

        return (from > 0 ? "…" : string.Empty) + text[from..to].Trim() + (to < text.Length ? "…" : string.Empty);
    }

    // Escreve o texto no TextBlock com as palavras buscadas em destaque (na cor de destaque do app).
    private static void AddHighlighted(TextBlock target, string text, string[] words)
    {
        var inlines = target.Inlines;
        if (inlines is null)
        {
            target.Text = text;
            return;
        }

        var (folded, map) = FoldMapped(text);
        var marked = new bool[text.Length];

        foreach (var word in words)
        {
            for (var at = folded.IndexOf(word, StringComparison.Ordinal); at >= 0;
                 at = folded.IndexOf(word, at + word.Length, StringComparison.Ordinal))
            {
                var first = map[at];
                var last = map[at + word.Length - 1];
                for (var i = first; i <= last; i++) marked[i] = true;
            }
        }

        var accent = Brush.Parse("#E8B993");
        var position = 0;
        while (position < text.Length)
        {
            var highlighted = marked[position];
            var end = position;
            while (end < text.Length && marked[end] == highlighted) end++;

            var run = new Run(text[position..end]);
            if (highlighted) run.Foreground = accent;
            inlines.Add(run);
            position = end;
        }
    }

    // Igual ao Fold (sem acento, minúsculas), mas guardando de qual letra do texto original veio cada letra.
    private static (string Folded, int[] Map) FoldMapped(string text)
    {
        var builder = new System.Text.StringBuilder(text.Length);
        var map = new List<int>(text.Length);

        for (var i = 0; i < text.Length; i++)
        {
            // Emoji e outros caracteres de dois "char" (par substituto) passam inteiros, sem mudar.
            if (char.IsSurrogate(text[i]))
            {
                builder.Append(text[i]);
                map.Add(i);
                continue;
            }

            foreach (var c in Fold(text[i].ToString()))
            {
                builder.Append(c);
                map.Add(i);
            }
        }

        return (builder.ToString(), map.ToArray());
    }

    // ---------- Escolha e abertura ----------

    private void MoveSearchSelection(int step)
    {
        if (_searchRows.Count == 0) return;

        var next = _searchSelected < 0 ? 0 : Math.Clamp(_searchSelected + step, 0, _searchRows.Count - 1);
        SetSearchSelection(next, scroll: true);
    }

    private void SetSearchSelection(int index, bool scroll)
    {
        if (_searchSelected >= 0 && _searchSelected < _searchRows.Count)
            SetSelected(_searchRows[_searchSelected].Row, false);

        _searchSelected = index;
        if (index < 0 || index >= _searchRows.Count) return;

        var row = _searchRows[index].Row;
        SetSelected(row, true);
        if (scroll) row.BringIntoView();
    }

    // Vai até a aba e o cartão e abre o cartão (se já estiver dentro de outro cartão, troca para ele).
    // Guarda onde você estava antes: ao sair do cartão encontrado, volta para lá (veja LeaveInterior).
    private void OpenSearchHit(SearchHit hit)
    {
        var tab = hit.Entry.Tab;
        var card = hit.Entry.Card;
        CloseSearch();

        var tabIndex = _tabs.IndexOf(tab);
        var cardIndex = tabIndex < 0 ? -1 : tab.Cards.IndexOf(card);
        if (cardIndex < 0) return; // foi excluído enquanto a busca estava aberta

        // Uma busca feita de dentro de um cartão que já veio de outra busca mantém o lugar original.
        var before = TakeSearchReturn() ?? CurrentNav();

        if (_interiorOpen)
        {
            if (tabIndex == _tabIndex && cardIndex == Current.CardIndex)
            {
                // já está aberto: continua lembrando de onde veio
                if (before != CurrentNav()) RememberSearchReturn(before, card);
                return;
            }

            _interiorTween?.Complete(); // o cartão ainda estava abrindo: termina a abertura antes de trocar

            var step = tabIndex == _tabIndex && cardIndex < Current.CardIndex ? -1 : +1;
            if (tabIndex != _tabIndex)
            {
                _tabIndex = tabIndex;
                SwitchChrome();
            }

            tab.CardIndex = cardIndex;
            RecordNav();
            TransitionInterior(step);
            RememberSearchReturn(before, card);
            return;
        }

        if (tabIndex != _tabIndex)
        {
            _tabIndex = tabIndex;
            SwitchChrome();
        }

        tab.CardIndex = cardIndex;
        Refresh();      // o carrossel já mostra o cartão (a abertura parte dele)
        OpenInterior(); // grava a etapa no histórico (Voltar volta para onde você estava)
        RememberSearchReturn(before, card);
    }

    // ---------- Sair do cartão aberto pela busca ----------

    private NavEntry? _searchReturn;   // onde você estava antes da busca (aba, cartão e se estava dentro dele)
    private CardInfo? _searchOpened;   // o cartão que a busca abriu

    private void RememberSearchReturn(NavEntry before, CardInfo opened)
    {
        _searchReturn = before;
        _searchOpened = opened;
    }

    private void ForgetSearchReturn()
    {
        _searchReturn = null;
        _searchOpened = null;
    }

    // Devolve (e esquece) o lugar de antes da busca, se ainda estiver dentro do cartão que a busca abriu e o lugar
    // ainda existir. Se você foi para outro cartão com as setas, sair funciona como sempre.
    private NavEntry? TakeSearchReturn()
    {
        var back = _searchReturn;
        var opened = _searchOpened;
        ForgetSearchReturn();

        if (back is null || !_interiorOpen || !ReferenceEquals(CurrentCard, opened) || !IsValidNav(back)) return null;
        return back;
    }

    /// <summary>
    /// Sair do cartão (Esc ou o botão "Voltar" do cartão). Se ele foi aberto pela busca rápida, volta para onde
    /// você estava antes de buscar: o mesmo cartão no carrossel ou, se estava dentro de outro cartão, de volta nele.
    /// </summary>
    private void LeaveInterior()
    {
        if (TakeSearchReturn() is { } back)
        {
            RestoreNav(back);
            RecordNav(); // a volta conta como uma etapa no histórico (os botões do mouse continuam certos)
            return;
        }

        CloseInterior();
    }
}
