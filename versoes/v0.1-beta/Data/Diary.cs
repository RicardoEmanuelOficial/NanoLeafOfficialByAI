using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NanoLeaf;

/// <summary>
/// Criptografia dos diários com senha, em "envelope": cada diário tem uma chave de dados aleatória (que cifra o
/// texto com AES-256-GCM) e essa chave fica guardada trancada por uma chave derivada da senha (PBKDF2-SHA256,
/// 200 mil voltas, sal próprio) e, se existir, também por outra derivada da senha de reset. Assim, trocar a senha
/// ou redefini-la pela senha de reset não exige recifrar o texto. A GCM também detecta senha errada ou arquivo
/// alterado. As senhas em si nunca são gravadas. O título do diário não é cifrado (aparece na lista); só o conteúdo.
/// </summary>
internal static class DiaryCrypto
{
    private const int Iterations = 200_000;
    private const int KeySize = 32;
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    public static byte[] NewSalt() => RandomNumberGenerator.GetBytes(SaltSize);

    public static byte[] DeriveKey(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, KeySize);

    public static byte[] RandomKey() => RandomNumberGenerator.GetBytes(KeySize);

    /// <summary>Cifra bytes. O resultado é cifra + etiqueta de autenticação; o nonce muda a cada cifragem.</summary>
    public static (byte[] Nonce, byte[] Cipher) EncryptBytes(byte[] key, byte[] plain)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];

        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plain, cipher, tag);

        var joined = new byte[cipher.Length + TagSize];
        cipher.CopyTo(joined, 0);
        tag.CopyTo(joined, cipher.Length);
        return (nonce, joined);
    }

    /// <summary>Devolve os bytes, ou null se a chave não serve (senha errada) ou os dados foram alterados.</summary>
    public static byte[]? DecryptBytes(byte[] key, byte[] nonce, byte[] joined)
    {
        try
        {
            if (joined.Length < TagSize) return null;

            var cipher = joined.AsSpan(0, joined.Length - TagSize);
            var tag = joined.AsSpan(joined.Length - TagSize);
            var plain = new byte[cipher.Length];

            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, cipher, tag, plain);
            return plain;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    public static (byte[] Nonce, byte[] Cipher) EncryptText(byte[] key, string text) =>
        EncryptBytes(key, Encoding.UTF8.GetBytes(text));

    public static string? DecryptText(byte[] key, byte[] nonce, byte[] joined)
    {
        var plain = DecryptBytes(key, nonce, joined);
        return plain is null ? null : Encoding.UTF8.GetString(plain);
    }
}

/// <summary>
/// Um diário. Sem senha, o texto fica em "Text" e vai para o arquivo como está. Com senha, o arquivo só guarda a
/// versão cifrada (Salt, Nonce, Cipher): "Text" e "Key" só existem na memória enquanto o diário está aberto.
/// </summary>
internal sealed class DiaryInfo
{
    public DiaryInfo(string title)
    {
        Id = Guid.NewGuid().ToString("N");
        Title = title;
        Created = DateTime.Now;
        Updated = Created;
    }

    public DiaryInfo(string id, string title, DateTime created, DateTime updated)
    {
        Id = id;
        Title = title;
        Created = created;
        Updated = updated;
    }

    public string Id { get; }
    public string Title { get; set; }
    public DateTime Created { get; }
    public DateTime Updated { get; set; }

    /// <summary>Ícone/imagem do diário (arquivo na pasta de imagens do app), como a imagem de um cartão.</summary>
    public string? ImagePath { get; set; }
    public ImageFrame Frame { get; set; } = new();

    /// <summary>Oculto: a lista mostra um quadrado genérico, sem a imagem nem o título.</summary>
    public bool Hidden { get; set; }

    /// <summary>Conteúdo em texto puro. Num diário com senha, só é válido enquanto ele está destravado.</summary>
    public string Text { get; set; } = string.Empty;

    // Com senha: Salt + WrapNonce + Wrapped = chave de dados trancada pela senha.
    public byte[]? Salt { get; set; }
    public byte[]? WrapNonce { get; set; }
    public byte[]? Wrapped { get; set; }

    // Senha de reset (opcional): a mesma chave de dados, trancada por outra senha.
    public byte[]? ResetSalt { get; set; }
    public byte[]? ResetNonce { get; set; }
    public byte[]? ResetWrapped { get; set; }

    // O texto cifrado com a chave de dados.
    public byte[]? Nonce { get; set; }
    public byte[]? Cipher { get; set; }

    /// <summary>True quando um diário no formato antigo foi convertido ao destravar: vale a pena gravar de novo.</summary>
    public bool Migrated { get; set; }

    private byte[]? _key; // chave de dados (só na memória, só com o diário destravado)

    public bool Protected => Salt is not null;
    public bool HasReset => ResetSalt is not null && ResetNonce is not null && ResetWrapped is not null;
    public bool Unlocked => !Protected || _key is not null;

    /// <summary>
    /// Confere a senha (sempre refazendo a conta, mesmo com o diário aberto). Se estiver certa, destrava o diário
    /// (carrega o texto) e devolve true. Demora uma fração de segundo de propósito: chame fora da thread da interface.
    /// </summary>
    public bool TryUnlock(string password)
    {
        if (Salt is null) return true;

        var kek = DiaryCrypto.DeriveKey(password, Salt);

        if (WrapNonce is not null && Wrapped is not null)
        {
            var dek = DiaryCrypto.DecryptBytes(kek, WrapNonce, Wrapped);
            if (dek is null) return false;

            if (_key is not null) return CryptographicOperations.FixedTimeEquals(dek, _key); // já estava aberto
            return Open(dek);
        }

        // Formato antigo: a chave era a própria chave da senha. Confere e converte para o formato novo.
        if (_key is not null || Nonce is null || Cipher is null) return false;

        var text = DiaryCrypto.DecryptText(kek, Nonce, Cipher);
        if (text is null) return false;

        var newKey = DiaryCrypto.RandomKey();
        (WrapNonce, Wrapped) = DiaryCrypto.EncryptBytes(kek, newKey);
        _key = newKey;
        Text = text;
        Seal();
        Migrated = true;
        return true;
    }

    /// <summary>Como TryUnlock, mas com a senha de reset ("esqueci a senha").</summary>
    public bool TryUnlockWithReset(string resetPassword)
    {
        if (!HasReset) return false;

        var kek = DiaryCrypto.DeriveKey(resetPassword, ResetSalt!);
        var dek = DiaryCrypto.DecryptBytes(kek, ResetNonce!, ResetWrapped!);
        if (dek is null) return false;

        if (_key is not null) return CryptographicOperations.FixedTimeEquals(dek, _key);
        return Open(dek);
    }

    private bool Open(byte[] dek)
    {
        if (Nonce is null || Cipher is null) return false;

        var text = DiaryCrypto.DecryptText(dek, Nonce, Cipher);
        if (text is null) return false;

        _key = dek;
        Text = text;
        return true;
    }

    /// <summary>Apaga da memória a chave e o texto (diário com senha). Chamado ao sair do diário.</summary>
    public void Lock()
    {
        if (!Protected) return;

        if (_key is not null) CryptographicOperations.ZeroMemory(_key);
        _key = null;
        Text = string.Empty;
    }

    /// <summary>Atualiza a versão cifrada com o texto atual (diários com senha). Chame depois de mudar o Text.</summary>
    public void Seal()
    {
        if (Salt is null || _key is null) return;

        (Nonce, Cipher) = DiaryCrypto.EncryptText(_key, Text);
    }

    /// <summary>
    /// Troca a senha. Com "password" vazio, o diário passa a ser sem senha (e perde a senha de reset).
    /// "reset": null mantém a senha de reset que já existe, "" remove, qualquer outro texto define uma nova.
    /// Só vale com o diário destravado. Pode demorar um instante: chame fora da thread da interface.
    /// </summary>
    public bool SetPassword(string password, string? reset)
    {
        if (!Unlocked) return false;

        if (string.IsNullOrEmpty(password))
        {
            if (_key is not null) CryptographicOperations.ZeroMemory(_key);
            _key = null;
            Salt = null;
            WrapNonce = null;
            Wrapped = null;
            ResetSalt = null;
            ResetNonce = null;
            ResetWrapped = null;
            Nonce = null;
            Cipher = null;
            return true;
        }

        var dek = _key ?? DiaryCrypto.RandomKey(); // sem senha até agora: nasce uma chave de dados nova

        var salt = DiaryCrypto.NewSalt();
        var kek = DiaryCrypto.DeriveKey(password, salt);
        (WrapNonce, Wrapped) = DiaryCrypto.EncryptBytes(kek, dek);
        Salt = salt;
        _key = dek;

        if (reset is not null)
        {
            if (reset.Length == 0)
            {
                ResetSalt = null;
                ResetNonce = null;
                ResetWrapped = null;
            }
            else
            {
                var resetSalt = DiaryCrypto.NewSalt();
                var resetKek = DiaryCrypto.DeriveKey(reset, resetSalt);
                (ResetNonce, ResetWrapped) = DiaryCrypto.EncryptBytes(resetKek, dek);
                ResetSalt = resetSalt;
            }
        }

        Seal();
        return true;
    }
}

/// <summary>Lista de diários e o arquivo diaries.json (na pasta de dados do app).</summary>
internal static class DiaryStore
{
    private sealed class Dto
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public DateTime Created { get; set; }
        public DateTime Updated { get; set; }
        public string? ImagePath { get; set; }
        public double ImageZoom { get; set; } = 1;
        public double ImageX { get; set; } = 0.5;
        public double ImageY { get; set; } = 0.5;
        public bool Hidden { get; set; }
        public string? Text { get; set; }        // só em diários sem senha
        public string? Salt { get; set; }        // base64; só em diários com senha
        public string? WrapNonce { get; set; }
        public string? Wrapped { get; set; }
        public string? ResetSalt { get; set; }
        public string? ResetNonce { get; set; }
        public string? ResetWrapped { get; set; }
        public string? Nonce { get; set; }
        public string? Cipher { get; set; }
    }

    private static byte[]? B(string? base64) => string.IsNullOrEmpty(base64) ? null : Convert.FromBase64String(base64);
    private static string? S(byte[]? bytes) => bytes is null ? null : Convert.ToBase64String(bytes);

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private static readonly object WriteGate = new();

    public static string FilePath => Path.Combine(AppPaths.DataDir, "diaries.json");

    /// <summary>True se o arquivo existia mas não pôde ser lido: nesse caso o app não grava por cima (veja Save).</summary>
    public static bool LoadFailed { get; private set; }

    public static List<DiaryInfo> Load()
    {
        LoadFailed = false;
        var list = new List<DiaryInfo>();

        try
        {
            if (!File.Exists(FilePath)) return list;

            var dtos = JsonSerializer.Deserialize<List<Dto>>(File.ReadAllText(FilePath), Options);
            if (dtos is null) return list;

            foreach (var dto in dtos)
            {
                if (string.IsNullOrEmpty(dto.Id)) continue;

                var diary = new DiaryInfo(dto.Id, dto.Title, dto.Created, dto.Updated)
                {
                    ImagePath = AppPaths.ResolveImage(dto.ImagePath),
                    Frame = new ImageFrame { Zoom = dto.ImageZoom, X = dto.ImageX, Y = dto.ImageY }.Sanitized(),
                    Hidden = dto.Hidden,
                };

                if (dto.Salt is not null && dto.Nonce is not null && dto.Cipher is not null)
                {
                    diary.Salt = B(dto.Salt);
                    diary.WrapNonce = B(dto.WrapNonce);
                    diary.Wrapped = B(dto.Wrapped);
                    diary.ResetSalt = B(dto.ResetSalt);
                    diary.ResetNonce = B(dto.ResetNonce);
                    diary.ResetWrapped = B(dto.ResetWrapped);
                    diary.Nonce = B(dto.Nonce);
                    diary.Cipher = B(dto.Cipher);
                }
                else
                {
                    diary.Text = dto.Text ?? string.Empty;
                }

                list.Add(diary);
            }
        }
        catch (Exception)
        {
            LoadFailed = true;

            // Arquivo ilegível: guarda uma cópia e não grava por cima enquanto o app estiver aberto.
            try
            {
                File.Copy(FilePath, FilePath + ".bak", overwrite: true);
            }
            catch (Exception)
            {
                // sem permissão: segue sem a cópia
            }

            list.Clear();
        }

        return list;
    }

    /// <summary>Transforma os diários em JSON (feito na thread da interface, para pegar um retrato consistente).</summary>
    public static string Capture(IEnumerable<DiaryInfo> diaries)
    {
        var dtos = diaries.Select(d =>
        {
            var dto = new Dto
            {
                Id = d.Id,
                Title = d.Title,
                Created = d.Created,
                Updated = d.Updated,
                ImagePath = d.ImagePath,
                ImageZoom = d.Frame.Zoom,
                ImageX = d.Frame.X,
                ImageY = d.Frame.Y,
                Hidden = d.Hidden,
            };

            if (d.Protected)
            {
                dto.Salt = S(d.Salt);
                dto.WrapNonce = S(d.WrapNonce);
                dto.Wrapped = S(d.Wrapped);
                dto.ResetSalt = S(d.ResetSalt);
                dto.ResetNonce = S(d.ResetNonce);
                dto.ResetWrapped = S(d.ResetWrapped);
                dto.Nonce = S(d.Nonce);
                dto.Cipher = S(d.Cipher);
            }
            else
            {
                dto.Text = d.Text;
            }

            return dto;
        }).ToList();

        return JsonSerializer.Serialize(dtos, Options);
    }

    /// <summary>
    /// Grava de forma atômica (arquivo temporário + troca). Devolve false se não conseguiu.
    /// file: o diaries.json do perfil da sessão (preso à sessão, para nunca gravar na pasta de outro perfil).
    /// </summary>
    public static bool Write(string json, string file)
    {
        if (LoadFailed) return false; // o arquivo antigo não pôde ser lido: não o sobrescreve

        lock (WriteGate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);

                var temp = file + ".tmp";
                File.WriteAllText(temp, json);
                File.Move(temp, file, overwrite: true);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
