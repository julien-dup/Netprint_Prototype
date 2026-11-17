namespace NetPrint.Socle.Incidents;

// =====================================================================
// Journal des incidents : un incident = une erreur (écran, requête ou travail de fond), avec tout ce qu'il faut
// pour comprendre ce qui s'est passé sans ouvrir de session sur le serveur.
// Écrit deux fois par JournalIncidents : une fiche lisible (incidents-AAAA-MM-JJ.txt) et une ligne JSON
// (incidents-AAAA-MM-JJ.jsonl, relue par l'écran Journal des incidents et collée telle quelle pour le débogage).
// Jamais de mot de passe ni de chaîne de connexion ; pour les tiers, des identifiants seulement (n° de client, de devis).
// =====================================================================
public sealed class Incident
{
    // INC-AAAAMMJJ-HHMMSS-XX : date et heure lisibles, deux caractères pour départager deux incidents de la même seconde
    public string Numero { get; set; } = "";
    public DateTimeOffset Le { get; set; }

    // Où et quoi tournait : nom du serveur, version (commit compilé) et date de compilation
    public string Machine { get; set; } = "";
    public string Version { get; set; } = "";

    // Écran (limite d'erreur Blazor), Requête (API, téléchargement) ou Serveur (travail de fond, autre)
    public string Origine { get; set; } = "";

    // Qui : la société et l'utilisateur de la session qui a planté
    public int Societe { get; set; }
    public string NomSociete { get; set; } = "";
    public string Utilisateur { get; set; } = "";

    // Où dans l'application : module du code fautif (Ventes, Noyau…), écran affiché (Devis…), adresse complète
    public string Module { get; set; } = "";
    public string Ecran { get; set; } = "";
    public string Adresse { get; set; } = "";

    // Journal .NET d'origine (catégorie, niveau, message) quand l'incident vient d'un ILogger
    public string Categorie { get; set; } = "";
    public string Niveau { get; set; } = "";
    public string Message { get; set; } = "";

    // L'erreur : type et message de l'exception la plus profonde, premier endroit du code NetPrint (méthode, fichier:ligne),
    // pile d'appels complète (exceptions internes comprises)
    public string TypeErreur { get; set; } = "";
    public string MessageErreur { get; set; } = "";
    public string Lieu { get; set; } = "";
    public string Pile { get; set; } = "";

    // Les dernières actions de l'utilisateur (écrans ouverts, boutons cliqués), de la plus ancienne à la plus récente
    public List<ActionUtilisateur> Actions { get; set; } = [];

    // Anomalies déjà notées par les modules pour la société (ex. « Opération ABC012 non trouvée » du référentiel des devis)
    public List<string> Anomalies { get; set; } = [];

    // Même erreur au même endroit : sert à regrouper les répétitions (écran du journal, fichier lisible)
    public string Empreinte { get; set; } = "";

    // Répétition en rafale (plus de 20 fois la même empreinte dans la minute) : pile et actions non recopiées
    public bool Abrege { get; set; }
}

public sealed record ActionUtilisateur(DateTimeOffset Le, string Texte);
