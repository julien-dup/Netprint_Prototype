using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;
using NetPrint.Modules.Ventes.Services;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Recette du 19/11 (Dennis) : zones du façonnage (DENRCA, DEEMBP, contrôle 54), papier hors norme du devis (2407),
// analyse du papier (conditionnement)
public class RecetteDennis1911Tests
{
    private static readonly ReferentielEntete Referentiel = new(
        new Dictionary<int, RepresentantDevis> { [12] = new(12, "DUPONT", 4.5m, 1.25m) },
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["JD"] = "JULIEN" },
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["FSC"] = "Norme FSC" });

    private static readonly AdressesClient Client = new(false, AdresseLivraison.Vide, 0, 0, null, []);

    private static EtatEntete Valide() => new(
        "BOITE", "", 20261119, "N", 0, "", "", "", 0, 12, 4.5m, "JD", 121, 153, 0, "M", 0, 0, 1, 0, 0,
        "E", 1, 0, "", 0, "", 5, "");

    private static List<string> Controler(EtatEntete e, TypeProduit? tp, bool faconnage) =>
        EnteteDevis.Controler(e, 200, tp, false, Referentiel, Client, null, 1, "1", true, avecFaconnage: faconnage);

    [Fact]
    public void Cahiers_a_assembler_obligatoires_en_faconnage()
    {
        var tp = new TypeProduit { libelleCahiersAssembler = "cadence chaine (nb cents/h)" };
        Assert.Contains(Controler(Valide(), tp, true), x => x == "Façonnage : cadence chaine (nb cents/h) obligatoire (54)");
        Assert.DoesNotContain(Controler(Valide() with { CahiersAssembler = 1 }, tp, true), x => x.Contains("(54)"));
        // Sans façonnage, ou zone masquée par le type de produit (ONNCAS = N, *IN88) : pas de contrôle
        Assert.DoesNotContain(Controler(Valide(), tp, false), x => x.Contains("(54)"));
        tp.AfficheCahiersAssembler = false;
        Assert.DoesNotContain(Controler(Valide(), tp, true), x => x.Contains("(54)"));
    }

    [Fact]
    public void Zones_du_faconnage_appliquees_au_devis()
    {
        var d = new Devis();
        (Valide() with { CahiersAssembler = 1, EmballagePar = 90 }).Appliquer(d);
        Assert.Equal(1, d.NbCahierAssembler);
        Assert.Equal(90, d.EmballagePar);
        var e = EtatEntete.De(d);
        Assert.Equal((1, 90), (e.CahiersAssembler, e.EmballagePar));
        // Les précalculs NCA / NCC lisent les cahiers à assembler
        Assert.True(e.PrecalculsAModifier(e with { CahiersAssembler = 0 }));
    }

    [Fact]
    public void Papier_hors_norme_du_devis_2407()
    {
        var fsc = new SousSorte { code = "SKH", CodeNorme = "FSC" };
        var sansNorme = new SousSorte { code = "BAC", CodeNorme = "" };
        Assert.Null(SessionSaisieDevis.ControleNormePapier("FSC", fsc));
        Assert.Equal("le papier utilisé n'est pas à la norme du devis (FSC) (2407)", SessionSaisieDevis.ControleNormePapier("FSC", sansNorme));
        Assert.Null(SessionSaisieDevis.ControleNormePapier("", sansNorme));        // devis sans norme
        Assert.Null(SessionSaisieDevis.ControleNormePapier("FSC", null));          // élément sans papier
        sansNorme.IgnorerNorme = true;                                             // TIGNOR = O
        Assert.Null(SessionSaisieDevis.ControleNormePapier("FSC", sansNorme));
    }

    [Fact]
    public void Pre_presse_et_faconnage_comptent_un_element_identique()
    {
        // DEV100 l. 5120 et 5323 : E4IDEM = 1 ; sinon la base des lignes CCFFM = O valait 0
        Assert.Equal(1, new ElementDevis(new Devis(), 31, "Pre-presse").ElementsIdentiques);
        Assert.Equal(1, new ElementDevis(new Devis(), 32, "Façonnage").ElementsIdentiques);
    }

    [Theory]
    [InlineData(500, 500, "rames")]
    [InlineData(250, 250, "1/2 rames")]
    [InlineData(125, 125, "1/4 rames")]
    [InlineData(1, 1, "feuilles")]
    [InlineData(0, 1, "feuilles")]
    [InlineData(100, 100, "paquets de 100 feuilles")]
    public void Conditionnement_du_papier(int con, int diviseur, string libelle) =>
        Assert.Equal((diviseur, libelle), AnalysePapier.Conditionnement(con));
}
