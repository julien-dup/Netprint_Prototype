using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Ouverture des OF demandés (lot P2b) : les demandes d'OF du lancement en fabrication (AB001T, NEG515) deviennent des dossiers
// de fabrication (AB001) avec le détail technique du devis, comme DOS500 en création depuis un dossier temporaire (origine L).
// Source retenue : le devis client (celui de la demande, ou un autre saisi) ; dossier précédent et fiche modèle au lot P2c.
// ÉCART : l'ouverture se fait en un geste ; l'en-tête se retouche ensuite (écran P2a), au lieu d'être saisi avant la validation.
// Droits : création de DOS500C (AOPT02).
// =====================================================================
public interface IOuvertureOf
{
    // Demandes d'OF à ouvrir de la société (représentant imposé respecté), plus récentes d'abord ; numero : une seule
    Task<IReadOnlyList<OfAOuvrir>> DemandesAsync(int? numero = null, CancellationToken ct = default);

    // Droit d'ouvrir (création des dossiers)
    Task<bool> PeutOuvrirAsync(CancellationToken ct = default);

    // RegleMetierException : droits, demande absente, dossier déjà existant, devis inconnu
    Task<NumeroOf> OuvrirAsync(int numero, string cle, DevisSource devis, CancellationToken ct = default);
}

public sealed record DevisSource(int Numero, int Version, int Hypothese)
{
    public string Libelle => $"{Numero} / {Version} / {Hypothese}";
}

// Demande d'OF à ouvrir (AB001T) : devis et dossier précédent tels que demandés, première commande servie (AB0020)
public sealed record OfAOuvrir(
    int Numero, string Cle, int CompteGeneral, int CompteClient, string NomClient, string Designation, long Quantite, DateOnly? DateDemande,
    DateOnly? DateLivraison, DevisSource? Devis, string DossierPrecedent, int Modele, CommandeOrigine? Commande, int NombreArticles)
{
    public string Libelle => $"{Numero:00000}/{Cle}";
}

internal sealed class OuvertureOfService(OuvertureOfDb2 donnees, SaisieEnteteDossierDb2 droits, ITiers tiers, IUtilisateurCourant utilisateur)
    : IOuvertureOf
{
    public async Task<IReadOnlyList<OfAOuvrir>> DemandesAsync(int? numero = null, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        return await donnees.DemandesAsync(u.Societe, await tiers.RepresentantImposeAsync(ct), numero, ct);
    }

    public async Task<bool> PeutOuvrirAsync(CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        return await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 1, ct);
    }

    public async Task<NumeroOf> OuvrirAsync(int numero, string cle, DevisSource devis, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await PeutOuvrirAsync(ct)) throw new RegleMetierException("Vous n'êtes pas autorisé à créer des dossiers de fabrication.");
        cle = (cle ?? "").Trim().ToUpperInvariant();
        if (cle == UrlsProduction.CleBlanche) cle = "";
        if (devis.Numero <= 0) throw new RegleMetierException("Indiquez le devis dont l'OF reprend le détail technique.");
        if (devis.Version is < 0 or > 9 || devis.Hypothese is < 0 or > 9)
            throw new RegleMetierException("La version et l'hypothèse du devis vont de 0 à 9.");
        if (!await donnees.DevisExisteAsync(u.Societe, devis, ct))
            throw new RegleMetierException($"Le devis {devis.Libelle} n'existe pas.");
        // Demande lue et verrouillée dans la transaction de l'ouverture, avec le représentant imposé
        await donnees.OuvrirAsync(u.Societe, u.Profil, u.Profil.Length > 3 ? u.Profil[..3] : u.Profil, numero, cle, devis,
            await tiers.RepresentantImposeAsync(ct), ct);
        return new NumeroOf(numero, cle);
    }
}
