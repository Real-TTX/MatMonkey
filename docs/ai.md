# KI in MatMonkey

Die Skriptverwaltung funktioniert ohne KI. Ein Administrator richtet unter **KI-Profile** eine Verbindung für die ganze Instanz ein. Alle Mitglieder verwenden dasselbe aktive Profil und belasten dessen Kontingent. Jedes Mitglied sieht nur die eigenen Aufträge.

## Erste Verbindung

1. **Profil anlegen** öffnen, einen Namen vergeben und den Anbieter auswählen. Mistral, OpenAI, DeepSeek und OpenRouter füllen die API-Adresse vor. Für einen eigenen OpenAI-kompatiblen Dienst die Basisadresse inklusive API-Pfad angeben. Im Docker-Container bezeichnet `localhost` den Container selbst.
2. Den Schlüssel eintragen und **Modelle laden** wählen. Ein eigener Server darf ohne Schlüssel arbeiten. MatMonkey ruft `GET /models` auf und markiert Modelle nur anhand expliziter Angaben oder ausgewiesener Nullpreise des Anbieters als kostenlos. Der Modellname lässt sich auch direkt eintragen.
3. **Speichern** wählen. Das erste Profil wird automatisch aktiv. In einem weiteren Profil bewirkt **Für alle Nutzer aktivieren** den Wechsel ab dem nächsten Auftrag. Beim Löschen des aktiven Profils übernimmt das älteste verbleibende Profil.
4. In der Browser-Erweiterung den Auftrag eingeben und bei Bedarf **Vollständige Anweisung anzeigen** wählen. Die Vorschau ruft keinen Anbieter auf. Unter **KI-Profile → Grundanweisung** gibt es zusätzlich eine Vorschau für Beispielaufträge.

Wenn Mattiverse den MatAi-Zugang über `ai.openai` bereitstellt, zeigt **Verbindungen → Mattiverse** die Zieladresse. Unter **KI-Profile** siehst du, ob **MatAi über Mattiverse** aktiv ist. Mit **MatAi verwenden** wechselst du von einem eigenen Profil zur Plattform. Gespeicherte Profile bleiben erhalten. Die Auswahl gilt für alle Nutzer ab dem nächsten Auftrag. Bei einem Fehler wechselt der Empfänger der Daten nicht automatisch.

## ChatGPT

**ChatGPT** wählen, das Profil speichern und **Gerätecode anfordern** drücken. Nur einen selbst angeforderten Code direkt bei [OpenAI](https://auth.openai.com/codex/device) bestätigen. Die Profilseite während der Anmeldung geöffnet lassen. Sie fragt regelmäßig den Status ab. **Trennen** entfernt die lokal gespeicherte Anmeldung.

Der separate Client orientiert sich am [Geräteverfahren von Codex](https://github.com/openai/codex/blob/main/codex-rs/login/src/device_code_auth.rs) und am [Schwesterprojekt MatAi](https://github.com/Real-TTX/MatAi). Er verwendet den Codex-Client und dessen Responses-Endpunkt. Diese Kombination ist von Konto, Freigaben und dem aktuellen Protokoll abhängig. Bei Inkompatibilität ein Profil mit API-Schlüssel verwenden. Tests simulieren Code, Bestätigung und Tokenwechsel lokal. Ein Live-Konto ist für den Build nicht erforderlich.

Jedes Profil hat einen getrennten Zugang. MatMonkey erneuert das Zugriffstoken vor dem nächsten Aufruf, sobald es weniger als zwei Minuten gültig ist. Parallele Aufträge warten auf denselben Tokenwechsel. Genau einen Webprozess pro Tresor betreiben. Ein rotierendes Token darf nicht in eine zweite Installation kopiert werden. MatMonkey liest keine Anmeldedateien anderer Anwendungen.

## Eigene Erweiterungen

Mit **Meine Skripte → Mit KI erstellen** im Web oder **KI → Userscript erstellen** im Popup erzeugst du einen inaktiven JavaScript-Entwurf. Beschreibe die gewünschte Funktion, ihre Position auf der Seite und die Auslöser. Deine KI erhält Website (ohne Pfad), Auslöser, Auftrag und optional die freigegebenen Felder und Texte. Prüfe den Code und aktiviere das Skript. Über [MatMonkey.ai](extension.md#ki-im-userscript) kann das freigegebene Skript später selbst Text und Bilder an das aktive KI-Profil senden. Für einen einzelnen Auftrag wähle **Einmalige Aktion**.

### Änderungen an vorhandenem JavaScript

Mit **Mit KI bearbeiten** auf der Zielseite oder im Webeditor gibst du den vollständigen gespeicherten Quelltext für einen Änderungsauftrag frei. Die KI schlägt einzelne Ersetzungen vor. MatMonkey prüft, ob jede Originalstelle eindeutig ist und ob sich die Änderungen überschneiden. Der [Vergleich](extension.md#bestehendes-skript-mit-ki-bearbeiten) bleibt bis zu deiner Entscheidung ein separater Vorschlag. Die Übernahme prüft die ursprüngliche Skriptversion erneut.

### Gespeicherte Dialoge

Unter **Meine Skripte → Dialog erstellen** legst du einen Dialog mit festen Schritten in der Erweiterung an. Die [Anleitung für Website-Buttons](extension.md#button-auf-der-website) zeigt die Bedienung.

Du kannst eine Vorlage auch selbst anlegen. Wähle im Editor **Erweiterung mit Dialog** und lege die Felder unter **Dein Dialog** an. Unter **Aktionen auf der Website** verknüpfst du ein Feld mit dem gewünschten Ziel. **Anweisung für die KI** bestimmt, welche Vorschläge die Erweiterung später erzeugen soll. Für wiederkehrende Texte gibt es **Optionaler Schlusstext**.

Mit **Vorlage kopieren** öffnest du eine inaktive Kopie der zuletzt gespeicherten Fassung in einem neuen Tab. So kannst du etwa getrennte Vorgaben für Elektronik und Kleidung hinterlegen. MatMonkey speichert die Vorlage als JSON. So sieht ein einfaches Beschreibungsfeld mit KI-Auftrag und Schlusstext aus.

```json
{
  "name": "Artikelbeschreibung",
  "instruction": "Formuliere aus Fotos und Hinweisen eine kurze, sachliche Beschreibung. Lass Unbekanntes weg.",
  "fields": [
    { "key": "description", "label": "Beschreibung", "type": "textarea" }
  ],
  "suffixField": "description",
  "suffix": "Abholung nach Absprache.",
  "steps": [
    { "effect": "fill", "target": "Beschreibung", "field": "description" }
  ]
}
```

* Bis zu 16 Dialogfelder vom Typ `text`, `textarea` oder `number` und bis zu 24 Schritte sind möglich. `fill` übernimmt einen Feldwert über `field` oder festen Klartext über `value`. Weitere Aktionen sind `hide`, `highlight`, `scroll` und `focus`. Verwende eindeutige Feldbezeichnungen oder einfache CSS-Ziele wie `#title` und `main > h1`. Der Dialog zeigt die Zuordnung vor dem Übertragen.
* **Mit KI ausfüllen** nutzt den Auftrag der gespeicherten Vorlage und die ausdrücklich freigegebenen Eingaben. Auch die Vorschau übermittelt ausgewählte Bilder an den MatMonkey-Server. Der Browser kodiert sie lokal als verkleinerte JPEGs ohne Originaldateinamen. Sichtbare Bildinhalte bleiben erhalten. Die Bilder dienen der Erkennung. Die Erweiterung lädt sie nicht in das Formular der Zielseite hoch.
* Für die Planung kannst du Feldstruktur und Seitentext einzeln freigeben. Die Zuordnung zu den Zielfeldern und das Anwenden erfolgen im Browser. Preisvorschläge sind Schätzungen ohne Abgleich mit aktuellen Angeboten.

## Daten und Grenzen

* Der Browser übermittelt den eingegebenen Auftrag. Seiteninhalt oder Auswahl kommen nur mit ausdrücklicher Freigabe hinzu. Bei einer gespeicherten Aktion muss auch deren Einstellung die Weitergabe erlauben. Keine personenbezogenen Daten oder Zugangsdaten in Anweisungen schreiben. Der Betreiber sollte vorab die Datenverarbeitung und mögliche Übermittlung ins Ausland prüfen, den Empfänger transparent benennen und für Besucher einen geeigneten EU-Dienst oder einen eigenen Server wählen.
* Die Anweisung enthält nacheinander die optionalen Betreibervorgaben, die Ergänzung für die Aktion, die bearbeitbare Grundanweisung oder deren Standard, feste Formatregeln und den aktuellen Auftrag mit freigegebenem Kontext.
* Userscripts sind ausführbares JavaScript. Prüfe vor dem Start besonders, welche Daten sie lesen und versenden. Die KI-Freigabe gilt für die gesamte geprüfte Skriptversion. Ein Skript kann mehrere kostenpflichtige Aufrufe auslösen.
* **Verlauf** zeigt Status, Schritte und Tokenverbrauch. Bei KI-Aufrufen aus einem Userscript bleibt das Ergebnis im Verlauf leer. Bei anderen Aufträgen kann das verschlüsselt gespeicherte Ergebnis Teile der Eingaben enthalten. Über **Rückgängig** lässt sich der neueste unveränderte Entwurf entfernen. Veränderte und aktivierte Skripte bleiben erhalten.
* Pro Auftrag gelten 280 Sekunden. Der Server reserviert die geschätzte Eingabelänge und 16.000 Ausgabetokens vor jeder Modellrunde. Nach der Antwort zählt die gemeldete Nutzung, ersatzweise die Zeichenzahl geteilt durch vier. Die Budgets gelten pro Konto und UTC-Kalendertag bzw. -monat. Sie sind keine Abrechnungsgarantie, etwa bei Netzabbrüchen oder abweichenden Grenzen des Anbieters.

## Betrieb

Die folgenden optionalen Schlüssel stehen in der ASP.NET-Core-Konfiguration. Der Compose-Stack braucht sie nicht.

| Schlüssel | Standard oder Funktion |
| --- | --- |
| `Ai:DailyTokens` | 100.000 je Konto |
| `Ai:MonthlyTokens` | 1.000.000 je Konto |
| `Ai:OperatorInstruction` | Gemeinsame Betreibervorgabe |
| `Ai:Actions:text`, `Ai:Actions:script`, `Ai:Actions:create`, `Ai:Actions:once`, `Ai:Actions:assist` | Vorgabe für Text, Skriptentwurf, Erweiterungsentwurf, einmalige Aktion oder KI-Vorschläge |
| `Ai:Actions:userscript`, `Ai:Actions:userscript-edit`, `Ai:Actions:userscript-ai` | Vorgaben für neue Skripte, Änderungen und KI-Aufrufe aus freigegebenen Skripten |
| `Ai:ApiKey`, `Ai:BaseUrl`, `Ai:Model` | Einmalige Übernahme einer alten Einzelkonfiguration bei der ersten Profilabfrage. Den alten Schlüssel danach aus der Konfiguration entfernen. |

**Den Tresor und den Schlüsselring von Backups ausschließen.** Im Docker-Stack liegen sie unter `/data/vault` und `/data/keys`. Beide Verzeichnisse beim Aktualisieren unverändert beibehalten, den Zugriff auf den Serverprozess beschränken und bei einer Datenbankwiederherstellung nicht zurücksetzen. Nur die Datenbank sichern. Die Zugangsdaten werden per ASP.NET Core Data Protection verschlüsselt und atomar im Tresor ersetzt. PostgreSQL enthält den zufälligen Verweis und die Profilmetadaten. Bei Verlust des Schlüsselrings oder des Tresors die Profile neu verbinden. Alte verschlüsselte Ergebnisse lassen sich ohne den ursprünglichen Schlüsselring nicht lesen.
