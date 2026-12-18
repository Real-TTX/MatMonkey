<p align="center"><img src="src/MatMonkey.Web/wwwroot/logo.svg" width="92" alt="MatMonkey"></p>

# MatMonkey

Mit MatMonkey verwaltest du Userskripte auf deinem eigenen Server. Die Browsererweiterung führt sie manuell oder beim Laden einer freigegebenen Website aus. Mit KI kannst du außerdem einmalige Aktionen planen und eigene Dialoge für wiederkehrende Aufgaben erstellen.

**[Erweiterung herunterladen (ZIP)](https://github.com/Real-TTX/MatMonkey/releases/latest/download/MatMonkey.zip)** · [Anleitung für Chrome, Brave und Edge](docs/extension.md) · [Automatische Updates für Brave unter Windows](docs/extension.md#automatische-updates-für-brave-unter-windows) · [Lokaler Installationsassistent](http://localhost:8097/Install)

![Vorlagen im Skript-Store](docs/store.png)

## In wenigen Minuten zum ersten Skript

Du brauchst Docker mit Compose und einen Chromium-Browser mit der User Scripts API ab Version 138.

```sh
git clone https://github.com/Real-TTX/MatMonkey.git
cd MatMonkey
docker compose -f docker-compose.local.yml up -d --build
```

1. Öffne [MatMonkey](http://localhost:8097) und wähle Benutzername und Passwort. Das erste erfolgreich angelegte Konto erhält Administratorrechte. Lege es an, bevor du den Server öffentlich zugänglich machst.
2. Öffne im Menü **[Erweiterung installieren](http://localhost:8097/Install)** und klicke auf **Erweiterung herunterladen**. Die Anleitung auf der Seite passt sich an Chrome oder Edge an. Entpacke die ZIP-Datei, öffne `chrome://extensions` oder `edge://extensions` und lade den Ordner im Entwicklermodus. Erlaube in den Details der Erweiterung die Ausführung von Nutzerskripten.
3. Klicke im Web auf **Browser verbinden**. Falls sich das Popup nicht öffnet, klicke im selben Tab auf das MatMonkey-Symbol. Die Erweiterung übernimmt Serveradresse und Einmalcode. Prüfe Adresse und Gerätenamen und bestätige mit **Verbinden**. Der Code gilt fünf Minuten und der Gerätezugang 90 Tage.
4. Öffne im **Skript-Store** die Vorlage **Externe Links**. Gib eine Website wie `https://example.org` ein, prüfe den Quelltext, aktiviere und speichere das Skript. Öffne die Website und starte das Skript im Popup. Ein Pfeil markiert jeden externen Link.

Für eigene Skripte führt **Neues Skript** im Popup direkt zum Editor mit der aktuellen Website. Die Freigabe automatischer Skripte gilt nur für die geprüfte Fassung. Nach einer Änderung musst du sie erneut bestätigen. Die Skripte laufen in der isolierten Umgebung der User Scripts API. Website, Pfad und Auslöser legst du im Editor fest. Die Kommentarzeile `// @grant MatMonkey.ai` fordert optional Zugriff auf die [KI-Schnittstelle für Text und Bilder](docs/extension.md#ki-im-userscript) an.

## Mit KI auf einer Website arbeiten

Öffne auf der Zielseite **MatMonkey → Skripte → Mit KI erstellen**. Beschreibe, was das JavaScript dort tun soll und wann es die KI aufrufen darf. Für die Zuordnung zu Formularfeldern kannst du der KI die Feldnamen freigeben. Prüfe den erzeugten Code, aktiviere ihn und speichere ihn. Für einen dauerhaften Button wählst du im Popup das neue Skript und **Jetzt und beim Laden starten**. [Anleitung für Userscripts](docs/extension.md#userscript-erstellen)

Im Web kannst du unter **Meine Skripte → Mit KI erstellen** die Website selbst angeben. Für eine **Einmalige Aktion** im Popup kannst du etwa „Hebe die Überschrift hervor und fülle das Feld Ort mit Köln“ anfordern. Prüfe den Vorschlag und wähle **Anwenden**.

Bestehende Skripte änderst du direkt auf der Zielseite unter **MatMonkey → Skripte → Mit KI bearbeiten**. Beschreibe den Änderungswunsch und gib den Quelltext frei. [Vergleiche den Vorschlag mit dem Original](docs/extension.md#bestehendes-skript-mit-ki-bearbeiten), bevor du ihn übernimmst.

Im **Skript-Store** findest du den [Template Manager für Kleinanzeigen](docs/extension.md#template-manager-für-kleinanzeigen). Das [Userscript](scripts/kleinanzeigen-template-manager.user.js) nutzt die ganze Seite. Ziehe bis zu zwölf Fotos hinein, lass die KI mehrere Entwürfe mit Titel, Beschreibung und Preis erstellen und korrigiere bei Bedarf die Fotozuordnung. Unter **Vorgaben** richtest du eigene KI-Anweisungen und einen festen Textanhang wie dein Impressum ein. Der Manager ergänzt den Anhang lokal. Du prüfst die Angaben, überträgst sie und veröffentlichst jede Anzeige selbst.

## Docker-Stacks

| Datei | Web | pgAdmin | Build |
| --- | --- | --- | --- |
| `docker-compose.yml` | [8097](http://localhost:8097) | – | `main` · `ghcr.io/real-ttx/matmonkey:latest` |
| `docker-compose.dev.yml` | [8097](http://localhost:8097) | [8098](http://localhost:8098) | `dev` · `ghcr.io/real-ttx/matmonkey:nightly` |
| `docker-compose.local.yml` | [8097](http://localhost:8097) | [8098](http://localhost:8098) | lokaler Quelltext |

Alle Dateien sind eigenständig und brauchen keine `.env`. Starte jeweils einen Stack. Für das Release genügen `docker compose pull` und `docker compose up -d`. Beim Wechsel der Compose-Datei wechselt auch der Stack mit seinen Datenvolumes. Verwende für Start, Protokolle, Aktualisierung und Stopp dieselbe Datei.

Der Webserver lauscht am Host auf der Loopback-Adresse. Für andere Geräte verwende einen HTTPS-Reverse-Proxy und konfiguriere die vertrauenswürdige Proxyadresse wie unter [Plattform](docs/platform.md) beschrieben. PostgreSQL 17 ist nur über den Unix-Socket im Stack erreichbar. Nur vertrauenswürdige Container dürfen das Socket-Volume einbinden. pgAdmin läuft lokal im Desktopmodus ohne separate Anmeldung. Gib Port 8098 nicht weiter.

**Datensicherung** – Sichere PostgreSQL. Schließe kurzlebige Anmeldungen und Kopplungen beim Export aus. Bewahre den Schlüsselring und den KI-Tresor im Volume `data` bei Updates und Wiederherstellungen am ursprünglichen Ort auf. Sie gehören in kein Backup. Bei Verlust müssen KI-Profile neu verbunden werden. Betreibe eine Webinstanz pro Tresor.

```sh
docker compose exec -T db pg_dump -U matmonkey -d matmonkey -Fc --exclude-table-data='public."UserSessions"' --exclude-table-data='public."Devices"' > matmonkey.dump
```

## Komponenten

- **[Browsererweiterung](docs/extension.md)** – Manifest V3, Kopplung, Synchronisation, Zugriff je Website und automatische Aktionen. Server und Erweiterung müssen für die Ausführung verbunden sein.
- **[KI](docs/ai.md)** – Gemeinsame Profile für Mistral, OpenAI, DeepSeek, OpenRouter, ChatGPT oder den eigenen Server. MatAi ist als Relay optional. Jeder Nutzer hat eigene Budgets und einen eigenen Verlauf. Die Geräteanmeldung bei ChatGPT hängt vom verwendeten Codex-Protokoll ab.
- **[KI-Erweiterungen](docs/ai.md#eigene-erweiterungen)** – Dialoge mit Text- und Zahlenfeldern, optionalen KI-Vorschlägen und geprüften Aktionen zum Ausfüllen, Hervorheben, Ausblenden, Scrollen und Fokussieren. Seitentext und Formularstruktur gibst du getrennt frei.
- **[Mattiverse](docs/platform.md)** – MatPlatform 2.4.0, MatIdentity, MatSMTP und Zustand über `/api`. Ohne externe Dienste steht der lokale Administrator zur Verfügung.
- **Web-App** – ASP.NET Core 10, Razor Pages und MatUi 0.12.0 aus [MatDesign](https://github.com/Real-TTX/MatDesign). Die Verwaltung ist unter HTTPS oder auf localhost als PWA installierbar. Der Offline-Modus zeigt den Verbindungsstatus und lädt die Seite nach Wiederverbindung neu. Private Daten werden nicht im Offline-Cache gespeichert.

## Entwicklung

```sh
dotnet build MatMonkey.slnx
dotnet test MatMonkey.slnx
node --test tests/extension/*.mjs
```

Benötigt werden das .NET-10-SDK und Node.js 24. Für die Integrationstests verweist `MATMONKEY_TEST_DATABASE` auf eine separate PostgreSQL-Testdatenbank mit der Berechtigung, Schemas anzulegen. Jeder Test räumt sein eigenes Schema auf. Tests verwenden simulierte KI-Anbieter und lokale Mailtests. Für den direkten Start außerhalb von Docker wird die Datenbank über die ASP.NET-Core-Einstellung `ConnectionStrings:Database` angebunden.

GitHub Actions testet alle Branches und baut das Docker-Image sowie das ZIP der Erweiterung. Die Workflow-Laufnummer ist die fortlaufende Buildnummer, das Datum gilt in UTC. Auf `main` entsteht beispielsweise `0.1.42-20261217`, auf `dev` und weiteren Branches `nightly-43-20261217`, lokal `local-20261217`. Nur `main` aktualisiert `latest` und nur `dev` aktualisiert `nightly`.

Die Kopien von MatUi in Web-App und Erweiterung stammen aus demselben MatDesign-Download. Mit dem Schwesterverzeichnis lässt sich die Version per `node ../MatDesign/tools/matui-check.js .` prüfen.
