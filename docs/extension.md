# MatMonkey im Browser

Die Erweiterung ist für Chrome ab Version 138 und kompatible Chromium-Browser wie Brave und Edge gedacht. Sie nutzt Manifest V3 und die native [User Scripts API](https://developer.chrome.com/docs/extensions/reference/api/userScripts). Installiere sie in dem Browserprofil, in dem deine Skripte laufen sollen.

[Erweiterung herunterladen (ZIP)](https://github.com/Real-TTX/MatMonkey/releases/latest/download/MatMonkey.zip) · [Installationsassistent auf dem lokalen Server](http://localhost:8097/Install)

![Download und Einrichtung für Chrome oder Edge](install.png)

## Browser verbinden

1. Starte MatMonkey und melde dich im Web an. Öffne im Menü **Erweiterung installieren** und lade das ZIP über **Erweiterung herunterladen**. Über die Reiter wechselst du zwischen den Anleitungen für Chrome, Brave und Edge.
2. Entpacke die Erweiterung aus dem Build oder verwende den Ordner [extension](../extension) des Repositorys. Öffne `chrome://extensions`, `brave://extensions` oder `edge://extensions`, aktiviere den Entwicklermodus und wähle **Entpackte Erweiterung laden**. Wähle den Ordner mit der `manifest.json`.
3. Aktiviere in den Details der Erweiterung **Nutzerscripts zulassen** (englisch *Allow User Scripts*). Die Bezeichnung hängt vom Browser ab. Falls die Einstellung erst später aktiviert wurde, lade die Erweiterung neu.
4. Klicke im Web auf **Browser verbinden**. Auf [monkey.rltx.de](https://monkey.rltx.de/Devices) öffnet sich die Erweiterung automatisch. Bei einer eigenen Installation oder falls das Popup geschlossen bleibt, klicke im selben Tab auf das MatMonkey-Symbol.
5. Die Erweiterung übernimmt die Serveradresse aus dem Tab und den Einmalcode von der Seite. Prüfe die Adresse, passe bei Bedarf den Gerätenamen an und klicke auf **Verbinden**. Erlaube den Zugriff auf den Server, wenn der Browser danach fragt.

Der Code gilt fünf Minuten. Bei einer Änderung der Serveradresse löscht die Erweiterung den übernommenen Code aus dem Formular. Du kannst Adresse und Code auch von Hand übertragen. Lokal lautet die Adresse `http://localhost:8097`, für andere Rechner ist HTTPS ohne Unterpfad erforderlich. Die Erweiterung merkt sich manuelle Eingaben für Adresse und Gerätenamen bis zur Kopplung oder zum Ende der Browsersitzung. Sie speichert den Code nicht.

Bei einem Update mit derselben entpackten Erweiterung kannst du die Dateien im gleichen Ordner ersetzen und die Erweiterung neu laden. **Gerät → Trennen** entfernt die lokale Anmeldung und fordert beim Server den Widerruf an. Ist er offline, widerrufe das Gerät später auch im Web. Die Anmeldung endet außerdem nach 90 Tagen.

## Automatische Updates für Brave unter Windows

MatMonkey synchronisiert deine Userscripts regelmäßig. Für geänderten Skriptcode prüfst du die Freigabe erneut. Die entpackte Erweiterung selbst kannst du optional mit dem [Windows-Updater](../tools/Update-MatMonkeyBrave.ps1) aktualisieren.

Der Updater ist für die offizielle Installation von **monkey.rltx.de** im Ordner `%LOCALAPPDATA%\MatMonkey\extension` vorgesehen. Die `manifest.json` muss direkt darin liegen. Verwende den Ordner nur für diese Brave-Installation. Bei einem anderen Speicherort oder eigenen Änderungen bleib beim manuellen Update im bisherigen Ordner.

1. Öffne eine regulär installierte PowerShell ab Version 7.2 im ausgecheckten MatMonkey-Repository. Prüfe das Skript unter `tools`. Der folgende Aufruf liest nur die lokale Version und prüft das Paket.

   ```powershell
   ./tools/Update-MatMonkeyBrave.ps1
   ```

2. Bei `current` ist die Installation aktuell, bei `available` liegt ein geprüftes Update bereit. Mit diesem Befehl richtest du die Aufgabe für dein Windows-Konto ein.

   ```powershell
   ./tools/Update-MatMonkeyBrave.ps1 -Mode Install
   ```

3. Die Aufgabe läuft alle 15 Minuten, solange du angemeldet bist. Läuft noch ein Brave-Prozess, wartet das Update bis zum nächsten Durchlauf. Alternativ kannst du bei geschlossenem Brave mit `-Mode Run` einmalig aktualisieren. Die neue Version ist beim nächsten Start verfügbar.

Die Aufgabe vergleicht die Live-Version und die SHA-256-Prüfsumme der ZIP-Datei mit dem zugehörigen stabilen GitHub-Release. Sie überspringt ältere Versionen. Bei Änderungen an Berechtigungen oder anderen Funktionsangaben im Manifest, abweichenden lokalen Dateien oder Fehlern ist eine manuelle Prüfung nötig. Unter `%LOCALAPPDATA%\MatMonkey` bleibt pro Update eine Sicherung des bisherigen Ordners erhalten. Die Erweiterung erhält keine zusätzlichen Rechte. Die Aufgabe aktualisiert ausschließlich die Erweiterung.

Zum Abschalten führst du in PowerShell den folgenden Befehl aus. Er entfernt die geplante Aufgabe. Erweiterung, Updater-Datei, Sicherungen und Browserprofil bleiben erhalten.

```powershell
& "$env:LOCALAPPDATA\MatMonkey\Update-MatMonkeyBrave.ps1" -Mode Uninstall
```

## Erstes Skript testen

Öffne eine normale Webseite, etwa [example.org](https://example.org/). Klicke im Popup unter **Skripte** auf **Neues Skript**. Der Editor übernimmt die Adresse der Website ohne Pfad, Suchparameter oder Fragment. Gib dem Skript einen Namen, wähle JavaScript und aktiviere es. Ein Test, der die erste Überschrift umrandet, genügt.

```js
const title = document.querySelector("h1");
if (title) title.style.outline = "3px solid currentColor";
```

Speichere das Skript. Öffne auf der Zielseite erneut das Popup, wähle das Skript, kontrolliere seinen Quelltext und drücke **Jetzt starten**. Die Umrandung verschwindet beim Neuladen.

Für eine Automatik wählst du im Editor den Auslöser beim Laden. Öffne das Skript im Popup, prüfe die Website und wähle **Jetzt und beim Laden starten**. Erlaube den Zugriff auf diese Website. Das JavaScript startet sofort und bei jedem neuen Laden. Die Zahl am Symbol zeigt die Anzahl der Aktionen beim Laden, ein Ausrufezeichen kennzeichnet einen Fehler. Im Popup stehen die Ergebnisse. Unter **Gerät → Website-Buttons und Automatik** kannst du Freigaben auch auf anderen Websites beenden.

## Userscript erstellen

1. Öffne die gewünschte Seite und wähle im Popup **Skripte → Mit KI erstellen**. Im Web findest du die Funktion unter **Meine Skripte → Mit KI erstellen**. Als Ausgangspunkt kannst du auch eine gespeicherte KI-Aktion öffnen und deren Anweisung übernehmen.
2. Beschreibe die Position, den Auslöser und die gewünschte Wirkung. Ein Beispiel ist „Setze neben die Überschrift einen Button ‚Übersetzen‘. Lass mich die Zielsprache wählen. Schicke erst bei Klick den markierten Text an die KI und zeige die Übersetzung unter der Überschrift.“
3. Optional kannst du im Popup die Formularstruktur oder einen Textauszug freigeben. Die KI erhält die Website ohne Pfad und den Auslöser. **Anweisung anzeigen** zeigt die Anweisung vor dem Modellaufruf. Wähle **Entwurf erstellen** und anschließend **Entwurf prüfen und aktivieren**.
4. Prüfe den JavaScript-Code, insbesondere Zugriffe auf Daten, Klicks und Netzwerkaufrufe. Beschränke Website und Pfad im Editor. Für einen Button auf der Seite gilt der Auslöser **Beim Laden der Seite**. Aktiviere und speichere das Skript.
5. Öffne die Zielseite und wähle das Skript im Popup. Falls es KI-Zugriff anfordert, prüfe, welche Daten es wann überträgt. Erlaube den Zugriff und wähle **Jetzt und beim Laden starten** oder für einen einzelnen Start **Jetzt starten**.

## Bestehendes Skript mit KI bearbeiten

1. Öffne die Zielseite und wähle im Popup unter **Skripte** beim gewünschten JavaScript **Mit KI bearbeiten**. Die Funktion findest du auch im Webeditor des gespeicherten Skripts.
2. Beschreibe eine konkrete Änderung, etwa „Ergänze unter dem Preis ein Feld für die Versandkosten und speichere es mit dem Entwurf“. Prüfe den gespeicherten Quelltext und gib ihn für die Bearbeitung frei. Formularstruktur und Seitentext kannst du separat auswählen und vor dem Senden bearbeiten.
3. **Anweisung anzeigen** zeigt die Vorschau. **Änderungen vorschlagen** sendet Quelltext, Website ohne Pfad, Auslöser, Auftrag und die ausgewählten Angaben an den KI-Anbieter. Lokal gespeicherte Entwürfe und Fotos gehören nicht zu diesem Auftrag.
4. Öffne **Änderungen prüfen und übernehmen**. Du siehst die betroffenen Stellen im Vergleich und kannst den vollständigen neuen Quelltext prüfen. Vorschläge lassen sich auch später über den KI-Verlauf öffnen. Bis du bestätigst, bleibt der bisherige Stand bestehen.
5. Nach der Übernahme bleiben Skript-ID, Website, Pfad, Auslöser und Aktivstatus erhalten. Lade die Zielseite neu und gib die neue Fassung im Popup frei. Falls du das Skript zwischenzeitlich geändert hast, erstelle einen neuen Vorschlag auf Basis der aktuellen Version.

## KI im Userscript

Die eigene Kommentarzeile `// @grant MatMonkey.ai` fordert Zugriff auf das aktive [KI-Profil](ai.md) an. Die Freigabe umfasst Aufrufe des gesamten Skripts und kann Kosten verursachen. Die Erweiterung prüft die aktive Seite, das Dokument, den Pfad und die aktuelle Skriptfassung bei jeder Anfrage. Der Server prüft zusätzlich Konto, Gerätezugang, Website und Version. Der Zugangsschlüssel bleibt beim Server.

Dieses Beispiel fügt einen Button zur Übersetzung ein. Die KI erhält den markierten Text erst beim Klick.

```js
// @grant MatMonkey.ai
const button = document.createElement('button');
const output = document.createElement('p');
button.textContent = 'Auswahl übersetzen';
button.addEventListener('mousedown', event => event.preventDefault());
button.addEventListener('click', async event => {
    const text = window.getSelection().toString().trim();
    if (!event.isTrusted || !text || button.disabled) return;
    button.disabled = true;
    try {
        output.textContent = await MatMonkey.ai({ prompt: 'Übersetze ins Deutsche.\n' + text });
    } catch (error) {
        output.textContent = error.message;
    } finally {
        button.disabled = false;
    }
});
document.body.prepend(button, output);
```

`prompt` ist auf 12.000 Zeichen begrenzt. Ohne Formatangabe erhältst du einen String. Mit `format: 'json'` erhältst du ein Objekt. Prüfe seine Felder vor der Verwendung. Für Bilder übergib im asynchronen Klick-Handler die Dateien einer Bildauswahl.

```js
const result = await MatMonkey.ai({
    prompt: 'Erkenne das Produkt. Liefere ein JSON-Objekt mit titel und beschreibung.',
    images: Array.from(auswahl.files).slice(0, 3),
    format: 'json'
});
```

Wähle bis zu drei JPEG-, PNG- oder WebP-Dateien mit höchstens 16 MiB je Bild. Die Erweiterung erzeugt verkleinerte JPEGs ohne Originaldateinamen und Metadaten. Sichtbare Bildinhalte bleiben erhalten. Für die Analyse braucht das KI-Profil ein bildfähiges Modell. Fehler können im Skript über `try/catch` angezeigt werden.

## Lokaler Skriptspeicher

Mit der Kommentarzeile `// @grant MatMonkey.storage` forderst du lokalen Speicher für ein Skript an. Nach der Freigabe kannst du bis zu 8 MiB JSON pro Skript speichern. Lies den aktuellen Stand vor der ersten Änderung. Wenn ein zweiter Tab inzwischen gespeichert hat, schlägt das Schreiben fehl. Sichere in diesem Fall die eigenen Änderungen, bevor du den neuen Stand lädst.

```js
// @grant MatMonkey.storage
(async () => {
    const data = await MatMonkey.storage.get() ?? { aufrufe: 0 };
    data.aufrufe++;
    await MatMonkey.storage.set(data);
})();
```

Die Erweiterung speichert die Daten getrennt nach Kopplung, Website und Skript-ID. Spätere freigegebene Versionen desselben Skripts können sie wieder öffnen. Mit `await MatMonkey.storage.set(null)` leerst du den Speicher des Skripts. Das Beenden der Automatik erhält die Daten. Beim Trennen, Widerruf oder Ablauf der Kopplung löscht die Erweiterung den lokalen Speicher, sobald sie die Trennung erkennt.

## Template Manager für Kleinanzeigen

1. Wähle im Store **Kleinanzeigen · Template Manager**, prüfe das [JavaScript](../scripts/kleinanzeigen-template-manager.user.js), aktiviere und speichere es. Bei einem bereits aktivierten Skript entfällt dieser Schritt.
2. Öffne [Kleinanzeigen](https://www.kleinanzeigen.de/), wähle im MatMonkey-Popup dein Skript, aktiviere **KI-Zugriff und lokalen Speicher für diese Skriptversion erlauben** und bestätige **Jetzt und beim Laden starten**. Der Button **Template Manager** erscheint neben **Inserieren** bzw. **Anzeige aufgeben** oder bei wenig Platz am Bildschirmrand.
3. Öffne den **Template Manager** und wähle bei Bedarf **Neuer Artikel**. Markiere im Explorer mehrere Fotos und ziehe sie zusammen in die Arbeitsfläche. Alternativ kannst du sie aus der Zwischenablage einfügen oder über **Fotos auswählen** laden. Insgesamt ist Platz für zwölf Fotos. Ergänze bei Bedarf Stichpunkte zum Zustand oder Zubehör.
4. **Entwürfe erstellen** sendet die Fotos des ausgewählten Entwurfs, deine Stichpunkte und deine KI-Anweisungen an die KI. Sie bearbeitet jeweils bis zu drei Fotos zusammen. Platziere verschiedene Ansichten eines Artikels möglichst in derselben Dreiergruppe. Die KI gruppiert die Fotos je Anfrage. Ordne einzelne Fotos über **Verschieben** bei Bedarf einem anderen oder neuen Entwurf zu.
5. Prüfe die offenen Fragen und passe Titel, Beschreibung und Preis an. Preisvorschläge sind Schätzungen ohne Live-Suche. Ergänze bei Bedarf Zusatz- und Schlusstext. Die Entwurfsliste einschließlich der verkleinerten Fotos wird im gekoppelten Browser gespeichert. Warte vor dem Verlassen der Seite auf **Lokal gespeichert**. Eine exportierte JSON-Vorlage enthält Texte und Preis, keine Bilder.
6. Im Anzeigenformular überträgt **Übernehmen** nur die geprüften Felder des gewählten Entwurfs. Zum Ersetzen vorhandener Angaben ist eine Bestätigung nötig. **Rückgängig** setzt unverändert gebliebene Felder zurück. Lade die Inseratfotos auf Kleinanzeigen selbst hoch und veröffentliche die Anzeige nach deiner Prüfung.
7. Öffne ein neues Anzeigenformular und wähle im Manager **Nächster Entwurf**. Der Status **Übertragen** bezeichnet ein ausgefülltes Formular. Die Entwürfe entstehen im Manager, auf Kleinanzeigen werden sie erst durch deine eigenen Schritte gespeichert oder veröffentlicht.

### Eigene KI-Anweisungen und Impressum

Im **Template Manager** findest du unter **Vorgaben** zwei Felder, die du auch für den nächsten Artikel weiterverwenden kannst.

- **KI-Anweisungen** werden bei jeder Bildgruppe mitgesendet. Beispiel für eine Vorgabe wäre „Schreibe sachlich, verwende kurze Sätze und erwähne Abholung. Wenn Zubehör unklar ist, stelle eine Rückfrage.“ Angaben zum konkreten Artikel gehören in seine Stichpunkte.
- **Textanhang** ist für einen fest vorgegebenen Text wie dein Impressum gedacht. Füge den fertigen Text ein und wähle **Anhang aktivieren**. Der Manager hängt ihn beim Übernehmen nach dem Schlusstext an. In einzelnen Entwürfen kannst du **Textanhang hinzufügen** abwählen. Der Inhalt dieses Feldes bleibt bei der KI-Anfrage im Browser und wird erst beim Übernehmen in die Beschreibung auf Kleinanzeigen eingetragen.

## Einmalige Aktionen und eigene Erweiterungen

Öffne MatMonkey auf der gewünschten Website und gehe zu **KI**. Für die KI-Funktionen braucht der Server einen [KI-Zugang](ai.md). Falls die neuen Menüpunkte fehlen, aktualisiere das entpackte ZIP und lade die Browsererweiterung neu.

- **Einmalige Aktion** öffnet einen Dialog für den aktuellen Tab. Gib etwa „Fülle Ort mit Köln und hebe die Überschrift hervor“ ein. Wähle **Aktionen planen**, prüfe die Schritte und entferne bei Bedarf einzelne Häkchen. **Anwenden** führt die Auswahl aus. Es entsteht kein gespeichertes Skript.
- Für wiederverwendbare Dialoge innerhalb von MatMonkey steht im Web **Meine Skripte → Dialog erstellen** zur Verfügung. Prüfe Website, Felder, KI-Auftrag und Aktionen im Editor. Aktiviere und speichere den Entwurf. Öffne ihn auf der Zielseite unter **Skripte**.

**Formularstruktur freigeben** liefert der KI die angezeigten Feldnamen, Typen und Ziele ohne eingegebene Formularwerte. **Auswahl oder Seitentext freigeben** ist unabhängig davon. Prüfe beide Vorschauen auf private Inhalte. **Anweisung anzeigen** sendet die freigegebenen Angaben zur Vorschau an deinen Server. Erst beim Start geht der Auftrag an den KI-Anbieter.

### Button auf der Website

1. Wähle in der Web-App **Meine Skripte → Dialog erstellen**. Oder übernimm die Anweisung einer gespeicherten KI-Aktion für einen Dialog. Die ursprüngliche Aktion bleibt erhalten.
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

## Fragen und Skriptentwürfe

- Unter **KI** kannst du im Popup auch eine Frage stellen oder mit **Userscript entwerfen** einen JavaScript-Entwurf ohne Formularstruktur anlegen.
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
