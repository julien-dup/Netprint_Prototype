using NetPrint.Socle;
using NetPrint.Socle.Droits;

namespace NetPrint.Noyau.Droits.Nouveau;

// =====================================================================
// Espace Administration, modifications (conception § 5.4, 5.5, 5.8) : régler ce qu'un utilisateur est sur une société
// (portée, services et niveaux, exceptions personnelles). L'écran envoie l'état voulu d'un bloc ; le service en déduit les
// changements, les contrôle, les écrit et les trace (DRTHIS) dans la même transaction.
// Règles :
//   - droit « administration.utilisateurs » et société dans le périmètre de l'administrateur (jamais hors de ses sociétés) ;
//   - personne ne se retire son propre droit d'administration, et le dernier administrateur d'une société le reste ;
//   - le modèle obtenu doit rester cohérent (ModeleNouveau.Erreurs) ;
//   - le premier changement écrit rend la reprise de l'ancien système non rejouable (ModeleNouveauDb2) : l'écran le dit
//     avant d'enregistrer (RepriseRejouableAsync).
// Tant que Droits:Modele vaut Ancien, ces réglages préparent la bascule : ils ne s'appliquent pas encore.
// =====================================================================
public sealed partial class AdministrationDroitsService
{
    // Vrai tant qu'aucun changement n'a été fait à l'administration : le prochain enregistrement fermera la reprise
    public async Task<bool> RepriseRejouableAsync(CancellationToken ct = default)
    {
        await ExigerAsync(ct);
        return await _tables.AdministreDepuisAsync(ct) is null;
    }

    // Ce que donnerait le réglage, sans rien écrire : présence, services, exceptions et droits résultants de la société
    public async Task<PresenceFiche> ApercuAsync(int utilisateur, int societe, ReglageSociete voulu, CancellationToken ct = default)
    {
        var perimetre = await PerimetreAsync(ct);
        ExigerSociete(perimetre, societe);
        var m = await _tables.LireAsync(ct);
        var (apres, changements) = Appliquer(m, utilisateur, societe, voulu, _catalogue.Tous);
        // Ce que l'enregistrement refuserait est refusé dès l'aperçu
        var moi = await _courant.LireAsync();
        if (changements.Count > 0) ControlerAdministration(m, apres, societe, utilisateur, moi.Societe, moi.Profil);
        return FichePresence(apres, SourceCommeActif(apres, utilisateur), apres.Presences.Single(p => p.Utilisateur == utilisateur && p.Societe == societe),
            _catalogue.Tous, perimetre.Noms);
    }

    // Enregistre le réglage ; renvoie le nombre de changements écrits (0 = rien à enregistrer).
    // lu : le réglage que l'administrateur avait sous les yeux ; s'il a changé depuis (autre administrateur), rien n'est
    // écrit : l'état voulu d'un bloc effacerait sinon, sans le dire, ce que l'autre vient de donner.
    public async Task<int> EnregistrerAsync(int utilisateur, int societe, ReglageSociete lu, ReglageSociete voulu, CancellationToken ct = default)
    {
        var perimetre = await PerimetreAsync(ct);
        ExigerSociete(perimetre, societe);
        var moi = await _courant.LireAsync();
        return await _tables.EcrireChangementsAsync(utilisateur, societe, moi.Profil, moi.Societe, m =>
        {
            ExigerInchange(m, utilisateur, societe, lu);
            var (apres, changements) = Appliquer(m, utilisateur, societe, voulu, _catalogue.Tous);
            if (changements.Count > 0) ControlerAdministration(m, apres, societe, utilisateur, moi.Societe, moi.Profil);
            return changements;
        }, ct);
    }

    public const string MessageConcurrence = "Ces droits ont été modifiés entre-temps : rouvrez la fiche.";

    // Le réglage en base est-il encore celui que l'administrateur a lu ?
    internal static void ExigerInchange(ModeleNouveau m, int utilisateur, int societe, ReglageSociete lu)
    {
        if (m.Presences.FirstOrDefault(p => p.Utilisateur == utilisateur && p.Societe == societe) is not { } presence
            || presence.Portee != lu.Portee
            || !m.Affectations.Where(a => a.Utilisateur == utilisateur && a.Societe == societe).Select(a => (a.Service, a.Niveau)).Order()
                .SequenceEqual(lu.Services.Select(s => (s.Service, s.Niveau)).Order())
            || !m.Exceptions.Where(e => e.Utilisateur == utilisateur && e.Societe == societe).Select(e => (e.Droit, e.EnPlus)).Order()
                .SequenceEqual(lu.Exceptions.Select(e => (e.Droit, e.EnPlus)).Order()))
            throw new RegleMetierException(MessageConcurrence);
    }

    private static void ExigerSociete(Perimetre perimetre, int societe)
    {
        if (!Dans(perimetre.Societes, societe))
            throw new AccesRefuseException($"Vous n'administrez pas la société {societe}.");
    }

    // Le modèle après le réglage, et les changements qui y mènent. Refuse (RegleMetierException) un réglage impossible.
    internal static (ModeleNouveau Apres, IReadOnlyList<ChangementDroits> Changements) Appliquer(ModeleNouveau m, int utilisateur, int societe,
        ReglageSociete voulu, IReadOnlyList<Droit> catalogue)
    {
        if (m.Presences.FirstOrDefault(p => p.Utilisateur == utilisateur && p.Societe == societe) is not { } presence)
            throw new RegleMetierException($"Cet utilisateur n'est pas présent sur la société {societe} : rouvrez sa fiche.");
        if (!Enum.IsDefined(voulu.Portee)) throw new RegleMetierException("Portée inconnue.");
        var noms = m.Services.ToDictionary(s => s.Id, s => s.Nom);
        if (voulu.Services.FirstOrDefault(s => !noms.ContainsKey(s.Service)) is { } inconnu)
            throw new RegleMetierException($"Le service {inconnu.Service} n'existe plus : rouvrez la fiche.");
        if (voulu.Services.Any(s => !Enum.IsDefined(s.Niveau))) throw new RegleMetierException("Niveau inconnu.");
        if (voulu.Services.GroupBy(s => s.Service).FirstOrDefault(g => g.Count() > 1) is { } deuxFois)
            throw new RegleMetierException($"Le service {noms[deuxFois.Key]} est donné deux fois.");
        if (voulu.Exceptions.GroupBy(e => e.Droit, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } doublon)
            throw new RegleMetierException($"Le droit {doublon.Key} a deux exceptions : une seule par droit.");

        var libelles = catalogue.ToDictionary(d => d.Code, d => d.Libelle, StringComparer.Ordinal);
        string Libelle(string droit) => libelles.GetValueOrDefault(droit, droit);
        var changements = new List<ChangementDroits>();

        if (voulu.Portee != presence.Portee)
            changements.Add(new ChangementDroits.PorteeChangee(voulu.Portee, LibellePortee(presence.Portee), LibellePortee(voulu.Portee)));

        var avant = m.Affectations.Where(a => a.Utilisateur == utilisateur && a.Societe == societe).ToDictionary(a => a.Service, a => a.Niveau);
        var voulus = voulu.Services.ToDictionary(s => s.Service, s => s.Niveau);
        foreach (var (service, niveau) in avant.OrderBy(a => noms.GetValueOrDefault(a.Key, ""), StringComparer.CurrentCultureIgnoreCase))
            if (!voulus.TryGetValue(service, out var nouveau)) changements.Add(new ChangementDroits.ServiceRetire(service, noms.GetValueOrDefault(service, service.ToString()), niveau));
            else if (nouveau != niveau) changements.Add(new ChangementDroits.NiveauChange(service, nouveau, noms[service], niveau));
        foreach (var s in voulu.Services.Where(s => !avant.ContainsKey(s.Service)))
            changements.Add(new ChangementDroits.ServiceAjoute(s.Service, s.Niveau, noms[s.Service]));

        var exceptionsAvant = m.Exceptions.Where(e => e.Utilisateur == utilisateur && e.Societe == societe).ToDictionary(e => e.Droit, e => e.EnPlus, StringComparer.Ordinal);
        var exceptionsVoulues = voulu.Exceptions.ToDictionary(e => e.Droit, e => e.EnPlus, StringComparer.Ordinal);
        foreach (var (droit, enPlus) in exceptionsAvant.OrderBy(e => e.Key, StringComparer.Ordinal))
            if (!exceptionsVoulues.TryGetValue(droit, out var nouveau)) changements.Add(new ChangementDroits.ExceptionRetiree(droit, enPlus) { Sujet = $"Exception {Libelle(droit)}" });
            else if (nouveau != enPlus) changements.Add(new ChangementDroits.SensChange(droit, nouveau) { Sujet = $"Exception {Libelle(droit)}" });
        foreach (var e in voulu.Exceptions.Where(e => !exceptionsAvant.ContainsKey(e.Droit)))
        {
            // Une exception nouvelle porte sur un droit du catalogue ; une ancienne, sur un droit disparu, peut rester ou partir
            if (!libelles.ContainsKey(e.Droit)) throw new RegleMetierException($"Le droit {e.Droit} n'existe pas.");
            changements.Add(new ChangementDroits.ExceptionAjoutee(e.Droit, e.EnPlus) { Sujet = $"Exception {Libelle(e.Droit)}" });
        }

        var apres = m.Copier();
        apres.Presences[apres.Presences.IndexOf(presence)] = presence with { Portee = voulu.Portee };
        apres.Affectations.RemoveAll(a => a.Utilisateur == utilisateur && a.Societe == societe);
        apres.Affectations.AddRange(voulu.Services.Select(s => new Affectation(utilisateur, societe, s.Service, s.Niveau)));
        apres.Exceptions.RemoveAll(e => e.Utilisateur == utilisateur && e.Societe == societe);
        apres.Exceptions.AddRange(voulu.Exceptions.Select(e => new ExceptionDroit(utilisateur, societe, e.Droit, e.EnPlus)));
        if (apres.Erreurs() is { Count: > 0 } erreurs) throw new RegleMetierException("Réglage impossible : " + string.Join(" ", erreurs.Take(5)));
        return (apres, changements);
    }

    // Personne ne se retire son propre droit d'administration ; le dernier administrateur d'une société le reste (§ 5.8).
    // Jugé dans le nouveau modèle, sur la société réglée ; moi = la présence (société et code) de la session.
    internal static void ControlerAdministration(ModeleNouveau avant, ModeleNouveau apres, int societe, int utilisateur, int maSociete, string monCode)
    {
        const string droit = DroitsNoyau.Utilisateurs;
        var sAvant = new SourceDroitsNouvelle(avant);
        var sApres = new SourceDroitsNouvelle(apres);
        // Moi : par ma présence, même désactivé dans le nouveau modèle (en position Ancien je reste connecté)
        var code = monCode.Trim().ToUpperInvariant();
        var moi = avant.Presences.FirstOrDefault(p => p.Societe == maSociete && p.Code.Trim().ToUpperInvariant() == code)?.Utilisateur;
        var cible = avant.Presences.First(p => p.Utilisateur == utilisateur && p.Societe == societe);
        if (!sAvant.Peut(societe, cible.Code, droit) || sApres.Peut(societe, cible.Code, droit)) return;   // il ne perd pas ce droit (ou est désactivé)
        if (moi == utilisateur) throw new RegleMetierException("Vous ne pouvez pas vous retirer votre propre droit d'administration.");
        if (!apres.Presences.Any(p => p.Societe == societe && sApres.Peut(societe, p.Code, droit)))
            throw new RegleMetierException($"Ce réglage retirerait son droit au dernier administrateur de la société {societe}.");
    }

    public static string LibellePortee(PorteeReglee portee) => portee switch
    {
        PorteeReglee.MesDossiers => "ses dossiers",
        PorteeReglee.TousLesDossiers => "tous les dossiers",
        _ => "par défaut",
    };
}
