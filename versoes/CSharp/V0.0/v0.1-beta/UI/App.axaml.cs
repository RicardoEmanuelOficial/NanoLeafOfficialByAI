using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;

namespace NanoLeaf;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // Fontes importadas pelo usuário (pasta "fonts" do app): precisam estar registradas antes da primeira janela.
        try
        {
            FontManager.Current.AddFontCollection(ImportedFontCollection.Instance);
        }
        catch (Exception)
        {
            // sem fontes importadas: o app segue com as do sistema
        }

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();

        base.OnFrameworkInitializationCompleted();
    }
}
