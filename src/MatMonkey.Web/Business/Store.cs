using System.Security.Claims;

namespace MatMonkey.Web.Business;

public sealed record Template(string Key, string Name, string Icon, string Category, string Description, string Code,
    string Origin = "", string Trigger = "manual");

public static class Store
{
    private static string TemplateManager()
    {
        using var source = typeof(Store).Assembly.GetManifestResourceStream("kleinanzeigen-template-manager.user.js")
            ?? throw new InvalidOperationException("Die Vorlage für Kleinanzeigen fehlt.");
        using var reader = new StreamReader(source);
        return reader.ReadToEnd();
    }

    private static readonly Template[] Templates =
    [
        new("kleinanzeigen-template-manager", "Kleinanzeigen · Template Manager", "code", "JavaScript",
            "Speichere Vorlagen direkt auf Kleinanzeigen im Browser. Lass die KI bis zu 12 Fotos in Dreiergruppen auswerten und übertrage Titel, Preis und Beschreibung mit deinem Schlusstext.",
            TemplateManager(), "https://www.kleinanzeigen.de", "load"),
        new("kleinanzeigen", "Kleinanzeigen · Anzeigenmanager", "sparkles", "Erweiterungen",
            "Erstelle aus Fotos oder Stichpunkten einen Inseratsentwurf mit Titel, Beschreibung, Preisvorschlag und optionalem Schlusstext.", """
            {
              "name": "Kleinanzeigen · Anzeigenmanager",
              "instruction": "Identifiziere den Artikel anhand der Fotos und Notizen. Erstelle auf Deutsch einen präzisen Titel mit höchstens 65 Zeichen, eine sachliche Beschreibung und einen realistischen geschätzten Gebrauchtpreis in vollen Euro. Übernimm bekannte Angaben. Erfinde keine Details zu Zustand, Modell, Funktion oder Zubehör. Bei unklarer Identität stelle eine Rückfrage im Hinweis. Erkläre dort auch kurz die Preisunsicherheit. Lasse den Preis bei fehlender Grundlage frei. Kein Schlusstext in der Beschreibung.",
              "fields": [
                {"key":"product","label":"Produkt und Modell","type":"text"},
                {"key":"condition","label":"Zustand und Zubehör","type":"textarea"},
                {"key":"title","label":"Titel","type":"text"},
                {"key":"description","label":"Beschreibung","type":"textarea"},
                {"key":"price","label":"Preisvorschlag in Euro","type":"number"}
              ],
              "steps": [
                {"effect":"fill","target":"Titel","field":"title"},
                {"effect":"fill","target":"Beschreibung","field":"description"},
                {"effect":"fill","target":"Preis","field":"price"}
              ],
              "suffixField": "description",
              "suffix": "Privatverkauf. Keine Garantie oder Rücknahme."
            }
            """, "https://www.kleinanzeigen.de"),
        new("reading", "Lesespalte", "book", "Lesen", "Begrenzt die Breite von Artikeln und vergrößert den Zeilenabstand.", """
            for (const article of document.querySelectorAll('article, main')) {
              article.style.maxWidth = '72ch';
              article.style.marginInline = 'auto';
              article.style.lineHeight = '1.75';
            }
            """),
        new("focus", "Fokusmodus", "eye", "Lesen", "Blendet Navigation, Seitenleisten und Fußzeilen bis zum Neuladen aus.", """
            for (const panel of document.querySelectorAll('nav, aside, footer')) {
              panel.hidden = true;
            }
            """),
        new("links", "Externe Links", "external", "Navigation", "Markiert Verweise zu anderen Websites mit einem Pfeil.", """
            for (const link of document.querySelectorAll('a[href]')) {
              if (['http:', 'https:'].includes(link.protocol) && link.origin !== location.origin && !link.dataset.mmExternal) {
                link.append(' ↗');
                link.dataset.mmExternal = 'true';
              }
            }
            """),
        new("top", "Nach oben", "arrow-up", "Navigation", "Fügt rechts unten eine Schaltfläche für den Seitenanfang ein.", """
            if (!document.getElementById('matmonkey-top')) {
              const button = document.createElement('button');
              button.id = 'matmonkey-top';
              button.textContent = '↑ Nach oben';
              button.style.cssText = 'position:fixed;bottom:24px;right:24px;z-index:9999;padding:12px';
              button.addEventListener('click', () => window.scrollTo(0, 0));
              document.body.append(button);
            }
            """),
        new("headings", "Überschriften", "list", "Entwicklung", "Macht die Gliederung einer Seite mit nummerierten Überschriften sichtbar.", """
            for (const heading of document.querySelectorAll('h1,h2,h3,h4,h5,h6')) {
              if (heading.dataset.mmHeading) continue;
              heading.dataset.mmHeading = 'true';
              heading.prepend('[' + heading.tagName + '] ');
            }
            """),
        new("images", "Fehlende Alt-Texte", "image", "Entwicklung", "Umrandet Bilder ohne alt-Attribut und lässt dekorative Bilder in Ruhe.", """
            for (const image of document.querySelectorAll('img:not([alt])')) {
              image.style.outline = '3px dashed #bd4619';
            }
            """),
        new("summary", "Kurzfassung", "sparkles", "KI", "Fasst eine freigegebene Textauswahl in drei Stichpunkten zusammen.",
            "Fasse die übergebene Textauswahl in drei kurzen Stichpunkten auf Deutsch zusammen."),
        new("translate", "Übersetzung", "globe", "KI", "Übersetzt eine freigegebene Auswahl ins Deutsche.",
            "Übersetze die Auswahl ins Deutsche. Gib nur die Übersetzung zurück.")
    ];

    public static IEnumerable<Template> List(ClaimsPrincipal user, string? q, string? filter, string? sort)
    {
        Library.Owner(user);
        var items = Templates.Where(t =>
            (string.IsNullOrEmpty(filter) || filter == t.Category) &&
            (string.IsNullOrWhiteSpace(q) || (t.Name + " " + t.Description).Contains(q.Trim(), StringComparison.OrdinalIgnoreCase)));
        return sort == "name" ? items.OrderBy(t => t.Name) : items;
    }

    public static Script? Copy(ClaimsPrincipal user, string key)
    {
        Library.Owner(user);
        var template = Templates.SingleOrDefault(t => t.Key == key);
        return template == null ? null : new Script
        {
            Name = template.Name, Code = template.Code, Origin = template.Origin, Trigger = template.Trigger,
            Kind = template.Category switch { "KI" => "ai", "Erweiterungen" => "tool", _ => "js" }
        };
    }
}
