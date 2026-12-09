using NetPrint.Noyau.Droits;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Session;
using NSubstitute;

namespace NetPrint.Noyau.Tests.Droits;

public class SourceDroitsAncienneTests
{
    private static readonly UtilisateurConnecte Dupont = new("DUPONT", 8, "Société 8", 0);

    private readonly IDroitsProgrammes _programmes = Substitute.For<IDroitsProgrammes>();
    private readonly IPorteeAncienne _portee = Substitute.For<IPorteeAncienne>();
    private readonly SourceDroitsAncienne _source;

    public SourceDroitsAncienneTests() => _source = new SourceDroitsAncienne(_programmes, _portee);

    private static Droit D(TraductionAncienne t, bool sensible = false) => new("t.droit", "Un droit", "Groupe", t, sensible);

    // Options AOPT01 à AOPT08 : « ** » aux rangs donnés (1 à 8)
    private static OptionsProgramme Interdit(params int[] rangs) =>
        new(Enumerable.Range(1, 8).Select(r => rangs.Contains(r) ? "**" : "").ToList());

    private void Ligne(string programme, OptionsProgramme? options)
    {
        _programmes.LireAsync(programme, "DUPONT", Arg.Any<CancellationToken>()).Returns(options ?? OptionsProgramme.Aucune);
        _programmes.LireExplicitesAsync(programme, "DUPONT", Arg.Any<CancellationToken>()).Returns(options);
    }

    private Task<bool> Peut(TraductionAncienne t) => _source.PeutAsync(Dupont, D(t), default);

    // Le droit sur une société vient du lecteur des sociétés, pas de la règle standard des programmes
    [Fact]
    public async Task Societe_lue_par_le_lecteur_des_societes()
    {
        var societes = Substitute.For<ISocietesAnciennes>();
        societes.AutoriseeAsync(25, "DUPONT", Arg.Any<CancellationToken>()).Returns(true);
        var source = new SourceDroitsAncienne(_programmes, _portee, societes);

        Assert.False(await source.SocieteAutoriseeAsync("DUPONT", 8, default));
        Assert.True(await source.SocieteAutoriseeAsync("DUPONT", 25, default));
        await _programmes.DidNotReceiveWithAnyArgs().LireAsync(default!, default!, default);
        Assert.Equal("STE0008", SourceDroitsAncienne.ProgrammeSociete(8));
        Assert.Equal("STE1234", SourceDroitsAncienne.ProgrammeSociete(1234));
    }

    // Source construite sans lecteur des sociétés : une erreur, jamais « autorisée »
    [Fact]
    public async Task Societe_sans_lecteur_est_une_erreur()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _source.SocieteAutoriseeAsync("DUPONT", 8, default));
    }

    // Droit qui n'existe que dans le nouveau modèle (serveur MCP) : refusé à tous, sans rien lire de l'ancien système
    [Fact]
    public async Task SeulementNouveau_est_refuse_sans_lecture()
    {
        Assert.False(await Peut(new TraductionAncienne.SeulementNouveau()));
        var permis = await _source.PermisAsync(Dupont, [D(new TraductionAncienne.SeulementNouveau())], default);
        Assert.Empty(permis);
        await _programmes.DidNotReceiveWithAnyArgs().LireAsync(default!, default!, default);
        await _programmes.DidNotReceiveWithAnyArgs().LireExplicitesAsync(default!, default!, default);
    }

    [Fact]
    public async Task Option_refusee_quand_son_rang_vaut_etoiles()
    {
        Ligne("DOS500C", Interdit(4));
        Assert.False(await Peut(new TraductionAncienne.Option("DOS500C", 4)));
    }

    [Fact]
    public async Task Option_permise_quand_un_autre_rang_vaut_etoiles()
    {
        Ligne("DOS500C", Interdit(2));
        Assert.True(await Peut(new TraductionAncienne.Option("DOS500C", 4)));
    }

    [Fact]
    public async Task Option_permise_sans_ligne()
    {
        Ligne("DOS500C", null);
        Assert.True(await Peut(new TraductionAncienne.Option("DOS500C", 4)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public async Task Chaque_rang_lit_sa_propre_option(int rang)
    {
        Ligne("PRG", Interdit(rang));
        for (var r = 1; r <= 8; r++)
            Assert.Equal(r != rang, await Peut(new TraductionAncienne.Option("PRG", r)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public async Task OptionEtTotal_refusee_quand_le_total_vaut_etoiles(int rang)
    {
        Ligne("DEV100", Interdit(1));
        Assert.False(await Peut(new TraductionAncienne.OptionEtTotal("DEV100", rang)));
    }

    [Fact]
    public async Task OptionEtTotal_refusee_quand_son_rang_vaut_etoiles()
    {
        Ligne("DEV100", Interdit(3));
        Assert.False(await Peut(new TraductionAncienne.OptionEtTotal("DEV100", 3)));
    }

    [Fact]
    public async Task OptionEtTotal_permise_quand_un_autre_rang_vaut_etoiles()
    {
        Ligne("DEV100", Interdit(2));
        Assert.True(await Peut(new TraductionAncienne.OptionEtTotal("DEV100", 3)));
    }

    [Fact]
    public async Task OptionEtTotal_permise_sans_ligne()
    {
        Ligne("DEV100", null);
        Assert.True(await Peut(new TraductionAncienne.OptionEtTotal("DEV100", 3)));
    }

    [Fact]
    public async Task AucunTotal_refuse_si_l_un_des_programmes_a_Total()
    {
        Ligne("DOS500", null);
        Ligne("DOSMEN", Interdit(1));
        Assert.False(await Peut(new TraductionAncienne.AucunTotal("DOS500", "DOSMEN")));
    }

    [Fact]
    public async Task AucunTotal_permis_sans_Total_ni_ligne()
    {
        Ligne("DOS500", null);
        Ligne("DOSMEN", Interdit(2));
        Assert.True(await Peut(new TraductionAncienne.AucunTotal("DOS500", "DOSMEN")));
    }

    [Fact]
    public async Task LigneExigee_refusee_sans_ligne()
    {
        Ligne("DOS901", null);
        Assert.False(await Peut(new TraductionAncienne.LigneExigee("DOS901")));
    }

    [Fact]
    public async Task LigneExigee_refusee_avec_Total()
    {
        Ligne("DOS901", Interdit(1));
        Assert.False(await Peut(new TraductionAncienne.LigneExigee("DOS901")));
    }

    [Fact]
    public async Task LigneExigee_permise_avec_une_ligne_sans_Total()
    {
        Ligne("DOS901", Interdit(3));
        Assert.True(await Peut(new TraductionAncienne.LigneExigee("DOS901")));
        Ligne("DOS902", Interdit());
        Assert.True(await Peut(new TraductionAncienne.LigneExigee("DOS902")));
    }

    [Fact]
    public async Task ToujoursPermis() => Assert.True(await Peut(new TraductionAncienne.ToujoursPermis()));

    [Fact]
    public async Task Atelier_pas_encore_lu() =>
        await Assert.ThrowsAsync<NotSupportedException>(() => Peut(new TraductionAncienne.Atelier("AUTO_X")));

    [Fact]
    public async Task Portee_d_un_droit_non_sensible_est_Tout_sans_lecture()
    {
        var portee = await _source.PorteeAsync(Dupont, D(new TraductionAncienne.ToujoursPermis()), default);

        Assert.Equal(Portee.Tout, portee);
        await _portee.DidNotReceiveWithAnyArgs().LireAsync(default, default!, default);
    }

    [Fact]
    public async Task Portee_d_un_droit_sensible_vient_de_la_source_de_portee()
    {
        _portee.LireAsync(8, "DUPONT", Arg.Any<CancellationToken>()).Returns(new Portee(true, 42));

        var portee = await _source.PorteeAsync(Dupont, D(new TraductionAncienne.ToujoursPermis(), sensible: true), default);

        Assert.Equal(new Portee(true, 42), portee);
    }
    [Fact]
    public async Task Plusieurs_droits_d_un_coup_ne_lisent_chaque_programme_qu_une_fois()
    {
        Ligne("DOS500C", Interdit(4));   // suppression interdite
        Ligne("DOS901", null);           // aucune ligne : forçage refusé
        Droit[] droits =
        [
            new("c.creer", "Créer", "G", new TraductionAncienne.Option("DOS500C", 2)),
            new("c.solder", "Solder", "G", new TraductionAncienne.Option("DOS500C", 2)),
            new("c.modifier", "Modifier", "G", new TraductionAncienne.Option("DOS500C", 3)),
            new("c.supprimer", "Supprimer", "G", new TraductionAncienne.Option("DOS500C", 4)),
            new("c.editer", "Éditer", "G", new TraductionAncienne.Option("DOS500C", 7)),
            new("c.forcer", "Forcer", "G", new TraductionAncienne.LigneExigee("DOS901")),
            new("c.forcer-bis", "Forcer", "G", new TraductionAncienne.LigneExigee("DOS901")),
            new("c.imprimer", "Imprimer", "G", new TraductionAncienne.OptionEtTotal("DOS500C", 5)),
        ];

        var permis = await _source.PermisAsync(Dupont, droits, default);

        Assert.Equal(["c.creer", "c.editer", "c.imprimer", "c.modifier", "c.solder"], permis.Order());
        await _programmes.Received(1).LireAsync("DOS500C", "DUPONT", Arg.Any<CancellationToken>());
        await _programmes.Received(1).LireExplicitesAsync("DOS901", "DUPONT", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Plusieurs_droits_d_un_coup_repondent_comme_un_par_un()
    {
        Ligne("DOS500", Interdit(1));
        Ligne("DOSMEN", null);
        Ligne("DOS500C", Interdit(2, 7));
        Ligne("DOS901", Interdit());
        Droit[] droits =
        [
            new("c.acceder", "Accéder", "G", new TraductionAncienne.AucunTotal("DOS500", "DOSMEN")),
            new("c.creer", "Créer", "G", new TraductionAncienne.Option("DOS500C", 2)),
            new("c.modifier", "Modifier", "G", new TraductionAncienne.Option("DOS500C", 3)),
            new("c.editer", "Éditer", "G", new TraductionAncienne.Option("DOS500C", 7)),
            new("c.forcer", "Forcer", "G", new TraductionAncienne.LigneExigee("DOS901")),
            new("c.libre", "Libre", "G", new TraductionAncienne.ToujoursPermis()),
            new("c.imprimer", "Imprimer", "G", new TraductionAncienne.OptionEtTotal("DOS500", 5)),
            new("c.calculer", "Calculer", "G", new TraductionAncienne.OptionEtTotal("DOS500C", 6)),
        ];
        var unParUn = new List<string>();
        foreach (var d in droits)
            if (await _source.PeutAsync(Dupont, d, default)) unParUn.Add(d.Code);

        var permis = await _source.PermisAsync(Dupont, droits, default);

        Assert.Equal(unParUn.Order(), permis.Order());
    }

    // Lecture groupée : le Total à « ** » refuse un droit OptionEtTotal dont l'option elle-même est à blanc ; une Option seule
    // d'un autre rang, sur la même ligne, reste permise (seul OptionEtTotal regarde le Total)
    [Fact]
    public async Task Plusieurs_droits_d_un_coup_refusent_OptionEtTotal_quand_le_total_vaut_etoiles()
    {
        Ligne("DEV100", Interdit(1));
        Ligne("MOD500", null);
        Droit[] droits =
        [
            new("d.creer", "Créer", "G", new TraductionAncienne.OptionEtTotal("DEV100", 2)),
            new("d.editer", "Éditer", "G", new TraductionAncienne.OptionEtTotal("DEV100", 7)),
            new("d.option", "Option seule", "G", new TraductionAncienne.Option("DEV100", 3)),
            new("p.modifier", "Modifier", "G", new TraductionAncienne.OptionEtTotal("MOD500", 3)),
        ];

        var permis = await _source.PermisAsync(Dupont, droits, default);

        Assert.Equal(["d.option", "p.modifier"], permis.Order());
    }

    [Fact]
    public async Task Deux_appels_groupes_relisent_la_base()
    {
        Ligne("DOS500C", null);
        Droit[] droits = [new("c.creer", "Créer", "G", new TraductionAncienne.Option("DOS500C", 2))];

        await _source.PermisAsync(Dupont, droits, default);
        await _source.PermisAsync(Dupont, droits, default);

        await _programmes.Received(2).LireAsync("DOS500C", "DUPONT", Arg.Any<CancellationToken>());
    }
}
