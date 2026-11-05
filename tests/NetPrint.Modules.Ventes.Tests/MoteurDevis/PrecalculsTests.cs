using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Précalculs portés du RPG PRECALC de DEV100 (lot S2a) : formules et cas particuliers vérifiés sur le source RPG.
public class PrecalculsTests
{
    private static (Devis devis, ElementDevis element) Creer(string typeProduit, int id = 1)
    {
        var d = new Devis { Categorie = new CategorieProduit { Id = "01", produit = typeProduit }, formatFini = new FormatFini(0, 0, 0) };
        var e = new ElementDevis(d)
        {
            Id = id, CouleursRecto = 4, CouleursVerso = 1, CouleursBascule = 0, Poses = 2, Pages = 7, VersoIdentique = "N",
            formatFini = new FormatFini(0, 0, 0), formatTirage = new FormatBase(500, 700),
            machineImpression = new MachineImpression { Id = "OFF" },
        };
        d.Elements.Add(e);
        return (d, e);
    }

    private static decimal P(string code, ElementDevis e, RubriqueChoisie? r = null) => Precalculs.Calculer(code, e, r, 0)!.Value;

    [Fact]
    public void Npq_en_plat_somme_ou_maximum_selon_le_verso_identique()
    {
        var (_, e) = Creer("4");
        Assert.Equal(5m, P("NPQ", e));            // VIR = N : recto + verso − basculé
        e.VersoIdentique = "O";
        Assert.Equal(4m, P("NPQ", e));            // sinon max(recto, verso)
        e.VersoIdentique = "";
        Assert.Equal(4m, P("NPQ", e));            // le RPG ne teste que « N »
    }

    [Fact]
    public void Npq_en_continu_la_saisie_des_plaques_differentes_remplace_le_calcul()
    {
        var (_, e) = Creer("1");
        Assert.Equal(5m, P("NPQ", e));            // élément 1 sans saisie : recto + verso − basculé
        e.PlaquesDifferentes = 3;
        Assert.Equal(3m, P("NPQ", e));
        e.Id = 2; e.PlaquesDifferentes = 0;
        Assert.Equal(0m, P("NPQ", e));            // éléments suivants : toujours la saisie (test RPG « I > 1 »)
    }

    [Fact]
    public void Nla_utilise_les_couleurs_differentes()
    {
        var (_, e) = Creer("2");
        e.CouleursDifferentes = 6;
        Assert.Equal(6m, P("NLA", e));
    }

    [Fact]
    public void Emballages_format_de_l_element_sinon_format_du_devis()
    {
        var (d, e) = Creer("5");
        e.formatFini = new FormatFini(100, 200, 50);
        Assert.Equal(530m, P("ETU", e));          // 2 × 200 + 50 + 80
        Assert.Equal(100m, P("FOU", e));          // 50 + 50
        Assert.Equal(350m, P("POC", e));          // 2 × 50 + 200 + 50
        Assert.Equal(515m, P("FAU", e));          // 2 × 200 + 50 + 65
        Assert.Equal(565m, P("BCO", e));          // 2 × 200 + 2 × 50 + 65
        e.formatFini = new FormatFini(0, 0, 0);
        d.formatFini = new FormatFini(0, 120, 30);
        Assert.Equal(350m, P("ETU", e));          // 2 × 120 + 30 + 80
    }

    [Fact]
    public void Car_surface_de_cartonnage_arrondie_a_3_decimales()
    {
        var (d, e) = Creer("4");
        d.formatFini = new FormatFini(210, 297, 0);
        Assert.Equal(0.126m, P("CAR", e));        // 208 × 303 × 2 / 1 000 000 = 0,126048
    }

    [Fact]
    public void Reg_le_reglage_n_est_compte_qu_une_fois_par_machine()
    {
        var (d, e1) = Creer("4");
        var e2 = new ElementDevis(d) { Id = 2, machineImpression = new MachineImpression { Id = "OFF" } };
        var e3 = new ElementDevis(d) { Id = 3, machineImpression = new MachineImpression { Id = "NUM" } };
        d.Elements.Add(e2);
        d.Elements.Add(e3);
        Assert.Equal(1m, P("REG", e1));
        Assert.Equal(0m, P("REG", e2));
        Assert.Equal(1m, P("REG", e3));
    }

    [Fact]
    public void Ncp_et_tirage_et_reponses()
    {
        var (_, e) = Creer("1");
        e.NbFeuilles = 3;
        Assert.Equal(1m, P("NCP", e));            // continu : 1
        var (_, p) = Creer("6");
        p.NbFeuilles = 3;
        Assert.Equal(3m, P("NCP", p));            // plat : nombre de feuillets
        Assert.Equal(3.5m, P("NP2", e));
        Assert.Equal(850m, P("HAT", e));          // hauteur de tirage + 150
        Assert.Equal(500m, P("PPC", e));
        Assert.Equal(700m, P("PGC", e));
        var r = new RubriqueChoisie();
        r.Reponses[0] = 120; r.Reponses[1] = 35;
        Assert.Equal(42m, P("SU1", e, r));
        Assert.Equal(4.2m, P("SU2", e, r));
    }

    [Fact]
    public void Un_code_inconnu_renvoie_null()
    {
        var (_, e) = Creer("4");
        Assert.Null(Precalculs.Calculer("XYZ", e, null, 0));
    }
}
