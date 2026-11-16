using System.Globalization;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Règles des marqueurs Direct Planning (DIR100, DIR200) et de l'agenda (EVE100) écrits à l'enregistrement d'un en-tête de
// dossier ; le SQL est dans Donnees/MarqueursAgendaDb2.
// =====================================================================
internal static class ReglesMarqueursAgenda
{
    // Ligne de BAG (AB009) d'un article de l'OF
    internal sealed record LigneBag(string Article, string Indice, int DocumentsPrevus, int DocumentsRecus, int EnvoiPrevu, int EnvoiReel,
        int Retour, string Action);

    // Statut du marqueur BAT d'un OF (DIR200) : 1 sans BAG ni BAT demandé, 2 en attente (BAT demandé, documents attendus ou reçus,
    // envoi prévu), 3 BAG envoyé ou à modifier, 4 tous les articles OK ; Date1 = dernier envoi (prévu ou réel), Date2 = dernier
    // retour ; null : pas de marqueur. Ordre des tests de DIR200 (« documents reçus » l'emporte sur le reste).
    // ÉCART : « tous OK » demande au moins une ligne OK pour chaque article et aucune ligne à modifier (DIR200 comparait le nombre
    // de lignes OK au nombre d'articles, si bien que deux lignes OK d'un même article et un autre article « à modifier » donnaient 4)
    internal static (string Statut, int Date1, int Date2)? StatutBatOf(IReadOnlyList<LigneBag> lignes, bool batDemande)
    {
        int doc = 0, attDoc = 0, prev = 0, reel = 0, mod = 0, date1 = 0, date2 = 0;
        var articlesOk = new HashSet<(string, string)>();
        foreach (var l in lignes)
        {
            if (l.DocumentsPrevus > 0 && l.EnvoiReel == 0 && l.Retour == 0 && l.DocumentsRecus == 0) { attDoc++; continue; }
            if (l.DocumentsRecus > 0 && l.EnvoiReel == 0 && l.Retour == 0) { doc++; continue; }
            if (l.EnvoiPrevu > 0 && l.EnvoiReel == 0 && l.Retour == 0) { prev++; date1 = Math.Max(date1, l.EnvoiPrevu); continue; }
            if (l.EnvoiReel != 0 && l.Retour == 0) { reel++; date1 = Math.Max(date1, l.EnvoiReel); continue; }
            if (l.Retour != 0) date2 = Math.Max(date2, l.Retour);
            if (l.Action == "M") mod++;
            if (l.Action == "O") articlesOk.Add((l.Article, l.Indice));
        }
        var articles = lignes.Select(l => (l.Article, l.Indice)).Distinct().Count();
        string? statut = null;
        if (lignes.Count == 0) statut = batDemande ? "2" : "1";
        if (doc > 0) statut = "2";
        else
        {
            if (prev > 0 || attDoc > 0) statut = "2";
            if (articlesOk.Count > 0 && articlesOk.Count >= articles && mod == 0) statut = "4";
            else if (reel > 0 || mod != 0) statut = "3";
        }
        return statut is null ? null : (statut, date1, date2);
    }

    // Commentaire du marqueur « Pour le JJ/MM/AA » (%EDITW '  /  /  ' : jour sans zéro de tête, date absente à blanc)
    internal static string Pour(DateOnly? d) =>
        d is { } x ? $"Pour le {x.Day,2}/{x.Month:00}/{x.Year % 100:00}" : "Pour le";

    // Profils de DOS030, puis le profil du fabricant et celui de l'utilisateur s'ils n'y sont pas déjà (InsertProfils d'EVE100)
    internal static IReadOnlyList<string> ProfilsPrevenus(IEnumerable<string> profilsType, string fabricant, string utilisateur)
    {
        var liste = profilsType.Where(p => p != "").ToList();
        foreach (var p in new[] { fabricant, utilisateur })
            if (p != "" && !liste.Contains(p)) liste.Add(p);
        return liste;
    }

    // Rappel (CalculRappel d'EVE100) : géré si TEGRAP = 'O' ; moment 1 = la veille, 2 = deux jours avant, 5 = le lendemain, à
    // l'heure de l'agenda ; autre moment : le jour même, sans heure
    internal static (int Date, decimal Heure) Rappel(string gestion, string moment, int date, decimal heure)
    {
        if (gestion != "O" || date <= 0 || BaseDb2.DateAAAAMMJJ(date) is not { } d) return (0, 0m);
        return moment switch
        {
            "1" => (BaseDb2.AAAAMMJJ(d.AddDays(-1)), heure),
            "2" => (BaseDb2.AAAAMMJJ(d.AddDays(-2)), heure),
            "5" => (BaseDb2.AAAAMMJJ(d.AddDays(1)), heure),
            _ => (date, 0m),
        };
    }

    // Libellé de l'événement : mot directeur, n° et clé du dossier (sans zéros de tête, comme %CHAR), objet
    internal static string TexteEvenement(string motDirecteur, int numero, string cle, string type) =>
        $"{motDirecteur} {numero.ToString(CultureInfo.InvariantCulture)}{cle} {type switch
        {
            "9001" => "Envoi prévu BAG", "9012" => "Réception prévue docs", "9013" => "Relance BAG", _ => "Envoi prévu maquette",
        }}".Trim();
}
