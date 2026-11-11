using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Impressions;
using NetPrint.Noyau.Societes;
using NetPrint.Socle.Documents;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Impression d'une proforma (ETAT_Proforma2, R15) en PDF par le Socle Documents (QuestPDF) : en-tête société, références,
// adresse de facturation figée, lignes (référence imprimée, désignation, texte complémentaire, quantité, unité et prix), totaux
// HT / TVA / TTC, pied. Libellés dans la langue du tiers. L'impression n'écrit rien.
// ÉCART : pas de lignes « à reporter » / « report » en bas et en haut de page (le WinDev pré-calculait 26 lignes par page) :
// les pages sont numérotées.
// =====================================================================
public interface IEditionProformas
{
    // null si la proforma n'existe pas ou n'est pas accessible
    Task<DocumentGenere?> EditerAsync(int numero, CancellationToken ct = default);
}

// Libellés PRT008 « PROFORMA » (TRADUC1 à 25) ; une traduction vide garde le français
public sealed record LibellesProforma(string References, string Date, string RefCee, string DateProforma, string Titre, string Reference,
    string Quantite, string Designation, string Unite, string PrixUnitaire, string Valeur, string VotreReference, string AReporter,
    string Report, string Ht, string Tva, string Ttc, string ModeReglement, string ALaCommande, string Jours, string FinDeMois,
    string TauxTva, string Le, string Transport, string DateFacture)
{
    public static readonly LibellesProforma Francais = new("Références", "Date", "Réf. CEE", "Date proforma", "PROFORMA", "Référence", "Quantité",
        "Désignation", "Unité", "PU HT", "Valeur", "V/Réf.", "À reporter", "Report", "HT", "TVA", "TTC", "Mode de règlement", "À la commande",
        "jours", "fin de mois", "Taux TVA", "le", "Transport", "Date de facture");

    public static LibellesProforma Pour(IReadOnlyList<string> t)
    {
        var f = Francais;
        string T(int i, string defaut) => i < t.Count && t[i].Trim() != "" ? t[i].Trim() : defaut;
        return new(T(0, f.References), T(1, f.Date), T(2, f.RefCee), T(3, f.DateProforma), T(4, f.Titre), T(5, f.Reference), T(6, f.Quantite),
            T(7, f.Designation), T(8, f.Unite), T(9, f.PrixUnitaire), T(10, f.Valeur), T(11, f.VotreReference), T(12, f.AReporter), T(13, f.Report),
            T(14, f.Ht), T(15, f.Tva), T(16, f.Ttc), T(17, f.ModeReglement), T(18, f.ALaCommande), T(19, f.Jours), T(20, f.FinDeMois),
            T(21, f.TauxTva), T(22, f.Le), T(23, f.Transport), T(24, f.DateFacture));
    }
}

public sealed record LigneEditionProforma(string Reference, string Designation, IReadOnlyList<string> Texte, long Quantite, string Unite,
    decimal? PrixUnitaire, decimal Valeur, bool Gratuite);

public sealed record ModeleProforma(LibellesProforma L, int Numero, DateOnly? Date, IReadOnlyList<(string Libelle, string Valeur)> References,
    IReadOnlyList<string> Adresse, IReadOnlyList<LigneEditionProforma> Lignes, TotauxProforma Totaux, string Devise, IReadOnlyList<string> Pied);

internal sealed class EditionProformasService(IProformas proformas, ProformasDb2 donnees, ISocietes societes, IUtilisateurCourant utilisateur)
    : IEditionProformas
{
    public const string TypeLogo = "Proforma";

    public async Task<DocumentGenere?> EditerAsync(int numero, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        // Lecture par le service de consultation : mêmes contrôles d'accès
        if (await proformas.LireAsync(numero, ct) is not { } f) return null;
        var d = await donnees.DonneesEditionAsync(u.Societe, numero, f.Tiers, f.ModeReglement.Code, f.TypePort, ct);
        var societe = await societes.LireIdentiteAsync(u.Societe, "", TypeLogo, ct);
        var modele = Modele(f, d);
        return DocumentsPdf.Generer($"Proforma {numero}.pdf", new DocumentProforma(modele, societe));
    }

    internal static ModeleProforma Modele(FicheProforma f, ProformasDb2.DonneesEdition d)
    {
        var L = LibellesProforma.Pour(d.Traductions);
        var references = new List<(string, string)>();
        void Ajouter(string libelle, string valeur) { if (valeur.Trim() != "") references.Add((libelle, valeur.Trim())); }
        Ajouter(L.DateProforma, DocumentsPdf.Date(f.Date));
        if (f.ReferenceCommande.Trim() != "")
            Ajouter(L.VotreReference, f.ReferenceCommande + (f.DateCommande is { } dc ? $" {L.Date.ToLowerInvariant()} {DocumentsPdf.Date(dc)}" : ""));
        else if (f.DateCommande is { } seule) Ajouter(L.Date, DocumentsPdf.Date(seule));
        Ajouter(L.RefCee, d.CeeTiers);
        Ajouter(L.ModeReglement, Reglement(f, d.ModeReglement, L));
        Ajouter(L.Transport, string.Join(" · ", new[] { f.Transporteur.Libelle, d.TypePort != "" ? d.TypePort : TypePort(f.TypePort), f.ObservationIncoterm }
            .Where(x => x.Trim() != "")));
        var lignes = f.Lignes.Select(l =>
        {
            var (reference, unite) = d.Lignes.GetValueOrDefault(l.Numero);
            return new LigneEditionProforma(string.IsNullOrWhiteSpace(reference) ? l.Article : reference, l.Designation, l.Texte, l.Quantite,
                string.IsNullOrWhiteSpace(unite) ? l.Unite : unite, l.Gratuite ? null : l.PrixUnitaire, l.Montant, l.Gratuite);
        }).ToList();
        return new ModeleProforma(L, f.Numero, f.Date, references, f.AdresseFacturation, lignes, f.Totaux, f.Devise == "" ? "EUR" : f.Devise, f.Pied);
    }

    // Libellé de l'ARC ($LREG) : « Traite 60 jours fin de mois le 10 » ; délai nul : « à la commande » (libellé PRT008 de la proforma)
    // (pas répété si le libellé du mode le dit déjà : « Règlement à la commande »)
    internal static string Reglement(FicheProforma f, string libelle, LibellesProforma L)
    {
        static string Simple(string x) => new string(x.Normalize(System.Text.NormalizationForm.FormD)
            .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant();
        var comptant = Simple(libelle).Contains(Simple(L.ALaCommande)) ? "" : L.ALaCommande.ToLowerInvariant();
        return ArcCommande.Reglement(libelle, f.DelaiReglement, f.Arrete, f.JourReglement, L.Jours, comptant, L.FinDeMois, L.Le);
    }

    // Types de port de la liste 31 (DDVLLSL0) en français (PRT009 ne sert qu'aux traductions, comme pour le BL) ; aussi
    // les codes proposés à la saisie. Un incoterm (CIF, DAP…) se tape et s'imprime tel quel.
    internal static readonly IReadOnlyDictionary<string, string> TypesPort = new Dictionary<string, string>
    {
        ["A"] = "Avancé", ["C&F"] = "Coût & fret", ["D"] = "Dû", ["E"] = "Enlèvement", ["F"] = "Franco",
    };

    internal static string TypePort(string code) => TypesPort.GetValueOrDefault(code) ?? code;

    // Affichage écran : « F · Franco » ; un incoterm tel quel. Code comparé en majuscules, comme il sera enregistré.
    internal static string LibelleTypePort(string code)
    {
        var c = code.Trim().ToUpperInvariant();
        return TypesPort.TryGetValue(c, out var libelle) ? $"{c} · {libelle}" : code;
    }
}
