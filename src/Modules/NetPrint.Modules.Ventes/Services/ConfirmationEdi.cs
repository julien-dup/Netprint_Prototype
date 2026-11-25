using System.Globalization;
using System.Text;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Confirmation des lignes EDI au client (FEN_Confirmation, fiche §2.4) : un fichier EDIFACT ORDRSP par ligne, déposé dans
// <PECHEM400>/ordrsp de l'IFS où le script PHP (EDIFTP_connect.php) le prend et l'envoie par FTP au client.
// - Confirmation : lignes Validées (VA/VM) → Confirmées (CO sans écart / CM avec écart), date de confirmation.
// - Réémission : lignes Confirmées (CO/CM), hors message de suppression (type 3) et hors lignes livrées : le fichier est
//   refait, le statut ne change pas.
// =====================================================================
public interface IConfirmationEdi
{
    Task<IReadOnlyList<ResultatConfirmationEdi>> ConfirmerAsync(IReadOnlyList<long> ids, bool reemission, CancellationToken ct = default);
}

public sealed record ResultatConfirmationEdi(long Id, string Commande, string Poste, bool Envoyee, string Message);

// Données d'un ORDRSP : la ligne EDI100, l'adresse de livraison (A500F si le n° d'adresse est connu, sinon celle reçue) et
// les quantités des lignes NetPrint rattachées (EDI105), cumulées par date de livraison
public sealed record DonneesOrdrsp(
    string Commande, string Poste, string ReferenceImprimee, string Contrat, string Reponse, bool AvecEcart,
    string IdentifiantClient, string IdentifiantFournisseur, string LieuLivraison, string IdentifiantMessage,
    string GlnClient, string GlnFournisseur, string RaisonSociale, string Rue, string CodePostal, string Ville,
    IReadOnlyList<(DateOnly? Date, long Quantite)> Livraisons);

// Écriture du message ORDRSP D96A, segment pour segment comme FEN_Confirmation (BTN_Valider :842-977), y compris l'indicateur
// d'essai « 1 » de l'UNB que le WinDev envoie toujours. Écarts : les caractères réservés (? ' + :) sont échappés partout
// (le WinDev ne le faisait pas dans RFF+ON, NAD et une partie des textes, et remplaçait l'apostrophe des adresses par « ? »).
public static class Ordrsp
{
    public const string FinSegment = "\r\n";

    public static string Composer(DonneesOrdrsp d, int numeroEchange, DateTime maintenant)
    {
        var s = new StringBuilder();
        var segments = 0;   // de UNH à UNT inclus
        void Segment(string texte, bool compte = true)
        {
            s.Append(texte).Append('\'').Append(FinSegment);
            if (compte) segments++;
        }

        s.Append("UNA:+.? '").Append(FinSegment);
        Segment($"UNB+UNOC:3+{Echapper(d.GlnFournisseur)}:14+{Echapper(d.GlnClient)}:14+{maintenant:yyMMdd}:{maintenant:HHmm}+{numeroEchange}++ORDRSP++++1", false);
        Segment($"UNH+{Echapper(d.IdentifiantMessage)}+ORDRSP:D:96A:UN");
        Segment($"BGM+231+{Echapper(d.Commande)}");
        Segment($"DTM+137:{maintenant:yyyyMMdd}:102");
        Segment($"RFF+ON:{Echapper(d.Commande)}");
        Segment($"NAD+BY+{Echapper(d.IdentifiantClient)}::9");
        Segment($"NAD+ST+{Echapper(d.LieuLivraison)}::9++{Echapper(d.RaisonSociale)}+{Elements(d.Rue, 35)}+{Elements(d.Ville, 35)}++{Echapper(d.CodePostal)}+FR");
        Segment($"NAD+SU+{Echapper(d.IdentifiantFournisseur)}::9");
        var action = d.AvecEcart ? "6" : "5";   // 5 accepté sans modification, 6 accepté avec modification
        foreach (var (date, quantite) in d.Livraisons)
        {
            Segment($"LIN+{Echapper(d.Poste)}+{action}+{Echapper(d.ReferenceImprimee)}:IN");
            Segment($"QTY+21:{quantite.ToString(CultureInfo.InvariantCulture)}:EA");
            Segment($"DTM+55:{(date is { } j ? j.ToString("yyyyMMdd", CultureInfo.InvariantCulture) : "0")}:102");
            Segment($"FTX+PUR+++{Elements(d.Reponse.ReplaceLineEndings("."), 70)}");
            Segment($"RFF+BC:{Echapper(d.Contrat)}");
        }
        Segment("UNS+S");
        segments++;   // UNT lui-même
        Segment($"UNT+{segments}+{Echapper(d.IdentifiantMessage)}", false);
        Segment($"UNZ+1+{numeroEchange}", false);
        return s.ToString();
    }

    // Caractère d'échappement « ? » devant les séparateurs de l'UNA (: + ' ?), après remise au jeu UNOC (ISO 8859-1
    // imprimable) : un caractère hors jeu ne doit pas devenir « ? » à l'écriture (il échapperait le caractère suivant)
    public static string Echapper(string texte, bool rogner = true)
    {
        var s = new StringBuilder();
        foreach (var c in Unoc(rogner ? texte.Trim() : texte))
        {
            if (c is '?' or '\'' or '+' or ':') s.Append('?');
            s.Append(c);
        }
        return s.ToString();
    }

    private static string Unoc(string texte)
    {
        var s = new StringBuilder(texte.Length);
        foreach (var c in texte)
            s.Append(c switch
            {
                '’' or '‘' or '‚' or '′' => "'",
                '“' or '”' or '„' or '″' => "\"",
                '–' or '—' or '‐' or '‑' or '−' => "-",
                '…' => "...",
                'œ' => "oe",
                'Œ' => "OE",
                '€' => "EUR",
                _ when c < ' ' || c is > '~' and < '\u00A0' || c > 'ÿ' => " ",
                _ => c.ToString(),
            });
        return s.ToString();
    }

    // Texte découpé en éléments de n caractères séparés par « : » (comme le WinDev : le texte est rogné une fois, pas les
    // morceaux), sans couper un échappement
    public static string Elements(string texte, int n)
    {
        var morceaux = new List<string>();
        var reste = Unoc(texte).Trim();
        while (reste.Length > 0)
        {
            var t = reste.Length <= n ? reste : reste[..n];
            morceaux.Add(Echapper(t, rogner: false));
            reste = reste[t.Length..];
        }
        return string.Join(":", morceaux);
    }

    // Nom du WinDev : ordrsp-<client>-<AAAAMMJJ>-<HHMMSScc>.edi (le script PHP l'envoie tel quel au client) ; s'il est déjà
    // pris (fichier en attente, provisoire ou déjà envoyé), la centième de seconde suivante (le WinDev écrasait le fichier)
    public static string NomFichier(string client, DateTime maintenant, Func<string, bool> pris)
    {
        // Caractères interdits par le partage Windows / l'IFS, quel que soit le système où tourne l'application
        var propre = new string([.. client.Trim().Select(c => c < ' ' || c is '\\' or '/' or ':' or '*' or '?' or '"' or '<' or '>' or '|' ? '_' : c)]);
        for (var essai = 0; ; essai++)
        {
            var t = maintenant.AddMilliseconds(10 * essai);
            var nom = $"ordrsp-{propre}-{t:yyyyMMdd}-{t:HHmmssff}.edi";
            if (!pris(nom)) return nom;
        }
    }

    // Client du nom de fichier (COL_Client du WinDev) : mot directeur du client NetPrint, sinon l'identifiant EDI reçu
    public static string ClientFichier(LigneEdi l) => l.CompteClient != 0 ? l.MotDirecteur : l.IdentifiantClient;
}

public static class RegleConfirmationEdi
{
    // Lignes proposées par le bouton (comme BTN_Confirmation / BTN_Reemission) ; une ligne sans ligne NetPrint rattachée n'a
    // rien à confirmer
    public static bool Eligible(LigneEdi l, bool reemission) => reemission
        ? l.Statut is "CO" or "CM" && l.TypeMessage != "3" && l.Livraison != LivraisonEdi.Livree
        : l.Statut is "VA" or "VM" && l.LignesLiees > 0;

    public static string? Refus(LigneEdi l, bool reemission) =>
        Eligible(l, reemission) ? null
        : reemission ? (l.Livraison == LivraisonEdi.Livree ? "ligne livrée : pas de réémission." : $"ligne {CodesEdi.LibelleStatut(l.Statut).ToLowerInvariant()} : seules les lignes confirmées (hors suppression) se réémettent.")
        : l.Statut is "VA" or "VM" ? "aucune ligne NetPrint rattachée : rien à confirmer."
        : $"ligne {CodesEdi.LibelleStatut(l.Statut).ToLowerInvariant()} : seules les lignes validées se confirment.";
}

internal sealed class ConfirmationEdiService(TableauBordEdiDb2 tableau, ConfirmationEdiDb2 donnees, DepotOrdrsp depot,
    ISourceCommandes commandes, IUtilisateurCourant utilisateur) : IConfirmationEdi
{
    public async Task<IReadOnlyList<ResultatConfirmationEdi>> ConfirmerAsync(IReadOnlyList<long> ids, bool reemission, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!ConsultationCommandesService.Droits(await commandes.OptionsProgrammeAsync(ConsultationCommandesService.ProgrammeDroits, u.Profil, ct)).Modifier)
            throw new RegleMetierException("Vous n'êtes pas autorisé à modifier les commandes.");
        // Dossier vérifié avant toute transaction : un partage injoignable ne garde pas de verrou sur le compteur
        var dossier = depot.Verifier(await donnees.CheminIfsAsync(u.Societe, ct));
        var impose = await commandes.RepresentantImposeAsync(u.Societe, u.Profil, ct);
        var resultats = new List<ResultatConfirmationEdi>();
        foreach (var id in ids.Distinct())
        {
            ct.ThrowIfCancellationRequested();
            if (await tableau.LireAsync(u.Societe, id, impose, ct) is not { } fiche)
            {
                resultats.Add(new(id, "", "", false, "ligne introuvable."));
                continue;
            }
            var l = fiche.Ligne;
            try
            {
                resultats.Add(new(id, l.Commande, l.Poste, true, await ConfirmerLigneAsync(u.Societe, dossier, l, reemission, ct)));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                resultats.Add(new(id, l.Commande, l.Poste, false, ex is RegleMetierException ? ex.Message : $"erreur : {ex.Message}"));
            }
        }
        // Fichiers provisoires restés en plan (arrêt entre la validation et le renommage, validation incertaine) : signalés
        foreach (var f in depot.Orphelins(dossier, TimeSpan.FromMinutes(5)))
            resultats.Add(new(0, "", "", false, $"fichier provisoire non déposé, à vérifier : {f}"));
        return resultats;
    }

    private async Task<string> ConfirmerLigneAsync(int societe, string dossier, LigneEdi l, bool reemission, CancellationToken ct)
    {
        if (RegleConfirmationEdi.Refus(l, reemission) is { } refus) throw new RegleMetierException(refus);
        string? provisoire = null;
        var nom = "";
        var avecEcart = false;
        try
        {
            // Compteur d'échange, statut et fichier provisoire dans la même transaction : un fichier n'est publié que si le
            // statut est écrit, et un statut n'est écrit que si le fichier l'est
            await donnees.ConfirmerAsync(societe, l.Id, reemission, async (d, numero, _) =>
            {
                if (d.Livraisons.Count == 0)
                    throw new RegleMetierException("aucune ligne NetPrint rattachée : rien à confirmer.");
                var maintenant = DateTime.Now;
                avecEcart = d.AvecEcart;
                nom = Ordrsp.NomFichier(Ordrsp.ClientFichier(l), maintenant, n => depot.Pris(dossier, n));
                provisoire = await depot.EcrireAsync(dossier, nom, Ordrsp.Composer(d, numero, maintenant), ct);
            }, ct);
        }
        catch (ValidationIncertaineException ex)
        {
            // Le commit a pu passer : le fichier provisoire est gardé, à publier ou supprimer après vérification du statut
            throw new RegleMetierException($"validation incertaine ({ex.InnerException?.Message}) : vérifiez le statut de la ligne ; fichier provisoire gardé : {provisoire}.");
        }
        catch
        {
            if (provisoire is not null) depot.Abandonner(provisoire);
            throw;
        }
        try
        {
            depot.Publier(provisoire!);
        }
        catch (Exception ex)
        {
            throw new RegleMetierException($"{(reemission ? "réémission" : "confirmation")} enregistrée mais le fichier n'a pas pu être déposé ({ex.Message}) : fichier provisoire {provisoire}.");
        }
        return reemission ? $"réémise ({nom})." : avecEcart ? $"confirmée avec modification ({nom})." : $"confirmée ({nom}).";
    }
}

// Dépôt des fichiers ORDRSP : dossier <PECHEM400>/ordrsp de l'IFS, par le partage réseau de l'AS400 comme le WinDev
// (\\<hôte>\<PECHEM400>\ordrsp, hôte = Edi:HoteIfs, sinon le System de la chaîne Db2) ; Edi:DossierOrdrsp remplace le tout
// (essais, poste de développement). Écriture sous un nom provisoire (.part, ignoré par le script PHP qui ne prend que les
// .edi / .txt), sans jamais écraser un fichier, puis renommage : le script ne voit jamais un fichier partiel.
internal sealed class DepotOrdrsp(IConfiguration config)
{
    public const string Provisoire = ".part";

    public string Dossier(string chemin400)
    {
        if (config["Edi:DossierOrdrsp"] is { Length: > 0 } impose) return impose;
        var hote = config["Edi:HoteIfs"] is { Length: > 0 } h ? h : HoteDb2();
        if (hote == "") throw new RegleMetierException("Dépôt des confirmations EDI non configuré (Edi:HoteIfs).");
        var chemin = chemin400.Trim().Replace('/', '\\').Trim('\\');
        if (chemin == "") throw new RegleMetierException("Chemin IFS des confirmations EDI (EDI005.PECHEM400) non renseigné.");
        return $@"\\{hote}\{chemin}\ordrsp";
    }

    // Dossier de dépôt, qui doit exister
    public string Verifier(string chemin400)
    {
        var dossier = Dossier(chemin400);
        if (!Directory.Exists(dossier)) throw new RegleMetierException($"Dossier de dépôt des confirmations introuvable : {dossier}.");
        return dossier;
    }

    private string HoteDb2()
    {
        var b = new System.Data.Common.DbConnectionStringBuilder { ConnectionString = config.GetConnectionString(BaseDb2.NomChaine) ?? "" };
        return b.TryGetValue("System", out var s) ? Convert.ToString(s) ?? "" : "";
    }

    // Nom déjà pris : en attente d'envoi, provisoire, ou déjà envoyé (sous-dossier « envoyes » du script)
    public bool Pris(string dossier, string nom) =>
        File.Exists(Path.Combine(dossier, nom)) || File.Exists(Path.Combine(dossier, nom + Provisoire))
        || File.Exists(Path.Combine(dossier, "envoyes", nom));

    public async Task<string> EcrireAsync(string dossier, string nom, string contenu, CancellationToken ct)
    {
        var provisoire = Path.Combine(dossier, nom + Provisoire);
        await using var f = new FileStream(provisoire, FileMode.CreateNew, FileAccess.Write);
        var octets = Encoding.Latin1.GetBytes(contenu);
        await f.WriteAsync(octets, ct);
        return provisoire;
    }

    public void Publier(string provisoire) => File.Move(provisoire, provisoire[..^Provisoire.Length]);

    public void Abandonner(string provisoire)
    {
        try { File.Delete(provisoire); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public IEnumerable<string> Orphelins(string dossier, TimeSpan age)
    {
        try
        {
            return [.. Directory.GetFiles(dossier, "*" + Provisoire).Where(f => File.GetLastWriteTime(f) < DateTime.Now - age)];
        }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }
}