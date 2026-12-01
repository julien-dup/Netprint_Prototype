using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P3a : éléments d'un dossier (DOS520)
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class ElementsDossierTests
{
    private static readonly ReferencesElement Tout = new(true, true, true, true, true);

    // Éléments anciens inchangés : seuls les contrôles d'existence et de bornes (les règles de SPCTR4 reprises le 01/12 ne
    // s'appliquent qu'aux éléments nouveaux ou modifiés)
    private static List<string> Zones(params ElementSaisi[] elements)
    {
        var normalises = elements.Select(ElementsDossierService.Normaliser).ToList();
        return ElementsDossierService.Controler(normalises, [.. normalises.Select(_ => Tout)], [.. normalises.Select(_ => false)])
            .Select(e => $"{e.Index}:{e.Zone}").ToList();
    }

    // Élément nouveau ou modifié : toutes les règles de SPCTR4
    private static List<string> ZonesSpctr4(ElementSaisi e, ReferencesElement? r = null) =>
        [.. ElementsDossierService.Controler([ElementsDossierService.Normaliser(e)], [r ?? Tout]).Select(x => $"{x.Zone}:{x.Message}")];

    // Élément complet, accepté par SPCTR4
    private static ElementSaisi Complet() => new()
    {
        Designation = "Couverture", Sorte = "CB", SousSorte = "01", Grammage = 90, Provenance = "S", Machine = "H01", LargeurPapier = 640, HauteurPapier = 900,
        CouleursRecto = 4, CouleursVerso = 4,
    };

    [Fact]
    public void Element_complet_accepte() => Assert.Empty(ZonesSpctr4(Complet()));

    // SPCTR4 : machine obligatoire (56) et papier (990) ; un nouvel élément entièrement vide est ignoré (LNRENS)
    [Fact]
    public void Element_sans_machine_ni_papier_refuse()
    {
        Assert.Equal(["Machine:Indiquez la machine (*** : sans impression) (56).",
            "Papier:Indiquez le papier : son code, ou sa sorte (999 999 : non codé ; sorte * : sans papier) (990)."],
            ZonesSpctr4(new ElementSaisi { Designation = "Couverture" }));
        Assert.Empty(ZonesSpctr4(new ElementSaisi()));
        Assert.True(ElementsDossierService.Vierge(ElementsDossierService.Normaliser(new ElementSaisi())));
        Assert.False(ElementsDossierService.Vierge(new ElementSaisi { Ligne = 3 }));   // un élément enregistré n'est jamais ignoré
    }

    [Fact]
    public void Grammage_et_provenance_exiges()
    {
        var e = Complet();
        (e.Grammage, e.Provenance) = (null, "X");
        Assert.Equal(["Grammage:Indiquez le grammage (36).",
            "Provenance:Provenance : fournisseur, stock, fabrication spéciale ou fourni par le client (566)."], ZonesSpctr4(e));
    }

    // Sorte « * » : sans papier ; grammage (36) et laize (58) exigés, pas de provenance
    [Fact]
    public void Sans_papier()
    {
        Assert.Equal(["Grammage:Indiquez le grammage (36).", "LargeurPapier:Indiquez la laize du papier (58)."],
            ZonesSpctr4(new ElementSaisi { Sorte = "*", Machine = "H01" }, new ReferencesElement(false, false, true, true, true)));
        var complete = ElementsDossierService.Completer(new ElementSaisi { Sorte = "*", Papier = 1234, Provenance = "S" }, null);
        Assert.Equal((null, ""), (complete.Papier, complete.Provenance));
    }

    // Couleurs basculées : pas sur une bobine (13), au plus les couleurs du recto et du verso (1666)
    [Fact]
    public void Couleurs_basculees_controlees()
    {
        var bobine = Complet();
        (bobine.HauteurPapier, bobine.CouleursBascule) = (null, 1);
        Assert.Equal(["CouleursBascule:Pas de couleurs basculées sur une bobine (13)."], ZonesSpctr4(bobine));
        var trop = Complet();
        (trop.CouleursVerso, trop.CouleursBascule) = (1, 2);
        Assert.Equal(["CouleursBascule:Couleurs basculées : au plus les couleurs du recto et du verso (1666)."], ZonesSpctr4(trop));
    }

    // Papier codé : zones vides reprises de sa fiche ; différentes : 1663 ; format différent : 1740
    [Fact]
    public void Papier_code_repris_de_sa_fiche()
    {
        var fiche = new FichePapier("CB", "01", 90, "BL", 640, 900);
        var e = ElementsDossierService.Completer(new ElementSaisi { Papier = 1234, Machine = "H01", Provenance = "N" }, fiche);
        Assert.Equal(("CB", "01", 90, "BL", 640, 900, "F"), (e.Sorte, e.SousSorte, e.Grammage!.Value, e.Coloris, e.LargeurPapier!.Value, e.HauteurPapier!.Value,
            e.FeuilleOuBobine));
        var refs = new ReferencesElement(true, true, true, true, true) { Fiche = fiche };
        Assert.Empty(ZonesSpctr4(e, refs));

        var autreGrammage = e.Copier();
        autreGrammage.Grammage = 135;
        Assert.Equal(["Papier:Sorte, sous-sorte, grammage ou coloris différents de la fiche du papier 1234 (1663)."], ZonesSpctr4(autreGrammage, refs));
        var autreFormat = e.Copier();
        autreFormat.LargeurPapier = 700;
        Assert.Equal(["LargeurPapier:Format différent de celui du papier 1234 (640 × 900) (1740)."], ZonesSpctr4(autreFormat, refs));
    }

    // Seuls les éléments nouveaux ou modifiés passent les règles de SPCTR4 : un ancien élément incomplet (OF ouvert d'après un devis,
    // copie) ne bloque pas l'enregistrement des autres
    [Fact]
    public void Element_ancien_inchange_non_controle_par_SPCTR4()
    {
        var ancien = ElementsDossierService.Normaliser(new ElementSaisi { Ligne = 1, Designation = "Ancien", Sorte = "CB" });
        var modifie = ancien.Copier();
        modifie.Poses = 4;
        var nouveau = ElementsDossierService.Normaliser(Complet());
        Assert.Equal([false, true], ElementsDossierService.Modifies([ancien, nouveau], [ancien]));
        Assert.Equal([true], ElementsDossierService.Modifies([modifie], [ancien]));
        Assert.Empty(ElementsDossierService.Controler([ancien], [Tout], [false]));
        Assert.Contains(ElementsDossierService.Controler([modifie], [Tout], [true]), x => x.Zone == "Machine");
    }

    // Avertissement 2406 : papier hors de la norme du dossier, sauf sous-sorte « ignorer la norme » ; seulement les éléments modifiés
    [Fact]
    public void Papier_hors_norme_signale_sans_bloquer()
    {
        var e = ElementsDossierService.Normaliser(Complet());
        var pefc = new ReferencesElement(true, true, true, true, true) { NormeSousSorte = "PEFC", IgnorerNorme = false };
        Assert.Equal(["nouvel élément : le papier n'est pas à la norme du dossier (FSC) (2406)"],
            ElementsDossierService.Avertissements([e], [pefc], [true], "FSC"));
        Assert.Empty(ElementsDossierService.Avertissements([e], [pefc with { NormeSousSorte = "FSC" }], [true], "FSC"));
        Assert.Empty(ElementsDossierService.Avertissements([e], [pefc with { IgnorerNorme = true }], [true], "FSC"));
        Assert.Empty(ElementsDossierService.Avertissements([e], [pefc], [false], "FSC"));
        Assert.Empty(ElementsDossierService.Avertissements([e], [pefc], [true], ""));
    }

    [Fact]
    public void Normalisation_codes_idem_pages_et_feuille_ou_bobine()
    {
        var e = ElementsDossierService.Normaliser(new ElementSaisi { Sorte = " cb ", Machine = "h01", HauteurPapier = 700, Idem = 0 });
        Assert.Equal(("CB", "H01", 1, 1, "F"), (e.Sorte, e.Machine, e.Idem!.Value, e.Pages!.Value, e.FeuilleOuBobine));
        Assert.Equal("B", ElementsDossierService.Normaliser(new ElementSaisi { Sorte = "CB" }).FeuilleOuBobine);
    }

    [Fact]
    public void References_inconnues_signalees()
    {
        var e = ElementsDossierService.Normaliser(new ElementSaisi { Sorte = "XX", SousSorte = "Y", Papier = 123, Coloris = "Z", Machine = "M99" });
        var erreurs = ElementsDossierService.Controler([e], [new ReferencesElement(false, false, false, false, false)], [false]);
        Assert.Equal(["Sorte", "SousSorte", "Papier", "Coloris", "Machine"], erreurs.Select(x => x.Zone));
    }

    [Fact]
    public void Papier_non_code_et_sans_impression_acceptes() =>
        Assert.Empty(ElementsDossierService.Controler([ElementsDossierService.Normaliser(new ElementSaisi
            {
                Sorte = "CB", Papier = 999999, Machine = "***", Grammage = 90, Provenance = "N",
            })], [new ReferencesElement(true, true, false, true, false)]));

    [Fact]
    public void Valeurs_hors_limites_refusees() =>
        Assert.Equal(["0:Papier", "0:LargeurFini", "0:HauteurPapier", "0:Idem", "0:Plaques"], Zones(new ElementSaisi
        {
            Sorte = "CB", Papier = -5, LargeurFini = 12000, LargeurPapier = 700, HauteurPapier = 10000, Idem = 1000, Plaques = 120,
        }));

    [Fact]
    public void Imposition_reportee_dans_l_element_et_papier_trouve_complete_les_zones_vides()
    {
        var saisi = ElementsDossierService.Normaliser(new ElementSaisi { Ligne = 2, Sorte = "CB", Machine = "H01", Poses = 0, LargeurFini = 210, HauteurFini = 297 });
        var zones = ElementsDossierService.Zones(saisi) with
        {
            Poses = 8, PosesLargeur = 2, PosesHauteur = 4, LargeurTirage = 640, HauteurTirage = 899.5m, LargeurPapier = 650, HauteurPapier = 920,
            CodePapier = 1234, Sens = "L", BordFeuille = 5,
        };
        var e = ElementsDossierService.Appliquer(saisi,
            new ResultatImpositionElement(zones, null, new PapierImpose(1234, "CB", "01", "B", "F", 90, "BL", 650, 920, 12), true));

        Assert.Equal((8, 2, 4, 640, 900, 650, 920, 1234, "L", 5), (e.Poses!.Value, e.PosesLargeur!.Value, e.PosesHauteur!.Value, e.LargeurTirage!.Value,
            e.HauteurTirage!.Value, e.LargeurPapier!.Value, e.HauteurPapier!.Value, e.Papier!.Value, e.SensPoses, e.BordFeuille!.Value));
        Assert.Equal(("CB", "01", 90, "BL", 12), (e.Sorte, e.SousSorte, e.Grammage!.Value, e.Coloris, e.Fournisseur!.Value));
        Assert.Equal(0, saisi.Poses ?? 0);   // l'élément saisi n'est pas modifié
    }

    [Fact]
    public void Outils_inconnus_ou_hors_machine_signales()
    {
        var e = ElementsDossierService.Normaliser(new ElementSaisi { Sorte = "CB", Outil = 12, OutilSupplementaire1 = 13, OutilSupplementaire2 = -1 });
        var erreurs = ElementsDossierService.Controler([e], [new ReferencesElement(true, true, true, true, true, 9059, 9060)], [false]);
        Assert.Equal(["Outil:Outil ou forme de découpe inconnu (9059).", "OutilSupplementaire1:Outil non utilisable sur la machine de l'élément (9060).",
            "OutilSupplementaire2:N° d'outil de 0 à 999 999."], erreurs.Select(x => $"{x.Zone}:{x.Message}"));
    }

    [Fact]
    public void Outil_inchange_non_controle_sauf_si_la_machine_change()
    {
        var enregistre = new ElementSaisi { Ligne = 1, Sorte = "CB", Machine = "H01", Outil = 12 };
        var refus = new ReferencesElement(true, true, true, true, true, 9060);
        var meme = ElementsDossierService.Normaliser(enregistre.Copier());
        var autreMachine = ElementsDossierService.Normaliser(enregistre.Copier());
        autreMachine.Machine = "H02";
        var nouveau = ElementsDossierService.Normaliser(new ElementSaisi { Sorte = "CB", Machine = "H01", Outil = 12 });
        var refs = ElementsDossierService.OutilsInchanges([meme, autreMachine, nouveau], [refus, refus, refus], [enregistre]);
        Assert.Equal([0, 9060, 9060], refs.Select(r => r.Outil));
    }

    // Forme de découpe : pas d'outil supplémentaire (9061), sauf « sans forme » ; un ancien outil supplémentaire inchangé passe,
    // même si la machine change
    [Fact]
    public void Forme_de_decoupe_sans_outil_supplementaire()
    {
        var ok = new ReferencesElement(true, true, true, true, true);
        var forme = ElementsDossierService.Normaliser(new ElementSaisi { Ligne = 1, Sorte = "CB", Machine = "H01", Outil = 4567, OutilSupplementaire1 = 12 });
        var sansForme = ElementsDossierService.Normaliser(new ElementSaisi { Sorte = "CB", Machine = "H01", Outil = 999_999, OutilSupplementaire1 = 12 });
        var refs = ElementsDossierService.FormeSansSupplementaires([forme, sansForme], [ok, ok], "2");
        Assert.Equal([9061, 0], refs.Select(r => r.OutilSupplementaire1));
        Assert.Equal(0, ElementsDossierService.FormeSansSupplementaires([forme], [ok], "1")[0].OutilSupplementaire1);

        var autreMachine = forme.Copier();
        autreMachine.Machine = "H02";
        Assert.Equal(0, ElementsDossierService.OutilsInchanges([autreMachine], [refs[0]], [forme])[0].OutilSupplementaire1);
    }

    [Fact]
    public void Fond_perdu_et_depassant_controles() =>
        Assert.Equal(["0:FondPerdu", "0:Depassant", "0:TypeBascule"],
            Zones(new ElementSaisi { Sorte = "CB", FondPerdu = "X", Depassant = "Z", TypeBascule = "3" }));

    // Poids détaillé (DOS52009) : 10 000 ex. sur 4 poses, gâche 10 %, gâche fixe 100 tours, feuille 1000 × 700 mm à 100 g/m²,
    // tolérance 5 %
    [Fact]
    public void Poids_detaille_comme_DOS52009()
    {
        var p = RecalculElements.Poids(new RecalculElements.Element(0, 1, 4, 0, 100, 0, 700, "UN", "F", 1000, 700, 100, 0),
            new RecalculElements.Dossier(10_000, 1, "", "M", 10, false, Tolerance: 5));
        Assert.Equal(0.07m, p.PoidsFeuille);
        Assert.Equal((2500m, 175m, 1750m), (p.Utile.Tours, p.Utile.Poids, p.Utile.Metres));
        Assert.Equal((100m, 7m, 70m), (p.GacheFixe.Tours, p.GacheFixe.Poids, p.GacheFixe.Metres));
        Assert.Equal((250m, 17.5m, 175m), (p.GacheVariable.Tours, p.GacheVariable.Poids, p.GacheVariable.Metres));
        Assert.Equal((2850m, 199.5m, 1995m, 1995m), (p.Total.Tours, p.Total.Poids, p.Total.Metres, p.Total.MetresCarres));
        Assert.Equal(2987.5m, p.TotalTolere!.Tours);
    }

    [Fact]
    public void Empreinte_change_avec_un_element() =>
        Assert.NotEqual(ElementsDossierService.Empreinte([new ElementSaisi { Ligne = 1, Poses = 4 }]),
            ElementsDossierService.Empreinte([new ElementSaisi { Ligne = 1, Poses = 6 }]));

    // Outils (lot P3c) : dernier élément de la société 22 (outils de FOU001P, contrôle « 1 ») avec un outil ; un outil inexistant
    // est refusé (9059)
    [FactDb2]
    public async Task Outil_relu_et_controle_sur_un_dossier_reel()
    {
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        await using var cmd = Db2Production.Commande(cnx, null, """
            SELECT o.RDOSS, o.F3DCLE FROM NP11F.AB003C o JOIN NP11F.AB001 a ON a.RSOC = o.RSOC AND a.RDOSS = o.RDOSS AND a.CCDCLE = o.F3DCLE
            JOIN NP11F.FOU001P f ON f.RSOC = o.RSOC AND f.ONOUT = o.F3NOUT
            WHERE o.RSOC = 22 AND o.F3NOUT > 0 ORDER BY a.CCDATA DESC, a.CCDATM DESC, a.CCDATJ DESC FETCH FIRST 1 ROW ONLY
            """, []);
        await using var rd = await cmd.ExecuteReaderAsync();
        Assert.True(await rd.ReadAsync());
        var (numero, cle) = (Convert.ToInt32(rd.GetValue(0)), Convert.ToString(rd.GetValue(1))!.Trim());

        var donnees = new ElementsDossierDb2(BaseDeTest.Configuration);
        var lus = await donnees.LireAsync(22, numero, cle, null, default);
        Assert.NotNull(lus);
        Assert.Equal("1", lus.ControleOutil);
        var avecOutil = lus.Elements.First(e => e.Outil > 0);
        Assert.Equal(0, (await donnees.VerifierAsync(22, [avecOutil], lus.ControleOutil, default))[0].Outil);
        var inconnu = avecOutil.Copier();
        inconnu.Outil = 999_998;
        Assert.Equal(9059, (await donnees.VerifierAsync(22, [inconnu], lus.ControleOutil, default))[0].Outil);
    }

    // Société 29 : type de produit 6, contrôle « 2 » (formes de découpe FDD010) ; 999999 = sans forme, accepté
    [FactDb2]
    public async Task Forme_de_decoupe_controlee_dans_FDD010()
    {
        var donnees = new ElementsDossierDb2(BaseDeTest.Configuration);
        var lus = await donnees.LireAsync(29, 26160, "A", null, default);
        Assert.NotNull(lus);
        Assert.Equal("2", lus.ControleOutil);
        Assert.All(lus.Elements, x => Assert.True(x.Poids is { Total.Tours: >= 0 }));   // poids détaillé calculé à la lecture
        var e = lus.Elements[0].Copier();
        e.Outil = 999_999;
        Assert.Equal(0, (await donnees.VerifierAsync(29, [e], lus.ControleOutil, default))[0].Outil);
        e.Outil = 999_998;
        Assert.Equal(9059, (await donnees.VerifierAsync(29, [e], lus.ControleOutil, default))[0].Outil);
    }

    // Dossier complexe 26160/A (société 29, client 411029/1) : élément 1 modifié, un élément ajouté, le dernier supprimé, dans une
    // transaction annulée
    [FactDb2Ecriture]
    public async Task Enregistrement_des_elements_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        var lus = await new ElementsDossierDb2(BaseDeTest.Configuration).LireAsync(29, 26160, "A", null, default);
        Assert.NotNull(lus);
        Assert.True(lus.Elements.Count >= 3);
        var empreinte = ElementsDossierService.Empreinte(lus.Elements);
        var dernier = lus.Elements[^1].Ligne;
        var maximum = lus.Elements.Max(e => e.Ligne);

        var saisis = lus.Elements.Take(lus.Elements.Count - 1).Select(e => e.Copier()).ToList();
        saisis[0].Poses = (saisis[0].Poses ?? 1) + 1;
        saisis[0].Designation = "ESSAI P3A";
        saisis[0].CouleursRecto1 = "NOIR + PANTONE 485";
        saisis.Add(new ElementSaisi { Designation = "AJOUT", Sorte = saisis[0].Sorte, Machine = saisis[0].Machine, Grammage = 90 });
        saisis = [.. saisis.Select(ElementsDossierService.Normaliser)];

        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        async Task<int> Compter(OdbcTransaction? tx, string sql)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, []);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }
        const string dossier = "RSOC = 29 AND RDOSS = 26160 AND F3DCLE = 'A'";
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await ElementsDossierDb2.EnregistrerDansAsync(cnx, tx, b, 29, "ESSAI", 26160, "A", saisis, empreinte, ElementsDossierService.Empreinte,
                DateTime.Now, default);

            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB003 WHERE {dossier} AND F3LIG = {saisis[0].Ligne} AND F3DESI = 'ESSAI P3A' AND F3POSE = {saisis[0].Poses}"));
            Assert.Equal(0, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB003 WHERE {dossier} AND F3LIG = {dernier}"));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB003 WHERE {dossier} AND F3LIG = {maximum + 1} AND F3DESI = 'AJOUT' AND F3NTR > 0"));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB003C WHERE {dossier} AND F3LIG = {maximum + 1}"));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB0031 WHERE {dossier} AND F3LIG = {saisis[0].Ligne} AND F3LBR1 = 'NOIR + PANTONE 485'"));
            Assert.Equal(lus.Elements.Count, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB003 WHERE {dossier}"));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.DOS040 WHERE RSOC = 29 AND RDOSS = 26160 AND HICLE = 'A' AND HITYPM = 'PA' AND HIINAM = 'ESS'"));

            // Une seconde saisie sur l'ancienne lecture est refusée (modification concurrente)
            var ex = await Assert.ThrowsAsync<RegleMetierException>(() => ElementsDossierDb2.EnregistrerDansAsync(cnx, tx, b, 29, "ESSAI", 26160, "A",
                saisis, empreinte, ElementsDossierService.Empreinte, DateTime.Now, default));
            Assert.Contains("modifiés par un autre utilisateur", ex.Message);
        }
        finally
        {
            await tx.RollbackAsync();
        }
        Assert.Equal(1, await Compter(null, $"SELECT COUNT(*) FROM {b}.AB003 WHERE {dossier} AND F3LIG = {dernier}"));
        Assert.Equal(0, await Compter(null, $"SELECT COUNT(*) FROM {b}.AB003 WHERE {dossier} AND F3DESI = 'ESSAI P3A'"));
    }
}
