using Microsoft.Extensions.Configuration;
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
    public void Une_exception_decide_seule_le_retrait_l_emporte_sur_le_service()
    {
        var s = Source(m =>
        {
            m.Exceptions.Add(new(1, 8, "devis.creer", EnPlus: false));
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

    // ---------- Modèle incohérent : jamais lu ----------
    public static TheoryData<string, Action<ModeleNouveau>> Incoherences => new()
    {
        { "Code sur une société en double", m => { m.Utilisateurs.Add(new(2, "Autre")); m.Presences.Add(new(2, 8, "dupont ", null)); } },
        { "Présence d'un utilisateur sur une société en double", m => m.Presences.Add(new(1, 8, "DUPONT2", null)) },
        { "Exception en double", m => { m.Exceptions.Add(new(1, 8, "x.y", true)); m.Exceptions.Add(new(1, 8, "x.y", false)); } },
        { "Droit d'un service en double", m => m.DroitsDeService.Add(new(Commercial, "devis.creer", NiveauService.Direction)) },
        { "Affectation en double", m => m.Affectations.Add(new(1, 8, Commercial, NiveauService.Direction)) },
        { "Affectation à un service inconnu", m => m.Affectations.Add(new(1, 8, 99)) },
        { "Droit d'un service inconnu", m => m.DroitsDeService.Add(new(99, "devis.creer")) },
        { "Affectation sans présence", m => m.Affectations.Add(new(1, 9, Adv)) },
        { "Exception sans présence", m => m.Exceptions.Add(new(1, 9, "x.y", true)) },
        { "Présence d'un utilisateur inconnu", m => m.Presences.Add(new(7, 8, "FANTOME", null)) },
        { "Présence sans code", m => m.Presences.Add(new(1, 9, " ", null)) },
        { "Utilisateur en double", m => m.Utilisateurs.Add(new(1, "Homonyme")) },
        { "Niveau inconnu (5) pour l'affectation", m => m.Affectations[0] = m.Affectations[0] with { Niveau = (NiveauService)5 } },
        { "Niveau inconnu (0) pour le droit", m => m.DroitsDeService[0] = m.DroitsDeService[0] with { Niveau = 0 } },
    };

    [Theory]
    [MemberData(nameof(Incoherences))]
    public void Un_modele_incoherent_est_refuse(string attendu, Action<ModeleNouveau> defaut)
    {
        var e = Assert.Throws<InvalidOperationException>(() => Source(defaut));
        Assert.StartsWith("Modèle de droits incohérent : ", e.Message);
        Assert.Contains(attendu, e.Message);
    }

    [Fact]
    public void Le_modele_de_base_est_coherent() => Assert.Empty(Modele().Erreurs());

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

    // Les droits du serveur MCP n'existent que dans le nouveau modèle : la reprise ne les donne à personne
    [Fact]
    public async Task Les_droits_MCP_ne_sont_donnes_a_personne_par_la_reprise()
    {
        var r = await RepriseDroits.ConstruireAsync(Ancien(), [.. Catalogue, .. NetPrint.Noyau.Droits.DroitsMcp.Tous]);
        var s = new SourceDroitsNouvelle(r.Modele);

        Assert.DoesNotContain(r.Modele.DroitsDeService, d => d.Droit.StartsWith("mcp.", StringComparison.Ordinal));
        Assert.DoesNotContain(r.Modele.Exceptions, e => e.Droit.StartsWith("mcp.", StringComparison.Ordinal));
        Assert.Empty(s.Resultants(NetPrint.Noyau.Droits.DroitsMcp.Publies));
        Assert.NotEmpty(r.Modele.DroitsDeService);   // les autres droits, eux, sont repris
    }

    // Le profil NP11, livré avec NetPrint, administre tout le serveur après la reprise : présent sur toutes les sociétés,
    // même celles que l'ancien système lui interdisait, avec les droits d'administration que l'ancien système ne lui donnait pas
    [Fact]
    public async Task Le_profil_NP11_administre_toutes_les_societes_apres_la_reprise()
    {
        var ancien = new AncienSysteme
        {
            Profils = [new("NP11", "Administrateur NetPrint", "ADV"), new("ALICE", "Alice Martin", "ADV")],
            Societes = [new(8, "HUIT"), new(9, "NEUF")],
            Lignes = [Perso("NP11", "STE0009", 1)],   // la société 9 lui était interdite ; aucune ligne PRTENTRA
            Representants = [],
        };
        Droit[] catalogue = [.. Catalogue, .. NetPrint.Noyau.Droits.DroitsNoyau.Tous];

        var r = await RepriseDroits.ConstruireAsync(ancien, catalogue);
        var s = new SourceDroitsNouvelle(r.Modele);

        foreach (var societe in new[] { 8, 9 })
        {
            Assert.True(s.Peut(societe, "NP11", NetPrint.Noyau.Droits.DroitsNoyau.Utilisateurs));
            Assert.True(s.Peut(societe, "NP11", NetPrint.Noyau.Droits.DroitsNoyau.ConnexionsMicrosoft));
            Assert.False(s.Peut(societe, "ALICE", NetPrint.Noyau.Droits.DroitsNoyau.Utilisateurs));   // refus par défaut pour les autres
        }
        Assert.Empty(r.Modele.Erreurs());
        Assert.Contains(r.Constats, c => c.Nature == "Administrateur livré" && c.Sujet == "NP11" && c.Detail.Contains("administration.utilisateurs"));
    }

    // L'identité (nom, mails, désactivation) est commune à toutes les sociétés : elle se modifie par qui administre TOUTES les
    // sociétés de l'utilisateur, pas forcément toutes celles du serveur
    [Fact]
    public void L_identite_est_ouverte_a_qui_administre_toutes_les_societes_de_l_utilisateur()
    {
        var m = new ModeleNouveau();
        m.Utilisateurs.Add(new(1, "Sur 8 et 9"));
        m.Utilisateurs.Add(new(2, "Sur 8 seulement"));
        m.Utilisateurs.Add(new(3, "Sans société"));
        m.Presences.Add(new(1, 8, "UN", null));
        m.Presences.Add(new(1, 9, "UN", null));
        m.Presences.Add(new(2, 8, "DEUX", null));
        IReadOnlySet<int> huit = new HashSet<int> { 8 }, huitEtNeuf = new HashSet<int> { 8, 9 };

        Assert.False(AdministrationDroitsService.IdentiteOuverte(m, 1, huit));       // il est aussi sur la 9, que je n'administre pas
        Assert.True(AdministrationDroitsService.IdentiteOuverte(m, 1, huitEtNeuf));
        Assert.True(AdministrationDroitsService.IdentiteOuverte(m, 2, huit));
        Assert.False(AdministrationDroitsService.IdentiteOuverte(m, 3, huit));       // sans société : seulement qui administre tout
        Assert.True(AdministrationDroitsService.IdentiteOuverte(m, 3, null));
        Assert.True(AdministrationDroitsService.IdentiteOuverte(m, 1, null));
    }

    // Le code NP11 est réservé au super-administrateur : personne d'autre ne peut le prendre (il donnerait tout le serveur),
    // et un compte Microsoft ne se rattache au profil NP11 que par NP11 lui-même
    [Fact]
    public void Le_code_et_le_profil_du_super_administrateur_sont_reserves()
    {
        var m = new ModeleNouveau();
        m.Utilisateurs.Add(new(1, "Administrateur NetPrint", Origine: "AI00F:NP11"));
        m.Utilisateurs.Add(new(2, "Paul"));
        m.Presences.Add(new(1, 8, "NP11", null));
        m.Presences.Add(new(2, 8, "PAUL", null));

        // Paul ne prend le code NP11 ni sur une société où NP11 n'est pas, ni en renommant le sien
        var e = Assert.Throws<NetPrint.Socle.RegleMetierException>(() => AdministrationDroitsService.AjouterSociete(m, 2, 9, "np11", null));
        Assert.Equal("Le code NP11 est réservé au super-administrateur.", e.Message);
        Assert.Throws<NetPrint.Socle.RegleMetierException>(() => AdministrationDroitsService.Appliquer(m, 2, 8,
            new ReglageSociete(PorteeReglee.ParDefaut, [], []) { Code = "NP11" }, Catalogue));
        // Le vrai NP11, lui, s'ajoute à une autre société avec son code
        Assert.Single(AdministrationDroitsService.AjouterSociete(m, 1, 9, "NP11", null).Changements);

        Assert.Equal(NetPrint.Noyau.Utilisateurs.AdministrationEntraService.MessageProfilReserve,
            NetPrint.Noyau.Utilisateurs.AdministrationEntraService.ProfilReserve("np11 ", "DLP"));
        Assert.Null(NetPrint.Noyau.Utilisateurs.AdministrationEntraService.ProfilReserve("NP11", "NP11"));
        Assert.Null(NetPrint.Noyau.Utilisateurs.AdministrationEntraService.ProfilReserve("JULIEN", "DLP"));
    }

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

    // Règles de DroitsSocietesDb2 : ligne du profil sans groupe, sinon ligne du groupe ; la ligne personnelle rouvre une
    // société interdite au groupe ; une ligne à profil et groupe remplis est ignorée
    [Fact]
    public async Task Societes_la_ligne_du_groupe_interdit_la_ligne_personnelle_rouvre()
    {
        var (r, s) = await ReprendreAsync(
            Groupe("ADV", "STE0009", 1),                                     // le groupe ADV n'a pas la société 9
            Perso("ALICE", "STE0009"),                                       // Alice : ligne personnelle sans interdiction => rouverte
            new LigneDroitsAncienne("BOB", "ADV", "STE0008", Interdit(1)));  // profil et groupe remplis : ignorée

        Assert.NotNull(s.Presence(9, "ALICE"));
        Assert.Null(s.Presence(9, "BOB"));
        Assert.NotNull(s.Presence(8, "BOB"));
        Assert.NotNull(s.Presence(9, "CLAIRE"));                              // sans groupe : pas concernée
        Assert.Contains(r.Constats, c => c.Nature == "Ligne à profil et groupe" && c.Detail.StartsWith("Ignorée"));
    }

    [Fact]
    public async Task Un_droit_a_refus_par_defaut_donne_par_la_ligne_du_groupe()
    {
        var (r, s) = await ReprendreAsync(Groupe("ADV", "DOS901"), Perso("BOB", "DOS901", 1));

        Assert.True(s.Peut(8, "ALICE", "commandes.forcer-encours"));          // par son service
        Assert.False(s.Peut(8, "BOB", "commandes.forcer-encours"));           // sa ligne personnelle l'interdit : exception en moins
        Assert.False(s.Peut(8, "CLAIRE", "commandes.forcer-encours"));
        Assert.Contains(r.Modele.DroitsDeService, d => d.Droit == "commandes.forcer-encours");
        Assert.Contains(r.Modele.Exceptions, e => e.Utilisateur == 2 && e.Droit == "commandes.forcer-encours" && !e.EnPlus);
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

    // La portée n'est réglée que là où elle diffère de celle d'un simple membre du service : promouvoir un membre limité
    // « par défaut » lui ouvre tous les dossiers
    [Fact]
    public async Task La_portee_n_est_reglee_que_si_elle_differe_de_celle_du_service()
    {
        var ancien = new AncienSysteme
        {
            Profils = [new("A", "", "COM"), new("B", "", "COM"), new("C", "", "COM"), new("D", "", "")],
            Societes = [new(8, "HUIT")],
            Lignes = [],
            Representants = [new(8, "A", 1, true), new(8, "B", 0, true), new(8, "C", 3, false), new(8, "ZOE", 9, true), new(31, "A", 1, true)],
        };
        var r = await RepriseDroits.ConstruireAsync(ancien, Catalogue);
        var s = new SourceDroitsNouvelle(r.Modele);

        Assert.True(r.Modele.Services.Single(x => x.Nom == "COM").MembresLimites);          // 2 limités sur 3
        Assert.False(r.Modele.Services.Single(x => x.Nom == RepriseDroits.ServiceSansGroupe).MembresLimites);
        Assert.Equal(PorteeReglee.ParDefaut, s.Presence(8, "A")!.Portee);
        Assert.Equal(PorteeReglee.TousLesDossiers, s.Presence(8, "C")!.Portee);              // diffère du service : réglée
        Assert.Equal(PorteeReglee.ParDefaut, s.Presence(8, "D")!.Portee);
        Assert.Equal(new Portee(true, 1), s.Portee(8, "A"));
        Assert.Equal(new Portee(true, 0), s.Portee(8, "B"));                                 // limité sans représentant : 0
        Assert.Equal(Portee.Tout, s.Portee(8, "C"));
        Assert.Equal(Portee.Tout, s.Portee(8, "D"));

        // Liens B000F qui ne tombent sur aucun utilisateur ou aucune société : dits, pas perdus
        Assert.Contains(r.Constats, c => c.Nature == "Lien B000F non repris" && c.Sujet == "ZOE" && c.Detail.Contains("limité"));
        Assert.Contains(r.Constats, c => c.Nature == "Lien B000F non repris" && c.Sujet == "A" && c.Detail.Contains("société 31"));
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

        Assert.Contains(r.Constats, c => c.Nature == RepriseDroits.InterdictionHorsWeb && c.Sujet == "EXP010" && c.Detail.Contains("ALICE") && c.Detail.Contains("groupe ADV"));
        var avecModule = await RepriseDroits.ConstruireAsync(Ancien(Perso("ALICE", "EXP010", 1), Perso("ALICE", "XYZ", 1)), Catalogue, ["EXP010"]);
        Assert.Contains(avecModule.Constats, c => c.Nature == RepriseDroits.InterdictionModuleAConvertir && c.Sujet == "EXP010");
        Assert.Contains(avecModule.Constats, c => c.Nature == RepriseDroits.InterdictionHorsWeb && c.Sujet == "XYZ");
        Assert.DoesNotContain(r.Constats, c => c.Sujet == "FAC999");
        Assert.Contains(r.Constats, c => c.Nature == "Profil absent d'AI00F" && c.Sujet == "ZOE");
        Assert.Contains(r.Constats, c => c.Nature == "Groupe sans membre" && c.Sujet == "FANTOME");
        Assert.Contains(r.Constats, c => c.Nature == "Ligne à profil et groupe");
        Assert.Contains(r.Constats, c => c.Nature == "Droit non repris" && c.Sujet == "tablette.inventaire");
        Assert.DoesNotContain(r.DroitsRepris, d => d.Code == "tablette.inventaire");
    }

    // Une même personne avec un profil par société (même nom, écrit dans un ordre ou une casse différents) : fusion proposée,
    // jamais faite d'office ; les postes partagés au nom d'un seul mot ne sont pas proposés
    [Fact]
    public async Task Les_profils_d_une_meme_personne_sont_proposes_a_la_fusion()
    {
        var ancien = new AncienSysteme
        {
            Profils =
            [
                new("MARTINA", "MARTIN Alice", "TOUS", SocieteParDefaut: 8), new("MARTINAG", "Mme Alice Mârtin", "TOUS", SocieteParDefaut: 9),
                new("DURAND", "Durand Paul", "ADV", 8), new("MAGASIN1", "MAGASIN", "TOUS", 8), new("MAGASIN2", "MAGASIN", "TOUS", 8),
            ],
            Societes = [new(8, "HUIT"), new(9, "NEUF")],
            Lignes = [],
            Representants = [],
        };
        var r = await RepriseDroits.ConstruireAsync(ancien, Catalogue);

        var fusion = Assert.Single(r.Constats, c => c.Nature == "Fusion proposée");
        Assert.Equal("MARTINA + MARTINAG", fusion.Sujet);
        Assert.Contains("société par défaut 8", fusion.Detail);
        Assert.Contains("société par défaut 9", fusion.Detail);
        Assert.Equal(5, r.Modele.Utilisateurs.Count);                         // rien n'est fusionné d'office
        Assert.Equal("AI00F:MARTINA", r.Modele.Utilisateurs[0].Origine);
        Assert.Equal("AI00F:TOUS", r.Modele.Services.Single(s => s.Nom == "TOUS").Origine);
    }

    // Membres d'un même service aux exceptions identiques : candidats à un service à eux
    [Fact]
    public async Task Les_membres_aux_memes_exceptions_sont_proposes_au_regroupement()
    {
        var (r, _) = await ReprendreAsync(Perso("ALICE", "DOS500C", 4), Perso("BOB", "DOS500C", 4), Perso("CLAIRE", "DOS500C", 4));

        var regroupement = Assert.Single(r.Constats, c => c.Nature == "Regroupement proposé");
        Assert.Equal("ALICE, BOB", regroupement.Sujet);                       // même service ADV ; Claire est dans « Sans groupe »
        Assert.Contains("-commandes.supprimer", regroupement.Detail);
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

// La reprise ne s'écrit qu'en position « Ancien » : après la bascule, l'ancien système n'est plus la référence
public class RepriseDroitsServiceTests
{
    [Theory]
    [InlineData("Nouveau")]
    [InlineData("nouveau ")]   // une valeur inconnue empêche l'application de démarrer (ReglagesDroits.Lire) : pas de cas ici
    public async Task La_reprise_ne_s_ecrit_pas_hors_de_la_position_Ancien(string modele)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Droits:Modele"] = modele }).Build();
        // Aucune base : le refus tombe avant toute lecture
        var service = new RepriseDroitsService(new LectureAncienSystemeDb2(config), null!, null!, [], new ModeleNouveauDb2(config));

        var e = await Assert.ThrowsAsync<NetPrint.Socle.RegleMetierException>(() => service.ExecuterAsync("TESTS"));
        Assert.StartsWith("La reprise ne s'écrit qu'en position « Ancien »", e.Message);

        // Forcée, elle passe ce refus (et échoue plus loin, faute de base dans ce test)
        var forcee = await Record.ExceptionAsync(() => service.ExecuterAsync("TESTS", true));
        Assert.NotNull(forcee);
        Assert.DoesNotContain("position « Ancien »", forcee.Message);
    }
}

// Le rapport de reprise sait trouver un écart (sans base) : de faux lecteurs « d'aujourd'hui » contredisent la photographie
public class RapportRepriseTests
{
    private static IReadOnlyList<string> Interdit(params int[] rangs) => [.. Enumerable.Range(1, 8).Select(r => rangs.Contains(r) ? "**" : "")];

    private static readonly Droit[] Catalogue =
    [
        new("devis.acceder", "Accéder", "Devis", new TraductionAncienne.AucunTotal("DEV100"), SensiblePortee: true),
        new("devis.creer", "Créer", "Devis", new TraductionAncienne.OptionEtTotal("DEV100", 2)),
    ];

    // Alice : création de devis interdite, société 9 interdite, limitée au représentant 12 sur la 8
    private static readonly AncienSysteme Ancien = new()
    {
        Profils = [new("ALICE", "Alice", "")],
        Societes = [new(8, "HUIT"), new(9, "NEUF")],
        Lignes = [new("ALICE", "", "DEV100", Interdit(2)), new("ALICE", "", "STE0009", Interdit(1))],
        Representants = [new(8, "ALICE", 12, Limite: true)],
    };

    private sealed class Lecteurs(bool creer, bool societe9, Portee portee) : NetPrint.Noyau.Droits.ISourceDroits, NetPrint.Noyau.Societes.IDroitsSocietes
    {
        public Task<bool> PeutAsync(UtilisateurConnecte utilisateur, Droit droit, CancellationToken ct) => Task.FromResult(droit.Code != "devis.creer" || creer);
        public Task<Portee> PorteeAsync(UtilisateurConnecte utilisateur, Droit droit, CancellationToken ct) => Task.FromResult(portee);
        public Task<bool> ProfilAutoriseAsync(int societe, string profil, CancellationToken ct = default) => Task.FromResult(societe != 9 || societe9);
        public Task<bool> SocieteAutoriseeAsync(string profil, int societe, CancellationToken ct) => ProfilAutoriseAsync(societe, profil, ct);
    }

    private static async Task<RapportReprise> RapportAsync(Lecteurs aujourdhui)
    {
        var reprise = await RepriseDroits.ConstruireAsync(Ancien, Catalogue);
        return await RapportReprise.ComparerAsync(Ancien, reprise, aujourdhui, aujourdhui);
    }

    [Fact]
    public async Task Des_lecteurs_qui_repondent_comme_la_photographie_ne_donnent_aucun_ecart()
    {
        var r = await RapportAsync(new Lecteurs(creer: false, societe9: false, new Portee(true, 12)));

        Assert.Empty(r.Ecarts);
        Assert.Equal(2, r.ComparaisonsSocietes);
        Assert.Equal(1, r.SocietesRefuseesAujourdhui);
        Assert.Equal(2, r.ComparaisonsDroits);            // deux droits, sur la seule société permise
        Assert.Equal(1, r.DroitsRefusesAujourdhui);
        Assert.Equal(1, r.ComparaisonsPortee);
        Assert.Equal(1, r.PorteesLimiteesAujourdhui);
        Assert.Contains("ÉCARTS : 0", r.Texte());
        Assert.Contains("Périmètre de la comparaison", r.Texte());
    }

    [Fact]
    public async Task Un_droit_une_societe_ou_une_portee_qui_different_sont_des_ecarts()
    {
        var r = await RapportAsync(new Lecteurs(creer: true, societe9: true, Portee.Tout));

        Assert.Equal(3, r.Ecarts.Count);
        Assert.Contains(new EcartReprise("ALICE", 9, "accès à la société", "permis", "refusé"), r.Ecarts);
        Assert.Contains(new EcartReprise("ALICE", 8, "devis.creer", "permis", "refusé"), r.Ecarts);
        Assert.Contains(new EcartReprise("ALICE", 8, "portée des données", "tous les dossiers", "ses dossiers (représentant 12)"), r.Ecarts);
        Assert.Contains("ALICE, société 8, devis.creer : aujourd'hui permis, demain refusé", r.Texte());
    }
}

// « Droits résultants » de l'administration (sans base) : la réponse, d'où elle vient, la liste et la fiche
public class AdministrationDroitsTests
{
    private const int Commercial = 1, Adv = 2;

    private static readonly Droit[] Catalogue =
    [
        new("devis.creer", "Devis : créer", "Devis", new TraductionAncienne.ToujoursPermis()),
        new("commandes.supprimer", "Commandes : supprimer", "Commandes", new TraductionAncienne.ToujoursPermis()),
        new("commandes.forcer", "Encours : forcer", "Commandes", new TraductionAncienne.ToujoursPermis()),
        new("factures.creer", "Factures : créer", "Facturation", new TraductionAncienne.ToujoursPermis()),
    ];

    private static ModeleNouveau Modele()
    {
        var m = new ModeleNouveau();
        m.Utilisateurs.Add(new(1, "Martin Alice", Origine: "AI00F:MARTINA", Initiales: "AM"));
        m.Utilisateurs.Add(new(2, "Petit Bruno", Actif: false, Origine: "AI00F:PETIT"));
        m.Utilisateurs.Add(new(3, "Roux David"));
        m.Presences.Add(new(1, 8, "MARTINA", 12));
        m.Presences.Add(new(1, 9, "MARTINAG", null, PorteeReglee.TousLesDossiers));
        m.Presences.Add(new(2, 8, "PETIT", null));
        m.Presences.Add(new(3, 8, "ROUX", 7));
        m.Services.Add(new(Commercial, "Commercial", MembresLimites: true));
        m.Services.Add(new(Adv, "ADV"));
        m.DroitsDeService.Add(new(Commercial, "devis.creer"));
        m.DroitsDeService.Add(new(Adv, "commandes.supprimer"));
        m.DroitsDeService.Add(new(Adv, "commandes.forcer", NiveauService.ChefDeService));
        m.Affectations.Add(new(1, 8, Commercial));
        m.Affectations.Add(new(1, 8, Adv));
        m.Affectations.Add(new(1, 9, Commercial));
        m.Affectations.Add(new(2, 8, Adv, NiveauService.ChefDeService));
        m.Exceptions.Add(new(1, 8, "commandes.supprimer", EnPlus: false));
        m.Exceptions.Add(new(1, 8, "factures.creer", EnPlus: true));
        m.Exceptions.Add(new(3, 8, "devis.creer", EnPlus: true));
        return m;
    }

    // Droits résultants publiés (table DRTRES, lue par le serveur MCP) : la même réponse que Peut, pour chaque utilisateur
    // actif sur chacune de ses sociétés ; un utilisateur désactivé n'a aucune ligne
    [Fact]
    public void Les_droits_resultants_publies_suivent_la_regle_de_lecture()
    {
        var s = new SourceDroitsNouvelle(Modele());

        var resultants = s.Resultants(["devis.creer", "commandes.supprimer", "commandes.forcer", "factures.creer"]);

        Assert.Equal(
            new[] { (1, 8, "devis.creer"), (1, 8, "factures.creer"), (1, 9, "devis.creer"), (3, 8, "devis.creer") }.Order(),
            resultants.Order());
        Assert.Empty(s.Resultants([]));
    }

    [Fact]
    public void Chaque_reponse_dit_d_ou_elle_vient()
    {
        var s = new SourceDroitsNouvelle(Modele());

        Assert.Equal((true, "service Commercial (membre)"), s.Expliquer(8, "MARTINA", "devis.creer"));
        Assert.Equal((false, "retiré par exception (le service ADV le donne)"), s.Expliquer(8, "MARTINA", "commandes.supprimer"));
        Assert.Equal((false, "service ADV : à partir de chef de service"), s.Expliquer(8, "MARTINA", "commandes.forcer"));
        Assert.Equal((true, "exception en plus"), s.Expliquer(8, "MARTINA", "factures.creer"));
        Assert.Equal((false, "aucun de ses services ne le donne"), s.Expliquer(9, "MARTINAG", "commandes.supprimer"));
        Assert.Equal((true, "exception en plus"), s.Expliquer(8, "ROUX", "devis.creer"));
        Assert.Equal((false, "accès restreint : droit non donné"), s.Expliquer(8, "ROUX", "factures.creer"));
        Assert.Equal((false, "aucun accès à cette société"), s.Expliquer(9, "ROUX", "devis.creer"));
    }

    // L'explication ne contredit jamais la réponse qui s'applique
    [Fact]
    public void L_explication_donne_la_meme_reponse_que_la_lecture()
    {
        var m = Modele();
        m.Utilisateurs[1] = m.Utilisateurs[1] with { Actif = true };
        var s = new SourceDroitsNouvelle(m);
        foreach (var p in m.Presences)
            foreach (var d in Catalogue)
                Assert.Equal(s.Peut(p.Societe, p.Code, d.Code), s.Expliquer(p.Societe, p.Code, d.Code).Permis);
        foreach (var p in m.Presences) Assert.Equal(s.Portee(p.Societe, p.Code), s.ExpliquerPortee(p.Societe, p.Code).Portee);
    }

    [Fact]
    public void La_portee_dit_d_ou_elle_vient()
    {
        var m = Modele();
        m.Utilisateurs[1] = m.Utilisateurs[1] with { Actif = true };
        var s = new SourceDroitsNouvelle(m);

        // Alice sur la 8 : membre du Commercial (à portefeuille) et de l'ADV (qui ne limite pas) : la plus large l'emporte
        Assert.Equal((Portee.Tout, "membre du service ADV, qui ne limite pas ses membres"), s.ExpliquerPortee(8, "MARTINA"));
        Assert.Equal((Portee.Tout, "réglée sur cette société"), s.ExpliquerPortee(9, "MARTINAG"));
        Assert.Equal((Portee.Tout, "chef de service du service ADV"), s.ExpliquerPortee(8, "PETIT"));
        Assert.Equal((new Portee(true, 7), "accès restreint, avec un représentant"), s.ExpliquerPortee(8, "ROUX"));

        m.Affectations.RemoveAll(a => a.Utilisateur == 1 && a.Service == Adv);
        Assert.Equal((new Portee(true, 12), "membre du service Commercial, service à portefeuille"), new SourceDroitsNouvelle(m).ExpliquerPortee(8, "MARTINA"));
    }

    [Fact]
    public void La_liste_cherche_par_nom_ou_par_code_et_cache_les_desactives()
    {
        var m = Modele();

        Assert.Equal(["Martin Alice", "Roux David"], AdministrationDroitsService.Rechercher(m, "", avecInactifs: false).Select(u => u.Nom));
        Assert.Equal(3, AdministrationDroitsService.Rechercher(m, null, avecInactifs: true).Count);
        Assert.Equal(["Martin Alice"], AdministrationDroitsService.Rechercher(m, "martinag", false).Select(u => u.Nom));   // par un de ses codes
        Assert.Equal(["Roux David"], AdministrationDroitsService.Rechercher(m, " ROUX ", false).Select(u => u.Nom));
        Assert.Empty(AdministrationDroitsService.Rechercher(m, "petit", false));                                           // désactivé

        var alice = AdministrationDroitsService.Rechercher(m, "alice", false).Single();
        Assert.Equal("MARTINA, MARTINAG", alice.Codes);
        Assert.Equal(2, alice.Societes);
        Assert.Equal("ADV, Commercial", alice.Services);
        Assert.Equal(2, alice.Exceptions);
    }

    [Fact]
    public void La_fiche_donne_chaque_societe_avec_ses_droits_resultants()
    {
        var noms = new Dictionary<int, string> { [8] = "HUIT", [9] = "NEUF" };
        var fiche = AdministrationDroitsService.Fiche(Modele(), 1, Catalogue, noms)!;

        Assert.Equal("Martin Alice", fiche.Utilisateur.Nom);
        Assert.Equal([8, 9], fiche.Societes.Select(s => s.Societe));
        var huit = fiche.Societes[0];
        Assert.Equal(("HUIT", "MARTINA", 12), (huit.NomSociete, huit.Code, huit.Representant));
        Assert.Equal(["ADV", "Commercial"], huit.Services.Select(a => a.Nom));
        Assert.Equal([("Commandes : supprimer", false), ("Factures : créer", true)], huit.Exceptions.Select(e => (e.Libelle, e.EnPlus)));
        Assert.Equal(Catalogue.Length, huit.Droits.Count);                                   // tout le catalogue, permis ou non
        Assert.Equal(["Commandes", "Commandes", "Devis", "Facturation"], huit.Droits.Select(d => d.Groupe));
        Assert.Equal(["devis.creer", "factures.creer"], huit.Droits.Where(d => d.Permis).Select(d => d.Code).Order());
        Assert.Equal(["devis.creer"], fiche.Societes[1].Droits.Where(d => d.Permis).Select(d => d.Code));

        Assert.Null(AdministrationDroitsService.Fiche(Modele(), 99, Catalogue, noms));
    }

    // Le service contrôle le droit à chaque appel, avant toute lecture (ici aucune base : une lecture échouerait autrement)
    [Theory]
    [InlineData(false, true)]    // connecté, sans le droit
    [InlineData(true, false)]    // personne de connecté
    public async Task Le_service_refuse_sans_le_droit_d_administration(bool droitDonne, bool connecte)
    {
        var config = new ConfigurationBuilder().Build();
        var droits = NSubstitute.Substitute.For<NetPrint.Noyau.Droits.IDroits>();
        NSubstitute.SubstituteExtensions.Returns(droits.PeutAsync(NetPrint.Noyau.Droits.DroitsNoyau.Utilisateurs, NSubstitute.Arg.Any<CancellationToken>()), droitDonne);
        var courant = NSubstitute.Substitute.For<IUtilisateurCourant>();
        NSubstitute.SubstituteExtensions.Returns(courant.LireAsync(), connecte ? new UtilisateurConnecte("DUPONT", 8, "HUIT", 0) : UtilisateurConnecte.Anonyme);
        var service = new AdministrationDroitsService(new ModeleNouveauDb2(config), null!, null!, droits, courant, null!, null!);

        Assert.False(await service.AutoriseAsync());
        var e = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.RechercherAsync("", false));
        Assert.Equal(AdministrationDroitsService.MessageRefus, e.Message);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.LireAsync(1));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.RechercherServicesAsync(""));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.LireServiceAsync(1));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.PerimetreAsync(default));
        var rien = new ReglageSociete(PorteeReglee.ParDefaut, [], []);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ApercuAsync(1, 8, rien));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.EnregistrerAsync(1, 8, rien, rien));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.RepriseRejouableAsync());
        var aucun = new ReglageService("X", false, []);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.EnregistrerServiceAsync(1, aucun, aucun));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.CreerServiceAsync("X"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.DupliquerServiceAsync(1, aucun, "X"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.SupprimerServiceAsync(1, aucun, []));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.AdministreLeServeurAsync());
        var personne = new IdentiteUtilisateur("X", "", false, "", "");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.EnregistrerIdentiteAsync(1, personne, personne));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.CreerUtilisateurAsync(personne));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.AjouterSocieteAsync(1, 8, "X", null));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.RetirerSocieteAsync(1, 8));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.CopierDroitsAsync(1, 2, "X"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.JournalAsync(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), ""));
    }

    // Un administrateur ne voit que les sociétés qu'il administre (David, 08/12/2026)
    [Fact]
    public void L_administrateur_d_une_societe_ne_voit_que_cette_societe()
    {
        var m = Modele();
        m.Utilisateurs.Add(new(4, "Blanc Emma"));
        m.Presences.Add(new(4, 9, "BLANC", null));
        m.Exceptions.Add(new(1, 9, "factures.creer", EnPlus: true));
        var noms = new Dictionary<int, string> { [8] = "HUIT", [9] = "NEUF" };
        HashSet<int> neuf = [9], huit = [8];

        // Liste : seulement qui est présent sur la 9, avec ce qu'il y a sur la 9
        var liste = AdministrationDroitsService.Rechercher(m, "", avecInactifs: true, neuf);
        Assert.Equal(["Blanc Emma", "Martin Alice"], liste.Select(u => u.Nom));
        var alice = liste[1];
        Assert.Equal(("MARTINAG", 1, "Commercial", 1), (alice.Codes, alice.Societes, alice.Services, alice.Exceptions));
        Assert.Empty(AdministrationDroitsService.Rechercher(m, "martina ", true, huit).Where(u => u.Codes.Contains("MARTINAG")));
        Assert.Empty(AdministrationDroitsService.Rechercher(m, "MARTINAG", true, huit));          // un code d'une autre société ne se cherche pas
        Assert.DoesNotContain("Blanc Emma", AdministrationDroitsService.Rechercher(m, "", true, huit).Select(u => u.Nom));

        // Fiche : la 9 seule ; qui n'est sur aucune de ses sociétés est introuvable
        var fiche = AdministrationDroitsService.Fiche(m, 1, Catalogue, noms, neuf)!;
        Assert.Equal([9], fiche.Societes.Select(s => s.Societe));
        Assert.Null(AdministrationDroitsService.Fiche(m, 3, Catalogue, noms, neuf));
        Assert.NotNull(AdministrationDroitsService.Fiche(m, 3, Catalogue, noms, huit));

        // Tout le serveur (null) : tout le monde, même sans aucune société
        m.Utilisateurs.Add(new(5, "Noir Paul"));
        Assert.Contains("Noir Paul", AdministrationDroitsService.Rechercher(m, "", true).Select(u => u.Nom));
        Assert.DoesNotContain("Noir Paul", AdministrationDroitsService.Rechercher(m, "", true, new HashSet<int> { 8, 9 }).Select(u => u.Nom));
        Assert.Empty(AdministrationDroitsService.Fiche(m, 5, Catalogue, noms)!.Societes);
        Assert.Null(AdministrationDroitsService.Fiche(m, 5, Catalogue, noms, huit));
    }

    // Sociétés administrées : la sienne (sans la redemander), plus celles où il a accès et où la source lui donne le droit
    // d'administration ; les méthodes publiques filtrent bien sur ce périmètre
    [Fact]
    public async Task Le_perimetre_est_celui_des_societes_ou_il_a_acces_et_le_droit()
    {
        var u = new UtilisateurConnecte("DUPONT", 8, "HUIT", 0);
        var droits = NSubstitute.Substitute.For<NetPrint.Noyau.Droits.IDroits>();
        NSubstitute.SubstituteExtensions.Returns(droits.PeutAsync(NetPrint.Noyau.Droits.DroitsNoyau.Utilisateurs, NSubstitute.Arg.Any<CancellationToken>()), true);
        var courant = NSubstitute.Substitute.For<IUtilisateurCourant>();
        NSubstitute.SubstituteExtensions.Returns(courant.LireAsync(), u);
        var liste = new List<(int, string)> { (8, "HUIT"), (9, "NEUF"), (25, "VINGT-CINQ"), (31, "TRENTE ET UN") };
        var societes = NSubstitute.Substitute.For<NetPrint.Noyau.Societes.ISocietes>();
        NSubstitute.SubstituteExtensions.Returns(societes.ListerAsync(NSubstitute.Arg.Any<CancellationToken>()), _ => liste);
        var interdites = new HashSet<int> { 31 };                                                // STE0031 interdit
        var acces = NSubstitute.Substitute.For<NetPrint.Noyau.Societes.IDroitsSocietes>();
        NSubstitute.SubstituteExtensions.Returns(acces.ProfilAutoriseAsync(NSubstitute.Arg.Any<int>(), "DUPONT", NSubstitute.Arg.Any<CancellationToken>()),
            appel => !interdites.Contains(appel.Arg<int>()));
        var sansDroit = new HashSet<int> { 8, 25 };                                              // la 8 n'est jamais demandée à la source
        var source = NSubstitute.Substitute.For<NetPrint.Noyau.Droits.ISourceDroits>();
        NSubstitute.SubstituteExtensions.Returns(
            source.PeutAsync(NSubstitute.Arg.Any<UtilisateurConnecte>(), NSubstitute.Arg.Any<Droit>(), NSubstitute.Arg.Any<CancellationToken>()),
            appel => appel.Arg<Droit>().Code == NetPrint.Noyau.Droits.DroitsNoyau.Utilisateurs && !sansDroit.Contains(appel.Arg<UtilisateurConnecte>().Societe));
        var catalogue = new NetPrint.Noyau.Droits.CatalogueDroits([]);
        var service = new AdministrationDroitsService(new ModeleNouveauDb2(new ConfigurationBuilder().Build()), catalogue, societes, droits, courant, source, acces);

        var perimetre = await service.PerimetreAsync(default);
        Assert.Equal([8, 9], perimetre.Societes!.Order());
        Assert.Equal("Vous administrez les sociétés 8 · HUIT, 9 · NEUF.", AdministrationDroitsService.Lisible(perimetre));

        // Aucune société listée (mode démo sans base) : la sienne seulement, jamais « tout le serveur »
        liste = [];
        Assert.Equal([8], (await service.PerimetreAsync(default)).Societes!);

        liste = [(8, "HUIT"), (9, "NEUF"), (31, "TRENTE ET UN")];
        interdites.Clear();
        perimetre = await service.PerimetreAsync(default);
        Assert.Null(perimetre.Societes);
        Assert.Equal("Vous administrez toutes les sociétés du serveur.", AdministrationDroitsService.Lisible(perimetre));
    }

    [Fact]
    public void La_liste_des_services_compte_droits_et_membres()
    {
        var m = Modele();
        m.DroitsDeService.Add(new(Adv, "droit.retire"));                 // plus au catalogue : pas compté

        var liste = AdministrationDroitsService.Services(m, "", Catalogue);
        Assert.Equal(["ADV", "Commercial"], liste.Select(s => s.Nom));
        Assert.Equal((2, 2, false), (liste[0].Droits, liste[0].Membres, liste[0].MembresLimites));
        Assert.Equal((1, 1, true), (liste[1].Droits, liste[1].Membres, liste[1].MembresLimites));   // Alice sur la 8 et la 9 : un membre
        Assert.Equal(["Commercial"], AdministrationDroitsService.Services(m, " comm ", Catalogue).Select(s => s.Nom));
        // Administrateur de la 9 seule : l'ADV n'y a aucun membre, mais le service reste listé (commun au serveur)
        Assert.Equal([0, 1], AdministrationDroitsService.Services(m, "", Catalogue, new HashSet<int> { 9 }).Select(s => s.Membres));
    }

    [Fact]
    public void La_fiche_d_un_service_donne_ses_droits_par_niveau_et_ses_membres()
    {
        var m = Modele();
        m.DroitsDeService.Add(new(Adv, "droit.retire"));
        var fiche = AdministrationDroitsService.FicheDuService(m, Adv, Catalogue)!;

        Assert.Equal("ADV", fiche.Service.Nom);
        Assert.Equal(Catalogue.Length, fiche.Droits.Count);              // tout le catalogue, donné ou non
        Assert.Equal(["droit.retire"], fiche.DroitsInconnus);
        var supprimer = fiche.Droits.Single(d => d.Code == "commandes.supprimer");
        Assert.True(supprimer.DonneA(NiveauService.Membre));
        Assert.True(supprimer.HeriteA(NiveauService.ChefDeService) && supprimer.HeriteA(NiveauService.Direction));
        var forcer = fiche.Droits.Single(d => d.Code == "commandes.forcer");
        Assert.False(forcer.DonneA(NiveauService.Membre) || forcer.HeriteA(NiveauService.Membre));
        Assert.True(forcer.DonneA(NiveauService.ChefDeService) && forcer.HeriteA(NiveauService.Direction));
        var devis = fiche.Droits.Single(d => d.Code == "devis.creer");
        Assert.Null(devis.Niveau);
        Assert.False(devis.DonneA(NiveauService.Direction) || devis.HeriteA(NiveauService.Direction));

        Assert.Equal([("Martin Alice", true, NiveauService.Membre, "8", "MARTINA", 1, 1), ("Petit Bruno", false, NiveauService.ChefDeService, "8", "PETIT", 0, 0)],
            fiche.Membres.Select(x => (x.Nom, x.Actif, x.Niveau, x.Societes, x.Codes, x.EnPlus, x.EnMoins)));

        // Commercial : Alice membre sur la 8 et la 9, une seule ligne
        var commercial = AdministrationDroitsService.FicheDuService(m, Commercial, Catalogue)!;
        Assert.Equal(("8, 9", "MARTINA, MARTINAG"), (commercial.Membres.Single().Societes, commercial.Membres.Single().Codes));
        // … et pour l'administrateur de la 9 seule, la 9 seulement ; l'ADV n'a plus de membre à lui montrer
        HashSet<int> neuf = [9];
        Assert.Equal(("9", "MARTINAG", 0, 0), AdministrationDroitsService.FicheDuService(m, Commercial, Catalogue, neuf)!.Membres.Select(x => (x.Societes, x.Codes, x.EnPlus, x.EnMoins)).Single());
        Assert.Empty(AdministrationDroitsService.FicheDuService(m, Adv, Catalogue, neuf)!.Membres);

        Assert.Null(AdministrationDroitsService.FicheDuService(m, 99, Catalogue));
    }

    // Le seuil le plus bas parmi ses services est celui qu'on lui annonce
    [Fact]
    public void Un_droit_donne_plus_haut_par_deux_services_annonce_le_seuil_le_plus_bas()
    {
        var m = Modele();
        m.Utilisateurs[1] = m.Utilisateurs[1] with { Actif = true };
        m.DroitsDeService.Add(new(Commercial, "commandes.forcer", NiveauService.Direction));
        m.Exceptions.Add(new(1, 9, "devis.creer", EnPlus: true));
        var s = new SourceDroitsNouvelle(m);

        Assert.Equal((false, "service ADV : à partir de chef de service"), s.Expliquer(8, "MARTINA", "commandes.forcer"));
        Assert.Equal((true, "exception en plus (le service Commercial le donne déjà)"), s.Expliquer(9, "MARTINAG", "devis.creer"));
        Assert.Equal((true, "service ADV (chef de service)"), s.Expliquer(8, "PETIT", "commandes.forcer"));
    }
    // Un utilisateur désactivé n'a plus aucun droit ; sa fiche montre ceux qu'il retrouverait
    [Fact]
    public void La_fiche_d_un_utilisateur_desactive_montre_ce_qu_il_aurait()
    {
        var fiche = AdministrationDroitsService.Fiche(Modele(), 2, Catalogue, new Dictionary<int, string>())!;

        Assert.False(fiche.Utilisateur.Actif);
        Assert.Equal(["commandes.forcer", "commandes.supprimer"], fiche.Societes.Single().Droits.Where(d => d.Permis).Select(d => d.Code).Order());
        Assert.False(new SourceDroitsNouvelle(Modele()).Peut(8, "PETIT", "commandes.supprimer"));
    }

    // ------------------------------------------------------------------
    // Modifications : régler ce qu'un utilisateur est sur une société
    // ------------------------------------------------------------------
    private static ReglageSociete Reglage(ModeleNouveau m, int utilisateur, int societe) => new(
        m.Presences.Single(p => p.Utilisateur == utilisateur && p.Societe == societe).Portee,
        [.. m.Affectations.Where(a => a.Utilisateur == utilisateur && a.Societe == societe).Select(a => new ServiceRegle(a.Service, a.Niveau))],
        [.. m.Exceptions.Where(e => e.Utilisateur == utilisateur && e.Societe == societe).Select(e => new ExceptionReglee(e.Droit, e.EnPlus))]);

    [Fact]
    public void Un_reglage_identique_ne_change_rien()
    {
        var m = Modele();
        var (apres, changements) = AdministrationDroitsService.Appliquer(m, 1, 8, Reglage(m, 1, 8), Catalogue);

        Assert.Empty(changements);
        Assert.Equal(m.Affectations.Order(Comparer<Affectation>.Create((a, b) => (a.Utilisateur, a.Societe, a.Service).CompareTo((b.Utilisateur, b.Societe, b.Service)))),
            apres.Affectations.Order(Comparer<Affectation>.Create((a, b) => (a.Utilisateur, a.Societe, a.Service).CompareTo((b.Utilisateur, b.Societe, b.Service)))));
    }

    [Fact]
    public void Un_reglage_donne_les_changements_et_le_modele_obtenu()
    {
        var m = Modele();
        // Alice sur la 8 : portée réglée, ADV retiré, Commercial chef de service, exception en moins retirée, en plus inversée, une ajoutée
        var voulu = new ReglageSociete(PorteeReglee.MesDossiers, [new(Commercial, NiveauService.ChefDeService)],
            [new("factures.creer", false), new("commandes.forcer", true)]);
        var (apres, changements) = AdministrationDroitsService.Appliquer(m, 1, 8, voulu, Catalogue);

        Assert.Equal(
        [
            ("Portée des données", "par défaut", "ses dossiers"),
            ("Service ADV", "membre", ""),
            ("Service Commercial", "membre", "chef de service"),
            ("Exception Commandes : supprimer (commandes.supprimer)", "en moins", ""),
            ("Exception Factures : créer (factures.creer)", "en plus", "en moins"),
            ("Exception Encours : forcer (commandes.forcer)", "", "en plus"),
        ], changements.Select(c => (c.Sujet, c.Avant, c.Apres)));
        Assert.IsType<ChangementDroits.ServiceRetire>(changements[1]);
        Assert.Equal((Commercial, NiveauService.ChefDeService), changements.OfType<ChangementDroits.NiveauChange>().Select(c => (c.Service, c.Niveau)).Single());

        var s = new SourceDroitsNouvelle(apres);
        Assert.True(s.Peut(8, "MARTINA", "commandes.forcer"));
        Assert.False(s.Peut(8, "MARTINA", "factures.creer"));
        Assert.False(s.Peut(8, "MARTINA", "commandes.supprimer"));          // plus à l'ADV
        Assert.Equal(new Portee(true, 12), s.Portee(8, "MARTINA"));         // réglée, bien que chef de service
        // Le reste n'a pas bougé : sa société 9, les autres utilisateurs, et le modèle lu
        Assert.Equal(Reglage(m, 1, 9), Reglage(apres, 1, 9), ReglagesEgaux);
        Assert.Equal(Reglage(m, 3, 8), Reglage(apres, 3, 8), ReglagesEgaux);
        Assert.Equal(2, m.Affectations.Count(a => a.Utilisateur == 1 && a.Societe == 8));
    }

    private static bool ReglagesEgaux(ReglageSociete a, ReglageSociete b) =>
        a.Portee == b.Portee && a.Services.SequenceEqual(b.Services) && a.Exceptions.SequenceEqual(b.Exceptions);

    [Fact]
    public void Un_reglage_impossible_est_refuse()
    {
        var m = Modele();
        var rien = new ReglageSociete(PorteeReglee.ParDefaut, [], []);
        string Refus(int utilisateur, int societe, ReglageSociete voulu) =>
            Assert.Throws<NetPrint.Socle.RegleMetierException>(() => AdministrationDroitsService.Appliquer(m, utilisateur, societe, voulu, Catalogue)).Message;

        Assert.Contains("n'est pas présent sur la société 9", Refus(3, 9, rien));
        Assert.Contains("n'existe plus", Refus(1, 8, rien with { Services = [new(99, NiveauService.Membre)] }));
        Assert.Contains("deux fois", Refus(1, 8, rien with { Services = [new(Adv, NiveauService.Membre), new(Adv, NiveauService.Direction)] }));
        Assert.Contains("Niveau inconnu", Refus(1, 8, rien with { Services = [new(Adv, (NiveauService)7)] }));
        Assert.Contains("Portée inconnue", Refus(1, 8, rien with { Portee = (PorteeReglee)9 }));
        Assert.Contains("une seule par droit", Refus(1, 8, rien with { Exceptions = [new("devis.creer", true), new("devis.creer", false)] }));
        Assert.Contains("n'existe pas", Refus(1, 8, rien with { Exceptions = [new("droit.invente", true)] }));

        // Une exception ancienne sur un droit disparu du catalogue peut rester telle quelle, ou partir
        m.Exceptions.Add(new(3, 8, "droit.retire", EnPlus: true));
        Assert.Empty(AdministrationDroitsService.Appliquer(m, 3, 8, Reglage(m, 3, 8), Catalogue).Changements);
        Assert.Equal(2, AdministrationDroitsService.Appliquer(m, 3, 8, rien, Catalogue).Changements.Count);
    }

    // Le réglage qu'un autre administrateur a changé depuis la lecture n'est pas écrasé
    [Fact]
    public void Un_reglage_change_depuis_la_lecture_est_refuse()
    {
        var m = Modele();
        var lu = Reglage(m, 1, 8);
        AdministrationDroitsService.ExigerInchange(m, 1, 8, lu);
        AdministrationDroitsService.ExigerInchange(m, 1, 8, lu with { Services = [.. lu.Services.Reverse()], Exceptions = [.. lu.Exceptions.Reverse()] });   // l'ordre ne compte pas

        string Refus(ModeleNouveau modele, int societe = 8) =>
            Assert.Throws<NetPrint.Socle.RegleMetierException>(() => AdministrationDroitsService.ExigerInchange(modele, 1, societe, lu)).Message;
        var autre = Modele();
        autre.Exceptions.Add(new(1, 8, "devis.creer", EnPlus: true));                      // une exception ajoutée par quelqu'un d'autre
        Assert.Equal(AdministrationDroitsService.MessageConcurrence, Refus(autre));
        autre = Modele();
        autre.Affectations[1] = autre.Affectations[1] with { Niveau = NiveauService.Direction };
        Refus(autre);
        autre = Modele();
        autre.Affectations.RemoveAll(a => a.Utilisateur == 1 && a.Societe == 8 && a.Service == Adv);
        Refus(autre);
        autre = Modele();
        autre.Presences[0] = autre.Presences[0] with { Portee = PorteeReglee.MesDossiers };
        Refus(autre);
        autre = Modele();
        autre.Presences.RemoveAll(p => p.Utilisateur == 1 && p.Societe == 8);              // retiré de la société
        Refus(autre);
        Refus(m, societe: 9);
    }

    // Personne ne se retire son droit d'administration ; le dernier administrateur d'une société le reste
    [Fact]
    public void Le_droit_d_administration_ne_se_perd_pas_par_megarde()
    {
        const string admin = NetPrint.Noyau.Droits.DroitsNoyau.Utilisateurs;
        Droit[] catalogue = [.. Catalogue, new(admin, "Administrer", "Administration", new TraductionAncienne.ToujoursPermis())];
        var m = Modele();
        m.Exceptions.Add(new(1, 8, admin, EnPlus: true));     // Alice et David administrent la 8
        m.Exceptions.Add(new(3, 8, admin, EnPlus: true));
        var sansAdmin = Reglage(m, 1, 8) with { Exceptions = [.. Reglage(m, 1, 8).Exceptions.Where(e => e.Droit != admin)] };
        string? Refus(ModeleNouveau modele, int utilisateur, ReglageSociete voulu, string monCode)
        {
            var (apres, _) = AdministrationDroitsService.Appliquer(modele, utilisateur, 8, voulu, catalogue);
            return Record.Exception(() => AdministrationDroitsService.ControlerAdministration(modele, apres, 8, utilisateur, 8, monCode))?.Message;
        }

        Assert.Equal("Vous ne pouvez pas vous retirer votre propre droit d'administration.", Refus(m, 1, sansAdmin, "martina "));
        Assert.Null(Refus(m, 1, sansAdmin, "ROUX"));                                       // David le retire à Alice : il reste David
        Assert.Null(Refus(m, 1, Reglage(m, 1, 8) with { Portee = PorteeReglee.MesDossiers }, "MARTINA"));   // elle se règle autre chose

        m.Exceptions.RemoveAll(e => e.Utilisateur == 3 && e.Droit == admin);               // Alice seule administratrice de la 8
        Assert.Equal("Ce réglage retirerait son droit au dernier administrateur de la société 8.", Refus(m, 1, sansAdmin, "AUTRE"));
        // Un administrateur désactivé ne compte pas : le retirer à Bruno (désactivé) ne retire rien à personne
        m.Exceptions.Add(new(2, 8, admin, EnPlus: true));
        Assert.Null(Refus(m, 2, Reglage(m, 2, 8) with { Exceptions = [] }, "MARTINA"));
        // Bruno, désactivé dans le nouveau modèle mais connecté (position Ancien), reste « moi » : s'il était actif il ne
        // pourrait pas se le retirer ; désactivé, il ne perd rien (il n'a déjà plus le droit) et le contrôle laisse passer
        Assert.Null(Refus(m, 2, Reglage(m, 2, 8) with { Exceptions = [] }, "PETIT"));
        m.Utilisateurs[1] = m.Utilisateurs[1] with { Actif = true };
        Assert.Equal("Vous ne pouvez pas vous retirer votre propre droit d'administration.", Refus(m, 2, Reglage(m, 2, 8) with { Exceptions = [] }, "PETIT"));
    }

    // Hors de ses sociétés, un administrateur ne règle rien, et ne voit pas l'aperçu
    [Fact]
    public async Task Le_reglage_est_refuse_hors_des_societes_administrees()
    {
        var droits = NSubstitute.Substitute.For<NetPrint.Noyau.Droits.IDroits>();
        NSubstitute.SubstituteExtensions.Returns(droits.PeutAsync(NetPrint.Noyau.Droits.DroitsNoyau.Utilisateurs, NSubstitute.Arg.Any<CancellationToken>()), true);
        var courant = NSubstitute.Substitute.For<IUtilisateurCourant>();
        NSubstitute.SubstituteExtensions.Returns(courant.LireAsync(), new UtilisateurConnecte("DUPONT", 8, "HUIT", 0));
        var societes = NSubstitute.Substitute.For<NetPrint.Noyau.Societes.ISocietes>();
        NSubstitute.SubstituteExtensions.Returns(societes.ListerAsync(NSubstitute.Arg.Any<CancellationToken>()), new List<(int, string)> { (8, "HUIT"), (9, "NEUF") });
        var acces = NSubstitute.Substitute.For<NetPrint.Noyau.Societes.IDroitsSocietes>();   // aucune autre société ne lui est ouverte
        var source = NSubstitute.Substitute.For<NetPrint.Noyau.Droits.ISourceDroits>();
        var service = new AdministrationDroitsService(new ModeleNouveauDb2(new ConfigurationBuilder().Build()), new NetPrint.Noyau.Droits.CatalogueDroits([]),
            societes, droits, courant, source, acces);
        var rien = new ReglageSociete(PorteeReglee.ParDefaut, [], []);

        // Refus avant toute lecture des tables (ici aucune base : une lecture échouerait autrement)
        var e = await Assert.ThrowsAsync<NetPrint.Socle.AccesRefuseException>(() => service.EnregistrerAsync(1, 9, rien, rien));
        Assert.Equal("Vous n'administrez pas la société 9.", e.Message);
        await Assert.ThrowsAsync<NetPrint.Socle.AccesRefuseException>(() => service.ApercuAsync(1, 9, rien));
    }

    // ------------------------------------------------------------------
    // Modifications d'un service
    // ------------------------------------------------------------------
    private static ReglageService ReglageService(ModeleNouveau m, int service) =>
        AdministrationDroitsService.ReglageDuService(m, m.Services.Single(s => s.Id == service), Catalogue);

    [Fact]
    public void Le_reglage_d_un_service_donne_les_changements_et_le_modele_obtenu()
    {
        var m = Modele();
        m.DroitsDeService.Add(new(Adv, "droit.retire"));                 // disparu du catalogue : ni lu, ni touché
        var lu = ReglageService(m, Adv);
        Assert.Equal([new("commandes.forcer", NiveauService.ChefDeService), new("commandes.supprimer", NiveauService.Membre)], lu.Droits);
        Assert.Empty(AdministrationDroitsService.AppliquerService(m, Adv, lu, Catalogue).Changements);

        // Renommé, à portefeuille, « forcer » donné dès membre, « supprimer » retiré, « factures » donné à la direction
        var voulu = new ReglageService(" Administration des ventes ", true,
            [new("commandes.forcer", NiveauService.Membre), new("factures.creer", NiveauService.Direction)]);
        var (apres, changements) = AdministrationDroitsService.AppliquerService(m, Adv, voulu, Catalogue);

        Assert.Equal(
        [
            ("Nom du service", "ADV", "Administration des ventes"),
            ("Membres limités à leurs dossiers", "non", "oui"),
            ("Droit Commandes : supprimer (commandes.supprimer)", "à partir de membre", ""),
            ("Droit Encours : forcer (commandes.forcer)", "à partir de chef de service", "à partir de membre"),
            ("Droit Factures : créer (factures.creer)", "", "à partir de direction"),
        ], changements.Select(c => (c.Sujet, c.Avant, c.Apres)));
        var s = new SourceDroitsNouvelle(apres);
        Assert.Equal("Administration des ventes", apres.Services.Single(x => x.Id == Adv).Nom);
        Assert.Contains(new DroitDeService(Adv, "droit.retire"), apres.DroitsDeService);
        Assert.Single(apres.DroitsDeService, d => d.Service == Commercial);                 // l'autre service n'a pas bougé
        Assert.Equal(lu.Droits, ReglageService(m, Adv).Droits);                             // ni le modèle lu
        // Les membres suivent : Alice (membre ADV sur la 8, exception en moins sur supprimer) peut maintenant forcer
        Assert.True(s.Peut(8, "MARTINA", "commandes.forcer"));
        AdministrationDroitsService.ExigerServiceInchange(m, Adv, lu, Catalogue);
        Assert.Equal(AdministrationDroitsService.MessageConcurrence,
            Assert.Throws<NetPrint.Socle.RegleMetierException>(() => AdministrationDroitsService.ExigerServiceInchange(apres, Adv, lu, Catalogue)).Message);
    }

    [Fact]
    public void Un_reglage_de_service_impossible_est_refuse()
    {
        var m = Modele();
        var lu = ReglageService(m, Adv);
        string Refus(int service, ReglageService voulu) =>
            Assert.Throws<NetPrint.Socle.RegleMetierException>(() => AdministrationDroitsService.AppliquerService(m, service, voulu, Catalogue)).Message;

        Assert.Contains("n'existe plus", Refus(99, lu));
        Assert.Contains("obligatoire", Refus(Adv, lu with { Nom = "  " }));
        Assert.Contains("60 caractères", Refus(Adv, lu with { Nom = new string('x', 61) }));
        Assert.Contains("s'appelle déjà « commercial »", Refus(Adv, lu with { Nom = "commercial" }));
        Assert.Contains("n'existe pas", Refus(Adv, lu with { Droits = [new("droit.invente", NiveauService.Membre)] }));
        Assert.Contains("Niveau inconnu", Refus(Adv, lu with { Droits = [new("devis.creer", (NiveauService)4)] }));
        Assert.Contains("deux fois", Refus(Adv, lu with { Droits = [new("devis.creer", NiveauService.Membre), new("devis.creer", NiveauService.Direction)] }));
        // Changer la casse de son propre nom : permis, un seul changement
        Assert.Equal(("ADV", "adv"), AdministrationDroitsService.AppliquerService(m, Adv, lu with { Nom = "adv" }, Catalogue).Changements
            .Select(c => (c.Avant, c.Apres)).Single());
        // Deux services au même nom (repris tels quels) : les droits de l'un se règlent quand même, seul le renommage est jugé
        m.Services.Add(new(3, "adv"));
        Assert.Single(AdministrationDroitsService.AppliquerService(m, Adv, lu with { Droits = [] }, Catalogue).Changements.OfType<ChangementDroits.DroitRetire>().Take(1));
    }

    // Les droits d'un service touchent toutes les sociétés : je n'y perds pas mon droit d'administration, et aucune société
    // ne perd son dernier administrateur
    [Fact]
    public void Un_service_ne_retire_pas_l_administration_par_megarde()
    {
        const string admin = NetPrint.Noyau.Droits.DroitsNoyau.Utilisateurs;
        Droit[] catalogue = [.. Catalogue, new(admin, "Administrer", "Administration", new TraductionAncienne.ToujoursPermis())];
        var m = Modele();
        m.DroitsDeService.Add(new(Commercial, admin));                   // Alice administre la 8 et la 9 par le Commercial
        m.Exceptions.Add(new(3, 8, admin, EnPlus: true));               // David aussi la 8, par exception
        var s = m.Services.Single(x => x.Id == Commercial);
        var lu = AdministrationDroitsService.ReglageDuService(m, s, catalogue);
        var sansAdmin = lu with { Droits = [.. lu.Droits.Where(d => d.Droit != admin)] };
        string? Refus(ReglageService voulu, string monCode, int maSociete = 8)
        {
            var (apres, _) = AdministrationDroitsService.AppliquerService(m, Commercial, voulu, catalogue);
            return Record.Exception(() => AdministrationDroitsService.ControlerAdministrationPartout(m, apres, maSociete, monCode))?.Message;
        }

        Assert.Equal("Vous ne pouvez pas vous retirer votre propre droit d'administration.", Refus(sansAdmin, "MARTINA"));
        Assert.Equal("Vous ne pouvez pas vous retirer votre propre droit d'administration.", Refus(sansAdmin, "MARTINAG", 9));
        // David le retire au Commercial : la 8 garde David, mais la 9 n'aurait plus personne
        Assert.Equal("Ce réglage retirerait son droit au dernier administrateur de la société 9.", Refus(sansAdmin, "ROUX"));
        // Le remonter à « chef de service » le retire aussi à Alice, simple membre
        Assert.NotNull(Refus(lu with { Droits = [.. sansAdmin.Droits, new(admin, NiveauService.ChefDeService)] }, "ROUX"));
        m.Exceptions.Add(new(1, 9, admin, EnPlus: true));               // Alice l'a aussi par exception sur la 9 : plus rien à craindre
        Assert.Null(Refus(sansAdmin, "ROUX"));
        Assert.Null(Refus(lu with { Nom = "Commerce" }, "MARTINA"));     // un autre réglage ne gêne pas
    }

    // La copie d'un service : mêmes droits du catalogue, même option, aucun membre ; son nom est contrôlé comme une création
    [Fact]
    public void Un_service_se_duplique_avec_ses_droits_sans_ses_membres()
    {
        var m = Modele();
        m.DroitsDeService.Add(new(Adv, "droit.retire"));                 // plus au catalogue : pas copié

        var copie = AdministrationDroitsService.Dupliquer(m, Adv, "  ADV export ", Catalogue);
        Assert.Equal(("ADV export", false), (copie.Nom, copie.MembresLimites));
        Assert.Equal([new DroitRegle("commandes.forcer", NiveauService.ChefDeService), new DroitRegle("commandes.supprimer", NiveauService.Membre)], copie.Droits);
        Assert.Equal("ADV export, copie de ADV ; droits : commandes.forcer (chef de service), commandes.supprimer (membre)", copie.Trace);
        Assert.Contains("membres limités à leurs dossiers", AdministrationDroitsService.Dupliquer(m, Commercial, "Commerce", Catalogue).Trace);
        Assert.True(AdministrationDroitsService.Dupliquer(m, Commercial, "Commerce", Catalogue).MembresLimites);

        string Refus(int service, string nom) =>
            Assert.Throws<NetPrint.Socle.RegleMetierException>(() => AdministrationDroitsService.Dupliquer(m, service, nom, Catalogue)).Message;
        Assert.Equal("Un service s'appelle déjà « adv ».", Refus(Adv, "adv"));
        Assert.Equal("Le nom du service est obligatoire.", Refus(Adv, " "));
        Assert.Equal("Ce service n'existe plus : relancez la recherche.", Refus(99, "Neuf"));
    }

    // Supprimer un service retire ses droits à ses membres, sur toutes les sociétés : même garde-fou que son réglage
    [Fact]
    public void Un_service_supprime_part_avec_ses_droits_et_ses_membres_sans_couper_l_administration()
    {
        const string admin = NetPrint.Noyau.Droits.DroitsNoyau.Utilisateurs;
        var m = Modele();
        m.Affectations.Add(new(3, 8, Adv));                              // David, actif, membre de l'ADV : le témoin
        Assert.True(new SourceDroitsNouvelle(m).Peut(8, "ROUX", "commandes.supprimer"));
        var apres = AdministrationDroitsService.SansService(m, Adv);
        Assert.Empty(apres.Erreurs());
        Assert.Equal([Commercial], apres.Services.Select(s => s.Id));
        Assert.DoesNotContain(apres.DroitsDeService, d => d.Service == Adv);
        Assert.DoesNotContain(apres.Affectations, a => a.Service == Adv);
        Assert.Equal(5, m.Affectations.Count);                           // le modèle lu n'est pas touché
        Assert.False(new SourceDroitsNouvelle(apres).Peut(8, "ROUX", "commandes.supprimer"));
        Assert.True(new SourceDroitsNouvelle(apres).Peut(8, "ROUX", "devis.creer"));   // son exception reste

        // Les membres annoncés par la confirmation : les mêmes personnes, sociétés et niveaux, pas seulement le même nombre
        var lues = m.Affectations.Where(a => a.Service == Adv).ToList();
        AdministrationDroitsService.ExigerMembresInchanges(m, Adv, lues);
        AdministrationDroitsService.ExigerMembresInchanges(m, Adv, [.. lues.AsEnumerable().Reverse()]);
        string Change(Action<ModeleNouveau> entreTemps)
        {
            var autre = m.Copier();
            entreTemps(autre);
            return Assert.Throws<NetPrint.Socle.RegleMetierException>(() => AdministrationDroitsService.ExigerMembresInchanges(autre, Adv, lues)).Message;
        }
        Assert.Equal(AdministrationDroitsService.MessageConcurrence, Change(x => x.Affectations.Add(new(1, 9, Adv))));
        Assert.Equal(AdministrationDroitsService.MessageConcurrence, Change(x =>
        {
            x.Affectations.Remove(new(3, 8, Adv));                       // un membre retiré, un autre ajouté : même nombre
            x.Affectations.Add(new(1, 9, Adv));
        }));
        Assert.Equal(AdministrationDroitsService.MessageConcurrence, Change(x =>
        {
            x.Affectations.Remove(new(3, 8, Adv));                       // même membre, autre niveau
            x.Affectations.Add(new(3, 8, Adv, NiveauService.Direction));
        }));

        m.DroitsDeService.Add(new(Commercial, admin));                   // Alice administre la 8 et la 9 par le Commercial
        m.Exceptions.Add(new(3, 8, admin, EnPlus: true));               // David aussi la 8, par exception
        string? Refus(int service, string monCode, int? cible = null) =>
            Record.Exception(() => AdministrationDroitsService.ControlerAdministrationPartout(m, AdministrationDroitsService.SansService(m, service, cible), 8, monCode))?.Message;
        Assert.Equal("Vous ne pouvez pas vous retirer votre propre droit d'administration.", Refus(Commercial, "MARTINA"));
        Assert.Equal("Ce réglage retirerait son droit au dernier administrateur de la société 9.", Refus(Commercial, "ROUX"));
        Assert.Null(Refus(Adv, "ROUX"));                                 // l'ADV ne donne pas l'administration
        // Réaffectés à un service qui ne donne pas l'administration, ses membres la perdent tout autant
        Assert.Equal("Ce réglage retirerait son droit au dernier administrateur de la société 9.", Refus(Commercial, "ROUX", Adv));
        m.DroitsDeService.Add(new(Adv, admin));                          // l'ADV la donne aussi : réaffectés, ils la gardent
        Assert.Null(Refus(Commercial, "ROUX", Adv));
        Assert.Null(Refus(Commercial, "MARTINA", Adv));
    }

    // David, 09/12/2026 : à la suppression, on propose de réaffecter les membres à un autre service
    [Fact]
    public void Les_membres_d_un_service_supprime_se_reaffectent_a_un_autre()
    {
        var m = Modele();                                                // Commercial : Alice sur la 8 et la 9 ; ADV : Alice sur la 8, Bruno (chef) sur la 8
        m.Affectations.Add(new(3, 8, Commercial, NiveauService.Direction));   // David, direction du Commercial sur la 8
        m.Affectations.Add(new(3, 8, Adv));                              // et simple membre de l'ADV

        // Sans réaffectation : chaque affectation est retirée
        Assert.All(AdministrationDroitsService.Deplacer(m, Commercial, null), d => Assert.Equal((null, null), (d.Existant, d.Final)));

        var deplacees = AdministrationDroitsService.Deplacer(m, Commercial, Adv);
        Assert.Equal(
        [
            new AffectationDeplacee(new(1, 8, Commercial), NiveauService.Membre, NiveauService.Membre),             // déjà à l'ADV, même niveau
            new AffectationDeplacee(new(1, 9, Commercial), null, NiveauService.Membre),                             // pas encore à l'ADV sur la 9
            new AffectationDeplacee(new(3, 8, Commercial, NiveauService.Direction), NiveauService.Membre, NiveauService.Direction),   // il y monte
        ], deplacees);

        var apres = AdministrationDroitsService.SansService(m, Commercial, Adv);
        Assert.Empty(apres.Erreurs());
        Assert.Equal([Adv], apres.Services.Select(s => s.Id));
        Assert.Equal(
            [(1, 8, NiveauService.Membre), (1, 9, NiveauService.Membre), (2, 8, NiveauService.ChefDeService), (3, 8, NiveauService.Direction)],
            apres.Affectations.Select(a => (a.Utilisateur, a.Societe, a.Niveau)).Order());
        Assert.All(apres.Affectations, a => Assert.Equal(Adv, a.Service));
        var source = new SourceDroitsNouvelle(apres);
        Assert.True(source.Peut(9, "MARTINAG", "commandes.supprimer"));  // Alice reçoit les droits de l'ADV sur la 9
        Assert.False(source.Peut(9, "MARTINAG", "commandes.forcer"));    // au niveau qu'elle avait : membre, pas chef
        Assert.True(source.Peut(8, "ROUX", "commandes.forcer"));         // David, monté à la direction de l'ADV

        // Bruno, chef à l'ADV, déjà plus haut que le niveau réaffecté : il garde le sien
        m.Affectations.Add(new(2, 8, Commercial));
        Assert.Contains(new AffectationDeplacee(new(2, 8, Commercial), NiveauService.ChefDeService, NiveauService.ChefDeService),
            AdministrationDroitsService.Deplacer(m, Commercial, Adv));

        string Refus(int? cible) => Assert.Throws<NetPrint.Socle.RegleMetierException>(() => AdministrationDroitsService.Deplacer(m, Commercial, cible)).Message;
        Assert.Equal("Les membres ne se réaffectent pas au service qu'on supprime.", Refus(Commercial));
        Assert.Equal("Le service qui devait recevoir les membres n'existe plus : relancez la recherche.", Refus(99));
    }

    // Seul l'administrateur de toutes les sociétés du serveur modifie ou crée un service
    [Fact]
    public async Task Les_services_ne_se_modifient_qu_en_administrant_tout_le_serveur()
    {
        var droits = NSubstitute.Substitute.For<NetPrint.Noyau.Droits.IDroits>();
        NSubstitute.SubstituteExtensions.Returns(droits.PeutAsync(NetPrint.Noyau.Droits.DroitsNoyau.Utilisateurs, NSubstitute.Arg.Any<CancellationToken>()), true);
        var courant = NSubstitute.Substitute.For<IUtilisateurCourant>();
        NSubstitute.SubstituteExtensions.Returns(courant.LireAsync(), new UtilisateurConnecte("DUPONT", 8, "HUIT", 0));
        var societes = NSubstitute.Substitute.For<NetPrint.Noyau.Societes.ISocietes>();
        NSubstitute.SubstituteExtensions.Returns(societes.ListerAsync(NSubstitute.Arg.Any<CancellationToken>()), new List<(int, string)> { (8, "HUIT"), (9, "NEUF") });
        var acces = NSubstitute.Substitute.For<NetPrint.Noyau.Societes.IDroitsSocietes>();   // la 9 ne lui est pas ouverte
        var source = NSubstitute.Substitute.For<NetPrint.Noyau.Droits.ISourceDroits>();
        var service = new AdministrationDroitsService(new ModeleNouveauDb2(new ConfigurationBuilder().Build()), new NetPrint.Noyau.Droits.CatalogueDroits([]),
            societes, droits, courant, source, acces);
        var rien = new ReglageService("X", false, []);

        Assert.False(await service.AdministreLeServeurAsync());
        // Refus avant toute lecture des tables (ici aucune base)
        var e = await Assert.ThrowsAsync<NetPrint.Socle.AccesRefuseException>(() => service.EnregistrerServiceAsync(1, rien, rien));
        Assert.Equal(AdministrationDroitsService.MessageServeur, e.Message);
        await Assert.ThrowsAsync<NetPrint.Socle.AccesRefuseException>(() => service.CreerServiceAsync("Nouveau"));
    }

    // ------------------------------------------------------------------
    // Code, représentant, présence sur une société, identité, activation
    // ------------------------------------------------------------------
    [Fact]
    public void Le_code_et_le_representant_se_reglent_avec_la_societe()
    {
        var m = Modele();
        var lu = Reglage(m, 1, 8);
        // Non fournis : inchangés
        Assert.Empty(AdministrationDroitsService.Appliquer(m, 1, 8, lu with { Code = null, Representant = null }, Catalogue).Changements);

        var (apres, changements) = AdministrationDroitsService.Appliquer(m, 1, 8, lu with { Code = " alice ", Representant = new(null) }, Catalogue);
        Assert.Equal([("Code sur la société", "MARTINA", "ALICE"), ("Représentant", "12", "aucun")], changements.Select(c => (c.Sujet, c.Avant, c.Apres)));
        var p = apres.Presences.Single(x => x.Utilisateur == 1 && x.Societe == 8);
        Assert.Equal(("ALICE", (int?)null), (p.Code, p.Representant));
        Assert.True(new SourceDroitsNouvelle(apres).Peut(8, "ALICE", "devis.creer"));           // ses droits suivent son nouveau code

        string Refus(ReglageSociete voulu) =>
            Assert.Throws<NetPrint.Socle.RegleMetierException>(() => AdministrationDroitsService.Appliquer(m, 1, 8, voulu, Catalogue)).Message;
        Assert.Contains("obligatoire", Refus(lu with { Code = "  " }));
        Assert.Contains("10 caractères", Refus(lu with { Code = "ABCDEFGHIJK" }));
        Assert.Contains("sans espace", Refus(lu with { Code = "A B" }));
        Assert.Equal("Le code ROUX est déjà pris sur la société 8.", Refus(lu with { Code = "roux" }));
        Assert.Contains("1 à 999", Refus(lu with { Representant = new(0) }));
        Assert.Contains("1 à 999", Refus(lu with { Representant = new(1000) }));
        // Le même code sur une autre société ne gêne pas
        Assert.Single(AdministrationDroitsService.Appliquer(m, 1, 9, Reglage(m, 1, 9) with { Code = "ROUX" }, Catalogue).Changements);

        // Lu avec son code et son représentant : un changement fait entre-temps est vu
        AdministrationDroitsService.ExigerInchange(m, 1, 8, lu with { Code = "martina", Representant = new(12) });
        Assert.Throws<NetPrint.Socle.RegleMetierException>(() => AdministrationDroitsService.ExigerInchange(apres, 1, 8, lu with { Code = "MARTINA", Representant = new(12) }));
        Assert.Throws<NetPrint.Socle.RegleMetierException>(() => AdministrationDroitsService.ExigerInchange(m, 1, 8, lu with { Representant = new(13) }));
    }

    // Le droit d'administration suit la personne quand un autre change son code ; mais on ne change pas son propre code
    // sur la société où l'on est connecté (la session tient à ce code), et on ne s'en retire pas
    [Fact]
    public void Le_code_d_un_autre_se_change_pas_le_sien()
    {
        const string admin = NetPrint.Noyau.Droits.DroitsNoyau.Utilisateurs;
        Droit[] catalogue = [.. Catalogue, new(admin, "Administrer", "Administration", new TraductionAncienne.ToujoursPermis())];
        var m = Modele();
        m.Exceptions.Add(new(1, 8, admin, EnPlus: true));                 // Alice, seule administratrice de la 8
        var (apres, _) = AdministrationDroitsService.Appliquer(m, 1, 8, Reglage(m, 1, 8) with { Code = "ALICE" }, catalogue);
        AdministrationDroitsService.ControlerAdministrationPartout(m, apres, 8, "ROUX");               // David renomme Alice : elle garde son droit
        Assert.Equal("Vous ne pouvez pas changer votre propre code sur la société où vous êtes connecté.", Assert.Throws<NetPrint.Socle.RegleMetierException>(
            () => AdministrationDroitsService.ControlerAdministrationPartout(m, apres, 8, "MARTINA")).Message);
        AdministrationDroitsService.ControlerAdministrationPartout(m, apres, 9, "MARTINAG");           // connectée sur la 9 : son code de la 8 se change
        // Même sans droit d'administration dans le nouveau modèle, on ne se retire pas de la société où l'on est connecté
        var (sansDavid, _) = AdministrationDroitsService.RetirerSociete(m, 3, 8);
        Assert.Equal("Vous ne pouvez pas vous retirer de la société où vous êtes connecté.", Assert.Throws<NetPrint.Socle.RegleMetierException>(
            () => AdministrationDroitsService.ControlerAdministrationPartout(m, sansDavid, 8, "ROUX")).Message);
        AdministrationDroitsService.ControlerAdministrationPartout(m, sansDavid, 8, "MARTINA");

        // Un code ne prend que des lettres sans accent, des chiffres et _ # $ @ . -
        Assert.Contains("lettres sans accent", Assert.Throws<NetPrint.Socle.RegleMetierException>(
            () => AdministrationDroitsService.Appliquer(m, 1, 8, Reglage(m, 1, 8) with { Code = "ALICÉ" }, catalogue)).Message);
        Assert.Single(AdministrationDroitsService.Appliquer(m, 1, 8, Reglage(m, 1, 8) with { Code = "a.li-ce_1" }, catalogue).Changements);

        // Ajouter à sa société un utilisateur qu'on ne voit pas : même réponse que s'il n'existait pas
        AdministrationDroitsService.ExigerVisible(m, 3, null);
        AdministrationDroitsService.ExigerVisible(m, 3, new HashSet<int> { 8 });
        Assert.Contains("n'existe plus", Assert.Throws<NetPrint.Socle.RegleMetierException>(
            () => AdministrationDroitsService.ExigerVisible(m, 3, new HashSet<int> { 9 })).Message);
    }

    [Fact]
    public void Un_utilisateur_s_ajoute_a_une_societe_et_s_en_retire()
    {
        const string admin = NetPrint.Noyau.Droits.DroitsNoyau.Utilisateurs;
        var m = Modele();
        var (apres, changements) = AdministrationDroitsService.AjouterSociete(m, 3, 9, " rouxg ", 7);
        Assert.Equal(("Société ajoutée", "", "code ROUXG, représentant 7"), changements.Select(c => (c.Sujet, c.Avant, c.Apres)).Single());
        Assert.Equal(new PresenceSociete(3, 9, "ROUXG", 7), apres.Presences.Last());
        Assert.False(new SourceDroitsNouvelle(apres).Peut(9, "ROUXG", "devis.creer"));           // présent, mais encore aucun droit

        string Refus(int utilisateur, int societe, string code, int? representant = null) =>
            Assert.Throws<NetPrint.Socle.RegleMetierException>(() => AdministrationDroitsService.AjouterSociete(m, utilisateur, societe, code, representant)).Message;
        Assert.Contains("déjà présent", Refus(3, 8, "X"));
        Assert.Contains("n'existe plus", Refus(99, 9, "X"));
        Assert.Equal("Le code MARTINAG est déjà pris sur la société 9.", Refus(3, 9, "martinag"));
        Assert.Contains("obligatoire", Refus(3, 9, ""));
        Assert.Contains("1 à 999", Refus(3, 9, "X", -1));

        // Retrait : la présence, ses services et ses exceptions sur cette société, et rien d'autre
        var (sans, retrait) = AdministrationDroitsService.RetirerSociete(m, 1, 8);
        Assert.Equal(("Société retirée", "code MARTINA", ""), retrait.Select(c => (c.Sujet, c.Avant, c.Apres)).Single());
        Assert.DoesNotContain(sans.Presences, p => p.Utilisateur == 1 && p.Societe == 8);
        Assert.DoesNotContain(sans.Affectations, a => a.Utilisateur == 1 && a.Societe == 8);
        Assert.DoesNotContain(sans.Exceptions, e => e.Utilisateur == 1 && e.Societe == 8);
        Assert.Empty(sans.Erreurs());
        Assert.Single(sans.Affectations, a => a.Utilisateur == 1 && a.Societe == 9);
        Assert.Contains("n'est pas présent", Assert.Throws<NetPrint.Socle.RegleMetierException>(() => AdministrationDroitsService.RetirerSociete(m, 3, 9)).Message);

        // Se retirer de la société qu'on administre, ou en retirer le dernier administrateur : refusé
        m.Exceptions.Add(new(1, 8, admin, EnPlus: true));
        var (sansAlice, _) = AdministrationDroitsService.RetirerSociete(m, 1, 8);
        Assert.Contains("de la société où vous êtes connecté", Assert.Throws<NetPrint.Socle.RegleMetierException>(
            () => AdministrationDroitsService.ControlerAdministrationPartout(m, sansAlice, 8, "MARTINA")).Message);
        Assert.Contains("votre propre droit", Assert.Throws<NetPrint.Socle.RegleMetierException>(
            () => AdministrationDroitsService.ControlerAdministrationPartout(m, sansAlice, 9, "MARTINAG")).Message);
        Assert.Contains("dernier administrateur de la société 8", Assert.Throws<NetPrint.Socle.RegleMetierException>(
            () => AdministrationDroitsService.ControlerAdministrationPartout(m, sansAlice, 8, "ROUX")).Message);
    }

    [Fact]
    public void L_identite_se_modifie_champ_par_champ_et_la_desactivation_est_gardee()
    {
        const string admin = NetPrint.Noyau.Droits.DroitsNoyau.Utilisateurs;
        var m = Modele();
        var lue = AdministrationDroitsService.Identite(m.Utilisateurs[0]);
        Assert.Equal(new IdentiteUtilisateur("Martin Alice", "AM", false, "", "", true), lue);
        Assert.Empty(AdministrationDroitsService.AppliquerIdentite(m, 1, lue).Changements);

        var (apres, changements) = AdministrationDroitsService.AppliquerIdentite(m, 1, lue with { Nom = " Martin-Durand Alice ", Initiales = "amd", Fabricant = true, Mel = "a@b.fr", Actif = false });
        Assert.Equal(
        [
            ("UNOM", "Martin-Durand Alice", "Nom", "Martin Alice", "Martin-Durand Alice"),
            ("UINI", "AMD", "Initiales", "AM", "AMD"),
            ("UFAB", "O", "Fabricant", "non", "oui"),
            ("UMEL", "a@b.fr", "Mail interne", "", "a@b.fr"),
            ("UACTIF", "N", "Utilisateur désactivé", "oui", "non"),
        ], changements.Cast<ChangementDroits.IdentiteChangee>().Select(c => (c.Colonne, c.Valeur, c.Sujet, c.Avant, c.Apres)));
        Assert.False(apres.Utilisateurs[0].Actif);
        Assert.False(new SourceDroitsNouvelle(apres).Peut(8, "MARTINA", "devis.creer"));        // désactivée : plus aucun droit
        Assert.True(m.Utilisateurs[0].Actif);                                                   // le modèle lu n'a pas bougé

        string Refus(IdentiteUtilisateur voulu) => Assert.Throws<NetPrint.Socle.RegleMetierException>(() => AdministrationDroitsService.AppliquerIdentite(m, 1, voulu)).Message;
        Assert.Contains("obligatoire", Refus(lue with { Nom = " " }));
        Assert.Contains("80 caractères", Refus(lue with { Nom = new string('x', 81) }));
        Assert.Contains("3 caractères", Refus(lue with { Initiales = "ABCD" }));
        Assert.Contains("80 caractères", Refus(lue with { MelExterne = new string('x', 81) }));
        Assert.Contains("n'existe plus", Assert.Throws<NetPrint.Socle.RegleMetierException>(() => AdministrationDroitsService.AppliquerIdentite(m, 99, lue)).Message);

        // Réactiver Bruno : un seul changement, au bon libellé
        var bruno = AdministrationDroitsService.Identite(m.Utilisateurs[1]);
        Assert.Equal(("Utilisateur réactivé", "non", "oui"),
            AdministrationDroitsService.AppliquerIdentite(m, 2, bruno with { Actif = true }).Changements.Select(c => (c.Sujet, c.Avant, c.Apres)).Single());

        // On ne se désactive pas soi-même ; on ne désactive pas le dernier administrateur d'une société
        Assert.Equal("Vous ne pouvez pas vous désactiver vous-même.", Assert.Throws<NetPrint.Socle.RegleMetierException>(
            () => AdministrationDroitsService.ControlerDesactivation(m, 1, lue with { Actif = false }, 9, "martinag")).Message);
        AdministrationDroitsService.ControlerDesactivation(m, 1, lue with { Actif = false }, 8, "ROUX");
        AdministrationDroitsService.ControlerDesactivation(m, 1, lue, 8, "MARTINA");
        m.Exceptions.Add(new(1, 9, admin, EnPlus: true));
        var (desactivee, _) = AdministrationDroitsService.AppliquerIdentite(m, 1, lue with { Actif = false });
        Assert.Equal("Ce réglage retirerait son droit au dernier administrateur de la société 9.", Assert.Throws<NetPrint.Socle.RegleMetierException>(
            () => AdministrationDroitsService.ControlerAdministrationPartout(m, desactivee, 8, "ROUX")).Message);
    }

    // Identité, activation, création : communes au serveur ; présence : seulement sur ses sociétés
    [Fact]
    public async Task L_identite_demande_tout_le_serveur_et_la_presence_ses_societes()
    {
        var droits = NSubstitute.Substitute.For<NetPrint.Noyau.Droits.IDroits>();
        NSubstitute.SubstituteExtensions.Returns(droits.PeutAsync(NetPrint.Noyau.Droits.DroitsNoyau.Utilisateurs, NSubstitute.Arg.Any<CancellationToken>()), true);
        var courant = NSubstitute.Substitute.For<IUtilisateurCourant>();
        NSubstitute.SubstituteExtensions.Returns(courant.LireAsync(), new UtilisateurConnecte("DUPONT", 8, "HUIT", 0));
        var societes = NSubstitute.Substitute.For<NetPrint.Noyau.Societes.ISocietes>();
        NSubstitute.SubstituteExtensions.Returns(societes.ListerAsync(NSubstitute.Arg.Any<CancellationToken>()), new List<(int, string)> { (8, "HUIT"), (9, "NEUF") });
        var service = new AdministrationDroitsService(new ModeleNouveauDb2(new ConfigurationBuilder().Build()), new NetPrint.Noyau.Droits.CatalogueDroits([]),
            societes, droits, courant, NSubstitute.Substitute.For<NetPrint.Noyau.Droits.ISourceDroits>(), NSubstitute.Substitute.For<NetPrint.Noyau.Societes.IDroitsSocietes>());
        var identite = new IdentiteUtilisateur("Nouveau", "", false, "", "");

        // Refus avant toute lecture des tables (ici aucune base). Créer : ouvert à tout administrateur, mais sur l'une de ses
        // sociétés s'il n'administre pas tout le serveur (sinon il ne verrait plus l'utilisateur créé)
        Assert.Equal(AdministrationDroitsService.MessageSocieteDeCreation,
            (await Assert.ThrowsAsync<NetPrint.Socle.RegleMetierException>(() => service.CreerUtilisateurAsync(identite))).Message);
        Assert.Equal("Vous n'administrez pas la société 9.",
            (await Assert.ThrowsAsync<NetPrint.Socle.AccesRefuseException>(() => service.CreerUtilisateurAsync(identite, 9, "NOUVEAU"))).Message);
        Assert.Equal("Vous n'administrez pas la société 9.",
            (await Assert.ThrowsAsync<NetPrint.Socle.AccesRefuseException>(() => service.AjouterSocieteAsync(1, 9, "X", null))).Message);
        await Assert.ThrowsAsync<NetPrint.Socle.AccesRefuseException>(() => service.RetirerSocieteAsync(1, 9));
    }

    // Copier les droits d'Alice (8 : Commercial + ADV, deux exceptions ; 9 : Commercial, portée réglée) sur David (8 seulement)
    [Fact]
    public void Les_droits_d_un_utilisateur_se_copient_sur_un_autre()
    {
        var m = Modele();
        m.Exceptions.Add(new(1, 8, "droit.retire", EnPlus: true));        // disparu du catalogue : pas copié
        m.Exceptions.Add(new(3, 8, "droit.ancien", EnPlus: true));        // idem chez la cible : gardé tel quel
        var (apres, changements) = AdministrationDroitsService.CopierDroits(m, 3, 1, "rouxd", null, Catalogue);

        Assert.Equal(Reglage(m, 1, 8).Services.OrderBy(s => s.Service), Reglage(apres, 3, 8).Services.OrderBy(s => s.Service));
        Assert.Equal([("commandes.supprimer", false), ("droit.ancien", true), ("factures.creer", true)],
            Reglage(apres, 3, 8).Exceptions.Select(e => (e.Droit, e.EnPlus)).Order());                 // « devis.creer » en plus de David : remplacé
        // Sur la 9 David n'était pas : ajouté avec le code donné, sans représentant, puis réglé comme Alice
        Assert.Equal(new PresenceSociete(3, 9, "ROUXD", null, PorteeReglee.TousLesDossiers), apres.Presences.Single(p => p.Utilisateur == 3 && p.Societe == 9));
        Assert.Equal([new ServiceRegle(Commercial, NiveauService.Membre)], Reglage(apres, 3, 9).Services);
        // Son code et son représentant de la 8 n'ont pas bougé ; Alice non plus ; chaque changement dit sa société
        Assert.Equal(("ROUX", 7), (apres.Presences.Single(p => p.Utilisateur == 3 && p.Societe == 8).Code, apres.Presences.Single(p => p.Utilisateur == 3 && p.Societe == 8).Representant));
        Assert.Equal(Reglage(m, 1, 8), Reglage(apres, 1, 8), ReglagesEgaux);
        Assert.All(changements, c => Assert.NotNull(c.SurSociete));
        Assert.Equal([8, 9], changements.Select(c => c.SurSociete!.Value).Distinct());
        Assert.Equal("Copie de Martin Alice · Société ajoutée", changements.First(c => c.SurSociete == 9).Sujet);
        Assert.All(changements, c => Assert.StartsWith("Copie de Martin Alice · ", c.Sujet));
        Assert.Empty(apres.Erreurs());
        var s = new SourceDroitsNouvelle(apres);
        foreach (var d in Catalogue) Assert.Equal(s.Peut(8, "MARTINA", d.Code), s.Peut(8, "ROUX", d.Code));     // mêmes réponses qu'Alice
        // Rejouée : plus rien à changer
        Assert.Empty(AdministrationDroitsService.CopierDroits(apres, 3, 1, "ROUXD", null, Catalogue).Changements);

        // Administrateur de la 8 seule : la 9 n'est ni lue ni touchée
        var (huit, sur8) = AdministrationDroitsService.CopierDroits(m, 3, 1, "ROUXD", new HashSet<int> { 8 }, Catalogue);
        Assert.DoesNotContain(huit.Presences, p => p.Utilisateur == 3 && p.Societe == 9);
        Assert.All(sur8, c => Assert.Equal(8, c.SurSociete));

        string Refus(int cible, int source, string code, IReadOnlySet<int>? societes = null) =>
            Assert.Throws<NetPrint.Socle.RegleMetierException>(() => AdministrationDroitsService.CopierDroits(m, cible, source, code, societes, Catalogue)).Message;
        Assert.Contains("un autre utilisateur", Refus(1, 1, "X"));
        Assert.Contains("n'existe plus", Refus(3, 99, "X"));
        Assert.Contains("aucune société à copier", Refus(1, 3, "X", new HashSet<int> { 9 }));
        Assert.Equal("Le code MARTINAG est déjà pris sur la société 9.", Refus(3, 1, "martinag"));     // code pris là où il faut l'ajouter
        Assert.Contains("obligatoire", Refus(3, 1, " "));
    }

    // Journal des droits : noms à la place des identifiants, et ce qu'un administrateur d'une partie des sociétés en voit
    [Fact]
    public void Le_journal_montre_a_chacun_ce_qui_concerne_ses_societes()
    {
        var m = Modele();
        m.Utilisateurs.Add(new(4, "Blanc Emma"));
        m.Presences.Add(new(4, 9, "BLANC", null));
        var jour = new DateTime(2026, 12, 8, 10, 0, 0);
        LigneHistorique[] lignes =
        [
            new(7, jour.AddMinutes(6), "ROUX", "M", "Utilisateur désactivé", "oui", "non", 4, null, null),          // identité d'Emma (9 seulement)
            new(6, jour.AddMinutes(5), "ROUX", "M", "Droit Devis : créer (devis.creer)", "", "à partir de membre", null, null, Adv),
            new(5, jour.AddMinutes(4), "ROUX", "M", "Service ADV", "", "membre", 1, 9, Adv),
            new(4, jour.AddMinutes(3), "ROUX", "M", "Portée des données", "par défaut", "ses dossiers", 1, 8, null),
            new(3, jour.AddMinutes(2), "ROUX", "M", "Nom", "Martin Alice", "Martin-Durand Alice", 1, null, null),   // identité d'Alice (8 et 9)
            new(2, jour.AddMinutes(1), "ROUX", "M", "Société retirée", "code X", "", 77, 8, 99),                    // utilisateur et service disparus
            new(1, jour, "TESTS", "R", "Reprise de l'ancien système", "", "45 utilisateurs", null, null, null),
        ];

        var tout = AdministrationDroitsService.Journal(lignes, m, null, "");
        Assert.Equal(7, tout.Count);
        Assert.Equal(("Modification", "Blanc Emma", (int?)null, ""), (tout[0].Nature, tout[0].Utilisateur, tout[0].Societe, tout[0].Service));
        Assert.Equal(("", "ADV"), (tout[1].Utilisateur, tout[1].Service));
        Assert.Equal(("Martin Alice", 9, "ADV"), (tout[2].Utilisateur, tout[2].Societe, tout[2].Service));
        Assert.Equal(("utilisateur n° 77 (retiré)", "service n° 99 (retiré)"), (tout[5].Utilisateur, tout[5].Service));
        Assert.Equal("Reprise", tout[6].Nature);

        // Administrateur de la 8 seule : ses sociétés, les services et la reprise, l'identité de ceux qu'il voit (Alice, pas Emma)
        var huit = AdministrationDroitsService.Journal(lignes, m, new HashSet<int> { 8 }, "");
        Assert.Equal(["Droit Devis : créer (devis.creer)", "Portée des données", "Nom", "Société retirée", "Reprise de l'ancien système"], huit.Select(l => l.Sujet));
        // Administrateur de la 9 seule : Emma et Alice, la 9, pas la 8
        Assert.Equal(["Utilisateur désactivé", "Droit Devis : créer (devis.creer)", "Service ADV", "Nom", "Reprise de l'ancien système"],
            AdministrationDroitsService.Journal(lignes, m, new HashSet<int> { 9 }, "").Select(l => l.Sujet));

        // Le texte se cherche dans toutes les colonnes, sans casse
        Assert.Equal(["Service ADV", "Nom"], AdministrationDroitsService.Journal(lignes, m, new HashSet<int> { 9 }, " martin ").Select(l => l.Sujet));
        Assert.Equal(["Droit Devis : créer (devis.creer)", "Service ADV"], AdministrationDroitsService.Journal(lignes, m, null, "adv").Select(l => l.Sujet));
        Assert.Single(AdministrationDroitsService.Journal(lignes, m, null, "reprise de"));
        Assert.Empty(AdministrationDroitsService.Journal(lignes, m, null, "introuvable"));
    }

    // Reprise forcée : un code que l'ancien système donne et qu'un utilisateur créé dans NetPrint porte déjà la fait refuser
    [Fact]
    public void La_reprise_forcee_refuse_un_code_porte_par_un_utilisateur_cree_dans_NetPrint()
    {
        var repris = new ModeleNouveau();
        repris.Utilisateurs.Add(new UtilisateurModele(1, "Martin", Origine: "AI00F:MARTIN"));
        repris.Presences.Add(new PresenceSociete(1, 8, "martin ", null));
        repris.Presences.Add(new PresenceSociete(1, 9, "MARTIN", null));

        // Même code sur une autre société, ou autre code sur la même : rien à refuser
        Assert.Null(ModeleNouveauDb2.CodesDejaPris([(25, "MARTIN", "Autre Martin"), (8, "NOUVEAU", "Nouvelle")], repris));
        Assert.Null(ModeleNouveauDb2.CodesDejaPris([], repris));

        var refus = ModeleNouveauDb2.CodesDejaPris([(9, "Martin", "Martin de NetPrint"), (8, "NOUVEAU", "Nouvelle")], repris);
        Assert.NotNull(refus);
        Assert.Contains("Martin sur la société 9 : « Martin de NetPrint »", refus);
        Assert.DoesNotContain("NOUVEAU", refus);
    }

    // État de la reprise : rejouable tant que rien n'est administré et que l'ancien système est la référence ; sinon à forcer
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]    // administrée dans NetPrint
    [InlineData(false, true, false)]    // position Nouveau
    public void La_reprise_est_a_forcer_des_qu_elle_n_est_plus_rejouable(bool administree, bool positionNouveau, bool rejouable)
    {
        var etat = new NetPrint.Noyau.Droits.Reprise.EtatReprise(new DateTime(2026, 12, 8), "NP11", "", administree ? new DateTime(2026, 12, 9) : null,
            1, 1, 1, 1, 0, true, administree ? 3 : 0, administree ? new DateTime(2026, 12, 9) : null, positionNouveau);
        Assert.Equal(rejouable, etat.Rejouable);
        Assert.Equal(!rejouable, etat.AForcer);
    }

    // Reprise : l'état pour tout administrateur ; simuler et rejouer seulement en administrant tout le serveur
    [Theory]
    [InlineData(false)]   // sans le droit d'administration : tout est refusé
    [InlineData(true)]    // administrateur de la 8 seule : ni simulation ni rejeu
    public async Task La_reprise_ne_se_simule_et_ne_se_rejoue_qu_en_administrant_tout_le_serveur(bool administrateur)
    {
        var droits = NSubstitute.Substitute.For<NetPrint.Noyau.Droits.IDroits>();
        NSubstitute.SubstituteExtensions.Returns(droits.PeutAsync(NetPrint.Noyau.Droits.DroitsNoyau.Utilisateurs, NSubstitute.Arg.Any<CancellationToken>()), administrateur);
        var courant = NSubstitute.Substitute.For<IUtilisateurCourant>();
        NSubstitute.SubstituteExtensions.Returns(courant.LireAsync(), new UtilisateurConnecte("DUPONT", 8, "HUIT", 0));
        var societes = NSubstitute.Substitute.For<NetPrint.Noyau.Societes.ISocietes>();
        NSubstitute.SubstituteExtensions.Returns(societes.ListerAsync(NSubstitute.Arg.Any<CancellationToken>()), new List<(int, string)> { (8, "HUIT"), (9, "NEUF") });
        var tables = new ModeleNouveauDb2(new ConfigurationBuilder().Build());
        var administration = new AdministrationDroitsService(tables, new NetPrint.Noyau.Droits.CatalogueDroits([]), societes, droits, courant,
            NSubstitute.Substitute.For<NetPrint.Noyau.Droits.ISourceDroits>(), NSubstitute.Substitute.For<NetPrint.Noyau.Societes.IDroitsSocietes>());
        var reprise = NSubstitute.Substitute.For<NetPrint.Noyau.Droits.Reprise.IRepriseDroits>();
        var service = new NetPrint.Noyau.Droits.Reprise.AdministrationRepriseService(administration, reprise, tables, courant);

        Assert.Equal(administrateur, await service.AutoriseAsync());
        if (administrateur)
        {
            Assert.Equal(NetPrint.Noyau.Droits.Reprise.AdministrationRepriseService.MessageServeur,
                (await Assert.ThrowsAsync<NetPrint.Socle.AccesRefuseException>(() => service.SimulerAsync())).Message);
            await Assert.ThrowsAsync<NetPrint.Socle.AccesRefuseException>(() => service.RejouerAsync());
            await Assert.ThrowsAsync<NetPrint.Socle.AccesRefuseException>(() => service.ForcerAsync());
        }
        else
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.EtatAsync());
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.SimulerAsync());
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.RejouerAsync());
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ForcerAsync());
        }
        // La reprise elle-même n'a jamais été appelée
        await NSubstitute.SubstituteExtensions.DidNotReceiveWithAnyArgs(reprise).SimulerAsync();
        await NSubstitute.SubstituteExtensions.DidNotReceiveWithAnyArgs(reprise).ExecuterAsync(default!);
    }
}
