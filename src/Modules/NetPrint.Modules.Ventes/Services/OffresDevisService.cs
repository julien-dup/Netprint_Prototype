using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Noyau.Parametres;
using NetPrint.Socle;
using NetPrint.Socle.Documents;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Offres de prix d'un devis, lot O1 : liste et aperçu PDF (docs/analyse-offre.md). Reprise d'Offre.exe :
//   - BTN_ImprLogo / BTN_ImprimerSansLogo : impression avec ou sans le « logo », qui est en fait un fond de page entier
//     (ETAT_Offre..ImageFond = papier à en-tête) ; recherche du fichier par enseigne (R14) ;
//   - ApercuOffre : les repères « ------------ saut de page ------------- » sont retirés à l'impression ;
//     nom du PDF « <mot directeur> Offre <devis>-<version>.pdf » (R15).
// Le .docx enregistré n'est pas modifié : le fond de page et le retrait des repères ne valent que pour le PDF.
// =====================================================================
internal sealed class OffresDevisService(
    OffresDb2 donnees, ConsultationDevisDb2 consultation, IUtilisateurCourant utilisateur, IConvertisseurPdf convertisseur,
    IParametresSaas parametres, IConfiguration config, IHostEnvironment env, DroitsDevis droits) : IOffresDevis
{
    public async Task<IReadOnlyList<OffreDevis>> ListerAsync(int numero, int version, CancellationToken ct = default)
    {
        var (societe, devis) = await DevisAsync(numero, version, ct);
        if (devis is null) return [];
        return (await donnees.ListerAsync(societe, numero, version, ct))
            .Select(o => new OffreDevis(numero, version, OffresDocx.Langue(o.Langue), o.Origine, o.ModifieeLe, o.ModifieePar))
            .ToList();
    }

    public async Task<FichierDocument?> ApercuAsync(int numero, int version, string? langue, bool avecLogo, CancellationToken ct = default)
    {
        var (societe, devis) = await DevisAsync(numero, version, ct);
        if (devis is null) return null;
        var offres = await donnees.ListerAsync(societe, numero, version, ct);
        // Sans langue demandée : celle du client (AA0003.CDOP10, « 1 » anglais), à défaut la première offre trouvée
        var choisie = string.IsNullOrWhiteSpace(langue)
            ? offres.FirstOrDefault(o => OffresDocx.Langue(o.Langue) == OffresDocx.Langue(devis.Langue))
              ?? offres.OrderBy(o => o.Langue.Trim() == "1" ? 1 : 0).FirstOrDefault()
            : offres.FirstOrDefault(o => OffresDocx.Langue(o.Langue) == langue.Trim().ToLowerInvariant());
        if (choisie is null) return null;
        var docx = await donnees.LireDocxAsync(societe, numero, version, choisie.Langue, ct);
        if (docx is null) return null;

        var logo = avecLogo ? OffresDocx.Logo(DossierLogos(), societe, devis.Enseigne) : null;
        var pdf = await convertisseur.DocxVersPdfAsync(OffresDocx.PourImpression(docx, logo, await MargesAsync(ct)), ct);
        return new FichierDocument(OffresDocx.NomPdf(devis.MotDirecteur, numero, version), pdf);
    }

    // Lot O2 : offre générée depuis les modèles (OFR210) comme à la création dans Offre.exe, sans écriture dans OFR200
    public async Task<FichierDocument?> GenererAsync(int numero, int version, string? langue, bool avecLogo, bool enDocx, CancellationToken ct = default)
    {
        var (societe, devis) = await DevisAsync(numero, version, ct);
        if (devis is null) return null;
        var brute = (langue ?? "").Trim().ToLowerInvariant() switch { "fr" => " ", "en" => "1", _ => (string?)null };
        var lues = await donnees.LireGenerationAsync(societe, numero, version, brute, ct);
        if (lues is null) return null;

        var docx = OffreGeneration.Generer(
            lues.Chapitres.ToDictionary(c => c.Key, c => c.Value.Docx),
            OffreRegles.Contenu(lues, DateOnly.FromDateTime(DateTime.Today)));
        var nom = OffresDocx.NomPdf(devis.MotDirecteur, numero, version);
        if (enDocx) return new FichierDocument(Path.ChangeExtension(nom, ".docx"), docx);
        var logo = avecLogo ? OffresDocx.Logo(DossierLogos(), societe, devis.Enseigne) : null;
        return new FichierDocument(nom, await convertisseur.DocxVersPdfAsync(OffresDocx.PourImpression(docx, logo, await MargesAsync(ct)), ct));
    }

    // ---------- Lot O3 : saisie de l'offre (FEN_Offre : BTN_Chargement, CreationOffre, FEN_CopierOffre, BTN_Valider) ----------
    public async Task<SaisieOffre?> LireSaisieAsync(int numero, int version, CancellationToken ct = default)
    {
        var (societe, devis) = await DevisAsync(numero, version, ct);
        if (devis is null) return null;
        var langue = OffresDocx.Langue(devis.Langue);
        var offre = (await ListerAsync(numero, version, ct)).FirstOrDefault(o => o.Langue == langue);
        var docx = offre is null ? null : await donnees.LireDocxAsync(societe, numero, version, Brute(langue), ct);
        return new SaisieOffre(numero, version, devis.MotDirecteur, langue, offre,
            docx is null ? "" : OffresDocx.Empreinte(docx));
    }

    public async Task CreerAsync(int numero, int version, string langue, CopieOffre? copie, bool remplacer, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var (societe, devis) = await DevisAsync(numero, version, ct);
        if (devis is null) throw new RegleMetierException($"Le devis {numero:00000}/{version} n'existe pas ou ne vous est pas accessible.");
        var brute = Brute(langue);
        var existantes = await donnees.ListerAsync(societe, numero, version, ct);
        if (!remplacer && existantes.Any(o => OffresDocx.Langue(o.Langue) == OffresDocx.Langue(brute)))
            throw new RegleMetierException("Une offre existe déjà dans cette langue pour cette version du devis.");

        // Offre à copier : celle de l'autre devis dans la même langue, à défaut la première (Offre.exe ne filtre pas la langue)
        byte[]? source = null;
        if (copie is not null)
        {
            var libelle = $"{copie.Numero:00000}/{copie.Version}";
            if (copie.Numero == numero && copie.Version == version)
                throw new RegleMetierException("La copie se fait depuis un autre devis ou une autre version.");
            if ((await DevisAsync(copie.Numero, copie.Version, ct)).Devis is null)
                throw new RegleMetierException($"Le devis à copier {libelle} n'existe pas ou ne vous est pas accessible.");
            var offres = await donnees.ListerAsync(societe, copie.Numero, copie.Version, ct);
            var choisie = offres.FirstOrDefault(o => OffresDocx.Langue(o.Langue) == OffresDocx.Langue(brute)) ?? offres.FirstOrDefault();
            if (choisie is null) throw new RegleMetierException($"Le devis {libelle} n'a pas d'offre à copier.");
            source = await donnees.LireDocxAsync(societe, copie.Numero, copie.Version, choisie.Langue, ct)
                ?? throw new RegleMetierException($"L'offre du devis {libelle} est illisible.");
        }

        byte[] docx;
        if (copie is { Globalite: true }) docx = source!;
        else
        {
            var lues = await donnees.LireGenerationAsync(societe, numero, version, brute, ct)
                ?? throw new RegleMetierException($"Le devis {numero:00000}/{version} est introuvable.");
            try
            {
                docx = OffreGeneration.Generer(
                    lues.Chapitres.ToDictionary(c => c.Key, c => c.Value.Docx),
                    OffreRegles.Contenu(lues, DateOnly.FromDateTime(DateTime.Today)));
                if (source is not null) docx = OffreGeneration.RemplacerChapitre(docx, source, "Chapitre_Corps");
            }
            catch (InvalidOperationException ex)   // aucun modèle, chapitre « corps » introuvable dans l'offre à copier
            {
                throw new RegleMetierException(ex.Message);
            }
        }
        await donnees.EnregistrerAsync(societe, numero, version, brute, docx, OffresDocx.Empreinte(docx),
            copie is null ? "G" : "P", u.Profil, ct);
    }

    // ---------- Lot O3d : le fichier s'ouvre dans Word, le client le redépose ----------
    public async Task<FichierDocument?> FichierAsync(int numero, int version, CancellationToken ct = default)
    {
        var (societe, devis) = await DevisAsync(numero, version, ct);
        if (devis is null) return null;
        var docx = await donnees.LireDocxAsync(societe, numero, version, Brute(OffresDocx.Langue(devis.Langue)), ct);
        return docx is null ? null
            : new FichierDocument(Path.ChangeExtension(OffresDocx.NomPdf(devis.MotDirecteur, numero, version), ".docx"), docx);
    }

    public async Task DeposerAsync(int numero, int version, string empreinte, byte[] docx, CancellationToken ct = default)
    {
        if (!EstDocx(docx)) throw new RegleMetierException("Ce fichier n'est pas un document Word (.docx).");
        var (societe, _, brute, profil) = await PourRetoucheAsync(numero, version, empreinte, ct);
        await EcrireAsync(societe, numero, version, brute, docx, profil, ct);
    }

    // Rechargement d'un chapitre depuis les modèles (RechargementEntete / Corps / Prix / Pied d'Offre.exe) :
    // l'offre est régénérée, et seul le chapitre demandé remplace celui de l'offre enregistrée.
    public async Task<string> RechargerChapitreAsync(int numero, int version, string langue, string chapitre,
        string empreinte, CancellationToken ct = default)
    {
        var (societe, docx, brute, profil) = await PourRetoucheAsync(numero, version, empreinte, ct);
        var signet = OffreGeneration.Chapitres.Where(c => c.Code == chapitre).Select(c => c.Signet).FirstOrDefault()
            ?? throw new RegleMetierException($"Chapitre inconnu : {chapitre}.");
        var lues = await donnees.LireGenerationAsync(societe, numero, version, brute, ct)
            ?? throw new RegleMetierException($"Le devis {numero:00000}/{version} est introuvable.");
        try
        {
            var generee = OffreGeneration.Generer(
                lues.Chapitres.ToDictionary(c => c.Key, c => c.Value.Docx),
                OffreRegles.Contenu(lues, DateOnly.FromDateTime(DateTime.Today)));
            return await EcrireAsync(societe, numero, version, brute,
                OffreGeneration.RemplacerChapitre(docx, generee, signet), profil, ct);
        }
        catch (InvalidOperationException ex)   // aucun modèle, ou chapitre absent de l'offre (offre convertie retouchée)
        {
            throw new RegleMetierException(ex.Message);
        }
    }

    // Un .docx est un fichier zip : « PK » en tête. Contrôle minimal, avant d'écrire en base le fichier déposé.
    private static bool EstDocx(byte[] fichier) => fichier.Length > 4 && fichier[0] == 'P' && fichier[1] == 'K';

    // Offre à modifier : devis accessible, offre présente, et pas modifiée depuis son ouverture (contrôle optimiste,
    // qui remplace le verrou PRTLCK d'Offre.exe)
    private async Task<(int Societe, byte[] Docx, string Brute, string Profil)> PourRetoucheAsync(
        int numero, int version, string empreinte, CancellationToken ct)
    {
        var u = await utilisateur.ExigerAsync();
        var (societe, devis) = await DevisAsync(numero, version, ct);
        if (devis is null) throw new RegleMetierException($"Le devis {numero:00000}/{version} n'existe pas ou ne vous est pas accessible.");
        var brute = Brute(OffresDocx.Langue(devis.Langue));
        var docx = await donnees.LireDocxAsync(societe, numero, version, brute, ct)
            ?? throw new RegleMetierException("Cette offre n'existe plus.");
        if (OffresDocx.Empreinte(docx) != empreinte.Trim())
            throw new RegleMetierException("L'offre a été modifiée depuis son ouverture : rouvrez le fichier avant de le déposer.");
        return (societe, docx, brute, u.Profil);
    }

    private async Task<string> EcrireAsync(int societe, int numero, int version, string brute, byte[] docx,
        string profil, CancellationToken ct)
    {
        var empreinte = OffresDocx.Empreinte(docx);
        await donnees.EnregistrerAsync(societe, numero, version, brute, docx, empreinte, "D", profil, ct);
        return empreinte;
    }

    private static string Brute(string langue) => langue.Trim().ToLowerInvariant() == "en" ? "1" : " ";

    // Devis de la société de la session, restriction représentant comprise (comme la consultation)
    private async Task<(int Societe, OffreDevisBrut? Devis)> DevisAsync(int numero, int version, CancellationToken ct)
    {
        var u = await utilisateur.ExigerAsync();
        if (!(await droits.LireAsync(u.Profil, ct)).Edition) return (u.Societe, null);   // DEV100 : Total ou Édition interdits (27/11)
        var devis = await donnees.LireDevisAsync(u.Societe, numero, version, ct);
        if (devis is null) return (u.Societe, null);
        var impose = await consultation.RepresentantImposeAsync(u.Societe, u.Profil, ct);
        return impose is not null && devis.Representant != impose ? (u.Societe, null) : (u.Societe, devis);
    }

    // Marges d'impression (Offre.ini, [GENERAL] Haut / Bas / Gauche / Droite, menu « Marges » d'Offre.exe, appliquées par
    // iMarge avant l'impression) : paramètres de la société, saisis par « ⚙ Paramètres > Marges d'impression des offres »
    // (MargesOffresSaas). Recette du 20/11 : sans elles, le texte des pages 2 et suivantes démarrait sur le papier à
    // en-tête. Une marge à 0 garde celle du .docx.
    private async Task<MargesOffre> MargesAsync(CancellationToken ct)
    {
        var m = await MargesOffresSaas.LireAsync(parametres, ct);
        decimal? Reglee(decimal v) => v > 0 ? v : null;
        return new MargesOffre(Reglee(m.Haut), Reglee(m.Bas), Reglee(m.Gauche), Reglee(m.Droite));
    }

    // Dossier des logos de l'application (comme les autres éditions) : Documents:Logos, sinon Logos à côté de NetPrint.Web
    private string DossierLogos() =>
        config["Documents:Logos"] is { Length: > 0 } configure ? configure : Path.Combine(env.ContentRootPath, "Logos");
}

// ---------- Règles d'Offre.exe sur le document, sans base ----------
internal static class OffresDocx
{
    public const string RepereSautDePage = "------------ saut de page -------------";

    public static string Langue(string brute) => brute.Trim() == "1" ? "en" : "fr";

    // Empreinte du .docx enregistré (OFR200.OFEMPR) : un dépôt fait sur une version dépassée sera refusé
    public static string Empreinte(byte[] docx) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(docx));

    // R14 : LogoOfr, puis LogoOfr<soc><enseigne> et Logo<soc><enseigne> (avec enseigne) ou LogoOfr<soc> et Logo<soc>
    // (sans enseigne), société sur 4 chiffres ; tous en .jpg, puis tous en .bmp. Pas de repli d'une enseigne vers la
    // société seule, comme Offre.exe.
    public static IEnumerable<string> NomsLogo(int societe, string enseigne)
    {
        var e = enseigne.Trim();
        var noms = e != ""
            ? new[] { "LogoOfr", $"LogoOfr{societe:0000}{e}", $"Logo{societe:0000}{e}" }
            : new[] { "LogoOfr", $"LogoOfr{societe:0000}", $"Logo{societe:0000}" };
        foreach (var ext in new[] { ".jpg", ".bmp" })
            foreach (var n in noms) yield return n + ext;
    }

    public static (byte[] Contenu, string Extension)? Logo(string dossier, int societe, string enseigne)
    {
        if (!Directory.Exists(dossier)) return null;
        foreach (var nom in NomsLogo(societe, enseigne))
            if (Path.Combine(dossier, nom) is var chemin && File.Exists(chemin))
                return (File.ReadAllBytes(chemin), Path.GetExtension(nom));
        return null;
    }

    // R15 : « <mot directeur> Offre <devis>-<version>.pdf », caractères interdits du mot directeur remplacés par un blanc
    public static string NomPdf(string motDirecteur, int numero, int version)
    {
        var mot = string.Concat(motDirecteur.Trim().Select(c => "\\/:*?\"<>|".Contains(c) ? ' ' : c)).Trim();
        return $"{(mot == "" ? "" : mot + " ")}Offre {numero:00000}-{version}.pdf";
    }

    // Copie du .docx prête à imprimer : repères de saut de page retirés, fond de page sur chaque page si demandé, marges
    // d'Offre.ini (toutes les sections, avec ou sans fond de page, comme iMarge)
    public static byte[] PourImpression(byte[] docx, (byte[] Contenu, string Extension)? logo, MargesOffre? marges = null)
    {
        using var flux = new MemoryStream();
        flux.Write(docx);
        using (var doc = WordprocessingDocument.Open(flux, true))
        {
            var corps = doc.MainDocumentPart?.Document.Body ?? throw new InvalidOperationException("Document d'offre sans contenu.");
            foreach (var t in corps.Descendants<Text>().Where(t => t.Text.Contains(RepereSautDePage)))
                t.Text = t.Text.Replace(RepereSautDePage, "");
            if (logo is { } l) FondDePage(doc.MainDocumentPart!, l.Contenu, l.Extension);
            if (marges is { Vide: false } m) AppliquerMarges(corps, m);
            doc.MainDocumentPart!.Document.Save();
        }
        return flux.ToArray();
    }

    // Marges en mm → twips (1 mm = 1440 / 25,4) dans chaque section ; une marge non réglée garde la valeur du .docx
    private static void AppliquerMarges(Body corps, MargesOffre m)
    {
        static uint Twips(decimal mm) => (uint)Math.Round(mm * 1440m / 25.4m, MidpointRounding.AwayFromZero);
        var sections = corps.Descendants<SectionProperties>().ToList();
        if (sections.Count == 0)
        {
            var sp = new SectionProperties();
            corps.Append(sp);
            sections.Add(sp);
        }
        foreach (var section in sections)
        {
            var marge = section.GetFirstChild<PageMargin>();
            if (marge is null)
            {
                // A4 de Word par défaut : 25 mm haut / bas / gauche / droite, en-tête et pied à 12,5 mm
                marge = new PageMargin { Top = 1417, Bottom = 1417, Left = 1417U, Right = 1417U, Header = 708U, Footer = 708U, Gutter = 0U };
                section.Append(marge);
            }
            if (m.Haut is { } h) marge.Top = (int)Twips(h);
            if (m.Bas is { } b) marge.Bottom = (int)Twips(b);
            if (m.Gauche is { } g) marge.Left = Twips(g);
            if (m.Droite is { } d) marge.Right = Twips(d);
        }
    }

    // Image sur toute la page, derrière le texte, dans l'en-tête de chaque section (première page comprise)
    private static void FondDePage(MainDocumentPart principal, byte[] image, string extension)
    {
        var sections = principal.Document.Body!.Descendants<SectionProperties>().ToList();
        if (sections.Count == 0)
        {
            var sp = new SectionProperties();
            principal.Document.Body.Append(sp);
            sections.Add(sp);
        }
        var numero = 1U;
        foreach (var section in sections)
        {
            var taille = section.GetFirstChild<PageSize>();
            long largeur = (taille?.Width?.Value ?? 11906U) * 635L, hauteur = (taille?.Height?.Value ?? 16838U) * 635L;   // twips → EMU (A4 par défaut)
            var types = new List<HeaderFooterValues> { HeaderFooterValues.Default };
            if (section.GetFirstChild<TitlePage>() is not null) types.Add(HeaderFooterValues.First);
            if (principal.DocumentSettingsPart?.Settings.GetFirstChild<EvenAndOddHeaders>() is not null) types.Add(HeaderFooterValues.Even);
            foreach (var type in types)
            {
                var reference = section.Elements<HeaderReference>().FirstOrDefault(r => r.Type?.Value == type);
                HeaderPart entete;
                if (reference?.Id?.Value is { } id && principal.GetPartById(id) is HeaderPart existant) entete = existant;
                else
                {
                    entete = principal.AddNewPart<HeaderPart>();
                    entete.Header = new Header(new Paragraph());
                    reference?.Remove();
                    section.PrependChild(new HeaderReference { Type = type, Id = principal.GetIdOfPart(entete) });
                }
                var part = entete.AddImagePart(extension.Equals(".bmp", StringComparison.OrdinalIgnoreCase) ? ImagePartType.Bmp : ImagePartType.Jpeg);
                using (var s = new MemoryStream(image)) part.FeedData(s);
                var ancre = Ancre(entete.GetIdOfPart(part), largeur, hauteur, numero++);
                var paragraphe = entete.Header!.GetFirstChild<Paragraph>() ?? entete.Header.AppendChild(new Paragraph());
                paragraphe.AppendChild(new Run(ancre));
                entete.Header.Save();
            }
        }
    }

    // wp:anchor derrière le texte (behindDoc), positionné en 0,0 de la page, à la taille de la page
    private static Drawing Ancre(string relation, long largeur, long hauteur, uint numero) => new()
    {
        InnerXml = $"""
            <wp:anchor distT="0" distB="0" distL="0" distR="0" simplePos="0" relativeHeight="0" behindDoc="1" locked="1"
                layoutInCell="1" allowOverlap="1"
                xmlns:wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"
                xmlns:pic="http://schemas.openxmlformats.org/drawingml/2006/picture"
                xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <wp:simplePos x="0" y="0"/>
              <wp:positionH relativeFrom="page"><wp:posOffset>0</wp:posOffset></wp:positionH>
              <wp:positionV relativeFrom="page"><wp:posOffset>0</wp:posOffset></wp:positionV>
              <wp:extent cx="{largeur}" cy="{hauteur}"/>
              <wp:effectExtent l="0" t="0" r="0" b="0"/>
              <wp:wrapNone/>
              <wp:docPr id="{numero + 9000}" name="Fond de page {numero}"/>
              <wp:cNvGraphicFramePr/>
              <a:graphic>
                <a:graphicData uri="http://schemas.openxmlformats.org/drawingml/2006/picture">
                  <pic:pic>
                    <pic:nvPicPr><pic:cNvPr id="{numero + 9000}" name="Fond de page"/><pic:cNvPicPr/></pic:nvPicPr>
                    <pic:blipFill><a:blip r:embed="{relation}"/><a:stretch><a:fillRect/></a:stretch></pic:blipFill>
                    <pic:spPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="{largeur}" cy="{hauteur}"/></a:xfrm>
                      <a:prstGeom prst="rect"><a:avLst/></a:prstGeom></pic:spPr>
                  </pic:pic>
                </a:graphicData>
              </a:graphic>
            </wp:anchor>
            """,
    };
}

// Marges d'impression d'une offre, en mm (null : celle du .docx)
internal sealed record MargesOffre(decimal? Haut, decimal? Bas, decimal? Gauche, decimal? Droite)
{
    public bool Vide => Haut is null && Bas is null && Gauche is null && Droite is null;
}
