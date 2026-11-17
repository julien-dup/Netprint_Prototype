using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Offres de prix, lot O2 : génération depuis les modèles (blocs répétés, mots-clés) et règles d'Offre.exe, sans base ni Word
public class OffreGenerationTests
{
    private static readonly IReadOnlyList<IReadOnlyDictionary<string, string>> Aucune = [];

    // ---------- Document ----------

    [Fact]
    public void Les_quatre_chapitres_sont_assembles_dans_l_ordre_avec_leurs_signets()
    {
        var docx = OffreGeneration.Generer(new Dictionary<string, byte[]>
        {
            ["I"] = Modele(["pied"]), ["E"] = Modele(["entête"]), ["P"] = Modele(["prix"]), ["C"] = Modele(["corps"]),
        }, Contenu());
        Assert.Equal(new[] { "entête", "corps", "prix", "pied" }, Paragraphes(docx));
        Assert.Equal(new[] { "Chapitre_Entete", "Chapitre_Corps", "Chapitre_Prix", "Chapitre_Pied" }, Signets(docx));
    }

    [Fact]
    public void Un_chapitre_sans_modele_laisse_une_ligne_vide() =>
        Assert.Equal(new[] { "", "corps", "", "" }, Paragraphes(OffreGeneration.Generer(
            new Dictionary<string, byte[]> { ["C"] = Modele(["corps"]) }, Contenu())));

    [Fact]
    public void Sans_aucun_modele_la_generation_est_refusee() =>
        Assert.Throws<InvalidOperationException>(() => OffreGeneration.Generer(new Dictionary<string, byte[]>(), Contenu()));

    [Fact]
    public void Prix_horizontal_une_ligne_par_hypothese_balise_coupee_et_unite_suivante()
    {
        // « <\DETAILPRIX> » coupé en deux morceaux par Word ; <US>…<\US> retiré quand le prix à l'unité suivante est nul
        var modele = Modele(["<DETAILPRIX><$EQTE> ex", "\t", "<$EPXU> € <US>+ <$EPXM> €<\\US>", "<", "\\DETAILPRIX>"]);
        var prix = new[]
        {
            Ligne(("<$EQTE>", "    3 000"), ("<$EPXU>", "165,00"), ("<$EPXM>", "0,00"), (OffreRegles.SansUniteSuivante, "")),
            Ligne(("<$EQTE>", "10 000"), ("<$EPXU>", "58,10"), ("<$EPXM>", "5,00")),
        };
        var docx = OffreGeneration.Generer(new Dictionary<string, byte[]> { ["P"] = modele }, Contenu(prix: prix));
        Assert.Equal(new[] { "", "", "3 000 ex\t165,00 € ", "10 000 ex\t58,10 € + 5,00 €", "" }, Paragraphes(docx));
    }

    [Fact]
    public void Detail_sur_deux_paragraphes_une_copie_par_element_et_la_suite_apres_la_derniere()
    {
        var modele = Modele(["Format : <$ELF> mm"], ["<DETAIL>- Support : <$DLSP> <$ENOR>"], ["- Impression : <$DIM><\\DETAIL>", "fin"]);
        var details = new[]
        {
            Ligne(("<$DLSP>", "COUCHE "), ("<$DIM>", "4 Couleurs")),
            Ligne(("<$DLSP>", "KRAFT"), ("<$DIM>", "")),
        };
        var motsCles = new Dictionary<string, string> { ["<$ELF>"] = "210", ["<$ENOR>"] = "ISO\n2014" };
        var docx = OffreGeneration.Generer(new Dictionary<string, byte[]> { ["C"] = modele }, Contenu(motsCles, details));
        Assert.Equal(new[]
        {
            "", "Format : 210 mm",
            "- Support : COUCHE ISO\n2014", "- Impression : 4 Couleurs",
            "- Support : KRAFT ISO\n2014", "- Impression : fin",
            "", "",
        }, Paragraphes(docx));
    }

    [Fact]
    public void Bloc_sans_donnee_retire_et_mot_cle_inconnu_garde()
    {
        var modele = Modele(["avant ", "<DETAILFRAIS>+ <$EFRA><\\DETAILFRAIS>", " après <$XYZ>"]);
        var docx = OffreGeneration.Generer(new Dictionary<string, byte[]> { ["P"] = modele }, Contenu());
        Assert.Equal(new[] { "", "", "avant  après <$XYZ>", "" }, Paragraphes(docx));
    }

    [Fact]
    public void Frais_une_ligne_par_frais()
    {
        var modele = Modele(["<DETAILFRAIS>+ <$EFRA>", "\t", "<$EFPV> €<\\DETAILFRAIS>"]);
        var frais = new[] { Ligne(("<$EFRA>", "Frais de forme"), ("<$EFPV>", "270,00")), Ligne(("<$EFRA>", "Clichés"), ("<$EFPV>", "75,00")) };
        var docx = OffreGeneration.Generer(new Dictionary<string, byte[]> { ["P"] = modele }, Contenu(frais: frais));
        Assert.Equal(new[] { "", "", "+ Frais de forme\t270,00 €", "+ Clichés\t75,00 €", "" }, Paragraphes(docx));
    }

    [Fact]
    public void Prix_vertical_une_colonne_par_hypothese()
    {
        var modele = Modele(["<DETAILPRIX>Quantité :", "\t", "<$EQTE>"], ["Prix :", "\t", "<$EPXU> €<\\DETAILPRIX>"]);
        var prix = new[] { Ligne(("<$EQTE>", "3 000"), ("<$EPXU>", "165,00")), Ligne(("<$EQTE>", "10 000"), ("<$EPXU>", "58,10")) };
        var docx = OffreGeneration.Generer(new Dictionary<string, byte[]> { ["P"] = modele }, Contenu(prix: prix, horizontal: false));
        Assert.Equal(new[] { "", "", "Quantité :\t3 000\t10 000", "Prix :\t165,00 €\t58,10 €", "" }, Paragraphes(docx));
    }

    [Fact]
    public void Copie_du_corps_d_une_offre_convertie_par_Word()
    {
        // Offre convertie : le signet d'un chapitre est dans son premier paragraphe, sa fin dans le chapitre suivant
        byte[] source;
        using (var flux = new MemoryStream())
        {
            using (var doc = WordprocessingDocument.Create(flux, WordprocessingDocumentType.Document))
            {
                Paragraph P(string texte, params OpenXmlElement[] reperes) =>
                    new(reperes.Append(new Run(new Text(texte))));
                var principal = doc.AddMainDocumentPart();
                principal.Document = new Document(new Body(
                    P("entête source", new BookmarkStart { Id = "0", Name = "Chapitre_Entete" }),
                    P("corps source 1", new BookmarkStart { Id = "1", Name = "Chapitre_Corps" }, new BookmarkEnd { Id = "0" }),
                    P("corps source 2"),
                    P("prix source", new BookmarkStart { Id = "2", Name = "Chapitre_Prix" }, new BookmarkEnd { Id = "1" }),
                    new BookmarkEnd { Id = "2" }));
                principal.Document.Save();
            }
            source = flux.ToArray();
        }
        var offre = OffreGeneration.Generer(new Dictionary<string, byte[]>
        {
            ["E"] = Modele(["entête"]), ["C"] = Modele(["corps"], ["suite"]), ["P"] = Modele(["prix"]), ["I"] = Modele(["pied"]),
        }, Contenu());
        var copie = OffreGeneration.RemplacerChapitre(offre, source, "Chapitre_Corps");
        Assert.Equal(new[] { "entête", "corps source 1", "corps source 2", "prix", "pied" }, Paragraphes(copie));
        Assert.Equal(new[] { "Chapitre_Entete", "Chapitre_Corps", "Chapitre_Prix", "Chapitre_Pied" }, Signets(copie));
        Assert.Throws<InvalidOperationException>(() => OffreGeneration.RemplacerChapitre(offre, source, "Chapitre_Pied"));
    }

    // ---------- Règles ----------

    [Theory]
    [InlineData("1600", 2, "1 600,00")]
    [InlineData("10000", 0, "10 000")]
    [InlineData("58.1", 2, "58,10")]
    [InlineData("0", 2, "0,00")]
    public void Nombre_comme_NumeriqueVersChaine(string valeur, int decimales, string attendu) =>
        Assert.Equal(attendu, OffreRegles.Nombre(decimal.Parse(valeur, System.Globalization.CultureInfo.InvariantCulture), decimales));

    [Theory]
    [InlineData("91.50", "91.5")]
    [InlineData("210.00", "210")]
    [InlineData("0", "0")]
    public void Reel_comme_WLangage(string valeur, string attendu) =>
        Assert.Equal(attendu, OffreRegles.Reel(decimal.Parse(valeur, System.Globalization.CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("VIREMENT", 30, 15, "VIREMENT à 30 jours le 15")]
    [InlineData("CHEQUE", 0, 0, "CHEQUE à réception")]
    [InlineData("TRAITE", 60, 31, "TRAITE à 60 jours fin de mois")]
    public void Conditions_de_reglement(string mode, int jours, int jour, string attendu) =>
        Assert.Equal(attendu, OffreRegles.ConditionsDeReglement(mode, jours, jour));

    [Theory]
    [InlineData("T", 3, 2, "1 facture")]
    [InlineData("L", 3, 2, "6 factures")]
    [InlineData("1", 1, 1, "1 facture")]
    [InlineData(" ", 3, 2, "")]
    public void Nombre_de_factures(string defatl, int lieux, int fractionnements, string attendu) =>
        Assert.Equal(attendu, OffreRegles.NombreDeFactures(defatl.Trim(), lieux, fractionnements));

    [Fact]
    public void Entete_date_devis_et_hauteur_en_pouces()
    {
        var entete = new LigneOffre
        {
            ["RDEV"] = 3605m, ["RVERS"] = 0m, ["DEDES1"] = " ETIQ. FORMAT 40 X 55MM ", ["DELRFF"] = 91.50m, ["DEHAFF"] = 121m,
            ["DECODH"] = "P", ["DEMON"] = "E", ["DEPORT"] = "F", ["DEDEP"] = "14", ["DEVILL"] = "HONFLEUR",
        };
        var client = new LigneOffre { ["CNOM"] = "INTERPARFUMS", ["CVILLE"] = "PARIS", ["LIBREG"] = "VIREMENT", ["CNBJOU"] = 30m, ["CJOULE"] = 15m, ["CDEPT"] = "75" };
        var m = OffreRegles.Entete(Donnees(entete, client: client), new DateOnly(2024, 4, 30));
        Assert.Equal("30/04/2024", m["<$GDT1>"]);
        Assert.Equal("30 avril 2024", m["<$GDT2>"]);
        Assert.Equal("3605/0", m["<$EDEV>"]);
        Assert.Equal("ETIQ. FORMAT 40 X 55MM", m["<$EDS1>"]);
        Assert.Equal("91.5", m["<$ELF>"]);
        Assert.Equal("12\"1", m["<$EHF>"]);
        Assert.Equal("Eur", m["<$ELMO>"]);
        Assert.Equal("Franco", m["<$ETYP>"]);
        Assert.Equal("HONFLEUR", m["<$EVIA>"]);   // la ville du devis passe avant celle du client
        Assert.Equal("14", m["<$EDPA>"]);
        Assert.Equal("INTERPARFUMS", m["<$CRS>"]);
        Assert.Equal("VIREMENT à 30 jours le 15", m["<$LREG>"]);
    }

    [Fact]
    public void Prix_total_selon_l_unite_de_vente()
    {
        var auMille = new LigneOffre { ["DEQTED"] = 3000m, ["DEPVR"] = 165m, ["TNUM"] = 1000m, ["DEUNIT"] = "ML", ["LIBUV"] = "Le Mille", ["DEPVRM"] = 0m };
        var leTout = new LigneOffre { ["DEQTED"] = 3000m, ["DEPVR"] = 495m, ["TNUM"] = 999999999m, ["DEUNIT"] = "FO", ["LIBUV"] = "Le Tout", ["DEPVRM"] = 12m };
        var prix = OffreRegles.Prix(Donnees(new LigneOffre(), prix: [auMille, leTout]));
        Assert.Equal("3 000", prix[0]["<$EQTE>"]);
        Assert.Equal("165,00", prix[0]["<$EPXU>"]);
        Assert.Equal("495,00", prix[0]["<$EPXQ>"]);
        Assert.Equal("Le Mille", prix[0]["<$ELUS>"]);
        Assert.True(prix[0].ContainsKey(OffreRegles.SansUniteSuivante));
        Assert.Equal("495,00", prix[1]["<$EPXQ>"]);   // unité « le tout » : le prix n'est pas divisé
        Assert.Equal("Le Mille", prix[1]["<$ELUS>"]);
        Assert.False(prix[1].ContainsKey(OffreRegles.SansUniteSuivante));
    }

    [Fact]
    public void Details_liasse_par_element_brochure_par_groupe()
    {
        LigneOffre Element(int numero, int pages, int idem) => new()
        {
            ["RELMT"] = (decimal)numero, ["DDSENS"] = "FR", ["DDSORT"] = "COUCHE", ["DDSSOR"] = "MAT", ["DDGRAM"] = 135m, ["DDCOUL"] = "BLA",
            ["DDCRO"] = 4m, ["DDCVO"] = 4m, ["DDPAGE"] = (decimal)pages, ["DDIDEM"] = (decimal)idem,
        };
        LigneOffre[] elements = [Element(1, 4, 1), Element(2, 8, 2)];
        var liasse = OffreRegles.Details(Donnees(new LigneOffre(), elements: elements), new Dictionary<string, string>(), liasse: true);
        Assert.Equal(new[] { "4", "16" }, liasse.Select(d => d["<$DPAG>"]));
        var brochure = OffreRegles.Details(Donnees(new LigneOffre(), elements: elements), new Dictionary<string, string>(), liasse: false);
        Assert.Equal(new[] { "20" }, brochure.Select(d => d["<$DPAG>"]));
    }

    [Fact]
    public void Format_ouvert_calcule_par_les_coefficients_du_pli()
    {
        var entete = new LigneOffre { ["DELRFF"] = 100m, ["DEHAFF"] = 200m, ["DELRFA"] = 0m, ["TTYPDT"] = "6" };
        var element = new LigneOffre { ["RELMT"] = 1m, ["DDPLI"] = "2V", ["DDPAGE"] = 4m, ["DDIDEM"] = 1m, ["DDTFON"] = 3m, ["DDCRO"] = 4m, ["DDCCR"] = "Q" };
        var pli = new LigneOffre { ["RPLI"] = "2V", ["RPAGE"] = 4m, ["RORIEN"] = "I", ["PINF1C"] = 2m, ["PINF2C"] = 1m, ["PINDC1"] = 1m, ["PINDC2"] = 0m };
        var impression = new LigneOffre { ["RTYPD"] = "*", ["RCRO"] = 4m, ["RCVO"] = 0m, ["RCCR"] = "Q", ["RCCV"] = "", ["OLCLB1"] = "Quadri recto", ["OLCLB2"] = " " };
        var motsCles = new Dictionary<string, string> { ["<$DLO>"] = "0", ["<$DHO>"] = "0" };
        var details = OffreRegles.Details(Donnees(entete, elements: [element], plis: [pli], impressions: [impression]), motsCles, liasse: true);
        Assert.Equal("206", motsCles["<$DLO>"]);   // 100 × 2 + fond perdu 3 × 2 × 1
        Assert.Equal("200", motsCles["<$DHO>"]);
        Assert.Equal("Quadri recto", details[0]["<$DIM>"]);   // libellé du type « * » à défaut du type de produit
        Assert.Equal("100", details[0]["<$DLF>"]);            // format fini du devis à défaut de celui de l'élément
    }

    [Fact]
    public void Modele_choisi_avec_repli()
    {
        LigneOffre M(string type, string categorie, string sousCategorie, string chapitre) =>
            new() { ["OMTYPD"] = type, ["RCAT"] = categorie, ["RSCAT"] = sousCategorie, ["OMCHAP"] = chapitre, ["OMPRES"] = type + categorie + sousCategorie };
        LigneOffre[] modeles = [M(" ", " ", " ", "C"), M("6", "01", " ", "C"), M("2", "02", "D", "C"), M("6", "01", " ", "P")];
        Assert.Equal("202D", OffresDb2.ChoisirModele(modeles, "C", "2", "02", "D")!.T("OMPRES"));
        Assert.Equal("601", OffresDb2.ChoisirModele(modeles, "C", "6", "01", "X")!.T("OMPRES"));   // sous-catégorie à blanc
        Assert.Equal("", OffresDb2.ChoisirModele(modeles, "C", "6", "09", "X")!.T("OMPRES"));      // tout à blanc
        Assert.Null(OffresDb2.ChoisirModele(modeles, "E", "6", "01", " "));
    }

    // ---------- Outils ----------

    private static ContenuOffre Contenu(Dictionary<string, string>? motsCles = null,
        IReadOnlyList<IReadOnlyDictionary<string, string>>? details = null, IReadOnlyList<IReadOnlyDictionary<string, string>>? prix = null,
        IReadOnlyList<IReadOnlyDictionary<string, string>>? frais = null, bool horizontal = true) =>
        new(motsCles ?? new Dictionary<string, string>(), details ?? Aucune, prix ?? Aucune, frais ?? Aucune, horizontal);

    private static IReadOnlyDictionary<string, string> Ligne(params (string Cle, string Valeur)[] valeurs) =>
        valeurs.ToDictionary(v => v.Cle, v => v.Valeur);

    private static DonneesGenerationOffre Donnees(LigneOffre entete, LigneOffre? client = null, LigneOffre[]? elements = null,
        LigneOffre[]? plis = null, LigneOffre[]? impressions = null, LigneOffre[]? prix = null) =>
        new(" ", entete, [], client, null, null, elements ?? [], [], impressions ?? [], plis ?? [], prix ?? [], [],
            new Dictionary<string, ModeleOffreBrut>());

    // Un modèle : un tableau de morceaux de texte par paragraphe (« \t » = tabulation)
    private static byte[] Modele(params string[][] paragraphes)
    {
        using var flux = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(flux, WordprocessingDocumentType.Document))
        {
            var principal = doc.AddMainDocumentPart();
            principal.Document = new Document(new Body(paragraphes.Select(p => (OpenXmlElement)new Paragraph(
                p.Select(m => m == "\t" ? new Run(new TabChar()) : new Run(new Text(m) { Space = SpaceProcessingModeValues.Preserve })))).ToArray()));
            principal.Document.Save();
        }
        return flux.ToArray();
    }

    // Texte de chaque paragraphe, tabulations et retours à la ligne compris
    private static List<string> Paragraphes(byte[] docx)
    {
        using var flux = new MemoryStream(docx);
        using var doc = WordprocessingDocument.Open(flux, false);
        return doc.MainDocumentPart!.Document.Body!.Elements<Paragraph>().Select(p => string.Concat(p.Descendants().Select(e => e switch
        {
            Text t => t.Text,
            TabChar => "\t",
            Break => "\n",
            _ => "",
        }))).ToList();
    }

    private static List<string> Signets(byte[] docx)
    {
        using var flux = new MemoryStream(docx);
        using var doc = WordprocessingDocument.Open(flux, false);
        return doc.MainDocumentPart!.Document.Body!.Descendants<BookmarkStart>().Select(b => b.Name!.Value!).ToList();
    }
}
