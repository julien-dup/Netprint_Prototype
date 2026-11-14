using NetPrint.Modules.Production.Donnees;
using NetPrint.Noyau.Parametres;
using NetPrint.Socle;
using NetPrint.Socle.Documents;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Outil ou forme de découpe d'un élément (lot P3d, David 14/11 : « un affichage de l'outil ou du PDF de la forme serait une
// vraie plus-value » ; DEV101 / DEV104 ne sont plus utilisés).
//   - Outil (FOU001P, première fiche du n° comme le CHAIN du RPG) : caractéristiques et schéma (SchemaOutil, repris de
//     POutil.exe lancé par GestionOutils). Développé recalculé comme GestionOutils (procédure Calculs) : à plat (P) poses en
//     développement × pas ; semi-rotatif (S) avec un code pignon et des dents, cylindrique (C) : dents × taille du pignon
//     (AA00083 « PI », TNUM / 10⁸, 1 si le code n'y est pas), le pas devenant développé / poses. Géométries : libellés de la
//     table « FG » (AA00081), comme GestionOutils.
//   - Forme de découpe (FDD010) : référence, désignation, format, poses, machine de découpe, observations.
//   - PDF : nom du fichier en base (OTCHEPDF, FDCHEPDF, FDPDFETU), répertoire dans les paramètres SAASPARDEF / SAASPARVAL
//     (domaine PRODUCTION : PDFOUTILS, PDFFORMES, PDFFORMEETU) au lieu des .ini des postes (GestionOutils.ini « Chemin »,
//     FormeDecoupe.Ini « CheminPDF » / « CheminPDFEtude »). Le fichier doit rester dans ce répertoire et être un PDF.
// =====================================================================
public interface IOutilsElement
{
    Task<FicheOutil?> OutilAsync(int numero, CancellationToken ct = default);
    Task<FicheForme?> FormeAsync(int numero, CancellationToken ct = default);

    // RegleMetierException : outil / forme sans PDF, répertoire non paramétré, fichier absent ou non PDF
    Task<DocumentGenere> PdfAsync(DocumentOutil document, int numero, CancellationToken ct = default);
}

public enum DocumentOutil { Outil, Forme, EtudeForme }

public sealed record FicheOutil(
    int Numero, string Type, string Forme, decimal Laize, decimal Avance, int PosesLaize, int PosesDeveloppement, decimal CentreACentre,
    decimal Pas, int LaizeUtile, decimal Developpe, decimal Rayon, string Coin, string Geometrie, bool AvecPasse, string Machine,
    string Observations, string Pdf, bool PdfParametre)
{
    // En-tête de POutil : classement, client, fabricant, réception, papier ; formes 1 et 2 d'un outil à passe
    public string Classement { get; init; } = "";
    public string Client { get; init; } = "";
    public int Fabricant { get; init; }
    public DateOnly? Reception { get; init; }
    public string Papier { get; init; } = "";
    public FormePasse? Forme1 { get; init; }
    public FormePasse? Forme2 { get; init; }
    public decimal EcartFormes { get; init; }

    public string LibelleType => Type switch { "C" => "Cylindrique", "P" => "À plat", "S" => "Semi-rotatif", _ => Type };
    public string LibelleForme => Forme switch
    {
        "C" => "Carré", "D" => "Rond", "O" => "Ovale", "R" => "Rectangle", "S" => "Silhouette", "T" => "Triangle", _ => Forme,
    };
}

// Forme d'un outil à passe (OF1… / OF2… de FOU001P)
public sealed record FormePasse(decimal Laize, decimal Hauteur, string Geometrie, decimal Rayon);

public sealed record FicheForme(
    int Numero, string Reference, string Designation, decimal Largeur, decimal Hauteur, int Poses, int PosesX, int PosesY, string Machine,
    string Observations, string Pdf, string PdfEtude, bool PdfParametre, bool EtudeParametre);

internal sealed class OutilsElementService(OutilsElementDb2 donnees, IParametresSaas parametres, IUtilisateurCourant utilisateur) : IOutilsElement
{
    internal const string Domaine = "PRODUCTION";

    public async Task<FicheOutil?> OutilAsync(int numero, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var lu = await donnees.OutilAsync(u.Societe, numero, ct);
        if (lu is null) return null;
        var (developpe, pas) = Developpe(lu.Type, lu.PosesDeveloppement, lu.Pas, lu.Dents, lu.CodePignon, lu.Pignon);
        return new FicheOutil(numero, lu.Type, lu.Forme, lu.Laize, lu.Avance, lu.PosesLaize, lu.PosesDeveloppement, lu.CentreACentre, pas,
            lu.LaizeUtile, developpe, lu.Rayon, lu.Coin, lu.Geometrie, lu.AvecPasse, lu.Machine, lu.Observations, lu.Pdf,
            await parametres.LireAsync(Domaine, "PDFOUTILS", ct) is not null)
        {
            Classement = lu.Classement, Client = lu.Client, Fabricant = lu.Fabricant, Reception = lu.Reception, Papier = lu.Papier,
            Forme1 = lu.AvecPasse ? lu.Forme1 : null, Forme2 = lu.AvecPasse ? lu.Forme2 : null, EcartFormes = lu.AvecPasse ? lu.Ecart : 0,
        };
    }

    public async Task<FicheForme?> FormeAsync(int numero, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var f = await donnees.FormeAsync(u.Societe, numero, ct);
        return f is null ? null : f with
        {
            PdfParametre = await parametres.LireAsync(Domaine, "PDFFORMES", ct) is not null,
            EtudeParametre = await parametres.LireAsync(Domaine, "PDFFORMEETU", ct) is not null,
        };
    }

    public async Task<DocumentGenere> PdfAsync(DocumentOutil document, int numero, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var fichier = await donnees.FichierPdfAsync(u.Societe, document, numero, ct);
        var cle = document switch { DocumentOutil.Outil => "PDFOUTILS", DocumentOutil.Forme => "PDFFORMES", _ => "PDFFORMEETU" };
        if (string.IsNullOrWhiteSpace(fichier)) throw new RegleMetierException("Aucun PDF n'est enregistré pour cet outil ou cette forme.");
        var repertoire = await parametres.LireAsync(Domaine, cle, ct)
                         ?? throw new RegleMetierException($"Le répertoire des PDF n'est pas paramétré ({Domaine} / {cle}).");
        var chemin = CheminSur(repertoire, fichier)
                     ?? throw new RegleMetierException("Ce PDF n'est pas dans le répertoire paramétré : ouverture refusée.");
        if (!chemin.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            throw new RegleMetierException($"« {fichier.Trim()} » n'est pas un PDF : ouvrez-le depuis le poste qui a son logiciel.");
        if (!File.Exists(chemin)) throw new RegleMetierException($"Le fichier « {fichier.Trim()} » est introuvable dans le répertoire des PDF.");
        return new DocumentGenere(Path.GetFileName(chemin), await File.ReadAllBytesAsync(chemin, ct));
    }

    // Chemin complet du fichier, null s'il sort du répertoire (« ..\ », chemin absolu, lecteur « C: ») ; « \ » et « / » sont des
    // séparateurs quel que soit le système (noms enregistrés par les postes Windows ; vérification GitHub sous Linux)
    internal static string? CheminSur(string repertoire, string fichier)
    {
        var baseComplete = Path.GetFullPath(repertoire.Trim().TrimEnd('\\', '/') + Path.DirectorySeparatorChar);
        var nom = fichier.Trim().Replace('\\', '/').TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
        if (nom.Contains(':') || Path.IsPathRooted(nom)) return null;
        var complet = Path.GetFullPath(Path.Combine(baseComplete, nom));
        return complet.StartsWith(baseComplete, StringComparison.OrdinalIgnoreCase) ? complet : null;
    }

    // Développé et pas (GestionOutils, procédure Calculs) ; taille du pignon : TNUM / 10⁸ (1 si le code n'est pas dans la table)
    internal static (decimal Developpe, decimal Pas) Developpe(string type, int posesDeveloppement, decimal pas, int dents, string codePignon,
        decimal? pignon)
    {
        var taille = pignon ?? 1;
        var parDents = type == "C" || type == "S" && codePignon != "" && dents != 0;
        if (!parDents) return (posesDeveloppement * pas, pas);
        var developpe = Math.Round(dents * taille, 3, MidpointRounding.AwayFromZero);
        return (developpe, posesDeveloppement > 0 ? Math.Round(dents * taille / posesDeveloppement, 3, MidpointRounding.AwayFromZero) : pas);
    }
}
