using System.Globalization;
using System.Text;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Moteur;
using Xunit.Abstractions;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// « Golden master » du moteur (lot S2a) : recalcul à blanc des 20 devis récents de la société d'essai calculés par
// DEV100 (les devis enregistrés par le port WinDev sont exclus) et comparaison
// avec les valeurs enregistrées par DEV100. Lecture seule.
// Ce test MESURE les écarts et les écrit dans la sortie du test (à copier pour l'analyse) ; il n'échoue que si le
// recalcul plante. L'objectif de 0,00 € d'écart sera posé en assertion quand le moteur sera aligné sur DEV100.
// Le rapport est aussi écrit dans golden-master-<mode>.txt, à côté des assemblages de test (bin/, non versionné).
public class RecalculABlancDb2Tests(ITestOutputHelper sortie)
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    [FactDb2]
    public void Recalcul_a_blanc_des_devis_recents_mode_lignes() => Mesurer(ModeRecalcul.Lignes);

    [FactDb2]
    public void Recalcul_a_blanc_des_devis_recents_mode_complet() => Mesurer(ModeRecalcul.Complet);

    // Méthode B (AA000Z.CFTYPE = 'B') : société 1, intégrée dans la base de test le 23/11 ; première comparaison du pied
    // B (lot S5f) avec DEV100. Rapport : golden-master-<mode>-societe-1.txt à côté des binaires de test.
    private const int SocieteMethodeB = 1;

    [FactDb2]
    public void Recalcul_a_blanc_methode_B_mode_lignes() => Mesurer(ModeRecalcul.Lignes, SocieteMethodeB, "B");

    [FactDb2]
    public void Recalcul_a_blanc_methode_B_mode_complet() => Mesurer(ModeRecalcul.Complet, SocieteMethodeB, "B");

    private readonly StringBuilder _rapport = new();

    private void Ecrire(string ligne)
    {
        sortie.WriteLine(ligne);
        _rapport.AppendLine(ligne);
    }

    private void Mesurer(ModeRecalcul mode, int societe = BaseDeTest.Societe, string? methodeAttendue = null)
    {
        var referentiel = new ReferentielDevisDb2(BaseDeTest.Configuration).Charger(societe);
        if (methodeAttendue is not null) Assert.Equal(methodeAttendue, referentiel.Parametre.MethodeCoefficient?.Trim());
        var chargement = new ChargementDevisDb2(BaseDeTest.Configuration);
        var cles = ChargementDevisDb2Tests.DevisRecents(20, calculesParDev100: true, societe: societe);
        Assert.NotEmpty(cles);

        int lignes = 0, lignesEnEcart = 0, devisJustes = 0;
        Ecrire($"=== Recalcul à blanc, société {societe}, mode {mode}, méthode {referentiel.Parametre.MethodeCoefficient} ===");
        foreach (var cle in cles)
        {
            var charge = chargement.Charger(societe, cle, referentiel);
            Assert.NotNull(charge);
            var r = RecalculABlanc.Executer(charge, referentiel, mode);
            lignes += r.Lignes.Count;
            lignesEnEcart += r.LignesEnEcart;
            if (r.LignesEnEcart == 0) devisJustes++;

            Ecrire("");
            Ecrire($"--- Devis {r.Numero}/{r.Version}/{r.Hypothese} « {r.Designation} » : {r.Lignes.Count} lignes, " +
                             $"{r.LignesEnEcart} en écart, somme des écarts de valeur {r.SommeEcartsValeur.ToString("N2", Fr)} €");
            foreach (var m in r.Montants)
                Ecrire($"   {m.Colonne,-7} {m.Libelle,-55} DEV100 {m.Dev100,12:N2}  calcul {m.Calcule,12:N2}  écart {m.Ecart,10:N2}{(m.Indicatif ? "  (indicatif)" : "")}");
            foreach (var e in r.Elements)
                Ecrire($"   élément {e.Element} (DEV100 / CALNTR) : tours {e.ToursDev100} / {e.Tours} ; mille plus {e.ToursMillePlusDev100} / {e.ToursMillePlus} ; " +
                       $"gâche fixe {e.GacheFixeDev100} / {e.GacheFixe} ; métrage {e.MetrageDev100} / {e.Metrage} ; poids {e.PoidsDev100} / {e.Poids}");
            foreach (var l in r.Lignes.Where(x => x.EnEcart))
                Ecrire($"   ÉCART élt {l.Element} lig {l.Ligne} {l.Type} {l.Reference} règle {l.Regle}" +
                                 (l.Calculee ? "" : " (non calculée)") +
                                 $" : résultat {l.ResultatDev100} / {l.Resultat} ; valeur {l.ValeurDev100} / {l.ValeurTauxEnregistres} (taux actuels {l.Valeur})" +
                                 $" ; base {l.BaseDev100} / {l.Base} ; DEV100 [{l.BoitesDev100}] calcul [{l.Boites}]");
            foreach (var a in r.Anomalies) Ecrire($"   anomalie : {a}");
            foreach (var d in r.Details ?? []) Ecrire($"   {d}");
        }
        Ecrire("");
        Ecrire($"=== Bilan mode {mode} : {cles.Count} devis, {devisJustes} sans écart de ligne ; {lignes} lignes, {lignesEnEcart} en écart ===");
        var suffixe = societe == BaseDeTest.Societe ? "" : $"-societe-{societe}";
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, $"golden-master-{mode}{suffixe}.txt"), _rapport.ToString(), Encoding.UTF8);
    }
}
