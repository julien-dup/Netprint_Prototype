namespace NetPrint.Modules.Ventes.Contrats;

// =====================================================================
// Offres de prix d'un devis (reprise de l'application WinDev Offre, format DOCX : docs/analyse-offre.md).
// Une offre par devis + version + langue (OFR200), valable pour toutes les hypothèses de la version.
// Lot O1 : liste des offres d'une version et aperçu PDF, avec ou sans le fond de page (« logo ») de l'offre.
// =====================================================================
public interface IOffresDevis
{
    // Offres de la version (vide si aucune, ou si le devis n'est pas accessible : restriction représentant)
    Task<IReadOnlyList<OffreDevis>> ListerAsync(int numero, int version, CancellationToken ct = default);

    // Aperçu PDF ; langue : « fr », « en », ou vide = la première disponible (français d'abord).
    // null si l'offre n'existe pas ou si le devis n'est pas accessible.
    Task<FichierDocument?> ApercuAsync(int numero, int version, string? langue, bool avecLogo, CancellationToken ct = default);

    // Offre générée depuis les modèles (lot O2), sans l'enregistrer : PDF (avec ou sans fond de page) ou .docx.
    // Langue vide = celle du client. null si le devis n'est pas accessible ; InvalidOperationException sans modèle.
    Task<FichierDocument?> GenererAsync(int numero, int version, string? langue, bool avecLogo, bool enDocx, CancellationToken ct = default);

    // Page de saisie de l'offre (lot O3) : le devis, ses offres et la langue du client. null si le devis n'est pas accessible.
    Task<SaisieOffre?> LireSaisieAsync(int numero, int version, CancellationToken ct = default);

    // Crée l'offre d'une langue (« fr », « en ») et l'enregistre : depuis les modèles, ou par copie de l'offre d'un autre
    // devis (copie non nulle). Une offre existante n'est remplacée que si remplacer est vrai.
    // RegleMetierException : devis non accessible, offre déjà là, aucun modèle, rien à copier.
    Task CreerAsync(int numero, int version, string langue, CopieOffre? copie, bool remplacer, CancellationToken ct = default);

    // Fichier .docx de l'offre enregistrée, à ouvrir dans Word. null si le devis n'est pas accessible ou sans offre.
    Task<FichierDocument?> FichierAsync(int numero, int version, CancellationToken ct = default);

    // Dépôt du .docx retouché dans Word. RegleMetierException si l'offre a changé depuis son ouverture (empreinte),
    // si le fichier n'est pas un document Word, ou si le devis n'est pas accessible.
    Task DeposerAsync(int numero, int version, string empreinte, byte[] docx, CancellationToken ct = default);

    // Recharge un chapitre (« E », « C », « P », « I ») depuis les modèles, le reste de l'offre ne bouge pas.
    Task<string> RechargerChapitreAsync(int numero, int version, string langue, string chapitre, string empreinte,
        CancellationToken ct = default);
}

// Tiers : mot directeur du client ou du prospect ; Langue : « fr » ou « en », celle du client
// Offre : celle de la langue du client (AA0003.CDOP10), null si elle n'existe pas encore.
// Empreinte : celle du .docx enregistré, à renvoyer au dépôt (vide s'il n'y a pas d'offre).
public sealed record SaisieOffre(int Numero, int Version, string Tiers, string Langue, OffreDevis? Offre, string Empreinte);

// Copie de l'offre d'un autre devis (Offre.exe, FEN_CopierOffre). Corps : seul le corps est repris, l'entête, le prix et
// le pied viennent des modèles. Globalité : l'offre entière est reprise telle quelle.
public sealed record CopieOffre(int Numero, int Version, bool Globalite);

// Langue : « fr » ou « en » ; Origine : C convertie depuis Offre.exe, G générée, P copiée, D déposée après retouche
public sealed record OffreDevis(int Numero, int Version, string Langue, string Origine, DateTime ModifieeLe, string ModifieePar);
