using System.Buffers.Binary;
using System.Text;

namespace NanoLeaf;

/// <summary>Uma opção de som para os relógios: valor guardado nas configurações, nome e dica.</summary>
internal sealed record SoundChoice(string Value, string Name, string Hint, bool Imported);

/// <summary>
/// Sons dos relógios da dock (Configurações > Aparência > Som dos relógios).
/// Sons prontos: desenhados por código (SoundSynth) e gravados uma vez em "sounds/builtin" na pasta do app.
/// Sons importados: .wav, .mp3 ou .ogg convertidos para WAV (até 30 s, volume ajustado) em "sounds", valendo
/// para todos os perfis, como as fontes importadas. A escolha é de cada perfil (AppSettings.ClockSound).
/// Tudo vira WAV porque é o formato que os três sistemas tocam sem instalar nada (veja AlertSound).
/// </summary>
internal static class ClockSounds
{
    public const string DefaultValue = "chime";
    public const string NoneValue = "none";
    public const int MaxSeconds = 30;

    private const string FilePrefix = "file:";
    private const int BuiltInVersion = 1;            // mude quando o desenho de um som pronto mudar (o arquivo é refeito)
    private const long MaxImportBytes = 60L * 1024 * 1024;
    private const float ImportPeak = 0.85f;

    public static readonly string[] ImportExtensions = { ".wav", ".mp3", ".ogg" };

    private static readonly (string Id, string Name, string Hint)[] BuiltIns =
    {
        ("chime", "Sino suave", "Duas notas de sino"),
        ("marimba", "Marimba", "Quatro notas de madeira"),
        ("harp", "Harpa", "Arpejo de cordas"),
        ("drops", "Gotas", "Duas gotinhas d’água"),
    };

    private static readonly object Gate = new();
    private static readonly Dictionary<string, double> Durations = new(StringComparer.OrdinalIgnoreCase);

    private static string BuiltInDir => Path.Combine(AppPaths.SoundsDir, "builtin");

    // ---------- Lista e escolha ----------

    /// <summary>As opções na ordem da tela: os prontos, os importados (por nome) e "Sem som".</summary>
    public static IReadOnlyList<SoundChoice> Choices()
    {
        var list = BuiltIns.Select(b => new SoundChoice(b.Id, b.Name, b.Hint, false)).ToList();

        foreach (var file in ImportedFiles())
        {
            var seconds = DurationSeconds(file);
            var hint = seconds > 0 ? $"Importado · {FormatLength(seconds)}" : "Importado";
            list.Add(new SoundChoice(FilePrefix + Path.GetFileName(file), Path.GetFileNameWithoutExtension(file), hint, true));
        }

        list.Add(new SoundChoice(NoneValue, "Sem som", "Só o aviso na tela", false));
        return list;
    }

    /// <summary>O valor salvo, já conferido: vazio ou um importado que foi removido voltam para o padrão.</summary>
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return DefaultValue;
        if (value == NoneValue || BuiltIns.Any(b => b.Id == value)) return value;
        if (IsImported(value) && ImportedPath(value) is { } path && File.Exists(path)) return value;
        return DefaultValue;
    }

    public static bool IsImported(string? value) => value is not null && value.StartsWith(FilePrefix, StringComparison.Ordinal);

    public static string NameFor(string? value)
    {
        var normalized = Normalize(value);
        if (normalized == NoneValue) return "Sem som";
        if (IsImported(normalized)) return Path.GetFileNameWithoutExtension(normalized[FilePrefix.Length..]);
        return BuiltIns.First(b => b.Id == normalized).Name;
    }

    /// <summary>O arquivo WAV a tocar para uma escolha, ou null para "Sem som" (ou se não deu para preparar o som).</summary>
    public static string? FileFor(string? value)
    {
        var normalized = Normalize(value);
        if (normalized == NoneValue) return null;
        if (IsImported(normalized)) return ImportedPath(normalized);
        return BuiltInFile(normalized);
    }

    /// <summary>Duração de um WAV em segundos (0 se não der para ler). Fica guardada depois da primeira leitura.</summary>
    public static double DurationSeconds(string? file)
    {
        if (string.IsNullOrEmpty(file)) return 0;

        lock (Gate)
        {
            if (Durations.TryGetValue(file, out var known)) return known;
        }

        var seconds = ReadDuration(file);
        if (seconds > 0)
        {
            lock (Gate) Durations[file] = seconds;
        }

        return seconds;
    }

    private static string FormatLength(double seconds) =>
        seconds < 60 ? $"{Math.Max(1, (int)Math.Round(seconds))} s" : $"{(int)seconds / 60}:{(int)seconds % 60:00}";

    private static string? ImportedPath(string value)
    {
        var name = Path.GetFileName(value[FilePrefix.Length..]); // só o nome: nada fora da pasta de sons
        return string.IsNullOrEmpty(name) ? null : Path.Combine(AppPaths.SoundsDir, name);
    }

    private static IEnumerable<string> ImportedFiles()
    {
        try
        {
            if (!Directory.Exists(AppPaths.SoundsDir)) return Array.Empty<string>();

            return Directory.EnumerateFiles(AppPaths.SoundsDir, "*.wav")
                .OrderBy(f => Path.GetFileNameWithoutExtension(f), StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch (Exception)
        {
            return Array.Empty<string>();
        }
    }

    // Som pronto: gerado na primeira vez que for pedido (alguns milissegundos) e reaproveitado depois.
    private static string? BuiltInFile(string id)
    {
        var file = Path.Combine(BuiltInDir, $"{id}-v{BuiltInVersion}.wav");

        lock (Gate)
        {
            try
            {
                if (File.Exists(file)) return file;

                Directory.CreateDirectory(BuiltInDir);
                var samples = SoundSynth.Render(id);
                if (samples.Length == 0) return null;

                WriteWav(file, samples, 1, SoundSynth.SampleRate);
                return file;
            }
            catch (Exception)
            {
                return null; // sem permissão na pasta etc.: fica só o aviso na tela
            }
        }
    }

    // ---------- Importar e remover ----------

    /// <summary>
    /// Converte um arquivo de som para WAV na pasta de sons. Devolve o valor para salvar nas configurações,
    /// ou o motivo de não ter dado certo. Pode demorar um pouco (rode fora da thread da interface).
    /// </summary>
    public static (string? Value, string? Problem) Import(string source)
    {
        var ext = Path.GetExtension(source).ToLowerInvariant();
        if (!ImportExtensions.Contains(ext))
            return (null, "Escolha um arquivo .wav, .mp3 ou .ogg.");

        try
        {
            var info = new FileInfo(source);
            if (!info.Exists || info.Length == 0) return (null, "Esse arquivo está vazio.");
            if (info.Length > MaxImportBytes) return (null, "Arquivo grande demais (o limite é 60 MB).");

            // Lê um pouco além do limite: o silêncio do começo (comum em .mp3) é cortado antes.
            var readSeconds = MaxSeconds + 2;
            var audio = ext switch
            {
                ".mp3" => ReadMp3(source, readSeconds),
                ".ogg" => ReadOgg(source, readSeconds),
                _ => ReadWav(source, readSeconds),
            };

            var prepared = Prepare(audio);
            if (prepared is null) return (null, "Esse arquivo não tem som (ou é curto demais).");

            Directory.CreateDirectory(AppPaths.SoundsDir);
            var target = UniqueTarget(Path.GetFileNameWithoutExtension(source));
            var temp = target + ".tmp";
            WriteWav(temp, prepared.Value.Samples, prepared.Value.Channels, prepared.Value.Rate);
            File.Move(temp, target, overwrite: true);

            return (FilePrefix + Path.GetFileName(target), null);
        }
        catch (SoundFormatException ex)
        {
            return (null, ex.Message);
        }
        catch (Exception)
        {
            return (null, "Não foi possível ler esse arquivo de som. Ele pode estar corrompido ou num formato diferente.");
        }
    }

    /// <summary>Apaga um som importado (a cópia do app; o arquivo original do usuário não é tocado).</summary>
    public static bool Remove(string value)
    {
        if (!IsImported(value) || ImportedPath(value) is not { } path) return false;

        // No Windows o arquivo pode ficar preso um instante depois de parar de tocar.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
                lock (Gate) Durations.Remove(path);
                return true;
            }
            catch (IOException)
            {
                Thread.Sleep(120);
            }
            catch (UnauthorizedAccessException)
            {
                Thread.Sleep(120);
            }
        }

        return false;
    }

    private static string UniqueTarget(string originalName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(originalName.Select(c => invalid.Contains(c) || char.IsControl(c) ? ' ' : c).ToArray()).Trim(' ', '.');
        if (clean.Length > 40) clean = clean[..40].Trim();
        if (clean.Length == 0) clean = "Som";

        var target = Path.Combine(AppPaths.SoundsDir, clean + ".wav");
        for (var n = 2; File.Exists(target); n++)
            target = Path.Combine(AppPaths.SoundsDir, $"{clean} ({n}).wav");

        return target;
    }

    // ---------- Leitura (decodificação) ----------

    /// <summary>Problema no arquivo com uma mensagem própria para mostrar ao usuário.</summary>
    private sealed class SoundFormatException(string message) : Exception(message);

    private readonly record struct Audio(float[] Samples, int Channels, int Rate);

    // Lê amostras intercaladas (canal 0, canal 1, ...) até o fim ou até o limite de tempo.
    private static Audio ReadAll(Func<float[], int, int, int> read, int channels, int rate, int seconds)
    {
        if (channels < 1) throw new SoundFormatException("Não foi encontrado som nesse arquivo.");
        if (channels > 8) throw new SoundFormatException("Esse som tem canais demais (o máximo é 8).");
        if (rate < 8000 || rate > 192000) throw new SoundFormatException("A taxa de amostragem desse som não é suportada.");

        var limit = (long)seconds * rate * channels;
        var chunk = new float[4096 * channels];
        var all = new List<float>();

        while (all.Count < limit)
        {
            var wanted = (int)Math.Min(chunk.Length, limit - all.Count);
            wanted -= wanted % channels;
            if (wanted <= 0) break;

            var got = read(chunk, 0, wanted);
            if (got <= 0) break;

            all.AddRange(new ArraySegment<float>(chunk, 0, got));
        }

        return new Audio(all.ToArray(), channels, rate);
    }

    private static Audio ReadMp3(string path, int seconds)
    {
        using var mpeg = new NLayer.MpegFile(path);
        return ReadAll((buffer, offset, count) => mpeg.ReadSamples(buffer, offset, count), mpeg.Channels, mpeg.SampleRate, seconds);
    }

    private static Audio ReadOgg(string path, int seconds)
    {
        using var vorbis = new NVorbis.VorbisReader(path);
        return ReadAll((buffer, offset, count) => vorbis.ReadSamples(buffer, offset, count), vorbis.Channels, vorbis.SampleRate, seconds);
    }

    // WAV: PCM de 8, 16, 24 ou 32 bits e ponto flutuante de 32 ou 64 bits (também no formato "extensível").
    private static Audio ReadWav(string path, int seconds)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);

        string Tag() => Encoding.ASCII.GetString(reader.ReadBytes(4));

        if (stream.Length < 12 || Tag() != "RIFF") throw new InvalidDataException();
        reader.ReadUInt32();
        if (Tag() != "WAVE") throw new InvalidDataException();

        int format = 0, channels = 0, rate = 0, bits = 0;

        while (stream.Position + 8 <= stream.Length)
        {
            var id = Tag();
            var size = reader.ReadUInt32();
            var next = stream.Position + size + (size & 1);

            if (id == "fmt ")
            {
                format = reader.ReadUInt16();
                channels = reader.ReadUInt16();
                rate = (int)reader.ReadUInt32();
                reader.ReadUInt32(); // bytes por segundo
                reader.ReadUInt16(); // bytes por quadro
                bits = reader.ReadUInt16();

                if (format == 0xFFFE && size >= 40) // WAVE_FORMAT_EXTENSIBLE: o formato real está no subtipo
                {
                    reader.ReadUInt16(); // tamanho da extensão
                    reader.ReadUInt16(); // bits válidos
                    reader.ReadUInt32(); // canais (máscara)
                    format = reader.ReadUInt16();
                }
            }
            else if (id == "data")
            {
                if (channels == 0) throw new InvalidDataException();

                var pcm = format == 1 && bits is 8 or 16 or 24 or 32;
                var floating = format == 3 && bits is 32 or 64;
                if (!pcm && !floating)
                    throw new SoundFormatException("Esse WAV usa uma compressão que o app não lê. Tente um .wav comum (PCM), .mp3 ou .ogg.");

                var bytesPerSample = bits / 8;
                var frameBytes = bytesPerSample * channels;
                var available = Math.Min(size, stream.Length - stream.Position); // alguns gravadores deixam o tamanho errado
                var frames = Math.Min(available / frameBytes, (long)seconds * Math.Max(rate, 1));
                var raw = reader.ReadBytes((int)(frames * frameBytes));
                var samples = new float[raw.Length / bytesPerSample];

                for (var i = 0; i < samples.Length; i++)
                {
                    var span = raw.AsSpan(i * bytesPerSample, bytesPerSample);
                    samples[i] = (pcm, bits) switch
                    {
                        (true, 8) => (span[0] - 128) / 128f,
                        (true, 16) => BinaryPrimitives.ReadInt16LittleEndian(span) / 32768f,
                        (true, 24) => (span[0] | (span[1] << 8) | ((sbyte)span[2] << 16)) / 8388608f,
                        (true, _) => BinaryPrimitives.ReadInt32LittleEndian(span) / 2147483648f,
                        (false, 32) => BinaryPrimitives.ReadSingleLittleEndian(span),
                        _ => (float)BinaryPrimitives.ReadDoubleLittleEndian(span),
                    };
                }

                return ReadAll(SliceReader(samples), channels, rate, seconds);
            }

            if (next > stream.Length) break;
            stream.Position = next;
        }

        throw new InvalidDataException();
    }

    // Lê de um vetor já pronto com a mesma interface dos decodificadores (só para reaproveitar as conferências).
    private static Func<float[], int, int, int> SliceReader(float[] source)
    {
        var position = 0;
        return (buffer, offset, count) =>
        {
            var n = Math.Min(count, source.Length - position);
            if (n <= 0) return 0;

            Array.Copy(source, position, buffer, offset, n);
            position += n;
            return n;
        };
    }

    // ---------- Preparo: canais, taxa, silêncio, tamanho e volume ----------

    private static Audio? Prepare(Audio audio)
    {
        var (samples, channels, rate) = audio;
        if (samples.Length < channels) return null;

        // Mais de dois canais (5.1 etc.): mistura tudo num só.
        if (channels > 2)
        {
            var frames = samples.Length / channels;
            var mono = new float[frames];
            for (var f = 0; f < frames; f++)
            {
                float sum = 0;
                for (var c = 0; c < channels; c++) sum += samples[f * channels + c];
                mono[f] = sum / channels;
            }

            samples = mono;
            channels = 1;
        }

        // Taxas muito altas (88,2 / 96 / 192 kHz) caem para perto de 44,1 / 48 kHz: todo sistema toca.
        var factor = rate > 48000 ? (int)Math.Round(rate / 48000.0) : 1;
        if (factor > 1)
        {
            var frames = samples.Length / channels / factor;
            var reduced = new float[frames * channels];
            for (var f = 0; f < frames; f++)
            for (var c = 0; c < channels; c++)
            {
                float sum = 0;
                for (var k = 0; k < factor; k++) sum += samples[(f * factor + k) * channels + c];
                reduced[f * channels + c] = sum / factor;
            }

            samples = reduced;
            rate /= factor;
        }

        var total = samples.Length / channels;
        const float silence = 0.003f;

        bool Loud(int frame)
        {
            for (var c = 0; c < channels; c++)
            {
                if (Math.Abs(samples[frame * channels + c]) > silence) return true;
            }

            return false;
        }

        // Corta o silêncio do começo (até 2 s) e do fim.
        var start = 0;
        var maxLead = Math.Min(total, 2 * rate);
        while (start < maxLead && !Loud(start)) start++;

        var end = total;
        while (end > start && !Loud(end - 1)) end--;

        // Muito curto (menos de 0,05 s de som): nem vale.
        if (end - start < rate / 20) return null;

        var cut = end - start > MaxSeconds * rate;
        if (cut) end = start + MaxSeconds * rate;

        var length = end - start;
        var result = new float[length * channels];
        Array.Copy(samples, start * channels, result, 0, result.Length);

        // Volume: todos os sons importados ficam com o mesmo pico (nem baixos demais, nem estourados).
        var peak = result.Max(v => Math.Abs(v));
        if (peak > 1e-6f)
        {
            var gain = ImportPeak / peak;
            for (var i = 0; i < result.Length; i++) result[i] *= gain;
        }

        // Entrada e saída suaves; se foi cortado no limite, a saída é mais longa (não termina "no meio").
        var fadeIn = Math.Min(length / 4, rate / 200);
        var fadeOut = Math.Min(length / 3, cut ? rate * 3 / 4 : rate / 100);
        for (var f = 0; f < length; f++)
        {
            var k = 1.0;
            if (f < fadeIn) k = f / (double)fadeIn;
            var fromEnd = length - 1 - f;
            if (fromEnd < fadeOut) k = Math.Min(k, fromEnd / (double)fadeOut);
            if (k >= 1) continue;

            for (var c = 0; c < channels; c++) result[f * channels + c] *= (float)k;
        }

        return new Audio(result, channels, rate);
    }

    // ---------- WAV ----------

    /// <summary>Grava amostras (intercaladas, entre -1 e 1) como WAV PCM de 16 bits.</summary>
    private static void WriteWav(string path, float[] samples, int channels, int rate)
    {
        var dataBytes = samples.Length * 2;

        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);

        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataBytes);
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);                      // tamanho do bloco fmt
        writer.Write((short)1);                // PCM
        writer.Write((short)channels);
        writer.Write(rate);
        writer.Write(rate * channels * 2);     // bytes por segundo
        writer.Write((short)(channels * 2));   // bytes por quadro
        writer.Write((short)16);               // bits
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataBytes);

        foreach (var sample in samples)
            writer.Write((short)Math.Round(Math.Clamp(sample, -1f, 1f) * 32767));
    }

    private static double ReadDuration(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            using var reader = new BinaryReader(stream);

            string Tag() => Encoding.ASCII.GetString(reader.ReadBytes(4));

            if (stream.Length < 12 || Tag() != "RIFF") return 0;
            reader.ReadUInt32();
            if (Tag() != "WAVE") return 0;

            uint bytesPerSecond = 0;
            while (stream.Position + 8 <= stream.Length)
            {
                var id = Tag();
                var size = reader.ReadUInt32();
                var next = stream.Position + size + (size & 1);

                if (id == "fmt ")
                {
                    reader.ReadBytes(8);
                    bytesPerSecond = reader.ReadUInt32();
                }
                else if (id == "data")
                {
                    var bytes = Math.Min(size, stream.Length - stream.Position);
                    return bytesPerSecond == 0 ? 0 : bytes / (double)bytesPerSecond;
                }

                if (next > stream.Length) break;
                stream.Position = next;
            }
        }
        catch (Exception)
        {
            // arquivo sumiu ou está sendo gravado
        }

        return 0;
    }
}
