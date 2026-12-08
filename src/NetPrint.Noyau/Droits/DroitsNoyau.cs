using NetPrint.Socle.Droits;

namespace NetPrint.Noyau.Droits;

// Droits déclarés par le Noyau lui-même : écrans d'administration, articles et tiers (services du Noyau).
// Traduction vers l'ancien système (PRT000P1, B000F) :
//   - articles (programme SPF010) : modification (dont réactivation) = AOPT03, clôture = AOPT04, chacune refusée aussi quand
//     le Total est à « ** » ; pas de ligne = permis (le profil prime sur son groupe). L'option Création (AOPT02) était lue et
//     jamais utilisée : elle n'est pas reprise ;
//   - consultation des clients et prospects : aucun programme PRT000P1 (jamais refusée) ; sa portée est le représentant
//     imposé (B000F.ILIMIT, RREPR), comme l'ancienne lecture de TiersDb2.
public static class DroitsNoyau
{
    public const string ConnexionsMicrosoft = "administration.connexions";
    // Espace Administration (utilisateurs, services, reprise). En position Ancien : la même ligne PRTENTRA que les connexions
    // Microsoft (refus par défaut), faute de droit d'administrateur dans l'ancien système.
    public const string Utilisateurs = "administration.utilisateurs";
    public const string ModifierArticles = "articles.modifier";
    public const string CloturerArticles = "articles.cloturer";
    public const string ConsulterTiers = "tiers.consulter";

    private const string ProgrammeArticles = "SPF010";

    public static readonly IReadOnlyList<Droit> Tous =
    [
        new(ConnexionsMicrosoft, "Administrer les connexions Microsoft", "Administration", new TraductionAncienne.LigneExigee("PRTENTRA")),
        new(Utilisateurs, "Administrer les utilisateurs, les services et les droits", "Administration", new TraductionAncienne.LigneExigee("PRTENTRA")),
        new(ModifierArticles, "Articles : modifier (dont réactivation)", "Articles", new TraductionAncienne.OptionEtTotal(ProgrammeArticles, 3)),
        new(CloturerArticles, "Articles : clôturer", "Articles", new TraductionAncienne.OptionEtTotal(ProgrammeArticles, 4)),
        new(ConsulterTiers, "Clients et prospects : consulter", "Clients", new TraductionAncienne.ToujoursPermis(), SensiblePortee: true),
    ];
}
