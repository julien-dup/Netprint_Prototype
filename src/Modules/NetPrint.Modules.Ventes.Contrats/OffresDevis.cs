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
}

// Langue : « fr » ou « en » ; Origine : C convertie depuis Offre.exe, G générée, P copiée, D déposée après retouche
public sealed record OffreDevis(int Numero, int Version, string Langue, string Origine, DateTime ModifieeLe, string ModifieePar);
