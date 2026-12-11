namespace NetPrint.Modules.Atelier.StocksArticles.Services;

// =====================================================================
// Ce qui distingue les versions de la famille Stocks articles sans changer d'opération (analyse PETREL § 5) : des données de
// la version, lues par le service de la famille. Opération remplaçable (AddOperationAtelier) : la famille fournit les valeurs
// de StocksArticles, une version les remplace par les siennes (Versions/<Code>/). Jamais de test du code de version.
// =====================================================================
internal interface IParticularitesStocks
{
    // Unités au plus par opération (scan, préparation, transfert, carton)
    int MaximumUnites { get; }

    // Programme IBM i de réédition de l'étiquette d'une unité (editeEtiquetteSSCC du PHP)
    string ProgrammeEtiquetteSscc { get; }

    // Lignes de l'OPR triées par commande puis article (sinon article puis commande)
    bool OprParCommande { get; }

    // Commentaires de l'OPR (OPR010.OETXT1 à 4) montrés à la préparation (fonction 3)
    bool CommentairesOprEnPrepa { get; }

    // Commentaires de l'OPR gardés sur leurs lignes (sinon mis bout à bout sur une seule ligne)
    bool CommentairesOprSurLignes { get; }

    // Cartons typés (lot PET2) : type de carton choisi à la création (matières C000F « CAR »), carton ou palette, poids proposé
    // et hauteur de la palette à la clôture
    bool TypesCarton { get; }

    // Étiquette de contenu (lot PET2) : référence propre au client (SPF022) si elle existe, unité de vente après la quantité
    bool EtiquetteRefClient { get; }

    // Clôture de l'OPR depuis le conditionnement (lot PET3, PETclotureOPR) : contrôles, puis courriel à l'assistante
    bool ClotureOpr { get; }
}

// StocksArticles (PRINTOR, société 8) : articles_controller.php
internal sealed class ParticularitesStocksArticles : IParticularitesStocks
{
    public int MaximumUnites => ReglesMouvementsStocks.MaximumUnites;
    public string ProgrammeEtiquetteSscc => "DOS159NAV";
    public bool OprParCommande => false;
    public bool CommentairesOprEnPrepa => true;
    public bool CommentairesOprSurLignes => false;
    public bool TypesCarton => false;
    public bool EtiquetteRefClient => false;
    public bool ClotureOpr => false;
}
