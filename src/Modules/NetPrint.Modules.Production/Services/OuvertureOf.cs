using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Ouverture des OF demandés (lots P2b, P2c) : les demandes d'OF du lancement en fabrication (AB001T, NEG515) deviennent des
// dossiers de fabrication (AB001) avec leur détail technique, comme DOS500 en création depuis un dossier temporaire (origine L,
// fenêtre DOS50004). Une seule source : le devis client (P2b), le dossier précédent, le dernier dossier d'un modèle (AB001L3 :
// n° le plus grand) ou la fiche produit (MOD010), avec un devis éventuel pour les gâches (P2c).
// ÉCART : l'ouverture se fait en un geste ; l'en-tête se retouche ensuite (écran P2a), au lieu d'être saisi avant la validation.
// Droits : création de DOS500C (AOPT02).
// =====================================================================
public interface IOuvertureOf
{
    // Demandes d'OF à ouvrir de la société (représentant imposé respecté), plus récentes d'abord ; numero : une seule
    Task<IReadOnlyList<OfAOuvrir>> DemandesAsync(int? numero = null, CancellationToken ct = default);

    // Droit d'ouvrir (création des dossiers)
    Task<bool> PeutOuvrirAsync(CancellationToken ct = default);

    // RegleMetierException : droits, demande absente, dossier déjà existant, source inconnue
    // date : mise à disposition de l'OF (CCDTLA/M/J), exigée avant l'ouverture
    Task<NumeroOf> OuvrirAsync(int numero, string cle, SourceOf source, DateOnly date, CancellationToken ct = default);
}

// Source du détail technique de l'OF ouvert
public abstract record SourceOf
{
    public abstract string Libelle { get; }
}

public sealed record DevisSource(int Numero, int Version, int Hypothese) : SourceOf
{
    public override string Libelle => $"devis {Numero} / {Version} / {Hypothese}";
}

public sealed record DossierPrecedentSource(int Numero, string Cle) : SourceOf
{
    public override string Libelle => $"dossier {Numero:00000}/{Cle}";
}

// Fiche produit (MOD010) ; un devis peut l'accompagner pour les gâches des éléments (DOS50004 : fiche et devis ensemble admis)
public sealed record FicheProduitSource(int Fiche, DevisSource? Devis = null) : SourceOf
{
    public override string Libelle => Devis is null ? $"fiche produit {Fiche}" : $"fiche produit {Fiche} (gâches du {Devis.Libelle})";
}

public sealed record ModeleSource(int Modele) : SourceOf
{
    public override string Libelle => $"dernier dossier du modèle {Modele}";
}

// Demande d'OF à ouvrir (AB001T) : devis et dossier précédent tels que demandés, première commande servie (AB0020)
public sealed record OfAOuvrir(
    int Numero, string Cle, int CompteGeneral, int CompteClient, string NomClient, string Designation, long Quantite, DateOnly? DateDemande,
    DateOnly? DateLivraison, DevisSource? Devis, DossierPrecedentSource? Precedent, int Modele, CommandeOrigine? Commande, int NombreArticles)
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

    public async Task<NumeroOf> OuvrirAsync(int numero, string cle, SourceOf source, DateOnly date, CancellationToken ct = default)
    {
        if (date == default) throw new RegleMetierException("Indiquez la date de mise à disposition de l'OF.");
        var u = await utilisateur.ExigerAsync();
        if (!await PeutOuvrirAsync(ct)) throw new RegleMetierException("Vous n'êtes pas autorisé à créer des dossiers de fabrication.");
        cle = NormaliserCle(cle);
        switch (source)
        {
            case DevisSource devis:
                if (devis.Numero <= 0) throw new RegleMetierException("Indiquez le devis dont l'OF reprend le détail technique.");
                if (devis.Version is < 0 or > 9 || devis.Hypothese is < 0 or > 9)
                    throw new RegleMetierException("La version et l'hypothèse du devis vont de 0 à 9.");
                if (!await donnees.DevisExisteAsync(u.Societe, devis, ct))
                    throw new RegleMetierException($"Le {devis.Libelle} n'existe pas.");
                break;
            case DossierPrecedentSource p:
                if (p.Numero <= 0) throw new RegleMetierException("Indiquez le dossier précédent dont l'OF reprend le détail technique.");
                source = p = p with { Cle = NormaliserCle(p.Cle) };
                if (p.Numero == numero && p.Cle == cle) throw new RegleMetierException("Le dossier précédent ne peut pas être l'OF lui-même.");
                if (!await donnees.DossierExisteAsync(u.Societe, p, ct)) throw new RegleMetierException($"Le {p.Libelle} n'existe pas.");
                break;
            case FicheProduitSource f:
                if (f.Fiche <= 0) throw new RegleMetierException("Indiquez la fiche produit dont l'OF reprend le détail technique.");
                if (!await donnees.FicheExisteAsync(u.Societe, f.Fiche, ct)) throw new RegleMetierException($"La {f.Libelle} n'existe pas.");
                if (f.Devis is { } dv)
                {
                    if (dv.Numero <= 0) throw new RegleMetierException("Le n° du devis des gâches est incorrect.");
                    if (dv.Version is < 0 or > 9 || dv.Hypothese is < 0 or > 9)
                        throw new RegleMetierException("La version et l'hypothèse du devis vont de 0 à 9.");
                    if (!await donnees.DevisExisteAsync(u.Societe, dv, ct)) throw new RegleMetierException($"Le {dv.Libelle} n'existe pas.");
                }
                break;
            case ModeleSource m:
                if (m.Modele <= 0) throw new RegleMetierException("Indiquez le modèle dont l'OF reprend le dernier dossier.");
                source = await donnees.DernierDossierDuModeleAsync(u.Societe, m.Modele, ct)
                    ?? throw new RegleMetierException($"Aucun dossier pour le modèle {m.Modele}.");
                break;
            default:
                throw new RegleMetierException("Indiquez la source du détail technique de l'OF.");
        }
        // Demande lue et verrouillée dans la transaction de l'ouverture, avec le représentant imposé
        await donnees.OuvrirAsync(u.Societe, u.Profil, u.Profil.Length > 3 ? u.Profil[..3] : u.Profil, numero, cle, source, date,
            await tiers.RepresentantImposeAsync(ct), ct);
        return new NumeroOf(numero, cle);
    }

    private static string NormaliserCle(string? cle) => UrlsProduction.CleLue(cle);
}
