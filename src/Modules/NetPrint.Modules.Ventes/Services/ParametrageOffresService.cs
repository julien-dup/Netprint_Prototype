using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Noyau.Parametres;
using NetPrint.Socle;
using NetPrint.Socle.Documents;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Paramétrage des offres de prix (lot O5) : modèles par chapitre (OFR210, ex-FEN_Canevas) et textes types (OFR220,
// ex-FEN_TexteType). Les documents se retouchent dans Word : télécharger, retoucher, redéposer, comme une offre.
// Reprises d'Offre.exe : la clé d'un modèle (type de produit, catégorie, sous-catégorie, chapitre, langue), la
// présentation (brochure / liasse pour le corps, horizontale / verticale pour le prix) et la copie vers l'autre langue.
// =====================================================================
internal sealed class ParametrageOffresService(ParametrageOffresDb2 donnees, IUtilisateurCourant utilisateur,
    IConvertisseurPdf convertisseur, IParametresSaas parametres) : IParametrageOffres
{
    // ---------- Marges d'impression (ex-menu « Fichier > Marges » d'Offre.exe) ----------
    public Task<MargesImpressionOffre> MargesAsync(CancellationToken ct = default) => MargesOffresSaas.LireAsync(parametres, ct);

    public async Task EnregistrerMargesAsync(MargesImpressionOffre marges, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(marges);
        foreach (var (nom, v) in new[] { ("gauche", marges.Gauche), ("droite", marges.Droite), ("haute", marges.Haut), ("basse", marges.Bas) })
            if (v < 0 || v > MargesOffresSaas.Maximum)
                throw new RegleMetierException($"La marge {nom} doit être comprise entre 0 et {MargesOffresSaas.Maximum:0} mm.");
        await utilisateur.ExigerAsync();
        await MargesOffresSaas.EcrireAsync(parametres, marges, ct);
    }

    // Un modèle, comme une offre : 16 Mo, taille de la colonne OFR210.OMFICH
    internal const int TailleMaximale = 16 * 1024 * 1024;

    public async Task<IReadOnlyList<ModeleOffre>> ModelesAsync(CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        return await donnees.ListerModelesAsync(u.Societe, ct);
    }

    public async Task<FichierDocument?> FichierModeleAsync(CleModeleOffre cle, CancellationToken ct = default)
    {
        var (u, propre) = await ModeleValideAsync(cle, ct);
        var docx = await donnees.LireModeleAsync(u.Societe, propre, Brute(propre.Langue), ct);
        return docx is null ? null : new FichierDocument(NomFichier(propre), docx);
    }

    public async Task<FichierDocument?> ApercuModeleAsync(CleModeleOffre cle, CancellationToken ct = default)
    {
        if (await FichierModeleAsync(cle, ct) is not { } fichier) return null;
        var pdf = await convertisseur.DocxVersPdfAsync(fichier.Contenu, ct);
        return new FichierDocument(Path.ChangeExtension(fichier.Nom, ".pdf"), pdf);
    }

    public async Task EnregistrerModeleAsync(CleModeleOffre cle, string presentation, byte[] docx, bool creation,
        CancellationToken ct = default)
    {
        var (u, propre) = await ModeleValideAsync(cle, ct);
        if (!EstDocx(docx)) throw new RegleMetierException("Ce fichier n'est pas un document Word (.docx).");
        if (docx.Length > TailleMaximale) throw new RegleMetierException($"Le document dépasse {TailleMaximale / (1024 * 1024)} Mo.");
        var existe = await donnees.ModeleExisteAsync(u.Societe, propre, Brute(propre.Langue), ct);
        if (creation && existe) throw new RegleMetierException($"Le modèle {Libelle(propre)} existe déjà.");
        if (!creation && !existe) throw new RegleMetierException($"Le modèle {Libelle(propre)} n'existe plus.");
        await donnees.EcrireModeleAsync(u.Societe, propre, Brute(propre.Langue), Presentation(propre.Chapitre, presentation),
            docx, u.Profil, ct);
    }

    public async Task CopierModeleLangueAsync(CleModeleOffre cle, bool remplacer, CancellationToken ct = default)
    {
        var (u, propre) = await ModeleValideAsync(cle, ct);
        var docx = await donnees.LireModeleAsync(u.Societe, propre, Brute(propre.Langue), ct)
            ?? throw new RegleMetierException($"Le modèle {Libelle(propre)} n'existe plus.");
        var cible = propre with { Langue = propre.Langue == "fr" ? "en" : "fr" };
        if (!remplacer && await donnees.ModeleExisteAsync(u.Societe, cible, Brute(cible.Langue), ct))
            throw new RegleMetierException($"Le modèle {Libelle(cible)} existe déjà : cochez le remplacement pour l'écraser.");
        var presentation = (await donnees.ListerModelesAsync(u.Societe, ct)).FirstOrDefault(m => m.Cle == propre)?.Presentation ?? "";
        await donnees.EcrireModeleAsync(u.Societe, cible, Brute(cible.Langue), Presentation(cible.Chapitre, presentation),
            docx, u.Profil, ct);
    }

    public async Task SupprimerModeleAsync(CleModeleOffre cle, CancellationToken ct = default)
    {
        var (u, propre) = await ModeleValideAsync(cle, ct);
        if (!await donnees.ModeleExisteAsync(u.Societe, propre, Brute(propre.Langue), ct))
            throw new RegleMetierException($"Le modèle {Libelle(propre)} n'existe plus.");
        await donnees.SupprimerModeleAsync(u.Societe, propre, Brute(propre.Langue), ct);
    }

    // ---------- Textes types ----------
    public async Task<IReadOnlyList<TexteType>> TextesTypesAsync(CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        return await donnees.ListerTextesTypesAsync(u.Profil, ct);
    }

    public async Task<FichierDocument?> FichierTexteTypeAsync(int id, CancellationToken ct = default)
    {
        var (_, info) = await TexteTypeAccessibleAsync(id, ct);
        var docx = await donnees.LireTexteTypeAsync(id, ct);
        return docx is null ? null : new FichierDocument(NomFichier(info.Designation), docx);
    }

    public async Task<int> EnregistrerTexteTypeAsync(int id, string designation, bool personnel, byte[]? docx,
        CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var libelle = designation.Trim();
        if (libelle == "") throw new RegleMetierException("Donnez une désignation au texte type.");
        if (libelle.Length > 100) libelle = libelle[..100];
        if (docx is not null)
        {
            if (!EstDocx(docx)) throw new RegleMetierException("Ce fichier n'est pas un document Word (.docx).");
            if (docx.Length > TailleMaximale) throw new RegleMetierException($"Le document dépasse {TailleMaximale / (1024 * 1024)} Mo.");
        }
        var profil = personnel ? u.Profil : "";
        if (id == 0)
        {
            if (docx is null) throw new RegleMetierException("Choisissez le document .docx du texte type.");
            return await donnees.CreerTexteTypeAsync(libelle, profil, docx, u.Profil, ct);
        }
        await TexteTypeAccessibleAsync(id, ct);
        await donnees.ModifierTexteTypeAsync(id, libelle, profil, docx, u.Profil, ct);
        return id;
    }

    public async Task SupprimerTexteTypeAsync(int id, CancellationToken ct = default)
    {
        await TexteTypeAccessibleAsync(id, ct);
        await donnees.SupprimerTexteTypeAsync(id, ct);
    }

    // ---------- Règles ----------

    // Clé propre : type de produit (1 car.), catégorie et sous-catégorie (2 car.), chapitre E / C / P / I, langue fr / en.
    // Une sous-catégorie sans catégorie n'a pas de sens : le repli de la génération cherche d'abord la paire.
    internal static CleModeleOffre Normaliser(CleModeleOffre cle)
    {
        string Propre(string valeur, int taille) =>
            new(valeur.Trim().ToUpperInvariant().Take(taille).ToArray());
        var propre = new CleModeleOffre(Propre(cle.TypeProduit, 1), Propre(cle.Categorie, 2), Propre(cle.SousCategorie, 2),
            cle.Chapitre.Trim().ToUpperInvariant(), cle.Langue.Trim().ToLowerInvariant() == "en" ? "en" : "fr");
        if (propre.Chapitre is not ("E" or "C" or "P" or "I"))
            throw new RegleMetierException("Chapitre inconnu : entête (E), corps (C), prix (P) ou pied (I).");
        if (propre.SousCategorie != "" && propre.Categorie == "")
            throw new RegleMetierException("Une sous-catégorie va avec sa catégorie.");
        return propre;
    }

    // Présentation : brochure / liasse pour le corps, horizontale / verticale pour le prix, rien ailleurs
    internal static string Presentation(string chapitre, string presentation)
    {
        var valeur = presentation.Trim().ToUpperInvariant();
        return chapitre switch
        {
            "C" => valeur is "B" or "L" ? valeur
                : throw new RegleMetierException("Présentation du corps : brochure (B) ou liasse (L)."),
            "P" => valeur is "H" or "V" ? valeur
                : throw new RegleMetierException("Présentation du prix : horizontale (H) ou verticale (V)."),
            _ => "",
        };
    }

    // Nom du fichier téléchargé : « Modèle corps 6-01 fr.docx »
    internal static string NomFichier(CleModeleOffre cle) =>
        $"Modèle {Chapitre(cle.Chapitre)} {Libelle(cle)}.docx".Replace('/', '-');

    internal static string Libelle(CleModeleOffre cle)
    {
        var parties = new[] { cle.TypeProduit, cle.Categorie, cle.SousCategorie }.Where(p => p != "").ToList();
        return (parties.Count == 0 ? "tous" : string.Join(" ", parties)) + " " + cle.Langue;
    }

    internal static string Chapitre(string code) => code switch
    {
        "E" => "entête", "C" => "corps", "P" => "prix", "I" => "pied", _ => code,
    };

    private static string Brute(string langue) => langue == "en" ? "1" : " ";

    // Un .docx est un fichier zip : « PK » en tête
    private static bool EstDocx(byte[] fichier) => fichier.Length > 4 && fichier[0] == 'P' && fichier[1] == 'K';

    private static string NomFichier(string designation)
    {
        var propre = string.Concat(designation.Trim().Select(c => Path.GetInvalidFileNameChars().Contains(c) ? ' ' : c)).Trim();
        return (propre == "" ? "Texte type" : propre) + ".docx";
    }

    private async Task<(UtilisateurConnecte Utilisateur, CleModeleOffre Cle)> ModeleValideAsync(CleModeleOffre cle, CancellationToken ct) =>
        (await utilisateur.ExigerAsync(), Normaliser(cle));

    // Un texte type commun est à tout le monde ; un texte personnel n'est lisible que par son profil
    private async Task<(UtilisateurConnecte Utilisateur, (string Designation, string Profil) Info)> TexteTypeAccessibleAsync(
        int id, CancellationToken ct)
    {
        var u = await utilisateur.ExigerAsync();
        var info = await donnees.LireTexteTypeInfoAsync(id, ct) ?? throw new RegleMetierException("Ce texte type n'existe plus.");
        if (info.Profil != "" && !info.Profil.Equals(u.Profil, StringComparison.OrdinalIgnoreCase))
            throw new RegleMetierException("Ce texte type appartient à un autre utilisateur.");
        return (u, info);
    }
}
