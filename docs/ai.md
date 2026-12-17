# KI in MatMonkey

Die Skriptverwaltung funktioniert ohne KI. Ein Administrator richtet unter **KI-Profile** eine Verbindung für die ganze Instanz ein. Alle Mitglieder verwenden dasselbe aktive Profil und belasten dessen Kontingent. Jedes Mitglied sieht nur die eigenen Aufträge.

## Erste Verbindung

1. **Profil anlegen** öffnen, einen Namen vergeben und den Anbieter auswählen. Mistral, OpenAI, DeepSeek und OpenRouter füllen die API-Adresse vor. Für einen eigenen OpenAI-kompatiblen Dienst die Basisadresse inklusive API-Pfad angeben. Im Docker-Container bezeichnet `localhost` den Container selbst.
2. Den Schlüssel eintragen und **Modelle laden** wählen. Ein eigener Server darf ohne Schlüssel arbeiten. MatMonkey ruft `GET /models` auf und markiert Modelle nur anhand expliziter Angaben oder ausgewiesener Nullpreise des Anbieters als kostenlos. Der Modellname lässt sich auch direkt eintragen.
3. **Speichern** wählen. Das erste Profil wird automatisch aktiv. In einem weiteren Profil bewirkt **Für alle Nutzer aktivieren** den Wechsel ab dem nächsten Auftrag. Beim Löschen des aktiven Profils übernimmt das älteste verbleibende Profil.
4. In der Browser-Erweiterung den Auftrag eingeben und bei Bedarf **Vollständige Anweisung anzeigen** wählen. Die Vorschau ruft keinen Anbieter auf. Unter **KI-Profile → Grundanweisung** gibt es zusätzlich eine Vorschau für Beispielaufträge.

Ohne eigenes Profil kann Mattiverse über die Funktion `ai.openai` einen MatAi-Zugang bereitstellen. MatBindings liest dafür `MATAI_URL` inklusive `/v1`, `MATAI_KEY` und optional `MATAI_MODEL` mit dem Standardwert `default`. Beim Ausfall eines eigenen Profils bleibt der Auftrag bei diesem Anbieter. So wechselt der Empfänger der Daten nie wegen eines Fehlers.

## ChatGPT

**ChatGPT** wählen, das Profil speichern und **Gerätecode anfordern** drücken. Nur einen selbst angeforderten Code direkt bei [OpenAI](https://auth.openai.com/codex/device) bestätigen. Die Profilseite während der Anmeldung geöffnet lassen. Sie fragt regelmäßig den Status ab. **Trennen** entfernt die lokal gespeicherte Anmeldung.

Der separate Client orientiert sich am [Geräteverfahren von Codex](https://github.com/openai/codex/blob/main/codex-rs/login/src/device_code_auth.rs) und am [Schwesterprojekt MatAi](https://github.com/Real-TTX/MatAi). Er verwendet den Codex-Client und dessen Responses-Endpunkt. Diese Kombination ist von Konto, Freigaben und dem aktuellen Protokoll abhängig. Bei Inkompatibilität ein Profil mit API-Schlüssel verwenden. Tests simulieren Code, Bestätigung und Tokenwechsel lokal. Ein Live-Konto ist für den Build nicht erforderlich.

Jedes Profil hat einen getrennten Zugang. MatMonkey erneuert das Zugriffstoken vor dem nächsten Aufruf, sobald es weniger als zwei Minuten gültig ist. Parallele Aufträge warten auf denselben Tokenwechsel. Genau einen Webprozess pro Tresor betreiben. Ein rotierendes Token darf nicht in eine zweite Installation kopiert werden. MatMonkey liest keine Anmeldedateien anderer Anwendungen.

## Daten und Grenzen

* Der Browser übermittelt den eingegebenen Auftrag. Seiteninhalt oder Auswahl kommen nur mit ausdrücklicher Freigabe hinzu. Bei einer gespeicherten Aktion muss auch deren Einstellung die Weitergabe erlauben. Keine personenbezogenen Daten oder Zugangsdaten in Anweisungen schreiben. Der Betreiber sollte vorab die Datenverarbeitung und mögliche Übermittlung ins Ausland prüfen, den Empfänger transparent benennen und für Besucher einen geeigneten EU-Dienst oder einen eigenen Server wählen.
* Die Anweisung enthält nacheinander die optionalen Betreibervorgaben, die Ergänzung für die Aktion, die bearbeitbare Grundanweisung oder deren Standard, feste Formatregeln und den aktuellen Auftrag mit freigegebenem Kontext.
* Textantworten werden als Text dargestellt. Skriptvorschläge erlauben nur `hide` und `highlight` mit einfachen CSS-Selektoren aus Elementnamen, Klassen, IDs, Leerzeichen und `>`. Der Server erzeugt daraus einen inaktiven Entwurf. Das Modell liefert keinen ausführbaren JavaScript-Code. Vor der Aktivierung den Entwurf prüfen.
* **Verlauf** zeigt Status, Schritte, Tokenverbrauch und das verschlüsselt gespeicherte Ergebnis. Rohdaten der Seite und der Auftrag werden nicht gesondert protokolliert. Das Ergebnis kann Teile davon enthalten. Über **Rückgängig** lässt sich der neueste unveränderte Entwurf entfernen. Veränderte und aktivierte Skripte bleiben erhalten.
* Pro Auftrag gelten 280 Sekunden. Der Server reserviert die geschätzte Eingabelänge und 16.000 Ausgabetokens vor jeder Modellrunde. Nach der Antwort zählt die gemeldete Nutzung, ersatzweise die Zeichenzahl geteilt durch vier. Die Budgets gelten pro Konto und UTC-Kalendertag bzw. -monat. Sie sind keine Abrechnungsgarantie, etwa bei Netzabbrüchen oder abweichenden Grenzen des Anbieters.

## Betrieb

Die folgenden optionalen Schlüssel stehen in der ASP.NET-Core-Konfiguration. Der Compose-Stack braucht sie nicht.

| Schlüssel | Standard oder Funktion |
| --- | --- |
| `Ai:DailyTokens` | 100.000 je Konto |
| `Ai:MonthlyTokens` | 1.000.000 je Konto |
| `Ai:OperatorInstruction` | Gemeinsame Betreibervorgabe |
| `Ai:Actions:text`, `Ai:Actions:script` | Vorgabe je Aktion |
| `Ai:ApiKey`, `Ai:BaseUrl`, `Ai:Model` | Einmalige Übernahme einer alten Einzelkonfiguration bei der ersten Profilabfrage. Den alten Schlüssel danach aus der Konfiguration entfernen. |

**Den Tresor und den Schlüsselring von Backups ausschließen.** Im Docker-Stack liegen sie unter `/data/vault` und `/data/keys`. Beide Verzeichnisse beim Aktualisieren unverändert beibehalten, den Zugriff auf den Serverprozess beschränken und bei einer Datenbankwiederherstellung nicht zurücksetzen. Nur die Datenbank sichern. Die Zugangsdaten werden per ASP.NET Core Data Protection verschlüsselt und atomar im Tresor ersetzt. PostgreSQL enthält den zufälligen Verweis und die Profilmetadaten. Bei Verlust des Schlüsselrings oder des Tresors die Profile neu verbinden. Alte verschlüsselte Ergebnisse lassen sich ohne den ursprünglichen Schlüsselring nicht lesen.
