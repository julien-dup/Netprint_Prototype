using NetPrint.Noyau.Droits;
using NetPrint.Noyau.Tiers;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Session;
using NSubstitute;

namespace NetPrint.Noyau.Tests.Tiers;

// Représentant imposé des tiers lu par IDroits (droit tiers.consulter, sensible à la portée), sur le vrai service des droits
// et une portée B000F simulée : ITiers.RepresentantImposeAsync garde les réponses de l'ancienne lecture de TiersDb2.
// Sans base : la lecture du représentant imposé ne touche plus aux données des tiers.
public class PorteeTiersTests
{
    private static readonly UtilisateurConnecte Dupont = new("DUPONT", 8, "Société 8", 0);

    private sealed class Courant(UtilisateurConnecte utilisateur) : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() => Task.FromResult(utilisateur);
    }

    private static TiersService Service(Portee portee)
    {
        var lecture = Substitute.For<IPorteeAncienne>();
        lecture.LireAsync(8, "DUPONT", Arg.Any<CancellationToken>()).Returns(portee);
        var courant = new Courant(Dupont);
        var droits = new ServiceDroits(courant, new CatalogueDroits([]),
            new SourceDroitsAncienne(Substitute.For<IDroitsProgrammes>(), lecture));
        return new TiersService(null!, courant, droits);
    }

    [Fact]
    public async Task Representant_impose_des_tiers_lu_sur_la_portee()
    {
        // Profil non limité (pas de ligne B000F, ou ILIMIT autre que 'O') : pas de restriction
        Assert.Null(await Service(Portee.Tout).RepresentantImposeAsync());
        // Profil limité à son représentant
        Assert.Equal(12, await Service(new Portee(true, 12)).RepresentantImposeAsync());
        // Profil limité sans représentant (RREPR vide, lu 0) : 0, aucun tiers accessible, jamais « tout »
        Assert.Equal(0, await Service(new Portee(true, 0)).RepresentantImposeAsync());
        Assert.Equal(0, await Service(new Portee(true, null)).RepresentantImposeAsync());
    }

    [Fact]
    public void Consulter_les_tiers_est_toujours_permis_et_sensible_a_la_portee()
    {
        var droit = new CatalogueDroits([]).Lire(DroitsNoyau.ConsulterTiers);
        Assert.Equal("tiers.consulter", droit.Code);
        Assert.Equal("Clients et prospects : consulter", droit.Libelle);
        Assert.IsType<TraductionAncienne.ToujoursPermis>(droit.Ancien);
        Assert.True(droit.SensiblePortee);
    }

    [Fact]
    public void Representant_impose_d_une_portee()
    {
        Assert.Null(RepresentantImpose.Depuis(Portee.Tout));
        Assert.Null(RepresentantImpose.Depuis(new Portee(false, 7)));
        Assert.Equal(12, RepresentantImpose.Depuis(new Portee(true, 12)));
        Assert.Equal(0, RepresentantImpose.Depuis(new Portee(true, null)));
    }
}
