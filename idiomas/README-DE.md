<h1 align="center">NanoLeaf </h1>

<div align="center" data-importer="border">
  <img style="100%" src="https://capsule-render.vercel.app/api?type=waving&height=95&section=header&reversal=false&fontSize=70&fontColor=FFFFFF&fontAlign=50&fontAlignY=50&rotate=0&stroke=-&strokeWidth=0&animation=fadeIn&descSize=28&descAlign=50&descAlignY=80&textBg=false&theme=cobalt"  />
</div>

Persönlicher Organizer für **Windows, Linux und macOS**, geschrieben in **C#** mit **Avalonia**. Android und iPhone folgen später.

> Ein Projekt, das mit **Claude** (der KI von Anthropic) entstanden ist – für den persönlichen Gebrauch und zum Studieren des Codes.

**Aktuelle Version:** 0.1 (Beta) (C#), in der Datei [`versoes/CSharp/V0.0/v0.1-beta.zip`](../versoes/CSharp/V0.0/v0.1-beta.zip) und im [Pre-Release](https://github.com/RicardoEmanuelOficial/NanoLeafOfficialByAI/releases).

> Die Oberfläche der App gibt es auf Portugiesisch, Englisch und Deutsch: Wähle die Sprache unter **Einstellungen › Allgemein › Sprache**.

## Was die App kann
**Karten und Tabs**: Die App verteilt ihre Funktionen auf „Karten“, die in Tabs in einem Dock im macOS-Stil liegen (mit Vergrößerung, wenn die Maus darüberfährt). Jede Karte kann ein Bild, eine Farbe und einen Bildausschnitt haben und öffnet sich mit einem Übergang, der aus ihrem eigenen Bild heraus entsteht.

**Kartentypen**: Aufgaben (*Tarefas*: Liste und Kalender mit Erinnerungen), Notiz (*Anotação*) und Gemischt (*Misto*: Blöcke, die mit „/“ eingefügt werden, auch Tabellen).

**Schnellsuche (Alt+Q)**: durchsucht die Karten in allen Tabs nach Titel und Inhalt und zeigt den Tab jeder Karte an.

**Uhren im Dock**: Timer, Wecker und Pomodoro, mit mitgelieferten oder importierten Tönen (.wav, .mp3, .ogg).

**Privates Tagebuch (Strg+Alt+Umschalt+Z)**: optionales Passwort und AES-256-GCM-Verschlüsselung.

**Profile**: mehrere Profile mit Anmeldebildschirm (das Passwort ist optional).

**Ruhemodus**: Klicke auf die Uhr, um sie groß über den Kartenbildern zu sehen.

**Und mehr**: Wetter (Open-Meteo), importierte Schriftarten, Umrissfarbe, anpassbare Tastenkürzel, Backup und Import sowie eine Option, alle Animationen auszuschalten.

## So startest du die App

Du brauchst das **.NET 11 SDK**. Um zu prüfen, ob es installiert ist, führe `dotnet --list-sdks` aus.

Entpacke `v0.1-beta.zip`, wechsle in den Ordner `v0.1-beta`, der dabei entsteht, und führe aus:

```bash
cd v0.1-beta
dotnet run
```

Beim ersten Build lädt `dotnet` die Pakete herunter (Avalonia 11.2.3, SkiaSharp, NLayer und NVorbis), daher brauchst du eine Internetverbindung. Wenn der Build Probleme macht, lösche die Ordner `bin/` und `obj/` und versuche es noch einmal.

Die Daten liegen im Benutzerdatenordner (unter Windows `%APPDATA%\NanoLeaf`), getrennt nach Profil.

## Wichtige Tastenkürzel

| Taste | Aktion |
|---|---|
| ← → | Karte wechseln |
| Enter | Aktuelle Karte öffnen |
| Esc | Karte verlassen (auf dem Hauptbildschirm: Profil wechseln) |
| Alt+Q | Schnellsuche |
| Strg + / Strg − | Karte erstellen / löschen |
| Alt + / Alt − | Tab erstellen / löschen |
| Alt+← / Alt+→ | Zurück / vor (wie im Browser) |
| Strg+Alt+Umschalt+Z | Tagebuch |

Alle lassen sich unter **Einstellungen › Tastenkürzel** ändern oder ausschalten.


## Aufbau des Repositorys

```
versoes/               Versionen („versões“)
  CSharp/              C#-Versionen (Avalonia)
    V0.0/
      README.md        Liste der Versionen und Änderungen (auf Portugiesisch)
      v0.1-beta.zip    aktuelle Version mit dem vollständigen Quellcode; im Zip:
        Program.cs     Startpunkt der App
        UI/            Oberflächen (Hauptfenster, Karten, Stile)
        Data/          Datenmodelle und Speichern
        Images/        Bildimport, Komprimierung und Cache
        Services/      Wetter, Töne, importierte Schriftarten, Passwörter
  Rust/                Rust-Versionen (geplant)
    V0.0/
      app/
```

Die Liste der C#-Versionen und was sich in jeder geändert hat, steht in [`versoes/CSharp/V0.0/README.md`](../versoes/CSharp/V0.0/README.md) (auf Portugiesisch).

## Open-Source-Lizenz

Ich überlege noch, ob ich eine Open-Source-Lizenz hinzufüge. Falls ich das in Zukunft tue, stehen die Infos hier; falls nicht, keine Sorge: Ich habe überhaupt kein Problem damit, wenn du deine eigene Version veränderst, studierst und weiterverbreitest (ob kostenpflichtig oder nicht). Ich bitte dich nur, auf dieses Repository zu verlinken, damit andere es studieren, verändern und selbst Hand anlegen können.
