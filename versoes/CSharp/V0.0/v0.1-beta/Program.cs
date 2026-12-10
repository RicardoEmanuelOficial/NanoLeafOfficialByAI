using Avalonia;

namespace NanoLeaf;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Só uma janela do app por vez: se já houver uma aberta, avisa ela (que vem para a frente) e sai.
        using var instance = SingleInstance.TryAcquire();
        if (instance is null)
        {
            SingleInstance.NotifyRunningInstance();
            return 0;
        }

        // Lista de perfis (na primeira vez depois de atualizar, os dados que já existiam viram o primeiro perfil).
        // Uma importação de backup preparada é aplicada quando alguém entra no perfil dela (veja StartSession).
        ProfileStore.Load();

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
