using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Facturation;
using NetPrint.Modules.Logistique;
using NetPrint.Modules.Production;
using NetPrint.Modules.SortiesFabrication;
using NetPrint.Modules.Ventes;
using NetPrint.Noyau.Droits;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Modules;
using NetPrint.Socle.Session;
using NetPrint.Web.Compte;
using NetPrint.Web.Composants;

namespace NetPrint.Architecture.Tests;

// Service unique des droits : un module converti (DescriptionModule.DroitAcces renseigné) n'a plus de programme PRT000P1,
// et son accès (menu, accueil, écrans, API) passe par IDroits ; un module non converti garde le chemin par ses programmes.
public class ReglesDroits
{
    private static readonly UtilisateurConnecte Dupont = new("DUPONT", 8, "PRINTOR", 411100);

    [Fact]
    public void Un_module_converti_n_a_plus_de_programme()
    {
        var services = new ServiceCollection().AddModuleVentes().AddModuleProduction().AddModuleLogistique().AddModuleFacturation()
            .AddModuleSortiesFabrication();
        var convertis = services.Where(d => d.ServiceType == typeof(DescriptionModule))
            .Select(d => d.ImplementationInstance).OfType<DescriptionModule>().Where(m => m.DroitAcces != "").ToList();
        // Modules convertis à ce jour : le test ne doit pas passer à vide si leur DroitAcces disparaît (fusion mal résolue)
        foreach (var code in new[] { "VENTES", "VENTES-COMMANDES", "VENTES-EDI", "VENTES-DISPONIBILITE", "VENTES-CLIENTS", "VENTES-ARTICLES",
                                     "VENTES-PRODUITS", "VENTES-PROFORMAS", "FACTURATION" })
            Assert.True(convertis.Any(m => m.Code == code), $"Le module {code} devrait être converti (DescriptionModule.DroitAcces renseigné).");
        var fautifs = convertis.Where(m => m.Programmes.Count > 0 || !m.DroitsDeclares.Any(d => d.Code == m.DroitAcces))
            .Select(m => $"{m.Code} ({m.Nom})").ToList();
        Assert.True(fautifs.Count == 0,
            "Un module converti n'a plus de DescriptionModule.Programme et déclare son droit d'accès dans ses Droits : "
            + string.Join(", ", fautifs));
    }

    [Fact]
    public async Task ModulesAutorises_masque_un_module_dont_le_droit_d_acces_est_refuse()
    {
        var module = Converti();
        var autorises = new ModulesAutorises([module, Ancien()], new DroitsProgrammesVide(), new Courant(Dupont),
            new FauxDroits(_ => Task.FromResult(false)));
        var liste = await autorises.LireAsync();
        Assert.DoesNotContain(module, liste);
        Assert.Single(liste);   // le module non converti n'a pas de ligne PRT000P1 : affiché
    }

    [Fact]
    public async Task ModulesAutorises_garde_un_module_dont_le_droit_d_acces_est_permis()
    {
        var module = Converti();
        var autorises = new ModulesAutorises([module], new DroitsProgrammesVide(), new Courant(Dupont),
            new FauxDroits(code => Task.FromResult(code == "essai.acces")));
        Assert.Contains(module, await autorises.LireAsync());
    }

    [Fact]
    public async Task ModulesAutorises_garde_le_module_si_la_lecture_echoue()
    {
        var module = Converti();
        var autorises = new ModulesAutorises([module], new DroitsProgrammesVide(), new Courant(Dupont),
            new FauxDroits(_ => throw new InvalidOperationException("IBM i absent")));
        Assert.Contains(module, await autorises.LireAsync());
    }

    [Fact]
    public async Task Une_API_d_un_module_converti_est_refusee_en_403_sans_nom_de_programme()
    {
        var http = Requete(permis: false, out var corps);
        Assert.True(await AdressesProtegeesWeb.RefuserModuleInterditAsync(http));
        Assert.Equal(StatusCodes.Status403Forbidden, http.Response.StatusCode);
        Assert.Equal("Vous n'avez pas accès au module « Essai ».", Lire(corps));
    }

    [Fact]
    public async Task Une_API_d_un_module_converti_passe_si_le_droit_est_permis()
    {
        var http = Requete(permis: true, out var corps);
        Assert.False(await AdressesProtegeesWeb.RefuserModuleInterditAsync(http));
        Assert.Equal(StatusCodes.Status200OK, http.Response.StatusCode);
        Assert.Equal("", Lire(corps));
    }

    // Fichiers de src/ qui lisent encore PRT000P1 ou ILIMIT (hors commentaires) : chaque lot de conversion d'un module vers IDroits
    // retire ses fichiers de la liste. Le module concerné est indiqué en commentaire. La liste ne doit jamais s'allonger.
    private static readonly string[] LecteursRestants =
    [
        // Noyau : STE (société refusée), messages d'accès
        "src/NetPrint.Noyau/Societes/DroitsSocietes.cs",
        "src/NetPrint.Noyau/Utilisateurs/ControleAcces.cs",
        // Web : messages d'accès refusé (module, société), menu, administration des connexions Microsoft
        "src/NetPrint.Web/Compte/AdressesProtegeesWeb.cs",
        "src/NetPrint.Web/Compte/EndpointsCompte.cs",
        "src/NetPrint.Web/Composants/Layout/MainLayout.razor",
        "src/NetPrint.Web/Composants/Pages/AdministrationEntra.razor",
        // Logistique
        "src/Modules/NetPrint.Modules.Logistique/Donnees/ConsultationBlDb2.cs",
        "src/Modules/NetPrint.Modules.Logistique/Donnees/OprDb2.cs",
        // Production
        "src/Modules/NetPrint.Modules.Production/Donnees/SaisieEnteteDossierDb2.cs",
    ];

    // Fichiers qui citent les mots hors commentaire et ne sont pas des lecteurs à convertir : un par un, jamais un dossier entier
    private static readonly string[] LecteursPermanents =
    [
        "src/NetPrint.Noyau/Droits/CatalogueDroits.cs",         // journal « modèle Ancien (PRT000P1) » : à retirer avec la position Ancien
        "src/NetPrint.Noyau/Droits/PorteeAncienneDb2.cs",       // lecteur de B000F : à retirer avec la position Ancien
        "src/NetPrint.Noyau/Droits/Reprise/AncienSysteme.cs",   // photographie de l'ancien système, lue par la reprise seule (conception § 5.10)
        "src/NetPrint.Noyau/Droits/Reprise/RapportReprise.cs",  // texte du rapport de reprise (nomme les anciennes tables)
        "src/NetPrint.Noyau/Droits/Reprise/RepriseDroits.cs",   // texte des constats de la reprise (nomme les anciennes tables)
        "src/NetPrint.Noyau/Droits/SourceDroitsAncienne.cs",    // source des droits ancienne : à retirer avec la position Ancien
        "src/NetPrint.Noyau/Utilisateurs/DroitsProgrammes.cs",  // lecteur de PRT000P1 : à retirer avec la position Ancien
        "src/NetPrint.Socle/Droits/TraductionAncienne.cs",      // vocabulaire de traduction (messages d'exception) : à retirer avec la position Ancien
    ];

    // Limites du filtre : ne repère que les mots PRT000P1 et ILIMIT ; les commentaires /* */ et <!-- --> ne sont pas gérés (échec à tort seulement)
    private static readonly string[] AnciennesTables = ["PRT000P1", "ILIMIT"];

    [Fact]
    public void Aucun_nouveau_lecteur_des_anciennes_tables_de_droits()
    {
        var racine = RacineDepot();
        var lecteurs = Directory.EnumerateFiles(Path.Combine(racine, "src"), "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".razor", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(racine, f).Replace('\\', '/'))
            .Where(f => !f.Contains("/bin/") && !f.Contains("/obj/"))
            .Where(f => LireHorsCommentaires(Path.Combine(racine, f)).Any(l => AnciennesTables.Any(t => l.Contains(t, StringComparison.Ordinal))))
            .ToList();

        var nouveaux = lecteurs.Where(f => !LecteursPermanents.Any(p => f.StartsWith(p, StringComparison.Ordinal)) && !LecteursRestants.Contains(f)).ToList();
        Assert.True(nouveaux.Count == 0,
            "Ces fichiers lisent PRT000P1 ou ILIMIT : les droits passent par IDroits (Noyau/Droits), voir CatalogueDroits. "
            + "Ne pas les ajouter à LecteursRestants. " + string.Join(", ", nouveaux));

        var perimes = LecteursRestants.Where(f => !lecteurs.Contains(f)).ToList();
        Assert.True(perimes.Count == 0,
            "Ces fichiers de LecteursRestants ne lisent plus PRT000P1 ni ILIMIT (ou n'existent plus) : les retirer de la liste. "
            + string.Join(", ", perimes));
    }

    [Fact]
    public void Une_mention_dans_un_bloc_de_commentaire_razor_est_ignoree()
    {
        string[] lignes =
        [
            "<p>PRT000P1 en code</p>",
            "@* PRT000P1 sur une ligne *@",
            "@* début",
            "   PRT000P1 au milieu",
            "   ILIMIT au milieu *@",
            "<span>ILIMIT après</span> @* PRT000P1 *@ <b>suite</b>",
            "// PRT000P1 commentaire C#",
            "var x = 1; // PRT000P1",
        ];

        var code = string.Join("\n", HorsCommentaires(lignes));

        Assert.Contains("<p>PRT000P1 en code</p>", code);
        Assert.Contains("<span>ILIMIT après</span>", code);
        Assert.Contains("<b>suite</b>", code);
        Assert.Equal(1, code.Split("PRT000P1").Length - 1);
        Assert.Equal(1, code.Split("ILIMIT").Length - 1);
    }

    [Fact]
    public void Un_lecteur_place_apres_la_fin_d_un_commentaire_razor_est_detecte()
    {
        string[] lignes =
        [
            "@* début du commentaire",
            "   fin du commentaire *@ var o = Lire(\"PRT000P1\");",
            "@* commentaire sur une ligne *@ var p = Lire(\"ILIMIT\");",
        ];

        var code = string.Join("\n", HorsCommentaires(lignes));

        Assert.Contains("PRT000P1", code);
        Assert.Contains("ILIMIT", code);
    }

    // Comportement écrit : un bloc @* jamais fermé masque toute la suite du fichier (Razor refuserait de le compiler)
    [Fact]
    public void Un_commentaire_razor_jamais_ferme_masque_la_suite()
    {
        string[] lignes =
        [
            "<p>avant</p> @* commentaire jamais fermé",
            "var o = Lire(\"PRT000P1\");",
            "<span>ILIMIT</span>",
        ];

        var code = string.Join("\n", HorsCommentaires(lignes));

        Assert.Contains("<p>avant</p>", code);
        Assert.DoesNotContain("PRT000P1", code);
        Assert.DoesNotContain("ILIMIT", code);
    }

    // Lignes de code d'un fichier, sans commentaires : lignes commençant par // ou *, partie après // d'une ligne de code,
    // et blocs Razor @* … *@ (sur une ou plusieurs lignes, du code pouvant les précéder ou les suivre sur la même ligne)
    private static IEnumerable<string> LireHorsCommentaires(string chemin) => HorsCommentaires(File.ReadLines(chemin));

    private static IEnumerable<string> HorsCommentaires(IEnumerable<string> lignes)
    {
        var dansBloc = false;
        foreach (var brute in lignes)
        {
            var code = new System.Text.StringBuilder();
            var position = 0;
            while (position < brute.Length)
            {
                if (dansBloc)
                {
                    var fin = brute.IndexOf("*@", position, StringComparison.Ordinal);
                    if (fin < 0) break;
                    dansBloc = false;
                    position = fin + 2;
                }
                else
                {
                    var debut = brute.IndexOf("@*", position, StringComparison.Ordinal);
                    if (debut < 0) { code.Append(brute, position, brute.Length - position); break; }
                    code.Append(brute, position, debut - position);
                    dansBloc = true;
                    position = debut + 2;
                }
            }
            var ligne = code.ToString().TrimStart();
            if (ligne.StartsWith("//", StringComparison.Ordinal) || ligne.StartsWith('*')) continue;
            var i = ligne.IndexOf("//", StringComparison.Ordinal);
            yield return i >= 0 ? ligne[..i] : ligne;
        }
    }

    private static string RacineDepot()
    {
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (dossier is not null && !File.Exists(Path.Combine(dossier.FullName, "NetPrint_Prototype.slnx"))) dossier = dossier.Parent;
        Assert.True(dossier is not null, "Racine de la solution (NetPrint_Prototype.slnx) introuvable");
        return dossier!.FullName;
    }

    private static string Lire(MemoryStream corps) => System.Text.Encoding.UTF8.GetString(corps.ToArray());

    private static DefaultHttpContext Requete(bool permis, out MemoryStream corps)
    {
        var services = new ServiceCollection();
        services.AddSingleton(Converti());
        services.AddSingleton<IUtilisateurCourant>(new Courant(Dupont));
        services.AddSingleton<IDroitsProgrammes>(new DroitsProgrammesVide());
        services.AddSingleton<IDroits>(new FauxDroits(_ => Task.FromResult(permis)));
        services.AddScoped<ModulesAutorises>();
        corps = new MemoryStream();
        var identite = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Name, Dupont.Profil),
            new Claim(SessionNetPrint.ClaimSociete, Dupont.Societe.ToString()),
            new Claim(SessionNetPrint.ClaimNomSociete, Dupont.NomSociete),
        ], "Cookies");
        return new DefaultHttpContext
        {
            RequestServices = services.BuildServiceProvider().CreateScope().ServiceProvider,
            User = new ClaimsPrincipal(identite),
            Request = { Path = "/api/essai/rapport" },
            Response = { Body = corps },
        };
    }

    private static DescriptionModule Converti() =>
        new("ESSAI", "Essai", "/essai", "file-text", 1, typeof(ReglesDroits).Assembly,
            DroitAcces: "essai.acces", Droits: [new Droit("essai.acces", "Accéder au module Essai", "Essai", new TraductionAncienne.ToujoursPermis())]);

    private static DescriptionModule Ancien() =>
        new("ANCIEN", "Ancien", "/ancien", "file-text", 2, typeof(ReglesDroits).Assembly, Programme: "ZZZ000");

    private sealed class Courant(UtilisateurConnecte utilisateur) : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() => Task.FromResult(utilisateur);
    }

    private sealed class FauxDroits(Func<string, Task<bool>> peut) : IDroits
    {
        public Task<bool> PeutAsync(string droit, CancellationToken ct = default) => peut(droit);
        public Task ExigerAsync(string droit, string? message = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Portee> PorteeAsync(string droit, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlySet<string>> DroitsAsync(IEnumerable<string> droits, CancellationToken ct = default) => throw new NotSupportedException();
    }

    // Aucune ligne PRT000P1 : tout est permis
    private sealed class DroitsProgrammesVide : IDroitsProgrammes
    {
        public Task<OptionsProgramme> LireAsync(string programme, string profil, CancellationToken ct = default) =>
            Task.FromResult(new OptionsProgramme(["", "", "", "", "", "", "", ""]));
        public Task<OptionsProgramme?> LireExplicitesAsync(string programme, string profil, CancellationToken ct = default) =>
            Task.FromResult<OptionsProgramme?>(null);
    }
}
