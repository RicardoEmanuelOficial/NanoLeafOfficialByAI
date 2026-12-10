namespace NanoLeaf;

/// <summary>
/// Os sons prontos dos relógios, desenhados por código (o app não carrega arquivos de som): notas suaves com
/// ataque macio, decaimento natural e um pouco de reverberação. Antes o Windows tocava bipes do Console.Beep
/// (onda quadrada, ásperos) e cada sistema tocava um som diferente; agora todos tocam o mesmo.
/// Saída: amostras mono a 44,1 kHz entre -1 e 1, já com o volume final.
/// </summary>
internal static class SoundSynth
{
    public const int SampleRate = 44100;

    // Pico final: abaixo do máximo, para o aviso não assustar.
    private const double PeakLevel = 0.7;

    /// <summary>Um harmônico de uma nota: múltiplo da frequência, volume relativo e quanto mais rápido ele some.</summary>
    private readonly record struct Partial(double Ratio, double Level, double DecayScale);

    public static float[] Render(string id) => id switch
    {
        "marimba" => Marimba(),
        "harp" => Harp(),
        "drops" => Drops(),
        _ => Chime(),
    };

    // Sino suave: duas notas (lá e mi, uma quinta acima), com harmônicos que somem antes da nota.
    private static float[] Chime()
    {
        var buffer = new double[(int)(3.0 * SampleRate)];
        var partials = new[]
        {
            new Partial(1, 1.0, 1.0),
            new Partial(2.0, 0.16, 0.45),
            new Partial(3.0, 0.05, 0.3),
            new Partial(4.16, 0.025, 0.2),
        };

        Tone(buffer, 0.00, 880.00, 0.55, 0.75, partials);
        Tone(buffer, 0.17, 1318.51, 0.42, 0.85, partials);
        return Finish(Reverb(buffer, 0.22));
    }

    // Marimba: dó, mi, sol e o dó de cima, notas de madeira curtas (harmônicos de barra: ~4× e ~9×).
    private static float[] Marimba()
    {
        var buffer = new double[(int)(1.9 * SampleRate)];
        var partials = new[]
        {
            new Partial(1, 1.0, 1.0),
            new Partial(3.93, 0.20, 0.22),
            new Partial(9.2, 0.04, 0.1),
        };

        double[] notes = { 523.25, 659.25, 783.99, 1046.50 };
        for (var i = 0; i < notes.Length; i++)
        {
            var last = i == notes.Length - 1;
            Tone(buffer, i * 0.115, notes[i], last ? 0.42 : 0.5, last ? 0.5 : 0.32, partials, attack: 0.002);
        }

        return Finish(Reverb(buffer, 0.2));
    }

    // Harpa: arpejo de sol maior com cordas "beliscadas" (algoritmo de Karplus-Strong).
    private static float[] Harp()
    {
        var buffer = new double[(int)(2.4 * SampleRate)];
        double[] notes = { 392.00, 493.88, 587.33, 783.99 };

        for (var i = 0; i < notes.Length; i++)
        {
            var last = i == notes.Length - 1;
            Pluck(buffer, i * 0.1, notes[i], 0.5, last ? 0.08 : 0.10, seed: 7 + i);
        }

        return Finish(Reverb(buffer, 0.2), 0.8); // corda soa mais baixo que o sino com o mesmo pico
    }

    // Gotas: duas gotinhas d'água (tom que sobe rápido e some).
    private static float[] Drops()
    {
        var buffer = new double[(int)(1.3 * SampleRate)];
        Drop(buffer, 0.0, 620, 0.6);
        Drop(buffer, 0.2, 860, 0.5);
        return Finish(Reverb(buffer, 0.28));
    }

    // ---------- Peças ----------

    private static void Tone(double[] buffer, double start, double frequency, double amplitude, double decay,
        Partial[] partials, double attack = 0.005)
    {
        var first = (int)(start * SampleRate);

        for (var i = Math.Max(0, first); i < buffer.Length; i++)
        {
            var t = (i - first) / (double)SampleRate;
            var envelope = t < attack ? 0.5 - 0.5 * Math.Cos(Math.PI * t / attack) : 1.0;

            double sum = 0;
            foreach (var partial in partials)
            {
                var f = frequency * partial.Ratio;
                if (f >= SampleRate * 0.45) continue; // agudo demais para esta taxa de amostragem

                sum += partial.Level * Math.Sin(2 * Math.PI * f * t) * Math.Exp(-t / (decay * partial.DecayScale));
            }

            buffer[i] += amplitude * envelope * sum;
        }
    }

    // Corda beliscada: um ruído curto (suavizado) circula numa linha de atraso do tamanho do período da nota e
    // vai sendo filtrado a cada volta, o que dá o timbre de corda. decayPerSecond: quanto sobra depois de 1 s.
    private static void Pluck(double[] buffer, double start, double frequency, double amplitude, double decayPerSecond, int seed)
    {
        var random = new Random(seed); // mesma semente: o som sai igual toda vez
        var first = (int)(start * SampleRate);
        var length = Math.Max(2, (int)Math.Round(SampleRate / frequency - 0.5));

        var line = new double[length];
        double smooth = 0;
        for (var i = 0; i < length; i++)
        {
            smooth = smooth * 0.55 + (random.NextDouble() * 2 - 1) * 0.45;
            line[i] = smooth;
        }

        var mean = line.Average();
        for (var i = 0; i < length; i++) line[i] -= mean;

        // Cada amostra da linha passa pelo filtro uma vez por volta (SampleRate / length voltas por segundo).
        var loss = Math.Pow(decayPerSecond, length / (double)SampleRate);
        var index = 0;

        for (var k = 0; first + k < buffer.Length; k++)
        {
            var current = line[index];
            var next = line[(index + 1) % length];
            line[index] = loss * 0.5 * (current + next);
            index = (index + 1) % length;

            var envelope = k > 40 ? 1.0 : k / 40.0; // sem estalo no começo
            buffer[first + k] += amplitude * envelope * current;
        }
    }

    private static void Drop(double[] buffer, double start, double baseFrequency, double amplitude)
    {
        var first = (int)(start * SampleRate);
        var count = Math.Min(buffer.Length - first, (int)(0.5 * SampleRate));
        double phase = 0;

        for (var k = 0; k < count; k++)
        {
            var t = k / (double)SampleRate;
            var frequency = baseFrequency * (1 + 0.9 * (1 - Math.Exp(-t / 0.035)));
            phase += 2 * Math.PI * frequency / SampleRate;

            var envelope = (1 - Math.Exp(-t / 0.002)) * Math.Exp(-t / 0.075);
            buffer[first + k] += amplitude * envelope * Math.Sin(phase);
        }
    }

    // Reverberação pequena (4 filtros "pente" e 2 "passa-tudo", no estilo do Freeverb): dá espaço ao som.
    private static double[] Reverb(double[] input, double wet, double room = 0.80, double damp = 0.3)
    {
        int[] combSizes = { 1557, 1617, 1491, 1422 };
        int[] allPassSizes = { 556, 225 };

        var combs = combSizes.Select(size => new double[size]).ToArray();
        var combIndex = new int[combs.Length];
        var combStore = new double[combs.Length];
        var allPasses = allPassSizes.Select(size => new double[size]).ToArray();
        var allPassIndex = new int[allPasses.Length];

        var output = new double[input.Length];

        for (var n = 0; n < input.Length; n++)
        {
            var x = input[n] * 0.12;
            double acc = 0;

            for (var c = 0; c < combs.Length; c++)
            {
                var line = combs[c];
                var y = line[combIndex[c]];
                combStore[c] = y * (1 - damp) + combStore[c] * damp;
                line[combIndex[c]] = x + combStore[c] * room;
                combIndex[c] = (combIndex[c] + 1) % line.Length;
                acc += y;
            }

            for (var a = 0; a < allPasses.Length; a++)
            {
                var line = allPasses[a];
                var stored = line[allPassIndex[a]];
                var y = -acc + stored;
                line[allPassIndex[a]] = acc + stored * 0.5;
                allPassIndex[a] = (allPassIndex[a] + 1) % line.Length;
                acc = y;
            }

            output[n] = input[n] * (1 - wet) + acc * wet * 4;
        }

        return output;
    }

    // Ajusta o volume (pico), corta o silêncio do fim e termina com uma saída suave (sem estalo).
    private static float[] Finish(double[] buffer, double peak = PeakLevel)
    {
        var max = buffer.Max(v => Math.Abs(v));
        if (max < 1e-9) return Array.Empty<float>();

        var gain = peak / max;
        var last = buffer.Length - 1;
        while (last > 0 && Math.Abs(buffer[last] * gain) < 0.0015) last--;

        var length = Math.Min(buffer.Length, last + 1 + SampleRate / 50);
        var result = new float[length];
        for (var i = 0; i < length; i++) result[i] = (float)(buffer[i] * gain);

        var fade = Math.Min(length / 4, (int)(0.3 * SampleRate));
        for (var i = 0; i < fade; i++)
        {
            var k = 0.5 + 0.5 * Math.Cos(Math.PI * i / fade); // 1 → 0
            result[length - fade + i] *= (float)k;
        }

        return result;
    }
}
