using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Modules;
using NetPrint.Socle.Session;

namespace NetPrint.Web.Composants;

// Modules visibles par l'utilisateur connecté (menu, accueil, recherche) : un module dont le programme PRT000P1
// (DescriptionModule.Programme, ex. DEV100) a l'option Total à « ** » pour le profil est masqué (recette du 27/11).
// Les services du module refusent aussi l'accès : masquer n'est pas protéger. Lu une fois par circuit.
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
            if (m.Programme == "" || !u.EstConnecte) { liste.Add(m); continue; }
            try
            {
                if (!(await droits.LireAsync(m.Programme, u.Profil)).Total) liste.Add(m);
            }
            catch (Exception) when (m.Programme != "")
            {
                liste.Add(m);   // droits illisibles (IBM i absent) : le service du module contrôle encore
            }
        }
        return autorises = liste;
    }
}
