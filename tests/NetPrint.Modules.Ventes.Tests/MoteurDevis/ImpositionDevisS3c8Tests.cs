using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Imposition continu (SPIMPC de DEV100) et hauteurs en pouces (POUCE2, poucetomm, mmtopouce), lot S3c-8.
// Valeurs attendues calculées à la main avec les troncatures de DEV100 (voir docs/compte-rendu-S3c-8.md).
public class ImpositionDevisS3c8Tests
{
    private static MachineImpression Roto(TypeMachineImpression type, string codeHauteur = "M") => new()
    {
        Id = "R1", Type = type, CodeHauteur = codeHauteur, NombreDeGroupes = 4,
        FormatMaxiSupport = new FormatBase(500, 0, FormatBase.UNITEMM),
        FormatMaxiImpression = new FormatBase(480, 0, codeHauteur),
    };

    // Élément continu 200 × 100 (format fini = format ouvert), bobine, poses et formats à calculer
    private static ZonesImposition Zones(decimal hauteur = 100) => new()
    {
        LargeurFini = 200, HauteurFini = hauteur, LargeurFiniDevis = 200, HauteurFiniDevis = hauteur,
        Sorte = "CO", SousSorte = "01", Bck = "B", FeuilleOuBobine = "B", Grammage = 60, Coloris = "", Provenance = "N",
        FondPerdu = "N", Machine = "R1", CouleursRecto = 4,
    };

    private static PapierCatalogue Bobine(int code, int laize) =>
        new(code, "CO", "01", "B", "B", 60, "", laize, 0, 0, "", 0, 0, "", 0, "", "", 0, "", "O");

    private static ResultatImposition Imposer(ZonesImposition z, MachineImpression m, bool pouces = false) =>
        ImpositionDevis.Imposer(z, z.Copie(), new ContexteImposition(m, false, "2", " ", false,
            (_, _) => [Bobine(5, 200), Bobine(7, 240), Bobine(9, 300)], pouces));

    [Theory]
    [InlineData(114, "11.4")]
    [InlineData(120, "12.0")]
    [InlineData(1145, "114.5")]
    public void Notation_stockee_des_pouces(int zone, string texte)
    {
        var hau = decimal.Parse(texte, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(hau, PoucesDevis.Hau(zone));
        Assert.Equal(zone, PoucesDevis.Stocke(hau));
    }

    [Fact]
    public void Conversions_pouces_millimetres()
    {
        // 11 pouces 4/6 : 25,4 × 11 + 42,333 × 0,4 = 296,3332
        Assert.Equal(296.3m, PoucesDevis.Pouce2(11.4m));
        Assert.Equal(296m, PoucesDevis.PouceVersMm(11.4m));
        // 296,3 / 4,23333 = 69,9921 → fraction > 0,9 : 70 sixièmes = 11 pouces 4/6
        Assert.Equal(11.4m, PoucesDevis.MmVersPouce(296.3m));
        // 280 / 4,23333 = 66,1417 → 66 sixièmes = 11 pouces 0/6 (pas d'arrondi au-dessus)
        Assert.Equal(11.0m, PoucesDevis.MmVersPouce(280m));
        Assert.Equal(296m, PoucesDevis.Convertir(114m, "M"));
        Assert.Equal(110m, PoucesDevis.Convertir(280m, "P"));
    }

    [Fact]
    public void Continu_roto_fixe_poses_et_laize()
    {
        // Bord de feuille 10 (machine) : tirage 200 + 2 × 10 = 220 ; hauteur = développement 304.
        // Poses : 220 / 200 = 1 en largeur, 304 / 100 = 3 (reste 4, 0,04 < 0,99) en hauteur → 3.
        // Laize : première bobine ≥ 220 → code 7 en 240
        var m = Roto(TypeMachineImpression.rotoFixe);
        m.Developpement = 304; m.BordDeFeuille = 10;
        var z = Zones();
        var r = Imposer(z, m);
        Assert.True(r.Ok, r.Message);
        Assert.Equal(3, z.Poses);
        Assert.Equal((220m, 304m), (z.LargeurTirage, z.HauteurTirage));
        Assert.Equal((7, 240m), (z.CodePapier, z.LargeurPapier));
        Assert.Equal(1, z.NbFeuilles);
        Assert.Equal(7, r.Papier?.Code);
    }

    [Fact]
    public void Continu_couleurs_superieures_aux_groupes_en_un_passage()
    {
        var m = Roto(TypeMachineImpression.rotoFixe);
        m.Developpement = 304; m.PlusieursPassages = false;
        var z = Zones();
        z.CouleursVerso = 2;                                     // 4 + 2 > 4 groupes
        Assert.Equal(64, Imposer(z, m).Code);
    }

    [Fact]
    public void Continu_roto_variable_developpement_mini_et_maxi()
    {
        // Hauteur 101 < développement mini 300 : 300 / 101 = 2 reste 98 → 3 poses en hauteur, tirage 303
        var m = Roto(TypeMachineImpression.rotoVariable);
        m.DeveloppementMini = 300; m.DeveloppementMaxi = 600;
        var z = Zones(101);
        var r = Imposer(z, m);
        Assert.True(r.Ok, r.Message);
        Assert.Equal((3, 200m, 303m), (z.Poses, z.LargeurTirage, z.HauteurTirage));
        // Hauteur 650 > développement maxi 600 → 40
        Assert.Equal(40, Imposer(Zones(650), m).Code);
    }

    [Fact]
    public void Continu_roto_variable_developpements_automatiques()
    {
        // 280 / 101 = 2 reste 78 (0,7722) ne convient pas ; 303 / 101 = 3 reste 0 convient
        var m = Roto(TypeMachineImpression.rotoVariable);
        m.DeveloppementsAuto = [280, 303, 0, 0, 0, 0, 0, 0];
        m.GroupesMaxiDeveloppement = [4, 4, 0, 0, 0, 0, 0, 0];
        var z = Zones(101);
        var r = Imposer(z, m);
        Assert.True(r.Ok, r.Message);
        Assert.Equal((3, 303m), (z.Poses, z.HauteurTirage));
        // 305 / 101 = 3 reste 2 (0,0198 > 0,01) : aucun développement → 43
        m.DeveloppementsAuto = [280, 305, 0, 0, 0, 0, 0, 0];
        Assert.Equal(43, Imposer(Zones(101), m).Code);
    }

    [Theory]
    [InlineData("P", 120)]       // développement 12 pouces 0/6 = 304,8 mm
    [InlineData("M", 305)]       // développement 305 mm
    public void Continu_devis_en_pouces(string uniteMachine, int developpement)
    {
        // Hauteur 4 pouces (40) = 101,6 mm ; 304,8 / 101,6 = 3 ; 305 / 101,6 = 3 reste 0,2 (0,0019).
        // Hauteur de tirage remise en pouces : 304,8 → 72 sixièmes ; 305 → 72,0473 → 72 sixièmes : 12 pouces = 120
        var m = Roto(TypeMachineImpression.rotoFixe, uniteMachine);
        m.Developpement = developpement;
        var z = Zones(40);
        var r = Imposer(z, m, pouces: true);
        Assert.True(r.Ok, r.Message);
        Assert.Equal((3, 200m, 120m), (z.Poses, z.LargeurTirage, z.HauteurTirage));
    }
}
