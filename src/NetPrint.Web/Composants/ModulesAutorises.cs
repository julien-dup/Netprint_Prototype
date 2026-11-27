using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Modules;
using NetPrint.Socle.Session;

namespace NetPrint.Web.Composants;

// Modules autorisés à l'utilisateur connecté (règle 7, 27/11) : un module dont un programme PRT000P1
// (DescriptionModule.Programmes, ex. DEV100, PCCONSDEVI) a l'option Total à « ** » pour le profil est masqué du menu,
// de l'accueil et de la recherche, et refusé : écrans (MainLayout) et API (AdressesProtegeesWeb). Lu une fois par circuit
// (une fois par requête pour l'API).
public sealed class ModulesAutorises(IEnumerable<DescriptionModule> modules, IDroitsProgrammes droits, IUtilisateurCourant utilisateur)
{
    private IReadOnlyList<DescriptionModule>? autorises;

    public async Task<IReadOnlyList<DescriptionModule>> LireAsync()
    {
        if (autorises is not null) return autorises;
        var u = await utilisateur.LireAsync();
        var liste = new List<DescriptionModule>();
        foreach (var m in modules)
        {
            if (m.Programmes.Count == 0 || !u.EstConnecte) { liste.Add(m); continue; }
            try
            {
                var interdit = false;
                foreach (var programme in m.Programmes)   // l'un d'eux à « ** » en Total suffit (5250 ou WinDev)
                    interdit = interdit || (await droits.LireAsync(programme, u.Profil)).Total;
                if (!interdit) liste.Add(m);
            }
            catch (Exception) when (m.Programmes.Count > 0)
            {
                liste.Add(m);   // droits illisibles (IBM i absent) : le service du module contrôle encore
            }
        }
        return autorises = liste;
    }
}
