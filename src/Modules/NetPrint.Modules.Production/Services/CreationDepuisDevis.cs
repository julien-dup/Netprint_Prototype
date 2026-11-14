using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Création d'un OF d'après un devis client, sans demande du lancement en fabrication (DOS500 origine D, lot P2e) : voir
// CreationDepuisDevisDb2. Droits : création de DOS500C (AOPT02). Date de mise à disposition exigée (David, 14/11) ; quantité
// du devis par défaut ; enseigne obligatoire si la société en gère (AA0007.SOP03, numérotation GETDOSSIER par enseigne).
// =====================================================================
public interface ICreationDepuisDevis
{
    Task<ContexteCreationDevis> ContexteAsync(CancellationToken ct = default);

    // RegleMetierException : droits, devis absent ou déjà passé en commande, enseigne, quantité, date
    Task<NumeroOf> CreerAsync(CreationDevis creation, CancellationToken ct = default);
}

// Enseignes : null si la société n'en gère pas
public sealed record ContexteCreationDevis(bool PeutCreer, IReadOnlyList<(string Code, string Nom)>? Enseignes);

public sealed record CreationDevis(DevisSource Devis, DateOnly Date, long? Quantite = null, string Enseigne = "");

internal sealed class CreationDepuisDevisService(CreationDepuisDevisDb2 donnees, SaisieEnteteDossierDb2 droits, Noyau.Tiers.ITiers tiers,
    IUtilisateurCourant utilisateur) : ICreationDepuisDevis
{
    public async Task<ContexteCreationDevis> ContexteAsync(CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        return new ContexteCreationDevis(await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 1, ct),
            await donnees.EnseignesAsync(u.Societe, ct));
    }

    public async Task<NumeroOf> CreerAsync(CreationDevis c, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var contexte = await ContexteAsync(ct);
        if (!contexte.PeutCreer) throw new RegleMetierException("Vous n'êtes pas autorisé à créer des dossiers de fabrication.");
        var enseigne = Controler(c, contexte.Enseignes);
        // Représentant imposé : seulement ses devis (l'OF créé doit lui rester accessible)
        return await donnees.CreerAsync(u.Societe, u.Profil, c.Devis, enseigne, c.Quantite, c.Date, await tiers.RepresentantImposeAsync(ct), ct);
    }

    // Règles de la saisie (sans base) ; rend l'enseigne retenue
    internal static string Controler(CreationDevis c, IReadOnlyList<(string Code, string Nom)>? enseignes)
    {
        if (c.Devis.Numero <= 0) throw new RegleMetierException("Indiquez le devis.");
        if (c.Devis.Version is < 0 or > 9 || c.Devis.Hypothese is < 0 or > 9)
            throw new RegleMetierException("La version et l'hypothèse du devis vont de 0 à 9.");
        if (c.Date == default) throw new RegleMetierException("Indiquez la date de mise à disposition de l'OF.");
        if (c.Quantite is <= 0 or > 99_999_999) throw new RegleMetierException("La quantité doit être comprise entre 1 et 99 999 999.");
        return ControlerEnseigne(c.Enseigne, enseignes);
    }

    // Enseigne obligatoire et connue si la société numérote ses dossiers par enseigne (AA0007.SOP03) ; « » sinon
    internal static string ControlerEnseigne(string? saisie, IReadOnlyList<(string Code, string Nom)>? enseignes)
    {
        var enseigne = (saisie ?? "").Trim().ToUpperInvariant();
        if (enseignes is null) return "";
        if (enseignes.Count == 0)
            throw new RegleMetierException("La société numérote ses dossiers par enseigne, mais aucune enseigne n'est active (PRT320F).");
        if (enseigne == "") throw new RegleMetierException("Indiquez l'enseigne du dossier.");
        if (!enseignes.Any(e => e.Code.Equals(enseigne, StringComparison.OrdinalIgnoreCase)))
            throw new RegleMetierException($"L'enseigne {enseigne} n'existe pas.");
        return enseigne;
    }
}
