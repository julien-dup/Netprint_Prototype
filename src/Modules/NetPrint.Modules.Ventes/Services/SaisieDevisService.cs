using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Saisie d'un devis existant (lots S3a, S4a) : ouverture (société de la session, restriction représentant, verrou
// PRTLCK), puis une session par page qui garde le devis en mémoire, ses valeurs d'origine, les boîtes saisies à la
// main et le dernier calcul ; enregistrement par UPDATE ciblé (EnregistrementDevisDb2) et libération du verrou.
// =====================================================================
internal sealed class SaisieDevisService(
    ChargementDevisDb2 chargement, ReferentielsDevis referentiels,
    ComplementsDevisDb2 complements, ConsultationDevisDb2 consultation, EnregistrementDevisDb2 enregistrement,
    CreationDevisDb2 creation, IUtilisateurCourant utilisateur)
{
    // null si le devis n'existe pas ou n'est pas accessible à l'utilisateur ; InvalidOperationException (message à
    // afficher) si la nouvelle version est impossible. Nouvelle version et copie : saisie PROVISOIRE du devis source,
    // rien n'est créé avant l'enregistrement (comme DEV100 : n° provisoire, écriture dans SPSOR).
    public async Task<SessionSaisieDevis?> OuvrirAsync(CleDevis cle, ModeSaisie mode = ModeSaisie.Modifier, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var e = await complements.LireEnteteAsync(u.Societe, cle, ct);
        if (e is null) return null;
        var impose = await consultation.RepresentantImposeAsync(u.Societe, u.Profil, ct);
        if (impose is not null && e.Representant != impose) return null;

        // Devis en commande (DETAG = '*') : simulation seulement, comme DEV100 ; pas de verrou
        var (enCommande, livraisons) = await enregistrement.LireEtatAsync(u.Societe, cle, ct);
        int? versionPrevue = null;
        if (mode == ModeSaisie.NouvelleVersion)
        {
            if (enCommande)
                throw new InvalidOperationException($"Le devis {cle.Libelle} est passé en commande : pas de nouvelle version (comme DEV100). Utilisez Copier.");
            versionPrevue = await creation.ProchaineVersionAsync(u.Societe, cle, ct)
                ?? throw new InvalidOperationException($"Les 9 versions du devis {cle.Numero:00000} existent déjà.");
        }

        // Verrou d'abord, puis empreinte AVANT le chargement : une modification faite entre les deux sera détectée
        // à l'enregistrement (contrôle optimiste), jamais écrasée.
        // Nouvelle version, copie : le devis source n'est pas modifié, pas de verrou (DEV100 le lit sans le bloquer)
        string? detenteur = enCommande || mode != ModeSaisie.Modifier ? "" : await enregistrement.PoserVerrouAsync(u.Societe, cle, u.Profil, ct);
        try
        {
            var empreinte = await enregistrement.LireEmpreinteAsync(u.Societe, cle, ct);
            var referentiel = await referentiels.ObtenirAsync(u.Societe, ct);
            var charge = await Task.Run(() => chargement.Charger(u.Societe, cle, referentiel), ct);
            if (charge is null)
            {
                if (detenteur is null) await enregistrement.LibererVerrouAsync(u.Societe, cle, u.Profil, ct);
                return null;
            }
            var estClient = e.Rcli != 0;
            var entete = new EnteteComplement(cle, estClient,
                estClient ? $"{e.Rgen} {e.Rcli}" : e.Rprosp.ToString(),
                estClient ? e.Cnom : e.Drs,
                e.Dedes1, e.Dedes2);
            return new SessionSaisieDevis(cle, entete, charge, referentiel, mode)
            {
                Societe = u.Societe, Profil = u.Profil, Empreinte = empreinte,
                VerrouDetenu = detenteur is null, DetenteurVerrou = detenteur is "" ? null : detenteur,
                VersionPrevue = versionPrevue, Prospect = estClient ? 0 : e.Rprosp,
                EnCommande = mode == ModeSaisie.Modifier && enCommande,
                SansLivraison = mode == ModeSaisie.Modifier && cle.TypeCout == "C" && livraisons == 0,
            };
        }
        catch
        {
            if (detenteur is null) await enregistrement.LibererVerrouAsync(u.Societe, cle, u.Profil, CancellationToken.None);
            throw;
        }
    }

    // Abandon de la saisie (retour, fermeture de la page ou du circuit) : libère le verrou s'il est détenu
    public async Task LibererAsync(SessionSaisieDevis s)
    {
        if (!s.VerrouDetenu) return;
        s.VerrouDetenu = false;
        await enregistrement.LibererVerrouAsync(s.Societe, s.Cle, s.Profil, CancellationToken.None);
    }

    // null si le devis est enregistré, sinon le message à afficher (rien n'a été écrit)
    public async Task<string?> EnregistrerAsync(SessionSaisieDevis s, CancellationToken ct = default)
    {
        if (s.RaisonNonEnregistrable is { } raison) return raison;
        IssueEnregistrement issue;
        if (s.Mode == ModeSaisie.Modifier)
            issue = await enregistrement.EnregistrerAsync(s.Societe, s.Cle, s.Profil, s.Empreinte, s.Ecriture(), ct);
        else
        {
            // Nouvelle version ou copie : création maintenant, avec les valeurs saisies, en une transaction
            try
            {
                (s.CleCreee, issue) = await creation.CreerAsync(s.Societe, s.Cle, s.Mode == ModeSaisie.Copie, s.Profil, s.Prospect,
                    s.Empreinte, s.Ecriture(), ct);
            }
            catch (InvalidOperationException ex) { return ex.Message; }
        }
        switch (issue)
        {
            case IssueEnregistrement.Enregistre:
                s.VerrouDetenu = false;      // libéré par l'enregistrement
                s.EstEnregistre = true;
                return null;
            case IssueEnregistrement.VerrouPerdu:
                s.VerrouDetenu = false;
                return "Le verrou de saisie a été perdu (supprimé ou repris par un autre poste) : rien n'a été enregistré.";
            case IssueEnregistrement.ModifieAilleurs:
                return "Le devis a été modifié par ailleurs (DEV100 ou un autre poste) depuis l'ouverture de la saisie : rien n'a été enregistré. Rouvrez le devis.";
            default:
                return "Une ligne du devis est introuvable dans la base : rien n'a été enregistré.";
        }
    }
}

// Valeurs d'origine d'un élément (celles qu'on peut modifier au lot S3a)
internal sealed record EtatElement(
    int Quantite, int ElementsIdentiques, int Poses, int Pages,
    int CouleursRecto, int CouleursVerso, int CouleursBascule, string VersoIdentique, int PlaquesDifferentes, int CouleursDifferentes,
    decimal LargeurFini, decimal HauteurFini, decimal Cote3Fini, decimal LargeurTirage, decimal HauteurTirage,
    decimal GacheVariable, int ToursGacheFixe)
{
    public static EtatElement De(ElementDevis e) => new(
        e.Quantite, e.ElementsIdentiques, e.Poses, e.Pages,
        e.CouleursRecto, e.CouleursVerso, e.CouleursBascule, e.VersoIdentique ?? "", e.PlaquesDifferentes, e.CouleursDifferentes,
        e.formatFini?.Largeur ?? 0, e.formatFini?.Hauteur ?? 0, e.formatFini?.Cote3 ?? 0,
        e.formatTirage?.Largeur ?? 0, e.formatTirage?.Hauteur ?? 0,
        e.GacheVariable, e.ToursGacheFixe);

    // Données lues par les précalculs (PRECALC) : leur modification les fait recalculer (indicateur *IN31 de DEV100)
    public bool PrecalculsAModifier(EtatElement autre) =>
        Poses != autre.Poses || Pages != autre.Pages || CouleursRecto != autre.CouleursRecto || CouleursVerso != autre.CouleursVerso
        || CouleursBascule != autre.CouleursBascule || VersoIdentique != autre.VersoIdentique
        || PlaquesDifferentes != autre.PlaquesDifferentes || CouleursDifferentes != autre.CouleursDifferentes
        || LargeurFini != autre.LargeurFini || HauteurFini != autre.HauteurFini || Cote3Fini != autre.Cote3Fini
        || LargeurTirage != autre.LargeurTirage || HauteurTirage != autre.HauteurTirage;
}

// Conditions de livraison du devis (écran 2 de DEV100, D5000F), lot S3b-1b
internal sealed record EtatLivraison(string Enlevement, string TypePort, int Transporteur, int Lieux, string TypeAdresse,
    int Fractions, int Espacement, string Facturation)
{
    public static EtatLivraison De(Devis d) => new((d.enlevementAlivrer ?? "").Trim(), (d.typePort ?? "").Trim(), d.transporteur?.Id ?? 0,
        d.nombreLieuxLivraison, (d.DestinationFacturation ?? "").Trim(), d.FractionLivraisons, d.EspacementMois, (d.ModeFacturation ?? "").Trim());

    public void Appliquer(Devis d)
    {
        d.enlevementAlivrer = Enlevement; d.typePort = TypePort;
        d.transporteur ??= new Transporteur();
        d.transporteur.Id = Transporteur;
        d.nombreLieuxLivraison = Lieux; d.DestinationFacturation = TypeAdresse;
        d.FractionLivraisons = Fractions; d.EspacementMois = Espacement; d.ModeFacturation = Facturation;
    }
}

// Valeurs d'origine des boîtes d'une ligne
internal sealed record EtatLigne(decimal Nombre, decimal Temps, decimal Cadence, decimal Quantite, decimal Diviseur)
{
    public static EtatLigne De(LigneFabrication l) => new(l.Nombre, l.TempsUnitaire, l.Cadence, l.Quantite, l.Diviseur);

    public decimal Boite(char b) => b switch { 'N' => Nombre, 'T' => Temps, 'C' => Cadence, 'Q' => Quantite, _ => Diviseur };
}

// Saisie d'un devis existant, ou saisie provisoire d'une nouvelle version / d'une copie (créée à l'enregistrement)
internal enum ModeSaisie { Modifier, NouvelleVersion, Copie }

internal sealed class SessionSaisieDevis
{
    private readonly ReferentielDevis referentiel;
    private readonly Dictionary<ElementDevis, EtatElement> origineElements = [];
    private readonly Dictionary<LigneFabrication, EtatLigne> origineLignes = [];
    private readonly Dictionary<RubriqueChoisie, decimal[]> origineReponses = [];
    private readonly Dictionary<(int Element, int Ligne), ValeursEnregistreesLigne> tauxEnregistres;
    private readonly HashSet<(LigneFabrication Ligne, char Boite)> boitesSaisies = [];
    private readonly int quantiteOrigine;
    private readonly List<LivraisonDevis> origineLivraisons;
    private readonly EtatLivraison origineEntete;

    public SessionSaisieDevis(CleDevis cle, EnteteComplement entete, DevisCharge charge, ReferentielDevis referentiel,
        ModeSaisie mode = ModeSaisie.Modifier)
    {
        Cle = cle;
        Mode = mode;
        Entete = entete;
        Charge = charge;
        this.referentiel = referentiel;
        quantiteOrigine = charge.Devis.Quantite;
        // Livraisons : copie : aucune (à saisir dans l'onglet Livraison, comme DEV100 qui les reconstruit)
        origineLivraisons = mode == ModeSaisie.Copie ? [] : charge.LignesLivraisonDevis.Select(l => l.Copie()).ToList();
        Livraisons = origineLivraisons.Select(l => l.Copie()).ToList();
        origineEntete = EtatLivraison.De(charge.Devis);
        tauxEnregistres = charge.Enregistre.Lignes.GroupBy(x => (x.Element, x.Ligne)).ToDictionary(g => g.Key, g => g.First());
        // Premier calcul AVANT de relever les valeurs d'origine : le moteur complète les boîtes vides (précalculs,
        // temps et cadence standard) et la gâche automatique ; ce n'est pas une modification de l'utilisateur.
        Recalculer();
        Origine = Resultat;
        foreach (var e in MoteurDevis.TousLesElements(Devis))
        {
            origineElements[e] = EtatElement.De(e);
            foreach (var l in MoteurDevis.Lignes(e)) origineLignes[l] = EtatLigne.De(l);
            foreach (var r in e.EtapesProcess.SelectMany(x => x.RubriquesChoisies)) origineReponses[r] = (decimal[])r.Reponses.Clone();
        }
    }

    // ---------- Enregistrement (lot S4a) ----------
    public int Societe { get; init; }
    public string Profil { get; init; } = "";
    public string Empreinte { get; init; } = "";
    public bool VerrouDetenu { get; internal set; }
    public string? DetenteurVerrou { get; init; }
    public bool EstEnregistre { get; internal set; }
    public bool EnCommande { get; init; }
    public bool SansLivraison { get; init; }

    // ---------- Livraisons (lot S3b-1b) ----------
    public List<LivraisonDevis> Livraisons { get; }
    public int RouteurClient => Charge.RouteurClient;
    public ReferentielPort ReferentielPort => referentiel.Port;
    public EtatLivraison OrigineEnteteLivraison => origineEntete;
    public LivraisonDevis? OrigineLivraison(LivraisonDevis l) => l.Rrn == 0 ? null : origineLivraisons.FirstOrDefault(o => o.Rrn == l.Rrn);

    private static (decimal, string, int, int, string, string, string, string, string, string, string, string, string) Donnees(LivraisonDevis l) =>
        (l.Quantite, l.Departement.Trim(), l.Bareme, l.Transporteur, l.FormeJuridique.Trim(), l.RaisonSociale.Trim(), l.Rue1.Trim(),
         l.Rue2.Trim(), l.CodePostal.Trim(), l.Ville.Trim(), l.Observation1.Trim(), l.Observation2.Trim(), l.Observation3.Trim());

    public bool LivraisonModifiee(LivraisonDevis l) => OrigineLivraison(l) is not { } o || Donnees(o) != Donnees(l);

    // SMODIF de DEV100 : quantité du devis, type d'adresse, nombre de lieux, fractions, ou critères du port d'une livraison
    public bool LivraisonsModifiees
    {
        get
        {
            var e = EtatLivraison.De(Devis);
            return QuantiteModifiee || e.TypeAdresse != origineEntete.TypeAdresse || e.Lieux != origineEntete.Lieux
                || e.Fractions != origineEntete.Fractions || Livraisons.Count != origineLivraisons.Count
                || Livraisons.Any(l => OrigineLivraison(l) is not { } o || l.CriteresPortDifferents(o));
        }
    }

    private int ModificationsLivraison
    {
        get
        {
            var e = EtatLivraison.De(Devis);
            var o = origineEntete;
            int n = (e.Enlevement != o.Enlevement ? 1 : 0) + (e.TypePort != o.TypePort ? 1 : 0) + (e.Transporteur != o.Transporteur ? 1 : 0)
                + (e.Lieux != o.Lieux ? 1 : 0) + (e.TypeAdresse != o.TypeAdresse ? 1 : 0) + (e.Fractions != o.Fractions ? 1 : 0)
                + (e.Espacement != o.Espacement ? 1 : 0) + (e.Facturation != o.Facturation ? 1 : 0);
            return n + Livraisons.Count(LivraisonModifiee) + origineLivraisons.Count(x => Livraisons.All(l => l.Rrn != x.Rrn));
        }
    }

    // Contrôles de DEV100 (écran 2 conditions de livraison, écran 3 adresses : SPCTL3), devis client ou prospect
    public IReadOnlyList<string> ErreursLivraison
    {
        get
        {
            var erreurs = new List<string>();
            if (Cle.TypeCout != "C") return erreurs;
            var e = EtatLivraison.De(Devis);
            if (e.Enlevement is not ("A" or "E")) { erreurs.Add("Enlèvement (E) ou à livrer (A) obligatoire (551)"); return erreurs; }
            if (e.Enlevement == "E") return erreurs;
            if (e.TypePort is not ("D" or "A" or "F")) erreurs.Add("Port : dû (D), avancé (A) ou franco (F) (552)");
            if (e.Transporteur != 0 && !referentiel.Port.Transporteurs.ContainsKey(e.Transporteur)) erreurs.Add($"Transporteur {e.Transporteur} inconnu ou inactif (1032)");
            if (e.Lieux == 0) erreurs.Add("Nombre de lieux de livraison obligatoire (553)");
            if (e.TypeAdresse is not ("F" or "L" or "R" or "C")) erreurs.Add("Type d'adresse : facturation (F), livraison (L), routeur (R) ou combiné (C) (575)");
            else if (e.TypeAdresse == "R" && RouteurClient == 0) erreurs.Add("Adresse routeur : le client n'a pas de code routeur sur sa fiche (62)");
            if (e.Fractions == 0) erreurs.Add("Nombre de fractions de livraison obligatoire (556)");
            else
            {
                var stocke = Devis.productionStockee;
                if ((e.Fractions > 1 && e.Espacement == 0 && !stocke) || (e.Fractions == 1 && e.Espacement > 0 && !stocke) || (e.Espacement == 0 && stocke))
                    erreurs.Add("Espacement en mois incompatible avec le nombre de fractions (603)");
            }
            if (e.Facturation is not ("1" or "2" or "3")) erreurs.Add("Facturation totale (1), à chaque livraison (2) ou multi-échéance (3) (574)");

            int adresses = 0;
            decimal total = 0;
            foreach (var l in Livraisons.Where(x => !x.Vide && x.Quantite != 0))
            {
                if (l.Bareme is < 1 or > 3) erreurs.Add($"Livraison « {Libelle(l)} » : barème de transport 1, 2 ou 3 (1077)");
                if (!referentiel.Port.Zones.ContainsKey(l.Departement.Trim())) erreurs.Add($"Livraison « {Libelle(l)} » : département / zone « {l.Departement} » inconnu (1276)");
                adresses++;
                total += l.Quantite;
            }
            if (adresses != e.Lieux) erreurs.Add($"{adresses} adresse(s) livrée(s) pour {e.Lieux} lieu(x) de livraison (573)");
            if (total != Devis.Quantite) erreurs.Add($"Somme des quantités livrées ({total:N0}) différente de la quantité du devis ({Devis.Quantite:N0}) (572)");
            return erreurs;
        }
    }

    private static string Libelle(LivraisonDevis l) => l.RaisonSociale.Trim() is { Length: > 0 } rs ? rs : $"{l.CodePostal} {l.Ville}".Trim();

    public void LivraisonChange()
    {
        // DEV100 : plusieurs lieux avec l'adresse de facturation deviennent « combiné »
        if (Devis.nombreLieuxLivraison > 1 && (Devis.DestinationFacturation ?? "").Trim() == "F") Devis.DestinationFacturation = "C";
        Recalculer();
    }

    // Enlèvement client : plus de port, de transporteur, de lieux ni de type d'adresse (DEV100)
    public void ChangerEnlevement(string valeur)
    {
        Devis.enlevementAlivrer = valeur;
        if (valeur == "E")
        {
            Devis.typePort = ""; Devis.nombreLieuxLivraison = 0; Devis.DestinationFacturation = "";
            if (Devis.transporteur is not null) Devis.transporteur.Id = 0;
        }
        Recalculer();
    }

    public void AjouterLivraison()
    {
        Livraisons.Add(new LivraisonDevis { Bareme = 1, Transporteur = Devis.transporteur?.Id ?? 0 });
        Recalculer();
    }

    public void SupprimerLivraison(LivraisonDevis l)
    {
        Livraisons.Remove(l);
        Recalculer();
    }

    // ---------- Nouvelle version et copie (lot S4b) ----------
    public ModeSaisie Mode { get; }
    public int? VersionPrevue { get; init; }        // nouvelle version : n° qui sera créé (recalculé à l'enregistrement)
    public int Prospect { get; init; }              // copie d'un devis prospect : AX00F.DNBDEV + 1
    public CleDevis? CleCreee { get; internal set; }

    // null si le devis peut être enregistré, sinon la raison (affichée en bulle du bouton)
    public string? RaisonNonEnregistrable =>
        EstEnregistre ? "Le devis a été enregistré"
        : EnCommande ? "Devis passé en commande : modification refusée, comme DEV100 (simulation seulement)"
        : Mode == ModeSaisie.Modifier && !VerrouDetenu ? (DetenteurVerrou is null ? "Saisie terminée : rouvrez le devis pour le modifier" : $"Devis en cours de modification par {DetenteurVerrou} : simulation seulement")
        : ErreursLivraison.FirstOrDefault() is { } erreur ? $"Livraison : {erreur}"
        : Resultat.Pied is not { MethodePortee: true } ? "Méthode de calcul non encore portée : enregistrement impossible"
        : Mode == ModeSaisie.Modifier && NombreModifications == 0 && !TauxActuels ? "Aucune modification à enregistrer"
        : null;

    // Valeurs à écrire : données saisies et résultats du dernier calcul
    public EcritureDevis Ecriture()
    {
        var r = Resultat;
        var p = r.Pied!;
        var pied = new EcriturePied(r.Pra, p.FraisGeneraux, p.FraisCommerciaux, p.Escompte, p.Ristourne, p.MajorationReglement,
            p.FraisFinanciers, p.FraisStockage, p.FraisAdministratifs, p.FraisManutention, p.PrixRevient, p.PvMiniUv, p.PvConseilleUv,
            r.PoidsPapier);

        var elements = Devis.Elements.Select(e =>
        {
            var q = r.Quantites.TryGetValue(e, out var qe) ? qe : QuantitesElement.Vide;
            var o = EtatElement.De(e);
            return new EcritureElement(e.Id, o.Quantite, o.ElementsIdentiques, o.Poses, o.Pages, o.CouleursRecto, o.CouleursVerso,
                o.CouleursBascule, o.VersoIdentique, o.PlaquesDifferentes, o.CouleursDifferentes,
                o.LargeurFini, o.HauteurFini, o.Cote3Fini, o.LargeurTirage, o.HauteurTirage, o.GacheVariable,
                q.Ntr, q.Ntrg, q.Ntrm, q.Nml, q.Pdsp);
        }).ToList();

        var lignes = new List<EcritureLigne>();
        foreach (var e in MoteurDevis.TousLesElements(Devis))
        {
            // Réponses : celles de la rubrique de la ligne (DDRES1 à DDRES5 sont répétées sur chaque ligne de la rubrique)
            var reponses = new Dictionary<LigneFabrication, decimal[]>();
            foreach (var rubc in e.EtapesProcess.SelectMany(x => x.RubriquesChoisies).Where(x => x.rubrique is not null))
                foreach (var l in rubc.LignesFabrication) reponses[l] = rubc.Reponses;
            foreach (var l in MoteurDevis.Lignes(e))
            {
                if (l.NumeroLigne <= 0) continue;
                // Taux horaires : seulement pour une opération (DDPRMA / DDPRMO inchangés sur les autres lignes)
                (decimal Machine, decimal MainOeuvre)? taux = l is LigneFabricationOperation { operationMachine: not null } ? Taux(l) : null;
                var res = r.Lignes.GetValueOrDefault(l);
                lignes.Add(new EcritureLigne(e.Id, l.NumeroLigne, l.Nombre, l.TempsUnitaire, l.Cadence, l.Quantite, l.Diviseur,
                    reponses.GetValueOrDefault(l), taux?.Machine, taux?.MainOeuvre, res?.Base, res?.Resultat, res?.ResultatMp, res?.Valeur));
            }
        }
        // Livraisons (SPSOR de DEV100) : seules celles d'un devis « à livrer » avec quantité, barème et département sont
        // écrites, avec le port du dernier calcul ; les autres lignes enregistrées sont supprimées
        var aLivrer = (Devis.enlevementAlivrer ?? "").Trim() == "A";
        var ports = r.Livraisons?.Livraisons;
        var livraisons = new List<EcritureLivraison>();
        for (var i = 0; i < Livraisons.Count; i++)
        {
            var l = Livraisons[i];
            if (!aLivrer || l.Quantite == 0 || l.Bareme == 0 || l.Departement.Trim() == "") continue;
            var calc = ports is not null && i < ports.Count ? ports[i] : l.Port();
            livraisons.Add(new EcritureLivraison(l.Rrn, calc.Transporteur, calc.UnitePrix, calc.MontantPort, calc.MontantPortMillePlus,
                calc.PoidsALivrer, calc.PoidsPayantPour)
            {
                Priorite = l.Priorite, Quantite = l.Quantite, Departement = l.Departement.Trim(), Bareme = l.Bareme,
                FormeJuridique = l.FormeJuridique, RaisonSociale = l.RaisonSociale, Rue1 = l.Rue1, Rue2 = l.Rue2,
                CodePostal = l.CodePostal, Ville = l.Ville, Observation1 = l.Observation1, Observation2 = l.Observation2,
                Observation3 = l.Observation3,
            });
        }
        var supprimees = origineLivraisons.Where(o => o.Rrn != 0 && livraisons.All(l => l.Rrn != o.Rrn)).Select(o => o.Rrn).ToList();
        var etat = EtatLivraison.De(Devis);
        var entete = new EcritureEnteteLivraison(Devis.Quantite, etat.Enlevement, etat.TypePort, etat.Transporteur, etat.Lieux,
            etat.TypeAdresse, etat.Fractions, etat.Espacement, etat.Facturation);
        return new EcritureDevis(pied, elements, lignes, livraisons) { Entete = entete, LivraisonsSupprimees = supprimees };
    }

    public CleDevis Cle { get; }
    public EnteteComplement Entete { get; }
    public DevisCharge Charge { get; }
    public Devis Devis => Charge.Devis;
    public ValeursEnregistreesDevis Enregistre => Charge.Enregistre;

    // Valorisation des opérations : taux enregistrés dans le devis (par défaut, pour retrouver les montants de DEV100)
    // ou taux actuels du paramétrage (comme DEV100 lorsqu'il recalcule un devis modifié)
    public bool TauxActuels { get; private set; }

    public ResultatCalculDevis Resultat { get; private set; } = default!;
    public ResultatCalculDevis Origine { get; private set; } = default!;

    public IEnumerable<ElementDevis> Elements => MoteurDevis.TousLesElements(Devis);

    // ---------- Modifications ----------
    public bool QuantiteModifiee => Devis.Quantite != quantiteOrigine;
    public int QuantiteOrigine => quantiteOrigine;

    public EtatElement OrigineElement(ElementDevis e) => origineElements[e];
    public bool ElementModifie(ElementDevis e) => origineElements.TryGetValue(e, out var o) && o != EtatElement.De(e);

    public EtatLigne? OrigineLigne(LigneFabrication l) => origineLignes.GetValueOrDefault(l);
    public bool BoiteModifiee(LigneFabrication l, char b) =>
        origineLignes.TryGetValue(l, out var o) && o.Boite(b) != EtatLigne.De(l).Boite(b);
    public bool BoiteSaisie(LigneFabrication l, char b) => boitesSaisies.Contains((l, b));

    public decimal ReponseOrigine(RubriqueChoisie r, int i) => origineReponses.TryGetValue(r, out var o) ? o[i] : 0;

    public int NombreModifications =>
        (QuantiteModifiee ? 1 : 0) + ModificationsLivraison
        + origineElements.Count(x => x.Value != EtatElement.De(x.Key))
        + boitesSaisies.Count
        + origineReponses.Sum(x => x.Value.Where((v, i) => v != x.Key.Reponses[i]).Count());

    public void ModifierQuantite(int quantite)
    {
        if (quantite <= 0) return;
        Devis.Quantite = quantite;
        // DEV100 : adresse de facturation ou routeur, la première livraison suit la quantité du devis
        if ((Devis.enlevementAlivrer ?? "").Trim() == "A" && (Devis.DestinationFacturation ?? "").Trim() is "F" or "R" && Livraisons.Count > 0)
            Livraisons[0].Quantite = quantite;
        Recalculer();
    }

    // Modification d'une donnée de l'élément (la page a déjà affecté la valeur) : nouveau calcul
    public void ElementChange() => Recalculer();

    public void SaisirBoite(LigneFabrication l, char b, decimal valeur)
    {
        switch (b)
        {
            case 'N': l.Nombre = valeur; break;
            case 'T': l.TempsUnitaire = valeur; break;
            case 'C': l.Cadence = valeur; break;
            case 'Q': l.Quantite = valeur; break;
            default: l.Diviseur = valeur; break;
        }
        // Une boîte remise à sa valeur d'origine redevient « calculée »
        if (origineLignes.TryGetValue(l, out var o) && o.Boite(b) == valeur) boitesSaisies.Remove((l, b));
        else boitesSaisies.Add((l, b));
        Recalculer();
    }

    public void SaisirReponse(RubriqueChoisie r, int i, decimal valeur)
    {
        r.Reponses[i] = valeur;
        Recalculer();
    }

    public void ChangerTaux(bool actuels)
    {
        TauxActuels = actuels;
        Recalculer();
    }

    // Retour aux valeurs d'origine (sans relire la base)
    public void Annuler()
    {
        Devis.Quantite = quantiteOrigine;
        foreach (var (e, o) in origineElements)
        {
            e.Quantite = o.Quantite; e.ElementsIdentiques = o.ElementsIdentiques; e.Poses = o.Poses; e.Pages = o.Pages;
            e.CouleursRecto = o.CouleursRecto; e.CouleursVerso = o.CouleursVerso; e.CouleursBascule = o.CouleursBascule;
            e.VersoIdentique = o.VersoIdentique; e.RectoVersoIdentique = o.VersoIdentique == "O";
            e.PlaquesDifferentes = o.PlaquesDifferentes; e.CouleursDifferentes = o.CouleursDifferentes;
            if (e.formatFini is not null) { e.formatFini.Largeur = o.LargeurFini; e.formatFini.Hauteur = o.HauteurFini; e.formatFini.Cote3 = o.Cote3Fini; }
            if (e.formatTirage is not null) { e.formatTirage.Largeur = o.LargeurTirage; e.formatTirage.Hauteur = o.HauteurTirage; }
            e.GacheVariable = o.GacheVariable; e.ToursGacheFixe = o.ToursGacheFixe;
        }
        foreach (var (l, o) in origineLignes)
        {
            l.Nombre = o.Nombre; l.TempsUnitaire = o.Temps; l.Cadence = o.Cadence; l.Quantite = o.Quantite; l.Diviseur = o.Diviseur;
        }
        foreach (var (r, o) in origineReponses) Array.Copy(o, r.Reponses, o.Length);
        boitesSaisies.Clear();
        origineEntete.Appliquer(Devis);
        Livraisons.Clear();
        Livraisons.AddRange(origineLivraisons.Select(l => l.Copie()));
        Recalculer();
    }

    // ---------- Calcul ----------
    public void Recalculer()
    {
        Resultat = CalculDevis.Executer(Devis, referentiel, Charge.PerteBobine, Enregistre.Port, Enregistre.Taux, Taux,
            e => origineElements.TryGetValue(e, out var o) && o.PrecalculsAModifier(EtatElement.De(e)),
            BoiteSaisie,
            Livraisons.Select(l => l.Port()).ToList(), Enregistre.PoidsPapier, LivraisonsModifiees);
    }

    private (decimal Machine, decimal MainOeuvre) Taux(LigneFabrication l)
    {
        if (l is not LigneFabricationOperation { operationMachine: { } op }) return (0, 0);
        if (!TauxActuels && tauxEnregistres.TryGetValue((l.Element?.Id ?? 0, l.NumeroLigne), out var en) && l.NumeroLigne > 0)
            return (en.TauxMachine, en.TauxMainOeuvre);
        return (op.TauxHoraireMachine, op.TauxHoraireMO);
    }
}
