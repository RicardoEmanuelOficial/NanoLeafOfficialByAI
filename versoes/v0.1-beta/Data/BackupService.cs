using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace NanoLeaf;

/// <summary>
/// Backup e importação. O backup é um .zip com state.json, settings.json, diaries.json e a pasta images/.
/// A importação é feita em duas etapas: o arquivo é conferido e preparado numa pasta temporária (import_pending)
/// da pasta do perfil e só aplicado quando alguém entrar de novo nesse perfil (ApplyPendingImport, chamado em
/// StartSession antes de qualquer dado do perfil ser carregado),
/// assim nada que está aberto na memória atrapalha nem sobrescreve o que foi importado.
/// </summary>
internal static class BackupService
{
    private const string ManifestName = "nanoleaf-backup.json";
    private const string ReadyMarker = "ready";
    private const long MaxEntryBytes = 600L * 1024 * 1024;
    private const long MaxTotalBytes = 4L * 1024 * 1024 * 1024;

    private static readonly string[] DataFiles = { "state.json", "settings.json", "diaries.json" };

    public static string PendingDir => Path.Combine(AppPaths.DataDir, "import_pending");
    public static string PreImportDir => Path.Combine(AppPaths.DataDir, "pre-import");

    // ---------- Exportar ----------

    /// <summary>Grava o backup no stream (um .zip). Chame com tudo já salvo em disco.</summary>
    public static void Export(Stream target)
    {
        using var zip = new ZipArchive(target, ZipArchiveMode.Create, leaveOpen: true);

        var manifest = zip.CreateEntry(ManifestName, CompressionLevel.Optimal);
        using (var writer = new StreamWriter(manifest.Open(), new UTF8Encoding(false)))
        {
            writer.Write(JsonSerializer.Serialize(new
            {
                App = "NanoLeaf",
                Format = 1,
                Created = DateTime.Now,
            }, new JsonSerializerOptions { WriteIndented = true }));
        }

        foreach (var name in DataFiles)
        {
            var path = Path.Combine(AppPaths.DataDir, name);
            if (File.Exists(path)) AddFile(zip, path, name, CompressionLevel.Optimal);
        }

        var images = AppPaths.ImagesDir;
        if (!Directory.Exists(images)) return;

        lock (ImageStore.FileGate) // a otimização e a limpeza de imagens esperam
        {
            foreach (var file in Directory.EnumerateFiles(images))
            {
                if (file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;

                // Imagens já estão comprimidas: tentar de novo só gasta tempo.
                AddFile(zip, file, "images/" + Path.GetFileName(file), CompressionLevel.NoCompression);
            }
        }
    }

    private static void AddFile(ZipArchive zip, string path, string entryName, CompressionLevel level)
    {
        var entry = zip.CreateEntry(entryName, level);

        using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var destination = entry.Open();
        source.CopyTo(destination);
    }

    // ---------- Importar: conferir e preparar ----------

    private static bool IsSafeName(string name) =>
        name.Length > 0
        && name == Path.GetFileName(name)
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && !name.Contains("..");

    /// <summary>Confere o .zip e o prepara para ser aplicado na próxima abertura. Devolve (ok, mensagem para o usuário).</summary>
    public static (bool Ok, string Message) StageImport(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);

            var manifest = zip.GetEntry(ManifestName);
            if (manifest is null) return (false, "Esse arquivo não parece ser um backup do Nano Leaf.");

            using (var reader = new StreamReader(manifest.Open()))
            using (var doc = JsonDocument.Parse(reader.ReadToEnd()))
            {
                if (!doc.RootElement.TryGetProperty("App", out var app) || app.GetString() != "NanoLeaf")
                    return (false, "Esse arquivo não parece ser um backup do Nano Leaf.");
            }

            // Só entram os arquivos conhecidos, com nomes seguros (nada de caminhos como ..\..\algo).
            var wanted = new List<(ZipArchiveEntry Entry, string Relative)>();
            long total = 0;

            foreach (var entry in zip.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');
                if (name == ManifestName || name.EndsWith('/')) continue;

                string? relative = null;
                if (DataFiles.Contains(name))
                {
                    relative = name;
                }
                else if (name.StartsWith("images/", StringComparison.Ordinal))
                {
                    var file = name["images/".Length..];
                    if (IsSafeName(file) && !file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                        relative = "images/" + file;
                }

                if (relative is null) continue;

                if (entry.Length > MaxEntryBytes) return (false, "O backup tem um arquivo grande demais para ser importado.");
                total += entry.Length;
                if (total > MaxTotalBytes) return (false, "O backup é grande demais para ser importado.");

                wanted.Add((entry, relative));
            }

            if (!wanted.Any(w => w.Relative == "state.json"))
                return (false, "O backup não tem as abas e cartões (state.json). Nada foi importado.");

            // Os arquivos de dados precisam ser JSON válido: um backup quebrado não pode estragar o app.
            foreach (var (entry, relative) in wanted)
            {
                if (!DataFiles.Contains(relative)) continue;

                using var reader = new StreamReader(entry.Open());
                try
                {
                    using var doc = JsonDocument.Parse(reader.ReadToEnd());
                }
                catch (JsonException)
                {
                    return (false, $"O arquivo {relative} do backup está danificado. Nada foi importado.");
                }
            }

            // Prepara numa pasta temporária limpa; o marcador "ready" só é criado quando tudo foi extraído.
            if (Directory.Exists(PendingDir)) Directory.Delete(PendingDir, recursive: true);
            Directory.CreateDirectory(Path.Combine(PendingDir, "images"));

            foreach (var (entry, relative) in wanted)
                entry.ExtractToFile(Path.Combine(PendingDir, relative.Replace('/', Path.DirectorySeparatorChar)), overwrite: true);

            File.WriteAllText(Path.Combine(PendingDir, ReadyMarker), DateTime.Now.ToString("O"));
            return (true, "Backup conferido e pronto. A importação termina na próxima vez que você entrar neste perfil.");
        }
        catch (InvalidDataException)
        {
            return (false, "Esse arquivo não é um .zip válido.");
        }
        catch (Exception ex)
        {
            return (false, "Não foi possível ler o backup: " + ex.Message);
        }
    }

    // ---------- Importar: aplicar (no início do app) ----------

    /// <summary>
    /// Se há uma importação preparada, aplica: guarda uma cópia dos dados atuais em "pre-import", troca os arquivos
    /// de dados e acrescenta as imagens. Deve rodar antes de o app carregar qualquer dado.
    /// </summary>
    public static void ApplyPendingImport()
    {
        try
        {
            if (!Directory.Exists(PendingDir)) return;

            if (!File.Exists(Path.Combine(PendingDir, ReadyMarker)))
            {
                Directory.Delete(PendingDir, recursive: true); // preparação interrompida: descarta
                return;
            }

            // 1. Cópia de segurança do que existe agora (substitui a cópia anterior).
            if (Directory.Exists(PreImportDir)) Directory.Delete(PreImportDir, recursive: true);
            Directory.CreateDirectory(PreImportDir);

            foreach (var name in DataFiles)
            {
                var current = Path.Combine(AppPaths.DataDir, name);
                if (File.Exists(current)) File.Copy(current, Path.Combine(PreImportDir, name), overwrite: true);
            }

            CopyImages(AppPaths.ImagesDir, Path.Combine(PreImportDir, "images"));

            // 2. Arquivos de dados: os do backup entram; o que o backup não tem (diários, por exemplo) é removido.
            foreach (var name in DataFiles)
            {
                var incoming = Path.Combine(PendingDir, name);
                var target = Path.Combine(AppPaths.DataDir, name);

                if (File.Exists(incoming)) File.Copy(incoming, target, overwrite: true);
                else if (File.Exists(target)) File.Delete(target);
            }

            // 3. Imagens do backup.
            CopyImages(Path.Combine(PendingDir, "images"), AppPaths.ImagesDir);

            Directory.Delete(PendingDir, recursive: true);
        }
        catch (Exception)
        {
            // Se algo falhar, a pasta fica e a importação é tentada de novo na próxima abertura (as cópias são repetíveis).
        }
    }

    private static void CopyImages(string from, string to)
    {
        if (!Directory.Exists(from)) return;

        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
    }
}
