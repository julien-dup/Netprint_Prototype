using NetPrint.Modules.Atelier.Services;

namespace NetPrint.Modules.Atelier.Tests;

// Mouvements d'unités communs aux versions (rangement et transferts remontés au socle au lot SA3)
public class MouvementsCommunsTests
{
    [Theory]
    [InlineData("1", null)]
    [InlineData("4", null)]
    [InlineData("0", "Unité X déclarée : opération impossible.")]
    [InlineData("6", "Unité X sortie ou détruite : opération impossible.")]
    public void Statut_d_une_unite_deplacee(string statut, string? attendu) =>
        Assert.Equal(attendu, ReglesMouvementsCommuns.RefusStatut("X", statut));
}
