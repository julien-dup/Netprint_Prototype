using NetPrint.Noyau.Droits.Nouveau;
using NetPrint.Noyau.Droits.Reprise;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Tests.Droits;

// Lecture des droits dans le nouveau modèle (sans base) : refus par défaut, niveaux, exceptions, portée
public class SourceDroitsNouvelleTests
{
    private const int Commercial = 1, Adv = 2;

    // Dupont (1) : membre du Commercial sur la société 8 ; le Commercial limite ses membres à leurs dossiers
    private static ModeleNouveau Modele(Action<ModeleNouveau>? plus = null)
    {
        var m = new ModeleNouveau();
        m.Utilisateurs.Add(new(1, "Dupont"));
        m.Presences.Add(new(1, 8, "DUPONT", 12));
        m.Services.Add(new(Commercial, "Commercial", MembresLimites: true));
        m.Services.Add(new(Adv, "ADV"));
        m.DroitsDeService.Add(new(Commercial, "devis.creer"));
        m.DroitsDeService.Add(new(Commercial, "devis.supprimer", NiveauService.ChefDeService));
        m.DroitsDeService.Add(new(Adv, "commandes.creer"));
        m.Affectations.Add(new(1, 8, Commercial));
        plus?.Invoke(m);
        return m;
    }

    private static SourceDroitsNouvelle Source(Action<ModeleNouveau>? plus = null) => new(Modele(plus));

    [Fact]
    public void Ce_qui_n_est_pas_donne_est_refuse()
    {
        var s = Source();
        Assert.True(s.Peut(8, "DUPONT", "devis.creer"));
        Assert.True(s.Peut(8, " dupont ", "devis.creer"));           // code de la session, sans casse ni espaces
        Assert.False(s.Peut(8, "DUPONT", "commandes.creer"));         // droit d'un service qu'il n'a pas
        Assert.False(s.Peut(8, "DUPONT", "droit.inconnu"));
        Assert.False(s.Peut(9, "DUPONT", "devis.creer"));             // aucune présence sur la société 9
        Assert.False(s.Peut(8, "MARTIN", "devis.creer"));             // inconnu
    }

    [Fact]
    public void Un_utilisateur_desactive_n_a_plus_rien()
    {
        var s = Source(m => m.Utilisateurs[0] = m.Utilisateurs[0] with { Actif = false });
        Assert.False(s.Peut(8, "DUPONT", "devis.creer"));
        Assert.Null(s.Presence(8, "DUPONT"));
    }

    [Theory]
    [InlineData(NiveauService.Membre, false)]
    [InlineData(NiveauService.ChefDeService, true)]
    [InlineData(NiveauService.Direction, true)]
    public void Un_niveau_donne_les_droits_des_niveaux_en_dessous(NiveauService niveau, bool supprimer)
    {
        var s = Source(m => m.Affectations[0] = m.Affectations[0] with { Niveau = niveau });
        Assert.True(s.Peut(8, "DUPONT", "devis.creer"));
        Assert.Equal(supprimer, s.Peut(8, "DUPONT", "devis.supprimer"));
    }

    [Fact]
    public void Plusieurs_services_les_droits_se_reunissent()
    {
        var s = Source(m => m.Affectations.Add(new(1, 8, Adv)));
        Assert.True(s.Peut(8, "DUPONT", "devis.creer"));
        Assert.True(s.Peut(8, "DUPONT", "commandes.creer"));
    }

    [Fact]
    public void Le_retrait_l_emporte_sur_le_service_et_sur_l_exception_en_plus()
    {
        var s = Source(m =>
        {
            m.Exceptions.Add(new(1, 8, "devis.creer", EnPlus: false));
            m.Exceptions.Add(new(1, 8, "devis.creer", EnPlus: true));
            m.Exceptions.Add(new(1, 8, "commandes.creer", EnPlus: true));
        });
        Assert.False(s.Peut(8, "DUPONT", "devis.creer"));
        Assert.True(s.Peut(8, "DUPONT", "commandes.creer"));          // en plus de ses services
    }

    [Fact]
    public void Acces_restreint_quelques_droits_sans_service()
    {
        var s = Source(m =>
        {
            m.Affectations.Clear();
            m.Exceptions.Add(new(1, 8, "commandes.creer", EnPlus: true));
        });
        Assert.True(s.Peut(8, "DUPONT", "commandes.creer"));
        Assert.False(s.Peut(8, "DUPONT", "devis.creer"));
    }

    [Fact]
    public void Une_exception_ne_vaut_que_sur_sa_societe()
    {
        var s = Source(m =>
        {
            m.Presences.Add(new(1, 9, "DUPONT", null));
            m.Exceptions.Add(new(1, 8, "commandes.creer", EnPlus: true));
        });
        Assert.True(s.Peut(8, "DUPONT", "commandes.creer"));
        Assert.False(s.Peut(9, "DUPONT", "commandes.creer"));
    }

    // ---------- Portée ----------
    [Fact]
    public void Portee_par_defaut_membre_d_un_service_a_portefeuille_voit_ses_dossiers()
    {
        Assert.Equal(new Portee(true, 12), Source().Portee(8, "DUPONT"));
        // Sans représentant : limité au représentant 0, comme l'ancien système (jamais « tout »)
        Assert.Equal(new Portee(true, 0), Source(m => m.Presences[0] = m.Presences[0] with { Representant = null }).Portee(8, "DUPONT"));
    }

    [Fact]
    public void Portee_par_defaut_chef_de_service_ou_autre_service_voit_tout()
    {
        Assert.Equal(Portee.Tout, Source(m => m.Affectations[0] = m.Affectations[0] with { Niveau = NiveauService.ChefDeService }).Portee(8, "DUPONT"));
        Assert.Equal(Portee.Tout, Source(m => m.Affectations[0] = new(1, 8, Adv)).Portee(8, "DUPONT"));
        Assert.Equal(Portee.Tout, Source(m => m.Affectations.Add(new(1, 8, Adv))).Portee(8, "DUPONT"));   // la plus large l'emporte
    }

    [Fact]
    public void Portee_reglee_l_emporte_sur_celle_du_niveau()
    {
        Assert.Equal(Portee.Tout, Source(m => m.Presences[0] = m.Presences[0] with { Portee = PorteeReglee.TousLesDossiers }).Portee(8, "DUPONT"));
        var chefLimite = Source(m =>
        {
            m.Affectations[0] = m.Affectations[0] with { Niveau = NiveauService.Direction };
            m.Presences[0] = m.Presences[0] with { Portee = PorteeReglee.MesDossiers };
        });
        Assert.Equal(new Portee(true, 12), chefLimite.Portee(8, "DUPONT"));
    }

    [Fact]
    public void Portee_d_un_acces_restreint_ses_dossiers_s_il_a_un_representant()
    {
        Assert.Equal(new Portee(true, 12), Source(m => m.Affectations.Clear()).Portee(8, "DUPONT"));
        Assert.Equal(Portee.Tout, Source(m =>
        {
            m.Affectations.Clear();
            m.Presences[0] = m.Presences[0] with { Representant = null };
        }).Portee(8, "DUPONT"));
    }

    [Fact]
    public async Task Par_l_interface_la_portee_ne_se_lit_que_sur_un_droit_sensible()
    {
        var s = Source();
        var u = new UtilisateurConnecte("DUPONT", 8, "Société 8", 0);
        var sensible = new Droit("devis.acceder", "Devis", "Devis", new TraductionAncienne.ToujoursPermis(), SensiblePortee: true);
        var autre = new Droit("devis.creer", "Créer", "Devis", new TraductionAncienne.ToujoursPermis());

        Assert.Equal(new Portee(true, 12), await s.PorteeAsync(u, sensible, default));
        Assert.Equal(Portee.Tout, await s.PorteeAsync(u, autre, default));
        Assert.True(await s.PeutAsync(u, autre, default));
        Assert.Equal(["devis.creer"], await s.PermisAsync(u, [autre, sensible], default));
    }
}

// Reprise de l'ancien système (sans base) : photographie écrite à la main
public class RepriseDroitsTests
{
    private static IReadOnlyList<string> Interdit(params int[] rangs) => [.. Enumerable.Range(1, 8).Select(r => rangs.Contains(r) ? "**" : "")];

    private static readonly Droit[] Catalogue =
    [
        new("devis.acceder", "Accéder", "Devis", new TraductionAncienne.AucunTotal("DEV100"), SensiblePortee: true),
        new("devis.creer", "Créer", "Devis", new TraductionAncienne.OptionEtTotal("DEV100", 2)),
        new("commandes.supprimer", "Supprimer", "Commandes", new TraductionAncienne.Option("DOS500C", 4)),
        new("commandes.forcer-encours", "Forcer", "Commandes", new TraductionAncienne.LigneExigee("DOS901")),
        new("clients.acceder", "Clients", "Clients", new TraductionAncienne.ToujoursPermis()),
        new("tablette.inventaire", "Inventaire", "Atelier", new TraductionAncienne.Atelier("AUTO_INVENTAIRE")),
    ];

    private static AncienSysteme Ancien(params LigneDroitsAncienne[] lignes) => new()
    {
        Profils = [new("ALICE", "Alice Martin", "ADV"), new("BOB", "", "ADV"), new("CLAIRE", "Claire", "")],
        Societes = [new(8, "HUIT"), new(9, "NEUF")],
        Lignes = lignes,
        Representants = [new(8, "ALICE", 12, Limite: true), new(9, "ALICE", 12, Limite: false), new(8, "BOB", 5, true), new(8, "BOB", 7, false)],
    };

    private static LigneDroitsAncienne Groupe(string groupe, string programme, params int[] interdits) => new("", groupe, programme, Interdit(interdits));
    private static LigneDroitsAncienne Perso(string profil, string programme, params int[] interdits) => new(profil, "", programme, Interdit(interdits));

    private static async Task<(ResultatReprise Reprise, SourceDroitsNouvelle Source)> ReprendreAsync(params LigneDroitsAncienne[] lignes)
    {
        var r = await RepriseDroits.ConstruireAsync(Ancien(lignes), Catalogue);
        return (r, new SourceDroitsNouvelle(r.Modele));
    }

    [Fact]
    public async Task Un_service_par_groupe_et_un_pour_les_profils_sans_groupe()
    {
        var (r, s) = await ReprendreAsync(Groupe("ADV", "DEV100", 1));

        Assert.Equal(["ADV", RepriseDroits.ServiceSansGroupe], r.Modele.Services.Select(x => x.Nom));
        Assert.Equal(3, r.Modele.Utilisateurs.Count);
        Assert.Equal("Alice Martin", r.Modele.Utilisateurs[0].Nom);
        Assert.Equal("BOB", r.Modele.Utilisateurs[1].Nom);                    // nom vide dans AI00F : le profil
        Assert.All(r.Modele.Affectations, a => Assert.Equal(NiveauService.Membre, a.Niveau));

        // Groupe ADV : Total de DEV100 interdit => ni accès ni création ; sans groupe et sans ligne : tout sauf le refus par défaut
        Assert.False(s.Peut(8, "ALICE", "devis.acceder"));
        Assert.False(s.Peut(8, "ALICE", "devis.creer"));
        Assert.True(s.Peut(8, "ALICE", "commandes.supprimer"));
        Assert.True(s.Peut(8, "CLAIRE", "devis.creer"));
        Assert.True(s.Peut(8, "CLAIRE", "clients.acceder"));
        Assert.False(s.Peut(8, "CLAIRE", "commandes.forcer-encours"));
        Assert.Empty(r.Modele.Exceptions);
    }

    [Fact]
    public async Task La_ligne_personnelle_remplace_celle_du_groupe_en_plus_et_en_moins()
    {
        var (r, s) = await ReprendreAsync(
            Groupe("ADV", "DEV100", 1), Perso("ALICE", "DEV100"),            // Alice : ligne sans interdiction => devis rendus
            Perso("BOB", "DOS500C", 4),                                      // Bob : suppression retirée
            Perso("CLAIRE", "DOS901"));                                      // Claire : ligne DOS901 => forçage donné

        Assert.True(s.Peut(8, "ALICE", "devis.acceder"));
        Assert.True(s.Peut(8, "ALICE", "devis.creer"));
        Assert.False(s.Peut(8, "BOB", "devis.creer"));
        Assert.False(s.Peut(8, "BOB", "commandes.supprimer"));
        Assert.True(s.Peut(8, "ALICE", "commandes.supprimer"));
        Assert.True(s.Peut(8, "CLAIRE", "commandes.forcer-encours"));

        var alice = r.Modele.Exceptions.Where(e => e.Utilisateur == 1).ToList();
        Assert.All(alice, e => Assert.True(e.EnPlus));
        Assert.Equal(["devis.acceder", "devis.creer"], alice.Where(e => e.Societe == 8).Select(e => e.Droit));
        Assert.Equal(alice.Count(e => e.Societe == 8), alice.Count(e => e.Societe == 9));   // répétées sur chaque société
        Assert.Equal(["commandes.supprimer"], r.Modele.Exceptions.Where(e => e.Utilisateur == 2 && !e.EnPlus).Select(e => e.Droit).Distinct());
    }

    [Fact]
    public async Task Une_societe_interdite_par_STE_ne_donne_aucune_presence()
    {
        var (r, s) = await ReprendreAsync(Perso("ALICE", "STE0009", 1), Groupe("ADV", "STE0008", 2));   // option 2 : sans effet

        Assert.NotNull(s.Presence(8, "ALICE"));
        Assert.Null(s.Presence(9, "ALICE"));
        Assert.NotNull(s.Presence(9, "BOB"));
        Assert.False(s.Peut(9, "ALICE", "clients.acceder"));
        Assert.DoesNotContain(r.Modele.Exceptions, e => e.Utilisateur == 1 && e.Societe == 9);
    }

    [Fact]
    public async Task Tout_interdit_par_STE_est_signale()
    {
        var (r, _) = await ReprendreAsync(Perso("CLAIRE", "STE0008", 1), Perso("CLAIRE", "STE0009", 1));
        Assert.Contains(r.Constats, c => c.Nature == "Utilisateur sans société" && c.Sujet == "CLAIRE");
    }

    [Fact]
    public async Task La_portee_vient_de_B000F_societe_par_societe()
    {
        var (r, s) = await ReprendreAsync();

        Assert.Equal(new Portee(true, 12), s.Portee(8, "ALICE"));            // limitée sur la 8
        Assert.Equal(Portee.Tout, s.Portee(9, "ALICE"));                      // non limitée sur la 9, représentant gardé
        Assert.Equal(12, s.Presence(9, "ALICE")!.Representant);
        Assert.Equal(Portee.Tout, s.Portee(8, "CLAIRE"));                     // absente de B000F
        Assert.Null(s.Presence(8, "CLAIRE")!.Representant);

        // Bob, société 8 : deux lignes divergentes => la plus restrictive, et un constat
        Assert.Equal(new Portee(true, 5), s.Portee(8, "BOB"));
        Assert.Contains(r.Constats, c => c.Nature == "Représentant à trancher" && c.Sujet == "BOB, société 8");
        Assert.DoesNotContain(r.Constats, c => c.Nature == "Représentant à trancher" && c.Sujet.StartsWith("ALICE"));
    }

    [Fact]
    public async Task Ce_qui_n_est_pas_repris_est_dit()
    {
        var (r, _) = await ReprendreAsync(
            Perso("ALICE", "EXP010", 1), Groupe("ADV", "EXP010", 3),         // programme hors catalogue
            Perso("ALICE", "FAC999"),                                        // hors catalogue mais sans interdiction : rien à dire
            Perso("ZOE", "DEV100", 1),                                       // profil absent d'AI00F
            Groupe("FANTOME", "DEV100", 1),                                  // groupe sans membre
            new LigneDroitsAncienne("BOB", "ADV", "DEV100", Interdit()));    // profil et groupe remplis

        Assert.Contains(r.Constats, c => c.Nature == "Interdiction non reprise" && c.Sujet == "EXP010" && c.Detail.Contains("ALICE") && c.Detail.Contains("groupe ADV"));
        Assert.DoesNotContain(r.Constats, c => c.Sujet == "FAC999");
        Assert.Contains(r.Constats, c => c.Nature == "Profil absent d'AI00F" && c.Sujet == "ZOE");
        Assert.Contains(r.Constats, c => c.Nature == "Groupe sans membre" && c.Sujet == "FANTOME");
        Assert.Contains(r.Constats, c => c.Nature == "Ligne à profil et groupe");
        Assert.Contains(r.Constats, c => c.Nature == "Droit non repris" && c.Sujet == "tablette.inventaire");
        Assert.DoesNotContain(r.DroitsRepris, d => d.Code == "tablette.inventaire");
    }

    [Fact]
    public async Task La_reprise_est_rejouable_meme_photographie_meme_modele()
    {
        var lignes = new[] { Groupe("ADV", "DEV100", 2), Perso("BOB", "DOS500C", 4) };
        var (a, _) = await ReprendreAsync(lignes);
        var (b, _) = await ReprendreAsync(lignes);

        Assert.Equal(a.Modele.Presences, b.Modele.Presences);
        Assert.Equal(a.Modele.DroitsDeService, b.Modele.DroitsDeService);
        Assert.Equal(a.Modele.Exceptions, b.Modele.Exceptions);
        Assert.Equal(a.Modele.Affectations, b.Modele.Affectations);
    }
}
