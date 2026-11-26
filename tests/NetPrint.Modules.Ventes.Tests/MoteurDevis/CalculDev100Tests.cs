using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Calcul des quantités et des lignes porté du RPG DEV100 (lot S2b) : CALNTR, SPPROP, CALO, CALS.
// Les valeurs attendues sont celles enregistrées par DEV100 sur les devis de la société d'essai (15449 à 15452).
public class CalculDev100Tests
{
    private static ElementDevis Element(int quantite, int poses, decimal gache, bool gacheAuto = false)
    {
        var d = new Devis
        {
            Quantite = quantite, Categorie = new CategorieProduit { Id = "01", produit = "4" }, formatFini = new FormatFini(0, 0, 0),
            typeProduit = new TypeProduit { CalculGacheAutomatique = gacheAuto },
        };
        var e = new ElementDevis(d)
        {
            Id = 1, Poses = poses, ElementsIdentiques = 1, GacheVariable = gache, ToursGacheFixe = 900,
            formatFini = new FormatFini(0, 0, 0), formatOuvert = new FormatBase(0, 0), formatTirage = new FormatBase(720, 390),
            support = new SupportDevis { grammage = 300, Format = new FormatBase(720, 1020) },
        };
        d.Elements.Add(e);
        return e;
    }

    private static LigneFabricationOperation Operation(ElementDevis e, TypeBase typeBase, decimal cadence, decimal temps = 0, bool gacheFixe = false)
    {
        return new LigneFabricationOperation(e)
        {
            regle = new RegleCalcul
            {
                Id = "RO", typeBase = typeBase, UtilisationNombre = true,
                UtilisationCadence = cadence > 0, UtilisationTemps = temps > 0,
            },
            operationMachine = new OperationMachine { TypeFrais = "P", AvecGacheVariable = true, AvecGacheFixe = gacheFixe },
            Nombre = 1, Cadence = cadence, TempsUnitaire = temps,
        };
    }

    [Fact]
    public void Calntr_la_gache_variable_est_tronquee()
    {
        var q = CalculDev100.Calntr(Element(2500, 2, 5));
        Assert.Equal(1250m, q.Ntrh);
        Assert.Equal(1312m, q.Ntr);                // 1250 × 5 % = 62,5 → 62 (Devis2017 : 1313)
        Assert.Equal(487m, q.Nml);                 // 390 mm × 1250 tours / 1000, tronqué
    }

    [Fact]
    public void Calo_ligne_de_roulage_sur_les_tours_avec_gache_resultat_et_valeur_tronques()
    {
        var e = Element(2500, 2, 5);
        var q = CalculDev100.Calntr(e);
        var l = Operation(e, TypeBase.ToursElement, 4000);
        var r = CalculDev100.Calculer(l, e, q, q, 252.0m);
        Assert.Equal(1312m, r.Base);
        Assert.Equal(0.328m, r.Resultat);          // 1312 / 4000 = 0,328
        Assert.Equal(82.65m, r.Valeur);            // 0,328 × 252 = 82,656 → 82,65 (tronqué)
        Assert.Equal(0.1312m, r.ResultatMp);       // 0,328 × 1000 / 2500 : TNRSM2 a 5 décimales (0,131 avant la recette du 26/11)
    }

    [Fact]
    public void Calo_la_gache_fixe_est_ajoutee_si_la_section_le_demande()
    {
        var e = Element(2500, 2, 5);
        var q = CalculDev100.Calntr(e);
        var r = CalculDev100.Calculer(Operation(e, TypeBase.ToursElement, 4000, gacheFixe: true), e, q, q, 252.0m);
        Assert.Equal(2212m, r.Base);               // 1312 + 900
    }

    [Fact]
    public void Calo_temps_fixe_valeur_tronquee()
    {
        var e = Element(2500, 2, 5);
        var q = CalculDev100.Calntr(e);
        var r = CalculDev100.Calculer(Operation(e, TypeBase.Aucune, 0, temps: 0.5m), e, q, q, 29.57m);
        Assert.Equal(0.5m, r.Resultat);
        Assert.Equal(14.78m, r.Valeur);            // 14,785 → 14,78 (Devis2017 : 14,79)
    }

    [Fact]
    public void Spprop_exemplaires_avec_gache_progressive()
    {
        var e = Element(10000, 2, 5, gacheAuto: true);
        var q = CalculDev100.Calntr(e);
        var l = Operation(e, TypeBase.Exemplaires, 3500);
        l.GacheProgressive = 105;
        var r = CalculDev100.Calculer(l, e, q, q, 96.65m);
        Assert.Equal(10500m, r.Base);              // 10 000 × 105 / 100 (Devis2017 : 10 000)
        Assert.Equal(2.999m, r.Resultat);          // 1 / 3500 tronqué à 9 décimales, comme DEV100 (0,374 pour 10 500 / 3500 / 8)
    }

    [Fact]
    public void Cals_sous_traitance_non_codee_au_prix_saisi()
    {
        var e = Element(9750, 1, 0);
        var q = CalculDev100.Calntr(e);
        var fixe = new LigneFabricationSousTraitance(e) { regle = new RegleCalcul { typeBase = TypeBase.Aucune }, PrixFixe = 900 };
        Assert.Equal(900m, CalculDev100.Calculer(fixe, e, q, q, 0).Valeur);
        var prop = new LigneFabricationSousTraitance(e)
        {
            regle = new RegleCalcul { typeBase = TypeBase.Exemplaires, UtilisationQuantite = true },
            Quantite = 1, PrixProp = 50, QuantiteProp = 1000,
        };
        var r = CalculDev100.Calculer(prop, e, q, q, 0);
        Assert.Equal(9.75m, r.Resultat);
        Assert.Equal(487.50m, r.Valeur);
    }
}
