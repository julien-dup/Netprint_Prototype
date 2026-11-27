using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Saisie d'un devis vue par ses écrans (PageSaisieDevis, FenetreNouveauDevis) : ouverture d'une session (verrou PRTLCK),
// lectures pour les fenêtres de la saisie, enregistrement et libération. Le calcul et les valeurs d'origine sont dans la
// session elle-même (SessionSaisieDevis). Mise en interface pour tester les écrans sans base (tests bUnit) ; interne comme la
// session, qui n'est pas un type du contrat du module.
// =====================================================================
internal interface ISaisieDevis
{
    // null si le devis n'existe pas ou n'est pas accessible ; InvalidOperationException (message à afficher) si la saisie
    // est impossible (nouvelle version, hypothèse, renouvellement…)
    // forcer : modification d'un devis passé en commande (CFORCE de DEV100)
    Task<SessionSaisieDevis?> OuvrirAsync(CleDevis cle, ModeSaisie mode = ModeSaisie.Modifier, DestinationCopie? destination = null,
        bool forcer = false, CancellationToken ct = default);

    // Écran 0 d'un nouveau devis (lot S5a) : erreurs bloquantes et avertissements, puis ouverture de la saisie
    Task<(IReadOnlyList<string> Erreurs, IReadOnlyList<string> Avertissements)> ControlerCreationAsync(DemandeCreation d,
        CancellationToken ct = default);
    Task<SessionSaisieDevis> OuvrirCreationAsync(DemandeCreation d, CancellationToken ct = default);

    Task ChangerEtudeAsync(SessionSaisieDevis s, int etude);
    // Recherche du n° d'étude : études du client ou du prospect du devis (vide pour un devis type)
    Task<IReadOnlyList<EtudeTrouvee>> EtudesAsync(SessionSaisieDevis s);
    Task<List<PapierCatalogue>> PapiersAsync(SessionSaisieDevis s, string sorte, string sousSorte);
    // Recette du 18/11 : papier saisi par son code (null si inconnu ou supprimé)
    Task<PapierCatalogue?> PapierParCodeAsync(SessionSaisieDevis s, int code);
    // Recette du 27/11 : outil de l'élément (rang 0) ou outil supplémentaire (1, 2), contrôlé comme DEV100 (FCTR40) ;
    // null si accepté (et appliqué), sinon le message
    Task<string?> SaisirOutilAsync(SessionSaisieDevis s, ElementDevis e, int rang, int outil);
    Task<CoefficientsPrix> CoefficientsCategorieAsync(SessionSaisieDevis s);
    Task<List<ArticleFrais>> ArticlesAsync(SessionSaisieDevis s, CriteresArticleFrais criteres);
    Task<string?> AppliquerFraisAsync(SessionSaisieDevis s, IReadOnlyList<LigneFrais> lignes);
    // N° que prendrait le devis créé maintenant, lu sans le réserver (null : compteur illisible) ; création, copie, renouvellement
    Task<int?> NumeroProvisoireAsync(SessionSaisieDevis s);
    // Libellés des ateliers (AA00081 « AT ») pour le détail du prix de revient du récap
    Task<IReadOnlyDictionary<string, string>> AteliersAsync(SessionSaisieDevis s);
    // Cahier des charges du client du devis (A550R), lu à l'ouverture du récap ; vide pour un prospect ou un devis type
    Task<IReadOnlyList<ChapitreCahierDesCharges>> CahierDesChargesAsync(SessionSaisieDevis s);
    // Désignation d'un article des frais (même lecture que la validation) ; null si le code n'existe pas
    Task<string?> DesignationArticleAsync(SessionSaisieDevis s, string code);

    // null si enregistré, sinon le message à afficher
    Task<string?> EnregistrerAsync(SessionSaisieDevis s, CancellationToken ct = default);
    Task<IReadOnlyList<ResultatHypotheseAuto>> CreerHypothesesAutoAsync(CleDevis source, IReadOnlyList<HypotheseAuto> hypotheses,
        bool recalculCadences = false, CancellationToken ct = default);
    Task LibererAsync(SessionSaisieDevis s);
}
