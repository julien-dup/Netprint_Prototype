using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NetPrint.Noyau.Droits.Nouveau;
using NetPrint.Socle;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Session;
using NSubstitute;

namespace NetPrint.Noyau.Tests.Droits;

// Position « Nouveau » de Droits:Modele, sans base : le cache du modèle (échéance, vidage après une écriture, panne) et la
// source qui s'en sert (refus « droits indisponibles », mode démo)
public class SourceDroitsNouvelleDb2Tests
{
    private static readonly Droit Creer = new("devis.creer", "Créer", "Devis", new TraductionAncienne.ToujoursPermis());
    private static readonly Droit Acceder = new("devis.acceder", "Accéder", "Devis", new TraductionAncienne.ToujoursPermis(), SensiblePortee: true);
    private static readonly UtilisateurConnecte Alice = new("ALICE", 8, "HUIT", 0);

    private static readonly IConfiguration AvecBase = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Db2"] = "Driver=essai" }).Build();

    // Alice : membre du service 1 sur la société 8, limitée à son portefeuille (représentant 12) ; donne = le service donne le droit
    private static ModeleNouveau Modele(bool donne)
    {
        var m = new ModeleNouveau();
        m.Utilisateurs.Add(new(1, "Alice"));
        m.Presences.Add(new(1, 8, "ALICE", 12));
        m.Services.Add(new(1, "Commercial", MembresLimites: true));
        if (donne) m.DroitsDeService.Add(new(1, "devis.creer"));
        m.Affectations.Add(new(1, 8, 1));
        return m;
    }

    private sealed class Monde
    {
        public DateTime Maintenant = new(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);
        public int Lectures;
        public bool Donne = true;
        public Exception? Panne;
        public CacheModeleNouveau Cache;

        public Monde() => Cache = new CacheModeleNouveau(AvecBase, NullLogger<CacheModeleNouveau>.Instance)
        {
            Horloge = () => Maintenant,
            Lecture = _ =>
            {
                Lectures++;
                return Panne is null ? Task.FromResult(Modele(Donne)) : Task.FromException<ModeleNouveau>(Panne);
            },
        };

        public SourceDroitsNouvelleDb2 Source(IConfiguration? config = null, string environnement = "Production")
        {
            var env = Substitute.For<IHostEnvironment>();
            env.EnvironmentName.Returns(environnement);
            return new SourceDroitsNouvelleDb2(Cache, config ?? AvecBase, env);
        }
    }

    [Fact]
    public async Task Le_modele_est_lu_une_fois_puis_garde_jusqu_a_l_echeance()
    {
        var monde = new Monde();
        var source = monde.Source();

        Assert.True(await source.PeutAsync(Alice, Creer, default));
        Assert.Equal(new Portee(true, 12), await source.PorteeAsync(Alice, Acceder, default));
        Assert.True(await source.SocieteAutoriseeAsync("alice", 8, default));
        Assert.False(await source.SocieteAutoriseeAsync("ALICE", 9, default));
        Assert.Equal(["devis.creer"], await source.PermisAsync(Alice, [Creer, Acceder], default));
        Assert.Equal(1, monde.Lectures);

        // Un changement fait par un autre serveur n'est vu qu'à l'échéance
        monde.Donne = false;
        monde.Maintenant += CacheModeleNouveau.DureeValidite - TimeSpan.FromSeconds(1);
        Assert.True(await source.PeutAsync(Alice, Creer, default));
        monde.Maintenant += TimeSpan.FromSeconds(2);
        Assert.False(await source.PeutAsync(Alice, Creer, default));
        Assert.Equal(2, monde.Lectures);
    }

    [Fact]
    public async Task Une_ecriture_d_administration_fait_relire_le_modele_aussitot()
    {
        var monde = new Monde();
        var source = monde.Source();
        Assert.True(await source.PeutAsync(Alice, Creer, default));

        monde.Donne = false;
        monde.Cache.Vider();

        Assert.False(await source.PeutAsync(Alice, Creer, default));
        Assert.Equal(2, monde.Lectures);
    }

    // Panne de la base après une première lecture : le dernier modèle lu continue de servir, sans relire à chaque contrôle
    [Fact]
    public async Task Une_panne_garde_le_dernier_modele_lu()
    {
        var monde = new Monde();
        var source = monde.Source();
        Assert.True(await source.PeutAsync(Alice, Creer, default));

        monde.Panne = new InvalidOperationException("base en panne");
        monde.Maintenant += CacheModeleNouveau.DureeValidite + TimeSpan.FromSeconds(1);
        Assert.True(await source.PeutAsync(Alice, Creer, default));
        Assert.True(await source.PeutAsync(Alice, Creer, default));
        Assert.Equal(2, monde.Lectures);

        // La base revenue, le modèle est relu à l'échéance suivante
        monde.Panne = null;
        monde.Donne = false;
        monde.Maintenant += CacheModeleNouveau.DureeValidite + TimeSpan.FromSeconds(1);
        Assert.False(await source.PeutAsync(Alice, Creer, default));
    }

    // Aucun modèle jamais lu : l'action est refusée, avec un message qui n'est pas un refus de droit
    [Fact]
    public async Task Sans_aucun_modele_lu_les_droits_sont_indisponibles()
    {
        var monde = new Monde { Panne = new InvalidOperationException("base en panne") };
        var source = monde.Source();

        var e = await Assert.ThrowsAsync<DroitsIndisponiblesException>(() => source.PeutAsync(Alice, Creer, default));
        Assert.Equal(SourceDroitsNouvelleDb2.MessageIndisponible, e.Message);
        Assert.Equal("base en panne", e.Cause?.Message);
        await Assert.ThrowsAsync<DroitsIndisponiblesException>(() => source.PorteeAsync(Alice, Acceder, default));
        await Assert.ThrowsAsync<DroitsIndisponiblesException>(() => source.SocieteAutoriseeAsync("ALICE", 8, default));
        await Assert.ThrowsAsync<DroitsIndisponiblesException>(() => source.PermisAsync(Alice, [Creer], default));

        // Pendant le délai après échec, la base n'est pas retentée à chaque contrôle
        Assert.Equal(1, monde.Lectures);

        // La base revenue : après le délai, la question suivante relit et répond
        monde.Panne = null;
        monde.Maintenant += CacheModeleNouveau.DelaiApresEchec + TimeSpan.FromSeconds(1);
        Assert.True(await source.PeutAsync(Alice, Creer, default));
        Assert.Equal(2, monde.Lectures);
    }

    // Panne juste après une écriture d'administration : le modèle d'avant reste en secours, puis le nouveau est lu
    [Fact]
    public async Task Une_panne_apres_une_ecriture_garde_le_modele_precedent()
    {
        var monde = new Monde();
        var source = monde.Source();
        Assert.True(await source.PeutAsync(Alice, Creer, default));

        monde.Donne = false;
        monde.Cache.Vider();
        monde.Panne = new InvalidOperationException("base en panne");
        Assert.True(await source.PeutAsync(Alice, Creer, default));   // modèle d'avant l'écriture, faute de mieux

        monde.Panne = null;
        monde.Maintenant += CacheModeleNouveau.DelaiApresEchec + TimeSpan.FromSeconds(1);
        Assert.False(await source.PeutAsync(Alice, Creer, default));
    }

    // Une écriture validée pendant qu'une lecture est en cours : cette lecture peut dater d'avant, le modèle est relu ensuite
    [Fact]
    public async Task Une_ecriture_pendant_une_lecture_fait_relire_ensuite()
    {
        var porte = new TaskCompletionSource<ModeleNouveau>();
        var lectures = 0;
        var cache = new CacheModeleNouveau(AvecBase, NullLogger<CacheModeleNouveau>.Instance)
        {
            Lecture = _ => ++lectures == 1 ? porte.Task : Task.FromResult(Modele(false)),
        };

        var premiere = cache.LireAsync(default);
        cache.Vider();                       // l'écriture est validée pendant la lecture
        porte.SetResult(Modele(true));       // la lecture rend le modèle d'avant
        Assert.True((await premiere).Peut(8, "ALICE", "devis.creer"));

        Assert.False((await cache.LireAsync(default)).Peut(8, "ALICE", "devis.creer"));
        Assert.Equal(2, lectures);
    }

    // Un modèle incohérent n'est pas lu : même refus
    [Fact]
    public async Task Un_modele_incoherent_rend_les_droits_indisponibles()
    {
        var lectures = 0;
        var cache = new CacheModeleNouveau(AvecBase, NullLogger<CacheModeleNouveau>.Instance)
        {
            Lecture = _ =>
            {
                lectures++;
                var m = Modele(true);
                m.Affectations.Add(new(1, 8, 99));   // service inconnu
                return Task.FromResult(m);
            },
        };
        var env = Substitute.For<IHostEnvironment>();
        env.EnvironmentName.Returns("Production");

        await Assert.ThrowsAsync<DroitsIndisponiblesException>(() => new SourceDroitsNouvelleDb2(cache, AvecBase, env).PeutAsync(Alice, Creer, default));
        Assert.Equal(2, lectures);   // relu une fois : il pouvait avoir été pris au milieu d'une écriture
    }

    // Mode démo sans base : tout est permis, rien n'est lu
    [Fact]
    public async Task En_mode_demo_sans_base_tout_est_permis()
    {
        var monde = new Monde { Panne = new InvalidOperationException("aucune base") };
        var demo = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Authentification:ModeDemo"] = "true" }).Build();
        var source = monde.Source(demo, "Development");

        Assert.True(await source.PeutAsync(Alice, Creer, default));
        Assert.Equal(Portee.Tout, await source.PorteeAsync(Alice, Acceder, default));
        Assert.True(await source.SocieteAutoriseeAsync("ALICE", 9, default));
        Assert.Equal(["devis.acceder", "devis.creer"], (await source.PermisAsync(Alice, [Creer, Acceder], default)).Order());
        Assert.Equal(0, monde.Lectures);
    }

    // Super-administrateur NP11 : premier utilisateur d'une nouvelle installation. Sur un modèle vide, il entre sur toute
    // société et y administre ; ses autres droits viennent du modèle, comme pour tout le monde
    [Fact]
    public void Le_super_administrateur_administre_meme_un_modele_vide()
    {
        var vide = new SourceDroitsNouvelle(new ModeleNouveau());

        Assert.True(vide.Peut(8, "np11 ", NetPrint.Noyau.Droits.DroitsNoyau.Utilisateurs));
        Assert.True(vide.Peut(31, "NP11", NetPrint.Noyau.Droits.DroitsNoyau.ConnexionsMicrosoft));
        Assert.False(vide.Peut(8, "NP11", "devis.creer"));                                    // droit métier : par le modèle seulement
        Assert.False(vide.Peut(8, "NP11", NetPrint.Noyau.Droits.DroitsMcp.DevisEcrire));     // droit MCP : jamais d'office
        Assert.Equal(Portee.Tout, vide.Portee(8, "NP11"));
        Assert.Equal((true, SourceDroitsNouvelle.OrigineSuperAdministrateur), vide.Expliquer(8, "NP11", NetPrint.Noyau.Droits.DroitsNoyau.Utilisateurs));
        Assert.Empty(vide.Resultants(NetPrint.Noyau.Droits.DroitsMcp.Publies));
        // Les autres n'ont rien
        Assert.False(vide.Peut(8, "ALICE", NetPrint.Noyau.Droits.DroitsNoyau.Utilisateurs));
        Assert.False(SourceDroitsNouvelle.EstSuperAdministrateur("NP11X"));
    }

    [Fact]
    public async Task Le_super_administrateur_a_acces_a_toutes_les_societes_et_ne_peut_pas_etre_verrouille_dehors()
    {
        // Désactivé, et une exception lui retire l'administration : la règle l'emporte
        var m = new ModeleNouveau();
        m.Utilisateurs.Add(new(1, "Administrateur NetPrint", Actif: false));
        m.Presences.Add(new(1, 8, "NP11", null));
        m.Exceptions.Add(new(1, 8, NetPrint.Noyau.Droits.DroitsNoyau.Utilisateurs, EnPlus: false));
        var s = new SourceDroitsNouvelle(m);

        Assert.True(s.Peut(8, "NP11", NetPrint.Noyau.Droits.DroitsNoyau.Utilisateurs));
        Assert.True(await s.SocieteAutoriseeAsync("NP11", 8, default));
        Assert.True(await s.SocieteAutoriseeAsync("NP11", 99, default));
        Assert.False(await s.SocieteAutoriseeAsync("ALICE", 8, default));
    }

    // Position « Nouveau » : un utilisateur créé dans NetPrint se connecte sans ligne AI00F. L'existence du profil et son mail
    // externe se lisent dans le nouveau modèle ; rien n'est demandé à la base (la chaîne de connexion de l'essai est inutilisable)
    [Fact]
    public async Task En_position_Nouveau_le_profil_et_son_mail_viennent_du_nouveau_modele()
    {
        var m = Modele(true);
        m.Utilisateurs.Add(new(2, "Bruno", Actif: false));
        m.Presences.Add(new(2, 8, "BRUNO", null));
        m.Utilisateurs.Add(new(3, "Chloé", MelExterne: "chloe@exemple.fr"));
        m.Presences.Add(new(3, 8, "CHLOE", null));
        m.Presences.Add(new(3, 9, "CHLOE", null));
        var cache = new CacheModeleNouveau(AvecBase, NullLogger<CacheModeleNouveau>.Instance) { Lecture = _ => Task.FromResult(m) };
        var env = Substitute.For<IHostEnvironment>();
        env.EnvironmentName.Returns("Production");
        var utilisateurs = new NetPrint.Noyau.Utilisateurs.UtilisateursDb2(AvecBase, env, new NetPrint.Noyau.Droits.PositionDroits(NetPrint.Noyau.Droits.ModeleDroits.Nouveau), cache);

        Assert.True(await utilisateurs.ExisteAsync("alice "));
        Assert.True(await utilisateurs.ExisteAsync("NP11"));          // super-administrateur : même absent du modèle
        Assert.False(await utilisateurs.ExisteAsync("BRUNO"));        // désactivé
        Assert.False(await utilisateurs.ExisteAsync("INCONNU"));
        Assert.Equal("chloe@exemple.fr", await utilisateurs.EmailAsync("chloe"));
        Assert.Equal("", await utilisateurs.EmailAsync("ALICE"));     // connue, sans mail : pas de repli sur l'ancien système
    }

    // Le code n'est unique que par société : porté par deux personnes, le mail ne se devine pas
    [Fact]
    public void Le_mail_d_un_code_porte_par_deux_personnes_n_est_pas_devine()
    {
        var m = Modele(true);
        m.Utilisateurs.Add(new(2, "Autre Alice", MelExterne: "autre@exemple.fr"));
        m.Presences.Add(new(2, 9, "ALICE", null));
        var s = new SourceDroitsNouvelle(m);

        Assert.Null(s.MelExterne("ALICE"));
        Assert.Null(s.MelExterne("INCONNU"));
        Assert.True(s.ProfilConnu("ALICE"));
    }
}
