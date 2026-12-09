using Microsoft.Extensions.DependencyInjection;
using NetPrint.Noyau.Evenements;
using NetPrint.Noyau.ListesDeChoix;
using NetPrint.Noyau.Messagerie;
using NetPrint.Noyau.Societes;
using NetPrint.Noyau.Articles;
using NetPrint.Noyau.Tiers;

namespace NetPrint.Noyau;

public static class NoyauModule
{
    // Program.cs de NetPrint.Web : builder.Services.AddNoyau();
    public static IServiceCollection AddNoyau(this IServiceCollection services)
    {
        services.AddScoped<ISocietes, SocietesDb2>();
        services.AddScoped<IDroitsSocietes, DroitsSocietesParSource>();   // droit du profil sur la société, par la source des droits
        services.AddScoped<NetPrint.Noyau.Utilisateurs.IDroitsProgrammes, NetPrint.Noyau.Utilisateurs.DroitsProgrammesDb2>();   // options PRT000P1 d'un programme
        services.AddScoped<IContactsTiers, ContactsTiersDb2>();   // destinataires des documents envoyés (PRT051F)
        services.AddScoped<TiersDb2>();
        services.AddScoped<ArticlesDb2>();
        services.AddScoped<IArticles, ArticlesService>();         // recherche et fiche des articles (GestionArticles)
        services.AddScoped<ITiers, TiersService>();               // recherche des clients et prospects, fiche d'identité (ConsultationClients)
        services.AddScoped<IMessagerie, MessagerieSmtp>();        // envoi SMTP (FAC010), garde-fou Messagerie:Mode
        services.AddScoped<IJournalEnvois, JournalEnvoisDb2>();   // journal des envois (ENV100)
        services.AddScoped<NetPrint.Noyau.Utilisateurs.IUtilisateurs, NetPrint.Noyau.Utilisateurs.UtilisateursDb2>();   // profils (AI00F)
        services.AddScoped<IListesDeChoix, ListesDeChoixDb2>();   // recherches F4 / bouton « … »
        services.AddScoped<NetPrint.Noyau.Parametres.IParametresSaas, NetPrint.Noyau.Parametres.ParametresSaasDb2>();   // paramètres SAASPARDEF / SAASPARVAL (au lieu des .ini)
        services.AddScoped<NetPrint.Noyau.Utilisateurs.ICorrespondancesEntra, NetPrint.Noyau.Utilisateurs.CorrespondancesEntraDb2>();   // connexion Entra ID : organisations et correspondances (PRTENTT/U/H)
        services.AddScoped<NetPrint.Noyau.Utilisateurs.ControleAcces>();            // AI00F + société (STEssss), toutes connexions
        services.AddScoped<NetPrint.Noyau.Utilisateurs.ConnexionEntraService>();    // ouverture de session par Microsoft
        services.AddScoped<NetPrint.Noyau.Utilisateurs.AdministrationEntraService>();   // écran d'administration des connexions Microsoft (PRTENTRA)
        services.AddScoped<NetPrint.Socle.Session.IControleSessionEntra, NetPrint.Noyau.Utilisateurs.ControleSessionEntra>();   // revérification des sessions Entra (15 min)
        // Service unique des droits ; Droits:Modele est lu une fois au démarrage (valeur inconnue = démarrage refusé) et choisit la source :
        // « Ancien » (PRT000P1, B000F, lignes de société) ou « Nouveau » (tables DRT*, par un cache commun à l'application)
        services.AddHostedService<NetPrint.Noyau.Droits.ValidationReglagesDroits>();
        services.AddSingleton<NetPrint.Noyau.Droits.CatalogueDroits>();
        services.AddScoped<NetPrint.Noyau.Droits.IPorteeAncienne, NetPrint.Noyau.Droits.PorteeAncienneDb2>();
        services.AddScoped<NetPrint.Noyau.Droits.ISocietesAnciennes, NetPrint.Noyau.Droits.SocietesAnciennesDb2>();   // lignes « STEssss »
        services.AddScoped<NetPrint.Noyau.Droits.SourceDroitsAncienne>();
        services.AddSingleton<NetPrint.Noyau.Droits.Nouveau.CacheModeleNouveau>();
        services.AddScoped<NetPrint.Noyau.Droits.Nouveau.SourceDroitsNouvelleDb2>();
        // Position lue une fois, au premier usage (le service hébergé la résout au démarrage), puis figée
        services.AddSingleton(sp => new NetPrint.Noyau.Droits.PositionDroits(
            NetPrint.Noyau.Droits.ReglagesDroits.Lire(sp.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>())));
        services.AddScoped<NetPrint.Noyau.Droits.ISourceDroits>(sp =>
            sp.GetRequiredService<NetPrint.Noyau.Droits.PositionDroits>().Nouveau
                ? sp.GetRequiredService<NetPrint.Noyau.Droits.Nouveau.SourceDroitsNouvelleDb2>()
                : sp.GetRequiredService<NetPrint.Noyau.Droits.SourceDroitsAncienne>());
        // Reprise de l'ancien système vers le nouveau modèle de droits : simulation en lecture seule (rapport d'écarts)
        services.AddScoped<NetPrint.Noyau.Droits.Reprise.LectureAncienSystemeDb2>();
        services.AddScoped(sp => new NetPrint.Noyau.Droits.Nouveau.ModeleNouveauDb2(   // tables DRT* du nouveau modèle
            sp.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>(), sp.GetRequiredService<NetPrint.Noyau.Droits.Nouveau.CacheModeleNouveau>(),
            sp.GetRequiredService<NetPrint.Noyau.Droits.PositionDroits>().Nouveau));
        services.AddScoped<NetPrint.Noyau.Droits.Reprise.IRepriseDroits, NetPrint.Noyau.Droits.Reprise.RepriseDroitsService>();
        // Espace Administration : utilisateurs, services et droits (lecture seule pour l'instant)
        services.AddScoped(sp => new NetPrint.Noyau.Droits.Nouveau.AdministrationDroitsService(
            sp.GetRequiredService<NetPrint.Noyau.Droits.Nouveau.ModeleNouveauDb2>(), sp.GetRequiredService<NetPrint.Noyau.Droits.CatalogueDroits>(),
            sp.GetRequiredService<ISocietes>(), sp.GetRequiredService<NetPrint.Noyau.Droits.IDroits>(),
            sp.GetRequiredService<NetPrint.Socle.Session.IUtilisateurCourant>(),
            sp.GetRequiredService<NetPrint.Noyau.Droits.ISourceDroits>(), sp.GetRequiredService<IDroitsSocietes>()));
        services.AddScoped(sp => new NetPrint.Noyau.Droits.Reprise.AdministrationRepriseService(
            sp.GetRequiredService<NetPrint.Noyau.Droits.Nouveau.AdministrationDroitsService>(), sp.GetRequiredService<NetPrint.Noyau.Droits.Reprise.IRepriseDroits>(),
            sp.GetRequiredService<NetPrint.Noyau.Droits.Nouveau.ModeleNouveauDb2>(), sp.GetRequiredService<NetPrint.Socle.Session.IUtilisateurCourant>()));
        services.AddScoped<NetPrint.Noyau.Droits.IDroits, NetPrint.Noyau.Droits.ServiceDroits>();
        services.AddScoped<EvenementsDb2>();
        services.AddScoped<IEvenements, EvenementsService>();   // événements et commentaires (EVE300)
        return services;
    }
}
