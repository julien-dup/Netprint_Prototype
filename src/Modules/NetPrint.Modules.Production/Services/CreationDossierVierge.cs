using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Création d'un dossier sans source (DOS500 création, origine à blanc, R13 ; lot P2f) : commande simple (type 1) ou OF (type 2)
// pour un client, avec catégorie, désignation, quantité et date ; BAT, maquette, BAT machine et modification de compo à N,
// « avec devis » à O, éditions selon DOS005 ; n° et clé par GETDOSSIER natif (enseigne et catégorie). Le reste de l'en-tête et
// les éléments se saisissent ensuite (écrans de l'en-tête et des éléments). Droits : création (AOPT02).
// =====================================================================
public interface ICreationDossierVierge
{
    // RegleMetierException : droits, client, catégorie, enseigne, quantité, date
    Task<NumeroOf> CreerAsync(CreationVierge creation, CancellationToken ct = default);
}

public sealed record CreationVierge(TypeDossier Type, int CompteGeneral, int CompteClient, string Categorie, string Designation1, string Designation2,
    long Quantite, DateOnly Date, string Enseigne = "", string SousCategorie = "");

internal sealed class CreationDossierViergeService(CreationDossierViergeDb2 donnees, CreationDepuisDevisDb2 enseignes, SaisieEnteteDossierDb2 droits,
    Noyau.Tiers.ITiers tiers, IUtilisateurCourant utilisateur) : ICreationDossierVierge
{
    public async Task<NumeroOf> CreerAsync(CreationVierge c, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 1, ct))
            throw new RegleMetierException("Vous n'êtes pas autorisé à créer des dossiers de fabrication.");
        var s = Normaliser(c);
        Controler(s);
        var enseigne = CreationDepuisDevisService.ControlerEnseigne(s.Enseigne, await enseignes.EnseignesAsync(u.Societe, ct));
        return await donnees.CreerAsync(u.Societe, u.Profil, s with { Enseigne = enseigne }, await tiers.RepresentantImposeAsync(ct), ct);
    }

    internal static CreationVierge Normaliser(CreationVierge c) => c with
    {
        Categorie = (c.Categorie ?? "").Trim().ToUpperInvariant(), SousCategorie = (c.SousCategorie ?? "").Trim().ToUpperInvariant(),
        Designation1 = (c.Designation1 ?? "").Trim(), Designation2 = (c.Designation2 ?? "").Trim(), Enseigne = (c.Enseigne ?? "").Trim(),
    };

    internal static void Controler(CreationVierge c)
    {
        if (c.Type is not (TypeDossier.Of or TypeDossier.CommandeSimple)) throw new RegleMetierException("Type de dossier : commande simple ou OF.");
        if (c.CompteGeneral <= 0 || c.CompteClient <= 0) throw new RegleMetierException("Indiquez le client.");
        if (c.Categorie == "") throw new RegleMetierException("Indiquez la catégorie du dossier.");
        if (c.Categorie.Length > 2) throw new RegleMetierException("La catégorie fait 2 caractères au plus.");
        if (c.Designation1 == "") throw new RegleMetierException("Indiquez la désignation du dossier.");
        if (c.Designation1.Length > 40 || c.Designation2.Length > 40) throw new RegleMetierException("La désignation fait 40 caractères par ligne au plus.");
        if (c.Quantite is <= 0 or > 99_999_999) throw new RegleMetierException("La quantité doit être comprise entre 1 et 99 999 999.");
        if (c.Date == default)
            throw new RegleMetierException(c.Type == TypeDossier.Of ? "Indiquez la date de mise à disposition." : "Indiquez la date de livraison.");
    }
}
