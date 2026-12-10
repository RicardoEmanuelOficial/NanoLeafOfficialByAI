# Nano Leaf

Organizador pessoal para **Windows, Linux e macOS**, escrito em **C#** com **Avalonia**. Android e iPhone vêm depois.

> Projeto feito com o **Claude** (IA da Anthropic) a pedido de Ricardo Emanuel. Serve para uso próprio e para quem quiser estudar o código.

**Versão atual:** 0.1 (Beta) (C#), na pasta [`versoes/CSharp/V0.0/v0.1-beta`](versoes/CSharp/V0.0/v0.1-beta).

## O que o app faz

- **Cartões e abas:** os cartões ficam num carrossel, separados em abas numa barra no estilo dock do macOS (com zoom ao passar o mouse). Cada cartão pode ter imagem, cor e enquadramento, e abre com uma transição a partir da própria imagem.
- **Tipos de cartão:** Tarefas (lista e calendário com lembretes), Anotação e Misto (blocos inseridos com "/", incluindo tabelas).
- **Busca rápida (Alt+Q):** no estilo do Spotlight, procura cartões em todas as abas pelo título e pelo conteúdo, e mostra a aba de cada resultado.
- **Relógios na dock:** timer, alarme e pomodoro, com sons prontos ou importados (.wav, .mp3, .ogg).
- **Diário privado (Ctrl+Alt+Shift+Z):** senha opcional e criptografia AES-256-GCM.
- **Perfis:** vários perfis, com tela de login (a senha é opcional).
- **Modo de repouso:** clique no relógio para ver o relógio grande sobre as imagens dos cartões.
- **Mais:** clima (Open-Meteo), fontes importadas, cor do contorno, atalhos editáveis, backup e importação, e uma opção para desligar todas as animações.

## Como rodar

Você precisa do **SDK do .NET 11**. Para conferir se ele está instalado, rode `dotnet --list-sdks`.

```bash
cd versoes/CSharp/V0.0/v0.1-beta
dotnet run
```

Na primeira compilação, o `dotnet` baixa os pacotes (Avalonia 11.2.3, SkiaSharp, NLayer e NVorbis), então precisa de internet. Se o build reclamar, apague as pastas `bin/` e `obj/` e tente de novo.

Os dados ficam na pasta de dados do usuário (no Windows, `%APPDATA%\NanoLeaf`), separados por perfil.

## Atalhos principais

| Tecla | Ação |
|---|---|
| ← → | Trocar de cartão |
| Enter | Abrir o cartão atual |
| Esc | Sair do cartão (na tela principal: trocar de perfil) |
| Alt+Q | Busca rápida |
| Ctrl + / Ctrl − | Criar / excluir cartão |
| Alt + / Alt − | Criar / excluir aba |
| Alt+← / Alt+→ | Voltar / avançar (como no navegador) |
| Ctrl+Alt+Shift+Z | Diário |

Todos podem ser trocados ou desligados em **Configurações › Atalhos**.

## Organização do repositório

```
versoes/
  CSharp/              versões em C# (Avalonia)
    V0.0/
      README.md        lista das versões e o que mudou
      app/
      v0.1-beta/       versão atual, com o código completo
        Program.cs     início do app
        UI/            telas (janela principal, cartões, estilos)
        Data/          modelos e gravação dos dados
        Images/        importação, compressão e cache de imagens
        Services/      clima, sons, fontes importadas, senhas
  Rust/                versões em Rust (planejadas)
    V0.0/
      app/
```

A lista de versões em C# e o que mudou em cada uma estão em [`versoes/CSharp/V0.0/README.md`](versoes/CSharp/V0.0/README.md).

## Licença

Ainda não definida. Uma licença será adicionada em breve.
