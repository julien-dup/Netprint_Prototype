using NetPrint.Modules.Ventes.Moteur;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Lot S5b : prix du papier du jour (SPRPAP avec TFP à '0') et création depuis une fiche modèle (SPCREmod).
// Valeurs attendues calculées à la main (voir docs/compte-rendu-S5b.md).
public class CreationDevisS5bTests
{
    private static EtatPapier Papier(int code = 1234, string sorte = "OFF") =>
        new(sorte, "B", "B", "F", 90, "", code, 650, 920, 0, "", 5, "T", 20250101, 10.00m, "R", 250, "ancien", "O");

    private static PapierCatalogue Fiche() =>
        new(1234, "OFF", "B", "B", "F", 90, "", 650, 920, 7, "KG", 20261001, 12.50m, "P", 500, "nouveau", "N", 0, "", "O");

    // ---------- Prix du jour (SPRPAP) ----------
    [Fact]
    public void Papier_code_prix_relus_dans_la_fiche()
    {
        var p = PapierMachineDevis.PrixDuJour(Papier(), Fiche(), "");
        Assert.Equal(7, p.Fournisseur);
        Assert.Equal("KG", p.UniteAchat);
        Assert.Equal(20261001, p.DateAchat);
        Assert.Equal(12.50m, p.PrixAchat);
        Assert.Equal("P", p.Conditionnement);
        Assert.Equal(500, p.ConditionnementNumerique);
        Assert.Equal("nouveau", p.Commentaire);
        Assert.Equal("N", p.Stocke);
        // Le papier lui-même ne change pas
        Assert.Equal(1234, p.CodePapier);
        Assert.Equal(650, p.Laize);
        Assert.Equal(920, p.Hauteur);
    }

    [Fact]
    public void Papier_code_sans_fiche_prix_nuls_non_stocke()
    {
        var p = PapierMachineDevis.PrixDuJour(Papier(), null, "");
        Assert.Equal(0, p.Fournisseur);
        Assert.Equal(0m, p.PrixAchat);
        Assert.Equal("", p.UniteAchat);
        Assert.Equal("N", p.Stocke);
    }

    [Fact]
    public void Papier_non_code_sans_papier_ou_client_inchanges()
    {
        var nonCode = Papier(EtatPapier.NonCode);
        Assert.Equal(nonCode, PapierMachineDevis.PrixDuJour(nonCode, Fiche(), ""));
        var sansPapier = Papier(sorte: "*");
        Assert.Equal(sansPapier, PapierMachineDevis.PrixDuJour(sansPapier, Fiche(), ""));
        Assert.Equal(Papier(), PapierMachineDevis.PrixDuJour(Papier(), Fiche(), "C"));
    }

    // ---------- Fiche modèle (SPCREmod) ----------
    private static ElementModele Ligne(int outil = 0, OutilModele? fiche = null, string machine = "", int pages = 0, int hauteurPapier = 0) =>
        new(1, 1234, "Feuillet", "OFF", "B", "", 90, 650, hauteurPapier, 4, 1, 0, "Q", "N", 210m, 297m, 0m, outil, pages, machine, fiche);

    private static int Bord(string machine) => machine == "G12" ? 8 : machine == "F05" ? 5 : 0;

    [Fact]
    public void Outil_poses_et_format_de_tirage()
    {
        // 3 × 4 = 12 poses ; laize 310 + 8 + 8 = 326 ; hauteur 4 × 101,600 = 406,4 → 406 ; machine de l'outil (modèle à blanc)
        var z = CreationModele.Element(Ligne(77, new OutilModele(3, 4, 310, 101.600m, "g12")), Bord);
        Assert.Equal("G12", z.Machine);
        Assert.Equal(12, z.Poses);
        Assert.Equal(326m, z.LargeurTirage);
        Assert.Equal(406m, z.HauteurTirage);
    }

    [Fact]
    public void Outil_zones_tronquees_a_leur_taille_RPG()
    {
        // 40 × 30 = 1200 → 200 (3,0) ; 9995 + 5 = 10000 → 0, + 5 = 5 (4,0, deux ADD) ; 30 × 400,5 = 12015 → 2015 (4,0)
        // Machine du modèle gardée (F05, bord 5)
        var z = CreationModele.Element(Ligne(77, new OutilModele(40, 30, 9995, 400.500m, "G12"), machine: "f05"), Bord);
        Assert.Equal("F05", z.Machine);
        Assert.Equal(200, z.Poses);
        Assert.Equal(5m, z.LargeurTirage);
        Assert.Equal(2015m, z.HauteurTirage);
    }

    [Fact]
    public void Sans_outil_pages_et_feuille_ou_bobine()
    {
        var bobine = CreationModele.Element(Ligne(machine: "G12"), Bord);
        Assert.Null(bobine.Poses);
        Assert.Null(bobine.LargeurTirage);
        Assert.Equal(1, bobine.Pages);          // 0 → 1
        Assert.Equal("B", bobine.FeuilleOuBobine);
        Assert.Equal("G12", bobine.Machine);
        var feuille = CreationModele.Element(Ligne(pages: 8, hauteurPapier: 700), Bord);
        Assert.Equal(8, feuille.Pages);
        Assert.Equal("F", feuille.FeuilleOuBobine);
        // Outil renseigné mais fiche absente : rien de l'outil
        Assert.Null(CreationModele.Element(Ligne(77), Bord).Poses);
    }

    private static ModeleDevis Modele(string codeHauteur = "", int elements = 1) =>
        new(4512, "A", " c1", "b2 ", "Liasse", "2 feuillets", 210m, 297m, 0m, codeHauteur,
            [.. Enumerable.Range(1, elements).Select(_ => Ligne())]);

    private static DemandeCreation Demande(string type = "C", int client = 12, int prospect = 0) =>
        new(type, 411000, client, prospect, "", "", new DateTime(2026, 11, 6), 4512);

    [Fact]
    public void Controles_du_modele()
    {
        Assert.Contains("inexistant", CreationModele.Controler(null, 4512, Demande()));
        Assert.Contains("client", CreationModele.Controler(Modele(), 4512, Demande(type: "T", client: 0)));
        Assert.Contains("client", CreationModele.Controler(Modele(), 4512, Demande(client: 0, prospect: 88)));
        Assert.Contains("aucun élément", CreationModele.Controler(Modele(elements: 0), 4512, Demande()));
        Assert.Null(CreationModele.Controler(Modele(), 4512, Demande()));
    }

    [Fact]
    public void Entete_et_demande_reprises_du_modele()
    {
        var d = CreationModele.Demande(Demande(prospect: 5), Modele());
        Assert.Equal("C1", d.Categorie);
        Assert.Equal("B2", d.SousCategorie);
        Assert.Equal(0, d.Prospect);
        var v = CreationModele.Entete(Modele());
        Assert.Equal("Liasse", v["DEDES1"]);
        Assert.Equal("2 feuillets", v["DEDES2"]);
        Assert.Equal(210m, v["DELRFF"]);
        Assert.Equal(297m, v["DEHAFF"]);
        Assert.Equal(4512, v["DEMODP"]);
        Assert.False(v.ContainsKey("DECODH"));          // code hauteur du type de produit gardé
        Assert.Equal("P", CreationModele.Entete(Modele("p"))["DECODH"]);
        var c = CreationModele.Colonnes(Ligne(77));
        Assert.Equal("Q", c["DDCCR"]);
        Assert.Equal("N", c["DDCCV"]);
        Assert.Equal(77, c["DDNOUT"]);
    }
}
