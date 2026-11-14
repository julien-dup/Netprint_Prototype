using System.Globalization;
using Microsoft.Extensions.Logging;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Impressions;
using NetPrint.Noyau.Canevas;
using NetPrint.Noyau.Messagerie;
using NetPrint.Noyau.Societes;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Documents;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// ARC d'un dossier de fabrication simple (ARC100, lot P8a ; fiche docs/production/fiches/ARC100.md). Dossiers de type 1
// seulement (David, 14/11 : pas de type 2, donc pas de chapitre 8), non soldés pour la saisie.
//   - R2 : ARC100F existe → texte ARC105F rechargé ; sinon texte généré depuis les canevas ARC010F / ARC015F, chapitres 1, 2, 3,
//     4, 5 (R5), recherche élargie R4 dans la langue du client (CDOP10) puis en français ; rien n'est écrit avant « Enregistrer ».
//     Mêmes variables que le texte libre (PropositionTexteLibre, 114 codes de SPZONE) et en plus celles d'ARC100 : $CRFF, $3CF,
//     $ELA, $EHA, $ENOR (R9), $ETQC, $ETQL, et la vente en cartons (CCOPT5, R12) sur $ECUV, $ELUV, $EQTE, $EPXU.
//   - R3 : corps (chapitre 3) de l'ARC du dossier précédent (CCDOSP / CCCLEP) proposé s'il a des lignes ; la reprise de l'offre,
//     neutralisée dans le RPG (anomalie 1), n'est pas proposée.
//   - R10 : adresse d'envoi de l'ARC (A500F, CCNAEA) à la place de celle du client ; R11 : règlement du client ; R12 : prix de
//     l'en-tête AB001 (PrixPourLaQuantite, « Le tout »).
//   - R13 (F14) confirmation des prix : AB001 CCQTEC, CCUNIT, CCPXVE / CCPAVE, CCPXQS / CCPAQS mis à jour en une transaction
//     (verrou du dossier, empreinte des prix), puis chapitre 4 régénéré à sa place (toutes ses lignes, pas seulement autant de
//     lignes que l'ancien : le RPG écrasait le début du chapitre 5 quand le nouveau chapitre 4 était plus long).
//   - R18 Enregistrer : ARC100F (création / mise à jour) et ARC105F réécrit (n° = rang, texte, gras, chapitre d'origine) en une
//     transaction (anomalie 2) ; empreinte du texte lu (concurrence optimiste, comme le texte libre).
//   - Édition PDF (Socle Documents) du texte enregistré et envoi par e-mail (IMessagerie du Noyau, trace ENV100) : destinataire
//     par défaut = 1er contact ARC par défaut (CNARCD), sinon e-mail du client remplacé par celui de l'interlocuteur ; expéditeur
//     = représentant (B000F.IEMAIL) sinon société (AA0007.SEMAIL) ; objet « <raison sociale> : Accusé de Réception de Commande
//     <dossier><clé> <désignation> » (envoyé tel quel : ARC106 l'ignorait, anomalie 3) ; copie au représentant (défaut
//     AA000Y.PGPRTR, 9e caractère) ; texte du message : canevas du chapitre A s'il existe.
// Écarts volontaires : pas de marques « *** Fin de Page *** » (R15), pas de TARC105 / ARC525 (R19), pas d'export HTML pour Word
// (R20), pas de pagination mémorisée (PREF01, R21), pas de file différée (TAEDIT / TAEMAI gardés tels quels en mise à jour, « N » en
// création), pas de fax (TAEFAX / TANFAX à blanc). F13 / F10 demandent confirmation avant d'écraser des retouches (anomalie 8).
// Pas d'historique DOS040 : ARC100 n'en écrit pas.
// =====================================================================
public interface IArcDossier
{
    // null : dossier absent ou non accessible
    Task<ArcDossierLu?> LireAsync(int numero, string cle, CancellationToken ct = default);

    // F13 (chapitre null : tout le texte) ou F10 (chapitre « 1 ») : texte généré depuis les canevas ; rien n'est écrit
    Task<IReadOnlyList<LigneArc>> GenererAsync(int numero, string cle, string? chapitre = null, CancellationToken ct = default);

    // F14 : AB001 mis à jour ; renvoie le chapitre 4 régénéré, les prix relus et leur nouvelle empreinte. RegleMetierException :
    // droits, contrôles R13, prix modifiés entre-temps, dossier soldé
    Task<PrixConfirmes> ConfirmerPrixAsync(int numero, string cle, PrixArc prix, string empreintePrix, CancellationToken ct = default);

    // F9 : ARC100F + ARC105F. RegleMetierException : droits, dossier soldé, texte modifié entre-temps, trop de lignes
    Task EnregistrerAsync(int numero, string cle, IReadOnlyList<LigneArc> lignes, EnvoiArc envoi, string empreinte, CancellationToken ct = default);

    // PDF du texte enregistré ; AccesRefuseException sans le droit « Édition »
    Task<DocumentGenere> EditerAsync(int numero, string cle, bool apercu = false, CancellationToken ct = default);

    // Envoi du PDF du texte enregistré par le serveur de la société, tracé dans ENV100
    Task EnvoyerAsync(int numero, string cle, EnvoiArc envoi, CancellationToken ct = default);
}

// Chapitre : chapitre d'origine du canevas (TACHAP) ; une ligne insérée prend celui de sa voisine
public sealed record LigneArc(string Texte, bool Gras, string Chapitre);

public sealed record PrixArc(int Quantite, string Unite, decimal PrixUnitaire, decimal PrixSuivant);

public sealed record PrixConfirmes(IReadOnlyList<LigneArc> Chapitre4, PrixArc Prix, string EmpreintePrix);

// Copie : adresses séparées par « ; » (non conservée, comme le RPG) ; CopieRepresentant : e-mail du représentant ajouté en copie
public sealed record EnvoiArc(string Destinataire, string Copie, string Expediteur, string Objet, bool CopieRepresentant);

// Corps (chapitre 3) de l'ARC du dossier précédent (R3)
public sealed record CorpsPrecedent(string Dossier, IReadOnlyList<LigneArc> Lignes);

public sealed record ContactArcDossier(string Nom, string Email, bool ParDefaut);

// Existe : ARC100F présent (modification) ; sinon Lignes = texte généré (création). Monnaie : libellé de la monnaie de la commande.
public sealed record ArcDossierLu(int Numero, string Cle, string Designation, bool CommandeSimple, bool Solde, bool Modifiable, bool PeutEditer,
    bool Existe, IReadOnlyList<LigneArc> Lignes, string Empreinte, CorpsPrecedent? Precedent, PrixArc Prix, string Monnaie, string EmpreintePrix,
    EnvoiArc Envoi, string EmailRepresentant, IReadOnlyList<ContactArcDossier> Contacts, bool EnvoiDisponible, string RaisonEnvoi,
    string? Redirection, string? ErreurGeneration = null);

// Données de génération (lues par ArcDossierDb2) : dossier et ses libellés, éléments, canevas des chapitres 1 à 5 et A
// (en-têtes ARC010F et lignes ARC015F, français et langue du client), mentions de norme
internal sealed record DonneesArc(DossierTexte Dossier, IReadOnlyList<ElementTexte> Elements, IReadOnlyList<EnteteCanevas> Entetes,
    IReadOnlyList<LigneCanevas> Lignes, NormeTexte Norme);

internal sealed class ArcDossierService(ArcDossierDb2 donnees, SaisieEnteteDossierDb2 droits, ITiers tiers, IContactsTiers contacts,
    ISocietes societes, IMessagerie messagerie, IJournalEnvois journal, IUtilisateurCourant utilisateur, ILogger<ArcDossierService> journalTechnique)
    : IArcDossier
{
    public const int OptionModification = 2;
    public const int OptionEdition = 6;

    public async Task<ArcDossierLu?> LireAsync(int numero, string cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var representant = await tiers.RepresentantImposeAsync(ct);
        var lu = await donnees.LireAsync(u.Societe, numero, UrlsCle(cle), representant, ct);
        if (lu is null) return null;
        var d = lu.Generation.Dossier;
        var prix = ArcDossierTexte.Prix(d);
        var vide = new EnvoiArc("", "", "", "", false);
        if (d.TypeDossier != "1")
            return new ArcDossierLu(numero, d.Cle, d.Designation1, false, d.Solde, false, false, false, [], "", null, prix, "", "", vide, "", [], false, "", null);

        var modifiable = !d.Solde && await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, OptionModification, ct);
        var peutEditer = await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, OptionEdition, ct);
        var lignes = lu.Stocke.Lignes;
        string? erreur = null;
        if (!lu.Stocke.Existe)
            try { lignes = ArcDossierTexte.Generer(lu.Generation, Aujourdhui()); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // La génération est un confort : sans elle, l'ARC s'ouvre vide et reste saisissable
                journalTechnique.LogWarning(ex, "Génération de l'ARC du dossier {Numero}/{Cle} impossible", numero, cle);
                erreur = ex.Message;
                lignes = [];
            }

        var liste = await contacts.LireAsync(u.Societe, d.CompteGeneral, d.CompteClient, DocumentEnvoye.Arc, ct);
        var defaut = ArcDossierTexte.EnvoiParDefaut(d, liste, lu.EmailSociete, lu.RaisonSociale, lu.CopieRepresentantParDefaut);
        var envoi = lu.Stocke.Existe
            ? defaut with
            {
                Destinataire = lu.Stocke.Destinataire != "" ? lu.Stocke.Destinataire : defaut.Destinataire,
                // Le RPG prenait le destinataire comme expéditeur quand celui-ci était blanc : défaut représentant / société
                Expediteur = lu.Stocke.Expediteur != "" ? lu.Stocke.Expediteur : defaut.Expediteur,
                Objet = lu.Stocke.Objet != "" ? lu.Stocke.Objet : defaut.Objet,
            }
            : defaut;
        var etat = await messagerie.EtatAsync(u.Societe, envoi.Expediteur, ct);
        CorpsPrecedent? precedent = lu.CorpsPrecedent.Count > 0
            ? new CorpsPrecedent(Libelle(d.DossierPrecedent, d.ClePrecedente), lu.CorpsPrecedent) : null;
        return new ArcDossierLu(numero, d.Cle, d.Designation1, true, d.Solde, modifiable, peutEditer, lu.Stocke.Existe, lignes,
            ArcDossierTexte.Empreinte(lu.Stocke.Existe, lu.Stocke.Lignes), precedent, prix, ArcDossierTexte.LibelleMonnaie(d.MonnaieCommande),
            ArcDossierTexte.EmpreintePrix(d), envoi, d.EmailRepresentant,
            [.. liste.Select(c => new ContactArcDossier(c.Nom, c.Email, c.ParDefaut))], etat.Disponible, etat.Raison, etat.Redirection, erreur);
    }

    public async Task<IReadOnlyList<LigneArc>> GenererAsync(int numero, string cle, string? chapitre = null, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var d = await DonneesType1Async(u.Societe, numero, cle, ct);
        return ArcDossierTexte.Generer(d, Aujourdhui(), chapitre);
    }

    public async Task<PrixConfirmes> ConfirmerPrixAsync(int numero, string cle, PrixArc prix, string empreintePrix, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, OptionModification, ct))
            throw new RegleMetierException("Vous n'êtes pas autorisé à modifier les dossiers de fabrication.");
        var propre = ArcDossierTexte.ControlerPrix(prix);
        var representant = await tiers.RepresentantImposeAsync(ct);
        await donnees.ConfirmerPrixAsync(u.Societe, numero, UrlsCle(cle), propre, empreintePrix, representant, ct);
        var d = await DonneesType1Async(u.Societe, numero, cle, ct);
        return new PrixConfirmes(ArcDossierTexte.Generer(d, Aujourdhui(), "4"), ArcDossierTexte.Prix(d.Dossier), ArcDossierTexte.EmpreintePrix(d.Dossier));
    }

    public async Task EnregistrerAsync(int numero, string cle, IReadOnlyList<LigneArc> lignes, EnvoiArc envoi, string empreinte,
        CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, OptionModification, ct))
            throw new RegleMetierException("Vous n'êtes pas autorisé à modifier les dossiers de fabrication.");
        var propres = ArcDossierTexte.Normaliser(lignes);
        if (propres.Count > ArcDossierTexte.MaximumLignes) throw new RegleMetierException($"L'ARC a au plus {ArcDossierTexte.MaximumLignes} lignes.");
        var e = ArcDossierTexte.ControlerEnvoi(envoi, obligatoire: false);
        await donnees.EnregistrerAsync(u.Societe, numero, UrlsCle(cle), propres, e, empreinte, await tiers.RepresentantImposeAsync(ct), ct);
    }

    public async Task<DocumentGenere> EditerAsync(int numero, string cle, bool apercu = false, CancellationToken ct = default)
    {
        var (u, texte) = await TexteEnregistreAsync(numero, cle, ct);
        var societe = await societes.LireIdentiteAsync(u.Societe, texte.Enseigne, DocumentArcDossier.TypeLogo, ct);
        return await Task.Run(() => DocumentsPdf.Generer(NomPdf(numero, texte.Cle, apercu), new DocumentArcDossier(texte, societe, apercu)), ct);
    }

    public async Task EnvoyerAsync(int numero, string cle, EnvoiArc envoi, CancellationToken ct = default)
    {
        var e = ArcDossierTexte.ControlerEnvoi(envoi, obligatoire: true);
        var (u, texte) = await TexteEnregistreAsync(numero, cle, ct);
        var etat = await messagerie.EtatAsync(u.Societe, e.Expediteur, ct);
        if (!etat.Disponible) throw new RegleMetierException(etat.Raison);   // rien n'est tenté, rien n'est tracé

        var d = await DonneesType1Async(u.Societe, numero, cle, ct);
        var societe = await societes.LireIdentiteAsync(u.Societe, texte.Enseigne, DocumentArcDossier.TypeLogo, ct);
        var pdf = await Task.Run(() => DocumentsPdf.Generer(NomPdf(numero, texte.Cle, false), new DocumentArcDossier(texte, societe, false)), ct);
        var copies = ArcDossierTexte.Adresses(e.Copie).ToList();
        if (e.CopieRepresentant && d.Dossier.EmailRepresentant.Trim() is { Length: > 0 } rep) copies.Add(rep);
        var message = new MessageBrouillon(ArcDossierTexte.Adresses(e.Destinataire), [.. copies.Distinct(StringComparer.OrdinalIgnoreCase)], e.Objet,
            ArcDossierTexte.TexteMessage(d, Aujourdhui()), [new PieceJointe(pdf.Nom, pdf.Contenu)]);
        try
        {
            await messagerie.EnvoyerAsync(u.Societe, message, e.Expediteur, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await TracerAsync(u, texte, message, StatutsEnvoi.Echec, etat, ex.Message, pdf);
            throw;
        }
        await TracerAsync(u, texte, message, etat.Redirection is null ? StatutsEnvoi.Envoye : StatutsEnvoi.Test, etat, "", pdf);
    }

    // Une ligne de journal ENV100 (type ARC, dossier) avec le PDF ; le journal ne fait jamais échouer un envoi déjà parti
    private async Task TracerAsync(UtilisateurConnecte u, TexteArcEnregistre texte, MessageBrouillon message, string statut, EtatMessagerie etat,
        string erreur, DocumentGenere pdf)
    {
        try
        {
            await journal.EcrireAsync([new EnvoiDocument(u.Societe, Guid.NewGuid().ToString("N"), u.Profil, TypesEnvoi.Arc, texte.Numero, texte.Cle,
                texte.CompteGeneral, texte.CompteClient, CanauxEnvoi.Smtp, statut, etat.Expediteur, message.Destinataires, message.Copies,
                etat.Redirection ?? "", message.Objet, erreur, pdf.Nom, pdf.Contenu)], CancellationToken.None);
        }
        catch (Exception ex)
        {
            journalTechnique.LogWarning(ex, "Journal des envois (ENV100) non écrit pour l'ARC du dossier {Numero}/{Cle}", texte.Numero, texte.Cle);
        }
    }

    private async Task<(UtilisateurConnecte U, TexteArcEnregistre Texte)> TexteEnregistreAsync(int numero, string cle, CancellationToken ct)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, OptionEdition, ct))
            throw new AccesRefuseException("Vous n'êtes pas autorisé à éditer les dossiers de fabrication.");
        var texte = await donnees.TexteEnregistreAsync(u.Societe, numero, UrlsCle(cle), await tiers.RepresentantImposeAsync(ct), ct)
                    ?? throw new RegleMetierException($"Le dossier {Libelle(numero, cle)} n'existe pas ou ne vous est pas accessible.");
        if (!texte.CommandeSimple) throw new RegleMetierException("L'ARC ne concerne que les fabrications simples.");
        if (!texte.Existe || texte.Lignes.Count == 0)
            throw new RegleMetierException("L'ARC de ce dossier n'est pas encore enregistré : enregistrez-le avant de l'éditer ou de l'envoyer.");
        return (u, texte);
    }

    private async Task<DonneesArc> DonneesType1Async(int societe, int numero, string cle, CancellationToken ct)
    {
        var d = await donnees.DonneesAsync(societe, numero, UrlsCle(cle), await tiers.RepresentantImposeAsync(ct), ct)
                ?? throw new RegleMetierException($"Le dossier {Libelle(numero, cle)} n'existe plus ou ne vous est pas accessible.");
        if (d.Dossier.TypeDossier != "1") throw new RegleMetierException("L'ARC ne concerne que les fabrications simples.");
        return d;
    }

    private static string UrlsCle(string cle) => Contrats.UrlsProduction.CleLue(cle);
    private static string Libelle(int numero, string cle) => cle.Trim() == "" ? $"{numero:00000}" : $"{numero:00000}/{cle.Trim()}";
    private static string NomPdf(int numero, string cle, bool apercu) => $"ARC {numero:00000}-{cle}{(apercu ? " (aperçu)" : "")}.pdf";
    private static DateOnly Aujourdhui() => DateOnly.FromDateTime(DateTime.Today);
}

// =====================================================================
// Règles pures de l'ARC du dossier (testées sans base)
// =====================================================================
internal static class ArcDossierTexte
{
    public const int MaximumLignes = 999;                   // TANLIG (3, 0)
    public static readonly string[] Chapitres = ["1", "2", "3", "4", "5"];   // R5, fabrication simple (pas de chapitre 8)
    public const string ChapitreMessage = "A";              // texte du message (ARC106)
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // R5 : chapitres générés dans l'ordre ; chapitre : un seul (F10 « 1 », F14 « 4 »), null : tous
    public static List<LigneArc> Generer(DonneesArc d, DateOnly aujourdhui, string? chapitre = null)
    {
        var variables = Variables(d.Dossier, d.Elements, d.Norme, aujourdhui);
        var resultat = new List<LigneArc>();
        foreach (var c in Chapitres.Where(c => chapitre is null || c == chapitre))
            resultat.AddRange(Chapitre(d, c, variables));
        return resultat;
    }

    // Un chapitre : chapitre 3 avec ses lignes E répétées par élément (brochure / liasse, comme le texte libre) ; dans les autres
    // chapitres, toutes les lignes sont des lignes normales (le RPG n'y regarde pas ARTLIG)
    internal static List<LigneArc> Chapitre(DonneesArc d, string chapitre, Dictionary<string, VariableTexte> variables)
    {
        var (lignes, type) = Canevas(d, chapitre);
        if (chapitre != "3") lignes = [.. lignes.Select(l => l with { TypeLigne = "" })];
        return [.. PropositionTexteLibre.Decoder(lignes, chapitre == "3" ? type : "", variables, d.Elements, d.Norme)
            .Select(l => new LigneArc(l.Texte, l.Gras, chapitre))];
    }

    // R4 (CANEVA) : en-tête ARC010F (type de produit, catégorie, sous-catégorie) → (…, —) → (type, —, —) → (—, catégorie, —) →
    // (—, —, —), dans la langue du client puis en français (le RPG ne cherchait que dans la langue du client) ; lignes ARC015F de la
    // clé trouvée. Sans en-tête : lignes trouvées par la même recherche (Noyau), sans type.
    internal static (List<LigneCanevas> Lignes, string Type) Canevas(DonneesArc d, string chapitre)
    {
        var x = d.Dossier;
        (string, string, string)[] cles =
            [(x.TypeProduit, x.Categorie, x.SousCategorie), (x.TypeProduit, x.Categorie, ""), (x.TypeProduit, "", ""), ("", x.Categorie, ""), ("", "", "")];
        foreach (var langue in x.Langue == "" ? [""] : new[] { x.Langue, "" })
            foreach (var (t, c, s) in cles)
                if (d.Entetes.FirstOrDefault(e => e.Chapitre == chapitre && e.Langue == langue && e.TypeProduit == t && e.Categorie == c
                                                  && e.SousCategorie == s) is { } entete)
                    return ([.. d.Lignes.Where(l => l.Chapitre == chapitre && l.Langue == langue && l.TypeProduit == t && l.Categorie == c
                                                    && l.SousCategorie == s).OrderBy(l => l.Numero)], entete.Type);
        return ([.. CanevasTexte.Rechercher(d.Lignes, x.TypeProduit, x.Categorie, x.SousCategorie, x.Langue, chapitre).OrderBy(l => l.Numero)], "");
    }

    // ------------------------------------------------------------------
    // Variables : celles du texte libre (SPZONE de DOS596) et celles propres à ARC100
    // ------------------------------------------------------------------
    public static Dictionary<string, VariableTexte> Variables(DossierTexte d, IReadOnlyList<ElementTexte> elements, NormeTexte? norme, DateOnly aujourdhui)
    {
        VariableTexte A(string zone, int longueur) => new(Coupe(zone, 50), longueur, Ajustement.Alpha);
        VariableTexte B(string zone, int longueur) => new(zone, longueur, Ajustement.Beta);
        VariableTexte N(string zone, int longueur) => new(zone, longueur);

        var v = PropositionTexteLibre.Variables(d, aujourdhui);
        v["CRFF"] = A(Coupe(d.ReferenceFournisseurClient, 15), 15);
        v["3CF"] = B(PropositionTexteLibre.Edition4(d.TroisiemeCote, 6, 2), 7);
        v["ELA"] = B(PropositionTexteLibre.Edition4(d.LargeurAPlat, 6, 2), 7);
        v["EHA"] = B(PropositionTexteLibre.Edition4(d.HauteurAPlat, 6, 2), 7);
        v["ETQC"] = N(d.Cartons ? "uc" : "ex", 2);
        v["ETQL"] = N(d.Cartons ? "cartons" : "exemplaires", 11);
        if (d.Cartons)
        {
            // R12 : vente en cartons de CCEMBP
            v["ECUV"] = N("UC", 2);
            v["ELUV"] = A("Cartons", 10);
            v["EQTE"] = B(PropositionTexteLibre.EditionZ(QuantiteCartons(d), 8), 8);
            v["EPXU"] = B(PropositionTexteLibre.Edition4(PrixCarton(d), 9, 2), 10);
        }
        if (norme is { Renseignee: true } n) v["ENOR"] = A(n.Mentions.Count > 0 ? Coupe(n.Mentions[0], 40) : "", 40);
        // Hors lignes d'élément : format ouvert du dossier (SPCRE l. 1845-1866)
        var (largeur, hauteur) = FormatOuvert(d, elements);
        v["DLO"] = B(PropositionTexteLibre.Edition4(largeur, 6, 2), 7);
        v["DHO"] = B(PropositionTexteLibre.Edition4(hauteur, 6, 2), 7);
        return v;
    }

    // Quantité en cartons : CCQTEC / CCEMBP (division entière ; sans emballage, la quantité)
    public static long QuantiteCartons(DossierTexte d) => d.Emballage > 0 ? d.Quantite / d.Emballage : d.Quantite;

    // Prix d'un carton : PU × CCEMBP / diviseur de l'unité (sauf sans diviseur ou « Le tout »), arrondi au centime (DIV(H)) ; prix
    // dans la monnaie de la commande (le RPG prenait CCPXVE même pour une commande en devise)
    public static decimal PrixCarton(DossierTexte d)
    {
        var pu = PrixDansLaMonnaie(d) ? d.PrixSociete : d.PrixDevise;
        var prix = pu * d.Emballage;
        return d.DiviseurUnite is 0 or PropositionTexteLibre.TnumLeTout ? prix : Math.Round(prix / d.DiviseurUnite, 2, MidpointRounding.AwayFromZero);
    }

    // Format ouvert : CCLRFA / CCHAFA ; à 0, celui du 1er élément (F3LRFA / F3HAFA s'ils sont renseignés, sinon F3LRFO / F3HAFO).
    // Le calcul depuis le pli (SPFMOU, coefficients AA0001) n'est pas repris.
    public static (decimal Largeur, decimal Hauteur) FormatOuvert(DossierTexte d, IReadOnlyList<ElementTexte> elements)
    {
        if (d.LargeurAPlat != 0) return (d.LargeurAPlat, d.HauteurAPlat);
        if (elements.Count == 0) return (0, 0);
        var e = elements[0];
        return e.LargeurAPlat > 0 && e.HauteurAPlat > 0 ? (e.LargeurAPlat, e.HauteurAPlat) : (e.LargeurOuvert, e.HauteurOuvert);
    }

    // Même choix que le texte libre (prix société si la monnaie de la commande est celle de la société)
    private static bool PrixDansLaMonnaie(DossierTexte d) => PropositionTexteLibre.PrixSociete(d);

    // ------------------------------------------------------------------
    // R13 : confirmation des prix
    // ------------------------------------------------------------------
    // Prix affichés : monnaie de la commande (SPCHA2)
    public static PrixArc Prix(DossierTexte d) => PrixDansLaMonnaie(d)
        ? new PrixArc(d.Quantite, d.Unite, d.PrixSociete, d.PrixMilleSociete)
        : new PrixArc(d.Quantite, d.Unite, d.PrixDevise, d.PrixMilleDevise);

    public static string EmpreintePrix(DossierTexte d) => string.Join("|", d.Quantite.ToString(Inv), d.Unite, d.PrixSociete.ToString("0.00", Inv),
        d.PrixDevise.ToString("0.00", Inv), d.PrixMilleSociete.ToString("0.00", Inv), d.PrixMilleDevise.ToString("0.00", Inv));

    public static string LibelleMonnaie(string monnaie) => monnaie switch { "E" => "euros", "F" => "francs", _ => monnaie };

    // Quantité, prix unitaire et unité obligatoires (l'existence de l'unité dans la table UV est contrôlée dans la transaction)
    public static PrixArc ControlerPrix(PrixArc p)
    {
        if (p.Quantite <= 0) throw new RegleMetierException("La quantité commandée est obligatoire.");
        if (p.Quantite > 99_999_999) throw new RegleMetierException("La quantité commandée a au plus 8 chiffres.");
        if (p.PrixUnitaire == 0) throw new RegleMetierException("Le prix unitaire est obligatoire.");
        if (p.PrixUnitaire < 0 || p.PrixSuivant < 0) throw new RegleMetierException("Les prix ne peuvent pas être négatifs.");
        if (p.PrixUnitaire >= 10_000_000 || p.PrixSuivant >= 10_000_000) throw new RegleMetierException("Les prix ont au plus 7 chiffres avant la virgule.");
        var unite = (p.Unite ?? "").Trim().ToUpperInvariant();
        if (unite == "") throw new RegleMetierException("L'unité de vente est obligatoire.");
        if (unite.Length > 2) throw new RegleMetierException("L'unité de vente a 2 caractères.");
        return new PrixArc(p.Quantite, unite, Math.Round(p.PrixUnitaire, 2, MidpointRounding.AwayFromZero),
            Math.Round(p.PrixSuivant, 2, MidpointRounding.AwayFromZero));
    }

    // Lignes d'un chapitre remplacées par d'autres, à la place de la première (F10, F14, reprise R3) ; chapitre absent : avant le
    // premier chapitre qui le suit (ordre 1 à 5), sinon à la fin
    public static List<LigneArc> RemplacerChapitre(IReadOnlyList<LigneArc> lignes, string chapitre, IReadOnlyList<LigneArc> nouvelles)
    {
        var resultat = lignes.ToList();
        var position = resultat.FindIndex(l => l.Chapitre == chapitre);
        if (position < 0)
        {
            var rang = Array.IndexOf(Chapitres, chapitre);
            position = resultat.FindIndex(l => Array.IndexOf(Chapitres, l.Chapitre) > rang);
            if (position < 0) position = resultat.Count;
        }
        else resultat.RemoveAll(l => l.Chapitre == chapitre);
        resultat.InsertRange(Math.Min(position, resultat.Count), nouvelles.Select(l => l with { Chapitre = chapitre }));
        return resultat;
    }

    // ------------------------------------------------------------------
    // Enregistrement
    // ------------------------------------------------------------------
    // Lignes coupées à 74 caractères (une ligne trop longue est redécoupée en gardant son chapitre), lignes vides de la fin retirées
    public static List<LigneArc> Normaliser(IReadOnlyList<LigneArc> lignes)
    {
        var resultat = new List<LigneArc>();
        foreach (var l in lignes)
            foreach (var morceau in TexteLibreDossierService.Decouper((l.Texte ?? "").Replace("\t", " ").TrimEnd()))
                resultat.Add(new LigneArc(morceau, l.Gras, Coupe((l.Chapitre ?? "").Trim(), 1)));
        while (resultat.Count > 0 && resultat[^1].Texte == "") resultat.RemoveAt(resultat.Count - 1);
        return resultat;
    }

    // Empreinte du texte enregistré (ARC100F présent ou non, lignes) : concurrence optimiste
    public static string Empreinte(bool existe, IEnumerable<LigneArc> lignes) =>
        (existe ? "1" : "0") + "\n" + string.Join("\n", lignes.Select(l => (l.Gras ? "*" : " ") + l.Chapitre.PadRight(1) + l.Texte));

    // R18 : destinataire, expéditeur et objet obligatoires pour un envoi ; longueurs d'ARC100F (50, 50, 100)
    public static EnvoiArc ControlerEnvoi(EnvoiArc e, bool obligatoire)
    {
        var propre = new EnvoiArc((e.Destinataire ?? "").Trim(), (e.Copie ?? "").Trim(), (e.Expediteur ?? "").Trim(), (e.Objet ?? "").Trim(),
            e.CopieRepresentant);
        if (obligatoire && propre.Destinataire == "") throw new RegleMetierException("L'adresse du destinataire est obligatoire.");
        if (obligatoire && propre.Expediteur == "") throw new RegleMetierException("L'adresse de l'expéditeur est obligatoire.");
        if (obligatoire && propre.Objet == "") throw new RegleMetierException("L'objet du message est obligatoire.");
        if (propre.Destinataire.Length > 50) throw new RegleMetierException("L'adresse du destinataire a au plus 50 caractères.");
        if (propre.Expediteur.Length > 50) throw new RegleMetierException("L'adresse de l'expéditeur a au plus 50 caractères.");
        if (propre.Objet.Length > 100) throw new RegleMetierException("L'objet du message a au plus 100 caractères.");
        foreach (var a in Adresses(propre.Destinataire).Concat(Adresses(propre.Copie)).Concat(Adresses(propre.Expediteur)))
            if (!a.Contains('@')) throw new RegleMetierException($"« {a} » n'est pas une adresse e-mail.");
        return propre;
    }

    public static IReadOnlyList<string> Adresses(string texte) =>
        [.. (texte ?? "").Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase)];

    // ------------------------------------------------------------------
    // Envoi par e-mail (SPVAL, ARC106)
    // ------------------------------------------------------------------
    public static EnvoiArc EnvoiParDefaut(DossierTexte d, IReadOnlyList<ContactEnvoi> contacts, string emailSociete, string raisonSociale,
        bool copieRepresentant) =>
        new(Destinataire(contacts, d.EmailClient, d.EmailInterlocuteur), "",
            d.EmailRepresentant.Trim() != "" ? d.EmailRepresentant.Trim() : emailSociete.Trim(),
            Objet(raisonSociale, d.Numero, d.Cle, d.Designation1), copieRepresentant);

    // 1er contact ARC par défaut (CNARCD), sinon e-mail du client, remplacé par celui de l'interlocuteur du dossier s'il est renseigné
    public static string Destinataire(IReadOnlyList<ContactEnvoi> contacts, string emailClient, string emailInterlocuteur)
    {
        if (contacts.FirstOrDefault(c => c.ParDefaut && c.Email.Trim() != "") is { } c) return c.Email.Trim();
        return emailInterlocuteur.Trim() != "" ? emailInterlocuteur.Trim() : emailClient.Trim();
    }

    // « <raison sociale> : Accusé de Réception de Commande <n°><clé> <désignation> » (n° sans zéros de tête, comme le RPG)
    public static string Objet(string raisonSociale, int numero, string cle, string designation)
    {
        var objet = $"{raisonSociale.Trim()} : Accusé de Réception de Commande {numero.ToString(Inv)}{cle.Trim()} {designation.Trim()}".Trim();
        return objet.Length > 100 ? objet[..100].TrimEnd() : objet;
    }

    // Texte du message : canevas du chapitre A (variables décodées : ARC106 les laissait brutes), sinon un texte d'accompagnement
    public static string TexteMessage(DonneesArc d, DateOnly aujourdhui)
    {
        var (lignes, _) = Canevas(d, ChapitreMessage);
        var texte = PropositionTexteLibre.Decoder([.. lignes.Select(l => l with { TypeLigne = "" })], "", Variables(d.Dossier, d.Elements, d.Norme, aujourdhui),
            d.Elements, d.Norme).Select(l => l.Texte.TrimEnd()).ToList();
        while (texte.Count > 0 && texte[^1] == "") texte.RemoveAt(texte.Count - 1);
        return texte.Count > 0 ? string.Join("\n", texte) : TexteParDefaut;
    }

    public const string TexteParDefaut = "Veuillez trouver ci-joint notre accusé de réception de commande.\n\n" +
        "Nous restons à votre entière disposition pour tout renseignement complémentaire.\n\nLe service commercial";

    private static string Coupe(string s, int taille) => s.Length > taille ? s[..taille] : s;
}
