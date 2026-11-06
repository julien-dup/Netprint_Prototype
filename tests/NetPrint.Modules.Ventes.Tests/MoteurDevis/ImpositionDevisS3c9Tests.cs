using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Format ouvert calculé par le type de pli (SPFMOU de DEV100), lot S3c-9.
// Valeurs attendues calculées à la main (voir docs/compte-rendu-S3c-9.md).
public class ImpositionDevisS3c9Tests
{
    // Table des plis (AA0001) : dépliant 2 volets en 4 pages, française et italienne
    private static readonly PliImposition[] Table =
    [
        new("D2", 4, "F", "Dépliant 2 volets", 2, 1, 1, 0, 1),
        new("D2", 4, "I", "Dépliant 2 volets", 1, 0, 2, 1, 0),
        new("Z0", 4, "F", "Coefficient nul", 2, 0, 0, 0, 0),
    ];

    private static PliImposition? Pli(string pli, int pages, string orientation) =>
        Table.FirstOrDefault(p => p.Pli == pli && p.Pages == pages && p.Orientation == orientation);

    [Fact]
    public void Format_ouvert_simple()
    {
        // Française (297 ≥ 105) : 105 × 2 = 210 ; 297 × 1 = 297
        Assert.Equal(new FormatOuvertCalcule(210, 297, true), FormatOuvertPli.Calculer(105, 297, "D2", 4, 0, "", 0, Pli));
    }

    [Fact]
    public void Format_ouvert_italien()
    {
        // Italienne (210 < 297) : 297 × 1 = 297 ; 210 × 2 = 420
        Assert.Equal("I", FormatOuvertPli.Orientation(297, 210));
        Assert.Equal(new FormatOuvertCalcule(297, 420, true), FormatOuvertPli.Calculer(297, 210, "D2", 4, 0, "", 0, Pli));
    }

    [Fact]
    public void Double_coupe_et_depassant()
    {
        // Taille de fond perdu 3 : W4TFON = 6 ; largeur 210 + 1 × 6 = 216 ; hauteur + 0 × 6.
        // Dépassant D de 2,5 : 216 + 1 × 2,5 = 218,5
        Assert.Equal(new FormatOuvertCalcule(218.5m, 297, true), FormatOuvertPli.Calculer(105, 297, "D2", 4, 3, "D", 2.5m, Pli));
        // Dépassant sans code : ignoré
        Assert.Equal(new FormatOuvertCalcule(216, 297, true), FormatOuvertPli.Calculer(105, 297, "D2", 4, 3, "", 2.5m, Pli));
        // Italienne : double coupe en hauteur (PINDC2 = 1) : 420 + 6 = 426
        Assert.Equal(new FormatOuvertCalcule(297, 426, true), FormatOuvertPli.Calculer(297, 210, "D2", 4, 3, "", 0, Pli));
    }

    [Fact]
    public void Pli_absent_ou_coefficient_nul()
    {
        Assert.Equal(new FormatOuvertCalcule(0, 0, false), FormatOuvertPli.Calculer(105, 297, "D2", 6, 0, "", 0, Pli));
        Assert.Equal(new FormatOuvertCalcule(0, 0, false), FormatOuvertPli.Calculer(105, 297, "D2", 4, 0, "", 0, null));
        Assert.Equal(new FormatOuvertCalcule(210, 0, true), FormatOuvertPli.Calculer(105, 297, "Z0", 4, 0, "", 0, Pli));
    }

    // ---------- Imposition feuille (même cas que ImpositionDevisS3c7Tests.Poses_calculees_pour_le_papier_indique) ----------
    private static MachineImpression Machine() => new()
    {
        Id = "M1",
        Type = TypeMachineImpression.plat,
        FormatMiniSupport = new FormatBase(200, 150, FormatBase.UNITEMM),
        FormatMaxiSupport = new FormatBase(720, 520, FormatBase.UNITEMM),
        FormatMaxiImpression = new FormatBase(700, 500, FormatBase.UNITEMM),
        BordDeFeuille = 5, PriseDePince = 10, FinDePression = 5,
    };

    // Fini 105 × 297, format ouvert non saisi, pli D2 en 4 pages ; papier codé 123 en 650 × 460
    private static ZonesImposition Zones(int pages = 4) => new()
    {
        LargeurFini = 105, HauteurFini = 297, TypePli = "D2", Pages = pages,
        Sorte = "CO", SousSorte = "01", Bck = "B", FeuilleOuBobine = "F", Grammage = 90, Coloris = "", Provenance = "N",
        FondPerdu = "N", CodePapier = 123, LargeurPapier = 650, HauteurPapier = 460, Machine = "M1", CouleursRecto = 4,
    };

    private static ResultatImposition Imposer(ZonesImposition z) =>
        ImpositionDevis.Imposer(z, z.Copie(), new ContexteImposition(Machine(), true, "1", " ", false, (_, _) => [], false, Pli));

    [Fact]
    public void Imposition_avec_le_format_ouvert_du_pli()
    {
        // Format ouvert calculé 210 × 297 : mêmes poses que le format ouvert saisi (2 × 2, sens H)
        var z = Zones();
        var r = Imposer(z);
        Assert.True(r.Ok, r.Message);
        Assert.Equal((4, 2, 2, "H"), (z.Poses, z.PosesLargeur, z.PosesHauteur, z.Sens));
        Assert.Equal((650m, 460m), (z.LargeurTirage, z.HauteurTirage));
        // Format ouvert non reporté dans l'élément (comme DEV100)
        Assert.Equal((0m, 0m), (z.LargeurOuvert, z.HauteurOuvert));
    }

    [Fact]
    public void Imposition_refusee_si_pli_absent()
    {
        var r = Imposer(Zones(pages: 6));
        Assert.Equal(10, r.Code);
    }

    // ---------- CALNTR : poids format ouvert ----------
    [Fact]
    public void Calntr_surface_du_format_ouvert_calcule()
    {
        var d = new Devis
        {
            Quantite = 1000, Categorie = new CategorieProduit { Id = "01", produit = "4" }, formatFini = new FormatFini(0, 0, 0),
            typeProduit = new TypeProduit(),
        };
        var e = new ElementDevis(d)
        {
            Id = 1, Poses = 4, ElementsIdentiques = 1, TypePli = "D2", Pages = 4, FondPerdu = "N",
            formatFini = new FormatFini(105, 297, 0), formatOuvert = new FormatBase(0, 0), formatTirage = new FormatBase(650, 460),
            support = new SupportDevis { grammage = 90, Format = new FormatBase(650, 460) },
        };
        d.Elements.Add(e);
        // 210 × 297 / 1 000 000 = 0,06237 m²
        var q = CalculDev100.Calntr(e, Pli);
        Assert.False(q.FormatOuvertNonCalcule);
        Assert.Equal(0.06237m, q.Sufo);
        // Pli absent : format ouvert nul, signalé
        e.Pages = 6;
        q = CalculDev100.Calntr(e, Pli);
        Assert.True(q.FormatOuvertNonCalcule);
        Assert.Equal(0m, q.Sufo);
    }
}
