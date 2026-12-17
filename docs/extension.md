# MatMonkey im Browser

Die Erweiterung ist für Chrome ab Version 138 und kompatible Chromium-Browser wie aktuelle Edge-Versionen gedacht. Sie nutzt Manifest V3 und die native [User Scripts API](https://developer.chrome.com/docs/extensions/reference/api/userScripts). Installiere sie in dem Browserprofil, in dem deine Skripte laufen sollen.

[Erweiterung herunterladen (ZIP)](https://github.com/Real-TTX/MatMonkey/releases/latest/download/MatMonkey.zip) · [Installationsassistent auf dem lokalen Server](http://localhost:8097/Install)

![Download und Einrichtung für Chrome oder Edge](install.png)

## Browser verbinden

1. Starte MatMonkey und melde dich im Web an. Öffne im Menü **Erweiterung installieren** und lade das ZIP über **Erweiterung herunterladen**. Über die Reiter wechselst du zwischen den Anleitungen für Chrome und Edge.
2. Entpacke die Erweiterung aus dem Build oder verwende den Ordner [extension](../extension) des Repositorys. Öffne `chrome://extensions` oder `edge://extensions`, aktiviere den Entwicklermodus und wähle **Entpackte Erweiterung laden**. Wähle den Ordner mit der `manifest.json`.
3. Aktiviere in den Details der Erweiterung **Nutzerscripts zulassen** (englisch *Allow User Scripts*). Die Bezeichnung hängt vom Browser ab. Falls die Einstellung erst später aktiviert wurde, lade die Erweiterung neu.
4. Klicke im Web auf **Browser verbinden**. Auf [monkey.rltx.de](https://monkey.rltx.de/Devices) öffnet sich die Erweiterung automatisch. Bei einer eigenen Installation oder falls das Popup geschlossen bleibt, klicke im selben Tab auf das MatMonkey-Symbol.
5. Die Erweiterung übernimmt die Serveradresse aus dem Tab und den Einmalcode von der Seite. Prüfe die Adresse, passe bei Bedarf den Gerätenamen an und klicke auf **Verbinden**. Erlaube den Zugriff auf den Server, wenn der Browser danach fragt.

Der Code gilt fünf Minuten. Bei einer Änderung der Serveradresse löscht die Erweiterung den übernommenen Code aus dem Formular. Du kannst Adresse und Code auch von Hand übertragen. Lokal lautet die Adresse `http://localhost:8097`, für andere Rechner ist HTTPS ohne Unterpfad erforderlich. Die Erweiterung merkt sich manuelle Eingaben für Adresse und Gerätenamen bis zur Kopplung oder zum Ende der Browsersitzung. Sie speichert den Code nicht.

Bei einem Update mit derselben entpackten Erweiterung kannst du die Dateien im gleichen Ordner ersetzen und die Erweiterung neu laden. **Gerät → Trennen** entfernt die lokale Anmeldung und fordert beim Server den Widerruf an. Ist er offline, widerrufe das Gerät später auch im Web. Die Anmeldung endet außerdem nach 90 Tagen.

## Erstes Skript testen

Öffne eine normale Webseite, etwa [example.org](https://example.org/). Klicke im Popup unter **Skripte** auf **Neues Skript**. Der Editor übernimmt die Adresse der Website ohne Pfad, Suchparameter oder Fragment. Gib dem Skript einen Namen, wähle JavaScript und aktiviere es. Ein Test, der die erste Überschrift umrandet, genügt.

```js
const title = document.querySelector("h1");
if (title) title.style.outline = "3px solid currentColor";
```

Speichere das Skript. Öffne auf der Zielseite erneut das Popup, wähle das Skript, kontrolliere seinen Quelltext und drücke **Jetzt starten**. Die Umrandung verschwindet beim Neuladen.

Für eine Automatik wählst du im Editor den Auslöser beim Laden. Öffne das Skript im Popup, prüfe die Website und wähle **Beim Laden starten**. Erlaube den Zugriff auf diese Website. Lade die Seite neu. Die Zahl am Symbol zeigt die Anzahl der Aktionen, ein Ausrufezeichen kennzeichnet einen Fehler. Im Popup stehen die Ergebnisse. Unter **Gerät → Website-Buttons und Automatik** kannst du Freigaben auch auf anderen Websites beenden.

## Einmalige Aktionen und eigene Erweiterungen

Öffne MatMonkey auf der gewünschten Website und gehe zu **KI**. Für die KI-Funktionen braucht der Server einen [KI-Zugang](ai.md). Falls die neuen Menüpunkte fehlen, aktualisiere das entpackte ZIP und lade die Browsererweiterung neu.

- **Einmalige Aktion** öffnet einen Dialog für den aktuellen Tab. Gib etwa „Fülle Ort mit Köln und hebe die Überschrift hervor“ ein. Wähle **Aktionen planen**, prüfe die Schritte und entferne bei Bedarf einzelne Häkchen. **Anwenden** führt die Auswahl aus. Es entsteht kein gespeichertes Skript.
- **Erweiterung erstellen** erzeugt einen wiederverwendbaren Dialog innerhalb von MatMonkey. Ein Beispielauftrag ist „Erstelle eine Vorlage für Inserate mit Titel, Beschreibung und Preis. Nutze später Bilder und meine Notizen für Vorschläge. Lass mich einen Schlusstext anhängen.“ Wähle **Entwurf erstellen**, dann **Entwurf prüfen und aktivieren**. Kontrolliere Website, Felder, KI-Auftrag und Aktionen im Editor. Aktiviere und speichere den Entwurf. Öffne ihn auf der Zielseite unter **Skripte**.

**Formularstruktur freigeben** liefert der KI die angezeigten Feldnamen, Typen und Ziele ohne eingegebene Formularwerte. **Auswahl oder Seitentext freigeben** ist unabhängig davon. Prüfe beide Vorschauen auf private Inhalte. **Anweisung anzeigen** sendet die freigegebenen Angaben zur Vorschau an deinen Server. Erst beim Start geht der Auftrag an den KI-Anbieter.

### Button auf der Website

1. Wähle in der Web-App **Meine Skripte → Mit KI erstellen**. Oder öffne eine gespeicherte KI-Aktion und wähle **Als Erweiterung erstellen**. Die ursprüngliche Aktion bleibt erhalten.
2. Beschreibe die Felder und die gewünschten Aktionen. Lege die Website, den Pfad und optional den Namen auf dem Button fest. Wähle **Entwurf erstellen**, prüfe die Schritte und setze **Aktivieren und an verbundene Browser übertragen**. Klicke auf **Speichern**.
3. Öffne die Zielseite. Wähle im MatMonkey-Popup unter **Skripte** beim gewünschten Dialog **Button auf Website anzeigen**. Bestätige den Zugriff auf diese Website. Diese Freigabe gilt pro Browser und Fassung der Erweiterung.
4. Der Button erscheint rechts unten auf passenden Seiten und öffnet den Dialog. Du kannst mehrere Dialoge einblenden und die Leiste über das Minus minimieren. Der Seitenaufruf löst für den Button keine KI-Anfrage aus. Erst im Dialog entscheidest du, welche Angaben du überträgst.

Mit **Button entfernen** im Popup blendest du ihn wieder aus. Unter **Gerät → Website-Buttons und Automatik** siehst du alle Freigaben. Nach Änderungen am Dialog gibst du den Button erneut frei. Eine deaktivierte Erweiterung verschwindet bei der nächsten Synchronisierung. Auf der gekoppelten MatMonkey-Instanz, internen Browserseiten und geschützten Seiten steht kein Button zur Verfügung.

### Kleinanzeigen-Anzeigenmanager

1. Öffne im **Skript-Store** die Vorlage **Kleinanzeigen · Anzeigenmanager**. Trage die genaue Website des Anzeigenformulars ein, etwa `https://www.kleinanzeigen.de`. Prüfe den vorgegebenen Schlusstext, aktiviere die Vorlage und speichere sie.
2. Öffne den Anzeigenmanager über seinen Website-Button oder das Popup. Du kannst direkt mit bis zu drei Fotos als JPEG, PNG oder WebP mit je höchstens 16 MiB beginnen. Die KI wertet alle Ansichten zusammen aus. Ergänze bei Bedarf Zustand und Zubehör.
3. Für KI-Vorschläge gibst du die Dialogfelder, Hinweise und ausgewählten Bilder frei und klickst auf **Mit KI ausfüllen**. Die Erkennung setzt ein bildfähiges Modell voraus. Kontrolliere Modellbezeichnung, Zustand und Preis. Der Preis ist eine Schätzung ohne Live-Suche. Du kannst alle Felder auch von Hand ausfüllen.
4. Wähle, ob und wo der Schlusstext angehängt wird. Änderungen im Dialog gelten für diesen Aufruf. Unter **Bearbeiten** passt du die Vorlage dauerhaft an.
5. Prüfe die Zuordnung von Titel, Beschreibung und Preis. Bei fehlenden Feldern öffne zuerst den betreffenden Formularabschnitt und wähle **Felder suchen**. Wähle das passende Ziel aus der Liste oder deaktiviere den Schritt. **Anwenden** überträgt die ausgewählten Angaben. Lade die Fotos für das Inserat auf der Website selbst hoch und veröffentliche es nach deiner Prüfung.

### Grenzen und Rückgängig

Die Dialoge starten manuell und arbeiten im ursprünglichen Hauptdokument. Nach einem Neuladen öffnest du den Dialog erneut. MatMonkey kann sichtbare, bearbeitbare Text-, Such- und Zahlenfelder, Textbereiche und einfache Auswahllisten befüllen. Leere Vorschläge werden übersprungen. Individuelle Website-Komponenten können eine manuelle Eingabe erfordern. Weitere Aktionen sind Ausblenden, Hervorheben, Scrollen und Fokussieren. MatMonkey klickt keine Schaltflächen an und schickt kein Formular ab.

**Rückgängig** im offenen Dialog nimmt die letzte Anwendung auf dieser Seite zurück, soweit die Elemente noch vorhanden und unverändert sind. Eine Website kann Eingaben sofort speichern. Solche serverseitigen Folgen kann MatMonkey nicht zurücknehmen.

## Fragen und einfache Skriptentwürfe

- Unter **KI** kannst du im Popup auch eine Frage stellen oder mit **Skript entwerfen** einen einfachen Entwurf zum Ausblenden oder Hervorheben von Elementen anlegen.
- Der Server erhält die Website-Adresse ohne Pfad. Markierter Text oder Seitentext, Seitentitel und Hinweise auf HTML-Elemente werden nur mit deiner Freigabe erfasst. Du kannst den Text vor der Übermittlung bearbeiten. Auch eine Überschrift oder eine Element-ID kann persönliche Daten enthalten.
- **Vollständige Anweisung anzeigen** sendet die Angaben zur Vorschau an deinen Server. Mit **Starten** löst du den Modellaufruf aus. Halte das Popup bis zur Antwort offen. Prüfe neue Entwürfe im Web, bevor du sie aktivierst.
- Bei gespeicherten KI-Aktionen muss der Server den Seitenkontext für dieses Skript erlauben. Für jeden automatischen Lauf bleibt der Zugriff aus, bis du zusätzlich im Popup **Seitentext bei jedem Laden an die KI senden** auswählst und die Automatik freigibst. Diese Freigabe gilt für den gesamten eingestellten Pfadbereich. Zum Ändern beende die Automatik und erteile die Freigabe erneut. Jeder Aufruf kann Kosten verursachen.

## Berechtigungen und Grenzen

Für die direkte Kopplung und die Server-API fordert die Erweiterung bei der Installation oder beim Update Zugriff auf `https://monkey.rltx.de` an. Das Skript für die automatische Übernahme läuft nur auf `https://monkey.rltx.de/Devices?handler=Pair`. Erst dein Klick auf **Verbinden** sendet den Code an den Server.

Ein Klick auf das Symbol gibt vorübergehend Zugriff auf den [aktiven Tab](https://developer.chrome.com/docs/extensions/develop/concepts/activeTab). Für andere Server und für automatische Aktionen fragt die Erweiterung [Websiteberechtigungen](https://developer.chrome.com/docs/extensions/reference/api/permissions) einzeln ab. Der Browser fasst Ports derselben Website zusammen. MatMonkey vergleicht zusätzlich Protokoll, Host und Port und prüft das Pfadpräfix. Beispielsweise passt `/artikel/` zu `/artikel/42`, aber nicht zu `/artikelarchiv`.

Skripte laufen im Hauptdokument einer HTTP- oder HTTPS-Seite in einer eigenen JavaScript-Umgebung. Der gekoppelte MatMonkey-Ursprung, interne Browserseiten und Unterframes sind ausgenommen. Automatische Aktionen beginnen nach dem Laden des Dokuments. Bei einem Pfadwechsel innerhalb einer Web-App aktualisiert MatMonkey die sichtbaren Buttons, ohne automatische Aktionen erneut auszuführen. Skripte haben Zugriff auf den Seiteninhalt und können ihn verändern. Prüfe deshalb auch Skripte aus dem Store.

MatMonkey prüft den Skriptstand vor der Ausführung und synchronisiert beim Öffnen, über die Schaltfläche rechts oben und regelmäßig im Hintergrund. Abschalten, Widerruf oder eine Änderung der Skriptversion entziehen bei der nächsten Synchronisierung die automatische Freigabe. Bereits ausgeführte Änderungen bleiben bis zum Neuladen der Seite sichtbar. Ist der Server nicht erreichbar, startet kein zwischengespeicherter Code.

Die Erweiterung speichert die Geräteanmeldung und Freigaben lokal im Browserprofil, beschränkt auf vertrauenswürdige Erweiterungskontexte. Sie verwendet keine Browser-Synchronisation für Anmeldedaten. Automatische Ergebnisse bleiben im Sitzungsspeicher bis zur Navigation, zum Schließen des Tabs oder zum Trennen. Der API-Schlüssel des KI-Anbieters bleibt auf dem Server. Die [Lebensdauer von Manifest-V3-Workern](https://developer.chrome.com/docs/extensions/develop/concepts/service-workers/lifecycle) ist begrenzt. Reverse-Proxys sollten den Antwortstrom von `/api/extension/run` ohne Pufferung weiterleiten.

## Prüfung im Entwicklungsbetrieb

Mit Node.js 24 im Projektordner laufen die Tests ohne Paketinstallation.

```sh
node --test tests/extension/*.mjs
```

Prüfe zusätzlich im Browser den Ablauf mit einer separaten Testseite und einem Testkonto. Nach dem Ändern des Skripts darf eine frühere Automatik nicht erneut starten. Widerrufe danach das Gerät im Web. Beim nächsten Synchronisieren muss die Kopplungsmaske erscheinen.
