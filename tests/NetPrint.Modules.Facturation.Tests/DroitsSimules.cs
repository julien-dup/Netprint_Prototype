using Microsoft.Extensions.DependencyInjection;
using NetPrint.Noyau.Droits;
using NetPrint.Socle.Session;
using NetPrint.Tests.Droits;

namespace NetPrint.Modules.Facturation.Tests;

// IDroits des tests de la Facturation : le service commun des tests (DroitsSimulesCommuns, fichier lié de NetPrint.Noyau.Tests) sur le
// catalogue réel du module et la base de test de ce projet.
internal sealed class DroitsSimules(IUtilisateurCourant? courant = null) : DroitsSimulesCommuns(Catalogue, courant ?? new UtilisateurFactice())
{
    internal static readonly CatalogueDroits Catalogue = CatalogueDe(new ServiceCollection().AddModuleFacturation());

    public static IDroits Base(IUtilisateurCourant courant) => SurBase(courant, Catalogue, BaseDeTest.Configuration);

    internal static SourceDroitsAncienne SourceBase() => SourceSurBase(BaseDeTest.Configuration);

    internal sealed class UtilisateurFactice(UtilisateurConnecte? u = null) : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() => Task.FromResult(u ?? new UtilisateurConnecte("DLP", 55, "TEST", 411000));
    }
}

internal sealed class DroitsRefuses(params string[] refuses) : DroitsRefusesCommuns(DroitsSimules.Catalogue, refuses);
