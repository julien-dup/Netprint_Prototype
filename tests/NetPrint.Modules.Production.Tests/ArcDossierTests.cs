using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Noyau.Canevas;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P8a : ARC d'un dossier de fabrication simple (ARC100)
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class ArcDossierTests
{
    private static readonly DateOnly Aujourdhui = new(2026, 11, 15);

    private static readonly DossierTexte Dossier = new()
    {
        Numero = 85175, Cle = "4", TypeDossier = "1", TypeProduit = "5", Categorie = "$1", SousCategorie = "", CompteGeneral = 411100,
        CompteClient = 20, Client = new AdresseTexte("SA", "IMPRIMERIE DU NORD", "12 rue des Presses", "", "59000", "LILLE"),
        LibelleModeReglement = "Traite", JoursEcheance = 60, Designation1 = "Étiquettes vin", Unite = "LM", LibelleUnite = "Le mille",
        DiviseurUnite = 1000, MonnaieSociete = "E", MonnaieCommande = "E", PrixSociete = 12.50m, PrixDevise = 12.50m, PrixMilleSociete = 4m,
        PrixMilleDevise = 4m, Quantite = 25_500, Emballage = 500, ReferenceFournisseurClient = "FRN-77", LargeurAPlat = 210m, HauteurAPlat = 297m,
        TroisiemeCote = 15m, EmailClient = "achats@client.fr", Langue = "1",
    };

    private static LigneCanevas L(string chapitre, int numero, string texte, string type = "", bool gras = false, string langue = "",
        string typeProduit = "5", string categorie = "$1") => new(typeProduit, categorie, "", chapitre, langue, numero, texte, gras, type);

    private static EnteteCanevas E(string chapitre, string type = "", string langue = "", string typeProduit = "5", string categorie = "$1") =>
        new(typeProduit, categorie, "", type, chapitre, langue);

    private static ElementTexte Element(int ligne, string designation, int grammage) => ElementTexte.Vide with
    {
        Ligne = ligne, Designation = designation, Sorte = "COUCHE", BlancCouleur = "B", Grammage = grammage, Pages = 1, Identiques = 1,
        LargeurOuvert = 100m, HauteurOuvert = 50m,
    };

    private static DonneesArc Donnees(IReadOnlyList<EnteteCanevas> entetes, IReadOnlyList<LigneCanevas> lignes, DossierTexte? d = null,
        NormeTexte? norme = null, IReadOnlyList<ElementTexte>? elements = null) =>
        new(d ?? Dossier, elements ?? [Element(1, "Recto", 90), Element(2, "Verso", 120)], entetes, lignes, norme ?? new NormeTexte(false, []));

    // R5 : chapitres 1 à 5 dans l'ordre, chacun avec son chapitre d'origine ; lignes E du chapitre 3 répétées par élément (liasse) ;
    // dans les autres chapitres, une ligne E est une ligne normale
    [Fact]
    public void Chapitres_generes_dans_l_ordre_avec_leur_chapitre()
    {
        var d = Donnees(
            [E("1"), E("2"), E("3", "L"), E("4"), E("5")],
            [
                L("5", 1, "Pied"), L("1", 1, "Client £CRS"), L("2", 1, "Objet", gras: true), L("3", 1, "Corps"), L("3", 2, "- £DDS  : £DGR  g", "E"),
                L("4", 1, "Prix £EPXQ £ELMO", "E"),
            ]);

        var texte = ArcDossierTexte.Generer(d, Aujourdhui);

        Assert.Equal(["Client IMPRIMERIE DU NORD", "Objet", "Corps", "- Recto : 90 g", "- Verso : 120 g", "Prix 318,75 EUR", "Pied"],
            texte.Select(l => l.Texte));
        Assert.Equal(["1", "2", "3", "3", "3", "4", "5"], texte.Select(l => l.Chapitre));
        Assert.True(texte[1].Gras);
        // F10 / F14 : un seul chapitre
        Assert.Equal(["Prix 318,75 EUR"], ArcDossierTexte.Generer(d, Aujourdhui, "4").Select(l => l.Texte));
    }

    // R4 : langue du client d'abord, puis français ; (type, catégorie) → … → (—, catégorie, —) → (—, —, —)
    [Fact]
    public void Canevas_dans_la_langue_du_client_puis_en_francais_et_recherche_elargie()
    {
        var d = Donnees(
            [E("2", langue: "1", typeProduit: "", categorie: ""), E("2", typeProduit: "5"), E("5", typeProduit: "", categorie: "$1"), E("5", typeProduit: "", categorie: "")],
            [
                L("2", 1, "Dear customer", langue: "1", typeProduit: "", categorie: ""), L("2", 1, "Madame, Monsieur", typeProduit: "5"),
                L("5", 1, "Pied catégorie", typeProduit: "", categorie: "$1"), L("5", 1, "Pied général", typeProduit: "", categorie: ""),
            ]);

        // Anglais (langue 1) trouvé même au niveau le plus large, avant le français du type de produit
        Assert.Equal(["Dear customer", "Pied catégorie"], ArcDossierTexte.Generer(d, Aujourdhui).Select(l => l.Texte));
        // Client français
        var fr = d with { Dossier = Dossier with { Langue = "" } };
        Assert.Equal(["Madame, Monsieur", "Pied catégorie"], ArcDossierTexte.Generer(fr, Aujourdhui).Select(l => l.Texte));
    }

    // R9 : sans norme, la ligne $ENOR disparaît ; avec norme, NOARC1 à sa place et les mentions suivantes à la même colonne
    [Fact]
    public void Norme_du_dossier()
    {
        LigneCanevas[] lignes = [L("2", 1, "Norme : £ENOR"), L("2", 2, "Fin")];
        var sans = Donnees([E("2")], lignes);
        Assert.Equal(["Fin"], ArcDossierTexte.Generer(sans, Aujourdhui).Select(l => l.Texte));

        var avec = Donnees([E("2")], lignes, norme: new NormeTexte(true, ["NF EN 71", "Certificat 12", "", "Annexe B"]));
        Assert.Equal(["Norme : NF EN 71", "        Certificat 12", "", "        Annexe B", "Fin"], ArcDossierTexte.Generer(avec, Aujourdhui).Select(l => l.Texte));

        // Norme renseignée mais absente de NOR010F : ligne gardée, mention blanche
        var absente = Donnees([E("2")], lignes, norme: new NormeTexte(true, []));
        Assert.Equal(["Norme :", "Fin"], ArcDossierTexte.Generer(absente, Aujourdhui).Select(l => l.Texte));
    }

    // R12 : vente en cartons (CCOPT5) : UC, quantité / emballage, prix du carton ; variables propres à ARC100
    [Fact]
    public void Variables_arc_et_vente_en_cartons()
    {
        string D(DossierTexte d, string ligne) =>
            PropositionTexteLibre.DecoderLigne(ligne, false, ArcDossierTexte.Variables(d, [], null, Aujourdhui), null).Single().Texte;

        Assert.Equal("25500 ex LM Le mille 12,50", D(Dossier, "£EQTE £ETQC £ECUV £ELUV £EPXU"));
        Assert.Equal("Réf. FRN-77, à plat 210,00 x 297,00, 3e cote 15,00", D(Dossier, "Réf. £CRFF, à plat £ELA  x £EHA , 3e cote £3CF"));
        var cartons = Dossier with { Cartons = true };
        // 25 500 / 500 = 51 cartons ; 12,50 × 500 / 1 000 = 6,25 le carton
        Assert.Equal("51 uc UC Cartons 6,25 cartons", D(cartons, "£EQTE £ETQC £ECUV £ELUV £EPXU £ETQL"));
        // Prix pour la quantité inchangé (CALCUL ignore les cartons)
        Assert.Equal("318,75", D(cartons, "£EPXQ"));
        Assert.Equal(6250m, ArcDossierTexte.PrixCarton(cartons with { DiviseurUnite = PropositionTexteLibre.TnumLeTout }));
    }

    // Format ouvert hors lignes d'élément : celui du dossier, sinon du 1er élément
    [Fact]
    public void Format_ouvert_du_dossier_ou_du_premier_element()
    {
        Assert.Equal((210m, 297m), ArcDossierTexte.FormatOuvert(Dossier, []));
        var sans = Dossier with { LargeurAPlat = 0, HauteurAPlat = 0 };
        Assert.Equal((100m, 50m), ArcDossierTexte.FormatOuvert(sans, [Element(1, "Recto", 90)]));
        Assert.Equal((320m, 450m), ArcDossierTexte.FormatOuvert(sans, [Element(1, "Recto", 90) with { LargeurAPlat = 320, HauteurAPlat = 450 }]));
        var d = Donnees([E("3", "L")], [L("3", 1, "Ouvert £DLO  x £DHO"), L("3", 2, "£DDS  £DLO", "E")], sans);
        Assert.Equal(["Ouvert 100,00 x 50,00", "Recto 100,00", "Verso 100,00"], ArcDossierTexte.Generer(d, Aujourdhui).Select(l => l.Texte));
    }

    // R13 : contrôles de la confirmation des prix
    [Fact]
    public void Controles_de_la_confirmation_des_prix()
    {
        Assert.Contains("quantité", Assert.Throws<RegleMetierException>(() => ArcDossierTexte.ControlerPrix(new PrixArc(0, "LM", 1, 0))).Message);
        Assert.Contains("prix unitaire", Assert.Throws<RegleMetierException>(() => ArcDossierTexte.ControlerPrix(new PrixArc(10, "LM", 0, 0))).Message);
        Assert.Contains("unité", Assert.Throws<RegleMetierException>(() => ArcDossierTexte.ControlerPrix(new PrixArc(10, " ", 1, 0))).Message);
        Assert.Contains("négatifs", Assert.Throws<RegleMetierException>(() => ArcDossierTexte.ControlerPrix(new PrixArc(10, "LM", 1, -1))).Message);
        Assert.Equal(new PrixArc(10, "LM", 12.35m, 4m), ArcDossierTexte.ControlerPrix(new PrixArc(10, "lm ", 12.345m, 4m)));
        // Prix affichés et empreinte : monnaie de la commande
        Assert.Equal(new PrixArc(25_500, "LM", 12.50m, 4m), ArcDossierTexte.Prix(Dossier));
        Assert.Equal(new PrixArc(25_500, "LM", 99m, 4m), ArcDossierTexte.Prix(Dossier with { MonnaieCommande = "D", PrixDevise = 99m }));
        Assert.NotEqual(ArcDossierTexte.EmpreintePrix(Dossier), ArcDossierTexte.EmpreintePrix(Dossier with { PrixMilleSociete = 5m }));
    }

    // F14 : tout le chapitre 4 remplacé à sa place (le RPG écrasait le début du chapitre 5) ; absent : inséré avant le chapitre 5
    [Fact]
    public void Chapitre_remplace_a_sa_place()
    {
        List<LigneArc> texte = [new("Adresse", false, "1"), new("Prix 1", false, "4"), new("Pied", false, "5")];
        var r = ArcDossierTexte.RemplacerChapitre(texte, "4", [new("Prix A", true, "4"), new("Prix B", false, "4")]);
        Assert.Equal(["Adresse", "Prix A", "Prix B", "Pied"], r.Select(l => l.Texte));

        List<LigneArc> sansPrix = [new("Adresse", false, "1"), new("Corps", false, "3"), new("Pied", false, "5")];
        Assert.Equal(["Adresse", "Corps", "Prix", "Pied"], ArcDossierTexte.RemplacerChapitre(sansPrix, "4", [new("Prix", false, "4")]).Select(l => l.Texte));
        // F10 : nouvelles lignes du chapitre 1 en tête, le reste à la suite
        Assert.Equal(["Nouvelle adresse", "Corps", "Pied"],
            ArcDossierTexte.RemplacerChapitre(sansPrix, "1", [new("Nouvelle adresse", false, "1")]).Select(l => l.Texte));
    }

    // Enregistrement : lignes longues redécoupées avec leur chapitre, fin vide retirée ; empreinte (ARC100F présent, lignes)
    [Fact]
    public void Normalisation_et_empreinte()
    {
        var n = ArcDossierTexte.Normaliser([new("Haut", true, "2"), new(new string('x', 80), false, "3"), new("  ", false, "5")]);
        Assert.Equal([new LigneArc("Haut", true, "2"), new LigneArc(new string('x', 74), false, "3"), new LigneArc("xxxxxx", false, "3")], n);
        Assert.NotEqual(ArcDossierTexte.Empreinte(false, []), ArcDossierTexte.Empreinte(true, []));
        Assert.NotEqual(ArcDossierTexte.Empreinte(true, [new("A", false, "2")]), ArcDossierTexte.Empreinte(true, [new("A", false, "3")]));
        Assert.NotEqual(ArcDossierTexte.Empreinte(true, [new("A", false, "2")]), ArcDossierTexte.Empreinte(true, [new("A", true, "2")]));
    }

    // R18 : destinataire par défaut, objet, expéditeur ; contrôles de l'envoi
    [Fact]
    public void Envoi_par_defaut_et_controles()
    {
        ContactEnvoi[] contacts = [new("M. ARC", "arc@client.fr", true), new("Mme B", "b@client.fr", false)];
        var d = Dossier with { EmailRepresentant = "rep@imprimerie.fr", EmailInterlocuteur = "" };
        var e = ArcDossierTexte.EnvoiParDefaut(d, contacts, "contact@imprimerie.fr", "IMPRIMERIE TEST", true);
        Assert.Equal(new EnvoiArc("arc@client.fr", "", "rep@imprimerie.fr", "IMPRIMERIE TEST : Accusé de Réception de Commande 851754 Étiquettes vin", true), e);
        // Sans contact ARC par défaut : e-mail de l'interlocuteur, sinon du client ; sans représentant : société
        Assert.Equal("inter@client.fr", ArcDossierTexte.Destinataire([contacts[1]], "achats@client.fr", "inter@client.fr"));
        Assert.Equal("achats@client.fr", ArcDossierTexte.Destinataire([], "achats@client.fr", ""));
        Assert.Equal("contact@imprimerie.fr", ArcDossierTexte.EnvoiParDefaut(Dossier, [], "contact@imprimerie.fr", "X", false).Expediteur);

        Assert.Contains("destinataire", Assert.Throws<RegleMetierException>(() => ArcDossierTexte.ControlerEnvoi(e with { Destinataire = "" }, true)).Message);
        Assert.Contains("objet", Assert.Throws<RegleMetierException>(() => ArcDossierTexte.ControlerEnvoi(e with { Objet = " " }, true)).Message);
        Assert.Contains("n'est pas une adresse", Assert.Throws<RegleMetierException>(() => ArcDossierTexte.ControlerEnvoi(e with { Copie = "a@b.fr; x" }, false)).Message);
        Assert.Equal(e with { Objet = "" }, ArcDossierTexte.ControlerEnvoi(e with { Objet = "" }, obligatoire: false));   // enregistrement
        Assert.Equal(["a@b.fr", "c@d.fr"], ArcDossierTexte.Adresses(" a@b.fr ; c@d.fr, A@B.fr"));
    }

    // Texte du message : canevas du chapitre A décodé, sinon texte d'accompagnement
    [Fact]
    public void Texte_du_message()
    {
        var avec = Donnees([E("A", typeProduit: "", categorie: "")], [L("A", 1, "Bonjour,", typeProduit: "", categorie: ""), L("A", 2, "Votre dossier £EDOS", typeProduit: "", categorie: "")]);
        Assert.Equal("Bonjour,\nVotre dossier 85175/4", ArcDossierTexte.TexteMessage(avec, Aujourdhui));
        Assert.Equal(ArcDossierTexte.TexteParDefaut, ArcDossierTexte.TexteMessage(Donnees([], []), Aujourdhui));
    }

    // PDF du texte enregistré (QuestPDF) : chasse fixe, gras, en-tête sans société ni logo
    [Fact]
    public void Pdf_du_texte_enregistre()
    {
        var texte = new TexteArcEnregistre(85175, "4", "Étiquettes vin", "", "", 411100, 20, "IMPRIMERIE DU NORD", "CDE-12", new DateOnly(2026, 11, 2),
            true, true, [.. Enumerable.Range(1, 120).Select(i => new LigneArc($"Ligne {i}".PadRight(74, '.'), i % 10 == 0, "3"))]);
        var pdf = NetPrint.Socle.Documents.DocumentsPdf.Generer("arc.pdf", new NetPrint.Modules.Production.Impressions.DocumentArcDossier(texte, null, true));
        Assert.True(pdf.Contenu.Length > 1_000);
        Assert.Equal("85175/4", texte.Dossier);
    }

    // ------------------------------------------------------------------
    // Base de test NP11F
    // ------------------------------------------------------------------
    private static async Task<(int Numero, string Cle)?> FabricationSimpleAsync(OdbcConnection cnx, string b, bool nonSoldee)
    {
        await using var cmd = Db2Production.Commande(cnx, null, $"""
            SELECT a.RDOSS, a.CCDCLE FROM {b}.AB001 a WHERE a.RSOC = 8 AND a.CCTYPC = '1' {(nonSoldee ? "AND a.CCTAGS = ' '" : "")}
            ORDER BY a.CCDATA DESC, a.RDOSS DESC FETCH FIRST 1 ROW ONLY
            """, []);
        await using var rd = await cmd.ExecuteReaderAsync();
        return await rd.ReadAsync() ? (Convert.ToInt32(rd.GetValue(0)), Convert.ToString(rd.GetValue(1))!.Trim()) : null;
    }

    // Génération réelle : société 8 (canevas des chapitres 2, 3 et 5)
    [FactDb2]
    public async Task Generation_depuis_les_canevas_de_la_base()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        var dossier = await FabricationSimpleAsync(cnx, b, nonSoldee: false);
        Assert.NotNull(dossier);
        var lu = await new ArcDossierDb2(BaseDeTest.Configuration).LireAsync(8, dossier.Value.Numero, dossier.Value.Cle, null, default);
        Assert.NotNull(lu);
        Assert.Equal("1", lu.Generation.Dossier.TypeDossier);
        Assert.NotEmpty(lu.Generation.Entetes);
        var texte = ArcDossierTexte.Generer(lu.Generation, Aujourdhui);
        Assert.NotEmpty(texte);
        Assert.All(texte, l => Assert.Contains(l.Chapitre, ArcDossierTexte.Chapitres));
        Assert.All(texte, l => Assert.True(l.Texte.Length <= 74));
        Assert.NotEqual("", lu.RaisonSociale);
    }

    // Enregistrement (création d'ARC100F, ARC105F) puis confirmation des prix, dans une transaction annulée
    [FactDb2Ecriture]
    public async Task Arc_enregistre_et_prix_confirmes_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        var trouve = await FabricationSimpleAsync(cnx, b, nonSoldee: true);
        Assert.NotNull(trouve);
        var (numero, cle) = trouve.Value;
        var lu = await new ArcDossierDb2(BaseDeTest.Configuration).LireAsync(8, numero, cle, null, default);
        Assert.NotNull(lu);
        var empreinte = ArcDossierTexte.Empreinte(lu.Stocke.Existe, lu.Stocke.Lignes);
        var empreintePrix = ArcDossierTexte.EmpreintePrix(lu.Generation.Dossier);
        List<LigneArc> lignes = [new("ESSAI P8A", true, "1"), new("", false, "2"), new("Corps de l'ARC", false, "3")];
        var envoi = new EnvoiArc("essai@exemple.fr", "", "expediteur@exemple.fr", "Objet P8A", false);

        async Task<int> Compter(OdbcTransaction? tx, string sql, params object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }
        const string dossierArc = "RSOC = 8 AND RDOSS = ? AND RDCLE = ?";
        var avant = await Compter(null, $"SELECT COUNT(*) FROM {b}.ARC105F WHERE {dossierArc}", numero, cle);
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await ArcDossierDb2.EnregistrerDansAsync(cnx, tx, b, 8, numero, cle, lignes, envoi, empreinte, default);
            Assert.Equal(3, await Compter(tx, $"SELECT COUNT(*) FROM {b}.ARC105F WHERE {dossierArc}", numero, cle));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.ARC105F WHERE {dossierArc} AND TANLIG = 1 AND TATXT = 'ESSAI P8A' AND TADB = 'O' AND TACHAP = '1'", numero, cle));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.ARC105F WHERE {dossierArc} AND TANLIG = 3 AND TACHAP = '3'", numero, cle));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.ARC100F WHERE {dossierArc} AND TANMAI = 'essai@exemple.fr' AND TASUBJ = 'Objet P8A' AND TAFMTM = '2' AND TAEFAX = ' '", numero, cle));

            // Le texte a changé depuis la lecture : refus
            var ex = await Assert.ThrowsAsync<RegleMetierException>(() => ArcDossierDb2.EnregistrerDansAsync(cnx, tx, b, 8, numero, cle, lignes, envoi,
                empreinte, default));
            Assert.Contains("modifié par un autre utilisateur", ex.Message);

            // F14 : quantité, unité, prix (contre-valeurs égales) ; unité inconnue refusée ; empreinte des prix
            var inconnue = await Assert.ThrowsAsync<RegleMetierException>(() => ArcDossierDb2.ConfirmerPrixDansAsync(cnx, tx, b, 8, numero, cle,
                new PrixArc(1234, "Z9", 1.5m, 0.5m), empreintePrix, default));
            Assert.Contains("n'existe pas", inconnue.Message);
            await ArcDossierDb2.ConfirmerPrixDansAsync(cnx, tx, b, 8, numero, cle, new PrixArc(1234, "LM", 56.78m, 9.1m), empreintePrix, default);
            Assert.Equal(1, await Compter(tx, $"""
                SELECT COUNT(*) FROM {b}.AB001 WHERE RSOC = 8 AND RDOSS = ? AND CCDCLE = ? AND CCQTEC = 1234 AND CCUNIT = 'LM'
                  AND CCPXVE = 56.78 AND CCPAVE = 56.78 AND CCPXQS = 9.1 AND CCPAQS = 9.1
                """, numero, cle));
            var change = await Assert.ThrowsAsync<RegleMetierException>(() => ArcDossierDb2.ConfirmerPrixDansAsync(cnx, tx, b, 8, numero, cle,
                new PrixArc(1, "LM", 1m, 0m), empreintePrix, default));
            Assert.Contains("modifiés depuis l'ouverture", change.Message);
        }
        finally
        {
            await tx.RollbackAsync();
        }
        Assert.Equal(avant, await Compter(null, $"SELECT COUNT(*) FROM {b}.ARC105F WHERE {dossierArc}", numero, cle));
        Assert.Equal(0, await Compter(null, $"SELECT COUNT(*) FROM {b}.ARC105F WHERE {dossierArc} AND TATXT = 'ESSAI P8A'", numero, cle));
        Assert.Equal(lu.Stocke.Existe ? 1 : 0, await Compter(null, $"SELECT COUNT(*) FROM {b}.ARC100F WHERE {dossierArc}", numero, cle));
    }
}
