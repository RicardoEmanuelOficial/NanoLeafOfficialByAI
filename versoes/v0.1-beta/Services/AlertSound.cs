using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NanoLeaf;

/// <summary>
/// Toca um arquivo WAV (os sons dos relógios, veja ClockSounds) sem biblioteca de áudio. Melhor esforço: se o
/// sistema não tiver como tocar, fica só o aviso na tela e o app segue normal.
/// Windows: PlaySound (winmm, já vem no sistema). macOS: afplay. Linux: paplay (PulseAudio/PipeWire), pw-play
/// ou aplay (ALSA), o primeiro que funcionar.
/// Um som por vez: tocar outro (ou Stop) interrompe o anterior, então um som importado longo para na hora
/// em que o toque do relógio é desligado.
/// </summary>
internal static class AlertSound
{
    private static readonly object Gate = new();
    private static Process? _process;     // macOS / Linux: o tocador do som atual
    private static int _generation;       // muda a cada Play/Stop: um som antigo que ainda ia começar desiste
    private static string? _linuxPlayer;  // o tocador que funcionou da última vez (tenta ele primeiro)

    private const uint SndAsync = 0x0001;
    private const uint SndNoDefault = 0x0002;
    private const uint SndFilename = 0x00020000;

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(string? sound, IntPtr module, uint flags);

    public static void Play(string? file)
    {
        if (string.IsNullOrEmpty(file)) return;

        int generation;
        lock (Gate)
        {
            generation = ++_generation;
            KillCurrent();
        }

        _ = Task.Run(() =>
        {
            try
            {
                if (OperatingSystem.IsWindows()) PlayWindows(file, generation);
                else PlayWithProgram(file, generation);
            }
            catch (Exception)
            {
                // sem som neste sistema: o aviso na tela continua
            }
        });
    }

    public static void Stop()
    {
        lock (Gate)
        {
            _generation++;
            KillCurrent();
        }

        if (!OperatingSystem.IsWindows()) return;

        try
        {
            PlaySound(null, IntPtr.Zero, 0); // para o som assíncrono que estiver tocando
        }
        catch (Exception)
        {
            // winmm indisponível
        }
    }

    private static void PlayWindows(string file, int generation)
    {
        lock (Gate)
        {
            if (generation != _generation) return; // pararam (ou pediram outro som) antes de começar
            PlaySound(file, IntPtr.Zero, SndAsync | SndFilename | SndNoDefault);
        }
    }

    private static IEnumerable<(string Program, string[] Args)> Players()
    {
        if (OperatingSystem.IsMacOS())
        {
            yield return ("afplay", Array.Empty<string>());
            yield break;
        }

        var all = new List<(string Program, string[] Args)>
        {
            ("paplay", Array.Empty<string>()),
            ("pw-play", Array.Empty<string>()),
            ("aplay", new[] { "-q" }),
        };

        // O que funcionou antes vai primeiro (não perde tempo com os que faltam neste sistema).
        var known = _linuxPlayer;
        foreach (var player in all.OrderBy(p => p.Program == known ? 0 : 1))
            yield return player;
    }

    private static void PlayWithProgram(string file, int generation)
    {
        var limit = (int)(ClockSounds.DurationSeconds(file) * 1000) + 5000;

        foreach (var (program, args) in Players())
        {
            Process? process;
            lock (Gate)
            {
                if (generation != _generation) return;

                process = Start(program, args, file);
                if (process is null) continue; // não instalado: tenta o próximo
                _process = process;
            }

            var finished = process.WaitForExit(limit);

            lock (Gate)
            {
                if (ReferenceEquals(_process, process)) _process = null;
            }

            if (!finished)
            {
                TryKill(process); // travou: não fica tocador perdido
                process.Dispose();
                return;
            }

            var ok = process.ExitCode == 0;
            process.Dispose();

            if (ok)
            {
                _linuxPlayer = program;
                return;
            }

            if (generation != _generation) return; // foi interrompido de propósito (Stop ou outro som)
            // falhou sozinho (sem servidor de som, por exemplo): tenta o próximo
        }
    }

    private static Process? Start(string program, string[] args, string file)
    {
        try
        {
            var info = new ProcessStartInfo(program)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = false,
                RedirectStandardOutput = false,
            };

            foreach (var arg in args) info.ArgumentList.Add(arg);
            info.ArgumentList.Add(file);

            return Process.Start(info);
        }
        catch (Exception)
        {
            return null; // programa não existe neste sistema
        }
    }

    private static void KillCurrent()
    {
        if (_process is null) return;

        TryKill(_process);
        _process = null;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill();
        }
        catch (Exception)
        {
            // já terminou
        }
    }
}
