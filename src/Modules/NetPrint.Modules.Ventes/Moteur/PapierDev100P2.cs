using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Papier d'un élément selon les règles de DEV100P2 (CALNTR l. 4047, CALpdsu l. 3962), impression du devis.
// Recette du 20/11 (Dennis, Julien) : c'est la valeur juste (DEV100 arrondissait au supérieur le nombre de feuilles et
// le prix : 38,87 au lieu de 39,44 sur le devis 07427). Partagée par le calcul (V(4) de SPPIED), la consultation et
// l'édition récapitulative ; déplacée ici depuis Services/RecapitulatifDevis.
// =====================================================================
internal sealed record PapierRecap(
    decimal FeuillesTirage, decimal Metrage, decimal Feuilles, decimal Poids, decimal Valeur, decimal ValeurMillePlus);

internal static class PapierDev100P2
{
    private static decimal T(decimal v, int d) => CalculDev100.T(v, d);
    private static decimal H(decimal v, int d) => CalculDev100.H(v, d);

    // Entrées du CALNTR de DEV100P2 (zones de D60001, D5000F et AA0002)
    internal sealed record Entree(
        decimal LargeurPapier, decimal HauteurPapier, decimal HauteurTirage, decimal FeuillesParTour, int Grammage,
        decimal Tours, decimal GacheFixe, decimal GacheVariable, decimal ToursMillePlus, decimal Metrage,
        string FeuilleOuBobine, decimal Conditionnement, string HorsStock, int CodePapier, string Sorte, string Provenance,
        string UniteAchat, decimal PrixAchat, bool Pouces, int MajorationPoids, bool MillePlusParTour, decimal PerteBobine);

    // CALNTR de DEV100P2. Tours = DDNTR (tours avec gâche variable, enregistrés par DEV100), gâche variable = DDGACV
    // sinon DETXGA. Zones RPG : WDPDFP 18,9 ; Z40 5,1 ; WDNTU / WDNTG / WDNTR 8,0 ; XDPDA 9,3 ; WDPDA 7,1 ; WVALP 9,2.
    internal static PapierRecap Calculer(Entree p)
    {
        var z32 = 1 + T(p.MajorationPoids / 100m, 2);                                  // Z32 3,2 = 1 + TPMACU / 100

        // Poids d'un tour au format papier (hauteur du tirage si le papier n'en a pas : bobine)
        var hautPapier = p.HauteurPapier == 0 ? p.HauteurTirage : p.HauteurPapier;
        var haum = p.Pouces ? PoucesDevis.HauteurMm(hautPapier, "P") : hautPapier;
        var pdfp = T(T(p.LargeurPapier * haum, 9) / 1_000_000, 9);
        if (p.FeuillesParTour != 0) pdfp = T(pdfp / p.FeuillesParTour, 9);
        pdfp = T(T(T(pdfp * p.Grammage, 9) / 1000, 9) * z32, 9);

        // Tours : utiles + gâche variable (retrouvés depuis DDNTR) + gâche fixe
        var z40 = T(100 + p.GacheVariable, 1);
        decimal ntu, ntg;
        if (z40 != 100) { ntu = T(T(p.Tours / z40, 6) * 100, 0); ntg = p.Tours - ntu; }
        else { ntu = p.Tours; ntg = 0; }
        var ntr = ntu + ntg + p.GacheFixe;
        decimal ntum, ntgm;
        if (p.MillePlusParTour && z40 != 100) { ntum = T(T(p.ToursMillePlus / z40, 0) * 100, 0); ntgm = p.ToursMillePlus - ntum; }
        else { ntum = p.ToursMillePlus; ntgm = 0; }
        var nttm = ntum + ntgm;

        // Métrage proportionnel aux tours avec gâche
        var nml = p.Metrage;
        if (ntu != 0) nml = T(T(ntr / ntu, 6) * p.Metrage, 0);

        var xdpda = T(pdfp * ntr, 3);
        var xdpdam = T(pdfp * nttm, 3);
        decimal feuilles = 0;
        var foub = p.FeuilleOuBobine.Trim();
        if (foub == "F" || p.HauteurPapier > 0)
        {
            // Feuilles : unités de conditionnement entières, sauf papier habituellement stocké (DDHSTK) ou, depuis la recette
            // du 23/11 (Dennis), papier pris en stock (provenance « S ») : nombre exact de feuilles. ÉCART VOLONTAIRE avec
            // DEV100 / DEV100P2, qui ne regardaient que DDHSTK (une provenance « S » saisie restait arrondie au conditionnement)
            var nbft = p.FeuillesParTour == 0 ? 1 : p.FeuillesParTour;
            feuilles = T(ntr / nbft, 0);
            if (p.Conditionnement != 0)
            {
                var z156 = T(feuilles / p.Conditionnement, 6);
                var nbcd = T(feuilles / p.Conditionnement, 0);
                var reste = feuilles - nbcd * p.Conditionnement;
                if (reste > 0 && p.Provenance.Trim() != "S" && (p.HorsStock == "N" && p.CodePapier != 999999 || p.CodePapier == 999999))
                {
                    nbcd += 1;
                    var koefau = z156 == 0 ? 0 : T(nbcd / z156, 6);
                    xdpda = H(koefau * xdpda, 3);
                }
            }
        }
        else if (p.Conditionnement > p.PerteBobine && p.HauteurTirage > 0 && p.Conditionnement > 1)
        {
            // Bobine : bobines entières
            var mlbob = T(p.Conditionnement - p.PerteBobine, 2);
            var toursDansBobine = T(T(mlbob / (p.HauteurTirage / 1000), 6), 0);
            var metrage = T(T(ntr * p.HauteurTirage, 6) / 1000, 6);
            if (toursDansBobine > 0 && metrage > 0)
            {
                var nbbob = T(ntr / toursDansBobine, 0);
                var reste = ntr - nbbob * toursDansBobine;
                var koefau = T((nbbob * p.Conditionnement + reste * p.HauteurTirage / 1000) / metrage, 6);
                xdpda = T(xdpda * koefau, 3);
            }
        }
        var poids = H(xdpda, 1);

        // Valeur : prix d'achat dans l'unité d'achat (conversion STO141B depuis les kilos)
        decimal valeur = 0, valeurM = 0;
        if (p.Sorte.Trim() != "*" && p.Provenance.Trim() != "C")
        {
            var unite = p.UniteAchat.Trim();
            if (unite == "KG")
            {
                valeur = T(xdpda * p.PrixAchat, 2);
                valeurM = T(xdpdam * p.PrixAchat, 2);
            }
            else if (xdpda > 0)
            {
                var quantite = CalculDev100.ConvertirDepuisKg(xdpda, unite, foub, p.LargeurPapier, p.HauteurPapier, p.Grammage) ?? 0;
                valeur = T(quantite * p.PrixAchat, 2);
                var z156 = T(T(quantite / xdpda, 6) * xdpdam, 6);
                valeurM = T(z156 * p.PrixAchat, 2);
            }
        }
        return new PapierRecap(ntr, nml, feuilles, poids, valeur, valeurM);
    }
}
