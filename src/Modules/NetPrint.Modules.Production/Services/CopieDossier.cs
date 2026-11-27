using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Copie et renouvellement d'un dossier de fabrication (DOS500 options 03 et RN, lot P2d) : nouveau dossier avec l'en-tête et
// le détail technique du dossier choisi (voir CopieDossierDb2), à compléter ensuite dans son en-tête. Droits : création de
// DOS500C (AOPT02). Copie : client au choix (le même par défaut) ; renouvellement : même client. Quantité : celle du dossier
// par défaut. Commandes de négoce et de produit fini (types 3, 4) : pas ici (module Ventes).
// =====================================================================
public interface ICopieDossier
{
    Task<bool> PeutCopierAsync(CancellationToken ct = default);

    // RegleMetierException : droits, dossier absent ou d'un autre type, client inconnu, quantité incorrecte
    Task<NumeroOf> CopierAsync(NumeroOf source, ParametresCopie parametres, CancellationToken ct = default);
}

// Client et quantité : null = ceux du dossier copié ; date : livraison (fabrication simple) ou mise à disposition (OF), exigée
public sealed record ParametresCopie(bool Renouvellement, int? CompteGeneral = null, int? CompteClient = null, long? Quantite = null,
    DateOnly? Date = null);

internal sealed class CopieDossierService(CopieDossierDb2 donnees, SaisieEnteteDossierDb2 droits, IUtilisateurCourant utilisateur,
    IConsultationDossiers dossiers) : ICopieDossier
{
    public async Task<bool> PeutCopierAsync(CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        return await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 1, ct);
    }

    public async Task<NumeroOf> CopierAsync(NumeroOf source, ParametresCopie p, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var action = p.Renouvellement ? "renouveler" : "copier";
        if (!await PeutCopierAsync(ct)) throw new RegleMetierException($"Vous n'êtes pas autorisé à {action} des dossiers de fabrication.");
        source = source with { Cle = UrlsProduction.CleLue(source.Cle) };
        // Règle 7 (27/11) : dossier source accessible au profil (société, représentant limité), comme sa fiche
        if (await dossiers.LireAsync(source.Numero, source.Cle, ct) is null)
            throw new RegleMetierException($"Le dossier {source.Libelle} n'existe pas ou ne vous est pas accessible.");
        var lu = await donnees.SourceAsync(u.Societe, source, ct)
            ?? throw new RegleMetierException($"Le dossier {source.Libelle} n'existe pas.");
        var (general, client, quantite, autreClient, date) = Controler(source, lu, p);
        if (autreClient && !await donnees.ClientExisteAsync(u.Societe, general, client, ct))
            throw new RegleMetierException($"Le client {general} {client} n'existe pas.");
        return await donnees.CopierAsync(u.Societe, u.Profil, source, p.Renouvellement, general, client, quantite, date, ct);
    }

    // Règles de la copie (sans base) : type, client, quantité ; autreClient : à vérifier dans le fichier des clients
    internal static (int CompteGeneral, int CompteClient, long Quantite, bool AutreClient, DateOnly Date) Controler(NumeroOf source,
        (int CompteGeneral, int CompteClient, string Type, decimal Quantite) lu, ParametresCopie p)
    {
        if (lu.Type is not ("1" or "2"))
            throw new RegleMetierException($"Le dossier {source.Libelle} est une commande : il ne se {(p.Renouvellement ? "renouvelle" : "copie")} pas ici.");
        var (general, client) = (p.CompteGeneral ?? lu.CompteGeneral, p.CompteClient ?? lu.CompteClient);
        var autreClient = (general, client) != (lu.CompteGeneral, lu.CompteClient);
        if (p.Renouvellement && autreClient)
            throw new RegleMetierException("Un renouvellement garde le client du dossier : faites une copie pour un autre client.");
        var quantite = p.Quantite ?? (long)lu.Quantite;
        if (quantite is <= 0 or > 99_999_999) throw new RegleMetierException("La quantité doit être comprise entre 1 et 99 999 999.");
        if (p.Date is not { } date || date == default)
            throw new RegleMetierException($"Indiquez la date {(lu.Type == "2" ? "de mise à disposition" : "de livraison")} du nouveau dossier.");
        return (general, client, quantite, autreClient, date);
    }
}
