using Microsoft.Extensions.DependencyInjection;
using NetPrint.Noyau.Droits;
using NetPrint.Socle.Session;
using NetPrint.Tests.Droits;

namespace NetPrint.Modules.Ventes.Tests.Commandes;

// IDroits des tests des commandes (module Ventes) : le service commun des tests (DroitsSimulesCommuns, fichier lié de NetPrint.Noyau.Tests) sur le
// catalogue réel du module et la base de test de ce projet.
internal sealed class DroitsSimules(IUtilisateurCourant? courant = null) : DroitsSimulesCommuns(Catalogue, courant ?? new ConsultationCommandesServiceTests.UtilisateurFactice())
{
    internal static readonly CatalogueDroits Catalogue = CatalogueDe(new ServiceCollection().AddModuleVentes());

    public static IDroits Base(IUtilisateurCourant courant) => SurBase(courant, Catalogue, BaseDeTest.Configuration);

    internal static SourceDroitsAncienne SourceBase() => SourceSurBase(BaseDeTest.Configuration);
}

internal sealed class DroitsRefuses(params string[] refuses) : DroitsRefusesCommuns(DroitsSimules.Catalogue, refuses);
