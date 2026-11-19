using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Production.Ecrans.Dossiers;
using NetPrint.Modules.Production.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace NetPrint.Modules.Production.Tests.Ecrans;

// Lot P6d : réservations de stock du dossier (ReservationsStocks)
public sealed class EcranReservationsTests : ContexteEcran
{
    private readonly IReservationsDossier service = Substitute.For<IReservationsDossier>();

    public EcranReservationsTests() => Services.AddSingleton(service);

    private static Reservation Reservation(bool soldee = false, decimal sortie = 0) =>
        new(12073, "BC", "P", 1, new DateOnly(2026, 11, 10), new DateOnly(2026, 11, 20), soldee,
        [
            new LigneReservation { Ligne = 1, Reference = "000159", Designation = "CB 01 90 g laize 640", Quantite = 1500, Sortie = sortie, Unite = "ML",
                Disponible = -200, Observation = "HP + ECUT", LigneDossier = 2 },
        ], "emp");

    private void Dossier(params Reservation[] reservations) =>
        service.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(new ReservationsDossierLues(96334, "A", "Étiquettes", false, true, true, true,
            [new("BC", "Bobines couché", "P"), new("MA", "Matières", "M")], 1, new DateOnly(2026, 11, 20), reservations));

    private IRenderedComponent<PageReservations> Ouvrir()
    {
        var ecran = Render<PageReservations>(p => p.Add(x => x.Numero, 96334).Add(x => x.Cle, "A"));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    [Fact]
    public void Liste_des_reservations_avec_reste_et_disponible()
    {
        Dossier(Reservation(sortie: 400));
        var ecran = Ouvrir();

        var carte = ecran.Find(".reservation");
        Assert.Contains("Réservation 12073", carte.TextContent);
        Assert.Contains("1 100", Texte(carte));                  // reste = 1 500 − 400
        Assert.NotNull(carte.QuerySelector("td.negatif"));           // disponible négatif signalé
        Assert.Empty(ecran.FindAll("button.bouton-danger-discret"));  // entamée : pas de suppression
    }

    [Fact]
    public async Task Creation_depuis_le_dossier_puis_avertissement_de_disponible()
    {
        Dossier();
        var preparee = new ReservationSaisie { TypeStock = "BC", Nature = "P", Depot = 1, DateUtilisation = new DateOnly(2026, 11, 20) };
        preparee.Lignes.Add(new LigneReservation { Reference = "000159", Quantite = 1500, LigneDossier = 2, Designation = "CB 01 90 g", Unite = "ML" });
        service.PreparerAsync(96334, "A", "BC", Arg.Any<CancellationToken>()).Returns(preparee);
        service.EnregistrerAsync(96334, "A", Arg.Any<ReservationSaisie>(), Arg.Any<CancellationToken>())
            .Returns(new ResultatReservation(12074, ["Plus de disponibilité en stock pour la référence 000159 au dépôt 1 (disponible : -200)."]));
        var ecran = Ouvrir();

        Changer(ecran.Find("select[title='Type de stock de la nouvelle réservation']"), "BC");
        Clic(Bouton(ecran, "Réserver"));
        ecran.WaitForAssertion(() => Assert.Single(ecran.FindAll(".grille-reservation tbody tr")));
        Changer(ecran.Find(".grille-reservation input[title='Quantité réservée']"), "1600");
        Clic(Bouton(ecran, "Enregistrer la réservation"));

        ecran.WaitForAssertion(() => Assert.Contains("Plus de disponibilité", Dialogues.Courante?.Message));
        await service.Received(1).EnregistrerAsync(96334, "A", Arg.Is<ReservationSaisie>(s => s.Numero == 0 && s.Lignes[0].Quantite == 1600 && s.Lignes[0].LigneDossier == 2),
            Arg.Any<CancellationToken>());
    }

    // Revue du 17/11 : papier d'un autre type de stock signalé dès le chargement depuis le dossier
    [Fact]
    public void Ligne_d_un_autre_type_de_stock_signalee_au_chargement()
    {
        Dossier();
        var preparee = new ReservationSaisie { TypeStock = "BC", Nature = "P", Depot = 1, DateUtilisation = new DateOnly(2026, 11, 20) };
        preparee.Lignes.Add(new LigneReservation { Reference = "000159", Quantite = 1500, LigneDossier = 2, Designation = "CB 01 90 g", Unite = "ML",
            Alerte = "Papier d'un autre type de stock." });
        service.PreparerAsync(96334, "A", "BC", Arg.Any<CancellationToken>()).Returns(preparee);
        var ecran = Ouvrir();

        Changer(ecran.Find("select[title='Type de stock de la nouvelle réservation']"), "BC");
        Clic(Bouton(ecran, "Réserver"));

        ecran.WaitForAssertion(() => Assert.Contains("autre type de stock", ecran.Find(".grille-reservation .alerte-ligne").TextContent));
    }

    [Fact]
    public void Erreurs_sous_les_zones()
    {
        Dossier(Reservation());
        service.EnregistrerAsync(default, default!, default!, default).ThrowsAsyncForAnyArgs(
            new SaisieReservationInvalideException([new ErreurReservation(0, "Quantite", "La quantité ne doit pas être inférieure à la quantité utilisée.")]));
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Modifier"));
        Clic(Bouton(ecran, "Enregistrer la réservation"));

        ecran.WaitForAssertion(() => Assert.Contains("quantité utilisée", ecran.Find(".grille-reservation .en-erreur .message-erreur").TextContent));
    }

    [Fact]
    public async Task Suppression_confirmee()
    {
        Dossier(Reservation());
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Supprimer"));
        ecran.WaitForAssertion(() => Assert.Contains("redeviendront à réserver", Dialogues.Courante?.Message));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        ecran.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Genre == "succes"));
        await service.Received(1).SupprimerAsync(96334, "A", 12073, "emp", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reactivation_d_une_reservation_soldee()
    {
        Dossier(Reservation(soldee: true));
        var ecran = Ouvrir();

        Assert.DoesNotContain(ecran.FindAll("button"), b => b.TextContent.Contains("Modifier"));
        Clic(Bouton(ecran, "Réactiver"));

        ecran.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Genre == "succes"));
        await service.Received(1).ReactiverAsync(96334, "A", 12073, "emp", Arg.Any<CancellationToken>());
    }
}
