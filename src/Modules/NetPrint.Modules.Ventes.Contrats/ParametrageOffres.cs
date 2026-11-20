using NetPrint.Socle.Documents;

namespace NetPrint.Modules.Ventes.Contrats;

// =====================================================================
// Paramétrage des offres de prix (lot O5) : les modèles par chapitre (OFR210, ex-canevas de FEN_Canevas) et les
// textes types (OFR220, ex-OFRTXT de FEN_TexteType). Écran réservé au paramétrage, hors du parcours du commercial.
// Les documents se retouchent comme une offre : on télécharge le .docx, on le retouche dans Word, on le redépose.
// =====================================================================
public interface IParametrageOffres
{
    // ---------- Modèles (OFR210) ----------
    Task<IReadOnlyList<ModeleOffre>> ModelesAsync(CancellationToken ct = default);

    // .docx du modèle, à retoucher dans Word ; null s'il n'existe pas
    Task<FichierDocument?> FichierModeleAsync(CleModeleOffre cle, CancellationToken ct = default);

    // Aperçu PDF du modèle tel quel, balises comprises (FEN_Apercu d'Offre.exe)
    Task<FichierDocument?> ApercuModeleAsync(CleModeleOffre cle, CancellationToken ct = default);

    // Crée le modèle ou remplace son document. Présentation : « B »/« L » pour le corps, « H »/« V » pour le prix,
    // vide ailleurs. RegleMetierException : clé invalide, fichier qui n'est pas un .docx, modèle déjà là à la création.
    Task EnregistrerModeleAsync(CleModeleOffre cle, string presentation, byte[] docx, bool creation, CancellationToken ct = default);

    // Copie le modèle vers l'autre langue (bouton de FEN_Canevas) ; remplace celui qui s'y trouve si remplacer est vrai
    Task CopierModeleLangueAsync(CleModeleOffre cle, bool remplacer, CancellationToken ct = default);

    Task SupprimerModeleAsync(CleModeleOffre cle, CancellationToken ct = default);

    // ---------- Textes types (OFR220) ----------
    // Les textes communs (profil à blanc) et ceux du profil connecté
    Task<IReadOnlyList<TexteType>> TextesTypesAsync(CancellationToken ct = default);

    Task<FichierDocument?> FichierTexteTypeAsync(int id, CancellationToken ct = default);

    // Crée un texte type (id 0) ou remplace sa désignation et son document.
    // Personnel : rattaché au profil connecté ; sinon commun à tout le monde, comme OFRTXT.
    Task<int> EnregistrerTexteTypeAsync(int id, string designation, bool personnel, byte[]? docx, CancellationToken ct = default);

    Task SupprimerTexteTypeAsync(int id, CancellationToken ct = default);

    // ---------- Marges d'impression (ex-menu « Fichier > Marges » d'Offre.exe, Offre.ini [GENERAL]) ----------
    // Paramètres de la société (SAASPARDEF / SAASPARVAL, domaine OFFRE), appliqués à l'impression PDF des offres
    Task<MargesImpressionOffre> MargesAsync(CancellationToken ct = default);

    // RegleMetierException : marge négative ou supérieure à 100 mm
    Task EnregistrerMargesAsync(MargesImpressionOffre marges, CancellationToken ct = default);
}

// En millimètres, comme la fenêtre « Marges (millimètres) » d'Offre.exe ; 0 : la marge du document Word est gardée
public sealed record MargesImpressionOffre(decimal Gauche, decimal Droite, decimal Haut, decimal Bas);

// Type de produit (1 car.), catégorie et sous-catégorie (2 car.) : vides = « tous », comme le repli de la génération.
// Chapitre : « E » entête, « C » corps, « P » prix, « I » pied. Langue : « fr » ou « en ».
public sealed record CleModeleOffre(string TypeProduit, string Categorie, string SousCategorie, string Chapitre, string Langue);

// Origine : « C » converti depuis CANOFFRE, « S » saisi dans l'application
public sealed record ModeleOffre(CleModeleOffre Cle, string Presentation, string Origine, DateTime ModifieLe, string ModifiePar,
    int Taille);

// Personnel : propre au profil connecté ; sinon commun. Origine : « C » converti depuis OFRTXT, « S » saisi.
public sealed record TexteType(int Id, string Designation, bool Personnel, string Profil, string Origine, DateTime ModifieLe,
    string ModifiePar, int Taille);
