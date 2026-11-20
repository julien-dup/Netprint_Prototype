namespace NetPrint.Modules.Ventes.Contrats;

// =====================================================================
// Import de lignes de commande depuis un fichier Excel du client (reprise du projet WinDev ImportCommande, lancé depuis
// NEG510, dont les lignes transitaient par NEGIMP / NEGIMPS avant d'être reprises par NEG520).
// Ici, pas de transit : le fichier est analysé (aperçu des lignes à créer et des anomalies, rien n'est écrit), puis les
// lignes sont écrites directement dans la commande (NEG100, NEG100S pour les sous-références) en une seule transaction :
// tout ou rien.
// Les modèles d'import (quelle colonne contient l'article, la quantité, la date…) sont en base (NEGIMPM), par société,
// communs ou propres à un client ; les modèles d'un fichier ImportCde.Ini du WinDev peuvent être repris.
// =====================================================================
public interface IImportCommande
{
    // Modèles de la société : communs à tous les clients et propres au client de la commande
    Task<ModelesImport> ModelesAsync(CleCommande commande, CancellationToken ct = default);

    // Création (Id = 0) ou modification d'un modèle ; renvoie le modèle enregistré (avec son Id)
    Task<ModeleImport> EnregistrerModeleAsync(ModeleImport modele, CancellationToken ct = default);

    Task SupprimerModeleAsync(int id, CancellationToken ct = default);

    // Modèles décrits dans un fichier ImportCde.Ini du WinDev (sections [TraitementN], Windows-1252 ou UTF-8) ; rien n'est enregistré
    IReadOnlyList<ModeleImport> LireIni(byte[] contenu);

    // Lit le fichier et prépare les lignes, sans rien écrire
    Task<ApercuImport> AnalyserAsync(CleCommande commande, FichierImport fichier, OptionsImport options, CancellationToken ct = default);

    // Analyse à nouveau puis écrit les lignes, en une transaction. Refusé (RegleMetierException) s'il reste une anomalie
    // bloquante, ou un avertissement que l'utilisateur n'a pas accepté (absent de OptionsImport.AvertissementsAcceptes :
    // un avertissement apparu depuis l'aperçu, par exemple, doit être vu).
    Task<ResultatImport> ImporterAsync(CleCommande commande, FichierImport fichier, OptionsImport options, CancellationToken ct = default);
}

// TableAbsente : la table NEGIMPM n'a pas encore été créée (script db/db2) : les modèles d'un .ini restent utilisables
public sealed record ModelesImport(IReadOnlyList<ModeleImport> Liste, bool TableAbsente = false);

public sealed record FichierImport(string Nom, byte[] Contenu);

// TypeTraitement du WinDev : 1 = détail (une ligne du fichier = une ligne de commande), 2 = planches de sous-références
// (lignes = sous-références, colonnes = planches, chaque planche est un appel de livraison)
public enum TypeImport { Detail = 1, Planches = 2 }

// GenLigne du WinDev (type détail)
public enum GenerationLignes
{
    ALaDemande,            // D : une ligne « à la demande » par article (lignes consécutives du même article cumulées)
    Appels,                // A : une ligne normale par ligne du fichier
    ALaDemandeEtAppels,    // 2 : une ligne « à la demande » soldée par article et un appel par ligne du fichier
    AppelsSurExistantes,   // E : un appel par ligne du fichier sur la ligne « à la demande » existante de l'article
}

// N° de colonne (1 = A) de chaque donnée du fichier ; 0 = absente
public sealed record ColonnesImport
{
    public int Article { get; init; }
    public int Quantite { get; init; }
    public int DateLivraison { get; init; }
    public int Designation { get; init; }
    public int NumeroAppel { get; init; }
    public int Prix { get; init; }
    public int Unite { get; init; }
    public int PrixRevient { get; init; }
    public int NumeroAdresse { get; init; }       // mode E
    public int Texte1 { get; init; }
    public int Texte2 { get; init; }
    public int Texte3 { get; init; }
    public int Texte4 { get; init; }
    public int Texte5 { get; init; }

    // Planches : données de la sous-référence (NEG100S)
    public int NumeroPose { get; init; }
    public int CodeSousReference { get; init; }
    public int Marque { get; init; }
    public int DesignationDossier { get; init; }
    public int DesignationSousReference { get; init; }
    public int RefCommandeClientFinal { get; init; }
    public int CodeEmballageClientFinal { get; init; }
    public int CodeClientFinal { get; init; }
    public int RefDossierHorticole { get; init; }
    public int RefProduitClientFinal { get; init; }
}

public sealed record ModeleImport
{
    public int Id { get; init; }
    public string Nom { get; init; } = "";
    public int CompteGeneral { get; init; }           // client du modèle ; 0 / 0 = commun à tous les clients
    public int CompteClient { get; init; }
    public TypeImport Type { get; init; } = TypeImport.Detail;
    public GenerationLignes Generation { get; init; } = GenerationLignes.ALaDemandeEtAppels;
    public bool ReferenceImprimee { get; init; }       // la colonne article contient la référence imprimée (SPF010.ARFIMP)
    public int LigneTitres { get; init; } = 1;
    public int PremiereLigne { get; init; } = 2;

    // Planches : colonnes des planches, ligne du n° d'appel de chaque planche, ligne de la quantité de chaque planche
    public int PlancheColonneDe { get; init; }
    public int PlancheColonneA { get; init; }
    public int PlancheLigneAppel { get; init; }
    public int PlancheLigneQuantite { get; init; }

    public ColonnesImport Colonnes { get; init; } = new();

    // Valeurs de la fiche article plutôt que du fichier
    public bool DesignationArticle { get; init; }
    public bool PrixArticle { get; init; }
    public bool UniteArticle { get; init; }           // mode A (comme le WinDev ; les autres modes sont au mille)
    public bool PrixRevientArticle { get; init; }

    public bool Commun => CompteGeneral == 0 && CompteClient == 0;
}

public enum AdresseImport { ParDefaut, Numero, Aucune }

public sealed record OptionsImport
{
    public required ModeleImport Modele { get; init; }
    public AdresseImport Adresse { get; init; } = AdresseImport.ParDefaut;   // hors mode E (adresse lue dans le fichier)
    public int? NumeroAdresse { get; init; }
    public ReferenceDevis? Devis { get; init; }
    public decimal? PrixRevient { get; init; }
    public bool Arrondi { get; init; }                  // quantités arrondies au conditionnement (articles non fractionnables)
    public IReadOnlyList<AnomalieImport> AvertissementsAcceptes { get; init; } = [];   // ceux de l'aperçu, acceptés
}

// Ligne = n° de ligne du fichier (0 : le fichier ou le modèle) ; Colonne = n° de colonne (0 : toute la ligne)
public sealed record AnomalieImport(int Ligne, int Colonne, string Message, bool Bloquante);

// Ligne de commande qui sera créée. Rang : ordre de création (le n° de ligne réel est pris à l'écriture) ;
// RangOrigine : rang de la ligne « à la demande » d'un appel créé par l'import ; LigneOrigine : n° d'une ligne
// « à la demande » existante (mode E) ; RangCompose : rang de l'article composé d'une ligne de composant
public sealed record LigneImportee(int Rang, int LigneFichier, string Statut, int? RangOrigine, int? LigneOrigine, string Article,
    string Designation, int Quantite, string Unite, decimal Prix, DateOnly? Date, string NumeroAppel, int? NumeroAdresse,
    int SousReferences, bool Soldee, int? RangCompose = null);

public sealed record ApercuImport(
    IReadOnlyList<IReadOnlyList<string>> Feuille, int NombreColonnes, IReadOnlyList<AnomalieImport> Anomalies,
    IReadOnlyList<LigneImportee> Lignes, int SousReferences, int LignesExistantes)
{
    public bool Bloque => Anomalies.Any(a => a.Bloquante);
    public bool AvecAvertissements => Anomalies.Any(a => !a.Bloquante);
}

public sealed record ResultatImport(int Lignes, int SousReferences, int PremiereLigne, int DerniereLigne);
