using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Noyau.Canevas;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P4f : texte libre proposé à un dossier qui n'en a pas (DOS596 SPCRE) : texte du devis, sinon canevas du chapitre 9
public sealed class PropositionTexteLibreTests
{
    private static readonly DateOnly Aujourdhui = new(2026, 11, 5);

    private static LigneCanevas Ligne(int numero, string texte, string type = "", bool gras = false) =>
        new("2", "02", "", "9", "", numero, texte, gras, type);

    private static readonly DossierTexte Dossier = new()
    {
        Numero = 85175, Cle = "4", TypeProduit = "2", Categorie = "02", SousCategorie = "D", CompteClient = 20, CompteClientFacture = 0,
        Client = new AdresseTexte("SA", "IMPRIMERIE DU NORD", "12 rue des Presses", "", "59000", "LILLE"),
        LibelleModeReglement = "Traite", JoursEcheance = 60, JourLe = 10, Devis = 47741, Version = 3,
        Unite = "LM", LibelleUnite = "Le mille", DiviseurUnite = 1000, MonnaieSociete = "E", MonnaieCommande = "E",
        PrixSociete = 12.50m, PrixDevise = 99m, Quantite = 25_500, TypeFacturation = "1", NombreLivraisons = 3, NombreFractions = 1,
        DateDossier = new DateOnly(2026, 3, 4), Representant = 5, NomRepresentant = "DURAND", CodeCivilite = "M", LibelleCivilite = "Monsieur",
    };

    private static ElementTexte Element(int ligne, int pages, int identiques, int grammage = 90, string designation = "") => new()
    {
        Ligne = ligne, Designation = designation == "" ? $"Élément {ligne}" : designation, Sens = "LA", Sorte = "OFFSET", SousSorte = "001",
        BlancCouleur = "B", Grammage = grammage, Pages = pages, Identiques = identiques, CouleursRecto = 4, CouleursVerso = 1,
        TexteCouleur1 = "Quadri recto", TexteCouleur2 = "Noir verso",
    };

    // Deux lignes normales encadrant deux lignes E (désignation, papier et pages de l'élément)
    private static readonly LigneCanevas[] Canevas =
    [
        Ligne(1, "Dossier $EDOS"),
        Ligne(2, "  £DDS  : £DGR  g", "E", gras: true),       // code de 3 lettres : le caractère suivant est absorbé
        Ligne(3, "  £DPAG pages", "E"),
        Ligne(4, "Fin"),
    ];

    private static readonly ElementTexte[] Elements =
        [Element(1, 4, 2, designation: "Couverture"), Element(2, 8, 1, designation: "Intérieur"), Element(3, 16, 1, grammage: 135, designation: "Encart")];

    [Fact]
    public void Brochure_elements_de_meme_papier_regroupes_et_pages_cumulees()
    {
        var texte = PropositionTexteLibre.Decoder(Canevas, "B", Dossier, Elements, Aujourdhui);

        // Éléments 1 et 2 : même papier (90 g) → un groupe, 4 × 2 + 8 × 1 = 16 pages, zones du premier élément ; élément 3 à part
        Assert.Equal(["Dossier 85175/4", "  Couverture : 90 g", "  16 pages", "  Encart : 135 g", "  16 pages", "Fin"],
            texte.Select(l => l.Texte));
        Assert.Equal([false, true, false, true, false, false], texte.Select(l => l.Gras));
    }

    [Fact]
    public void Liasse_une_repetition_par_element_avec_ses_pages()
    {
        var texte = PropositionTexteLibre.Decoder(Canevas, "L", Dossier, Elements, Aujourdhui);

        Assert.Equal(["Dossier 85175/4", "  Couverture : 90 g", "  4 pages", "  Intérieur : 90 g", "  8 pages", "  Encart : 135 g", "  16 pages", "Fin"],
            texte.Select(l => l.Texte));
    }

    [Fact]
    public void Lignes_E_en_fin_de_canevas_ou_sans_type_de_canevas()
    {
        LigneCanevas[] canevas = [Ligne(1, "Éléments :"), Ligne(2, "- £DDS", "E")];
        Assert.Equal(["Éléments :", "- Couverture", "- Intérieur", "- Encart"],
            PropositionTexteLibre.Decoder(canevas, "L", Dossier, Elements, Aujourdhui).Select(l => l.Texte));
        // Canevas ni brochure ni liasse : lignes E ignorées
        Assert.Equal(["Éléments :"], PropositionTexteLibre.Decoder(canevas, "", Dossier, Elements, Aujourdhui).Select(l => l.Texte));
        // 10 lignes E au plus mises de côté
        var onze = Enumerable.Range(1, 11).Select(i => Ligne(i, $"E{i} £DDS", "E")).ToArray();
        Assert.Equal(10, PropositionTexteLibre.Decoder(onze, "L", Dossier, [Elements[0]], Aujourdhui).Count);
    }

    // $DIM : second libellé du code couleur (OFR020F) sur une ligne ajoutée, à la colonne de la variable (INSIM2)
    [Fact]
    public void Second_libelle_du_code_couleur_sur_une_ligne_ajoutee()
    {
        var texte = PropositionTexteLibre.Decoder([Ligne(1, "Couleurs : £DIM", "E", gras: true)], "L", Dossier, [Elements[0]], Aujourdhui);

        Assert.Equal([new LigneTexte("Couleurs : Quadri recto", true), new LigneTexte(new string(' ', 11) + "Noir verso", true)], texte);
    }

    // « $ » : zone sur sa longueur fixe ; « £ » : blancs de fin (ALPHA) ou de tête (BETA) retirés ; § réaligne
    [Fact]
    public void Variables_principales_du_dossier()
    {
        var v = PropositionTexteLibre.Variables(Dossier, Aujourdhui);
        string D(string ligne) => PropositionTexteLibre.DecoderLigne(ligne, false, v, null).Single().Texte;

        Assert.Equal(114, v.Count + PropositionTexteLibre.VariablesElement(ElementTexte.Vide, 0).Count);
        Assert.Equal("Client IMPRIMERIE DU NORD, LILLE", D("Client $CRS , £CVIL"));
        Assert.Equal($"Rep. {"DURAND",-25}      !", D("Rep. $ELRP      !"));          // 25 caractères
        Assert.Equal("Rep. DURAND !", D("Rep. £ELRP !"));
        Assert.Equal($"Rep. DURAND{new string(' ', 9)}!", D("Rep. £ELRP          §!"));    // § : reprise à sa colonne
        Assert.Equal("Le 05/11/26, 05 Novembre 2026", D("Le $GDT1, £GDT2"));
        Assert.Equal("Dossier du 04/03/26, devis 47741/3", D("Dossier du $EDD , devis £EDEV"));
        Assert.Equal("Traite à 60 jours le 10", D("£LREG"));
        Assert.Equal("   3 Factures", D("$ENF"));
        Assert.Equal("Quantité 25500, prix 318,75 EUR", D("Quantité £EQTE, prix £EPXQ £ELMO"));     // 12,50 × 25 500 / 1 000
        Assert.Equal("Client 0000020, représentant 005", D("Client $ECL , représentant $ECRP"));
        Assert.Equal("Monsieur", D("£CCIV"));
        Assert.Equal("Facturé à IMPRIMERIE DU NORD", D("Facturé à £CRSF"));    // sans client facturé : le client
        Assert.Equal("[]", D("[$XXXX]"));                                        // code inconnu supprimé
    }

    [Fact]
    public void Prix_et_unite_le_tout()
    {
        var forfait = Dossier with { DiviseurUnite = PropositionTexteLibre.TnumLeTout, LibelleUnite = "Forfait" };
        var v = PropositionTexteLibre.Variables(forfait, Aujourdhui);
        Assert.Equal("Le tout", PropositionTexteLibre.Valeur(v["ELUS"], true));
        Assert.Equal("12,50", PropositionTexteLibre.Valeur(v["EPXQ"], true));     // prix tel quel
        // Commande dans une autre monnaie que la société : prix devise
        Assert.Equal(99m, PropositionTexteLibre.PrixPourLaQuantite(forfait with { MonnaieCommande = "" }));
        // Arrondi au centime inférieur (EVAL sans arrondi)
        Assert.Equal(0.33m, PropositionTexteLibre.PrixPourLaQuantite(Dossier with { PrixSociete = 1m, Quantite = 1, DiviseurUnite = 3 }));
    }

    [Fact]
    public void Valeurs_alpha_et_beta()
    {
        Assert.Equal("  12", PropositionTexteLibre.Valeur(new VariableTexte("  12", 4, Ajustement.Beta), false));
        Assert.Equal("12", PropositionTexteLibre.Valeur(new VariableTexte("  12", 4, Ajustement.Beta), true));
        Assert.Equal(" ", PropositionTexteLibre.Valeur(new VariableTexte("    ", 4, Ajustement.Beta), true));
        Assert.Equal(" ", PropositionTexteLibre.Valeur(new VariableTexte("", 25, Ajustement.Alpha), true));
        Assert.Equal("Non Détach", PropositionTexteLibre.Valeur(new VariableTexte("Non Détachable", 10), false));
        Assert.Equal("  21,00", PropositionTexteLibre.Edition4(21m, 6, 2));
        Assert.Equal("       ", PropositionTexteLibre.Edition4(0m, 6, 2));
        Assert.Equal(" 11\"5", PropositionTexteLibre.HauteurPouces(11.05m));
    }

    // SPCOLO : libellés libres, sinon « libellé + observation ; » des couleurs renseignées
    [Fact]
    public void Coloris_recto_verso()
    {
        var e = ElementTexte.Vide with
        {
            ColorisRecto = [new("N", "Noir", ""), new("", "", ""), new("P", "Pantone", "485 C")],
            ColorisVerso = [new("X", "", "Vernis")],
        };
        Assert.Equal(("Noir;Pantone 485 C;", "", " Vernis;"), PropositionTexteLibre.Coloris(e));
        Assert.Equal(("Quadri", "Or", "Noir seul"), PropositionTexteLibre.Coloris(e with { LibreRecto1 = "Quadri", LibreRecto2 = "Or", LibreVerso1 = "Noir", LibreVerso2 = "seul" }));
    }

    // CANEVA : type + catégorie + sous-catégorie, puis sous-catégorie, catégorie, type à blanc (pas de « catégorie seule »)
    [Fact]
    public void Recherche_elargie_du_canevas()
    {
        EnteteCanevas[] entetes = [new("", "02", "", "L"), new("", "", "", "B"), new("2", "02", "", "L")];
        Assert.Equal(new EnteteCanevas("2", "02", "", "L"), PropositionTexteLibre.Canevas(entetes, "2", "02", "D"));
        Assert.Equal(new EnteteCanevas("", "", "", "B"), PropositionTexteLibre.Canevas(entetes, "5", "02", "D"));
        Assert.Null(PropositionTexteLibre.Canevas([new("6", "", "", "")], "5", "02", ""));
    }

    // R3 : texte du devis s'il a une ligne non blanche (gras gardé), sinon le canevas ; un texte de devis tout blanc est ignoré
    [Fact]
    public void Texte_du_devis_sinon_canevas()
    {
        LigneCanevas[] lignes = [Ligne(1, "Canevas $EDOS"), Ligne(2, "")];
        EnteteCanevas[] entetes = [new("2", "02", "", "")];

        var devis = PropositionTexteLibre.Proposer(new DonneesProposition([new("", false), new("VERNIS", true), new("", false)], Dossier, [], entetes, lignes), Aujourdhui);
        Assert.Equal(OrigineProposition.Devis, devis.Origine);
        Assert.Equal([new LigneTexte("", false), new LigneTexte("VERNIS", true)], devis.Lignes);

        var canevas = PropositionTexteLibre.Proposer(new DonneesProposition([new("  ", false)], Dossier, [], entetes, lignes), Aujourdhui);
        Assert.Equal(OrigineProposition.Canevas, canevas.Origine);
        Assert.Equal([new LigneTexte("Canevas 85175/4", false)], canevas.Lignes);

        Assert.Equal(OrigineProposition.Aucune, PropositionTexteLibre.Proposer(new DonneesProposition([], Dossier, [], [], lignes), Aujourdhui).Origine);
    }

    // ------------------------------------------------------------------
    // Base de test : dossiers sans texte libre, l'un avec un texte de devis, l'autre proposé depuis un canevas du chapitre 9
    // ------------------------------------------------------------------
    // Sans texte de devis : seulement les dossiers dont le type de produit a un canevas du chapitre 9 non blanc
    private static async Task<List<(int Societe, int Numero, string Cle)>> DossiersAsync(bool avecTexteDevis)
    {
        var condition = avecTexteDevis ? "" : "NOT";
        var canevas = avecTexteDevis ? "" : $"""
            AND EXISTS (SELECT 1 FROM {BaseDb2.Bibliotheque(BaseDeTest.Configuration)}.ARC015F l WHERE l.RSOC = a.RSOC AND l.RCHAP = '9'
                AND l.ARLANG = ' ' AND l.ARTXT <> ' ' AND l.RTYPD = t.TTYPDT AND l.RCAT IN (a.CCAT, ' '))
            """;
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        var dossiers = new List<(int, int, string)>();
        await using var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT a.RSOC, a.RDOSS, a.CCDCLE FROM {b}.AB001 a JOIN {b}.AA0009 t ON t.RSOC = a.RSOC AND t.RCAT = a.CCAT
            WHERE a.RSOC IN (8, 9) AND a.CCTYPC IN ('1', '2') AND a.CCDATA >= 2018
              AND NOT EXISTS (SELECT 1 FROM {b}.AB0014 x WHERE x.RSOC = a.RSOC AND x.RDOSS = a.RDOSS AND x.F14CLE = a.CCDCLE)
              AND {condition} EXISTS (SELECT 1 FROM {b}.D50004 d WHERE d.RSOC = a.RSOC AND d.RCOUT = 'C' AND d.RDEV = a.CCDEV
                  AND d.RVERS = a.CCVERS AND d.RHYPO = a.CCHYP AND d.F14TXT <> ' ')
              {canevas}
            ORDER BY a.RDOSS DESC FETCH FIRST 30 ROWS ONLY
            """, default);
        while (await rd.ReadAsync()) dossiers.Add((Convert.ToInt32(rd.GetValue(0)), Convert.ToInt32(rd.GetValue(1)), Convert.ToString(rd.GetValue(2))!.Trim()));
        return dossiers;
    }

    [FactDb2]
    public async Task Proposition_depuis_le_texte_du_devis()
    {
        var (societe, numero, cle) = (await DossiersAsync(avecTexteDevis: true)).First();
        var lues = await new PropositionTexteLibreDb2(BaseDeTest.Configuration).LireAsync(societe, numero, cle, null, default);

        Assert.NotNull(lues);
        var proposition = PropositionTexteLibre.Proposer(lues, Aujourdhui);
        Assert.Equal(OrigineProposition.Devis, proposition.Origine);
        Assert.Contains(proposition.Lignes, l => l.Texte.Trim() != "");
        Assert.All(proposition.Lignes, l => Assert.True(l.Texte.Length <= 74));
    }

    [FactDb2(Skip = "DONNÉES DB2 (03/12) : jeu d'essai de la base de test changé, test à revoir. Échec : Assert.NotEmpty() Failure: Collection was empty")]
    public async Task Proposition_depuis_le_canevas_du_chapitre_9()
    {
        var proposees = new List<(int, int, string, PropositionTexte, DonneesProposition)>();
        foreach (var (societe, numero, cle) in await DossiersAsync(avecTexteDevis: false))
        {
            if (proposees.Count > 0) break;
            var lues = await new PropositionTexteLibreDb2(BaseDeTest.Configuration).LireAsync(societe, numero, cle, null, default);
            Assert.NotNull(lues);
            var proposition = PropositionTexteLibre.Proposer(lues, Aujourdhui);
            Assert.NotEqual(OrigineProposition.Devis, proposition.Origine);
            if (proposition.Origine == OrigineProposition.Canevas) proposees.Add((societe, numero, cle, proposition, lues));
        }

        // Au moins un dossier récent de type de produit paramétré : lignes non blanches du canevas trouvées par la recherche élargie
        Assert.NotEmpty(proposees);
        var (_, _, _, p, d) = proposees[0];
        Assert.NotEqual("", d.Dossier.TypeProduit);
        Assert.NotEmpty(d.Entetes);
        var entete = PropositionTexteLibre.Canevas(d.Entetes, d.Dossier.TypeProduit, d.Dossier.Categorie, d.Dossier.SousCategorie)!;
        var attendues = d.LignesCanevas.Where(l => (l.TypeProduit, l.Categorie, l.SousCategorie) == (entete.TypeProduit, entete.Categorie, entete.SousCategorie)
                                                   && l.TypeLigne == "" && l.Texte.Trim() != "" && !l.Texte.Contains('$') && !l.Texte.Contains('£'))
            .Select(l => l.Texte.TrimEnd()).ToList();
        Assert.All(attendues, t => Assert.Contains(p.Lignes, l => l.Texte == t));
    }
}
