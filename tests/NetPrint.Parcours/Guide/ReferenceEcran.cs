using System.Text;
using System.Text.Json;
using Microsoft.Playwright;

namespace NetPrint.Parcours.Guide;

// Fiche de référence d'un écran, relevée dans l'écran affiché : boutons de la barre (avec leur bulle), critères ou zones
// (libellé, type, explication ⓘ du glossaire), colonnes de la grille, menu du clic droit, légende. Ce qui n'est pas dans
// l'écran (contrôles et messages des services) est écrit à la main, dans une section séparée passée par l'appelant.
public static class ReferenceEcran
{
    public sealed record Releve(Bouton[] Boutons, Zone[] Zones, Colonne[] Colonnes, string[] Legende);
    public sealed record Bouton(string Libelle, string Bulle);
    public sealed record Zone(string Groupe, string Libelle, string Saisie, string Explication);
    public sealed record Colonne(string Libelle, string Explication);

    // Les bulles ⓘ sont masquées : textContent, pas innerText (qui ne rend que le visible)
    private const string Script = """
        () => {
            const net = t => (t || '').replace(/\s+/g, ' ').trim();
            // Texte et éléments seulement : Blazor sème des commentaires <!--!--> dont le textContent est « ! »
            const libelle = e => net([...e.childNodes].filter(n => n.nodeType === 3 || n.nodeType === 1 && !n.matches('.explication'))
                .map(n => n.textContent).join(' ')).replace(/ⓘ/g, '').trim();
            const explication = e => {
                const b = e && e.querySelector('.bulle-explication');
                if (!b) return '';
                const t = b.querySelector('.bulle-explication-titre');
                return net([...b.children].filter(c => c !== t).map(c => c.textContent).join(' '));
            };
            const saisie = c => [...c.querySelectorAll('input, select, textarea')].map(i => {
                if (i.tagName === 'SELECT') return 'liste : ' + [...i.options].map(o => net(o.text)).filter(o => o).join(' / ');
                const type = { number: 'nombre', date: 'date', checkbox: 'case à cocher' }[i.type] || 'texte';
                const precision = i.title || i.placeholder;
                return precision ? `${type} (${net(precision)})` : type;
            }).join(' ; ') + (c.querySelector('.bouton-liste') ? ' ; … recherche dans la liste (F4)' : '');

            const barre = document.querySelector('.barre-outils');
            const boutons = barre ? [...barre.querySelectorAll(':scope > button, :scope > a, :scope > .menu > button')]
                .map(b => ({ libelle: net(b.textContent), bulle: net(b.title) })).filter(b => b.libelle) : [];

            const zones = [];
            for (const c of document.querySelectorAll('form.panneau-criteres .champ, .grille-saisie .champ')) {
                const groupe = c.closest('.groupe-criteres')?.querySelector('.titre-groupe');
                const tete = c.querySelector(':scope > span');
                if (!tete) continue;
                zones.push({ groupe: groupe ? libelle(groupe) : '', libelle: libelle(tete), saisie: saisie(c), explication: explication(tete) });
            }

            const colonnes = [...document.querySelectorAll('table.grille-principale th .entete-contenu')].map(t => {
                const lib = net(t.textContent).replace(/[⏷▲▼↑↓]/g, '').trim();
                const bulle = net(t.title);
                // Bulle de l'en-tête : définition, puis « Clic : filtrer « … » » (geste commun à toutes les colonnes, retiré)
                const sansGeste = bulle.replace(/(Clic : )?filtrer « [^»]*»\.?$/i, '').trim();
                return { libelle: lib, explication: sansGeste.startsWith(lib) ? net(sansGeste.slice(lib.length)).replace(/^[:—–-]\s*/, '') : sansGeste };
            }).filter(c => c.libelle);

            const legende = [...document.querySelectorAll('.legende .badge')].map(b => net(b.textContent) + (b.title ? ' : ' + net(b.title) : ''));
            return { boutons, zones, colonnes, legende };
        }
        """;

    public static async Task<Releve> ReleverAsync(IPage page)
    {
        var json = await page.EvaluateAsync<JsonElement>(Script);
        return json.Deserialize<Releve>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    // Écrit docs/guide-utilisateur/reference/<nom>.md ; capture : image de l'écran déjà enregistrée (chemin relatif à la fiche)
    public static void Ecrire(string nom, string titre, string role, Releve releve, string[] menuContextuel, string? capture,
        string? ecritALaMain)
    {
        var t = new StringBuilder()
            .AppendLine(Depot.EnteteGenere("de référence"))
            .AppendLine($"# {titre}").AppendLine()
            .AppendLine(role).AppendLine();
        if (capture is not null) t.AppendLine($"![{titre}]({capture})").AppendLine();

        if (releve.Boutons.Length > 0)
        {
            t.AppendLine("## Barre d'outils").AppendLine().AppendLine("| Bouton | Ce qu'il fait |").AppendLine("| --- | --- |");
            foreach (var b in releve.Boutons) t.AppendLine($"| **{Cellule(b.Libelle)}** | {Cellule(b.Bulle)} |");
            t.AppendLine();
        }
        if (releve.Zones.Length > 0)
        {
            t.AppendLine("## Critères et zones").AppendLine();
            foreach (var groupe in releve.Zones.GroupBy(z => z.Groupe))
            {
                if (groupe.Key != "") t.AppendLine($"### {groupe.Key}").AppendLine();
                t.AppendLine("| Zone | Saisie | Explication |").AppendLine("| --- | --- | --- |");
                foreach (var z in groupe) t.AppendLine($"| **{Cellule(z.Libelle)}** | {Cellule(z.Saisie)} | {Cellule(z.Explication)} |");
                t.AppendLine();
            }
        }
        if (releve.Colonnes.Length > 0)
        {
            t.AppendLine("## Colonnes de la liste").AppendLine().AppendLine("| Colonne | Explication |").AppendLine("| --- | --- |");
            foreach (var c in releve.Colonnes) t.AppendLine($"| **{Cellule(c.Libelle)}** | {Cellule(c.Explication)} |");
            t.AppendLine();
        }
        if (menuContextuel.Length > 0)
        {
            t.AppendLine("## Clic droit sur une ligne").AppendLine();
            foreach (var m in menuContextuel) t.AppendLine($"- {m}");
            t.AppendLine();
        }
        if (releve.Legende.Length > 0)
        {
            t.AppendLine("## Légende des couleurs").AppendLine();
            foreach (var l in releve.Legende) t.AppendLine($"- {l}");
            t.AppendLine();
        }
        if (ecritALaMain is not null) t.AppendLine(ecritALaMain.Trim()).AppendLine();
        Depot.Ecrire(Path.Combine(Depot.Guide, "reference", nom + ".md"), t.ToString());
    }

    private static string Cellule(string texte) => texte.Replace("|", "\\|").Replace("\n", " ");
}
