using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

// Recette du 18/11 (Dennis) : provenance du papier (E9PROV de DEV100, DDPROV) saisie dans l'écran Éléments.

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis
{
    public class ProvenancePapierTests
    {
        private static ElementDevis Element(string? support, string? element)
        {
            var e = new ElementDevis(new Devis()) { Id = 1, Provenance = element };
            e.support = new SupportDevis { Provenance = support };
            return e;
        }

        [Theory]
        [InlineData("S", "N", "S")]
        [InlineData("", "F", "F")]      // provenance du support à blanc : celle de l'élément
        [InlineData(null, "C", "C")]
        [InlineData(" ", null, "")]
        public void Provenance_des_zones(string? support, string? element, string attendu) =>
            Assert.Equal(attendu, ImpositionDevis.Zones(Element(support, element)).Provenance);

        [Fact]
        public void Provenance_restauree_par_les_zones()
        {
            var e = Element("N", "N");
            var origine = ImpositionDevis.Zones(e);
            e.support!.Provenance = "C";
            e.Provenance = "C";
            ImpositionDevis.Appliquer(origine, e);
            Assert.Equal("N", e.support.Provenance);
            Assert.Equal("N", e.Provenance);
        }
    }
}
