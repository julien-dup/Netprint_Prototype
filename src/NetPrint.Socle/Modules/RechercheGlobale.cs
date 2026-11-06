using System.Globalization;

namespace NetPrint.Socle.Modules;

// Recherche unique de la barre d'application (lot Portail-b). Chaque module qui sait retrouver ses fiches
// par numéro s'enregistre comme IRechercheModule (services.AddScoped<IRechercheModule, …>() dans son AddModuleXxx) ;
// NetPrint.Web interroge tous les modules (page /recherche) :
//   - un nombre est cherché partout (devis, dossier / commande, BL, facture) : une seule fiche → ouverte directement ;
//   - un texte est cherché dans les noms de clients : pour chacun, liens vers les listes des modules filtrées sur lui.
public interface IRechercheModule
{
    // Fiches de ce numéro visibles par l'utilisateur (représentant imposé respecté) ; vide si aucune
    Task<IReadOnlyList<Correspondance>> RechercherNumeroAsync(int numero, CancellationToken ct = default);

    // Listes du module filtrées sur un client (compte général + compte auxiliaire)
    IReadOnlyList<LienClient> LiensClient(int compteGeneral, int compteClient);
}

// Ordre : rang du type dans le flux (devis 1, commande 2, BL 6, facture 8 : Ordre des DescriptionModule) ;
// Type : « Devis », « Commande », « BL », « Facture », « Avoir » ; Url relative (sans « / » de tête)
public sealed record Correspondance(int Ordre, string Type, string Libelle, string Detail, string Url, DateOnly? Date = null);

public sealed record LienClient(int Ordre, string Icone, string Libelle, string Url);

public enum NatureRecherche { Vide, Numero, Nom }

// Saisie analysée : « 12345 », « 68916/9 » ou « 12345-1 » → numéro (chiffres de tête) ; sinon texte (nom de client)
public sealed record SaisieRecherche(NatureRecherche Nature, int Numero, string Texte)
{
    public const int LongueurMiniNom = 2;

    public static SaisieRecherche Analyser(string? saisie)
    {
        var texte = (saisie ?? "").Trim();
        if (texte.Length == 0) return new(NatureRecherche.Vide, 0, "");
        var chiffres = 0;
        while (chiffres < texte.Length && char.IsAsciiDigit(texte[chiffres])) chiffres++;
        var finNumero = chiffres == texte.Length || texte[chiffres] is '/' or '-';
        if (chiffres is > 0 and <= 9 && finNumero
            && int.TryParse(texte[..chiffres], NumberStyles.None, CultureInfo.InvariantCulture, out var numero) && numero > 0)
            return new(NatureRecherche.Numero, numero, texte);
        if (chiffres > 0 && finNumero) return new(NatureRecherche.Vide, 0, texte);   // 0 ou plus de 9 chiffres
        return texte.Length < LongueurMiniNom ? new(NatureRecherche.Vide, 0, texte) : new(NatureRecherche.Nom, 0, texte);
    }
}

public static class RechercheGlobale
{
    // Clients affichés au plus pour un nom (au-delà : affiner la saisie)
    public const int MaximumClients = 50;

    // Ordre du flux, puis la plus récente d'abord, puis libellé
    public static IReadOnlyList<Correspondance> Trier(IEnumerable<Correspondance> correspondances) =>
        correspondances.OrderBy(c => c.Ordre).ThenByDescending(c => c.Date ?? DateOnly.MinValue)
            .ThenBy(c => c.Libelle, StringComparer.OrdinalIgnoreCase).ToList();

    // Une seule fiche trouvée : elle est ouverte directement
    public static string? OuvertureDirecte(IReadOnlyList<Correspondance> correspondances) =>
        correspondances.Count == 1 ? correspondances[0].Url : null;

    public static string UrlPage(string saisie) => "recherche?q=" + Uri.EscapeDataString(saisie.Trim());

    public static string UrlListeClient(string liste, int compteGeneral, int compteClient) =>
        $"{liste.Trim('/')}?gen={compteGeneral}&cli={compteClient}";
}
