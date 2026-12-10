using System.IO.Pipes;

namespace NanoLeaf;

/// <summary>
/// Garante uma única janela do app. A primeira cópia segura um arquivo de trava (que o sistema solta
/// sozinho se o app fechar ou travar) e escuta um canal local; uma segunda cópia não consegue a trava,
/// manda um "show" por esse canal e fecha. Funciona igual no Windows, Linux e macOS.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private static readonly string PipeName =
        "NanoLeaf-" + new string(Environment.UserName.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());

    private readonly FileStream? _lock;
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Disparado (fora da thread da interface) quando outra cópia tentou abrir; a janela deve vir para a frente.</summary>
    public static event Action? ShowRequested;

    private SingleInstance(FileStream? lockStream)
    {
        _lock = lockStream;
    }

    /// <summary>Devolve null se já existe outra janela aberta.</summary>
    public static SingleInstance? TryAcquire()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.RootDir);
        }
        catch (Exception)
        {
            return Start(null); // sem como criar a pasta: deixa abrir mesmo assim
        }

        FileStream stream;
        try
        {
            stream = new FileStream(
                Path.Combine(AppPaths.RootDir, "instance.lock"),
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None);
        }
        catch (IOException)
        {
            return null; // a trava está com outra cópia do app
        }
        catch (Exception)
        {
            return Start(null); // sem permissão para o arquivo: não é motivo para impedir o app
        }

        return Start(stream);
    }

    private static SingleInstance Start(FileStream? stream)
    {
        var instance = new SingleInstance(stream);
        instance.Listen();
        return instance;
    }

    /// <summary>Chamado pela segunda cópia: pede para a primeira vir para a frente.</summary>
    public static void NotifyRunningInstance()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(1500);

            using var writer = new StreamWriter(client) { AutoFlush = true };
            writer.WriteLine("show");
        }
        catch (Exception)
        {
            // A outra cópia ainda está abrindo ou não responde: não há mais nada a fazer, só sair.
        }
    }

    private void Listen()
    {
        var token = _stop.Token;

        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(
                        PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(token);

                    using var reader = new StreamReader(server);
                    var line = await reader.ReadLineAsync(token);
                    if (line == "show") ShowRequested?.Invoke();
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception)
                {
                    try
                    {
                        await Task.Delay(1000, token); // evita um laço apertado se o canal der erro
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
        }, token);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _lock?.Dispose();
    }
}
