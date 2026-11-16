using System.Security.Claims;
using NetPrint.Socle.Donnees;
using NetPrint.Socle.Session;

namespace NetPrint.Socle.Tests;

public class BaseDb2Tests
{
    [Theory]
    [InlineData(null, "NP11F")]
    [InlineData("", "NP11F")]
    [InlineData("np11f", "NP11F")]
    [InlineData("NP11P", "NP11P")]
    public void Bibliotheque_valide(string? valeur, string attendu) =>
        Assert.Equal(attendu, BaseDb2.Bibliotheque(valeur));

    [Theory]
    [InlineData("NP11F; DROP TABLE X")]
    [InlineData("NP11F.AA0007")]
    [InlineData("TROPLONGNOM1")]
    [InlineData("1NP11F")]
    public void Bibliotheque_invalide_refusee(string valeur) =>
        Assert.Throws<InvalidOperationException>(() => BaseDb2.Bibliotheque(valeur));

    // Connexion avec le profil saisi : mots-clés en majuscules (le pilote IBM i ne reconnaît pas « system » en minuscules)
    [Fact]
    public void Chaine_avec_profil_garde_les_parametres_et_remplace_l_identifiant() =>
        Assert.Equal("Driver={IBM i Access ODBC Driver};SYSTEM=AS400TEST;DBQ=NP11F;UID=DLP;PWD=secret",
            BaseDb2.ChaineAvecProfil("Driver={IBM i Access ODBC Driver};System=AS400TEST;Uid=TEST;Pwd=xx;DBQ=NP11F", "DLP", "secret"));

    [Fact]
    public void Chaine_avec_profil_valeurs_entre_accolades()
    {
        var c = BaseDb2.ChaineAvecProfil("System=X;User ID=A;Password={p;q};DefaultLibraries={NP11F;NP11P}", "DLP", "a;b}c");
        Assert.Equal("SYSTEM=X;DEFAULTLIBRARIES={NP11F;NP11P};UID=DLP;PWD={a;b}}c}", c);
        var relue = new System.Data.Odbc.OdbcConnectionStringBuilder(c);
        // Le builder rend la valeur telle qu'écrite, accolades comprises : relue sans être coupée au « ; »
        Assert.Equal("{a;b}}c}", relue["PWD"]);
        Assert.Equal("{NP11F;NP11P}", relue["DEFAULTLIBRARIES"]);
    }

    [Fact]
    public void Date_AS400_valide() => Assert.Equal(new DateOnly(2026, 10, 29), BaseDb2.Date(2026, 10, 29));

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(2026, 2, 30)]
    [InlineData(2026, 13, 1)]
    public void Date_AS400_vide_ou_invalide(int a, int m, int j) => Assert.Null(BaseDb2.Date(a, m, j));

    [Fact]
    public void AAAAMMJJ() => Assert.Equal(20261029, BaseDb2.AAAAMMJJ(new DateOnly(2026, 10, 29)));
}

public class BaseNetPrintTests
{
    [Theory]
    [InlineData("SELECT * FROM T WHERE A = ? AND B = ?", "SELECT * FROM T WHERE A = $1 AND B = $2")]
    [InlineData("SELECT '?' FROM T WHERE A = ?", "SELECT '?' FROM T WHERE A = $1")]
    [InlineData("SELECT 1", "SELECT 1")]
    public void Positionnel(string sql, string attendu) => Assert.Equal(attendu, BaseNetPrint.Positionnel(sql));
}

public class SessionTests
{
    [Fact]
    public void Utilisateur_non_connecte_est_anonyme()
    {
        var u = new ClaimsPrincipal(new ClaimsIdentity()).Utilisateur();
        Assert.False(u.EstConnecte);
        Assert.Equal(0, u.Societe);
    }

    [Fact]
    public void Utilisateur_connecte_lu_depuis_la_session()
    {
        var identite = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Name, "JDUPARC"),
            new Claim(SessionNetPrint.ClaimSociete, "55"),
            new Claim(SessionNetPrint.ClaimNomSociete, "AXIOGRAPH"),
            new Claim(SessionNetPrint.ClaimCompteGeneral, "411000"),
        ], "test");
        var u = new ClaimsPrincipal(identite).Utilisateur();
        Assert.True(u.EstConnecte);
        Assert.Equal(new UtilisateurConnecte("JDUPARC", 55, "AXIOGRAPH", 411000), u);
        Assert.Equal("JD", u.Initiales);
    }

    // Filtres de date sur trois zones : la borne sur l'année ne change pas le résultat et peut s'appuyer sur un index
    [Fact]
    public void Filtre_de_date_borne_aussi_l_annee()
    {
        Assert.Equal("(a.FDANNE >= ? AND a.FDANNE * 10000 + a.FDMOIS * 100 + a.FDJOUR >= ?)", BaseDb2.DateDepuis("a.FDANNE", "a.FDMOIS", "a.FDJOUR"));
        Assert.Equal("(a.FDANNE <= ? AND a.FDANNE * 10000 + a.FDMOIS * 100 + a.FDJOUR <= ?)", BaseDb2.DateJusqua("a.FDANNE", "a.FDMOIS", "a.FDJOUR"));
        Assert.Equal("(a.FDANNE BETWEEN ? AND ? AND a.FDANNE * 10000 + a.FDMOIS * 100 + a.FDJOUR BETWEEN ? AND ?)", BaseDb2.DateEntre("a.FDANNE", "a.FDMOIS", "a.FDJOUR"));
        Assert.Equal<object?>([2026, 20261115], BaseDb2.BorneDate(new DateOnly(2026, 11, 15)));
    }

    [Fact]
    public void Bornes_de_date_ouvertes_d_un_cote()
    {
        Assert.Equal<object?>([2025, 2026, 20251201, 20260131], BaseDb2.BornesDate(new DateOnly(2025, 12, 1), new DateOnly(2026, 1, 31)));
        Assert.Equal<object?>([0, 2026, 0, 20260131], BaseDb2.BornesDate(null, new DateOnly(2026, 1, 31)));
        Assert.Equal<object?>([2025, 9999, 20251201, 99999999], BaseDb2.BornesDate(new DateOnly(2025, 12, 1), null));
    }

    // La borne sur l'année ne retire ni n'ajoute aucune date : même réponse que la comparaison exacte seule
    [Theory]
    [InlineData(2025, 12, 31)]
    [InlineData(2026, 1, 1)]
    [InlineData(2026, 6, 15)]
    [InlineData(2026, 12, 31)]
    [InlineData(2027, 1, 1)]
    [InlineData(0, 0, 0)]
    public void La_borne_sur_l_annee_ne_change_pas_le_resultat(int annee, int mois, int jour)
    {
        var (du, au) = (new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));
        var valeur = annee * 10000 + mois * 100 + jour;
        var depuis = BaseDb2.BorneDate(du);
        var jusqua = BaseDb2.BorneDate(au);

        Assert.Equal(valeur >= BaseDb2.AAAAMMJJ(du), annee >= (int)depuis[0]! && valeur >= (int)depuis[1]!);
        Assert.Equal(valeur <= BaseDb2.AAAAMMJJ(au), annee <= (int)jusqua[0]! && valeur <= (int)jusqua[1]!);
    }
}
