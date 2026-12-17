# MatMonkey im Browser

Die Erweiterung ist für Chrome ab Version 138 und kompatible Chromium-Browser wie aktuelle Edge-Versionen gedacht. Sie nutzt Manifest V3 und die native [User Scripts API](https://developer.chrome.com/docs/extensions/reference/api/userScripts). Installiere sie in dem Browserprofil, in dem deine Skripte laufen sollen.

[Erweiterung herunterladen (ZIP)](https://github.com/Real-TTX/MatMonkey/releases/latest/download/MatMonkey.zip) · [Installationsassistent auf dem lokalen Server](http://localhost:8097/Install)

![Download und Einrichtung für Chrome oder Edge](install.png)

## Browser verbinden

1. Starte MatMonkey und melde dich im Web an. Öffne im Menü **Erweiterung installieren** und lade das ZIP über **Erweiterung herunterladen**. Über die Reiter wechselst du zwischen den Anleitungen für Chrome und Edge.
2. Entpacke die Erweiterung aus dem Build oder verwende den Ordner [extension](../extension) des Repositorys. Öffne `chrome://extensions` oder `edge://extensions`, aktiviere den Entwicklermodus und wähle **Entpackte Erweiterung laden**. Wähle den Ordner mit der `manifest.json`.
3. Aktiviere in den Details der Erweiterung **Nutzerscripts zulassen** (englisch *Allow User Scripts*). Die Bezeichnung hängt vom Browser ab. Falls die Einstellung erst später aktiviert wurde, lade die Erweiterung neu.
4. Öffne MatMonkey über das Erweiterungssymbol. Wähle am Ende der Installationsanleitung **Code erstellen**. Gib in der Erweiterung die Serveradresse, einen Gerätenamen und den einmalig verwendbaren Kopplungscode ein. Wähle **Verbinden** und erlaube den Zugriff auf den Server. Lokal lautet die Adresse `http://localhost:8097`. Für andere Rechner ist eine HTTPS-Adresse ohne Unterpfad erforderlich.

Bei einem Update mit derselben entpackten Erweiterung kannst du die Dateien im gleichen Ordner ersetzen und die Erweiterung neu laden. **Gerät → Trennen** entfernt die lokale Anmeldung und fordert beim Server den Widerruf an. Ist er offline, widerrufe das Gerät später auch im Web. Die Anmeldung endet außerdem nach 90 Tagen.

## Erstes Skript testen

Öffne eine normale Webseite, etwa [example.org](https://example.org/). Klicke im Popup unter **Skripte** auf **Neues Skript**. Der Editor übernimmt die Adresse der Website ohne Pfad, Suchparameter oder Fragment. Gib dem Skript einen Namen, wähle JavaScript und aktiviere es. Ein Test, der die erste Überschrift umrandet, genügt.

```js
const title = document.querySelector("h1");
if (title) title.style.outline = "3px solid currentColor";
```

Speichere das Skript. Öffne auf der Zielseite erneut das Popup, wähle das Skript, kontrolliere seinen Quelltext und drücke **Jetzt starten**. Die Umrandung verschwindet beim Neuladen.

Für eine Automatik wählst du im Editor den Auslöser beim Laden. Öffne das Skript im Popup, prüfe die Website und wähle **Beim Laden starten**. Erlaube den Zugriff auf diese Website. Lade die Seite neu. Die Zahl am Symbol zeigt die Anzahl der Aktionen, ein Ausrufezeichen kennzeichnet einen Fehler. Im Popup stehen die Ergebnisse. Unter **Gerät → Automatische Skripte** kannst du Freigaben auch auf anderen Websites beenden.

## KI-Aktionen

- Richte ein KI-Profil im Web ein. Unter **KI** kannst du im Popup eine Frage stellen oder einen Skriptentwurf zum Ausblenden oder Hervorheben von Elementen anlegen.
- Der Server erhält die Website-Adresse ohne Pfad. Markierter Text oder Seitentext, Seitentitel und Hinweise auf HTML-Elemente werden nur mit deiner Freigabe erfasst. Du kannst den Text vor der Übermittlung bearbeiten. Auch eine Überschrift oder eine Element-ID kann persönliche Daten enthalten.
- **Vollständige Anweisung anzeigen** sendet die Angaben zur Vorschau an deinen Server. Mit **Starten** löst du den Modellaufruf aus. Halte das Popup bis zur Antwort offen. Prüfe neue Entwürfe im Web, bevor du sie aktivierst.
- Bei gespeicherten KI-Aktionen muss der Server den Seitenkontext für dieses Skript erlauben. Für jeden automatischen Lauf bleibt der Zugriff aus, bis du zusätzlich im Popup **Seitentext bei jedem Laden an die KI senden** auswählst und die Automatik freigibst. Diese Freigabe gilt für den gesamten eingestellten Pfadbereich. Zum Ändern beende die Automatik und erteile die Freigabe erneut. Jeder Aufruf kann Kosten verursachen.

## Berechtigungen und Grenzen

Die Erweiterung fordert bei der Installation keine pauschalen Websitezugriffe an. Ein Klick auf das Symbol gibt vorübergehend Zugriff auf den [aktiven Tab](https://developer.chrome.com/docs/extensions/develop/concepts/activeTab). Für den Server und für automatische Aktionen fragt sie [Websiteberechtigungen](https://developer.chrome.com/docs/extensions/reference/api/permissions) einzeln ab. Der Browser fasst Ports derselben Website zusammen. MatMonkey vergleicht zusätzlich Protokoll, Host und Port und prüft das Pfadpräfix. Beispielsweise passt `/artikel/` zu `/artikel/42`, aber nicht zu `/artikelarchiv`.

Skripte laufen im Hauptdokument einer HTTP- oder HTTPS-Seite in einer eigenen JavaScript-Umgebung. Der gekoppelte MatMonkey-Ursprung, interne Browserseiten und Unterframes sind ausgenommen. Automatische Aktionen beginnen nach dem Laden des Dokuments. Ein reiner Routenwechsel innerhalb einer Web-App löst keinen neuen Dokumentaufruf aus. Skripte haben Zugriff auf den Seiteninhalt und können ihn verändern. Prüfe deshalb auch Skripte aus dem Store.

MatMonkey prüft den Skriptstand vor der Ausführung und synchronisiert beim Öffnen, über die Schaltfläche rechts oben und regelmäßig im Hintergrund. Abschalten, Widerruf oder eine Änderung der Skriptversion entziehen bei der nächsten Synchronisierung die automatische Freigabe. Bereits ausgeführte Änderungen bleiben bis zum Neuladen der Seite sichtbar. Ist der Server nicht erreichbar, startet kein zwischengespeicherter Code.

Die Erweiterung speichert die Geräteanmeldung und Freigaben lokal im Browserprofil, beschränkt auf vertrauenswürdige Erweiterungskontexte. Sie verwendet keine Browser-Synchronisation für Anmeldedaten. Automatische Ergebnisse bleiben im Sitzungsspeicher bis zur Navigation, zum Schließen des Tabs oder zum Trennen. Der API-Schlüssel des KI-Anbieters bleibt auf dem Server. Die [Lebensdauer von Manifest-V3-Workern](https://developer.chrome.com/docs/extensions/develop/concepts/service-workers/lifecycle) ist begrenzt. Reverse-Proxys sollten den Antwortstrom von `/api/extension/run` ohne Pufferung weiterleiten.

## Prüfung im Entwicklungsbetrieb

Mit Node.js 24 im Projektordner laufen die Tests ohne Paketinstallation.

```sh
node --test tests/extension/*.mjs
```

Prüfe zusätzlich im Browser den Ablauf mit einer separaten Testseite und einem Testkonto. Nach dem Ändern des Skripts darf eine frühere Automatik nicht erneut starten. Widerrufe danach das Gerät im Web. Beim nächsten Synchronisieren muss die Kopplungsmaske erscheinen.
