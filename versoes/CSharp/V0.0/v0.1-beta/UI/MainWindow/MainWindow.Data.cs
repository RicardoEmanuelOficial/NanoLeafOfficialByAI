using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace NanoLeaf;

// Configurações > Dados (backup e importação) e Aparência > Fonte.
public partial class MainWindow
{
    private const string DefaultFontLabel = "Inter (padrão)";

    private static FilePickerFileType BackupFileType => new("Backup do Nano Leaf (.zip)") { Patterns = new[] { "*.zip" } };

    // ---------- Fontes: a do app, a de dentro dos cartões e a de dentro dos diários ----------

    // Item da lista de fontes: o texto mostrado, o valor guardado nas configurações e a fonte da prévia.
    // Na lista do app, null = Inter (padrão); nas de cartões e diários, null = "Igual à do app".
    private sealed record FontChoice(string Label, string? Value, FontFamily Family);

    private const string SameAsAppLabel = "Igual à do app";

    private bool _fontComboBusy;

    private static FilePickerFileType FontFileType => new("Fontes (.ttf, .otf)") { Patterns = new[] { "*.ttf", "*.otf" } };

    private void InitFont()
    {
        // Cada fonte aparece escrita com ela mesma, para dar uma prévia.
        foreach (var combo in new[] { FontCombo, CardFontCombo, DiaryFontCombo })
        {
            combo.ItemTemplate = new FuncDataTemplate<FontChoice>((choice, _) => new TextBlock
            {
                Text = choice?.Label ?? string.Empty,
                FontFamily = choice?.Family ?? new FontFamily("Inter"),
            });
        }

        FontCombo.SelectionChanged += (_, _) =>
        {
            if (_fontComboBusy || FontCombo.SelectedItem is not FontChoice choice) return;

            _settings.FontName = choice.Value;
            _settings.Save();
            ApplyFont(choice.Value);

            // "Igual à do app" nas outras listas passa a mostrar a fonte nova (depois que esta lista fechar).
            Dispatcher.UIThread.Post(() => LoadFontChoices(appList: false));
        };

        CardFontCombo.SelectionChanged += (_, _) =>
        {
            if (_fontComboBusy || CardFontCombo.SelectedItem is not FontChoice choice) return;

            _settings.CardFontName = choice.Value;
            _settings.Save();
            ApplyAreaFonts();
        };

        DiaryFontCombo.SelectionChanged += (_, _) =>
        {
            if (_fontComboBusy || DiaryFontCombo.SelectedItem is not FontChoice choice) return;

            _settings.DiaryFontName = choice.Value;
            _settings.Save();
            ApplyAreaFonts();
        };

        FontImport.Click += async (_, _) => await ImportFontAsync();

        LoadFontChoices();
    }

    // Monta as listas (Inter, as importadas e as instaladas) e seleciona a fonte salva de cada uma. Uma fonte que
    // não existe mais (importada e apagada, ou desinstalada) volta para a padrão da lista.
    private void LoadFontChoices(bool appList = true)
    {
        var installed = FontManager.Current.SystemFonts
            .Select(f => f.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n) && !string.Equals(n, "Inter", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var imported = ImportedFontCollection.Instance.FamilyNames
            .Select(n => (Label: n + "  (importada)", Value: ImportedFontCollection.FamilyFor(n)))
            .ToList();

        List<FontChoice> Build(bool sameAsApp)
        {
            var list = new List<FontChoice>();

            if (sameAsApp)
            {
                list.Add(new FontChoice(SameAsAppLabel, null, FontFamilyFor(FontValueFor(_settings))));
                list.Add(new FontChoice("Inter", "Inter", new FontFamily("Inter")));
            }
            else
            {
                list.Add(new FontChoice(DefaultFontLabel, null, new FontFamily("Inter")));
            }

            list.AddRange(imported.Select(i => new FontChoice(i.Label, i.Value, new FontFamily(i.Value))));
            list.AddRange(installed.Select(n => new FontChoice(n, n, new FontFamily(n))));
            return list;
        }

        if (appList) FillFontCombo(FontCombo, Build(false), FontValueFor(_settings));
        FillFontCombo(CardFontCombo, Build(true), UsableFont(_settings.CardFontName));
        FillFontCombo(DiaryFontCombo, Build(true), UsableFont(_settings.DiaryFontName));

        if (appList) ApplyFont(FontValueFor(_settings));
        ApplyAreaFonts();
    }

    private void FillFontCombo(ComboBox combo, List<FontChoice> choices, string? wanted)
    {
        var selected = choices.FirstOrDefault(c => c.Value is not null && string.Equals(c.Value, wanted, StringComparison.OrdinalIgnoreCase))
                       ?? choices[0];

        _fontComboBusy = true;
        try
        {
            combo.ItemsSource = choices;
            combo.SelectedItem = selected;
        }
        finally
        {
            _fontComboBusy = false;
        }
    }

    // A fonte da janela é herdada por todo o texto que não define a própria.
    private void ApplyFont(string? value) => FontFamily = FontFamilyFor(value);

    // Dentro dos cartões (título e conteúdo do interior) e dos diários (título e texto da página).
    // Sem escolha ("Igual à do app"), essas partes voltam a herdar a fonte da janela.
    private void ApplyAreaFonts()
    {
        var card = UsableFont(_settings.CardFontName);
        var diary = UsableFont(_settings.DiaryFontName);

        SetAreaFont(InteriorTitle, card);
        SetAreaFont(InteriorBody, card);
        SetAreaFont(DiaryPageTitle, diary);
        SetAreaFont(DiaryEditorHost, diary);
    }

    private static void SetAreaFont(Control target, string? value)
    {
        if (value is null) target.ClearValue(TextElement.FontFamilyProperty);
        else target.SetValue(TextElement.FontFamilyProperty, FontFamilyFor(value));
    }

    private static FontFamily FontFamilyFor(string? value) =>
        string.IsNullOrEmpty(value) ? new FontFamily("Inter") : new FontFamily(value);

    /// <summary>
    /// Uma fonte salva, pronta para usar: uma importada que não existe mais, ou nenhuma, vira null
    /// (= a padrão do lugar: Inter no app, "igual à do app" nos cartões e diários).
    /// </summary>
    private static string? UsableFont(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (!ImportedFontCollection.IsImported(value)) return value;

        var family = value[(ImportedFontCollection.KeyText.Length + 1)..];
        return ImportedFontCollection.Instance.FamilyNames.Contains(family, StringComparer.OrdinalIgnoreCase) ? value : null;
    }

    /// <summary>A fonte do app de um perfil (também usada na tela de login).</summary>
    private static string? FontValueFor(AppSettings? settings) => UsableFont(settings?.FontName);

    // Copia um .ttf/.otf para a pasta "fonts" do app (vale para todos os perfis) e põe nas três listas.
    private async Task ImportFontAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Importar fonte",
            AllowMultiple = false,
            FileTypeFilter = new[] { FontFileType },
        });

        if (files.Count == 0) return;

        var path = files[0].TryGetLocalPath();
        if (path is null)
        {
            SetFontStatus("Não foi possível abrir esse arquivo.");
            return;
        }

        var family = ImportedFontCollection.Instance.Import(path, out var problem);
        if (family is null)
        {
            SetFontStatus(problem ?? "Não foi possível importar a fonte.");
            return;
        }

        LoadFontChoices();
        SetFontStatus($"“{family}” importada: escolha onde usar nas listas acima (app, cartões ou diários).");
    }

    private void SetFontStatus(string message)
    {
        FontImportStatus.Text = message;
        FontImportStatus.IsVisible = true;
    }

    // ---------- Backup e importação ----------

    private void InitData()
    {
        DataFolderText.Text = _dataDir;
        BackupExport.Click += async (_, _) => await ExportBackupAsync();
        BackupImport.Click += async (_, _) => await ImportBackupAsync();
    }

    private void SetDataStatus(string message)
    {
        DataStatus.Text = message;
        DataStatus.IsVisible = true;
    }

    // Tudo que está só na memória vai para o disco antes de copiar os arquivos.
    private void FlushForBackup()
    {
        SaveStateNow();
        _settings.Save();
        SaveDiariesOnExit();
    }

    private async Task ExportBackupAsync()
    {
        BackupExport.IsEnabled = false;
        try
        {
            FlushForBackup();

            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Salvar backup do Nano Leaf",
                SuggestedFileName = $"NanoLeaf-backup-{DateTime.Now:yyyy-MM-dd}",
                DefaultExtension = "zip",
                FileTypeChoices = new[] { BackupFileType },
            });

            if (file is null) return;

            await using (var stream = await file.OpenWriteAsync())
            {
                await Task.Run(() => BackupService.Export(stream));
            }

            var where = file.TryGetLocalPath();
            SetDataStatus(where is null ? "Backup salvo." : $"Backup salvo em {where}.");
            ShowToast("Backup", "Backup salvo com sucesso.");
        }
        catch (Exception ex)
        {
            SetDataStatus("Não foi possível salvar o backup: " + ex.Message);
            ShowToast("Backup", "Não foi possível salvar o backup: " + ex.Message);
        }
        finally
        {
            BackupExport.IsEnabled = true;
        }
    }

    private async Task ImportBackupAsync()
    {
        BackupImport.IsEnabled = false;
        try
        {
            var proceed = await ConfirmAsync(
                "Importar backup",
                "Importar substitui tudo o que está neste perfil agora (abas, cartões, diários, configurações) pelo conteúdo do backup. " +
                "Os outros perfis não mudam. Uma cópia dos dados atuais fica na pasta “pre-import” do perfil. Continuar?",
                "Continuar");

            if (!proceed) return;

            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Escolher backup do Nano Leaf",
                AllowMultiple = false,
                FileTypeFilter = new[] { BackupFileType },
            });

            if (files.Count == 0) return;

            // Copia para um arquivo temporário (o seletor nem sempre dá um caminho de disco) e confere.
            var temp = Path.Combine(Path.GetTempPath(), "nanoleaf-import-" + Guid.NewGuid().ToString("N") + ".zip");
            (bool Ok, string Message) result;
            try
            {
                await using (var source = await files[0].OpenReadAsync())
                await using (var destination = File.Create(temp))
                {
                    await source.CopyToAsync(destination);
                }

                result = await Task.Run(() => BackupService.StageImport(temp));
            }
            finally
            {
                try { File.Delete(temp); } catch (Exception) { }
            }

            SetDataStatus(result.Message);

            if (!result.Ok)
            {
                ShowToast("Importar backup", result.Message);
                return;
            }

            if (await ConfirmAsync("Backup pronto", "O backup foi conferido. Para concluir a importação, saia deste perfil e entre nele de novo. Sair agora?", "Sair do perfil"))
                SwitchProfile(); // ao sair, o app salva o estado atual; a importação o substitui quando você entrar de novo
            else
                ShowToast("Importar backup", "A importação termina na próxima vez que você entrar neste perfil.");
        }
        catch (Exception ex)
        {
            SetDataStatus("Não foi possível importar o backup: " + ex.Message);
            ShowToast("Importar backup", "Não foi possível importar o backup: " + ex.Message);
        }
        finally
        {
            BackupImport.IsEnabled = true;
        }
    }
}
