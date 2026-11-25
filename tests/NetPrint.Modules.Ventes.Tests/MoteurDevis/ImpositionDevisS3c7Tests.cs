using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Imposition feuille (SPCTR4 / SPIMPF / SPPOSE / SPRCPA / SPHYPO / SPCAFL de DEV100), lot S3c-7.
// Valeurs attendues calculées à la main avec les troncatures de DEV100 (voir docs/compte-rendu-S3c-7.md).
public class ImpositionDevisS3c7Tests
{
    // Machine feuille : format maxi d'impression 700 × 500, support maxi 720 × 520 ; bord 5, pince 10, fin de pression 5
    private static MachineImpression Machine() => new()
    {
        Id = "M1",
        Type = TypeMachineImpression.plat,
        FormatMiniSupport = new FormatBase(200, 150, FormatBase.UNITEMM),
        FormatMaxiSupport = new FormatBase(720, 520, FormatBase.UNITEMM),
        FormatMaxiImpression = new FormatBase(700, 500, FormatBase.UNITEMM),
        BordDeFeuille = 5, PriseDePince = 10, FinDePression = 5,
    };

    // Format ouvert 210 × 297, papier codé 123 en 650 × 460, poses à calculer
    private static ZonesImposition Zones() => new()
    {
        LargeurFini = 210, HauteurFini = 297, LargeurOuvert = 210, HauteurOuvert = 297, TypePli = "X",
        Sorte = "CO", SousSorte = "01", Bck = "B", FeuilleOuBobine = "F", Grammage = 90, Coloris = "", Provenance = "N",
        FondPerdu = "N", CodePapier = 123, LargeurPapier = 650, HauteurPapier = 460, Machine = "M1", CouleursRecto = 4,
    };

    private static PapierCatalogue Papier(int code, int laize, int hauteur, string utilisable = "O") =>
        new(code, "CO", "01", "B", "F", 90, "", laize, hauteur, 0, "", 0, 0, "", 0, "", "", 0, "", utilisable);

    private static ContexteImposition Contexte(string mode = " ", params PapierCatalogue[] papiers) =>
        new(Machine(), true, "1", mode, false, (_, _) => papiers);

    private static ResultatImposition Imposer(ZonesImposition z, ContexteImposition c) =>
        ImpositionDevis.Imposer(z, z.Copie(), c);

    [Fact]
    public void Poses_calculees_pour_le_papier_indique()
    {
        // Tirage maxi 650 × 460 (papier) − contraintes : 635 × 450 ; poses maxi 4 ; hypothèses 3 × 1 et 2 × 2.
        // Occupation : 3 × 0,6678 = 2,0034 ; 4 × 0,8787 = 3,5148 → 2 × 2, largeur ouverte dans la hauteur
        var z = Zones();
        var r = Imposer(z, Contexte());
        Assert.True(r.Ok, r.Message);
        Assert.Equal(4, z.Poses);
        Assert.Equal(2, z.PosesLargeur);
        Assert.Equal(2, z.PosesHauteur);
        Assert.Equal("H", z.Sens);
        Assert.Equal("", z.TypeBascule);
        Assert.Equal(1, z.NbFeuilles);
        // Format de tirage non saisi : format du papier (pas de refente), contraintes de la machine reprises
        Assert.Equal(650m, z.LargeurTirage);
        Assert.Equal(460m, z.HauteurTirage);
        Assert.Equal((5, 10, 5), (z.BordFeuille, z.PrisePince, z.FinPression));
        Assert.Null(r.Papier);
    }

    [Fact]
    public void Poses_saisies_hypothese_correspondante()
    {
        // 3 poses saisies : seule l'hypothèse 3 × 1 est examinée (SPCTPO, SPHYPO)
        var z = Zones();
        z.Poses = 3;
        var r = Imposer(z, Contexte());
        Assert.True(r.Ok, r.Message);
        Assert.Equal((3, 3, 1, "L"), (z.Poses, z.PosesLargeur, z.PosesHauteur, z.Sens));
    }

    // Recette du 25/11 (Dennis) : un papier non codé choisi reste non codé, même si le fichier a un papier du même format
    [Fact]
    public void Papier_non_code_garde_meme_si_un_papier_code_a_le_meme_format()
    {
        var z = Zones();
        z.CodePapier = EtatPapier.NonCode;
        var r = Imposer(z, Contexte(" ", Papier(2, 650, 460)));
        Assert.True(r.Ok, r.Message);
        Assert.Equal(EtatPapier.NonCode, z.CodePapier);
        Assert.Null(r.Papier);
        Assert.Equal((650m, 460m), (z.LargeurPapier, z.HauteurPapier));
    }

    [Fact]
    public void Recherche_du_papier_le_plus_adequat()
    {
        // Papier à rechercher (code 0, sans format) : 500 × 350 ne convient pas, 720 × 520 n'est pas utilisable au devis,
        // 650 × 460 est retenu (tirage maxi de la machine 700 × 500)
        var z = Zones();
        z.CodePapier = 0; z.LargeurPapier = 0; z.HauteurPapier = 0;
        var r = Imposer(z, Contexte(" ", Papier(1, 500, 350), Papier(2, 650, 460), Papier(3, 720, 520, "N")));
        Assert.True(r.Ok, r.Message);
        Assert.Equal(2, z.CodePapier);
        Assert.Equal(2, r.Papier?.Code);
        Assert.Equal((650m, 460m), (z.LargeurPapier, z.HauteurPapier));
        Assert.Equal((4, 2, 2, "H"), (z.Poses, z.PosesLargeur, z.PosesHauteur, z.Sens));
    }

    [Fact]
    public void Bascule_hypothese_IN8_de_la_deuxieme()
    {
        // Couleurs basculées : 2 × 1 (IN12, 1,8234), 0 (IN8), 2 × 2 (IN8, 3,5148), 2 × 2 (IN12, 3,5552) :
        // la deuxième IN8 est retenue (poses ≥ toutes les autres), bascule 1
        var z = Zones();
        z.CouleursBascule = 1;
        var r = Imposer(z, Contexte());
        Assert.True(r.Ok, r.Message);
        Assert.Equal((4, 2, 2, "H", "1"), (z.Poses, z.PosesLargeur, z.PosesHauteur, z.Sens, z.TypeBascule));
    }

    [Fact]
    public void Imposition_saisie_refente_et_bascule_impaire_1719()
    {
        // Tout est saisi : seule la refente est calculée (640 × 450 dans 650 × 460 : 1 feuille), puis 1719
        var z = Zones();
        z.Poses = 3; z.PosesLargeur = 3; z.PosesHauteur = 1; z.Sens = "L"; z.LargeurTirage = 640; z.HauteurTirage = 450;
        z.CouleursBascule = 1;
        var r = Imposer(z, Contexte());
        Assert.Equal(1719, r.Code);
        Assert.Equal(1, z.NbFeuilles);
    }

    [Fact]
    public void Mode_2_code_papier_cherche_par_la_cle()
    {
        var z = Zones();
        z.CodePapier = 0; z.Poses = 4; z.PosesLargeur = 2; z.PosesHauteur = 2; z.Sens = "H";
        z.LargeurTirage = 640; z.HauteurTirage = 450;
        var r = Imposer(z, Contexte("2", Papier(2, 650, 460)));
        Assert.True(r.Ok, r.Message);
        Assert.Equal(2, z.CodePapier);
        Assert.Equal(2, r.Papier?.Code);
        Assert.Equal(1, z.NbFeuilles);
    }

    [Fact]
    public void Controles_pli_et_sans_papier()
    {
        var z = Zones();
        z.TypePli = ""; z.LargeurOuvert = 0;
        Assert.Equal(9, Imposer(z, Contexte()).Code);
        z = Zones();
        z.Sorte = "*"; z.LargeurPapier = 0;
        Assert.Equal(58, Imposer(z, Contexte()).Code);
    }

    [Fact]
    public void Format_ouvert_change_poses_coherentes_gardees_comme_DEV100()
    {
        // Règle DEV100 : format ouvert changé → poses en largeur / hauteur remises à 0 et hypothèses recalculées (2 × 2) ;
        // mais 4 poses saisies = 4 × 1 enregistrées : les zones de l'élément ne sont pas remplacées (E9POSL non saisi)
        var z = Zones();
        z.Poses = 4; z.PosesLargeur = 4; z.PosesHauteur = 1; z.Sens = "L";
        var avant = z.Copie();
        avant.LargeurOuvert = 100;
        var r = ImpositionDevis.Imposer(z, avant, Contexte());
        Assert.True(r.Ok, r.Message);
        Assert.Equal((4, 4, 1, "L"), (z.Poses, z.PosesLargeur, z.PosesHauteur, z.Sens));
        Assert.Equal((650m, 460m), (z.LargeurTirage, z.HauteurTirage));
    }
}
