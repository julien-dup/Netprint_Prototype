using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;
using NetPrint.Noyau.Droits;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Saisie d'un devis existant (lots S3a, S4a) : ouverture (société de la session, restriction représentant, verrou
// PRTLCK), puis une session par page qui garde le devis en mémoire, ses valeurs d'origine, les boîtes saisies à la
// main et le dernier calcul ; enregistrement par UPDATE ciblé (EnregistrementDevisDb2) et libération du verrou.
// =====================================================================
internal sealed class SaisieDevisService(
    ChargementDevisDb2 chargement, ReferentielsDevis referentiels,
    ComplementsDevisDb2 complements, EnregistrementDevisDb2 enregistrement,
    CreationDevisDb2 creation, IUtilisateurCourant utilisateur, SaisiesDevisOuvertes saisiesOuvertes,
    OutilsDevisDb2 outils, DroitsDevis droits, IDroits droitsUniques) : ISaisieDevis
{
    // null si le devis n'existe pas ou n'est pas accessible à l'utilisateur ; AccesRefuseException (message à afficher) sans
    // le droit de modifier ou de créer ; InvalidOperationException (message à afficher) si la nouvelle version est impossible.
    // Nouvelle version et copie : saisie PROVISOIRE du devis source, rien n'est créé avant l'enregistrement (comme DEV100 : n° provisoire, écriture dans SPSOR).
    // Lot S5i : destination de la copie (null : même tiers)
    // forcer : modification d'un devis passé en commande (CFORCE = 'O' de DEV100 ; retour de Dennis du 24/11, ouvert à tous
    // les utilisateurs, après confirmation dans la page) ; sans effet sur un devis qui n'est pas en commande
    public async Task<SessionSaisieDevis?> OuvrirAsync(CleDevis cle, ModeSaisie mode = ModeSaisie.Modifier, DestinationCopie? destination = null,
        bool forcer = false, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        // Recette du 27/11 : droits des devis (modification d'un devis ; création pour une copie, une version, une hypothèse…)
        if (mode is ModeSaisie.Modifier or ModeSaisie.Reactualisation)
            await droitsUniques.ExigerAsync(DroitsDevisCatalogue.Modifier, DroitsDevis.Message("de modifier les devis"), ct);
        else
            await droitsUniques.ExigerAsync(DroitsDevisCatalogue.Creer, DroitsDevis.Message("de créer des devis"), ct);
        var e = await complements.LireEnteteAsync(u.Societe, cle, ct);
        if (e is null) return null;
        var impose = await droits.RepresentantImposeAsync(ct);
        if (impose is not null && e.Representant != impose) return null;

        // Devis en commande (DETAG = '*') : simulation seulement, comme DEV100 ; pas de verrou
        var (enCommande, livraisons) = await enregistrement.LireEtatAsync(u.Societe, cle, ct);
        // Modification forcée (CFORCE de DEV100) : seulement la modification du devis ; version, hypothèse et réactualisation
        // restent refusées comme dans DEV100 sans forçage. Le devis reste marqué « passé en commande » (DETAG inchangé).
        var force = forcer && enCommande && mode == ModeSaisie.Modifier;
        if (force) enCommande = false;
        int? versionPrevue = null;
        if (mode == ModeSaisie.NouvelleVersion)
        {
            if (enCommande)
                throw new InvalidOperationException($"Le devis {cle.Libelle} est passé en commande : pas de nouvelle version. Utilisez Copier.");
            versionPrevue = await creation.ProchaineVersionAsync(u.Societe, cle, ct)
                ?? throw new InvalidOperationException($"Les 9 versions du devis {cle.Numero:00000} existent déjà.");
        }
        // Nouvelle hypothèse (SPCHHY, lot S3b-3) : refusée si le devis est en commande ou si l'hypothèse 9 existe
        int? hypothesePrevue = null;
        if (mode == ModeSaisie.Hypothese)
        {
            if (enCommande)
                throw new InvalidOperationException($"Le devis {cle.Libelle} est passé en commande : pas de nouvelle hypothèse. Utilisez Copier.");
            hypothesePrevue = await creation.ProchaineHypotheseAsync(u.Societe, cle, ct)
                ?? throw new InvalidOperationException($"Les 9 hypothèses de la version {cle.Version} du devis {cle.Numero:00000} existent déjà.");
        }
        // Lot S5b : réactualisation (option 7, *IN29) refusée si le devis est en commande (DEV100, sauf forçage) ;
        // renouvellement (SPRNVL, *IN28) : seulement pour un devis passé en commande (dossier AB001)
        if (mode == ModeSaisie.Reactualisation && enCommande)
            throw new InvalidOperationException($"Le devis {cle.Libelle} est passé en commande : pas de réactualisation. Utilisez Renouveler.");
        DossierCommande? dossier = null;
        if (mode == ModeSaisie.Renouvellement)
            dossier = await creation.DossierAsync(u.Societe, cle, ct)
                ?? throw new InvalidOperationException($"Le devis {cle.Libelle} n'est pas passé en commande (aucun dossier) : pas de renouvellement. Utilisez Copier.");

        // Verrou d'abord, puis empreinte AVANT le chargement : une modification faite entre les deux sera détectée
        // à l'enregistrement (contrôle optimiste), jamais écrasée.
        // Nouvelle version, copie : le devis source n'est pas modifié, pas de verrou (DEV100 le lit sans le bloquer)
        // Lot S5b : la réactualisation modifie le devis lui-même : verrou comme la modification
        string? detenteur = enCommande || mode is not (ModeSaisie.Modifier or ModeSaisie.Reactualisation)
            ? "" : await enregistrement.PoserVerrouAsync(u.Societe, cle, u.Profil, ct);
        // PRTLCK est posé par profil : un 2e onglet du même profil le trouverait « déjà détenu ». Une seule saisie ouverte
        // dans l'application détient le verrou ; les autres simulent (la fermeture de l'une ne libère pas celui de l'autre).
        // Limites : après une coupure du navigateur, la saisie perdue garde le verrou jusqu'à la fin de son circuit
        // (quelques minutes) ; le registre est propre à une instance de l'application
        var jeton = new object();
        var cleVerrou = EnregistrementDevisDb2.CleVerrou(u.Societe, cle);
        if (detenteur is null && !saisiesOuvertes.Prendre(cleVerrou, jeton)) detenteur = $"{u.Profil.Trim()} (vous, dans une autre fenêtre)";
        try
        {
            var empreinte = await enregistrement.LireEmpreinteAsync(u.Societe, cle, ct);
            var referentiel = await referentiels.ObtenirAsync(u.Societe, ct);
            var charge = await Task.Run(() => chargement.Charger(u.Societe, cle, referentiel), ct);
            // Copie, SOP13 = 2 ou 3 : fabricant = initiales du profil (AI00F), comme l'écran 0 de DEV100
            var fabricantProfil = mode is ModeSaisie.Copie or ModeSaisie.Renouvellement && referentiel.Sop13 is "2" or "3"
                ? await Task.Run(() => chargement.InitialesProfil(u.Profil), ct) : null;
            if (charge is null)
            {
                if (detenteur is null)
                {
                    await enregistrement.LibererVerrouAsync(u.Societe, cle, u.Profil, ct);
                    saisiesOuvertes.Rendre(cleVerrou, jeton);
                }
                return null;
            }
            var estClient = e.Rcli != 0;
            var entete = new EnteteComplement(cle, estClient,
                estClient ? $"{e.Rgen} {e.Rcli}" : e.Rprosp.ToString(),
                estClient ? e.Cnom : e.Drs,
                e.Dedes1, e.Dedes2);
            // Lot S5i : copie (SPCHCO, FCHCO, écran 0) : destination (même tiers par défaut, autre client, prospect, devis
            // type) contrôlée comme l'écran 0 ; clés du tiers et conditions de livraison (type de produit, puis fiche du
            // client) ; interlocuteurs, fiche et adresses du destinataire ; taux du pied de SPRECA pour ce tiers
            DestinationCopie? cible = null;
            TiersCreation? tiersCopie = null;
            var autreTiers = false;
            if (mode == ModeSaisie.Copie)
            {
                var dc = charge.Devis;
                var meme = new DestinationCopie(cle.TypeCout, dc.CollectifClient, dc.ClientId, dc.ProspectId).Normalisee();
                cible = destination?.Normalisee() ?? meme;
                autreTiers = cible != meme;
                var donneesCopie = await Task.Run(() => chargement.LireCreation(u.Societe, new DemandeCreation(cible.TypeCout, cible.General,
                    cible.Client, cible.Prospect, dc.Categorie?.Id ?? "", dc.souscategorie?.Id ?? "", DateTime.Today)), ct);
                if (autreTiers && CreationDevis.ErreurTiers(donneesCopie) is { } erreurCopie)
                    throw new InvalidOperationException($"Copie vers le {cible.Libelle} : {erreurCopie}");
                tiersCopie = donneesCopie.Tiers;
                CopieDevis.Appliquer(dc, cible,
                    !cible.DevisType && charge.DefautsTypeProduit is { } tpCopie ? CreationDevis.Livraison(donneesCopie, tpCopie) : null);
                var tiers = await Task.Run(() => chargement.LireTiers(u.Societe, cle with { TypeCout = cible.TypeCout }, dc), ct);
                charge = charge with
                {
                    Contacts = tiers.Contacts, DefautsClient = tiers.Defauts, AdressesDuClient = tiers.Adresses, RouteurClient = tiers.Adresses.Routeur,
                };
                if (cible.DevisType) fabricantProfil = await Task.Run(() => chargement.InitialesProfil(u.Profil), ct) ?? "";
                if (autreTiers)
                    entete = new EnteteComplement(cle, !cible.DevisType && !cible.EstProspect,
                        cible.DevisType ? "Devis type" : cible.EstProspect ? cible.Prospect.ToString() : $"{cible.General} {cible.Client}",
                        tiersCopie?.Nom ?? "", e.Dedes1, e.Dedes2);
            }
            // Lot S5i (AB0019R2) : renouvellement : événements du dossier de commande renouvelé
            List<EvenementDossier> evenements = dossier is null ? [] : await Task.Run(() => chargement.LireEvenementsDossier(u.Societe, dossier.Dossier, dossier.Cle), ct);
            var session = new SessionSaisieDevis(cle, entete, charge, referentiel, mode, fabricantProfil, impose, cible, autreTiers)
            {
                Societe = u.Societe, Profil = u.Profil, Empreinte = empreinte,
                VerrouDetenu = detenteur is null, DetenteurVerrou = detenteur is "" ? null : detenteur, JetonVerrou = jeton,
                VersionPrevue = versionPrevue, HypothesePrevue = hypothesePrevue,
                Prospect = cible is not null ? cible.Prospect : estClient ? 0 : e.Rprosp,
                TiersCreation = tiersCopie, EvenementsDossier = evenements,
                EnCommande = mode == ModeSaisie.Modifier && enCommande,
                ModificationForcee = force,
                DossierRenouvele = dossier,
                SansLivraison = mode == ModeSaisie.Modifier && cle.TypeCout == "C" && livraisons == 0,
            };
            // Lot S3c-7 : papiers des sortes des éléments, pour l'imposition
            foreach (var (so, ss) in session.SortesPapier)
                session.NoterPapiers(so, ss, await Task.Run(() => chargement.LirePapiers(u.Societe, so, ss), ct));
            // Lot S5b : copie, renouvellement, réactualisation : prix des papiers codés relus (SPRPAP, TFP à '0')
            if (mode is ModeSaisie.Copie or ModeSaisie.Renouvellement or ModeSaisie.Reactualisation)
            {
                var codes = session.CodesPapier;
                session.ActualiserPrixPapier(await Task.Run(() => chargement.LirePapiersParCode(u.Societe, codes), ct));
            }
            // N° d'étude : contrôlé comme DEV100 (2500), même s'il n'est pas modifié
            if (charge.Devis.etude != 0)
            {
                var n = charge.Devis.etude;
                session.NoterEtude(n, await Task.Run(() => chargement.LireEtude(u.Societe, n), ct));
            }
            return session;
        }
        catch
        {
            if (detenteur is null)
            {
                try { await enregistrement.LibererVerrouAsync(u.Societe, cle, u.Profil, CancellationToken.None); }
                finally { saisiesOuvertes.Rendre(cleVerrou, jeton); }
            }
            throw;
        }
    }

    // ---------- Création d'un devis (lot S5a) ----------

    // Écran 0 de DEV100 (SPCLI, SPCAT, SPPROD) : erreurs bloquantes et avertissements (qualité 2 du client ou du prospect)
    public async Task<(IReadOnlyList<string> Erreurs, IReadOnlyList<string> Avertissements)> ControlerCreationAsync(DemandeCreation d,
        CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!(await droits.LireAsync(u.Profil, ct)).Creation)   // recette du 27/11 : droit devis.creer
            return (new List<string> { DroitsDevis.Message("de créer des devis") }, new List<string>());
        // Lot S5b : fiche modèle : catégorie et sous-catégorie du modèle, client obligatoire
        if (d.Modele != 0)
        {
            var m = await Task.Run(() => chargement.LireModele(u.Societe, d.Modele), ct);
            if (CreationModele.Controler(m, d.Modele, d) is { } erreurModele) return (new List<string> { erreurModele }, new List<string>());
            d = CreationModele.Demande(d, m!);
        }
        var donnees = await Task.Run(() => chargement.LireCreation(u.Societe, d), ct);
        var (erreurs, avertissements) = CreationDevis.Controler(donnees);
        return (erreurs, avertissements);
    }

    // SPCRED : saisie PROVISOIRE d'un nouveau devis (clé provisoire 0/0/0, qui n'existe pas) ; le n° est pris et le devis
    // créé à l'enregistrement, comme la copie. InvalidOperationException (message à afficher) si l'écran 0 est refusé,
    // AccesRefuseException sans le droit de créer.
    public async Task<SessionSaisieDevis> OuvrirCreationAsync(DemandeCreation d, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await droitsUniques.ExigerAsync(DroitsDevisCatalogue.Creer, DroitsDevis.Message("de créer des devis"), ct);   // recette du 27/11
        // Lot S5b : création depuis une fiche modèle (SPCREmod)
        ModeleDevis? modele = null;
        if (d.Modele != 0)
        {
            modele = await Task.Run(() => chargement.LireModele(u.Societe, d.Modele), ct);
            if (CreationModele.Controler(modele, d.Modele, d) is { } erreurModele) throw new InvalidOperationException(erreurModele);
            d = CreationModele.Demande(d, modele!);
        }
        var donnees = await Task.Run(() => chargement.LireCreation(u.Societe, d), ct);
        if (CreationDevis.Controler(donnees).Erreurs.FirstOrDefault() is { } erreur) throw new InvalidOperationException(erreur);
        var referentiel = await referentiels.ObtenirAsync(u.Societe, ct);
        var cle = new CleDevis(0, 0, 0, d.TypeCout);
        var valeurs = CreationDevis.Entete(donnees, d.Categorie.Trim().ToUpperInvariant(), d.SousCategorie.Trim().ToUpperInvariant(),
            d.Date, u.Profil);
        if (modele is not null)
            foreach (var (colonne, valeur) in CreationModele.Entete(modele)) valeurs[colonne] = valeur;
        // Lot S5c : chemin de façonnage de l'écran 0 (EECHEF → DECHEF)
        if (d.CheminFaconnage.Trim() != "") valeurs["DECHEF"] = d.CheminFaconnage.Trim().ToUpperInvariant();
        var charge = await Task.Run(() => chargement.Charger(u.Societe, cle, referentiel, valeurs), ct)
            ?? throw new InvalidOperationException("Le nouveau devis n'a pas pu être préparé.");
        // Lot S5d : coefficients prix de la catégorie (DEV042, sinon « ** »), comme CreationDevisDb2 à l'enregistrement
        charge = charge with { CoefficientsPrix = await Task.Run(() => chargement.LireCoefficientsCategorie(u.Societe, d.Categorie), ct) };
        if (charge.ElementVierge is null) throw new InvalidOperationException("Paramètres du type de produit non trouvés (46)");
        // SOP13 = 2 ou 3 : fabricant = initiales du profil (AI00F), comme l'écran 0 de DEV100
        string? fabricantProfil = referentiel.Sop13 is "2" or "3" ? await Task.Run(() => chargement.InitialesProfil(u.Profil), ct) : null;
        var prospect = donnees.EstProspect;
        var entete = new EnteteComplement(cle, !prospect,
            donnees.DevisType ? "Devis type" : prospect ? d.Prospect.ToString() : $"{d.General} {d.Client}",
            donnees.Tiers?.Nom ?? "", "", "");
        // Lot S5c : profil limité à son représentant (B000F.ILIMIT) : représentant imposé
        var impose = await droits.RepresentantImposeAsync(ct);
        var session = new SessionSaisieDevis(cle, entete, charge, referentiel, ModeSaisie.Creation, fabricantProfil, impose)
        {
            Societe = u.Societe, Profil = u.Profil, Prospect = prospect ? d.Prospect : 0,
            TiersCreation = donnees.Tiers, ValeursCreation = valeurs,
        };
        foreach (var (so, ss) in session.SortesPapier)
            session.NoterPapiers(so, ss, await Task.Run(() => chargement.LirePapiers(u.Societe, so, ss), ct));
        if (modele is not null)
        {
            // Papiers des sortes du modèle (imposition) et fiches papier des codes (prix, SPRPAP), puis les éléments
            foreach (var (so, ss) in modele.Elements.Select(x => (x.Sorte.Trim().ToUpperInvariant(), x.SousSorte.Trim().ToUpperInvariant()))
                         .Where(x => x.Item1 is not ("" or "*")).Distinct())
                session.NoterPapiers(so, ss, await Task.Run(() => chargement.LirePapiers(u.Societe, so, ss), ct));
            var codes = modele.Elements.Select(x => x.Papier).Where(x => x is > 0 and not EtatPapier.NonCode).ToList();
            var fiches = await Task.Run(() => chargement.LirePapiersParCode(u.Societe, codes), ct);
            session.AppliquerModele(modele, fiches);
        }
        return session;
    }

    // Changement du n° d'étude (lot S3b-2) : lecture de l'étude (ETU010E) pour le contrôle 2500
    public async Task ChangerEtudeAsync(SessionSaisieDevis s, int etude)
    {
        if (etude != 0 && !s.EtudeLue(etude)) s.NoterEtude(etude, await Task.Run(() => chargement.LireEtude(s.Societe, etude)));
        s.Devis.etude = etude;
        s.EnteteChange();
    }

    // Fichier papier d'une sorte / sous-sorte (fenêtre du papier, lot S3c-1)
    // Lot S3c-7 : gardé dans la session pour l'imposition (recherche du papier le plus adéquat, SPRCPA)
    public async Task<List<PapierCatalogue>> PapiersAsync(SessionSaisieDevis s, string sorte, string sousSorte)
    {
        var liste = await Task.Run(() => chargement.LirePapiers(s.Societe, sorte, sousSorte));
        s.NoterPapiers(sorte, sousSorte, liste);
        return liste;
    }

    // Recette du 18/11 : papier saisi par son code ; la liste de sa sorte / sous-sorte est notée comme par la fenêtre du papier
    // (imposition : recherche du papier le plus adéquat)
    public async Task<PapierCatalogue?> PapierParCodeAsync(SessionSaisieDevis s, int code)
    {
        if (code <= 0) return null;
        var papier = await Task.Run(() => chargement.LirePapier(s.Societe, code));
        if (papier is not null) await PapiersAsync(s, papier.Sorte, papier.SousSorte);
        return papier;
    }

    // Recette du 27/11 : outil de l'élément contrôlé comme DEV100 (FCTR40 : TPTOUT du type de produit, FOU001P / FOU005P, FDD010)
    public async Task<string?> SaisirOutilAsync(SessionSaisieDevis s, ElementDevis e, int rang, int outil)
    {
        if (outil < 0 || outil > 999_999) return "Le n° d'outil doit être compris entre 0 et 999999.";
        if (ControlerFormeUnique(s.ControleOutil, rang, outil, s.Outil(e, 0), s.Outil(e, 1), s.Outil(e, 2)) is { } formeUnique) return formeUnique;
        var machine = e.SansImpression ? "" : (e.machineImpression?.Id ?? "").Trim();
        var code = await outils.ControlerAsync(s.Societe, s.ControleOutil, outil, machine, supplementaire: rang > 0, default);
        if (OutilsDevisDb2.Message(code) is { } message) return message;
        s.SaisirOutil(e, rang, outil);
        return null;
    }

    // Alignement du 01/12 avec les éléments du dossier (règle de David du 14/11, 9061) : avec une forme de découpe (contrôle « 2 »,
    // forme autre que 999999), un élément n'a qu'une forme : pas d'outil supplémentaire. Contrôlé seulement à la saisie d'un outil :
    // un devis existant qui a déjà une forme et des outils supplémentaires reste enregistrable
    internal static string? ControlerFormeUnique(string controleOutil, int rang, int outil, int forme, int supplementaire1, int supplementaire2)
    {
        if (controleOutil != "2" || outil == 0) return null;
        if (rang > 0 && forme is > 0 and not 999_999)
            return "Pas d'outil supplémentaire avec une forme de découpe : un élément n'a qu'une forme (9061).";
        if (rang == 0 && outil != 999_999 && (supplementaire1 != 0 || supplementaire2 != 0))
            return "Retirez d'abord les outils supplémentaires : avec une forme de découpe, un élément n'a qu'une forme (9061).";
        return null;
    }

    // Abandon de la saisie (retour, fermeture de la page ou du circuit) : libère le verrou s'il est détenu
    public async Task LibererAsync(SessionSaisieDevis s)
    {
        if (!s.VerrouDetenu) return;
        // La ligne PRTLCK d'abord, la place dans le registre ensuite (un autre onglet ne reprend qu'un verrou libéré)
        try { await enregistrement.LibererVerrouAsync(s.Societe, s.Cle, s.Profil, CancellationToken.None); }
        finally { RendreVerrou(s); }
    }

    private void RendreVerrou(SessionSaisieDevis s)
    {
        s.VerrouDetenu = false;
        saisiesOuvertes.Rendre(EnregistrementDevisDb2.CleVerrou(s.Societe, s.Cle), s.JetonVerrou);
    }

    // F5 de la fenêtre F14 (lot S5d) : coefficients DEV042 de la catégorie du devis, sinon « ** »
    public Task<CoefficientsPrix> CoefficientsCategorieAsync(SessionSaisieDevis s) =>
        Task.Run(() => chargement.LireCoefficientsCategorie(s.Societe, s.CategorieDevis));

    // Recherche F4 des articles des frais annexes (SPF010R), lots S3c-5 et S5e
    public Task<List<ArticleFrais>> ArticlesAsync(SessionSaisieDevis s, CriteresArticleFrais criteres) =>
        Task.Run(() => chargement.RechercherArticles(s.Societe, criteres));

    // Frais annexes (F18 de DEV100, lot S3c-3) : désignations des articles lues dans SPF010, contrôle Spctl19 ;
    // null si appliqués à la session, sinon le message
    public async Task<string?> AppliquerFraisAsync(SessionSaisieDevis s, IReadOnlyList<LigneFrais> lignes)
    {
        var codes = lignes.Select(x => x.Article.Trim().ToUpperInvariant()).Where(x => x != "").ToList();
        var designations = codes.Count == 0 ? new Dictionary<string, string>() : await Task.Run(() => chargement.LireArticles(s.Societe, codes));
        return s.AppliquerFrais(lignes, designations);
    }

    public async Task<IReadOnlyList<ChapitreCahierDesCharges>> CahierDesChargesAsync(SessionSaisieDevis s)
    {
        var (general, client, _) = s.TiersDevis;
        if (client == 0) return [];
        return await Task.Run(() => chargement.LireCahierDesCharges(s.Societe, general, client));
    }

    public async Task<IReadOnlyDictionary<string, string>> AteliersAsync(SessionSaisieDevis s) =>
        await Task.Run(() => chargement.LireAteliers(s.Societe));

    public async Task<IReadOnlyList<EtudeTrouvee>> EtudesAsync(SessionSaisieDevis s)
    {
        var (general, client, prospect) = s.TiersDevis;
        return await Task.Run(() => chargement.LireEtudes(s.Societe, general, client, prospect));
    }

    public Task<int?> NumeroProvisoireAsync(SessionSaisieDevis s) => creation.NumeroProvisoireAsync(s.Societe, s.TypeCoutCible);

    // Recette du 13/11 : désignation affichée dès la saisie du code (lecture exacte, comme la validation)
    public async Task<string?> DesignationArticleAsync(SessionSaisieDevis s, string code)
    {
        var c = code.Trim().ToUpperInvariant();
        if (c == "") return null;
        var designations = await Task.Run(() => chargement.LireArticles(s.Societe, [c]));
        return designations.GetValueOrDefault(c);
    }

    // null si le devis est enregistré, sinon le message à afficher (rien n'a été écrit)
    public async Task<string?> EnregistrerAsync(SessionSaisieDevis s, CancellationToken ct = default)
    {
        if (s.RaisonNonEnregistrable is { } raison) return raison;
        IssueEnregistrement issue;
        if (s.Mode is ModeSaisie.Modifier or ModeSaisie.Reactualisation)
            issue = await enregistrement.EnregistrerAsync(s.Societe, s.Cle, s.Profil, s.Empreinte, s.Ecriture(), ct);
        else
        {
            // Nouvelle version ou copie : création maintenant, avec les valeurs saisies, en une transaction
            try
            {
                (s.CleCreee, issue) = s.Mode == ModeSaisie.Creation
                    ? await creation.CreerNouveauAsync(s.Societe, s.Cle.TypeCout, s.ValeursCreation, s.Prospect, s.Ecriture(), ct)
                    : await creation.CreerAsync(s.Societe, s.Cle,
                    s.Mode switch
                    {
                        ModeSaisie.Copie => TypeCreation.Copie, ModeSaisie.Hypothese => TypeCreation.Hypothese,
                        ModeSaisie.Renouvellement => TypeCreation.Renouvellement, _ => TypeCreation.Version,
                    },
                    s.Profil, s.Prospect,
                    s.Empreinte, s.Ecriture(), ct, s.DossierRenouvele, s.Mode == ModeSaisie.Copie ? s.Destination : null);
            }
            catch (InvalidOperationException ex) { return ex.Message; }
        }
        switch (issue)
        {
            case IssueEnregistrement.Enregistre:
                if (s.VerrouDetenu) RendreVerrou(s);      // PRTLCK libéré par l'enregistrement
                s.EstEnregistre = true;
                return null;
            case IssueEnregistrement.VerrouPerdu:
                if (s.VerrouDetenu) RendreVerrou(s);
                return "Le verrou de saisie a été perdu (supprimé ou repris par un autre poste) : rien n'a été enregistré.";
            case IssueEnregistrement.ModifieAilleurs:
                return "Le devis a été modifié par ailleurs (sur un autre poste) depuis l'ouverture de la saisie : rien n'a été enregistré. Rouvrez le devis.";
            default:
                return "Une ligne du devis est introuvable dans la base : rien n'a été enregistré.";
        }
    }

    // Hypothèses automatiques (F20 de DEV100, lot S3b-3) : après l'enregistrement de l'hypothèse ouverte, une hypothèse par
    // quantité, recopiée de celle-ci (SPCHHY, option HA), recalculée et enregistrée sans écran (SPSOR). Les hypothèses
    // déjà créées sont gardées si une suivante échoue. Lot S5g : recalculCadences = « Avec recalcul des cadences » (pRecCad).
    public async Task<IReadOnlyList<ResultatHypotheseAuto>> CreerHypothesesAutoAsync(CleDevis source, IReadOnlyList<HypotheseAuto> hypotheses,
        bool recalculCadences = false, CancellationToken ct = default)
    {
        var resultats = new List<ResultatHypotheseAuto>();
        foreach (var h in hypotheses)
        {
            string? erreurHypothese;
            CleDevis? creee = null;
            try
            {
                var sh = await OuvrirAsync(source, ModeSaisie.Hypothese, ct: ct);
                if (sh is null) erreurHypothese = $"devis {source.Libelle} introuvable";
                else
                {
                    sh.RecalculCadencesHypotheses = recalculCadences;
                    erreurHypothese = sh.PreparerHypotheseAuto(h) ?? await EnregistrerAsync(sh, ct);
                    if (erreurHypothese is null) creee = sh.CleCreee;
                }
            }
            catch (InvalidOperationException ex) { erreurHypothese = ex.Message; }
            catch (RegleMetierException ex) { erreurHypothese = ex.Message; }   // droit de créer refusé (AccesRefuseException)
            catch (System.Data.Odbc.OdbcException ex)
            {
                // Le devis source est déjà enregistré : base indisponible, les hypothèses restantes ne sont pas tentées
                resultats.Add(new ResultatHypotheseAuto(h.Quantite, creee, ex.Message));
                break;
            }
            resultats.Add(new ResultatHypotheseAuto(h.Quantite, creee, erreurHypothese));
        }
        return resultats;
    }
}

internal sealed record ResultatHypotheseAuto(int Quantite, CleDevis? Cle, string? Erreur);

// Valeurs d'origine d'un élément (celles qu'on peut modifier : lot S3a ; machine et papier : lot S3c-1)
internal sealed record EtatElement(
    int Quantite, int ElementsIdentiques, int Poses, int Pages,
    int CouleursRecto, int CouleursVerso, int CouleursBascule, string VersoIdentique, int PlaquesDifferentes, int CouleursDifferentes,
    decimal LargeurFini, decimal HauteurFini, decimal Cote3Fini, decimal LargeurTirage, decimal HauteurTirage,
    decimal GacheVariable, int ToursGacheFixe, string Machine, EtatPapier Papier)
{
    public static EtatElement De(ElementDevis e) => new(
        e.Quantite, e.ElementsIdentiques, e.Poses, e.Pages,
        e.CouleursRecto, e.CouleursVerso, e.CouleursBascule, e.VersoIdentique ?? "", e.PlaquesDifferentes, e.CouleursDifferentes,
        e.formatFini?.Largeur ?? 0, e.formatFini?.Hauteur ?? 0, e.formatFini?.Cote3 ?? 0,
        e.formatTirage?.Largeur ?? 0, e.formatTirage?.Hauteur ?? 0,
        e.GacheVariable, e.ToursGacheFixe,
        e.SansImpression ? PapierMachineDevis.SansImpression : (e.machineImpression?.Id ?? "").Trim(), EtatPapier.De(e))
    {
        Imposition = ImpositionDevis.Zones(e),
        Outils = (e.codeOutil, e.codeOutil1, e.codeOutil2),
    };

    public ZonesImposition Imposition { get; init; } = new();   // lot S3c-7
    // Recette du 27/11 : outil et outils supplémentaires de l'élément (D6001C : DDNOUT, DDNOU1, DDNOU2)
    public (int Outil, int Supplementaire1, int Supplementaire2) Outils { get; init; }

    // Données lues par les précalculs (PRECALC) : leur modification les fait recalculer (indicateur *IN31 de DEV100)
    public bool PrecalculsAModifier(EtatElement autre) =>
        Poses != autre.Poses || Pages != autre.Pages || CouleursRecto != autre.CouleursRecto || CouleursVerso != autre.CouleursVerso
        || CouleursBascule != autre.CouleursBascule || VersoIdentique != autre.VersoIdentique
        || PlaquesDifferentes != autre.PlaquesDifferentes || CouleursDifferentes != autre.CouleursDifferentes
        || LargeurFini != autre.LargeurFini || HauteurFini != autre.HauteurFini || Cote3Fini != autre.Cote3Fini
        || LargeurTirage != autre.LargeurTirage || HauteurTirage != autre.HauteurTirage
        || Machine != autre.Machine || Papier.Grammage != autre.Papier.Grammage || Papier.Laize != autre.Papier.Laize
        || Papier.Hauteur != autre.Papier.Hauteur;
}

// Conditions de livraison du devis (écran 2 de DEV100, D5000F), lot S3b-1b.
// Production stockée (E2OPT2 / DEOPT2, méthode B) : frais de stockage de la 2e formule du pied (SPRECA) et contrôle 603.
internal sealed record EtatLivraison(string Enlevement, string TypePort, int Transporteur, int Lieux, string TypeAdresse,
    int Fractions, int Espacement, string Facturation, bool ProductionStockee = false)
{
    public static EtatLivraison De(Devis d) => new((d.enlevementAlivrer ?? "").Trim(), (d.typePort ?? "").Trim(), d.transporteur?.Id ?? 0,
        d.nombreLieuxLivraison, (d.DestinationFacturation ?? "").Trim(), d.FractionLivraisons, d.EspacementMois, (d.ModeFacturation ?? "").Trim(),
        d.productionStockee);

    // DEOPT2 est lue dans deux zones du modèle (productionStockee et Option2, lue par le pied) : les deux suivent
    public static void ChangerProductionStockee(Devis d, bool stockee)
    {
        d.productionStockee = stockee;
        d.Option2 = stockee ? "O" : "N";
    }

    public void Appliquer(Devis d)
    {
        d.enlevementAlivrer = Enlevement; d.typePort = TypePort;
        d.transporteur ??= new Transporteur();
        d.transporteur.Id = Transporteur;
        d.nombreLieuxLivraison = Lieux; d.DestinationFacturation = TypeAdresse;
        d.FractionLivraisons = Fractions; d.EspacementMois = Espacement; d.ModeFacturation = Facturation;
        ChangerProductionStockee(d, ProductionStockee);
    }
}

// Valeurs d'origine des boîtes d'une ligne
internal sealed record EtatLigne(decimal Nombre, decimal Temps, decimal Cadence, decimal Quantite, decimal Diviseur)
{
    public static EtatLigne De(LigneFabrication l) => new(l.Nombre, l.TempsUnitaire, l.Cadence, l.Quantite, l.Diviseur);

    public decimal Boite(char b) => b switch { 'N' => Nombre, 'T' => Temps, 'C' => Cadence, 'Q' => Quantite, _ => Diviseur };
}

// Saisie d'un devis existant, ou saisie provisoire d'une nouvelle version / d'une copie (créée à l'enregistrement)
// Lot S5b : Renouvellement (SPRNVL, option RN) ; Reactualisation (option 7 : le devis lui-même, prix et taux du jour)
internal enum ModeSaisie { Modifier, NouvelleVersion, Copie, Hypothese, Creation, Renouvellement, Reactualisation }

// Impression d'origine d'un élément dont la machine change (lot S3c-1) : machine, rubrique et lignes d'impression,
// détail des rubriques liées à la machine ; Restaurer = retour à l'origine (Annuler)
internal sealed class StructureImpression
{
    private MachineImpression? machine;
    private RubriqueImpression? rubrique;
    private List<LigneFabrication> impression = [];
    private List<(RubriqueChoisie Rubrique, LienRubriqueMachine? Lien, bool Lie, int Reduction, string? TypeReduction, List<LigneFabrication> Lignes)> rubriques = [];
    // Lot S3c-2 : étapes et rubriques choisies d'origine (rubriques ajoutées ou retirées)
    private List<(EtapeProcess Etape, List<RubriqueChoisie> Rubriques)> etapes = [];

    public IReadOnlySet<int> CodesRubriques { get; private init; } = new HashSet<int>();

    public static StructureImpression De(ElementDevis e) => new()
    {
        etapes = [.. e.EtapesProcess.Select(x => (x, x.RubriquesChoisies.ToList()))],
        CodesRubriques = RubriquesDevis.Choisies(e).Select(x => x.rubrique.Id).ToHashSet(),
        machine = e.machineImpression,
        rubrique = e.rubriqueImpression,
        impression = [.. e.LignesImpression],
        rubriques = [.. e.EtapesProcess.SelectMany(x => x.RubriquesChoisies)
            .Select(x => (x, x.lienMachineUtilise, x.LieMachine, x.ReductionCadence, x.typeReductionCadence, x.LignesFabrication.ToList()))],
    };

    public void Restaurer(ElementDevis e)
    {
        e.EtapesProcess.Clear();
        foreach (var (etape, rubs) in etapes)
        {
            etape.RubriquesChoisies.Clear();
            etape.RubriquesChoisies.AddRange(rubs);
            e.EtapesProcess.Add(etape);
        }
        e.machineImpression = machine;
        e.rubriqueImpression = rubrique;
        e.LignesImpression.Clear();
        e.LignesImpression.AddRange(impression);
        foreach (var (rub, lien, lie, reduction, type, lignes) in rubriques)
        {
            rub.lienMachineUtilise = lien;
            rub.LieMachine = lie;
            rub.ReductionCadence = reduction;
            rub.typeReductionCadence = type;
            rub.LignesFabrication.Clear();
            rub.LignesFabrication.AddRange(lignes);
        }
    }
}

internal sealed class SessionSaisieDevis
{
    private readonly ReferentielDevis referentiel;
    private readonly Dictionary<ElementDevis, EtatElement> origineElements = [];
    private readonly Dictionary<LigneFabrication, EtatLigne> origineLignes = [];
    private readonly Dictionary<RubriqueChoisie, decimal[]> origineReponses = [];
    private readonly Dictionary<(int Element, int Ligne), ValeursEnregistreesLigne> tauxEnregistres;
    private readonly HashSet<(LigneFabrication Ligne, char Boite)> boitesSaisies = [];
    private readonly int quantiteOrigine;
    private readonly List<LivraisonDevis> origineLivraisons;
    private readonly EtatLivraison origineEntete;
    private readonly EtatEntete sourceEnteteDevis;      // en-tête tel qu'enregistré (commission du pied, précalculs)
    private readonly EtatRecap origineRecap;           // récap : unité de vente, prix remis (lot S3b-3)
    private readonly EtatEntete origineEnteteDevis;     // valeurs de départ de la saisie (copie : valeurs par défaut du client)
    private readonly string[] origineTexteTechnique;    // texte technique D50002 de départ (recette du 27/11)
    private readonly Dictionary<int, EtudeDevis?> etudes = [];
    // Lot S3c-1 : éléments dont la machine a changé (lignes recréées) et leur impression d'origine (pour Annuler)
    private readonly Dictionary<ElementDevis, StructureImpression> origineStructures = [];
    // Lot S3c-4 : couleurs et données de cadence au dernier calcul (SPMODR), erreurs d'impression (9010, 44)
    private readonly Dictionary<ElementDevis, (int[] Couleurs, object Cadence, int Identiques)> etatsImpression = [];
    private readonly Dictionary<ElementDevis, string> erreursImpression = [];
    // Remarque de Julien du 23/11 : machine choisie alors que les couleurs, les formats ou les liens des rubriques ne la
    // permettent pas encore : elle reste affichée (code, message), l'impression n'est reconstituée qu'une fois l'élément
    // complété (nouvel essai à chaque calcul) ; d'ici là l'enregistrement est refusé (ErreurImpression)
    private readonly Dictionary<ElementDevis, (string Code, string Message)> machinesEnAttente = [];
    // Lot S3c-7 : imposition (E4 = zones au dernier contrôle réussi), dernier essai refusé, papiers par sorte
    private readonly Dictionary<ElementDevis, ZonesImposition> etatsImposition = [];
    private readonly Dictionary<ElementDevis, (ZonesImposition Zones, string Message)> erreursImposition = [];
    private readonly Dictionary<(string, string), IReadOnlyList<PapierCatalogue>> papiersSorte = [];
    private (int Quantite, decimal Gache) enteteCadence;
    private bool hypotheseAuto;
    // Lot S3c-3 : éléments à l'ouverture (dans l'ordre), copies (→ n° de l'élément enregistré recopié), désignations,
    // textes libres et frais annexes d'origine, dernier n° d'élément attribué
    private readonly List<ElementDevis> origineOrdre;
    private readonly Dictionary<ElementDevis, int> sources = [];
    private readonly Dictionary<ElementDevis, string> origineDesignations = [];
    private readonly Dictionary<ElementDevis, List<LigneTexteLibre>> origineTextes = [];
    private readonly List<LigneTexteLibre> origineTexteDevis;
    private readonly List<LigneFrais> origineFrais;
    private int dernierElement;
    // Lot S5a : colonnes D60001 écrites à la création d'un élément vierge (SPAVDF ; source 0 dans sources)
    private readonly Dictionary<ElementDevis, Dictionary<string, object>> colonnesVierges = [];

    public SessionSaisieDevis(CleDevis cle, EnteteComplement entete, DevisCharge charge, ReferentielDevis referentiel,
        ModeSaisie mode = ModeSaisie.Modifier, string? fabricantProfil = null, int? representantImpose = null,
        DestinationCopie? destination = null, bool autreTiers = false)
    {
        Cle = cle;
        Destination = destination;
        AutreTiersCopie = autreTiers;
        RepresentantImpose = representantImpose;
        Mode = mode;
        Entete = entete;
        Charge = charge;
        this.referentiel = referentiel;
        quantiteOrigine = charge.Devis.Quantite;
        // Livraisons : copie : aucune (à saisir dans l'onglet Livraison, comme DEV100 qui les reconstruit)
        origineLivraisons = mode is ModeSaisie.Copie or ModeSaisie.Creation ? [] : charge.LignesLivraisonDevis.Select(l => l.Copie()).ToList();
        Livraisons = origineLivraisons.Select(l => l.Copie()).ToList();
        origineEntete = EtatLivraison.De(charge.Devis);
        // En-tête (lot S3b-2) ; copie : représentant, commission, fabricant, interlocuteur, adresse d'offre et quantité juste
        // repris de la fiche client (SPCHCO et écran 0 de DEV100)
        sourceEnteteDevis = EtatEntete.De(charge.Devis);
        // Lot S5a : création : mêmes reprises de la fiche client (écran 0 de DEV100)
        // Lot S5b : renouvellement : SPRNVL remet à blanc le représentant, sa commission et le fabricant, repris de la fiche
        if (mode is ModeSaisie.Copie or ModeSaisie.Creation or ModeSaisie.Renouvellement)
            EnteteDevis.DefautsCopie(sourceEnteteDevis, charge.DefautsClient, charge.Contacts, referentiel.Entete,
                referentiel.Parametre?.MethodeCoefficient?.Trim() ?? "", referentiel.Sop13, fabricantProfil, representantImpose,
                autreTiers, destination?.DevisType == true).Appliquer(charge.Devis);
        origineEnteteDevis = EtatEntete.De(charge.Devis);
        charge.Devis.texteTechniqueDetail ??= new TexteTechnique();
        origineTexteTechnique = [.. LignesTexteTechnique(charge.Devis.texteTechniqueDetail)];   // recette du 27/11
        // Récap (lot S3b-3) : nouvelle version, hypothèse, copie : PV remis et date du prix remis à zéro (SPCHVE, SPCHHY, SPCHCO)
        // Lot S5b : la réactualisation garde le prix remis (SPCHGD seul) ; le renouvellement le remet à zéro
        if (mode is not (ModeSaisie.Modifier or ModeSaisie.Reactualisation))
            EtatRecap.De(charge.Devis).SansPrix().Appliquer(charge.Devis, referentiel.UnitesVente);
        origineRecap = EtatRecap.De(charge.Devis);
        // Copie : DEV100 recharge les adresses de livraison (SPCHAL) depuis la fiche du client
        if (mode is ModeSaisie.Copie or ModeSaisie.Creation && origineEntete.Enlevement == "A" && origineEntete.Lieux >= 1)
            Livraisons.AddRange(AdressesLivraison.Charger(charge.Adresses, origineEntete.TypeAdresse, origineEntete.Lieux,
                charge.Devis.Quantite, origineEntete.Transporteur));
        tauxEnregistres = charge.Enregistre.Lignes.GroupBy(x => (x.Element, x.Ligne)).ToDictionary(g => g.Key, g => g.First());
        // Lot S5a : nouveau devis : un élément vierge (DEV100 charge l'écran 4 à blanc) ; les autres s'ajoutent (F6)
        if (mode == ModeSaisie.Creation && Devis.Elements.Count == 0 && Vierge(1) is { } premier) Devis.Elements.Add(premier);
        // Lot S5b : taux horaires actuels (SPDFAB, TDF à '0') en copie, hypothèse, version, renouvellement et réactualisation
        TauxActuels = mode is not (ModeSaisie.Modifier or ModeSaisie.Creation);
        // Premier calcul AVANT de relever les valeurs d'origine : le moteur complète les boîtes vides (précalculs,
        // temps et cadence standard) et la gâche automatique ; ce n'est pas une modification de l'utilisateur.
        Recalculer();
        Origine = Resultat;
        completA_l_ouverture = ElementCompleteDans(Resultat);
        foreach (var e in MoteurDevis.TousLesElements(Devis))
        {
            origineElements[e] = EtatElement.De(e);
            foreach (var l in MoteurDevis.Lignes(e)) { origineLignes[l] = EtatLigne.De(l); origineCommentaires[l] = Commentaire(l); }
            foreach (var r in e.EtapesProcess.SelectMany(x => x.RubriquesChoisies)) origineReponses[r] = (decimal[])r.Reponses.Clone();
        }
        // Lot S3c-3
        origineOrdre = [.. Devis.Elements];
        dernierElement = Devis.Elements.Select(x => x.Id).DefaultIfEmpty(0).Max();
        foreach (var e in Devis.Elements) NoterOrigine(e);
        foreach (var e in PrepresseFaconnage) origineTextes[e] = ElementsDevis.CopierTexte(e.TexteLibre);   // lot S3c-5
        origineTexteDevis = ElementsDevis.CopierTexte(Devis.TexteLibre);
        origineFrais = charge.FraisAnnexes.Select(x => x.Copie()).ToList();
        FraisAnnexes = origineFrais.Select(x => x.Copie()).ToList();
        // Lot S5d : coefficients prix (F14, D50009) et marges par poste (F17, D50003)
        origineCoefficients = charge.CoefficientsPrix ?? CoefficientsPrix.Vide;
        CoefficientsPrix = origineCoefficients;
        origineMarges = new Dictionary<string, decimal>(charge.MargesPostes);
        coefsPostes = new Dictionary<string, decimal>(origineMarges);
        NoterImpression();
    }

    // ---------- Coefficients prix (F14) et marges par poste (F17), lot S5d ----------
    private readonly CoefficientsPrix origineCoefficients;
    private readonly Dictionary<string, decimal> origineMarges;
    private Dictionary<string, decimal> coefsPostes;

    public CoefficientsPrix CoefficientsPrix { get; private set; }
    public bool CoefficientsModifies => !CoefficientsPrix.Identiques(origineCoefficients);
    public string CategorieDevis => (Devis.Categorie?.Id ?? "").Trim().ToUpperInvariant();

    // Fenêtre DEV10025 validée (aucun contrôle dans DEV100 ; ici, bornes de la zone 4,3) ; pas de nouveau calcul
    public string? AppliquerCoefficients(string base_, IReadOnlyList<decimal> coefs)
    {
        if (CoefficientsPrix.Controler(base_, coefs) is { } erreur) return erreur;
        CoefficientsPrix = new CoefficientsPrix(string.IsNullOrEmpty(base_) ? " " : base_, [.. coefs.Take(CoefficientsPrix.Nombre)]);
        return null;
    }

    public bool MargesModifiees =>
        coefsPostes.Count != origineMarges.Count || coefsPostes.Any(x => !origineMarges.TryGetValue(x.Key, out var o) || o != x.Value);

    // Lignes de la fenêtre F17 (postes du dernier calcul, coefficient du devis sinon par défaut)
    public List<LigneMarge> LignesMarges() => MargesPostes.Lignes(Resultat.Postes ?? [], coefsPostes);

    public TotauxMarges CalculerTotauxMarges(IEnumerable<LigneMarge> lignes) =>
        MargesPostes.Totaux(lignes, Devis.Quantite, DiviseurUniteVente, Resultat.Pied?.Majorations ?? 0);

    // F9 de DEV10024 : PV remis et PV remis mille plus reportés au récap, coefficients de tous les postes retenus
    public string? ValiderMarges(IReadOnlyList<LigneMarge> lignes)
    {
        if (MargesPostes.Controler(lignes) is { } erreur) return erreur;
        foreach (var l in lignes) coefsPostes[MargesPostes.Code(l.Code)] = l.Coef;
        // Recette du 18/11 (Dennis) : sans aucune marge (tous les coefficients à 0), le « PV remis » serait le PRA : il n'est pas
        // reporté et reste à 0 (le pied prend alors le PV conseillé). Écart voulu avec DEV100, qui le reporte toujours.
        if (lignes.Any(l => l.Coef != 0))
        {
            var t = CalculerTotauxMarges(lignes);
            Devis.PVRemisEnUV = t.PvRemisUv;
            Devis.PVRemisMillePlus = t.PvRemisMillePlus;
        }
        Recalculer();
        return null;
    }

    // ---------- Enregistrement (lot S4a) ----------
    public int Societe { get; init; }
    public string Profil { get; init; } = "";
    public string Empreinte { get; init; } = "";
    // Lot S5c : représentant du profil (B000F.ILIMIT = O) : seul représentant possible pour ce profil
    public int? RepresentantImpose { get; }
    public bool VerrouDetenu { get; internal set; }
    public string? DetenteurVerrou { get; init; }
    internal object? JetonVerrou { get; init; }   // saisie qui détient le verrou dans l'application (SaisiesDevisOuvertes)
    public bool EstEnregistre { get; internal set; }
    public bool EnCommande { get; init; }
    // Devis passé en commande ouvert en modification par forçage (CFORCE de DEV100)
    public bool ModificationForcee { get; init; }
    public bool SansLivraison { get; init; }

    // ---------- Livraisons (lot S3b-1b) ----------
    public List<LivraisonDevis> Livraisons { get; }
    public int RouteurClient => Charge.RouteurClient;
    public ReferentielPort ReferentielPort => referentiel.Port;
    public EtatLivraison OrigineEnteteLivraison => origineEntete;
    public LivraisonDevis? OrigineLivraison(LivraisonDevis l) => l.Rrn == 0 ? null : origineLivraisons.FirstOrDefault(o => o.Rrn == l.Rrn);

    private static (decimal, string, int, int, string, string, string, string, string, string, string, string, string, decimal?) Donnees(LivraisonDevis l) =>
        (l.Quantite, l.Departement.Trim(), l.Bareme, l.Transporteur, l.FormeJuridique.Trim(), l.RaisonSociale.Trim(), l.Rue1.Trim(),
         l.Rue2.Trim(), l.CodePostal.Trim(), l.Ville.Trim(), l.Observation1.Trim(), l.Observation2.Trim(), l.Observation3.Trim(),
         l.PortForce);

    public bool LivraisonModifiee(LivraisonDevis l) => OrigineLivraison(l) is not { } o || Donnees(o) != Donnees(l);

    // SMODIF de DEV100 : quantité du devis, type d'adresse, nombre de lieux, fractions, ou critères du port d'une livraison
    public bool LivraisonsModifiees
    {
        get
        {
            var e = EtatLivraison.De(Devis);
            // Lot S5b : renouvellement (*IN28) : port toujours recalculé (SMODIF = 'O')
            return Mode == ModeSaisie.Renouvellement || QuantiteModifiee || e.TypeAdresse != origineEntete.TypeAdresse || e.Lieux != origineEntete.Lieux
                || e.Fractions != origineEntete.Fractions || Livraisons.Count != origineLivraisons.Count
                || Livraisons.Any(l => OrigineLivraison(l) is not { } o || l.CriteresPortDifferents(o));
        }
    }

    private int ModificationsLivraison
    {
        get
        {
            var e = EtatLivraison.De(Devis);
            var o = origineEntete;
            int n = (e.Enlevement != o.Enlevement ? 1 : 0) + (e.TypePort != o.TypePort ? 1 : 0) + (e.Transporteur != o.Transporteur ? 1 : 0)
                + (e.Lieux != o.Lieux ? 1 : 0) + (e.TypeAdresse != o.TypeAdresse ? 1 : 0) + (e.Fractions != o.Fractions ? 1 : 0)
                + (e.Espacement != o.Espacement ? 1 : 0) + (e.Facturation != o.Facturation ? 1 : 0)
                + (e.ProductionStockee != o.ProductionStockee ? 1 : 0);
            return n + Livraisons.Count(LivraisonModifiee) + origineLivraisons.Count(x => Livraisons.All(l => l.Rrn != x.Rrn));
        }
    }

    // Contrôles de DEV100 (écran 2 conditions de livraison, écran 3 adresses : SPCTL3), devis client ou prospect
    public IReadOnlyList<string> ErreursLivraison
    {
        get
        {
            var erreurs = new List<string>();
            if (TypeCoutCible != "C") return erreurs;
            var e = EtatLivraison.De(Devis);
            if (e.Enlevement is not ("A" or "E")) { erreurs.Add("Enlèvement (E) ou à livrer (A) obligatoire (551)"); return erreurs; }
            if (e.Enlevement == "E") return erreurs;
            if (e.TypePort is not ("D" or "A" or "F")) erreurs.Add("Port : dû (D), avancé (A) ou franco (F) (552)");
            if (e.Transporteur != 0 && !referentiel.Port.Transporteurs.ContainsKey(e.Transporteur)) erreurs.Add($"Transporteur {e.Transporteur} inconnu ou inactif (1032)");
            if (e.Lieux == 0) erreurs.Add("Nombre de lieux de livraison obligatoire (553)");
            if (e.TypeAdresse is not ("F" or "L" or "R" or "C")) erreurs.Add("Type d'adresse : facturation (F), livraison (L), routeur (R) ou combiné (C) (575)");
            else if (e.TypeAdresse == "R" && RouteurClient == 0) erreurs.Add("Adresse routeur : le client n'a pas de code routeur sur sa fiche (62)");
            if (e.Fractions == 0) erreurs.Add("Nombre de fractions de livraison obligatoire (556)");
            else
            {
                var stocke = Devis.productionStockee;
                if ((e.Fractions > 1 && e.Espacement == 0 && !stocke) || (e.Fractions == 1 && e.Espacement > 0 && !stocke) || (e.Espacement == 0 && stocke))
                    erreurs.Add("Espacement en mois incompatible avec le nombre de fractions (603)");
            }
            if (e.Facturation is not ("1" or "2" or "3")) erreurs.Add("Facturation totale (1), à chaque livraison (2) ou multi-échéance (3) (574)");

            int adresses = 0;
            decimal total = 0;
            foreach (var l in Livraisons.Where(x => !x.Vide && x.Quantite != 0))
            {
                if (l.Bareme is < 1 or > 3) erreurs.Add($"Livraison « {Libelle(l)} » : barème de transport 1, 2 ou 3 (1077)");
                if (!referentiel.Port.Zones.ContainsKey(l.Departement.Trim())) erreurs.Add($"Livraison « {Libelle(l)} » : département / zone « {l.Departement} » inconnu (1276)");
                adresses++;
                total += l.Quantite;
            }
            if (adresses != e.Lieux) erreurs.Add($"{adresses} adresse(s) livrée(s) pour {e.Lieux} lieu(x) de livraison (573)");
            if (total != Devis.Quantite) erreurs.Add($"Somme des quantités livrées ({total:N0}) différente de la quantité du devis ({Devis.Quantite:N0}) (572)");
            return erreurs;
        }
    }

    private static string Libelle(LivraisonDevis l) => l.RaisonSociale.Trim() is { Length: > 0 } rs ? rs : $"{l.CodePostal} {l.Ville}".Trim();

    public void LivraisonChange()
    {
        // DEV100 : plusieurs lieux avec l'adresse de facturation deviennent « combiné »
        if (Devis.nombreLieuxLivraison > 1 && (Devis.DestinationFacturation ?? "").Trim() == "F") Devis.DestinationFacturation = "C";
        Recalculer();
    }

    // Enlèvement client : plus de port, de transporteur, de lieux ni de type d'adresse (DEV100)
    public void ChangerEnlevement(string valeur)
    {
        Devis.enlevementAlivrer = valeur;
        if (valeur == "E")
        {
            Devis.typePort = ""; Devis.nombreLieuxLivraison = 0; Devis.DestinationFacturation = "";
            if (Devis.transporteur is not null) Devis.transporteur.Id = 0;
        }
        Recalculer();
    }

    // SPCHAL : livraisons remplacées par celles de la fiche client pour le type d'adresse
    public void RechargerAdresses()
    {
        var e = EtatLivraison.De(Devis);
        Livraisons.Clear();
        Livraisons.AddRange(AdressesLivraison.Charger(Charge.Adresses, e.TypeAdresse, e.Lieux, Devis.Quantite, e.Transporteur));
        Recalculer();
    }

    // Changement du type d'adresse : DEV100 recharge les adresses (devis à livrer, au moins un lieu)
    public void ChangerTypeAdresse(string valeur)
    {
        Devis.DestinationFacturation = valeur;
        if (Devis.nombreLieuxLivraison > 1 && valeur == "F") Devis.DestinationFacturation = "C";
        if ((Devis.enlevementAlivrer ?? "").Trim() == "A" && Devis.nombreLieuxLivraison >= 1) RechargerAdresses();
        else Recalculer();
    }

    public void AjouterLivraison()
    {
        Livraisons.Add(new LivraisonDevis { Bareme = 1, Transporteur = Devis.transporteur?.Id ?? 0 });
        Recalculer();
    }

    public void SupprimerLivraison(LivraisonDevis l)
    {
        Livraisons.Remove(l);
        Recalculer();
    }

    // ---------- En-tête (lot S3b-2) ----------
    public ReferentielEntete ReferentielEntete => referentiel.Entete;
    public EtatEntete OrigineEnteteDevis => origineEnteteDevis;
    public IReadOnlyList<ContactClient> Contacts => Charge.Contacts;
    public AdressesClient AdressesClient => Charge.Adresses;

    // F19 de DEV100 : forçage du contrôle du nombre d'éléments (1680, 1681)
    public bool ForcerElements { get; private set; }

    public bool EtudeLue(int etude) => etudes.ContainsKey(etude);
    internal void NoterEtude(int etude, EtudeDevis? e) => etudes[etude] = e;
    public EtudeDevis? Etude => etudes.GetValueOrDefault(Devis.etude);

    public IReadOnlyList<string> ErreursEntete => EnteteDevis.Controler(EtatEntete.De(Devis), Devis.Quantite, Devis.typeProduit,
        TypeCoutCible == "T", referentiel.Entete, Charge.Adresses, Etude, Devis.Elements.Count, Devis.Categorie?.produit ?? "", ForcerElements,
        RepresentantImpose, Devis.Elements.Any(x => x.Id == 32 && RubriquesDevis.Choisies(x).Any()));

    // Commission du pied (DETCO) : recalculée comme FPIED quand le représentant ou son taux change (ICOEF du représentant)
    public bool CommissionRecalculee
    {
        get
        {
            var e = EtatEntete.De(Devis);
            return e.Representant != sourceEnteteDevis.Representant || e.TauxCommission != sourceEnteteDevis.TauxCommission;
        }
    }

    public decimal TauxCommissionPied => CommissionRecalculee || Mode is ModeSaisie.Creation or ModeSaisie.Copie
        ? EnteteDevis.TauxCommissionPied(
            referentiel.Entete.Representants.TryGetValue(Devis.representant?.Id ?? 0, out var rep) ? rep.Coefficient : 0, Devis.TauxCommRep)
        : Enregistre.Taux?.Commission ?? 0;

    // Lot S5i : copie : taux de SPRECA pour le destinataire (fiche actuelle), comme une création
    private TauxPiedEnregistres? TauxPied =>
        Mode is ModeSaisie.Creation or ModeSaisie.Copie ? TauxPiedCreation
        : Enregistre.Taux is { } t && CommissionRecalculee ? t with { Commission = TauxCommissionPied } : Enregistre.Taux;

    // Lot S5f : méthodes B et C : commission recalculée par le pied (table TRP / TCM, ou F500F) écrite dans DETCO
    private TauxPiedEnregistres TauxPiedEcrits =>
        Resultat.Pied?.Detail is { } d ? TauxPiedCreation with { Commission = d.TauxCommission } : TauxPiedCreation;
    public string MethodePied => referentiel.Parametre?.MethodeCoefficient?.Trim() ?? "";

    // Lot S5a : nouveau devis : taux du pied de SPRECA (paramètres actuels de la société, fiche du tiers, livraison)
    public TiersCreation? TiersCreation { get; init; }
    public IReadOnlyDictionary<string, object> ValeursCreation { get; init; } = new Dictionary<string, object>();

    private TauxPiedEnregistres TauxPiedCreation
    {
        get
        {
            var p = referentiel.Parametre;
            var l = EtatLivraison.De(Devis);
            return CreationDevis.TauxPied(new ParametresTauxPied(p?.TauxFraisStockageParMois ?? 0, p?.TauxFraisFinanciersParMois ?? 0,
                    p?.MontantFraisDossier ?? 0, p?.TauxManutention ?? 0, p?.MajorationCR60 ?? 0, p?.MajorationCR90 ?? 0, p?.MajorationCR120 ?? 0),
                TiersCreation, TypeCoutCible == "T", Prospect != 0, l.Fractions, l.Espacement, l.Facturation, TauxCommissionPied);
        }
    }

    // Modification d'une zone de l'en-tête (la page a déjà affecté la valeur) : nouveau calcul
    public void EnteteChange() => Recalculer();

    public void ChangerForcerElements(bool forcer)
    {
        ForcerElements = forcer;
        Recalculer();
    }

    // ---------- Récap et prix remis (lot S3b-3) ----------
    public EtatRecap OrigineRecap => origineRecap;
    public IReadOnlyList<Moteur.Modele.UniteVente> UnitesVente => referentiel.UnitesVente;
    // Unités proposées dans la liste de l'écran : arguments de 2 caractères (liste commune du Noyau) ; le référentiel complet
    // reste celui du calcul (diviseur de l'unité du devis)
    public IReadOnlyList<NetPrint.Noyau.Unites.UniteDeVente> UnitesVenteProposees =>
        NetPrint.Noyau.Unites.ListeUnitesVente.Filtrer(referentiel.UnitesVente.Select(u =>
            new NetPrint.Noyau.Unites.UniteDeVente((u.Id ?? "").ToUpperInvariant(), u.Designation ?? "", (long)u.DiviseurQuantite)));
    public decimal DiviseurUniteVente => Devis.uniteVente?.DiviseurQuantite ?? 0;
    public decimal PvRemisTotal => RecapDevis.PvRemisTotal(Devis.PVRemisEnUV, Devis.Quantite, DiviseurUniteVente);
    // Coefficient de vente F5COEF de DEV100 (méthode B, DEV10015) : PV remis total / PRA total V(45) (retour de Dennis du 24/11 :
    // 1,315 dans l'ancien NetPrint) ; sans PRA total (méthode A) : coefficient indicatif PV remis / prix de revient
    public bool CoefficientSurPraTotal => Resultat.Pied?.Detail is { PraTotal: > 0 };
    public decimal CoefficientVente => RecapDevis.Coefficient(PvRemisTotal,
        CoefficientSurPraTotal ? Resultat.Pied!.Detail!.PraTotal : Resultat.Pied?.PrixRevient ?? 0);
    public IReadOnlyList<string> ErreursRecap => RecapDevis.Controler(EtatRecap.De(Devis), referentiel.UnitesVente);

    // Montants du pied écrits dans D5000F en NUMERIC(9,2) (DEPRA, DEPR, DEPVM, DEPVC, DEMFG…) : 9 999 999,99 au plus ;
    // poids papier DEPOIP en NUMERIC(8,2). Au-delà, DB2 refuse l'écriture (SQLSTATE 22003, « valeur numérique non comprise
    // dans la plage admise ») : on le dit avant, en clair, et le bouton reste grisé.
    private const decimal MontantMaxPied = 9_999_999.99m;
    private const decimal PoidsMaxPied = 999_999.99m;

    public IEnumerable<string> ErreursMontants
    {
        get
        {
            if (Resultat.Pied is not { } p) yield break;
            (string Nom, decimal Montant)[] montants =
            [
                ("PRA", Resultat.Pra), ("Prix de revient", p.PrixRevient), ("Frais généraux", p.FraisGeneraux),
                ("Frais commerciaux", p.FraisCommerciaux), ("Escompte", p.Escompte), ("Ristourne", p.Ristourne),
                ("Majoration de règlement", p.MajorationReglement), ("Frais financiers", p.FraisFinanciers),
                ("Frais de stockage", p.FraisStockage), ("Frais administratifs", p.FraisAdministratifs),
                ("Frais de manutention", p.FraisManutention), ("PV mini", p.PvMiniUv), ("PV conseillé", p.PvConseilleUv),
            ];
            foreach (var (nom, montant) in montants)
                if (Math.Abs(montant) > MontantMaxPied)
                    yield return $"{nom} de {montant:N2} € : NetPrint ne peut pas enregistrer plus de 9 999 999,99 € par devis "
                                 + "(zone de 9 chiffres de l'AS400). Réduisez la quantité ou découpez le devis.";
            if (Math.Abs(Resultat.PoidsPapier) > PoidsMaxPied)
                yield return $"Poids papier de {Resultat.PoidsPapier:N2} kg : NetPrint ne peut pas enregistrer plus de 999 999,99 kg par devis.";
        }
    }

    // Unité de vente (le nouveau calcul est demandé par la page : PV mini et conseillé par unité)
    public void AffecterUnite(string code) =>
        (EtatRecap.De(Devis) with { Unite = code.Trim().ToUpperInvariant() }).Appliquer(Devis, referentiel.UnitesVente);

    // Saisie du PV remis pour la quantité : PV par unité de vente recalculé
    public void SaisirPvRemisTotal(decimal total)
    {
        Devis.PVRemisEnUV = RecapDevis.PvRemisDepuisTotal(total, Devis.Quantite, DiviseurUniteVente);
        Recalculer();
    }

    // Hypothèses automatiques (F20 de DEV100) : créées après l'enregistrement
    public int[] QuantitesHypotheses { get; } = new int[RecapDevis.NombreHypothesesAuto];
    public int[] GachesHypotheses { get; } = new int[RecapDevis.NombreHypothesesAuto];
    public IReadOnlyList<string> ErreursHypotheses => RecapDevis.ControlerHypotheses(QuantitesHypotheses, GachesHypotheses);
    public IReadOnlyList<HypotheseAuto> HypothesesAuto => RecapDevis.HypothesesAuto(QuantitesHypotheses, GachesHypotheses);
    // Lot S5g : « Avec recalcul des cadences » de la fenêtre DEV10022 (pRecCad → cRecCad, 'N' par défaut)
    public bool RecalculCadencesHypotheses { get; set; }

    // SPCHHY avec HypoAuto = 'O' : quantité, % de gâche variable (s'il est saisi et si le devis en a une), puis calcul.
    // ÉCART : une livraison unique suit la nouvelle quantité ; plusieurs livraisons : répartition à refaire (572).
    internal string? PreparerHypotheseAuto(HypotheseAuto h)
    {
        hypotheseAuto = true;
        var livrees = Livraisons.Where(x => !x.Vide && x.Quantite != 0).ToList();
        if (h.Gache != 0 && Devis.GacheVariable > 0) Devis.GacheVariable = h.Gache;
        ModifierQuantite(h.Quantite);
        if (livrees.Count == 1 && livrees[0].Quantite != h.Quantite)
        {
            livrees[0].Quantite = h.Quantite;
            Recalculer();
        }
        return RaisonNonEnregistrable;
    }

    // ---------- Nouvelle version et copie (lot S4b) ----------
    public ModeSaisie Mode { get; }
    // Option HY de DEV100 (*IN26) : nouvelle hypothèse et hypothèses automatiques (ouvertes en mode Hypothese)
    private bool Hypothese => Mode == ModeSaisie.Hypothese;
    public int? HypothesePrevue { get; init; }      // nouvelle hypothèse : n° qui sera créé (recalculé à l'enregistrement)
    public int? VersionPrevue { get; init; }        // nouvelle version : n° qui sera créé (recalculé à l'enregistrement)
    public int Prospect { get; init; }              // copie d'un devis prospect : AX00F.DNBDEV + 1
    // Lot S5b : renouvellement : dossier de commande du devis renouvelé (DEDOSP, DECLEP, DEMODP du nouveau devis)
    public DossierCommande? DossierRenouvele { get; init; }
    // Pour les écrans (règle d'architecture : pas de type de Donnees dans Ecrans)
    public string DossierPrecedent => DossierRenouvele is { } d ? $"{d.Dossier}{(d.Cle == "" ? "" : "-" + d.Cle)}" : "";
    // Lot S5b : nombre d'éléments dont le prix du papier a été relu (copie, renouvellement, réactualisation)
    public int PrixPapierActualises { get; private set; }
    // Lot S5b : messages de l'ouverture (création depuis un modèle : machine refusée…)
    public List<string> AvertissementsOuverture { get; } = [];
    public CleDevis? CleCreee { get; internal set; }

    // null si le devis peut être enregistré, sinon la raison (affichée en bulle du bouton)
    public string? RaisonNonEnregistrable =>
        EstEnregistre ? "Le devis a été enregistré"
        : EnCommande ? "Devis passé en commande : modification refusée (simulation seulement)"
        : Mode is ModeSaisie.Modifier or ModeSaisie.Reactualisation && !VerrouDetenu ? (DetenteurVerrou is null ? "Saisie terminée : rouvrez le devis pour le modifier" : $"Devis en cours de modification par {DetenteurVerrou} : simulation seulement")
        : ErreursEntete.FirstOrDefault() is { } erreurEntete ? $"En-tête : {erreurEntete}"
        : ErreursLivraison.FirstOrDefault() is { } erreur ? $"Livraison : {erreur}"
        : ErreursRecap.FirstOrDefault() is { } erreurRecap ? $"Récap : {erreurRecap}"
        : ErreursHypotheses.FirstOrDefault() is { } erreurHypothese ? $"Hypothèses automatiques : {erreurHypothese}"
        : ErreursElements.FirstOrDefault() is { } erreurElement ? $"Éléments : {erreurElement}"
        : ErreursMontants.FirstOrDefault() is { } erreurMontant ? $"Montants : {erreurMontant}"
        : Resultat.Pied is not { MethodePortee: true } ? "Méthode de calcul non encore portée : enregistrement impossible"
        : Mode == ModeSaisie.Modifier && NombreModifications == 0 && !TauxActuels && HypothesesAuto.Count == 0 ? "Aucune modification à enregistrer"
        : null;

    // Valeurs à écrire : données saisies et résultats du dernier calcul
    public EcritureDevis Ecriture()
    {
        var r = Resultat;
        var p = r.Pied!;
        var pied = new EcriturePied(r.Pra, p.FraisGeneraux, p.FraisCommerciaux, p.Escompte, p.Ristourne, p.MajorationReglement,
            p.FraisFinanciers, p.FraisStockage, p.FraisAdministratifs, p.FraisManutention, p.PrixRevient, p.PvMiniUv, p.PvConseilleUv,
            r.PoidsPapier, p.MillePlus);

        var elements = Devis.Elements.Select(e =>
        {
            var q = r.Quantites.TryGetValue(e, out var qe) ? qe : QuantitesElement.Vide;
            var o = EtatElement.De(e);
            var oe = origineElements.GetValueOrDefault(e);
            var copie = sources.ContainsKey(e);
            return new EcritureElement(e.Id, o.Quantite, o.ElementsIdentiques, o.Poses, o.Pages, o.CouleursRecto, o.CouleursVerso,
                o.CouleursBascule, o.VersoIdentique, o.PlaquesDifferentes, o.CouleursDifferentes,
                o.LargeurFini, o.HauteurFini, o.Cote3Fini, o.LargeurTirage, o.HauteurTirage, o.GacheVariable,
                q.Ntr, q.Ntrg, q.Ntrm, q.Nml, q.Pdsp)
            {
                // Lot S3c-1 : papier et machine, écrits seulement s'ils ont changé
                // Lot S3c-3 : copie : papier, machine et désignation toujours écrits
                Papier = copie || oe is not null && oe.Papier != o.Papier ? o.Papier : null,
                Machine = copie || oe is not null && oe.Machine != o.Machine ? o.Machine : null,
                Designation = copie || DesignationModifiee(e) ? e.Designation ?? "" : null,
                // Lot S3c-7 : zones de l'imposition écrites si changées (toujours pour une copie)
                Imposition = copie || oe is not null && ImpositionEcrite(oe.Imposition) != ImpositionEcrite(o.Imposition)
                    ? ImpositionEcrite(o.Imposition) : null,
                // Recette du 27/11 : outils (D6001C) écrits s'ils ont changé ; élément nouveau : s'il en a
                Outils = oe is not null ? (oe.Outils != o.Outils ? o.Outils : null) : (o.Outils != (0, 0, 0) ? o.Outils : null),
                // Recette du 18/11 : provenance du papier (DDPROV), écrite si changée (toujours pour une copie, sauf à blanc)
                Provenance = o.Imposition.Provenance != "" && (copie || oe is not null && oe.Imposition.Provenance != o.Imposition.Provenance)
                    ? o.Imposition.Provenance : null,
            };
        }).ToList();

        var lignes = new List<EcritureLigne>();
        var reecrites = new List<ReecritureLignes>();
        foreach (var e in MoteurDevis.TousLesElements(Devis))
        {
            // Lot S3c-1 : machine changée, lignes recréées : toutes les lignes de l'élément sont réécrites (SPSOR de DEV100)
            // Lot S3c-3 : copie : toutes ses lignes réécrites (elles viennent de l'élément recopié en base)
            if (origineStructures.ContainsKey(e) || sources.ContainsKey(e))
            {
                reecrites.Add(new ReecritureLignes(e.Id, LignesReecrites(e)));
                continue;
            }
            // Réponses : celles de la rubrique de la ligne (DDRES1 à DDRES5 sont répétées sur chaque ligne de la rubrique)
            var reponses = new Dictionary<LigneFabrication, decimal[]>();
            foreach (var rubc in e.EtapesProcess.SelectMany(x => x.RubriquesChoisies).Where(x => x.rubrique is not null))
                foreach (var l in rubc.LignesFabrication) reponses[l] = rubc.Reponses;
            foreach (var l in MoteurDevis.Lignes(e))
            {
                if (l.NumeroLigne <= 0) continue;
                // Taux horaires : seulement pour une opération (DDPRMA / DDPRMO inchangés sur les autres lignes)
                (decimal Machine, decimal MainOeuvre)? taux = l is LigneFabricationOperation { operationMachine: not null } ? Taux(l) : null;
                var res = r.Lignes.GetValueOrDefault(l);
                lignes.Add(new EcritureLigne(e.Id, l.NumeroLigne, l.Nombre, l.TempsUnitaire, l.Cadence, l.Quantite, l.Diviseur,
                    reponses.GetValueOrDefault(l), taux?.Machine, taux?.MainOeuvre, res?.Base, res?.Resultat, res?.ResultatMp, res?.Valeur)
                    { Commentaire = CommentaireModifie(l) ? Commentaire(l) : null, Forcee = LigneForcee(l) });
            }
        }
        // Livraisons (SPSOR de DEV100) : seules celles d'un devis « à livrer » avec quantité, barème et département sont
        // écrites, avec le port du dernier calcul ; les autres lignes enregistrées sont supprimées
        var aLivrer = (Devis.enlevementAlivrer ?? "").Trim() == "A";
        var ports = r.Livraisons?.Livraisons;
        var livraisons = new List<EcritureLivraison>();
        for (var i = 0; i < Livraisons.Count; i++)
        {
            var l = Livraisons[i];
            if (!aLivrer || l.Quantite == 0 || l.Bareme == 0 || l.Departement.Trim() == "") continue;
            var calc = ports is not null && i < ports.Count ? ports[i] : l.Port();
            // SPSOR : adresse du carnet (seul son n° est gardé) ou de facturation (ni adresse ni département) non écrite
            var (sansAdresse, sansDepartement) = AdressesLivraison.Reduire(l, Charge.Adresses);
            livraisons.Add(new EcritureLivraison(l.Rrn, calc.Transporteur, calc.UnitePrix, calc.MontantPort, calc.MontantPortMillePlus,
                calc.PoidsALivrer, calc.PoidsPayantPour)
            {
                Priorite = l.Priorite, Quantite = l.Quantite, Departement = sansDepartement ? "" : l.Departement.Trim(), Bareme = l.Bareme,
                FormeJuridique = sansAdresse ? "" : l.FormeJuridique, RaisonSociale = sansAdresse ? "" : l.RaisonSociale,
                Rue1 = sansAdresse ? "" : l.Rue1, Rue2 = sansAdresse ? "" : l.Rue2,
                CodePostal = sansAdresse ? "" : l.CodePostal, Ville = sansAdresse ? "" : l.Ville,
                Observation1 = l.Observation1, Observation2 = l.Observation2,
                Observation3 = l.Observation3,
            });
        }
        var supprimees = origineLivraisons.Where(o => o.Rrn != 0 && livraisons.All(l => l.Rrn != o.Rrn)).Select(o => o.Rrn).ToList();
        var etat = EtatLivraison.De(Devis);
        var entete = new EcritureEnteteLivraison(Devis.Quantite, etat.Enlevement, etat.TypePort, etat.Transporteur, etat.Lieux,
            etat.TypeAdresse, etat.Fractions, etat.Espacement, etat.Facturation, etat.ProductionStockee);
        // Lot S3c-2 : D60001P / D60001R régénérés pour les éléments réécrits et ceux dont une réponse a changé (SaveEtape)
        var etapes = reecrites.Select(x => x.Element)
            .Concat(origineReponses.Where(x => x.Value.Where((v, i) => v != x.Key.Reponses[i]).Any())
                .Select(x => x.Key.etape?.element?.Id ?? 0))
            .Where(x => x > 0 && (x >= 31 || Devis.Elements.Any(y => y.Id == x))).Distinct().ToList();
        // Lot S3c-3 : texte libre du devis et des éléments (copie : toujours), frais annexes, copies, suppressions, n°
        var textes = new List<EcritureTexte>();
        if (TexteModifie(null)) textes.Add(new EcritureTexte(0, ElementsDevis.Normaliser(Devis.TexteLibre, ElementsDevis.LignesTexteDevis)));
        foreach (var el in Devis.Elements.Where(x => sources.ContainsKey(x) || TexteModifie(x)).Concat(PrepresseFaconnage.Where(TexteModifie)))
            textes.Add(new EcritureTexte(el.Id, ElementsDevis.Normaliser(el.TexteLibre, ElementsDevis.LignesTexteElement)));
        return new EcritureDevis(pied, elements, lignes, livraisons)
        {
            Copies = sources.Where(x => Devis.Elements.Contains(x.Key))
                .Select(x => new ElementCopie(x.Key.Id, x.Value) { Vierge = colonnesVierges.GetValueOrDefault(x.Key) ?? new Dictionary<string, object>() }).ToList(),
            ElementsSupprimes = Supprimes.Select(x => x.Id).ToList(),
            TauxPied = Mode is ModeSaisie.Creation or ModeSaisie.Copie ? TauxPiedEcrits : null,    // lots S5a / S5i : taux de SPRECA
            Textes = textes,
            // Recette du 27/11 : texte technique ; copie et nouvelle version : réécrit s'il a changé (la recopie garde l'origine)
            TexteTechnique = TexteTechniqueModifie || Mode is ModeSaisie.Creation ? [.. LignesTexteTechniqueSaisies] : null,
            Frais = FraisModifies ? FraisAnnexes : null,
            CoefficientsPrix = CoefficientsModifies ? CoefficientsPrix : null,         // lot S5d
            Marges = MargesModifiees ? new Dictionary<string, decimal>(coefsPostes) : null,
            Numerotation = Devis.Elements.Select((x, i) => (Ancien: x.Id, Nouveau: i + 1)).Where(x => x.Ancien != x.Nouveau).ToList(),
            Entete = entete, LivraisonsSupprimees = supprimees, LignesReecrites = reecrites, EtapesRegenerees = etapes,
            EnteteDevis = new EcritureEnteteDevis(EtatEntete.De(Devis), Resultat.Pied?.Detail?.TauxCommission ?? TauxCommissionPied),
            Recap = RecapDevis.Ecriture(EtatRecap.De(Devis), DateTime.Today),
        };
    }

    public CleDevis Cle { get; }
    public EnteteComplement Entete { get; }
    // Lot S5i : copie : destination (clés du nouveau devis), autre tiers que celui du devis d'origine
    public DestinationCopie? Destination { get; }
    public bool AutreTiersCopie { get; }
    public string TypeCoutCible => Destination?.TypeCout ?? Cle.TypeCout;
    // Lot S5i (AB0019R2) : renouvellement : événements du dossier renouvelé
    public IReadOnlyList<EvenementDossier> EvenementsDossier { get; init; } = [];

    // Compte du client du devis (« 411000 1234 » de l'en-tête) ; (0, 0) pour un prospect. Lot S5e (recherche des articles).
    public (int General, int Client) CompteClientDevis
    {
        get
        {
            var parties = Entete.EstClient ? Entete.CodeTiers.Split(' ', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();
            return parties.Length == 2 && int.TryParse(parties[0], out var g) && int.TryParse(parties[1], out var c) ? (g, c) : (0, 0);
        }
    }
    // Tiers du devis enregistré : destination d'une copie vers un autre tiers, sinon le client ou le prospect du devis ;
    // (0, 0, 0) pour un devis type (cahier des charges, études : recette du 13/11)
    public (int General, int Client, int Prospect) TiersDevis =>
        TypeCoutCible == "T" ? (0, 0, 0)
        : AutreTiersCopie && Destination is { } d ? (d.General, d.Client, d.Prospect)
        : (Devis.CollectifClient, Devis.ClientId, Devis.ClientId == 0 ? Devis.ProspectId : 0);

    public DevisCharge Charge { get; }
    public Devis Devis => Charge.Devis;
    public ValeursEnregistreesDevis Enregistre => Charge.Enregistre;

    // Valorisation des opérations : taux enregistrés dans le devis (par défaut, pour retrouver les montants de DEV100)
    // ou taux actuels du paramétrage (comme DEV100 lorsqu'il recalcule un devis modifié)
    public bool TauxActuels { get; private set; }

    public ResultatCalculDevis Resultat { get; private set; } = default!;
    public ResultatCalculDevis Origine { get; private set; } = default!;

    public IEnumerable<ElementDevis> Elements => MoteurDevis.TousLesElements(Devis);

    // ---------- Modifications ----------
    public bool QuantiteModifiee => Devis.Quantite != quantiteOrigine;
    public int QuantiteOrigine => quantiteOrigine;

    public EtatElement OrigineElement(ElementDevis e) => origineElements[e];
    public bool ElementModifie(ElementDevis e) => origineElements.TryGetValue(e, out var o) && o != EtatElement.De(e);

    public EtatLigne? OrigineLigne(LigneFabrication l) => origineLignes.GetValueOrDefault(l);
    public bool BoiteModifiee(LigneFabrication l, char b) =>
        origineLignes.TryGetValue(l, out var o) && o.Boite(b) != EtatLigne.De(l).Boite(b);
    public bool BoiteSaisie(LigneFabrication l, char b) => boitesSaisies.Contains((l, b));

    public decimal ReponseOrigine(RubriqueChoisie r, int i) => origineReponses.TryGetValue(r, out var o) ? o[i] : 0;

    // ---------- Recette du 13/11 : commentaire de chaque ligne de fabrication (D60002.DDCOMF, 10 caractères, comme DEV100) ----------
    public const int LongueurCommentaire = 10;
    private readonly Dictionary<LigneFabrication, string> origineCommentaires = [];

    public static string Commentaire(LigneFabrication l) => (l.Commentaire ?? "").TrimEnd();
    public string CommentaireOrigine(LigneFabrication l) => origineCommentaires.GetValueOrDefault(l) ?? "";
    public bool CommentaireModifie(LigneFabrication l) => origineCommentaires.TryGetValue(l, out var o) && o != Commentaire(l);

    public void SaisirCommentaire(LigneFabrication l, string commentaire)
    {
        var c = commentaire.Trim();
        l.Commentaire = c.Length > LongueurCommentaire ? c[..LongueurCommentaire] : c;
    }

    // ---------- Texte technique du devis (D50002, écran 2 de DEV100 : 6 lignes de 40), recette du 27/11 ----------
    public const int LignesTexteTechniqueMax = 6;
    public const int LongueurTexteTechnique = 40;

    private static string[] LignesTexteTechnique(TexteTechnique t) =>
        [t.Ligne1 ?? "", t.Ligne2 ?? "", t.Ligne3 ?? "", t.Ligne4 ?? "", t.Ligne5 ?? "", t.Ligne6 ?? ""];

    public IReadOnlyList<string> LignesTexteTechniqueSaisies => LignesTexteTechnique(Devis.texteTechniqueDetail ??= new TexteTechnique());
    public string TexteTechniqueOrigine(int i) => origineTexteTechnique[i];
    public bool TexteTechniqueModifie => !LignesTexteTechniqueSaisies.SequenceEqual(origineTexteTechnique);

    // ---------- Outils de l'élément (D6001C), recette du 27/11 ----------
    // TPTOUT du type de produit du devis : « 1 » outils (FOU001P), « 2 » formes de découpe (FDD010), sinon libre
    public string ControleOutil => Devis.typeProduit?.ControleOutil ?? "";

    public int Outil(ElementDevis e, int rang) => rang switch { 0 => e.codeOutil, 1 => e.codeOutil1, _ => e.codeOutil2 };

    public int OutilOrigine(ElementDevis e, int rang) => origineElements.TryGetValue(e, out var o)
        ? rang switch { 0 => o.Outils.Outil, 1 => o.Outils.Supplementaire1, _ => o.Outils.Supplementaire2 } : 0;

    public void SaisirOutil(ElementDevis e, int rang, int outil)
    {
        switch (rang)
        {
            case 0: e.codeOutil = outil; break;
            case 1: e.codeOutil1 = outil; break;
            default: e.codeOutil2 = outil; break;
        }
    }

    public void SaisirTexteTechnique(int i, string texte)
    {
        var v = (texte ?? "").TrimEnd();
        if (v.Length > LongueurTexteTechnique) v = v[..LongueurTexteTechnique];
        AppliquerTexteTechnique(LignesTexteTechniqueSaisies.Select((l, k) => k == i ? v : l).ToArray());
    }

    private void AppliquerTexteTechnique(string[] l)
    {
        var t = Devis.texteTechniqueDetail ??= new TexteTechnique();
        (t.Ligne1, t.Ligne2, t.Ligne3, t.Ligne4, t.Ligne5, t.Ligne6) = (l[0], l[1], l[2], l[3], l[4], l[5]);
    }

    public int NombreModifications =>
        (QuantiteModifiee ? 1 : 0) + ModificationsLivraison + EtatEntete.De(Devis).Differences(origineEnteteDevis)
        + (TexteTechniqueModifie ? 1 : 0)
        + origineElements.Count(x => x.Value != EtatElement.De(x.Key))
        + boitesSaisies.Count
        + origineCommentaires.Count(x => x.Value != Commentaire(x.Key))   // recette du 13/11 : commentaire des lignes (DDCOMF)
        + origineReponses.Sum(x => x.Value.Where((v, i) => v != x.Key.Reponses[i]).Count())
        + EtatRecap.De(Devis).Differences(origineRecap)
        + origineStructures.Keys.Sum(RubriquesModifiees)
        + machinesEnAttente.Count                          // 23/11 : machine choisie, pas encore appliquée
        + lignesAjoutees.Count + lignesSupprimees.Count    // lignes ajoutées / supprimées à la main
        + originePrix.Count(x => PrixEtLibelle(x.Key) != x.Value)   // prix / libellé modifiés par double clic
        + ModificationsElements
        + (CoefficientsModifies ? 1 : 0) + (MargesModifiees ? 1 : 0);    // lot S5d

    public void ModifierQuantite(int quantite)
    {
        if (quantite <= 0) return;
        Devis.Quantite = quantite;
        // DEV100 : adresse de facturation ou routeur, la première livraison suit la quantité du devis
        if ((Devis.enlevementAlivrer ?? "").Trim() == "A" && (Devis.DestinationFacturation ?? "").Trim() is "F" or "R" && Livraisons.Count > 0)
            Livraisons[0].Quantite = quantite;
        Recalculer();
    }

    // Modification d'une donnée de l'élément (la page a déjà affecté la valeur) : nouveau calcul
    public void ElementChange() => Recalculer();

    // Recette du 18/11 (Dennis) : provenance du papier (E9PROV, contrôle 566 : C, N, S ou F ; à blanc sans papier)
    public void ChangerProvenance(ElementDevis e, string code)
    {
        code = code.Trim().ToUpperInvariant();
        if (code is not ("C" or "N" or "S" or "F") || EtatPapier.De(e).SansPapier) return;
        e.support ??= new SupportDevis();
        e.support.Provenance = code;
        e.Provenance = code;
        Recalculer();
    }

    public void SaisirBoite(LigneFabrication l, char b, decimal valeur)
    {
        AffecterBoite(l, b, valeur);
        Recalculer();
    }

    private void AffecterBoite(LigneFabrication l, char b, decimal valeur)
    {
        switch (b)
        {
            case 'N': l.Nombre = valeur; break;
            case 'T': l.TempsUnitaire = valeur; break;
            case 'C': l.Cadence = valeur; break;
            case 'Q': l.Quantite = valeur; break;
            default: l.Diviseur = valeur; break;
        }
        // Une boîte remise à sa valeur d'origine redevient « calculée »
        if (origineLignes.TryGetValue(l, out var o) && o.Boite(b) == valeur) boitesSaisies.Remove((l, b));
        else boitesSaisies.Add((l, b));
    }

    // Réponse d'une rubrique : null si acceptée (nouveau calcul), sinon le message (contrôles du questionnaire DEV10007)
    public string? SaisirReponse(RubriqueChoisie r, int i, decimal valeur)
    {
        if (r.rubrique is not null && ControlerReponse(r.rubrique, i, valeur) is { } erreur) return erreur;
        r.Reponses[i] = valeur;
        Recalculer();
        return null;
    }

    // Revue du 17/11 : réponses de plusieurs rubriques saisies dans la fenêtre des rubriques : toutes contrôlées, un seul calcul
    public string? SaisirReponses(IReadOnlyList<ReponsesRubrique> reponses)
    {
        foreach (var r in reponses)
            for (var i = 0; i < 5; i++)
                if (r.Rubrique.rubrique is not null && ControlerReponse(r.Rubrique.rubrique, i, r.Reponses[i]) is { } erreur)
                    return $"Rubrique {r.Rubrique.rubrique.Id} : {erreur}";
        foreach (var r in reponses)
            Array.Copy(r.Reponses, r.Rubrique.Reponses, 5);
        Recalculer();
        return null;
    }

    public void ChangerTaux(bool actuels)
    {
        TauxActuels = actuels;
        Recalculer();
    }

    // Retour aux valeurs d'origine (sans relire la base)
    public void Annuler()
    {
        // Lot S3c-3 : copies retirées, éléments supprimés rétablis, désignations, textes et frais d'origine
        // Lot S5a : les éléments vierges d'un nouveau devis (présents à l'ouverture) restent à créer
        liens.Clear();   // recette du 01/12 : plus de copie liée
        foreach (var c in sources.Keys.Where(x => !origineOrdre.Contains(x)).ToList())
        {
            Oublier(c);
            sources.Remove(c);
        }
        Devis.Elements.Clear();
        Devis.Elements.AddRange(origineOrdre);
        dernierElement = Devis.Elements.Select(x => x.Id).DefaultIfEmpty(0).Max();
        foreach (var (e, d) in origineDesignations) e.Designation = d;
        foreach (var (e, t) in origineTextes) e.TexteLibre = ElementsDevis.CopierTexte(t);
        Devis.TexteLibre = ElementsDevis.CopierTexte(origineTexteDevis);
        FraisAnnexes = origineFrais.Select(x => x.Copie()).ToList();
        CoefficientsPrix = origineCoefficients;                              // lot S5d
        coefsPostes = new Dictionary<string, decimal>(origineMarges);
        Devis.Quantite = quantiteOrigine;
        foreach (var (e, o) in origineElements)
        {
            e.Quantite = o.Quantite; e.ElementsIdentiques = o.ElementsIdentiques; e.Poses = o.Poses; e.Pages = o.Pages;
            e.CouleursRecto = o.CouleursRecto; e.CouleursVerso = o.CouleursVerso; e.CouleursBascule = o.CouleursBascule;
            e.VersoIdentique = o.VersoIdentique; e.RectoVersoIdentique = o.VersoIdentique == "O";
            e.PlaquesDifferentes = o.PlaquesDifferentes; e.CouleursDifferentes = o.CouleursDifferentes;
            if (e.formatFini is not null) { e.formatFini.Largeur = o.LargeurFini; e.formatFini.Hauteur = o.HauteurFini; e.formatFini.Cote3 = o.Cote3Fini; }
            if (e.formatTirage is not null) { e.formatTirage.Largeur = o.LargeurTirage; e.formatTirage.Hauteur = o.HauteurTirage; }
            e.GacheVariable = o.GacheVariable; e.ToursGacheFixe = o.ToursGacheFixe;
            if (EtatPapier.De(e) != o.Papier) o.Papier.Appliquer(e, referentiel);
            ImpositionDevis.Appliquer(o.Imposition, e);   // lot S3c-7
            (e.codeOutil, e.codeOutil1, e.codeOutil2) = o.Outils;   // recette du 27/11
        }
        // Lot S3c-1 : machine et lignes d'origine (impression et rubriques liées à la machine)
        machinesEnAttente.Clear();
        foreach (var (e, st) in origineStructures) st.Restaurer(e);
        origineStructures.Clear();
        lignesAjoutees.Clear();
        lignesSupprimees.Clear();
        foreach (var (l, p) in originePrix) RestaurerPrix(l, p);
        originePrix.Clear();
        foreach (var (l, o) in origineLignes)
        {
            l.Nombre = o.Nombre; l.TempsUnitaire = o.Temps; l.Cadence = o.Cadence; l.Quantite = o.Quantite; l.Diviseur = o.Diviseur;
        }
        foreach (var (r, o) in origineReponses) Array.Copy(o, r.Reponses, o.Length);
        boitesSaisies.Clear();
        origineEntete.Appliquer(Devis);
        origineEnteteDevis.Appliquer(Devis);
        AppliquerTexteTechnique(origineTexteTechnique);
        origineRecap.Appliquer(Devis, referentiel.UnitesVente);
        ForcerElements = false;
        NoterImpression();
        Livraisons.Clear();
        Livraisons.AddRange(origineLivraisons.Select(l => l.Copie()));
        Recalculer();
    }

    // ---------- Papier et machine d'impression (lot S3c-1) ----------
    public IReadOnlyList<MachineImpression> MachinesImpression => referentiel.MachinesImpression;
    public IReadOnlyList<SousSorte> SousSortes => referentiel.SousSortes;
    public bool ImpressionReconstituee(ElementDevis e) => origineStructures.ContainsKey(e);

    // Choix fait dans la fenêtre du papier : null si appliqué (nouveau calcul), sinon le message
    public string? ChoisirPapier(ElementDevis e, ChoixPapier choix)
    {
        var actuel = EtatPapier.De(e);
        var provenance = e.support?.Provenance ?? "";
        EtatPapier nouveau;
        if (choix.SansPapier)
        {
            nouveau = PapierMachineDevis.SansPapier(actuel);
            // Recette du 25/11 : « Élément sans papier » coché dans le papier non codé : grammage, format et épaisseur saisis
            // (DEV100 les exige pour une sorte « * » : SPCTR4)
            if (choix.NonCode is { } z)
                nouveau = nouveau with
                {
                    Grammage = z.Grammage, Laize = z.Laize, Hauteur = z.Hauteur, FeuilleOuBobine = z.Hauteur > 0 ? "F" : "B",
                    Epaisseur = Math.Max(0, z.Epaisseur), UniteEpaisseur = z.UniteEpaisseur.Trim(),
                };
        }
        else if (choix.Code is { } p) nouveau = PapierMachineDevis.PapierCode(actuel, p, provenance);
        else if (choix.NonCode is { } n)
        {
            var (papier, erreur) = PapierMachineDevis.PapierNonCode(actuel, referentiel, n.Sorte, n.SousSorte, n.Grammage, n.Coloris,
                n.Laize, n.Hauteur, n.Prix, n.Unite, provenance, n.Epaisseur, n.UniteEpaisseur);
            if (papier is null) return erreur;
            nouveau = papier;
        }
        else return "Aucun papier choisi";
        nouveau.Appliquer(e, referentiel);
        Recalculer();
        return null;
    }

    // Prix et unité d'achat du papier, modifiables après le choix (la page relance le calcul)
    public void AffecterPrixPapier(ElementDevis e, decimal prix, string unite) =>
        (EtatPapier.De(e) with { PrixAchat = prix, UniteAchat = unite.Trim().ToUpperInvariant() }).Appliquer(e, referentiel);

    // ---------- Prix du papier et gâche fixe d'un élément (« Px pap/gâche fixe » de l'ancien NetPrint, recette du 25/11) ----------
    // Papier modifiable : ni « sans papier », ni fourni par le client
    public string? RaisonSansPrixPapier(ElementDevis e) =>
        e.SansPapier || EtatPapier.De(e).SansPapier || EtatPapier.De(e).Sorte == "" ? "Élément sans papier"
        : ImpositionDevis.Zones(e).Provenance.Trim() == "C" ? "Papier fourni par le client" : null;

    public IReadOnlyList<string> UnitesAchat(ElementDevis e) =>
        EtatPapier.De(e) is { } p && (p.FeuilleOuBobine == "B" || p.Hauteur == 0) ? UnitesAchatBobine : UnitesAchatFeuille;

    // null si appliqué (nouveau calcul), sinon le message ; contrôles du récapitulatif papiers (SPFPAP)
    public string? AppliquerPrixPapierGache(ElementDevis e, decimal prix, string unite, int gacheFixe)
    {
        if (gacheFixe < 0) return "Tours de gâche fixe : valeur négative";
        if (gacheFixe > 999_999) return "Tours de gâche fixe : 6 chiffres au plus (DDNTRG)";
        if (RaisonSansPrixPapier(e) is null)
        {
            unite = unite.Trim().ToUpperInvariant();
            if (prix <= 0) return "Le prix du papier est obligatoire";
            if (!UnitesAchat(e).Contains(unite)) return $"Unité d'achat « {unite} » refusée ({string.Join(", ", UnitesAchat(e))})";
            AffecterPrixPapier(e, prix, unite);
        }
        e.ToursGacheFixe = gacheFixe;
        Recalculer();
        return null;
    }

    // ---------- Récapitulatif papiers (écran D4 de DEV100, F15, SPFPAP ; retour de Dennis du 24/11) ----------
    // Unités d'achat autorisées (tables UA1 / UA2 de DEV100)
    public static readonly IReadOnlyList<string> UnitesAchatFeuille = ["M2", "CM", "KG", "UN", "RA", "CK", "LM", "TO"];
    public static readonly IReadOnlyList<string> UnitesAchatBobine = ["M2", "CM", "KG", "ML", "CK", "TO"];

    // Fournisseurs proposés dans le récapitulatif (B500F actifs, comme la recherche F4 de DEV100)
    public IReadOnlyList<(int Id, string Nom)> FournisseursPapier =>
        [.. referentiel.FournisseursSousTraitance.Select(f => (f.Id, (f.RaisonSociale ?? "").Trim()))];

    // Une ligne par élément avec papier (DEV100 : TDE ≠ 9) ; poids (F4PDSP) et quantité à approvisionner
    // (F4APPR = (E4NTRG + E4NTR) / E4NBFT) du dernier calcul
    public IReadOnlyList<LigneRecapPapier> RecapPapier()
    {
        var lignes = new List<LigneRecapPapier>();
        foreach (var e in Elements)
        {
            var p = EtatPapier.De(e);
            if (e.SansPapier || p.SansPapier || p.Sorte == "") continue;
            var q = Resultat.Quantites.GetValueOrDefault(e);
            var coupeEn = e.NbFeuilles > 1 ? e.NbFeuilles : 1;
            var quantite = q is null ? 0 : (int)decimal.Truncate((decimal.Truncate(q.Ntrg) + decimal.Truncate(q.Ntr)) / coupeEn);
            var poids = q is null ? 0 : (int)decimal.Truncate(q.Pdsp);
            lignes.Add(new LigneRecapPapier(e, p.Sorte, p.SousSorte, p.Grammage, p.Coloris, p.Laize,
                p.FeuilleOuBobine == "B" ? 0 : p.Hauteur, (e.support?.sousSorte?.CodeNorme ?? "").Trim(), p.CodePapier, poids, quantite,
                p.PrixAchat, p.UniteAchat, p.ConditionnementNumerique, p.Fournisseur,
                FournitureClient: ImpositionDevis.Zones(e).Provenance.Trim() == "C",
                Bobine: p.FeuilleOuBobine == "B" || p.Hauteur == 0));
        }
        return lignes;
    }

    // Validation du récapitulatif (contrôles de SPFPAP, dans l'ordre des lignes) : null si appliqué (nouveau calcul), sinon
    // le message de la première ligne refusée. Fourniture client : prix, unité, conditionnement et fournisseur à zéro.
    public string? AppliquerRecapPapier(IReadOnlyList<SaisieRecapPapier> saisies)
    {
        var fournisseurs = referentiel.FournisseursSousTraitance.Select(f => f.Id).ToHashSet();
        foreach (var x in saisies)
        {
            var ligne = RecapPapier().FirstOrDefault(l => ReferenceEquals(l.Element, x.Element));
            if (ligne is null || ligne.FournitureClient) continue;
            var nom = $"Papier de l'élément {x.Element.Id}";
            var unite = x.UniteAchat.Trim().ToUpperInvariant();
            if (x.PrixAchat <= 0) return $"{nom} : le prix est obligatoire";                                        // 23
            var unites = ligne.Bobine ? UnitesAchatBobine : UnitesAchatFeuille;
            if (!unites.Contains(unite)) return $"{nom} : unité d'achat « {unite} » refusée ({string.Join(", ", unites)})";   // 22
            if (!ligne.Bobine && x.Conditionnement <= 0) return $"{nom} : le conditionnement est obligatoire";        // 24
            if (x.Fournisseur > 0 && !fournisseurs.Contains(x.Fournisseur)) return $"{nom} : fournisseur {x.Fournisseur} inconnu";   // 21
        }
        foreach (var x in saisies)
        {
            var ligne = RecapPapier().FirstOrDefault(l => ReferenceEquals(l.Element, x.Element));
            if (ligne is null) continue;
            var p = EtatPapier.De(x.Element);
            var nouveau = ligne.FournitureClient
                ? p with { PrixAchat = 0, UniteAchat = "", ConditionnementNumerique = 0, Fournisseur = 0 }
                : p with
                {
                    PrixAchat = x.PrixAchat, UniteAchat = x.UniteAchat.Trim().ToUpperInvariant(),
                    ConditionnementNumerique = ligne.Bobine ? p.ConditionnementNumerique : x.Conditionnement, Fournisseur = x.Fournisseur,
                };
            nouveau.Appliquer(x.Element, referentiel);
        }
        Recalculer();
        return null;
    }

    // Changement de machine d'impression : null si fait (impression reconstituée, nouveau calcul), sinon le message
    // Lot S3c-4 : « *** » = élément sans impression ; formats de la machine contrôlés (SPMACH)
    // Remarque de Julien du 23/11 : une machine existante est gardée même si les couleurs, les formats ou les rubriques ne
    // la permettent pas encore (message affiché, enregistrement refusé tant que l'élément n'est pas complété) ; seule une
    // machine inexistante (1678) ou un élément sans impression impossible sont refusés tout de suite
    public string? ChangerMachine(ElementDevis e, string code)
    {
        code = code.Trim();
        var actuelle = e.SansImpression ? PapierMachineDevis.SansImpression : (e.machineImpression?.Id ?? "").Trim();
        if (actuelle == code)
        {
            if (machinesEnAttente.Remove(e)) Recalculer();   // retour à la machine en place : plus rien en attente
            return null;
        }
        var erreur = PapierMachineDevis.ControlerMachine(e, referentiel, code, out var machine, out _, out var liens);
        if (erreur is not null)
        {
            if (machine is null) return erreur;
            machinesEnAttente[e] = (code, erreur);
            Recalculer();
            return null;
        }
        machinesEnAttente.Remove(e);
        AppliquerMachine(e, machine, liens);
        Recalculer();
        return null;
    }

    private void AppliquerMachine(ElementDevis e, MachineImpression? machine, Dictionary<RubriqueChoisie, LienRubriqueMachine> liens)
    {
        if (!origineStructures.ContainsKey(e)) origineStructures[e] = StructureImpression.De(e);
        PapierMachineDevis.ChangerMachine(e, referentiel, Charge.PerteBobine, machine, liens, Hypothese);
        // Boîtes saisies sur des lignes qui n'existent plus ; cadence de roulage recalculée (saisie écrasée)
        var lignes = MoteurDevis.Lignes(e).ToHashSet();
        boitesSaisies.RemoveWhere(x => x.Ligne.Element == e && (!lignes.Contains(x.Ligne) || x.Boite == 'C' && e.LignesImpression.Contains(x.Ligne)));
        erreursImpression.Remove(e);
        etatsImpression[e] = EtatImpression(e);
    }

    // Machine affichée dans la zone : celle en attente, sinon celle de l'élément
    public string MachineAffichee(ElementDevis e) =>
        machinesEnAttente.TryGetValue(e, out var a) ? a.Code
        : e.SansImpression ? PapierMachineDevis.SansImpression : (e.machineImpression?.Id ?? "").Trim();

    public bool MachineEnAttente(ElementDevis e) => machinesEnAttente.ContainsKey(e);

    // Nouvel essai des machines en attente (couleurs, formats complétés) : faite dès que les contrôles passent
    private void EssayerMachinesEnAttente()
    {
        foreach (var (e, (code, _)) in machinesEnAttente.ToList())
        {
            if (!Devis.Elements.Contains(e)) { machinesEnAttente.Remove(e); continue; }
            var erreur = PapierMachineDevis.ControlerMachine(e, referentiel, code, out var machine, out _, out var liens);
            if (erreur is not null) { machinesEnAttente[e] = (code, erreur); continue; }
            machinesEnAttente.Remove(e);
            AppliquerMachine(e, machine, liens);
        }
    }

    // ---------- Impression : couleurs, cadence, formats (lot S3c-4) ----------
    private static (int[] Couleurs, object Cadence, int Identiques) EtatImpression(ElementDevis e) =>
        (ImpressionDevis.Couleurs(e), ImpressionDevis.CleCadence(e), e.ElementsIdentiques);

    private void NoterImpression()
    {
        etatsImpression.Clear();
        erreursImpression.Clear();
        etatsImposition.Clear();
        erreursImposition.Clear();
        foreach (var e in Devis.Elements) etatsImpression[e] = EtatImpression(e);
        foreach (var e in Devis.Elements) etatsImposition[e] = ImpositionDevis.Zones(e);
        enteteCadence = (Devis.Quantite, Devis.GacheVariable);
    }

    // SPMODR : couleurs changées depuis le dernier calcul : impression reconstituée (IMPIMP = 'C') ; données de cadence
    // changées (élément, quantité ou gâche du devis) : cadence des lignes de roulage recalculée (IMPIMP = 'R').
    // Une cadence saisie à la main sur une ligne de roulage est alors écrasée, comme dans DEV100.
    private void ReconstituerImpression()
    {
        EssayerMachinesEnAttente();   // 23/11 : machine gardée en attente de couleurs / formats
        // Hypothèses automatiques (SPMODR) : cadences recalculées seulement si cRecCad = 'O' ; la gâche fixe est alors
        // gardée (savntrg restaurée après CDET10 : mode hypothèse de ReconstituerGacheFixe). Lot S5g.
        if (hypotheseAuto && !RecalculCadencesHypotheses) { NoterImpression(); return; }
        var entete = (Devis.Quantite, Devis.GacheVariable);
        var enteteChange = entete != enteteCadence;
        enteteCadence = entete;
        foreach (var e in Devis.Elements.Where(x => x.Id < 31).ToList())
        {
            var etat = EtatImpression(e);
            if (!etatsImpression.TryGetValue(e, out var prec)) { etatsImpression[e] = etat; continue; }
            var couleurs = ImpressionDevis.CouleursDifferentes(prec.Couleurs, etat.Couleurs);
            if (!couleurs) erreursImpression.Remove(e);
            var cadence = enteteChange || !prec.Cadence.Equals(etat.Cadence);
            if (!couleurs && !cadence) continue;
            // Lot S3c-6 : élément sans impression : gâche des rubriques reconstituée (IMPIMP 'R'), remise à 0 au changement
            // de couleurs (IMPIMP 'C', bilan nul des rubriques 'U'), comme DEV100 ; CDET10
            if (e.SansImpression)
            {
                PapierMachineDevis.ReconstituerGacheFixe(e, Charge.PerteBobine, prec.Identiques, rubriques: !couleurs, Hypothese,
                    referentiel.RetirationDeduiteDeLaGache);
                erreursImpression.Remove(e);
                etatsImpression[e] = etat;
                continue;
            }
            if (e.machineImpression is null) { etatsImpression[e] = etat; continue; }
            if (couleurs)
            {
                if (PapierMachineDevis.ControlerCouleurs(e, referentiel) is { } erreur)
                {
                    erreursImpression[e] = erreur;      // état non noté : nouvel essai au prochain calcul
                    continue;
                }
                erreursImpression.Remove(e);
                if (!origineStructures.ContainsKey(e)) origineStructures[e] = StructureImpression.De(e);
                PapierMachineDevis.ReconstituerCouleurs(e, referentiel, Charge.PerteBobine, prec.Couleurs, Hypothese);
                var lignes = MoteurDevis.Lignes(e).ToHashSet();
                boitesSaisies.RemoveWhere(x => x.Ligne.Element == e && !lignes.Contains(x.Ligne));
            }
            else new MoteurDevis(referentiel, Charge.PerteBobine).RecalculerCadence(e);
            // Lot S3c-5 : gâche fixe reconstituée (IMPIMP 'C' / 'R'), × éléments identiques / ancien nombre si les
            // frais fixes ne sont pas multipliés ; lot S3c-6 : changement de couleurs = gâche de l'impression seule,
            // hypothèse = gâche gardée (CDET10 seul), comme DEV100
            PapierMachineDevis.ReconstituerGacheFixe(e, Charge.PerteBobine, prec.Identiques, rubriques: !couleurs, Hypothese,
                referentiel.RetirationDeduiteDeLaGache);
            boitesSaisies.RemoveWhere(x => x.Boite == 'C' && e.LignesImpression.Contains(x.Ligne));
            etatsImpression[e] = etat;
        }
    }

    // ---------- Imposition (lot S3c-7, SPCTR4 / SPIMPF de DEV100) ----------
    private static EcritureImposition ImpositionEcrite(ZonesImposition z) => new(z.PosesLargeur, z.PosesHauteur, z.Sens,
        z.TypeBascule, z.NbFeuilles, z.LargeurOuvert, z.HauteurOuvert, z.BordFeuille, z.PrisePince, z.FinPression,
        z.TypePli, z.FondPerdu, z.TailleFondPerdu, z.Depassant, z.TailleDepassant);

    // ---------- Type de pli (lot S3c-9) ----------
    public IReadOnlyList<(string Code, string Libelle)> TypesPli => referentiel.TypesPli;

    // Format ouvert calculé par le type de pli (SPFMOU), affiché quand il n'est pas saisi en plat (non enregistré)
    public string? FormatOuvertCalcule(ElementDevis e)
    {
        if (!Precalculs.EstPlat(e.devis) || (e.formatOuvert?.Largeur ?? 0) != 0 || (e.formatOuvert?.Hauteur ?? 0) != 0) return null;
        if (string.IsNullOrWhiteSpace(e.TypePli)) return null;
        decimal lrff = e.formatFini?.Largeur ?? 0, haff = e.formatFini?.Hauteur ?? 0;
        if (lrff == 0 && haff == 0) { lrff = e.devis?.formatFini?.Largeur ?? 0; haff = e.devis?.formatFini?.Hauteur ?? 0; }
        if (PoucesDevis.EstPouces(e.devis?.CodeHauteur)) haff = PoucesDevis.Pouce2(PoucesDevis.Hau(haff));
        var fo = FormatOuvertPli.Calculer(lrff, haff, e.TypePli, e.Pages, e.TailleFondPerdu, e.Depassant ?? "", e.TailleDepassant,
            referentiel.GetPli);
        if (!fo.PliTrouve)
            return $"Pli « {e.TypePli.Trim()} » / {e.Pages} pages / orientation {FormatOuvertPli.Orientation(lrff, haff)} absent de la table des plis : format ouvert à saisir";
        if (fo.Largeur == 0 || fo.Hauteur == 0) return "Coefficient du type de pli nul : format ouvert à saisir";
        return $"Format ouvert calculé par le pli : {fo.Largeur:0.##} × {fo.Hauteur:0.##} mm (avant fonds perdus)";
    }

    internal void NoterPapiers(string sorte, string sousSorte, IReadOnlyList<PapierCatalogue> papiers) =>
        papiersSorte[(sorte.Trim(), sousSorte.Trim())] = papiers;

    internal IReadOnlyList<(string Sorte, string SousSorte)> SortesPapier =>
        [.. Devis.Elements.Select(x => ((x.Sorte ?? "").Trim(), (x.SousSorte ?? "").Trim()))
            .Where(x => x.Item1 is not ("" or "*") && !papiersSorte.ContainsKey(x)).Distinct()];

    private IReadOnlyList<PapierCatalogue> PapiersSorte(string sorte, string sousSorte) =>
        papiersSorte.GetValueOrDefault((sorte, sousSorte)) ?? [];

    // Imposition refaite quand une zone lue par l'imposition a changé depuis le dernier contrôle (comme l'entrée de
    // l'écran 4 de DEV100) ; un élément refusé garde son message jusqu'à la prochaine modification de ses zones.
    private void Imposer()
    {
        foreach (var e in Devis.Elements.Where(x => x.Id < 31))
        {
            // Lot S5d : SPCTR4 (l. 14009) : nombre d'éléments identiques nul ou négatif → 1
            if (e.ElementsIdentiques <= 0) e.ElementsIdentiques = 1;
            var zones = ImpositionDevis.Zones(e);
            if (!etatsImposition.TryGetValue(e, out var avant)) { etatsImposition[e] = zones; continue; }
            if (zones == avant) { erreursImposition.Remove(e); continue; }
            if (erreursImposition.TryGetValue(e, out var refus) && refus.Zones == zones) continue;
            var resultat = ImpositionDevis.Imposer(zones, avant, ImpositionDevis.Contexte(e, PapiersSorte, referentiel.GetPli));
            ImpositionDevis.Appliquer(zones, e);
            // Papier codé trouvé : fiche reprise (prix, fournisseur…), comme SPRPAP
            if (resultat.Papier is { } p)
                PapierMachineDevis.PapierCode(EtatPapier.De(e), p, e.support?.Provenance ?? "").Appliquer(e, referentiel);
            if (resultat.Ok)
            {
                erreursImposition.Remove(e);
                etatsImposition[e] = ImpositionDevis.Zones(e);
            }
            else erreursImposition[e] = (ImpositionDevis.Zones(e), resultat.Message!);
        }
    }

    // Erreur d'impression d'un élément : couleurs refusées (9010, 44) ou formats hors de la machine (SPMACH), bloquante ;
    // lot S3c-7 : imposition refusée
    public string? ErreurImpression(ElementDevis e) =>
        machinesEnAttente.TryGetValue(e, out var att) ? $"{att.Message} : machine {att.Code} gardée, à compléter avant l'enregistrement"
        : e.Id < 31 && ImpositionDevis.ControlerZonesElement(e.Pages, e.FondPerdu, e.Depassant) is var cz and not 0 ? ImpositionDevis.Message(cz)
        : erreursImposition.TryGetValue(e, out var mi) ? mi.Message
        : erreursImpression.TryGetValue(e, out var m) ? m
        : e.SansImpression ? null
        : ImpressionDevis.ControlerFormats(e, e.machineImpression);

    // Recette du 19/11 (Dennis) : contrôle 2407 de SPCTR4 (DEV100 l. 13605-13620) : papier dont la sous-sorte (AE0004.TNORM)
    // n'est pas à la norme du devis (DENORM), sauf sous-sorte « ignorer la norme » (TIGNOR = O). Dans DEV100, c'est un
    // avertissement : affiché une fois, la validation suivante passe. Ici : signalé, sans bloquer l'enregistrement.
    public IReadOnlyList<string> AvertissementsElements => [.. Devis.Elements.Where(x => x.Id < 31)
        .Select(x => AvertissementNorme(x) is { } m ? $"élément {x.Id} : {m}" : null).OfType<string>()];

    public string? AvertissementNorme(ElementDevis e) => ControleNormePapier(Devis.norme?.code, e.SansPapier ? null : e.support?.sousSorte);

    internal static string? ControleNormePapier(string? normeDevis, SousSorte? sousSorte)
    {
        var norme = (normeDevis ?? "").Trim().ToUpperInvariant();
        if (norme == "" || sousSorte is null || sousSorte.IgnorerNorme) return null;
        return (sousSorte.CodeNorme ?? "").Trim().ToUpperInvariant() == norme ? null
            : $"le papier utilisé n'est pas à la norme du devis ({norme}) (2407)";
    }

    // Recette du 25/11 (Dennis) : un élément ajouté (ou d'un nouveau devis) doit recevoir un papier : code, non codé (999999)
    // ou « Sans papier » ; tant qu'il n'en a pas, on ne quitte pas l'élément et le devis ne s'enregistre pas
    public bool PapierManquant(ElementDevis e) =>
        e.Id < 31 && EstVierge(e) && !e.SansPapier && EtatPapier.De(e).Sorte == "";

    public IReadOnlyList<string> ErreursElements =>
        [.. Devis.Elements.Where(x => x.Id < 31).Select(x => ErreurImpression(x) is { } m ? $"élément {x.Id} : {m}" : null).OfType<string>(),
         .. Devis.Elements.Where(PapierManquant).Select(x => $"élément {x.Id} : papier non renseigné"),
         .. AucunElementComplete ? [ElementCompleteManquant] : Array.Empty<string>()];

    // Règle de David (recette du 13/11) : un devis n'est enregistrable qu'avec au moins un élément complété (descriptif,
    // rubriques et réponses), c'est-à-dire au moins une ligne de fabrication (D60002) valorisée
    internal const string ElementCompleteManquant =
        "aucun élément complété : il faut au moins une ligne de fabrication valorisée (rubriques et réponses de l'élément)";

    // Un devis existant qui n'avait déjà aucune ligne valorisée à l'ouverture (forfait « Le tout », devis repris de DEV100…)
    // reste modifiable : la règle ne bloque pas sa modification ni sa réactualisation
    private bool AucunElementComplete =>
        !ElementCompleteDans(Resultat)
        && !(Mode is ModeSaisie.Modifier or ModeSaisie.Reactualisation && !completA_l_ouverture);

    private bool completA_l_ouverture;   // relevé au premier calcul de l'ouverture

    private bool ElementCompleteDans(ResultatCalculDevis? resultat) =>
        resultat is not null && Devis.Elements.Where(x => x.Id < 31).SelectMany(MoteurDevis.Lignes)
            .Any(l => resultat.Lignes.TryGetValue(l, out var r) && r.Valeur != 0);

    // ---------- Rubriques d'un élément (lot S3c-2) ----------
    public IReadOnlyList<CaseRubrique> CasesRubriques(ElementDevis e) => RubriquesDevis.Cases(Devis, e, referentiel);

    public string? ControlerChoixRubriques(ElementDevis e, IReadOnlyCollection<int> choisies) =>
        RubriquesDevis.ControlerChoix(Devis, e, referentiel, choisies, CasesRubriques(e));

    public string? ControlerReponse(Rubrique rub, int i, decimal valeur) =>
        i is < 0 or > 4 ? null : RubriquesDevis.ControlerReponse(RubriquesDevis.Questions(rub)[i], valeur, referentiel.MatiereSaisissable);

    // Recette du 13/11 : réponse « (F4) » = code matière d'un code de recherche (QuestionDefinition.codeRecherche) : matières
    // actives proposées à la saisie, par code
    public IReadOnlyList<(int Code, string Nom)> MatieresDeRecherche(string? codeRecherche)
    {
        var crd = (codeRecherche ?? "").Trim();
        if (crd == "") return [];
        if (matieresParRecherche.TryGetValue(crd, out var liste)) return liste;   // référentiel figé pendant la saisie
        return matieresParRecherche[crd] = [.. referentiel.Matieres.Where(m => !m.Supprimee && (m.CodeRecherche ?? "").Trim() == crd)
            .Select(m => (m.Id, (m.Nom ?? "").Trim())).DistinctBy(x => x.Id).OrderBy(x => x.Id)];
    }

    private readonly Dictionary<string, IReadOnlyList<(int Code, string Nom)>> matieresParRecherche = new(StringComparer.Ordinal);

    // Rubriques ajoutées ou retirées (avec les réponses des ajoutées) : null si appliqué (nouveau calcul), sinon le message
    public string? AppliquerRubriques(ElementDevis e, IReadOnlyCollection<int> choisies, IReadOnlyList<RubriqueAjoutee> ajoutees)
    {
        if (ControlerChoixRubriques(e, choisies) is { } erreur) return erreur;
        foreach (var a in ajoutees)
            if (referentiel.Rubriques.FirstOrDefault(x => x.Id == a.Code) is { } rub)
                for (var i = 0; i < 5; i++)
                    if (ControlerReponse(rub, i, a.Reponses[i]) is { } erreurReponse) return $"Rubrique {a.Code} : {erreurReponse}";
        var actuelles = RubriquesDevis.Choisies(e).Select(x => x.rubrique.Id).ToHashSet();
        if (actuelles.SetEquals(choisies)) return null;
        if (!origineStructures.ContainsKey(e)) origineStructures[e] = StructureImpression.De(e);
        RubriquesDevis.Appliquer(e, referentiel, Charge.PerteBobine, choisies, ajoutees, Hypothese);
        // Boîtes saisies sur des lignes qui n'existent plus
        var lignes = MoteurDevis.Lignes(e).ToHashSet();
        boitesSaisies.RemoveWhere(x => x.Ligne.Element == e && !lignes.Contains(x.Ligne));
        Recalculer();
        return null;
    }

    // ---------- Lignes ajoutées ou supprimées à la main (lot sous-traitance et recette du 18/11, DEV105) ----------
    // Opération, matière ou sous-traitance ajoutées depuis l'ouverture, et lignes d'origine supprimées ; l'élément est noté
    // dans origineStructures : toutes ses lignes D60002 sont réécrites à l'enregistrement (comme SPSOR), et restaurées à
    // l'abandon
    private readonly HashSet<LigneFabrication> lignesAjoutees = [];
    private readonly HashSet<LigneFabrication> lignesSupprimees = [];

    public IReadOnlyList<RegleCalcul> ReglesSousTraitance => SousTraitanceDevis.Regles(referentiel);
    public IReadOnlyList<RegleCalcul> ReglesOperation => LignesManuellesDevis.Regles(referentiel, "O");
    public IReadOnlyList<RegleCalcul> ReglesMatiere => LignesManuellesDevis.Regles(referentiel, "M");
    public IReadOnlyList<OperationSousTraitance> OperationsSousTraitance => referentiel.OperationsSousTraitance;
    public IReadOnlyList<Fournisseur> FournisseursSousTraitance => referentiel.FournisseursSousTraitance;
    public IReadOnlyList<OperationMachine> OperationsMachines => referentiel.OperationsMachines;
    public IReadOnlyList<Matiere> MatieresActives => referentiel.Matieres.Where(x => !x.Supprimee).OrderBy(x => x.Id).ToList();

    // Valeurs proposées des boîtes de la règle (SPPREC de DEV105 ; opération : temps et cadence standard du lien)
    public decimal[] ValeursProposees(ElementDevis e, string regle, string section = "", int operation = 0)
    {
        if (referentiel.GetRegle((regle ?? "").Trim()) is not { } rg) return new decimal[5];
        var ope = section.Trim() == "" ? null : LignesManuellesDevis.Operation(referentiel, section, operation);
        return LignesManuellesDevis.ValeursProposees(e, rg, ope, Charge.PerteBobine);
    }

    // Ligne ajoutée (contrôles de DEV105) : null si faite (nouveau calcul), sinon le message
    public string? AjouterSousTraitance(ElementDevis e, SaisieSousTraitance saisie)
    {
        var (ligne, erreurLigne) = SousTraitanceDevis.Creer(e, referentiel, saisie);
        return ligne is null ? erreurLigne : AjouterLigne(e, ligne);
    }

    public string? AjouterOperation(ElementDevis e, SaisieOperation saisie)
    {
        var (ligne, erreurLigne) = LignesManuellesDevis.CreerOperation(e, referentiel, saisie);
        return ligne is null ? erreurLigne : AjouterLigne(e, ligne);
    }

    public string? AjouterMatiere(ElementDevis e, SaisieMatiere saisie)
    {
        var (ligne, erreurLigne) = LignesManuellesDevis.CreerMatiere(e, referentiel, saisie);
        return ligne is null ? erreurLigne : AjouterLigne(e, ligne);
    }

    private string? AjouterLigne(ElementDevis e, LigneFabrication ligne)
    {
        if (!origineStructures.ContainsKey(e)) origineStructures[e] = StructureImpression.De(e);
        SousTraitanceDevis.Ajouter(e, ligne);
        lignesAjoutees.Add(ligne);
        Recalculer();
        return null;
    }

    // Option 4 de DEV100 : ligne d'une rubrique ou hors rubrique supprimée ; recette du 30/11 (Dennis, décision de Julien du
    // 01/12) : les lignes d'impression aussi. Elles reviennent quand l'impression est reconstituée (machine, couleurs changées).
    public bool LigneSupprimable(LigneFabrication l) => true;

    public void SupprimerLigne(ElementDevis e, LigneFabrication l)
    {
        if (!LigneSupprimable(l)) return;
        if (!origineStructures.ContainsKey(e)) origineStructures[e] = StructureImpression.De(e);
        if (!SousTraitanceDevis.Supprimer(e, l)) return;
        if (!lignesAjoutees.Remove(l)) lignesSupprimees.Add(l);
        boitesSaisies.RemoveWhere(x => x.Ligne == l);
        Recalculer();
    }

    public bool LigneAjoutee(LigneFabrication l) => lignesAjoutees.Contains(l);

    // Recette du 26/11 : ligne modifiée à la main (boîte saisie, prix ou commentaire) : DDMDIF = '*', comme TNMDIF de DEV100
    // (option M, DSFAB différent). À la réouverture, ses tableaux ne remplacent plus les valeurs saisies (MoteurDevis)
    public bool LigneForcee(LigneFabrication l) =>
        l.Forcee || boitesSaisies.Any(x => x.Ligne == l) || originePrix.ContainsKey(l) || CommentaireModifie(l);

    // ---------- Modification d'une ligne par double clic (recette du 18/11 après-midi : option 2 de DEV100) ----------
    // Prix et libellé d'origine des lignes dont ils ont été modifiés (restaurés à l'abandon ; l'élément est noté dans
    // origineStructures : ses lignes sont réécrites, avec ces colonnes, à l'enregistrement)
    private readonly Dictionary<LigneFabrication, (decimal Fixe, decimal Prop, decimal Qte, string Libelle)> originePrix = [];

    public static bool LigneModifiable(LigneFabrication l) => ModificationLigneDevis.Modifiable(l);
    public static LigneAModifier AModifier(LigneFabrication l) => ModificationLigneDevis.AModifier(l);

    // Contrôles de DEV105 puis boîtes, commentaire, libellé et prix appliqués : null si fait (nouveau calcul), sinon le message
    public string? ModifierLigne(LigneFabrication l, ModificationLigne m)
    {
        if (!ModificationLigneDevis.Modifiable(l)) return "Ligne non modifiable";
        var (erreurLigne, fixe, prop, qte) = ModificationLigneDevis.Controler(l, m);
        if (erreurLigne is not null) return erreurLigne;
        var avant = PrixEtLibelle(l);
        if (ModificationLigneDevis.AppliquerPrix(l, m, fixe, prop, qte))
        {
            originePrix.TryAdd(l, avant);
            if (!origineStructures.ContainsKey(l.Element)) origineStructures[l.Element] = StructureImpression.De(l.Element);
        }
        var boites = new[] { ('N', m.Nombre, l.ReponseNombre), ('T', m.Temps, l.ReponseTemps), ('C', m.Cadence, l.ReponseCadence),
            ('Q', m.Quantite, l.ReponseQuantite), ('D', m.Diviseur, l.ReponseDiviseur) };
        foreach (var (b, v, reponse) in boites)
            if (reponse == 0 && EtatLigne.De(l).Boite(b) != v) AffecterBoite(l, b, v);
        SaisirCommentaire(l, m.Commentaire);
        Recalculer();
        return null;
    }

    private static (decimal Fixe, decimal Prop, decimal Qte, string Libelle) PrixEtLibelle(LigneFabrication l) => l switch
    {
        LigneFabricationMatiere m => (m.PrixAchat, 0m, 0m, m.Libelle ?? ""),
        LigneFabricationSousTraitance s => (s.PrixFixe, s.PrixProp, s.QuantiteProp, s.operationSousTraitance?.Nom ?? ""),
        _ => (0m, 0m, 0m, ""),
    };

    private static void RestaurerPrix(LigneFabrication l, (decimal Fixe, decimal Prop, decimal Qte, string Libelle) p)
    {
        switch (l)
        {
            case LigneFabricationMatiere m:
                m.PrixAchat = p.Fixe; m.Libelle = p.Libelle;
                break;
            case LigneFabricationSousTraitance s:
                s.PrixFixe = p.Fixe; s.PrixProp = p.Prop; s.QuantiteProp = p.Qte;
                if (s.operationSousTraitance is { Operation: SousTraitanceDevis.NonCodee } ope) ope.Nom = p.Libelle;
                break;
        }
    }

    // Lignes ajoutées ou supprimées à la main dans l'élément depuis l'ouverture
    public int LignesModifiees(ElementDevis e) =>
        lignesAjoutees.Count(x => x.Element == e) + lignesSupprimees.Count(x => x.Element == e);

    // Nombre de rubriques ajoutées ou retirées depuis l'ouverture
    public int RubriquesModifiees(ElementDevis e)
    {
        if (!origineStructures.TryGetValue(e, out var st)) return 0;
        var actuelles = RubriquesDevis.Choisies(e).Select(x => x.rubrique.Id).ToHashSet();
        actuelles.SymmetricExceptWith(st.CodesRubriques);
        return actuelles.Count;
    }

    // Lignes d'un élément réécrites (machine changée) : ordre de DEV100 (CLASTN : séquence, type, référence), renumérotées
    private List<EcritureLigneComplete> LignesReecrites(ElementDevis e)
    {
        var r = Resultat;
        var ri = e.rubriqueImpression;
        var lignes = new List<(LigneFabrication L, int Rubrique, string Ap, decimal[]? Reponses, int RubriqueLigne)>();
        var liens = new Dictionary<LigneFabrication, LienRubriqueMachine>();   // lot S3c-2 : séquence et gâche de l'étape
        foreach (var l in e.LignesImpression) lignes.Add((l, 0, "I", null, l.modele?.NumeroLigne ?? 0));
        foreach (var rubc in e.EtapesProcess.SelectMany(x => x.RubriquesChoisies))
            foreach (var l in rubc.LignesFabrication)
            {
                // Lot sous-traitance : ligne hors rubrique (insérée à la main, SPMODL de DEV100) : DDAP = 'R'
                lignes.Add((l, rubc.rubrique?.Id ?? 0, rubc.rubrique is null ? "R" : "P", rubc.rubrique is null ? null : rubc.Reponses, 0));
                if (rubc.rubrique is not null && rubc.lienMachineUtilise is { } lien) liens[l] = lien;
            }
        return lignes.Select((x, i) => (x, i))
            .OrderBy(t => t.x.L.Sequence).ThenBy(t => t.x.L.GetTypeLigne(), StringComparer.Ordinal)
            .ThenBy(t => ReferenceLigne(t.x.L), StringComparer.Ordinal).ThenBy(t => t.i)
            .Select((t, rang) =>
            {
                var (l, rub, ap, rep, rubLigne) = t.x;
                (decimal Machine, decimal MainOeuvre)? taux = l is LigneFabricationOperation { operationMachine: not null } ? Taux(l) : null;
                var res = r.Lignes.GetValueOrDefault(l);
                return new EcritureLigneComplete(l.NumeroLigne, rang + 1, l.GetTypeLigne(), ReferenceLigne(l), l.regle?.Id ?? "",
                    l.Nombre, l.TempsUnitaire, l.Cadence, l.Quantite, l.Diviseur, rep, taux?.Machine, taux?.MainOeuvre,
                    res?.Base, res?.Resultat, res?.ResultatMp, res?.Valeur)
                {
                    Rubrique = rub, Ap = ap, RubriqueLigne = rubLigne, Sequence = l.Sequence, Commentaire = l.Commentaire ?? "",
                    TypeReponses = string.Concat(new[] { l.ReponseNombre, l.ReponseTemps, l.ReponseCadence, l.ReponseQuantite, l.ReponseDiviseur }
                        .Select(n => n is >= 1 and <= 9 ? (char)('0' + n) : ' ')),
                    Libelle = l switch
                    {
                        LigneFabricationOperation { operationMachine: { } op } => $"{op.section?.NomCourt?.Trim()} {op.Nom?.Trim()}".Trim(),
                        LigneFabricationMatiere { matiere: { } m } => (m.Nom ?? "").Trim(),
                        LigneFabricationMatiere mnc => (mnc.Libelle ?? "").Trim(),   // non codée (recette du 18/11)
                        LigneFabricationSousTraitance { operationSousTraitance: { } st } => (st.Nom ?? "").Trim(),
                        _ => "",
                    },
                    Atelier = l switch
                    {
                        LigneFabricationOperation { operationMachine: { } op } => (op.section?.Atelier ?? "").Trim(),
                        LigneFabricationMatiere => "M",
                        LigneFabricationSousTraitance => "S",
                        _ => "",
                    },
                    TypePrix = l is LigneFabricationOperation { operationMachine: { } o2 } ? (o2.TypeFrais ?? "").Trim() : "",
                    PrixBase = l switch
                    {
                        LigneFabricationOperation => (taux?.Machine ?? 0) + (taux?.MainOeuvre ?? 0),
                        LigneFabricationMatiere m => m.PrixAchat,
                        LigneFabricationSousTraitance s => s.PrixFixe,
                        _ => 0,
                    },
                    PrixProportionnel = l is LigneFabricationSousTraitance s2 ? s2.PrixProp : 0,
                    PrixModifies = originePrix.ContainsKey(l),   // recette du 18/11 : prix / libellé modifiés par double clic
                    Forcee = LigneForcee(l),
                    QuantiteProportionnelle = l is LigneFabricationSousTraitance s3 ? s3.QuantiteProp : 0,
                    Coefficient = l is LigneFabricationMatiere m2 ? m2.Coefficient : 1,
                    SequenceGache = ap == "I" ? ri?.SequenceGache : liens.GetValueOrDefault(l)?.SequenceGache,
                    GacheProgressive = ap == "I" ? ri?.GacheVariableEtape : liens.GetValueOrDefault(l)?.GacheVariableEtape,
                };
            }).ToList();
    }

    private static string ReferenceLigne(LigneFabrication l)
    {
        // Référence absente du paramétrage : rien d'écrit (GetReference rend « ? » pour l'affichage depuis le 19/11)
        return MoteurDevis.ReferenceManquante(l) ? "" : l.GetReference();
    }

    // ---------- Copie et suppression d'éléments, texte libre, frais annexes (lot S3c-3) ----------
    public bool EstCopie(ElementDevis e) => sources.ContainsKey(e);
    // Lot S5a : élément vierge ajouté (F6) ou élément d'un nouveau devis : écrit en entier à l'enregistrement
    public bool EstVierge(ElementDevis e) => sources.TryGetValue(e, out var source) && source == 0;
    public int ElementsCopies => sources.Count(x => x.Value != 0);
    public int ElementsAjoutes => sources.Count(x => x.Value == 0 && !origineOrdre.Contains(x.Key));
    // Nouveau devis : rien n'existe en base, aucune suppression à écrire
    private IEnumerable<ElementDevis> Supprimes => Mode == ModeSaisie.Creation ? Enumerable.Empty<ElementDevis>() : origineOrdre.Where(x => !Devis.Elements.Contains(x));
    public int ElementsSupprimes => Supprimes.Count();
    // Éléments renumérotés de 1 à n à l'enregistrement (SPSOR)
    public bool ElementsARenumeroter => Devis.Elements.Where((x, i) => x.Id != i + 1).Any();

    public int ModificationsElements =>
        ElementsCopies + ElementsAjoutes + ElementsSupprimes
        + Devis.Elements.Count(x => DesignationModifiee(x) || TexteModifie(x)) + PrepresseFaconnage.Count(TexteModifie)
        + (TexteModifie(null) ? 1 : 0) + (FraisModifies ? 1 : 0);

    // Pré-presse (31) et façonnage (32) : seul leur texte libre se modifie ici (D60004 RELMT 31 / 32), lot S3c-5
    private IEnumerable<ElementDevis> PrepresseFaconnage => new[] { Devis.Prepresse, Devis.Faconnage }.Where(x => x is not null);

    // Copie, désignation ou texte modifiés (élément signalé dans la page)
    public bool ElementAjouteOuModifie(ElementDevis e) => EstCopie(e) || DesignationModifiee(e) || TexteModifie(e);

    // F8 de DEV100 : copie complète de l'élément (modifications comprises, boîtes saisies gardées), ajoutée en fin de
    // liste, sous le n° suivant (renuméroté à l'enregistrement) ; Erreur renseignée si refusée
    public (ElementDevis? Copie, string? Erreur) CopierElement(ElementDevis e)
    {
        if (e.Id >= 31 || !Devis.Elements.Contains(e)) return (null, "Seul un élément du devis se copie (ni pré-presse ni façonnage)");
        if (Devis.Elements.Count >= ElementsDevis.Maximum) return (null, $"{ElementsDevis.Maximum} éléments au plus");
        if (dernierElement >= ElementsDevis.Maximum)
            return (null, "Plus de n° d'élément libre avant la renumérotation : enregistrez le devis, puis recommencez la copie");
        ElementDevis c;
        try { c = ElementsDevis.Copier(e, dernierElement + 1); }
        catch (InvalidOperationException ex) { return (null, ex.Message); }
        dernierElement++;
        sources[c] = sources.TryGetValue(e, out var source) ? source : e.Id;
        if (colonnesVierges.TryGetValue(e, out var colonnes)) colonnesVierges[c] = new(colonnes, StringComparer.OrdinalIgnoreCase);   // lot S5a
        origineElements[c] = EtatElement.De(c);
        foreach (var l in MoteurDevis.Lignes(c)) { origineLignes[l] = EtatLigne.De(l); origineCommentaires[l] = Commentaire(l); }
        foreach (var r in c.EtapesProcess.SelectMany(x => x.RubriquesChoisies)) origineReponses[r] = (decimal[])r.Reponses.Clone();
        foreach (var (ls, lc) in MoteurDevis.Lignes(e).Zip(MoteurDevis.Lignes(c)))
            foreach (var b in "NTCQD")
                if (boitesSaisies.Contains((ls, b))) boitesSaisies.Add((lc, b));
        NoterOrigine(c);
        Devis.Elements.Add(c);
        liens[c] = (e, ElementsDevis.Instantane(e));   // recette du 01/12 : copie liée à son origine jusqu'à l'enregistrement
        Recalculer();
        return (c, null);
    }

    // F6 de l'écran 4 de DEV100 (lot S5a) : élément vierge (SPAVDF) ajouté en fin de liste, sous le n° suivant (renuméroté
    // à l'enregistrement) ; Erreur renseignée si refusé
    public (ElementDevis? Element, string? Erreur) AjouterElement()
    {
        if (Devis.Elements.Count >= ElementsDevis.Maximum) return (null, $"{ElementsDevis.Maximum} éléments au plus");
        if (dernierElement >= ElementsDevis.Maximum)
            return (null, "Plus de n° d'élément libre avant la renumérotation : enregistrez le devis, puis recommencez l'ajout");
        if (Vierge(dernierElement + 1) is not { } e)
            return (null, "Paramètres du type de produit non trouvés (AA0002) : pas d'élément vierge (46)");
        dernierElement++;
        origineElements[e] = EtatElement.De(e);
        NoterOrigine(e);
        Devis.Elements.Add(e);
        Recalculer();
        return (e, null);
    }

    // Élément vierge n° id : recopie de l'élément vierge du chargement (valeurs par défaut du type de produit), avec les
    // zones de SPAVDF qui viennent de l'en-tête au moment de l'ajout (liasses par carnet, bandes CAROLL, imposition « 4 »)
    private ElementDevis? Vierge(int id)
    {
        if (Charge.ElementVierge is not { } modele || Charge.DefautsTypeProduit is not { } tp) return null;
        var e = ElementsDevis.Copier(modele, id);
        e.Designation = "";
        var a = CreationDevis.Ajout(Devis, tp);
        e.ElementsIdentiques = a.Identiques;
        if (a.LargeurTirage is { } largeur) e.formatTirage = new FormatBase(largeur, a.HauteurTirage ?? 0, FormatBase.UNITEMM);
        if (a.Poses is { } poses) e.Poses = poses;
        sources[e] = 0;
        var colonnes = CreationDevis.Element(tp);
        foreach (var (c, v) in CreationDevis.Colonnes(a)) colonnes[c] = v;
        colonnesVierges[e] = colonnes;
        return e;
    }

    // ---------- Prix du jour et création depuis un modèle (lot S5b) ----------

    // Codes des papiers codés des éléments (fiches à relire pour le prix du jour)
    public IReadOnlyCollection<int> CodesPapier =>
        Devis.Elements.Where(x => x.Id < 31).Select(x => x.CodePapier).Where(x => x != EtatPapier.NonCode).Distinct().ToList();

    // SPRPAP avec TFP à '0' : prix des papiers codés relus dans le fichier papier ; c'est une modification de la saisie
    // (écrite à l'enregistrement, Annuler revient aux prix enregistrés)
    internal void ActualiserPrixPapier(IReadOnlyDictionary<int, PapierCatalogue> fiches)
    {
        var n = 0;
        foreach (var e in Devis.Elements.Where(x => x.Id < 31))
        {
            var avant = EtatPapier.De(e);
            var apres = PapierMachineDevis.PrixDuJour(avant, fiches.GetValueOrDefault(avant.CodePapier), e.support?.Provenance ?? "");
            if (apres == avant) continue;
            apres.Appliquer(e, referentiel);
            n++;
        }
        PrixPapierActualises = n;
        if (n > 0) Recalculer();
    }

    // SPCREmod : un élément par ligne du modèle (le premier remplace l'élément vierge du nouveau devis), puis les valeurs
    // d'origine relevées de nouveau : le devis issu du modèle est le point de départ de la saisie. Machine refusée :
    // élément gardé sans elle, message dans AvertissementsOuverture.
    internal void AppliquerModele(ModeleDevis m, IReadOnlyDictionary<int, PapierCatalogue> fiches)
    {
        if (Mode != ModeSaisie.Creation || Devis.Elements.Count == 0) return;
        for (var i = 0; i < m.Elements.Count; i++)
        {
            var l = m.Elements[i];
            ElementDevis e;
            if (i == 0) e = Devis.Elements[0];
            else
            {
                var (ajoute, erreurAjout) = AjouterElement();
                if (ajoute is null)
                {
                    AvertissementsOuverture.Add($"Modèle, ligne {l.Ligne} : {erreurAjout}");
                    break;
                }
                e = ajoute;
            }
            var z = CreationModele.Element(l, code =>
                referentiel.MachinesImpression.FirstOrDefault(x => (x.Id ?? "").Trim() == code)?.BordDeFeuille ?? 0);
            e.Designation = l.Designation.Trim().Length > 25 ? l.Designation.Trim()[..25] : l.Designation.Trim();
            e.CouleursRecto = l.CouleursRecto;
            e.CouleursVerso = l.CouleursVerso;
            e.CouleursBascule = l.CouleursBascule;
            e.formatFini = new FormatFini(l.LargeurFini, l.HauteurFini, l.Cote3Fini);
            e.Pages = z.Pages;
            if (z.Poses is { } poses) e.Poses = poses;
            if (z.LargeurTirage is { } largeur) e.formatTirage = new FormatBase(largeur, z.HauteurTirage ?? 0, FormatBase.UNITEMM);
            e.codeOutil = l.Outil;
            // Papier du modèle, prix de la fiche papier pour un papier codé (SPRPAP)
            var provenance = e.support?.Provenance ?? "";
            var papier = EtatPapier.De(e).SansPrix() with
            {
                Sorte = l.Sorte.Trim().ToUpperInvariant(), SousSorte = l.SousSorte.Trim().ToUpperInvariant(), Grammage = l.Grammage,
                Coloris = l.Coloris.Trim().ToUpperInvariant(), CodePapier = l.Papier, Laize = l.LaizePapier, Hauteur = l.HauteurPapier,
                FeuilleOuBobine = z.FeuilleOuBobine,
            };
            PapierMachineDevis.PrixDuJour(papier, fiches.GetValueOrDefault(l.Papier), provenance).Appliquer(e, referentiel);
            if (colonnesVierges.TryGetValue(e, out var colonnes))
                foreach (var (c, v) in CreationModele.Colonnes(l)) colonnes[c] = v;
            Recalculer();
            if (z.Machine != "" && ChangerMachine(e, z.Machine) is { } erreurMachine)
                AvertissementsOuverture.Add($"Élément {i + 1} ({e.Designation}) : machine {z.Machine} non reprise : {erreurMachine}");
        }
        Recalculer();
        // Point de départ de la saisie
        Origine = Resultat;
        origineElements.Clear();
        origineLignes.Clear();
        origineCommentaires.Clear();
        origineReponses.Clear();
        foreach (var e in MoteurDevis.TousLesElements(Devis))
        {
            origineElements[e] = EtatElement.De(e);
            foreach (var li in MoteurDevis.Lignes(e)) { origineLignes[li] = EtatLigne.De(li); origineCommentaires[li] = Commentaire(li); }
            foreach (var r in e.EtapesProcess.SelectMany(x => x.RubriquesChoisies)) origineReponses[r] = (decimal[])r.Reponses.Clone();
        }
        origineOrdre.Clear();
        origineOrdre.AddRange(Devis.Elements);
        foreach (var e in Devis.Elements) NoterOrigine(e);
        origineStructures.Clear();
        lignesAjoutees.Clear();
        lignesSupprimees.Clear();
        originePrix.Clear();
        boitesSaisies.Clear();
        NoterImpression();
    }

    // Option 3 de l'écran 4 de DEV100 : suppression de l'élément (toutes ses lignes) ; null si faite, sinon le message
    public string? SupprimerElement(ElementDevis e)
    {
        if (e.Id >= 31 || !Devis.Elements.Contains(e)) return "Seul un élément du devis se supprime (ni pré-presse ni façonnage)";
        if (Devis.Elements.Count <= 1) return "Le devis doit garder au moins un élément";
        Devis.Elements.Remove(e);
        // Copie ou ajout non enregistré : il disparaît simplement. Un élément présent à l'ouverture (vierge d'un nouveau
        // devis) garde son origine : « Annuler les modifications » le rétablit
        if (!origineOrdre.Contains(e) && sources.Remove(e)) Oublier(e);
        else boitesSaisies.RemoveWhere(x => x.Ligne.Element == e);
        Recalculer();
        return null;
    }

    private void Oublier(ElementDevis c)
    {
        machinesEnAttente.Remove(c);
        origineElements.Remove(c);
        colonnesVierges.Remove(c);
        origineStructures.Remove(c);
        lignesAjoutees.RemoveWhere(x => x.Element == c);
        lignesSupprimees.RemoveWhere(x => x.Element == c);
        origineDesignations.Remove(c);
        origineTextes.Remove(c);
        foreach (var l in origineLignes.Keys.Where(x => x.Element == c).ToList()) { origineLignes.Remove(l); origineCommentaires.Remove(l); }
        foreach (var r in origineReponses.Keys.Where(x => x.etape?.element == c).ToList()) origineReponses.Remove(r);
        boitesSaisies.RemoveWhere(x => x.Ligne.Element == c);
    }

    private void NoterOrigine(ElementDevis e)
    {
        origineDesignations[e] = e.Designation ?? "";
        origineTextes[e] = ElementsDevis.CopierTexte(e.TexteLibre);
    }

    // N° de l'élément enregistré : celui de l'élément recopié pour une copie (taux horaires enregistrés de ses lignes)
    private int IdEnregistre(ElementDevis? e) => e is null ? 0 : sources.TryGetValue(e, out var source) ? source : e.Id;

    public string DesignationOrigine(ElementDevis e) => origineDesignations.GetValueOrDefault(e) ?? "";
    public bool DesignationModifiee(ElementDevis e) => origineDesignations.TryGetValue(e, out var d) && d != (e.Designation ?? "");
    public void SaisirDesignation(ElementDevis e, string designation) =>
        e.Designation = ElementsDevis.Tronquer(designation.Trim(), ElementsDevis.LongueurDesignation);

    // Texte libre du devis (e null) ou d'un élément
    public bool TexteModifie(ElementDevis? e) => e is null
        ? !ElementsDevis.TextesIdentiques(Devis.TexteLibre, origineTexteDevis, ElementsDevis.LignesTexteDevis)
        : origineTextes.TryGetValue(e, out var t) && !ElementsDevis.TextesIdentiques(e.TexteLibre, t, ElementsDevis.LignesTexteElement);

    public void ModifierTexte(ElementDevis? e, IEnumerable<LigneTexteLibre> lignes)
    {
        if (e is null) Devis.TexteLibre = ElementsDevis.Normaliser(lignes, ElementsDevis.LignesTexteDevis);
        else e.TexteLibre = ElementsDevis.Normaliser(lignes, ElementsDevis.LignesTexteElement);
    }

    // Frais annexes (F18 de DEV100) : hors prix du devis, pas de nouveau calcul
    public List<LigneFrais> FraisAnnexes { get; private set; } = [];
    public bool FraisModifies => !FraisAnnexesDevis.Identiques(FraisAnnexes, origineFrais);

    internal string? AppliquerFrais(IEnumerable<LigneFrais> lignes, IReadOnlyDictionary<string, string> designations)
    {
        var copie = lignes.Select(x => x.Copie()).ToList();
        if (FraisAnnexesDevis.Controler(copie, designations) is { } erreur) return erreur;
        FraisAnnexes = copie.Where(x => !x.Vide).ToList();
        return null;
    }

    // ---------- Calcul ----------
    public void Recalculer()
    {
        RompreLiensModifies();       // recette du 01/12 : origine ou copie supprimée : lien rompu
        Imposer();
        ReconstituerImpression();
        ReporterCopiesLiees();       // recette du 01/12 : modifications de l'origine reportées sur ses copies liées
        // Zones de l'en-tête lues par les précalculs (format fini, cahiers, carbones, liasses) : précalculs de tous les éléments
        var precalculsEntete = EtatEntete.De(Devis).PrecalculsAModifier(sourceEnteteDevis);
        Resultat = CalculDevis.Executer(Devis, referentiel, Charge.PerteBobine, Enregistre.Port, TauxPied, Taux,
            e => precalculsEntete || origineElements.TryGetValue(e, out var o) && o.PrecalculsAModifier(EtatElement.De(e)),
            BoiteSaisie,
            Livraisons.Select(l => l.Port()).ToList(), Enregistre.PoidsPapier, LivraisonsModifiees,
            cadencesFigees: hypotheseAuto && !RecalculCadencesHypotheses);     // lot S5h : TABMAC, cRecCad = 'N'
        NoterLiens();
    }

    // ---------- Copie liée (recette du 01/12, décisions de Julien) ----------
    // Jusqu'à l'enregistrement, une copie d'élément (F8) reprend chaque modification de son élément d'origine (zones,
    // papier, machine, outils, texte, rubriques, réponses, lignes), jamais l'inverse. Ce que la copie a de propre (sa
    // désignation, ses autres saisies) est gardé, sauf si la même chose change ensuite sur l'origine. Le lien se rompt à
    // l'enregistrement (la session se termine), à l'annulation, ou si l'origine ou la copie est supprimée.
    // Instantané : état de l'origine après le dernier calcul (ElementsDevis.Reporter ne reporte que ce qui a changé depuis).
    private readonly Dictionary<ElementDevis, (ElementDevis Source, IReadOnlyDictionary<string, string> Instantane)> liens = [];

    public ElementDevis? OrigineLiee(ElementDevis e) => liens.TryGetValue(e, out var lien) ? lien.Source : null;

    private void RompreLiensModifies()
    {
        foreach (var (copie, lien) in liens.ToList())
            if (!Devis.Elements.Contains(copie) || !Devis.Elements.Contains(lien.Source))
                liens.Remove(copie);
    }

    private void ReporterCopiesLiees()
    {
        // Par n° croissant : la copie d'une copie suit la copie, déjà mise à jour
        foreach (var (copie, lien) in liens.OrderBy(x => x.Key.Id).ToList())
        {
            var anciennes = MoteurDevis.Lignes(copie).ToList();
            var anciennesRubriques = copie.EtapesProcess.SelectMany(x => x.RubriquesChoisies).ToList();
            var (reporte, fabrication) = ElementsDevis.Reporter(copie, lien.Source, lien.Instantane);
            if (!reporte) continue;
            if (fabrication)
            {
                // Suivi de la session : comme une copie neuve (CopierElement)
                foreach (var l in anciennes)
                {
                    origineLignes.Remove(l);
                    origineCommentaires.Remove(l);
                    originePrix.Remove(l);
                    lignesAjoutees.Remove(l);
                    boitesSaisies.RemoveWhere(x => x.Ligne == l);
                }
                foreach (var r in anciennesRubriques) origineReponses.Remove(r);
                foreach (var l in MoteurDevis.Lignes(copie)) { origineLignes[l] = EtatLigne.De(l); origineCommentaires[l] = Commentaire(l); }
                foreach (var r in copie.EtapesProcess.SelectMany(x => x.RubriquesChoisies)) origineReponses[r] = (decimal[])r.Reponses.Clone();
                foreach (var (ls, lc) in MoteurDevis.Lignes(lien.Source).Zip(MoteurDevis.Lignes(copie)))
                    foreach (var b in "NTCQD")
                        if (boitesSaisies.Contains((ls, b))) boitesSaisies.Add((lc, b));
            }
            // Impression et imposition déjà faites sur l'origine : état noté, sans reconstitution
            etatsImpression[copie] = EtatImpression(copie);
            erreursImpression.Remove(copie);
            machinesEnAttente.Remove(copie);
            etatsImposition[copie] = ImpositionDevis.Zones(copie);
            erreursImposition.Remove(copie);
        }
    }

    private void NoterLiens()
    {
        foreach (var (copie, lien) in liens.ToList()) liens[copie] = (lien.Source, ElementsDevis.Instantane(lien.Source));
    }

    private (decimal Machine, decimal MainOeuvre) Taux(LigneFabrication l)
    {
        if (l is not LigneFabricationOperation { operationMachine: { } op }) return (0, 0);
        if (!TauxActuels && tauxEnregistres.TryGetValue((IdEnregistre(l.Element), l.NumeroLigne), out var en) && l.NumeroLigne > 0)
            return (en.TauxMachine, en.TauxMainOeuvre);
        return (op.TauxHoraireMachine, op.TauxHoraireMO);
    }
}

// Récapitulatif papiers (écran D4 de DEV100) : une ligne par élément avec papier
public sealed record LigneRecapPapier(
    ElementDevis Element, string Sorte, string SousSorte, int Grammage, string Coloris, decimal Laize, decimal Hauteur,
    string Norme, int CodePapier, int Poids, int Quantite,
    decimal PrixAchat, string UniteAchat, int Conditionnement, int Fournisseur, bool FournitureClient, bool Bobine);

// Zones modifiables d'une ligne du récapitulatif (F4PA, F4UA, F4CON, F4FRN de DEV100)
public sealed record SaisieRecapPapier(ElementDevis Element, decimal PrixAchat, string UniteAchat, int Conditionnement, int Fournisseur);
