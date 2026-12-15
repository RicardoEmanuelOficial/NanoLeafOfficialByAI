<h1 align="center">NanoLeaf </h1>

<div align="center" data-importer="border">
  <img style="100%" src="https://capsule-render.vercel.app/api?type=waving&height=95&section=header&reversal=false&fontSize=70&fontColor=FFFFFF&fontAlign=50&fontAlignY=50&rotate=0&stroke=-&strokeWidth=0&animation=fadeIn&descSize=28&descAlign=50&descAlignY=80&textBg=false&theme=cobalt"  />
</div>

Organizador pessoal para **Windows, Linux e macOS**, escrito em **C#** com **Avalonia**. Android e iPhone vêm depois.

> Projeto feito com o **Claude** (IA da Anthropic). para uso pessoal e estudo do código.

**Versão atual:** 0.1 (Beta) (C#), está no arquivo [`versoes/CSharp/V0.0/v0.1-beta.zip`](../versoes/CSharp/V0.0/v0.1-beta.zip) e na [pré-release](https://github.com/RicardoEmanuelOficial/NanoLeafOfficialByAI/releases).

## O que o app faz
**Cartões e abas**: O app distribui suas funções em "cartões" que ficam em abas dentro de um dock estilo macOS (com zoom ao passar o mouse). Cada cartão pode ter imagem, cor e enquadramento, e abre com uma transição a partir da própria imagem.

**Tipos de cartão**: Tarefas (lista e calendário com lembretes), Anotação e Misto (blocos inseridos com "/", incluindo tabelas).

**Busca rápida (Alt+Q)**: procura cartões em todas as abas pelo título e pelo conteúdo, e mostra a aba de cada cartão.

**Relógios no dock**: timer, alarme e pomodoro, com sons prontos ou importados (.wav, .mp3, .ogg).

**Diário privado (Ctrl+Alt+Shift+Z)**: senha opcional e criptografia AES-256-GCM.

**Perfis**: vários perfis, com tela de login (a senha é opcional).

**Modo de repouso**: clique no relógio para ver o relógio grande sobre as imagens dos cartões.

**Mais**: clima (Open-Meteo), fontes importadas, cor do contorno, atalhos editáveis, backup e importação, e uma opção para desligar todas as animações.

## Como rodar

Você precisa do **SDK do .NET 11**. Para conferir se ele está instalado, rode `dotnet --list-sdks`.

Extraia o `v0.1-beta.zip`, entre na pasta `v0.1-beta` que sai dele e rode:

```bash
cd v0.1-beta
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
      v0.1-beta.zip    versão atual, com o código completo; dentro do zip:
        Program.cs     início do app
        UI/            telas (janela principal, cartões, estilos)
        Data/          modelos e gravação dos dados
        Images/        importação, compressão e cache de imagens
        Services/      clima, sons, fontes importadas, senhas
  Rust/                versões em Rust (planejadas)
    V0.0/
      app/
```

A lista de versões em C# e o que mudou em cada uma estão em [`versoes/CSharp/V0.0/README.md`](../versoes/CSharp/V0.0/README.md)
.

## Licença open sorce

Ainda estou pensando sobre adicionar uma licença para open source. Caso adicione futuramente, as informações serão adicionadas aqui; caso não adicione futuramente, fique tranquilo: não vejo problema nenhum de modificar, estudar e redistribuir sua própria versão (seja ela paga ou não). A única coisa que te peço é linkar esse repositório para que outros estudem, modifiquem e coloquem a mão na massa.
