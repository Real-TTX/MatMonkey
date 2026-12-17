# Konten und Mattiverse

## Erster Start

1. Starte den Stack und öffne [MatMonkey](http://localhost:8097).
2. Wähle einen Benutzernamen und ein Passwort mit 12 bis 256 Zeichen. Klicke auf **Administratorkonto anlegen**. MatMonkey meldet dich direkt an.
3. Verbinde bei Bedarf deinen Browser. Der Einmalcode unter **Browser** dient ausschließlich der Kopplung der Erweiterung.

Das erste erfolgreich angelegte Konto erhält Administratorrechte. Solange die Datenbank noch keine Nutzer enthält, kann jeder mit Zugriff auf das Formular dieses Konto anlegen. Schließe die Einrichtung deshalb möglichst vor der öffentlichen Freigabe ab. Auch bei gleichzeitigen Anfragen lässt die Datenbank genau ein lokales Passwortkonto zu. Danach bleibt die Ersteinrichtung geschlossen. Weitere Konten entstehen bei der ersten Anmeldung über MatIdentity. Skripte und Geräte gehören immer nur dem angemeldeten Konto.

## Mattiverse anbinden

MatMonkey arbeitet eigenständig. Die mitgelieferten Compose-Dateien benötigen keine Umgebungsvariablen. Mattiverse kann die optionalen Verbindungen beim Deployment bereitstellen. Die Werte lassen sich auch über die ASP.NET-Core-Konfiguration des Servers setzen. Übernimm Änderungen mit einem Neustart. Schütze alle Geheimnisse und halte sie aus dem Repository heraus.

Unter **Verwaltung → Verbindungen** sehen Administratoren die aktiven Verbindungen sowie den Eintrag für den Mattiverse-Startbildschirm. Die Registerkarte **MatSMTP** erlaubt einen Testversand an eine einzelne Adresse, sobald ein Mailserver hinterlegt ist.

| Dienst | Einstellungen |
| --- | --- |
| MatIdentity (`identity.oidc`) | `MATIDENTITY_AUTHORITY` als öffentliche Ausstelleradresse, `MATIDENTITY_CLIENT_ID` (Standard `matmonkey`), `MATIDENTITY_CLIENT_SECRET`. Optional `MATIDENTITY_INTERNAL_URL` für serverseitige Anfragen. |
| MatSMTP (`mail.smtp`) | `MATSMTP_HOST`, `MATSMTP_PORT` (Standard 2025), `MATSMTP_FROM` sowie bei Bedarf `MATSMTP_USERNAME` und `MATSMTP_PASSWORD`. `MATSMTP_TLS` unterstützt `starttls`, `tls` und `none`. Verwende den Standard `none` ausschließlich in einem geschützten Netz. |
| MatAi (`ai.openai`) | `MATAI_URL`, `MATAI_KEY` und optional `MATAI_MODEL` für das [KI-Relay](ai.md). |
| Mattiverse | `MAT_API_KEY` für den Plattformzugriff. `MAT_PUBLIC_URL`, `MAT_INTERNAL_URL` und `MAT_FRAME_ANCESTORS` für Adressen und die Einbettung in den Startbildschirm. |

Nutze bei Zugriff über das Netzwerk HTTPS. Terminiert ein Reverse Proxy TLS, muss er den ursprünglichen Host beibehalten, `X-Forwarded-Proto` setzen und die Clientadresse als letzten Wert in `X-Forwarded-For` eintragen. Trage die IP-Adresse des direkt vorgeschalteten Proxys unter `TrustedProxies` ein, mehrere Adressen durch Kommas getrennt. Standardmäßig vertraut MatMonkey nur Loopback. Einzelheiten stehen in der [ASP.NET-Core-Dokumentation zu Proxys](https://learn.microsoft.com/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0).

### MatAi in MatDock

Für einen eigenständigen Stack kann der Betreiber die vom Mattiverse-Broker ausgegebenen Werte verschlüsselt importieren. Übergib das aufgelöste JSON-Objekt mit `MATAI_URL`, `MATAI_KEY` und optional `MATAI_MODEL` über eine geschützte Pipe an `docker compose run --rm -T --no-deps web bind-matai`. Der Befehl erwartet den für MatMonkey ausgestellten Dienstschlüssel. Der Plattformschlüssel von MatAi bleibt beim Broker. Vermeide Klartextdateien, Protokolle und Shell-Argumente mit Schlüsseln.

Der Befehl schreibt in den Tresor im Datenvolume. Starte den Webdienst danach neu. Hat der Betreiber Werte über die Serverkonfiguration gesetzt, haben diese als Gruppe Vorrang. Die Verbindungsübersicht zeigt die Adresse und die Quelle „Durch Variablen“. Unter **KI-Profile** kannst du **MatAi verwenden** wählen. Wenn der Broker den Schlüssel erneuert, muss der eigenständige Stack die neuen Werte wieder importieren.

## Anmeldung und Abmeldung

Registriere MatMonkey in MatIdentity als OpenID-Connect-Client mit Authorization Code und PKCE. Lege die Rollen `admin` und `member` an. Folgende Pfade beziehen sich auf die Adresse deiner Installation.

| Adresse | Pfad |
| --- | --- |
| Öffentliche Rückkehr nach der Anmeldung | `/signin-oidc` |
| Öffentliche Rückkehr nach der Abmeldung | `/signout-callback-oidc` |
| Interne Benachrichtigung über eine Abmeldung | `/signout-backchannel` |

Mit konfigurierter Authority führt die normale Anmeldung direkt zu MatIdentity. Über `/Account/Login?local=1` bleibt der lokale Administrator erreichbar. Stimmt der lokale Name mit dem Benutzernamen oder der E-Mail-Adresse eines neuen MatIdentity-Kontos überein, musst du die Verknüpfung innerhalb von zehn Minuten mit dem lokalen Passwort bestätigen. Die dauerhafte Zuordnung nutzt Aussteller und Betreffkennung (`sub`). Ohne Rollenvorgabe erhalten neue Konten Mitgliedsrechte.

Die Websitzung endet nach spätestens zwölf Stunden. MatMonkey [prüft das Cookie bei jeder Anfrage](https://learn.microsoft.com/aspnet/core/security/authentication/cookie?view=aspnetcore-10.0) gegen die Sitzung in PostgreSQL. Die Abmeldung im Kontomenü beendet die aktuelle Sitzung. Nach Anmeldung über MatIdentity erfolgt auch dort die Abmeldung. Eine signierte Abmeldung mit `sid` beendet die zugehörigen Websitzungen. Eine kontoweite Abmeldung über `sub` ohne `sid` beendet alle Websitzungen dieses Kontos und hebt dessen Browserkopplungen auf.

## Endpunkte und Tests

- `GET /api` beschreibt die Anwendung nach MatPlatform-Vertrag 2. `GET /api/health` liefert die Datenbankprüfung. `GET /health` dient als kurzer Erreichbarkeitstest.
- `GET /api/state` und `GET /api/connections` erfordern den Header `X-Api-Key` mit dem Plattformschlüssel oder ein für diesen Client ausgestelltes MatIdentity-Zugriffstoken.
- `dotnet test --filter FullyQualifiedName~Platform` prüft den Vertrag, die Berechtigungen und den Mailversand gegen einen lokalen Testserver. Mit `MATMONKEY_TEST_DATABASE` als Npgsql-Verbindungszeichenfolge einer Testdatenbank prüft die Suite zusätzlich parallele Einrichtung, Kontozuordnung, Rollen und Sitzungswiderruf in einem temporären PostgreSQL-Schema.

Das Projekt enthält eine unveränderte Kopie von MatPlatform 2.4.0 aus [MatDesign](https://github.com/Real-TTX/MatDesign). Für eine Aktualisierung im gemeinsamen Elternverzeichnis dient `node MatDesign/tools/matplatform-copy.js MatMonkey/src/MatMonkey.Web`.
